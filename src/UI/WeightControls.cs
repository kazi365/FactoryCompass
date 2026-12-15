using System;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        ConfigEntry<int> preset;
        ConfigEntry<bool> autoSpray,allowCouriers;
        readonly ConfigEntry<int>[] custom=new ConfigEntry<int>[4];
        readonly int[] draftWeights=new int[4];
        bool editingWeights;
        static readonly string[] PresetTitles={"均衡","省地省件","省电","省原矿"};
        static readonly string[] WeightTitles={"占地","建筑件数","供电","折算原矿"};
        Objective? referenceMetrics;
        double referenceRate;
        int referenceProduct;
        string referenceName;
        void InitWeights(){
            preset=Config.Bind("Planning","Preset",0,"0 均衡、1 省地省件、2 省电、3 省原矿、4 自定义");
            allowCouriers=Config.Bind("Planning","AllowCouriers",false,"允许低流量中间品通过已解锁的物流配送器点对点短接");
            autoSpray=Config.Bind("Planning","AutoSpray",true,"允许按工序选择额外产出。关闭增产剂时不喷涂。");
            var keys=new[]{"Area","Parts","Power","Raw"};
            var initial=new[]{30,25,20,25};
            for(int i=0;i<4;i++)
                custom[i]=Config.Bind("Planning",keys[i],initial[i],WeightTitles[i]+"权重，0 至 100");
        }
        int WeightIndex {get{return Mathf.Clamp(preset.Value,0,4);}}
        OptimizeWeights CurrentWeights {
            get {
                if(WeightIndex<4)return OptimizeWeights.Presets[WeightIndex];
                var v=custom.Select(c=>Mathf.Clamp(c.Value,0,100)).ToArray();
                return new OptimizeWeights(v[0],v[1],v[2],v[3]);
            }
        }
        void PickWeights(int index){
            if(HasLayout&&lineUi.Displayed.Complete){
                referenceMetrics=lineUi.Displayed.Pick.Metrics;
                referenceRate=lineUi.PreviewModel.PerMinute;
                referenceProduct=lineUi.Product;
                referenceName=WeightIndex<4?PresetTitles[WeightIndex]:"自定义";
            }
            if(index==4)for(int i=0;i<4;i++)custom[i].Value=draftWeights[i];
            preset.Value=index;editingWeights=false;Schedule();
        }
        bool WeightControls(){
            Options(body,36,219,284,30,PresetTitles,WeightIndex==4?-1:WeightIndex,PickWeights,12);
            var toggleWeight=ButtonAt(body,(editingWeights?"▾ ":"▸ ")+"自定义权重"+(WeightIndex==4?"  ✓":""),36,254,135,27,delegate{
                editingWeights=!editingWeights;
                for(int k=0;k<4;k++)draftWeights[k]=Mathf.Clamp(custom[k].Value,0,100);
                Dirty();
            },WeightIndex==4?1:5,12);
            var w=CurrentWeights;
            HintOn(toggleWeight,"占地 / 件数 / 功率 / 原矿    "+string.Join(" / ",new[]{w.Area,w.Parts,w.Power,w.Raw}.Select(x=>x.ToString("P0")).ToArray()));
            if(!editingWeights)return false;
            for(int i=0;i<4;i++){
                int k=i,y=293+i*40;
                Label(body,WeightTitles[i],36,y,67,28,12,Ice);
                var number=Label(body,draftWeights[i].ToString(),279,y,41,28,13,Teal,TextAnchor.MiddleRight);
                var host=Box(body,"Weight",106,y,172,28);
                Fill(host,Color.clear,true);
                Tile(host,6,12,160,4,LineC);
                var track=Box(host,"Track",6,0,160,28);
                var thumb=Tile(track,0,5,12,18,Teal);
                thumb.pivot=new Vector2(.5f,.5f);thumb.sizeDelta=new Vector2(12,-10);thumb.anchoredPosition=Vector2.zero;
                var slider=host.gameObject.AddComponent<Slider>();
                slider.minValue=0;slider.maxValue=100;slider.wholeNumbers=true;
                slider.handleRect=thumb;slider.targetGraphic=thumb.GetComponent<Image>();
                slider.value=draftWeights[i];
                slider.onValueChanged.AddListener(v=>{draftWeights[k]=(int)v;number.text=draftWeights[k].ToString();});
            }
            Label(body,"自动归一化，全部为零时使用均衡",36,452,284,26,12,Mute);
            ButtonAt(body,"应用权重",36,482,284,32,()=>PickWeights(4),1,13);
            return true;
        }
        string Comparison(ChainSheets q,double goal){
            if(!referenceMetrics.HasValue||referenceProduct!=lineUi.Product||Math.Abs(goal-referenceRate)>1e-8)
                return "成品设备 "+q.Units[lineUi.Product].Count+" 台    ·    原料 "+q.NetInlets.Count+" 种    ·    传送带 "+Stock.Belts.Sum(id=>q.BillCount(id))+" 件";
            var v=referenceMetrics.Value;
            Func<double,string> delta=x=>x.ToString("+0.##;-0.##;0");
            return "较"+referenceName+"   "+delta(q.Area-v.Area)+" 格   "+delta(q.Parts-v.Parts)+" 件   "+
                delta(q.Power-v.Power)+" MW   "+delta(q.Raw-v.Raw)+" 矿/分";
        }
    }
}
