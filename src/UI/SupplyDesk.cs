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
        // Use a fresh dictionary every time. Workers only read the old snapshot.
        void ReadSupply(){
            InvalidateLoads();
            desk.Online=false;desk.Local=new Dictionary<int,LocalFeed>();
            var factory=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            if(factory==null||factory.factorySystem==null)return;
            desk.Local=CollectFeeds(factory,ReadPlanet(),Stats(factory));
            desk.Online=true;desk.TimeLabel=DateTime.Now.ToString("HH:mm:ss");
        }
        static Dictionary<int,LocalFeed> CollectFeeds(PlanetFactory factory,PlantBalance planet,FactoryProductionStat stats){
            var feeds=new Dictionary<int,LocalFeed>();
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
                    var t=transport.stationPool[i];
                    if(t==null||t.id!=i||t.storage==null)continue;
                    foreach(var bin in t.storage)
                        if(bin.itemId>0&&bin.count>0&&bin.localLogic==ELogisticStorage.Supply)
                            ensure(bin.itemId).Stock+=bin.count;
                }
            }
            return feeds;
        }
        void SupplyTab(int index){
            ClearSupplyTrial();
            surveySnapshot=null;
            lineUi.RouteTab=index;
            Top("supply");Dirty();
        }
        static string CompactRate(double rate){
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
            Tile(tree,12,555,252,1,LineC);
            if(desk.Before!=null)ButtonAt(tree,"撤销调整",177,562,86,26,UndoFeeds,1,12);
            Label(tree,desk.Before==null?message:"已调整合成路线",13,560,desk.Before==null?251:158,30,12,Mute);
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
            if(World.Playing){
                ButtonAt(tree,"资源盘点",118,48,83,28,OpenResourceSurvey,0,12);
                ButtonAt(tree,"刷新",207,48,57,28,()=>Schedule(),1,12);
            }
            Label(tree,desk.Online?"近1分 "+desk.TimeLabel:"本星生产统计",13,47,102,30,12,Blue);
            if(!desk.Online){
                Center(tree,"进入存档后读取本星产能",10,187,256,40,15,Ice,true);
                Center(tree,"记录实际产耗、可接余量与缺口",9,228,258,31,12,Mute);
                Center(tree,"主菜单预览不计入本星供料",9,253,258,30,12,Mute);
                SupplyFooter(tree,"只读取当前星球的数据");return;
            }
            var plan=FeedPlan();
            if(plan==null){Center(tree,"请先检查目标产量",10,193,256,36,14,Mute);return;}
            var craft=new CraftPlan(planner,plan,lineUi.Product,lineUi.LastSources);
            var items=craft.Items.Values.Where(q=>!q.Final&&(q.Made||q.IsInput)).OrderBy(q=>q.Item).ToList();
            Label(tree,"需求 / 可接 / 缺口    ·    每分钟",12,79,250,25,12,Ice);
            Label(tree,"供应点有货时，按实产减实耗估算",12,103,254,23,12,Mute);
            Rows(tree,"supply",10,132,257,366,items.Count,73,(row,i)=>{
                var item=items[i];int id=item.Item;var f=Local(id);
                double need=plan.Required(id),gap=f.Gap(need);
                float w=row.sizeDelta.x;var r=Round(row,0,0,w,68,i%2==0?Strip:Side,6);
                r.GetComponent<Image>().raycastTarget=true;
                Icon(r,id,5,5,18);
                Label(r,World.Name(id),27,1,w-112,25,13,Ice);
                string status=item.Source.IsMining?"直采":item.IsInput?(f.Covers(need)?"本星":"外供"):
                    f.Covers(need)?"可外供":f.Available>0?"部分可接":"自制";
                Right(r,status,w-88,1,78,23,12,f.Covers(need)?Teal:Blue);
                Label(r,CompactRate(need)+"  /  "+CompactRate(f.Available)+"  /  "+CompactRate(gap),9,22,w-12,23,12,gap>.000001?Gold:Teal);
                string actual=f.Measured?"产 "+CompactRate(f.Made)+"   耗 "+CompactRate(f.Used):"暂无产耗记录";
                if(f.Net>0&&f.Stock==0)actual+="   无货源";
                Label(r,actual,9,43,w-86,22,11,Mute);
                if(Changeable(item,plan)&&desk.Return==null&&gap>1e-7&&planner.Get(id)!=null)
                    ButtonAt(r,f.Available>0?"补差额":"补产",w-70,41,63,23,()=>StartFeeder(id,need,f),1,12);
                DataHint(r,delegate{
                    var info=new HintInfo{Item=id,Title=World.Name(id),Status=status};
                    info.Add("名义产 / 耗",Num(f.Nominal)+" / "+Num(f.NominalUse));
                    info.Add("实际净余",f.Measured?Num(f.Made-f.Used)+" / 分":"未知");
                    info.Add("库存",f.Measured?Num(f.Inventory):"未知");
                    info.Add("供应点存货",Num(f.Stock));
                    return info;
                });
            },false);
            if(items.Count==0)Center(tree,"当前没有需要接入的材料",12,204,252,36,13,Mute);
            int count=plan.Supply.Count(p=>Local(p.Key).Covers(p.Value));
            Label(tree,count>0?"本星可供 "+count+" 种，需接入物流":"未找到余量充足的供料点",12,509,252,34,12,count>0?Teal:Mute);
            SupplyFooter(tree,"悬停查看名义产能与库存，需核对物流");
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
                lineUi.Tab=PlanTab.Preview;lineUi.RouteTab=fraction?0:1;lineUi.HideRoute=false;
                rateField.text=rate;Top("route");Top("supply");Schedule();
                if(connect)Alert("主线已设外供 "+World.Name(id)+"，请用传送带或物流站接入补产图。");
            };
            notice="";Footer();
            ResetInlets();lineUi.LastSources.Clear();lineUi.WideRoute=false;
            desk.Feeder=id;desk.Minimum=(int)Math.Ceiling(gap-1e-8);desk.Before=null;lineUi.Product=id;
            desk.Split="本星 "+CompactRate(localFeed.Available)+" + 需补 "+CompactRate(desk.Minimum)+" / 分，保存后用带或塔接回主线";
            lineUi.Folded.Clear();lineUi.Tab=PlanTab.Preview;lineUi.Detail=LogisticsDetail.None;
            lineUi.RouteTab=0;lineUi.Seconds=false;planner.External.Remove(id);
            if(fraction){
                manualLoop=115;planner.Choices.Remove(id);desk.Inside.Remove(GameIds.Hydrogen);
                desk.Split="氢分馏专线 · 保存后返回主线，重氢将作为外供入口";
            }
            rateField.text=RateInput.Show(gap,false);
            Top("route");Top("materials");Top("intakes");Schedule();
        }
    }
}
