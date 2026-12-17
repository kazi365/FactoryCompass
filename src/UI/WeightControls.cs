using System;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace FactoryCompass {
    // Keep the active slider alive throughout the drag. Rebuild the controls
    // only after the pointer is released.
    public sealed class WeightSlider : Slider {
        internal Action Commit;
        public override void OnPointerUp(PointerEventData e){
            base.OnPointerUp(e);
            if(e.button==PointerEventData.InputButton.Left&&Commit!=null)Commit();
        }
    }
    public sealed partial class Assistant {
        PlanDrawing weightDrawing;
        Text weightCaption;
        string referenceMachines;
        static string Machines(ChainSheets set){
            return string.Join(",",Stock.Pools.SelectMany(group=>group).Where(id=>set.BillCount(id)>0).ToArray());
        }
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
                referenceMachines=Machines(lineUi.Displayed.Pick);
                referenceRate=lineUi.PreviewModel.PerMinute;
                referenceProduct=lineUi.Product;
                referenceName=WeightIndex<4?PresetTitles[WeightIndex]:"自定义";
            }
            if(index==4)for(int i=0;i<4;i++)custom[i].Value=draftWeights[i];
            preset.Value=index;editingWeights=false;Schedule();
            LiveTick();
        }
        void WeightOverlay(RectTransform map,int height){
            var overlay=Round(map,0,0,734,height-2,Ink,10,true);
            weightCaption=Label(overlay,"",14,4,706,34,14,Teal);
            weightDrawing=Box(overlay,"Candidate",12,42,710,height-54).gameObject.AddComponent<PlanDrawing>();
            overlay.gameObject.SetActive(false);
        }
        void DraftPreview(Text label){
            double rate;
            if(weightDrawing!=null)weightDrawing.transform.parent.gameObject.SetActive(false);
            label.text="松开后按当前供料补算";
            if(!Goal(out rate)||!Here(lineUi.CalcSession)||lineUi.CalcLocation!=Location())return;
            try{
                // Preview on the last captured planet survey. PickWeights
                // refreshes the survey and inventory before committing.
                var model=Capture(rate);
                model.Stock.Weights=new OptimizeWeights(draftWeights[0],draftWeights[1],draftWeights[2],draftWeights[3]);
                var search=new RecipeSearch(model,desk.Local,desk.Inside,planCache);
                search.TryCached((m,r)=>{
                    var q=r.Pick;
                    label.text=q.Area+" 格 · "+q.Parts+" 件 · 设备 "+Num(q.Power)+" MW";
                    if(weightDrawing==null||lineUi.Tab!=PlanTab.Preview)return;
                    weightDrawing.transform.parent.gameObject.SetActive(true);
                    weightCaption.text="权重预览    第 1 / "+q.Layouts.Pages.Count+" 页    "+label.text+" · "+Num(q.Raw)+" 矿/分";
                    var size=weightDrawing.rectTransform.sizeDelta;
                    if(weightDrawing.Data!=q.Layouts.Pages[0])
                        weightDrawing.Configure(q.Layouts.Pages[0],size.x,size.y,false);
                });
            }catch(InvalidOperationException e){label.text=e.Message;}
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
            weightDrawing=null;
            if(!editingWeights)return false;
            var live=Label(body,"松开即应用，全部为零时使用均衡",36,452,284,26,12,Mute);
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
                var slider=host.gameObject.AddComponent<WeightSlider>();
                slider.minValue=0;slider.maxValue=100;slider.wholeNumbers=true;
                slider.handleRect=thumb;slider.targetGraphic=thumb.GetComponent<Image>();
                slider.value=draftWeights[i];
                slider.onValueChanged.AddListener(v=>{draftWeights[k]=(int)v;number.text=draftWeights[k].ToString();DraftPreview(live);});
                slider.Commit=()=>{PickWeights(4);editingWeights=true;};
            }
            ButtonAt(body,"应用并收起",36,482,284,32,()=>PickWeights(4),1,13);
            return true;
        }
        static string SplitSummary(AutoPlan.Result r){
            var q=r.Pick;
            return (r.SplitReason==""?"":r.SplitReason+"，")+"拆为 "+q.Layouts.Pages.Count+(q.BeltCopies?" 页独立产线":" 页塔模块");
        }
        string SelectionReason(ChainSheets q,double goal){
            var r=lineUi.Displayed;var s=r.Equipment;
            bool same=referenceMetrics.HasValue&&referenceProduct==lineUi.Product&&Math.Abs(goal-referenceRate)<1e-8;
            if(same&&WeightIndex==2&&q.Power<referenceMetrics.Value.Power&&referenceMachines!=Machines(q))
                return "换用低功耗设备，生产功率降低 "+Num(referenceMetrics.Value.Power-q.Power)+" MW";
            if(s.Spray==1&&q.Bottles>0&&lineUi.PreviewModel.Chain!=null){
                int count=lineUi.PreviewModel.Chain.Steps.Count(n=>n.Recipe!=null&&s.Applies(n.Recipe));
                if(count>0){
                    string saved=r.NoSprayRaw>q.Raw?"较无喷涂省原矿 "+(1-q.Raw/r.NoSprayRaw).ToString("P1")+"，":"";
                    return count+" 道工序"+(s.Grade==3?"三级":s.Grade==2?"二级":"一级")+"增产，"+saved+"耗药 "+Num(q.Bottles)+" 瓶/分";
                }
            }
            if(r.CoatedAlternativeRaw>0)
                return "省地单页未喷涂，较喷涂拆页多用原矿 "+(q.Raw/r.CoatedAlternativeRaw-1).ToString("P1")+"，可切均衡档对照";
            if(q.Modular)return SplitSummary(r);
            if(same&&WeightIndex==1&&q.Area<referenceMetrics.Value.Area)
                return "紧凑布局节省 "+Num(referenceMetrics.Value.Area-q.Area)+" 格";
            return "";
        }
        string Comparison(ChainSheets q,double goal){
            if(!referenceMetrics.HasValue||referenceProduct!=lineUi.Product||Math.Abs(goal-referenceRate)>1e-8)
                return "成品设备 "+q.Units[lineUi.Product].Count+" 台    ·    原料 "+q.NetInlets.Count+" 种    ·    传送带 "+Stock.Belts.Sum(id=>q.BillCount(id))+" 件";
            var v=referenceMetrics.Value;
            Func<double,string> delta=x=>x.ToString("+0.##;-0.##;0");
            return "较"+referenceName+"   "+delta(q.Area-v.Area)+" 格   "+delta(q.Parts-v.Parts)+" 件   "+
                "设备 "+delta(q.Power-v.Power)+" MW   "+delta(q.Raw-v.Raw)+" 矿/分";
        }
    }
}
