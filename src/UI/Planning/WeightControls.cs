using System;
using System.Linq;
using System.Collections.Generic;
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
        static readonly string[] PresetTitles={"均衡","省地省件","省电","省原矿"};
        static readonly string[] WeightTitles={"占地","建筑件数","供电","原矿"};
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
            preset.Value=index;Schedule();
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
            label.text="松开滑块后重新计算";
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
                    weightCaption.text="预览"+(q.Layouts.Pages.Count>1?"第 1 张，共 "+q.Layouts.Pages.Count+" 张":"")+"    "+label.text+" · 每分钟 "+Num(q.Raw)+" 矿";
                    var size=weightDrawing.rectTransform.sizeDelta;
                    if(weightDrawing.Data!=q.Layouts.Pages[0])
                        weightDrawing.Configure(q.Layouts.Pages[0],size.x,size.y,false,SpotFor(q.Layouts.Pages[0]));
                });
            }catch(InvalidOperationException e){label.text=e.Message;}
        }
        // One goal for each entry with a line of explanation. The sliders
        // belong to the last one and stay out of sight for the others.
        static readonly string[] GoalNames={"均衡","省地省件","省电","省原矿","施工优先"};
        static readonly string[] GoalNotes={"都兼顾","占地小，用的建筑少","生产设备的功率最低","消耗的矿石最少","张数少、接线简单"};
        static readonly int[] GoalPresets={0,1,2,3,5};
        void WeightSelector(int x,int y,int w,int h){
            RectTransform box=null;
            box=Selector(body,x,y,w,h,"偏好 "+WeightTitle,delegate{
                var menu=new List<MenuEntry>();
                for(int i=0;i<GoalPresets.Length;i++){
                    int index=GoalPresets[i];
                    menu.Add(new MenuEntry(GoalNames[i]+" · "+GoalNotes[i],()=>{if(index!=WeightIndex)PickWeights(index);},WeightIndex==index));
                }
                menu.Add(new MenuEntry("自定义…",()=>OpenWeights(box),WeightIndex==4));
                bool ready=HasAlternatives;
                bool soon=!ready&&HasLayout&&lineUi.Displayed.Preparing;
                bool again=!ready&&!soon&&HasLayout&&lineUi.Displayed.Unfinished;
                menu.Add(new MenuEntry(soon?"正在准备备选方案…":again?"重新计算备选方案":"比较备选方案",
                    ready?(Action)(()=>ShowAlternatives(0)):again?(Action)PlanAfresh:null));
                return menu;
            },0,276);
            HintOn(box,"优先省地、省电、省原矿，还是好施工");
        }
        void OpenWeights(RectTransform anchor){
            if(!anchor)return;
            CloseFlyout();ClearHint();
            for(int k=0;k<4;k++)draftWeights[k]=Mathf.Clamp(custom[k].Value,0,100);
            flyout=Box(window,"Dismiss",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,delegate{CloseFlyout();});
            flyoutStays=true;
            var layer=Box(flyout,"Weights",0,0,308,190);
            PlaceNear(anchor,layer,false);
            var card=FloatCard(layer,308,190);
            Title(card,"自定义偏好",12,6,200,28,14);
            var live=Label(card,"松开滑块就生效",12,158,284,24,12,Mute);
            for(int i=0;i<4;i++){
                int k=i,y=36+i*30;
                Label(card,WeightTitles[i],12,y,67,28,12,Ice);
                var number=Label(card,draftWeights[i].ToString(),255,y,41,28,13,Ice,TextAnchor.MiddleRight);
                var host=Box(card,"Weight",82,y,172,28);
                Fill(host,Color.clear,true);
                Round(host,6,12,160,4,Track,2);
                var track=Box(host,"Track",6,0,160,28);
                var thumb=Round(track,0,5,12,18,Teal,6);
                thumb.pivot=new Vector2(.5f,.5f);thumb.sizeDelta=new Vector2(12,-12);thumb.anchoredPosition=Vector2.zero;
                var slider=host.gameObject.AddComponent<WeightSlider>();
                slider.minValue=0;slider.maxValue=100;slider.wholeNumbers=true;
                slider.handleRect=thumb;slider.targetGraphic=thumb.GetComponent<Image>();
                slider.value=draftWeights[i];
                slider.onValueChanged.AddListener(v=>{draftWeights[k]=(int)v;number.text=draftWeights[k].ToString();DraftPreview(live);});
                slider.Commit=()=>PickWeights(4);
            }
        }

        // Reuse the existing flyout lifecycle (including Esc, redraw and
        // session changes). Only frozen values enter the comparison table.
        bool HasAlternatives {get{return HasLayout&&lineUi.Displayed.Complete&&
            lineUi.Displayed.Current!=null&&!rateStale&&lineUi.Displayed.Alternatives!=null;}}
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
            // A row that is zero, or the same as the row above it, adds nothing.
            var rows=new List<KeyValuePair<string,Func<ConstructionCost,double>>>();
            Action<bool,string,Func<ConstructionCost,double>> row=(show,label,get)=>{
                double a=get(current),b=peer==null?a:get(peer);
                if(show&&(double.IsNaN(a)||double.IsNaN(b)||a!=0||b!=0))rows.Add(new KeyValuePair<string,Func<ConstructionCost,double>>(label,get));
            };
            bool paged=current.Pages>1||peer!=null&&peer.Pages>1;
            row(true,"占地 / 格",c=>c.Area);row(true,"建造用料 / 件",c=>c.Parts);
            row(paged,"张数",c=>c.Pages);row(paged,"最大一张 / 件",c=>c.Largest);
            row(true,"生产设备 / MW",c=>c.Power);
            row(current.TotalMW!=current.Power||peer!=null&&peer.TotalMW!=peer.Power,"总功率 / MW",c=>c.TotalMW);
            row(true,"消耗原矿 / 分",c=>c.Raw);row(true,"要送进来的种类",c=>c.Inputs);row(true,"要送进来的数量 / 分",c=>c.Feed);
            row(true,"物流塔",c=>c.Towers);row(true,"占用的塔槽",c=>c.Slots);row(true,"进料带口",c=>c.Ports);
            row(true,"同星运输机",c=>c.NoDrone?double.NaN:c.Crew);row(true,"配送运输机",c=>c.Couriers);
            row(true,"运输船（10 光年）",c=>c.NoWarp?double.NaN:c.Ships);
            row(true,"翘曲器 / 分",c=>c.NoWarp?double.NaN:c.Warpers);
            row(true,"架空的传送带",c=>c.Raised);row(true,"传送带转弯",c=>c.Bends);
            const int width=570;
            int height=170+24*rows.Count;
            var layer=Box(flyout,"Costs",(window.rect.width-width)/2,(window.rect.height-height)/2,width,height);
            var card=FloatCard(layer,width,height);
            Title(card,"备选方案  ·  "+World.Name(lineUi.Product),20,10,430,30,17);
            ButtonAt(card,"关闭",486,11,64,28,delegate{CloseFlyout();},5,13);
            string reason="都能达到目标产量。当前按「"+WeightTitle+"」挑的。";
            if(result.AlternativePages!=null&&result.AlternativePages.ReducedPages)
                reason="当前是分张的，备选按合并后的张数列出。";
            Label(card,reason,20,41,530,24,12,Mute);
            Right(card,"当前",190,68,110,24,12,Mute);
            if(peer!=null){
                Right(card,title,310,68,116,24,12,Mute);
                Right(card,"换过去",434,68,112,24,12,Mute);
            }
            for(int i=0;i<rows.Count;i++){
                float y=94+24*i;
                double a=rows[i].Value(current);
                if(i%2==0)Round(card,12,y,546,24,C(0x203650,.5f),5);
                Label(card,rows[i].Key,20,y,170,24,13,Ice);
                Right(card,double.IsNaN(a)?"用不了":a.ToString("0.##"),190,y,110,24,13,Ice);
                if(peer==null)continue;
                double b=rows[i].Value(peer);
                Right(card,double.IsNaN(b)?"用不了":b.ToString("0.##"),310,y,116,24,13,Ice);
                // All of these are costs, so a drop is the good direction.
                string change=double.IsNaN(b-a)?"":Math.Abs(b-a)<.005?"一样":(b-a).ToString("+0.##;-0.##");
                Right(card,change,434,y,112,24,13,change=="一样"||change==""?Ghost:b<a?Teal:Gold);
            }
            float bottom=height-58;
            if(peers.Length>0){
                if(peers.Length>1){
                    ButtonAt(card,"‹",20,bottom,38,34,()=>ShowAlternatives((index+peers.Length-1)%peers.Length));
                    Center(card,"备选 "+(index+1)+" / "+peers.Length,60,bottom,106,34,13,Ice);
                    ButtonAt(card,"›",168,bottom,38,34,()=>ShowAlternatives((index+1)%peers.Length));
                }
                if(merged||preset>=0)ButtonAt(card,"换成"+title,400,bottom,150,34,()=>{
                    CloseFlyout();
                    if(result!=lineUi.Displayed||!HasAlternatives)return;
                    if(merged)SwitchPreviewPages();
                    else PickWeights(preset);
                },2,14);
                else Right(card,"这一份只供参考",350,bottom,200,34,13,Mute);
            }else Label(card,"没有更好的备选，当前这份各方面都不输。",20,bottom,530,34,13,Mute);
        }
        static string SplitSummary(AutoPlan.Result r){
            var q=r.Pick;
            if(q.Modular&&r.Equipment.Closed)
                return r.Repeat>1?"每张放 "+q.LogicalPages.Level.Count+" 份整条产线，共要 "+r.Repeat+" 张，半成品不进塔":
                    "整条产线做 "+q.LogicalPages.Level.Count+" 份，"+(q.Level.Count==1?"":"分 "+q.Level.Count+" 张，")+"各自进料，半成品不进塔";
            if(q.ReducedPages){
                if(q.Level.Count==1)return "整张图能一次放下，"+(q.BeltCopies?"各路分别进料":q.Grouped?"各段靠物流塔互相送料":"零件走图里的传送带");
                int cap=q.Grouped?ChainSheets.SheetBudget(r.Equipment):ChainSheets.PasteBudget(r.Equipment);
                return (q.Parts>cap?"一张最多 "+cap+" 件":r.Equipment.Zone!=null?"这个纬度一张放不下":"受场地或接线限制")+"，合成 "+q.Level.Count+" 张";
            }
            return (r.SplitReason==""?"":r.SplitReason+"，")+"拆成 "+q.Layouts.Pages.Count+(q.BeltCopies?" 张，每张都是一条完整的产线":" 张，用物流塔互相送料");
        }
        string SelectionReason(ChainSheets q,double goal){
            var r=lineUi.Displayed;var s=r.Equipment;
            if(q.IsMatrix){
                var links=new[]{q.Paired>0?"共用传送带 "+q.Paired+" 条":"",q.Linked>0?"机器直接相连 "+q.Linked+" 处":"",
                    q.Coaters>0?"喷涂机 "+q.Coaters+" 台":""}.Where(t=>t!="").ToArray();
                return "用紧凑矩阵排布"+(links.Length>0?"，"+string.Join("，",links):"");
            }
            if(q.IsSeam)return "已把布局压紧，机器直接相连";
            bool same=referenceMetrics.HasValue&&referenceProduct==lineUi.Product&&Math.Abs(goal-referenceRate)<1e-8;
            if(r.CoatedAlternativeRaw>0 && q.Coaters==0)
                return "这次不喷涂更合适，每分钟耗原矿 "+Num(q.Raw)+"，喷涂要 "+Num(r.CoatedAlternativeRaw);
            if(same&&WeightIndex==2&&q.Power<referenceMetrics.Value.Power&&referenceMachines!=Machines(q))
                return "换了更省电的设备，少用 "+Num(referenceMetrics.Value.Power-q.Power)+" MW";
            if(s.Spray==1&&q.Bottles>0&&lineUi.PreviewModel.Chain!=null){
                int count=lineUi.PreviewModel.Chain.Steps.Count(n=>n.Recipe!=null&&s.Applies(n.Recipe));
                if(count>0){
                    string saved=r.NoSprayRaw>q.Raw?"省原矿 "+(1-q.Raw/r.NoSprayRaw).ToString("P1")+"，":"";
                    return count+" 道工序喷"+(s.Grade==3?"三级":s.Grade==2?"二级":"一级")+"增产剂，"+saved+"每分钟用 "+Math.Round(q.Bottles,1).ToString("0.#")+" 瓶";
                }
            }
            if(q.Modular)return SplitSummary(r);
            if(same&&WeightIndex==1&&q.Area<referenceMetrics.Value.Area)
                return "排得更紧，省了 "+Num(referenceMetrics.Value.Area-q.Area)+" 格";
            return "";
        }
        string Comparison(ChainSheets q,double goal){
            if(!referenceMetrics.HasValue||referenceProduct!=lineUi.Product||Math.Abs(goal-referenceRate)>1e-8)
                return "";
            var v=referenceMetrics.Value;
            var changes=new List<string>();
            Action<double,string,string> add=(x,name,unit)=>{
                if(Math.Abs(x)>=.005)changes.Add(name+(x>0?"多 ":"少 ")+Num(Math.Round(Math.Abs(x),2))+" "+unit);
            };
            add(q.Area-v.Area,"占地","格");add(q.Parts-v.Parts,"用料","件");
            add(q.Power-v.Power,"设备用电","MW");add(q.Raw-v.Raw,"原矿","/ 分");
            return changes.Count==0?"和「"+referenceName+"」的结果一样":"比「"+referenceName+"」"+string.Join("，",changes.ToArray());
        }
    }
}
