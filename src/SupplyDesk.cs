using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class SupplyDesk {
            internal Dictionary<int,LocalFeed> Local=new Dictionary<int,LocalFeed>();
            internal bool Loaded,Online,Running;
            internal string TimeLabel="";
            internal int Generation;
            internal FeedComparison Pending,Comparison;
            internal HashSet<int> Before;
            internal Action<bool> Return;
            internal string Split="";
            internal int Feeder,Minimum;
            internal FlowResult Traced;
            internal Dictionary<int,LoadInfo> Tracks;
        }
        readonly SupplyDesk desk=new SupplyDesk();

        void InvalidateComparison(){
            Interlocked.Increment(ref desk.Generation);
            lock(lineUi.PendingLock)desk.Pending=null;
            desk.Comparison=null;desk.Running=false;
            desk.Traced=null;desk.Tracks=null;
        }
        void ClearSupplyContext(){
            InvalidateComparison();
            desk.Loaded=desk.Online=false;
            desk.Local=new Dictionary<int,LocalFeed>();
            desk.Before=null;desk.Return=null;desk.Feeder=0;desk.Split="";
            lineUi.FocusItem=0;lineUi.RouteTab=0;
            Top("supply");Top("compareFeeds");
        }
        LocalFeed Local(int id){
            LocalFeed item;
            return desk.Local.TryGetValue(id,out item)?item:new LocalFeed();
        }
        // Use a fresh dictionary every time. Workers only read the old snapshot.
        void ReadSupply(){
            InvalidateComparison();
            desk.Loaded=true;desk.Online=false;desk.Local=new Dictionary<int,LocalFeed>();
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
            lineUi.RouteTab=index;
            if(index>0)ReadSupply();else InvalidateComparison();
            Top("supply");Top("compareFeeds");Dirty();
        }
        void SupplyTick(){
            if(lineUi.HideRoute||lineUi.RouteTab==0)return;
            if(!desk.Loaded)ReadSupply();
            if(lineUi.RouteTab!=1)return;
            lock(lineUi.PendingLock){
                if(desk.Pending!=null){
                    desk.Comparison=desk.Pending;desk.Pending=null;desk.Running=false;Dirty();
                }
            }
            var model=lineUi.PreviewModel;
            if(desk.Running||desk.Comparison!=null||model==null||lineUi.Displayed==null||
                !lineUi.Displayed.Complete||lineUi.LoopRecipe>0||lineUi.Fractionate)return;
            var feeds=desk.Local;
            var ids=FeedComparison.Shortlist(planner,SpecialTheoretical(model.PerMinute),model.Product,feeds);
            if(ids.Length==0){desk.Comparison=new FeedComparison();Dirty();return;}
            int generation=desk.Generation;
            desk.Running=true;
            ThreadPool.QueueUserWorkItem(delegate(object ignored){
                FeedComparison answer;
                try{
                    answer=FeedComparison.Compare(model,ids,feeds,()=>Thread.VolatileRead(ref desk.Generation)!=generation);
                }catch(Exception){answer=new FeedComparison{Error="比较未完成，请重试或调整产量"};}
                lock(lineUi.PendingLock)if(generation==desk.Generation)desk.Pending=answer;
            });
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
            if(lineUi.FocusItem==0||!lineUi.Displayed.Complete||pick.Trial.Load.Count>0)return pick.Trial.Load;
            if(desk.Traced!=pick.Trial){
                var model=lineUi.PreviewModel;
                if(!pick.IsFractionator&&pick.LoopRecipe==0&&model.Chain!=null)
                    desk.Tracks=pick.Forecast(model.Chain,lineUi.Displayed.Equipment,null,true).Load;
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
                (!World.Playing||World.Fits(lineUi.Displayed.Pick.Parts));
        }
        void FocusRoute(int id){
            lineUi.FocusItem=lineUi.FocusItem==id?0:id;
            lineUi.Tab=PlanTab.Preview;lineUi.Detail=LogisticsDetail.None;Dirty();
        }
        string RouteHint(Plan plan,int id){
            Line stage;
            string tip=World.Name(id)+" 合计 "+Num(plan.Required(id))+"/分";
            if(plan.Steps.TryGetValue(id,out stage)){
                tip+="    ·    "+World.RecipeName(stage.Formula.Id)+"    ·    "+World.Name(stage.Machine.Id)+" × "+Num(stage.Count)+"    "+Num(Math.Round(stage.MW,2))+" MW（理论）";
                if(HasLayout&&lineUi.Displayed.Pick.Units.ContainsKey(id))
                    tip+="    ·    图内 "+lineUi.Displayed.Pick.Units[id].Count+" 台";
            }
            return tip;
        }
        void FocusButton(RectTransform host,int id,int x,int y,int size){
            var button=Round(host,x,y,size,size,lineUi.FocusItem==id?Teal:Ink,5);
            Icon(button,id,1,1,size-2);ActionOn(button,()=>FocusRoute(id));
        }
        void RememberFeeds(){desk.Before=new HashSet<int>(planner.External);}
        void UndoFeeds(){
            if(desk.Before==null)return;
            planner.External.Clear();planner.External.UnionWith(desk.Before);desk.Before=null;
            notice="";Footer();
            lineUi.Folded.Clear();Top("route");Schedule();
        }
        void UseOption(FeedOption item){
            if(desk.Comparison==null||!desk.Comparison.Results.Contains(item))return;
            RememberFeeds();planner.External.UnionWith(item.Imports.Keys);
            lineUi.Folded.Clear();lineUi.RouteTab=0;lineUi.Tab=PlanTab.Preview;
            Top("route");Schedule();Alert("已按方案外接，请确保连续供料。可在路线底部撤销。");
        }
        static string Difference(double value,string suffix){
            return (value>0?"+":"")+Num(value)+suffix;
        }
        void Recommendations(RectTransform tree,bool special){
            var result=desk.Comparison;
            bool baseline=HasLayout&&lineUi.Displayed.Complete;
            var before=baseline?lineUi.Displayed.Pick:null;
            ButtonAt(tree,"重新比较",184,49,81,27,delegate{SupplyTab(1);},1,12);
            Label(tree,desk.Online?"优先本星余量充足的方案":"按当前布局偏好排序",13,48,171,28,12,Mute);
            if(special||result==null||result.Results.Count==0){
                string empty=special?"循环配方的供料方式固定":
                    result==null?(lineUi.PreviewModel==null&&lineUi.Invalid!=""?"请先检查目标和设备":desk.Running?"正在试排外接方案…":"等待当前蓝图完成…"):
                    result.Error!=""?result.Error:result.Tested==0?"没有可以外接的自制中间品":"本轮没有达标的外接组合";
                Center(tree,empty,10,194,256,40,14,Ice,true);
                Center(tree,special?"请在预览页切换生产方式":result==null?"按当前产量和设备进行排布":"可尝试改回自制或调整目标",10,232,256,36,12,Mute);
            }else{
                Label(tree,"试排 "+result.Tested+" 组    ·    "+result.Results.Count+" 组达标    ·    "+(baseline?"相对当前图":"显示方案总量"),13,78,251,25,12,Blue);
                Rows(tree,"compareFeeds",10,109,257,441,result.Results.Count,110,(row,i)=>{
                    var o=result.Results[i];float w=row.sizeDelta.x;
                    var card=Round(row,0,0,w,104,i==0?Selected:Strip,8);
                    int k=0;
                    foreach(var p in o.Imports){
                        int x=8+k++*114;Icon(card,p.Key,x,7,18);
                        Label(card,World.Name(p.Key),x+21,3,87,25,12,Ice);
                        Label(card,Num(p.Value)+"/分",x+3,26,105,21,12,Teal);
                    }
                    string machines=baseline?Difference(o.Machines-before.Units.Values.Sum(q=>q.Count)," 台"):o.Machines+" 台";
                    string pieces=baseline?Difference(o.Parts-before.Parts," 件"):o.Parts+" 件";
                    string area=baseline?Difference(o.Area-before.Area," 格"):o.Area+" 格";
                    string power=baseline?Difference(Math.Round(o.MW-before.Power,2)," MW"):Num(Math.Round(o.MW,2))+" MW";
                    Label(card,machines+"   "+pieces+"   "+area+"   "+power,10,45,w-17,25,12,Ice);
                    string state=o.Supplied?"本星余量足":desk.Online?"需另备供料":"需外部供料";
                    if(o.Missing>0)state+="  缺 "+o.Missing+" 件";
                    if(o.Warnings>0)state+="  有限制";
                    Label(card,state,10,72,w-87,24,12,o.Supplied?Teal:Gold);
                    ButtonAt(card,"应用",w-66,70,58,26,()=>UseOption(o),1,12);
                    card.GetComponent<Image>().raycastTarget=true;
                    HintOn(card,"预计出货 "+Num(o.Output)+"/分   ·   "+o.Machines+" 台   "+o.Parts+" 件   "+o.Area+" 格   "+Num(o.MW)+" MW   ·   "+
                        String.Join("   ",o.Imports.Select(p=>World.Name(p.Key)+" 需 "+Num(p.Value)+"/分"+(desk.Online?"，本星可接 "+Num(Local(p.Key).Available):"")).ToArray()));
                },false);
            }
            SupplyFooter(tree,"仅比较新增外接的单项及两项组合");
        }
        void SupplyFooter(RectTransform tree,string message){
            Tile(tree,12,555,252,1,LineC);
            if(desk.Before!=null)ButtonAt(tree,"撤销外接",177,562,86,26,UndoFeeds,1,12);
            Label(tree,desk.Before==null?message:"已调整供料方式",13,560,desk.Before==null?251:158,30,12,Mute);
        }
        // Work from the rounded blueprint target, even when the rate field
        // contains a fractional value or an expression in items/second.
        Plan FeedPlan(){
            double goal;if(!Goal(out goal))return null;
            return SpecialTheoretical(Math.Max(1,Math.Ceiling(goal-1e-8)));
        }
        void MatchSupplies(){
            ReadSupply();
            if(!desk.Online){Alert("请进入有工厂的星球后再接入供货");Dirty();return;}
            var plan=FeedPlan();
            if(plan==null){Alert("请先检查产量");Dirty();return;}
            var picked=FeedComparison.Match(planner,plan,lineUi.Product,desk.Local);
            if(picked.Count==0){Alert("没有余量足够且有供应库存的中间品");Dirty();return;}
            RememberFeeds();planner.External.UnionWith(picked);
            lineUi.Folded.Clear();Schedule();
            Alert("已外接 "+picked.Count+" 种材料，请核对实际运输能力。");
        }
        void LocalSupplies(RectTransform tree){
            ButtonAt(tree,"刷新",199,48,65,28,delegate{SupplyTab(2);},1,12);
            Label(tree,desk.Online?"近一分钟  ·  "+desk.TimeLabel:"本星生产统计",13,47,182,30,12,Blue);
            if(!desk.Online){
                Center(tree,"进入存档后读取本星产能",10,187,256,40,15,Ice,true);
                Center(tree,"记录实际产耗、可接余量与缺口",9,228,258,31,12,Mute);
                Center(tree,"主菜单可先试排外接方案",9,253,258,30,12,Mute);
                ButtonAt(tree,"查看外接推荐",66,311,144,33,()=>SupplyTab(1),1,13);
                SupplyFooter(tree,"只读取当前星球的数据");return;
            }
            var plan=FeedPlan();
            if(plan==null){Center(tree,"请先检查目标产量",10,193,256,36,14,Mute);return;}
            var items=planner.Route(plan,lineUi.Product).Where(q=>!q.Return&&q.Item!=lineUi.Product&&plan.Required(q.Item)>0)
                .GroupBy(q=>q.Item).Select(g=>g.First()).ToList();
            Label(tree,"需求 / 可接 / 缺口    ·    每分钟",12,79,250,25,12,Ice);
            Label(tree,"供应点有货时，按实产减实耗估算",12,103,254,23,12,Mute);
            Rows(tree,"supply",10,132,257,366,items.Count,73,(row,i)=>{
                var edge=items[i];int id=edge.Item;var f=Local(id);
                double need=plan.Required(id),gap=f.Gap(need);
                float w=row.sizeDelta.x;var r=Round(row,0,0,w,68,i%2==0?Strip:Side,6);
                r.GetComponent<Image>().raycastTarget=true;
                Icon(r,id,5,5,18);
                Label(r,World.Name(id),27,1,w-112,25,13,Ice);
                string status=edge.External?"已外接":!edge.Toggle?"外供":f.Covers(need)?"可外接":f.Available>0?"部分可接":"自制";
                Right(r,status,w-88,1,78,23,12,f.Covers(need)?Teal:Blue);
                Label(r,CompactRate(need)+"  /  "+CompactRate(f.Available)+"  /  "+CompactRate(gap),9,22,w-12,23,12,gap>.000001?Gold:Teal);
                string actual=f.Measured?"产 "+CompactRate(f.Made)+"   耗 "+CompactRate(f.Used):"暂无产耗记录";
                if(f.Net>0&&f.Stock==0)actual+="   无货源";
                Label(r,actual,9,43,w-86,22,11,Mute);
                if(edge.Toggle&&desk.Return==null&&gap>1e-7&&planner.Get(id)!=null)
                    ButtonAt(r,f.Available>0?"补差额":"补产",w-70,41,63,23,()=>StartFeeder(id,need,f),1,12);
                else if(edge.Toggle){
                    ButtonAt(r,edge.External?"改自制":"外接",w-70,41,63,23,delegate{
                        RememberFeeds();if(!planner.External.Remove(id))planner.External.Add(id);Schedule();
                    },1,12);
                }
                HintOn(r,World.Name(id)+"    ·    设备名义产 / 耗 "+Num(f.Nominal)+" / "+Num(f.NominalUse)+
                    "    ·    实际净余 "+(f.Measured?Num(f.Made-f.Used):"未知")+"/分    ·    库存 "+Num(f.Inventory)+"    ·    供应点存货 "+Num(f.Stock));
            },false);
            if(items.Count==0)Center(tree,"当前没有需要接入的材料",12,204,252,36,13,Mute);
            ButtonAt(tree,"一键外接余量充足的材料",12,509,252,34,MatchSupplies,1,13);
            SupplyFooter(tree,"悬停查看名义产能与库存，需核对物流");
        }

        // Keep two independently saveable blueprints. Returning restores the
        // exact parent settings even if equipment was changed on the feeder.
        void StartFeeder(int id,double need,LocalFeed localFeed){
            if(desk.Return!=null||id==lineUi.Product||planner.Get(id)==null)return;
            if(!Here(lineUi.CalcSession)||lineUi.CalcLocation!=Location()){Alert("星球已变化，请刷新本星产能");return;}
            double gap=localFeed.Gap(need);if(gap<1e-7)return;
            if(gap>10000.0000001){Alert("补产超过单图上限，请先拆分主线目标");return;}
            int product=lineUi.Product,grade=lineUi.CalcGrade,spray=planner.Spray,tier=planner.Tier;
            int priority=lineUi.CalcPriority,grid=lineUi.CalcGrid,belt=lineUi.CalcBelt,arm=lineUi.CalcArm,routing=lineUi.CalcRouting,outlet=lineUi.CalcOutlet;
            int form=lineUi.FormMode,width=lineUi.SiteW,height=lineUi.SiteH,station=lineUi.StationMode,side=lineUi.DockSide,stack=lineUi.DockStack;
            bool seconds=lineUi.Seconds,coat=lineUi.CoatFeed,reverse=lineUi.ReverseLine,history=lineUi.LikeHistory,warper=lineUi.DockWarper;
            var choices=new Dictionary<int,int>(planner.Choices);var byType=new Dictionary<int,int>(planner.ByType);
            var byProduct=new Dictionary<int,int>(planner.ByProduct);var trades=new Dictionary<int,int>(lineUi.Trades);
            var folded=new HashSet<int>(lineUi.Folded);var previous=desk.Before;
            var feeds=new HashSet<int>(planner.External);string rate=rateField.text;
            desk.Return=connect=>{
                desk.Return=null;desk.Split="";desk.Feeder=0;
                lineUi.Product=product;lineUi.Seconds=seconds;lineUi.LoopRecipe=0;lineUi.Fractionate=false;
                lineUi.CalcPriority=priority;lineUi.CalcGrid=grid;lineUi.CalcBelt=belt;lineUi.CalcArm=arm;
                lineUi.CalcRouting=routing;lineUi.CalcOutlet=outlet;lineUi.FormMode=form;lineUi.SiteW=width;lineUi.SiteH=height;
                lineUi.StationMode=station;lineUi.DockSide=side;lineUi.DockStack=stack;lineUi.CoatFeed=coat;
                lineUi.ReverseLine=reverse;lineUi.LikeHistory=history;lineUi.DockWarper=warper;
                ApplyGrade(grade);planner.Spray=spray;planner.Tier=tier;
                planner.Choices=choices;planner.ByType=byType;planner.ByProduct=byProduct;
                lineUi.Trades.Clear();foreach(var q in trades)lineUi.Trades.Add(q.Key,q.Value);
                planner.External.Clear();planner.External.UnionWith(feeds);desk.Before=previous;
                if(connect&&planner.External.Add(id))desk.Before=feeds;
                lineUi.Folded.Clear();lineUi.Folded.UnionWith(folded);
                lineUi.Tab=PlanTab.Preview;lineUi.RouteTab=2;lineUi.HideRoute=false;
                rateField.text=rate;Top("route");Top("supply");Schedule();
                if(connect)Alert("主线已外接 "+World.Name(id)+"，请用传送带或物流站接入补产图。");
            };
            notice="";Footer();
            desk.Feeder=id;desk.Minimum=(int)Math.Ceiling(gap-1e-8);desk.Before=null;lineUi.Product=id;
            desk.Split="本星 "+CompactRate(localFeed.Available)+" + 需补 "+CompactRate(desk.Minimum)+" / 分，保存后用带或塔接回主线";
            lineUi.Folded.Clear();lineUi.Tab=PlanTab.Preview;lineUi.Detail=LogisticsDetail.None;
            lineUi.RouteTab=0;lineUi.Seconds=false;planner.External.Remove(id);
            rateField.text=Math.Ceiling(gap-1e-8).ToString(CultureInfo.InvariantCulture);
            Top("route");Top("materials");Top("intakes");Schedule();
        }
    }
}
