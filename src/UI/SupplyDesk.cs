using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class RouteEdit {
            internal HashSet<int> External,Inside;
            internal Dictionary<int,int> Ingredients;
            internal Dictionary<int,Formula> Sources;
        }
        sealed class SupplyDesk {
            internal Dictionary<int,LocalFeed> Local=new Dictionary<int,LocalFeed>();
            internal bool Online;
            internal string TimeLabel="";
            internal readonly HashSet<int> Inside=new HashSet<int>();
            internal RouteEdit Before;
            internal Action<bool> Return;
            internal string Split="";
            internal int Feeder,Minimum;
            internal FlowResult Traced;
            internal Dictionary<int,LoadInfo> Tracks;
        }
        readonly SupplyDesk desk=new SupplyDesk();

        void InvalidateLoads(){
            ClearSupplyTrial();
            desk.Traced=null;desk.Tracks=null;
        }
        void ClearSupplyContext(){
            InvalidateLoads();
            // A monitor shortcut can open a fresh survey before the planner's
            // first LiveTick for this save. Only keep that current snapshot.
            bool keepSurvey=SurveyCurrent()&&(lineUi.CalcLocation!=Location()||!Here(lineUi.CalcSession));
            if(!keepSurvey)surveySnapshot=null;
            desk.Online=false;
            desk.Local=new Dictionary<int,LocalFeed>();
            desk.Before=null;desk.Return=null;desk.Feeder=0;desk.Split="";
            lineUi.FocusItem=0;lineUi.RouteTab=keepSurvey?1:0;
            Top("supply");
        }
        LocalFeed Local(int id){
            LocalFeed item;
            return desk.Local.TryGetValue(id,out item)?item:new LocalFeed();
        }
        static Dictionary<int,LocalFeed> CollectFeeds(PlanetFactory factory,PlantBalance planet,FactoryProductionStat stats){
            var feeds=new Dictionary<int,LocalFeed>();
            foreach(int ignored in SampleFeeds(factory,planet,stats,feeds)){}
            return feeds;
        }
        static IEnumerable<int> SampleFeeds(PlanetFactory factory,PlantBalance planet,FactoryProductionStat stats,
            Dictionary<int,LocalFeed> feeds){
            Func<int,LocalFeed> ensure=id=>{
                LocalFeed f;
                if(!feeds.TryGetValue(id,out f))feeds.Add(id,f=new LocalFeed());
                return f;
            };
            foreach(var pair in planet.Make)ensure(pair.Key).Nominal=pair.Value;
            foreach(var pair in planet.Use)ensure(pair.Key).NominalUse=pair.Value;
            foreach(var pair in planet.Stores)ensure(pair.Key).Stock=Math.Max(0,pair.Value);
            if(stats!=null&&stats.productPool!=null){
                for(int i=1;i<Math.Min(stats.productCursor,stats.productPool.Length);i++){
                    yield return 0;
                    var stat=stats.productPool[i];
                    if(stat==null||stat.itemId<=0||stat.total==null||stat.total.Length<4)continue;
                    var f=ensure(stat.itemId);
                    f.Measured=true;f.Made=stat.total[1];f.Used=stat.total[1+stat.total.Length/2];
                    f.Inventory=stat.storageCount;
                }
            }
            var transport=factory.transport;
            if(transport!=null&&transport.stationPool!=null){
                for(int i=1;i<Math.Min(transport.stationPool.Length,transport.stationCursor);i++){
                    yield return 0;
                    var t=transport.stationPool[i];
                    if(t==null||t.id!=i||t.storage==null)continue;
                    foreach(var bin in t.storage)
                        if(bin.itemId>0&&bin.count>0&&bin.localLogic==ELogisticStorage.Supply)
                            ensure(bin.itemId).Stock+=bin.count;
                }
            }
        }
        void SupplyTab(int index){
            ClearSupplyTrial();
            surveySnapshot=null;
            lineUi.RouteTab=index;
            Top("supply");Dirty();
        }
        static string CompactRate(double rate){
            if(rate>=1e9)return ">999M";
            if(rate>=1e6)return (rate/1e6).ToString("0.#",CultureInfo.InvariantCulture)+"M";
            if(rate>=10000)return (rate/1000).ToString("0.#",CultureInfo.InvariantCulture)+"k";
            if(rate>=1000)return rate.ToString("0",CultureInfo.InvariantCulture);
            if(rate>0&&rate<.001)return "<.001";
            return rate.ToString(rate<1?"0.###":rate<100?"0.##":"0.#",CultureInfo.InvariantCulture);
        }
        // Preview forecasts omit individual belt loads. Inspect once on the
        // first selection and reuse the result until the blueprint changes.
        Dictionary<int,LoadInfo> RouteLoads(ChainSheets pick){
            if(pick.Modular||lineUi.FocusItem==0||!lineUi.Displayed.Complete||pick.Trial.Load.Count>0)return pick.Trial.Load;
            if(desk.Traced!=pick.Trial){
                var model=lineUi.PreviewModel;
                if(!pick.IsFractionator&&pick.LoopRecipe==0&&model.Chain!=null)
                    desk.Tracks=pick.ForecastLine(model.Chain,lineUi.Displayed.Equipment,null,true).Load;
                else{
                    desk.Tracks=new Dictionary<int,LoadInfo>();
                    foreach(var b in pick.Layouts.Pages[0].buildings)
                        if(Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]>0)
                            desk.Tracks[b.index]=new LoadInfo(b.parameters[0],0,0,-1);
                }
                desk.Traced=pick.Trial;
            }
            return desk.Tracks;
        }
        bool FeederReady(){
            if(!HasLayout||!lineUi.Displayed.Complete||lineUi.Product!=desk.Feeder)return false;
            double predicted;
            return lineUi.Displayed.Pick.Trial.Rate.TryGetValue(desk.Feeder,out predicted)&&predicted+.01>=desk.Minimum&&
                (!World.Playing||World.Fits(lineUi.Displayed.Pick.LargestPage));
        }
        void FocusRoute(int id){
            lineUi.FocusItem=lineUi.FocusItem==id?0:id;
            lineUi.Tab=PlanTab.Preview;lineUi.Detail=LogisticsDetail.None;Dirty();
        }
        void ClearFeedOverrides(){
            desk.Inside.Clear();
            planner.ClearIngredientRecipes(lineUi.Product);
            planner.External.Clear();
            lineUi.LastSources.Clear();
        }
        void RememberFeeds(){
            desk.Before=new RouteEdit{External=new HashSet<int>(planner.External),Inside=new HashSet<int>(desk.Inside),
                Sources=new Dictionary<int,Formula>(lineUi.LastSources),
                Ingredients=planner.Choices.Where(p=>p.Key!=lineUi.Product).ToDictionary(p=>p.Key,p=>p.Value)};
        }
        void ChooseIngredient(int id,int recipe){
            if(recipe==planner.SourceChoice(id))return;
            var previous=desk.Before;
            RememberFeeds();
            bool collected=planner.SelectedSource(id).IsMining;
            if(!planner.SelectSource(id,recipe)){
                desk.Before=previous;Alert("配方已变化或尚未解锁，请重新选择");return;
            }
            lineUi.LastSources.Remove(id);
            if(planner.SelectedSource(id).IsMining)desk.Inside.Remove(id);
            else if(!planner.External.Contains(id)&&(collected||recipe>0))desk.Inside.Add(id);
            else if(recipe==0)desk.Inside.Remove(id);
            lineUi.Folded.Remove(id);Top("entries");Top("route");Schedule();
        }
        void ToggleFeed(int id,bool outside){
            if(id==lineUi.Product||planner.SelectedSource(id).IsMining)return;
            if(planner.SourceChoice(id)==115){Alert("重氢来自分馏专线。改用氢对撞后可在线内自制。");return;}
            RememberFeeds();
            planner.SetImport(id,!outside,desk.Inside);
            lineUi.Folded.Remove(id);Schedule();
        }
        void UndoFeeds(){
            if(desk.Before==null)return;
            var edit=desk.Before;desk.Before=null;
            planner.External.Clear();planner.External.UnionWith(edit.External);
            desk.Inside.Clear();desk.Inside.UnionWith(edit.Inside);
            planner.ClearIngredientRecipes(lineUi.Product);
            foreach(var pair in edit.Ingredients)planner.Choices[pair.Key]=pair.Value;
            lineUi.LastSources.Clear();
            foreach(var pair in edit.Sources)lineUi.LastSources[pair.Key]=pair.Value;
            notice="";Footer();
            lineUi.Folded.Clear();Top("route");Schedule();
        }
        void SupplyFooter(RectTransform tree,string message){
            CapacityFooter(tree,message,desk.Before==null?null:(Action)UndoFeeds);
        }
        // Work from the rounded blueprint target, even when the rate field
        // contains a fractional value or an expression in items/second.
        Plan FeedPlan(){
            double goal;if(!Goal(out goal))return null;
            return CurrentPlan(Math.Max(1,Math.Ceiling(goal-1e-8)));
        }
        void LocalSupplies(RectTransform tree){
            if(CheckingSupply()){SupplyCheckPanel(tree);return;}
            if(surveySnapshot!=null&&DrawResourceSurvey(tree))return;
            int wide=(int)tree.sizeDelta.x-276;
            if(!CapacityHeader(tree,desk.TimeLabel,desk.Online))return;
            var plan=FeedPlan();
            if(plan==null){Center(tree,"先填好目标产量",10,193,256+wide,36,14,Mute);return;}
            var craft=new CraftPlan(planner,plan,lineUi.Product,lineUi.LastSources);
            var items=craft.Items.Values.Where(q=>!q.Final&&(q.Made||q.IsInput)).OrderBy(q=>q.Item).ToList();
            Rows(tree,"supply",10,132,257+wide,366,items.Count,73,(row,i)=>{
                var item=items[i];int id=item.Item;var f=Local(id);
                double need=plan.Required(id),gap=f.Gap(need);
                string status=item.Source.IsMining?"直采":item.IsInput?"外供":"自制";
                var r=CapacityRow(row,i,id,f,need,status);
                float w=row.sizeDelta.x;
                if(Changeable(item,plan)&&desk.Return==null&&gap>1e-7&&planner.Get(id)!=null)
                    HintOn(ButtonAt(r,"规划补产",w-74,41,67,23,()=>StartFeeder(id,need,f),0,12),
                        "另做一张蓝图，补上每分钟差的 "+CompactRate(gap)+" 件");
                DataHint(r,delegate{
                    var info=new HintInfo{Item=id,Title=World.Name(id),Status=status};
                    info.Add("满负荷产能 / 分",Num(f.Nominal));
                    info.Add("满负荷消耗 / 分",Num(f.NominalUse));
                    if(f.Measured){
                        info.Add("实际多出 / 分",Num(f.Made-f.Used));
                        info.Add("本星库存",Num(f.Inventory));
                    }
                    info.Add("供应点存货",Num(f.Stock));
                    return info;
                });
            },false);
            if(items.Count==0)Center(tree,"这条路线不用别的材料",12,204,252+wide,36,13,Mute);
            int count=plan.Supply.Count(p=>Local(p.Key).Covers(p.Value));
            Label(tree,count>0?"外供里有 "+count+" 种本星够供，接上物流就能用":"外供和直采的材料，本星都没有富余",12,509,252+wide,34,12,count>0?Teal:Mute);
            SupplyFooter(tree,"悬停可看满负荷产能和库存");
        }

        // Keep two independently saveable blueprints. Returning restores the
        // exact parent settings even if equipment was changed on the feeder.
        void StartFeeder(int id,double need,LocalFeed localFeed,bool fraction=false){
            if(desk.Return!=null||id==lineUi.Product||planner.Get(id)==null)return;
            if(!Here(lineUi.CalcSession)||lineUi.CalcLocation!=Location()){Alert("星球已变化，请刷新本星产能");return;}
            double gap=localFeed.Gap(need);if(gap<1e-7)return;
            if(gap>10000.0000001){Alert("补产超过单图上限，请先拆分主线目标");return;}
            int restoreLoop=manualLoop;var preference=planner.Preference;manualLoop=0;
            int product=lineUi.Product,grade=lineUi.CalcGrade,spray=planner.Spray,tier=planner.Tier;
            int grid=lineUi.CalcGrid,belt=lineUi.CalcBelt,arm=lineUi.CalcArm,routing=lineUi.CalcRouting,outlet=lineUi.CalcOutlet;
            int form=lineUi.FormMode,width=lineUi.SiteW,height=lineUi.SiteH,station=lineUi.StationMode,side=lineUi.DockSide,stack=lineUi.DockStack;
            bool seconds=lineUi.Seconds,coat=lineUi.CoatFeed,reverse=lineUi.ReverseLine,history=lineUi.LikeHistory,warper=lineUi.DockWarper;
            var choices=new Dictionary<int,int>(planner.Choices);var byType=new Dictionary<int,int>(planner.ByType);
            var byProduct=new Dictionary<int,int>(planner.ByProduct);var trades=new Dictionary<int,int>(lineUi.Trades);
            var folded=new HashSet<int>(lineUi.Folded);var previous=desk.Before;
            var sources=new Dictionary<int,Formula>(lineUi.LastSources);
            var restorePorts=SnapshotInlets();var undoPorts=lineUi.UndoPorts;
            bool beltOnly=lineUi.BeltOnly,wideRoute=lineUi.WideRoute;
            var inside=new HashSet<int>(desk.Inside);
            var feeds=new HashSet<int>(planner.External);string rate=rateField.text;
            desk.Return=connect=>{
                desk.Return=null;desk.Split="";desk.Feeder=0;
                lineUi.Product=product;lineUi.Seconds=seconds;lineUi.LoopRecipe=0;lineUi.Fractionate=false;
                lineUi.CalcGrid=grid;lineUi.CalcBelt=belt;lineUi.CalcArm=arm;
                lineUi.CalcRouting=routing;lineUi.CalcOutlet=outlet;lineUi.FormMode=form;lineUi.SiteW=width;lineUi.SiteH=height;
                restorePorts();lineUi.UndoPorts=undoPorts;
                lineUi.BeltOnly=beltOnly;lineUi.WideRoute=wideRoute;
                lineUi.LastSources.Clear();foreach(var pair in sources)lineUi.LastSources[pair.Key]=pair.Value;
                lineUi.StationMode=station;lineUi.DockSide=side;lineUi.DockStack=stack;lineUi.CoatFeed=coat;
                lineUi.ReverseLine=reverse;lineUi.LikeHistory=history;lineUi.DockWarper=warper;
                ApplyGrade(grade);planner.Spray=spray;planner.Tier=tier;
                manualLoop=restoreLoop;planner.Preference=preference;planner.Choices=choices;planner.ByType=byType;planner.ByProduct=byProduct;
                lineUi.Trades.Clear();foreach(var q in trades)lineUi.Trades.Add(q.Key,q.Value);
                planner.External.Clear();planner.External.UnionWith(feeds);desk.Before=previous;
                desk.Inside.Clear();desk.Inside.UnionWith(inside);
                if(connect){
                    RememberFeeds();desk.Inside.Remove(id);
                    if(fraction)planner.SelectSource(id,115);
                    else planner.External.Add(id);
                }
                lineUi.Folded.Clear();lineUi.Folded.UnionWith(folded);
                lineUi.Tab=PlanTab.Preview;lineUi.RouteTab=fraction?0:1;
                rateField.text=rate;Top("route");Top("supply");Schedule();
                if(connect)Alert("主线已设外供 "+World.Name(id)+"，请用传送带或物流站接入补产图。");
            };
            notice="";Footer();
            ResetInlets();lineUi.LastSources.Clear();lineUi.WideRoute=false;
            desk.Feeder=id;desk.Minimum=(int)Math.Ceiling(gap-1e-8);desk.Before=null;lineUi.Product=id;
            desk.Split="主线要 "+CompactRate(need)+"，本星能供 "+CompactRate(localFeed.Available)+"，这张补 "+CompactRate(desk.Minimum)+" / 分";
            lineUi.Folded.Clear();lineUi.Tab=PlanTab.Preview;lineUi.Detail=LogisticsDetail.None;
            lineUi.RouteTab=0;lineUi.Seconds=false;planner.External.Remove(id);
            if(fraction){
                manualLoop=115;planner.Choices.Remove(id);desk.Inside.Remove(GameIds.Hydrogen);
                desk.Split="这是氢分馏专线，接回主线后重氢改为外供";
            }
            rateField.text=RateInput.Show(gap,false);
            Top("route");Top("materials");Top("intakes");Schedule();
        }
    }
}
