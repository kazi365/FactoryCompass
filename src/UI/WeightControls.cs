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
            preset=Config.Bind("Planning","Preset",0,"0 均衡、1 省地省件、2 省电、3 省原矿、4 自定义、5 施工优先");
            allowCouriers=Config.Bind("Planning","AllowCouriers",false,"允许低流量中间品通过已解锁的物流配送器点对点短接");
            autoSpray=Config.Bind("Planning","AutoSpray",true,"允许按工序选择额外产出。关闭增产剂时不喷涂。");
            var keys=new[]{"Area","Parts","Power","Raw"};
            var initial=new[]{30,25,20,25};
            for(int i=0;i<4;i++)
                custom[i]=Config.Bind("Planning",keys[i],initial[i],WeightTitles[i]+"权重，0 至 100");
        }
        int WeightIndex {get{return preset.Value==5?5:Mathf.Clamp(preset.Value,0,4);}}
        string WeightTitle {get{return WeightIndex==5?"施工优先":WeightIndex==4?"自定义":PresetTitles[WeightIndex];}}
        OptimizeWeights CurrentWeights {
            get {
                if(WeightIndex<4)return OptimizeWeights.Presets[WeightIndex];
                if(WeightIndex==5)return OptimizeWeights.Build;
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
                referenceName=WeightTitle;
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
                var search=new RecipeSearch(model,desk.Local,LineInputs(rate),planCache);
                search.TryCached((m,r)=>{
                    ApplyPagePreference(m,r);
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
            Options(body,36,219,284,30,PresetTitles,WeightIndex<4?WeightIndex:-1,PickWeights,12);
            var toggleWeight=ButtonAt(body,(editingWeights?"▾ ":"▸ ")+"自定义权重"+(WeightIndex==4?"  ✓":""),36,254,135,27,delegate{
                editingWeights=!editingWeights;
                for(int k=0;k<4;k++)draftWeights[k]=Mathf.Clamp(custom[k].Value,0,100);
                Dirty();
            },WeightIndex==4?1:5,12);
            var w=CurrentWeights;
            HintOn(toggleWeight,"占地 / 件数 / "+(WeightIndex==5?"总功率":"设备功率")+" / 原矿 / 施工    "+
                string.Join(" / ",new[]{w.Area,w.Parts,w.Power,w.Raw,w.Construction}.Select(x=>x.ToString("P0")).ToArray()));
            var build=ButtonAt(body,"施工优先",176,254,78,27,()=>PickWeights(5),WeightIndex==5?1:5,12);
            HintOn(build,"施工占 60%，兼顾分页、接线、走带、外料和物流。占地、件数、总功率和原矿各占 10%。");
            bool ready=HasAlternatives;
            ButtonAt(body,"候选详情",259,254,61,27,ready?(Action)(()=>ShowAlternatives(0)):null,ready?0:4,12);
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

        // Reuse the existing flyout lifecycle (including Esc, redraw and
        // session changes). Only frozen values enter the comparison table.
        bool HasAlternatives {get{return HasLayout&&lineUi.Displayed.Complete&&
            lineUi.Displayed.Current!=null&&lineUi.Displayed.Alternatives!=null;}}
        void ShowAlternatives(int index){
            CloseFlyout();ClearHint();
            if(!HasAlternatives)return;
            var result=lineUi.Displayed;
            var current=result.Current;
            var peers=result.Alternatives.Where(c=>!(c.NoWorse(current)&&current.NoWorse(c))).ToArray();
            if(index>=peers.Length)index=0;
            var peer=peers.Length==0?null:peers[index];
            // An extreme custom axis has its own larger cache view. Replaying
            // a base preset there might select a different set of pages.
            var w=result.Equipment.Weights;
            bool axis=w.Area==1||w.Parts==1||w.Power==1||w.Raw==1;
            int preset=peer==null||axis?-1:peer==result.Alternatives[0]?5:peer.Preset;
            bool merged=peer!=null&&peer==result.AlternativeCost&&result.AlternativePages!=null&&result.AlternativePages.ReducedPages;
            string title=merged?"合并铺设":preset==5?"施工优先":preset<0?"备选":PresetTitles[preset];
            flyout=Box(window,"Candidates",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,.4f),true);ActionOn(flyout,delegate{CloseFlyout();});
            const int width=570,height=610;
            var layer=Box(flyout,"Costs",(window.rect.width-width)/2,(window.rect.height-height)/2,width,height);
            var card=FloatCard(layer,width,height);
            Title(card,"达标候选  ·  "+World.Name(lineUi.Product),16,8,440,30,17);
            ButtonAt(card,"关闭",488,9,66,28,delegate{CloseFlyout();},0,13);
            string reason=w.Construction>0?"施工占 60%，综合分页、接线、走带、外料和物流。占地、件数、总功率和原矿各占 10%。":
                string.Format("核对库存和分页后，按占地 {0:P0}、件数 {1:P0}、设备功率 {2:P0}、原矿 {3:P0} 选图。",w.Area,w.Parts,w.Power,w.Raw);
            if(result.AlternativePages!=null&&result.AlternativePages.ReducedPages)
                reason="当前为原紧凑方案。备选按默认合页展示，切换权重时优先保留原紧凑方案。";
            Label(card,reason,16,40,538,26,13,Blue);
            Right(card,"当前 · "+WeightTitle,187,68,116,24,13,Teal,true);
            if(peer!=null){
                Right(card,title,310,68,116,24,13,Ice,true);
                Right(card,"当前减备选",433,68,119,24,13,Mute);
            }
            int y=94;
            Action<string,Func<ConstructionCost,double>> row=(label,get)=>{
                double a=get(current);
                if((y-94)%44==0)Tile(card,10,y,550,22,Strip);
                Label(card,label,16,y,170,22,13,Mute);
                Right(card,double.IsNaN(a)?"不可用":a.ToString("0.###"),187,y,116,22,13,Teal);
                if(peer!=null){
                    double b=get(peer);
                    Right(card,double.IsNaN(b)?"不可用":b.ToString("0.###"),310,y,116,22,13,Ice);
                    Right(card,double.IsNaN(a-b)?"—":(a-b).ToString("+0.###;-0.###;0"),433,y,119,22,13,Mute);
                }
                y+=22;
            };
            row("占地 / 格",c=>c.Area);row("件数",c=>c.Parts);
            row("页数",c=>c.Pages);row("最大单页 / 件",c=>c.Largest);
            row("设备功率 / MW",c=>c.Power);row("含辅助物流 / MW",c=>c.TotalMW);
            row("折算原矿 / 分",c=>c.Raw);row("外料种类",c=>c.Inputs);row("外料合计 / 分",c=>c.Feed);
            row("物流塔",c=>c.Towers);row("已设货槽",c=>c.Slots);row("外接带口",c=>c.Ports);
            row("同星运输机",c=>c.NoDrone?double.NaN:c.Drones);row("配送运输机",c=>c.Couriers);
            row("运输船 · 10 光年",c=>c.NoWarp?double.NaN:c.Ships);
            row("翘曲器 / 分",c=>c.NoWarp?double.NaN:c.Warpers);
            row("高架带段",c=>c.Raised);row("带内转弯",c=>c.Bends);row("走带罚分 · 越低越好",c=>c.Readability*1000);
            Label(card,"满供模拟达标。物流按满载往返估算，功率按满负荷与同时充电估算。",16,517,538,30,13,Mute);
            if(peers.Length>0){
                ButtonAt(card,"‹",16,560,40,33,()=>ShowAlternatives((index+peers.Length-1)%peers.Length));
                Center(card,"备选 "+(index+1)+" / "+peers.Length,58,560,113,33,14,Ice);
                ButtonAt(card,"›",173,560,40,33,()=>ShowAlternatives((index+1)%peers.Length));
                if(merged||preset>=0)ButtonAt(card,"切换至"+title,408,560,146,33,()=>{
                    CloseFlyout();
                    if(result!=lineUi.Displayed||!HasAlternatives)return;
                    if(merged)SwitchPreviewPages();
                    else PickWeights(preset);
                },1,14);
                else Right(card,"此项仅供参考",350,560,204,33,13,Mute);
            }else Label(card,"本次搜索没有其他非劣候选。",16,560,430,33,13,Mute);
        }
        static string SplitSummary(AutoPlan.Result r){
            var q=r.Pick;
            if(q.ReducedPages){
                if(q.Level.Count==1)return q.BeltCopies?"整图可一次铺设，分路进料":"整图可一次铺设，中间品走线内传送带";
                int cap=ChainSheets.PasteBudget(r.Equipment);
                return (q.Parts>cap?"单张限 "+cap+" 件":"场地或接线限制")+"，合为 "+q.Level.Count+" 张";
            }
            return (r.SplitReason==""?"":r.SplitReason+"，")+"拆为 "+q.Layouts.Pages.Count+(q.BeltCopies?" 页独立产线":" 页塔模块");
        }
        string SelectionReason(ChainSheets q,double goal){
            var r=lineUi.Displayed;var s=r.Equipment;
            if(q.IsMatrix)return "紧凑矩阵 · 共享直带 "+q.Paired+" 条，直连 "+q.Linked+" 处，喷涂机 "+q.Coaters+" 台";
            if(q.IsSeam)return lineUi.FormMode==5?"矩阵未胜出，已压紧原图并保留直连":"已压紧原图，保留机间直连";
            if(lineUi.FormMode==5)return "矩阵未同时满足紧凑度和供料要求，已保留原布局";
            bool same=referenceMetrics.HasValue&&referenceProduct==lineUi.Product&&Math.Abs(goal-referenceRate)<1e-8;
            if(r.CoatedAlternativeRaw>0 && q.Coaters==0)
                return "按当前权重选用无喷涂工艺，原矿当量 "+Num(q.Raw)+"，喷涂备选 "+Num(r.CoatedAlternativeRaw);
            if(same&&WeightIndex==2&&q.Power<referenceMetrics.Value.Power&&referenceMachines!=Machines(q))
                return "换用低功耗设备，生产功率降低 "+Num(referenceMetrics.Value.Power-q.Power)+" MW";
            if(s.Spray==1&&q.Bottles>0&&lineUi.PreviewModel.Chain!=null){
                int count=lineUi.PreviewModel.Chain.Steps.Count(n=>n.Recipe!=null&&s.Applies(n.Recipe));
                if(count>0){
                    string saved=r.NoSprayRaw>q.Raw?"省原矿 "+(1-q.Raw/r.NoSprayRaw).ToString("P1")+"，":"";
                    return count+" 道工序"+(s.Grade==3?"三级":s.Grade==2?"二级":"一级")+"增产，"+saved+"耗药 "+Math.Round(q.Bottles,1).ToString("0.#")+" 瓶/分";
                }
            }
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
