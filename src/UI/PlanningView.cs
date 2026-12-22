using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        static readonly int[] targets={2,6,12};
        int goalIndex,stagePage;
        bool borrowLocal,canBorrow;
        string planIssue="";
        PlantBalance local;
        SupplyChain chain;
        ChainSheets sheets;
        readonly HashSet<int> buy=new HashSet<int>();

        // One read-only scan when opening the page or explicitly refreshing.
        // Estimate unallocated nominal production, not live inventory or guaranteed supply.
        PlantBalance ReadPlanet() {
            var stock=new PlantBalance();
            foreach(int ignored in SamplePlanet(stock)){}
            return stock;
        }
        IEnumerable<int> SamplePlanet(PlantBalance stock){
            var f=World.Playing && GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            canBorrow=f!=null&&f.factorySystem!=null;
            if(!canBorrow)yield break;
            var types=planner.Recipes.Values.SelectMany(v=>v).Concat(planner.Loops.Values).GroupBy(q=>q.Id).ToDictionary(q=>q.Key,q=>q.First());
            var system=f.factorySystem;
            var speeds=planner.Machines.Values.SelectMany(q=>q).GroupBy(m=>m.Id).ToDictionary(q=>q.Key,q=>q.First().Speed);
            Action<int,int> register=delegate(int entity,int recipe) {
                if(entity<1 || entity>=f.entityCursor || f.entityPool[entity].id!=entity)return;
                Formula form;double speed;
                if(recipe>0 && types.TryGetValue(recipe,out form)&&speeds.TryGetValue(f.entityPool[entity].protoId,out speed))stock.Count(form,speed);
            };
            for(int i=1;i<system.assemblerCursor;i++) {
                yield return 0;
                var a=system.assemblerPool[i];if(a.id==i)register(a.entityId,a.recipeId);
            }
            for(int i=1;i<system.labCursor;i++) {
                yield return 0;
                var a=system.labPool[i];if(a.id==i&&!a.researchMode)register(a.entityId,a.recipeId);
            }
            if(f.transport!=null)for(int i=1;i<f.transport.dispenserCursor;i++){
                yield return 0;
                var d=f.transport.dispenserPool[i];
                if(d==null||d.id!=i||FactoryScan.Power(f,d.pcId)<.94||d.storageMode!=EStorageDeliveryMode.Supply||d.filter<=0||d.storage==null)continue;
                int amount;stock.Stores.TryGetValue(d.filter,out amount);
                stock.Stores[d.filter]=amount+d.storage.GetItemCount(d.filter);
            }
        }
        void OpenPlanning(){OpenOrder(null);}
        void OpenOrder(PlanSpec restored){
            if(!lineUi.FactoryMode){
                // Restore material choices for integrated shops only. Recheck
                // local availability and unlocked recipes in the current save.
                ResetFactory();mallUi.MallMode=1;mallUi.MallShape=mallUi.MallFeed=0;
                mallUi.ExternalSender=false;
                mallUi.Refill=true;mallUi.RateTargets=new Dictionary<int,double>();
                borrowLocal=false;mallUi.Confirmed.Clear();
                if(restored!=null){
                    buy.Clear();ResetShopRoute();
                    shopGear=ShopGear.Restore(restored);
                }else{
                    // An ingredient that has become a shelf product cannot stay an inlet.
                    buy.ExceptWith(mallUi.Basket.Keys);shopSelf.ExceptWith(mallUi.Basket.Keys);
                    foreach(int target in mallUi.Basket.Keys){shopRecipes.Remove(target);shopPorts.Remove(target);}
                    shopUndo=null;shopFocus=0;
                }
                if(restored!=null&&restored.Choice.Length==3&&"89".Contains(restored.Choice[2])){
                    wideShopTowers=restored.Narrow;
                    shopMode=restored.Dock>0?restored.Dock+3:restored.Mode==2?3:restored.Feed;
                    buy.UnionWith(restored.Buy);
                    foreach(var p in restored.Ports)shopPorts[p.Key]=p.Value;
                    shopSelf.UnionWith(restored.Recipes.Keys.Except(buy));
                    foreach(var pair in restored.ShopRecipes){
                        if(ShopPlanner.CanSelectRecipe(pair.Key)&&!mallUi.Basket.ContainsKey(pair.Key)&&
                            planner.HasIngredientChoices(pair.Key)&&
                            planner.Recipes[pair.Key].Any(f=>f.Id==pair.Value&&IngredientRestriction(pair.Key,f,true)==""))
                            shopRecipes.Add(pair.Key,pair.Value);
                    }
                }
                foreach(int id in mallUi.Basket.Keys.ToArray())mallUi.Basket[id]=1;
            }
            CheckPlace();savedRevision="";Top("goals");
            ComputePlan(true);Go(Page.Goals);
            if(!lineUi.FactoryMode&&restored!=null&&restored.ShopRecipes.Count>shopRecipes.Count)
                Alert("有 "+(restored.ShopRecipes.Count-shopRecipes.Count)+" 个子配方当前不可用，已改用自动配方。");
        }
        void ComputePlan(bool refresh=false){
            CancelGoalSearch();planIssue="";shopResult=null;chain=null;sheets=null;mallUi.Choices.Clear();
            stagePage=0;
            try {
                if(AtWorkspace&&MallGoals&&!PrepareShop())return;
                CheckPlace();
                if(!AtWorkspace&&(refresh||local==null||!lineUi.FactoryMode))local=ReadPlanet();
                var s=Snapshot(mallUi.MallMode,mallUi.MallTier);
                ConfigureFactory(s);
                FreezeStock(s);
                s.Shape=mallUi.MallShape;s.Feed=mallUi.MallFeed;
                if(!lineUi.FactoryMode){
                    s.IntegratedMall=s.Factory=s.Single=true;
                    s.Tier=0;s.BeltTier=shopGear.Belt;s.ArmTier=shopGear.Arm;
                    s.ShopMachines=new Dictionary<int,int>(shopGear.Machines);
                    s.Narrow=wideShopTowers;
                    s.Mode=1;s.Shape=s.Feed=0;
                }
                if(s.Spray>0&&!World.Item(GameIds.Proliferator(lineUi.LineGrade)))throw new InvalidOperationException("这一级增产剂还未解锁，请返回计算器更换等级。");
                if(mallUi.MallShape==3){s.Feed=2;s.Mode=1;}
                local.Confirmed.Clear();
                local.Confirmed.UnionWith(mallUi.Confirmed);
                bool trio=mallUi.Basket.Count==3&&mallUi.Basket.ContainsKey(GameIds.AssemblerI)&&mallUi.Basket.ContainsKey(GameIds.SorterI)&&mallUi.Basket.ContainsKey(GameIds.BeltI);
                foreach(var kv in mallUi.Basket){
                    if(mallUi.Refill)s.Limits[kv.Key]=(int)TargetFor(kv.Key,true);
                    else s.Rates[kv.Key]=TargetFor(kv.Key,false);
                }
                if(s.Single&&mallUi.Basket.Count==1&&(s.Fractionate&&mallUi.Basket.ContainsKey(GameIds.Deuterium)||s.LoopRecipe>0&&planner.Loops.ContainsKey(s.LoopRecipe))){
                    int prod=mallUi.Basket.Keys.First();
                    double goal=TargetFor(prod,false);
                    var special=s.Fractionate&&prod==GameIds.Deuterium?
                        ChainSheets.FractionateOne(s,goal):
                        ChainSheets.LoopOne(planner,s,planner.Loops[s.LoopRecipe],prod,goal,ProductionKind);
                    lineUi.ActiveStock=s;
                    mallUi.Choices=new List<ChainSheets>{special};
                    sheets=special;
                    Dirty();return;
                }
                if(s.IntegratedMall){
                    var factory=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
                    shopFeeds=AtWorkspace?sampledFeeds:factory==null?new Dictionary<int,LocalFeed>():CollectFeeds(factory,local,Stats(factory));
                    PlanShop(s,trio);
                    Dirty();return;
                }
                // An edited single-page goal may need multiple pages, and
                // a smaller saved tower plan may now fit on one. Run the
                // same capacity checks as the live planner off the UI thread.
                if(s.Single&&mallUi.Basket.Count==1&&mallUi.Basket.Values.First()==1&&!(borrowLocal&&canBorrow)){
                    int id=mallUi.Basket.Keys.First();
                    if(!PreferCompactPages(id,s.Rates[id]))compactPageProduct=0;
                    var order=new Dictionary<int,int>(ranks);
                    s.Pattern=item=>order.ContainsKey(item)?order[item]:10000+item;
                    s.MachineIds=new Dictionary<int,int>(s.MachineIds);
                    s.RecipeIds=new Dictionary<int,int>(s.RecipeIds);
                    var factoryPlan=new AutoPlan{Recipes=FreezePlanner(s),Family=ProductionKind,Product=id,
                        PerMinute=s.Rates[id],Outside=new HashSet<int>(buy),Stock=s};
                    goalSearch=new GoalSearch{Factory=factoryPlan};
                    System.Threading.ThreadPool.QueueUserWorkItem(goalSearch.Run);
                    Dirty();return;
                }
                chain=new SupplyChain(planner,s,ProductionKind,mallUi.Basket,mallUi.Refill?2:targets[goalIndex],buy,local,borrowLocal&&canBorrow);
                if(chain.Active.Any(n=>n.Borrow>0&&mallUi.Confirmed.Contains(n.Id)&&(!local.Stores.ContainsKey(n.Id)||local.Stores[n.Id]<=0))){
                    if(mallUi.MallMode==2)throw new InvalidOperationException("手动接带的余量需选择传送带，或取消确认并接好供货箱。");
                    s.Mode=1;
                }
                lineUi.ActiveStock=s;mallUi.Choices=ChainSheets.Compare(chain,s);
                if(!s.Single&&lineUi.FactoryMode&&lineUi.PlanVariant==0&&!mallUi.Refill&&chain.Steps.Sum(n=>n.Machines.Count)<=140&&mallUi.MallShape==0){
                    var fast=s.Fresh();fast.Variant=18;fast.Shape=1;fast.LabDepth=1;
                    try{mallUi.Choices.AddRange(ChainSheets.Compare(chain,fast));}catch(InvalidOperationException){}
                    foreach(var set in mallUi.Choices)set.Trial=set.Forecast(chain,s);
                    sheets=AutoPlan.Recommend(mallUi.Choices,s.Limit,s.Weights);
                }else sheets=mallUi.Choices[0];
            } catch(Exception ex){
                planIssue=ex.Message;
                if(!(ex is InvalidOperationException))Logger.LogWarning("Planning: "+ex);
            }
            Dirty();
        }
        void PlanShop(Stock s,bool trio){
            // Size upstream equipment, never throttle the actual machines.
            // Only consider smaller allocations when the blueprint won't fit.
            double[] speeds=trio?new[]{6.0}:new[]{1.0,.5,.25};
            // Capture game-owned data before handing off to the planning
            // thread. No Unity objects or mutable selection state escape.
            var known=planner.KnownRecipes(World.Known);
            var recipes=new Planner{Recipes=planner.Recipes,Machines=planner.Machines,Known=known.Contains};
            foreach(var loop in planner.Loops)recipes.Loops.Add(loop.Key,loop.Value);
            var orders=new Dictionary<int,int>(mallUi.Basket);
            s.RecipeIds=new Dictionary<int,int>(shopRecipes);
            var outside=new HashSet<int>(buy);
            if(shopPorts.Count>0){
                s.Inlets=new InletPolicy(shopPorts,30);
                s.CourierMaxAngle=World.Playing?GameMain.history.dispenserDeliveryMaxAngle:180;
            }
            var inside=AtWorkspace?workspace.IndependentInputs(true,shopSelf,new HashSet<int>(outside.Concat(shopPorts.Keys))):new HashSet<int>(shopSelf);
            var localFeeds=shopFeeds;
            bool automatic=shopMode==0;
            int[] modes=ShopModes(s).ToArray();
            var work=new ShopSearch{Ticket=AtWorkspace?shopTicket:null};
            work.Build=stop=>BuildShop(recipes,s,orders,speeds,modes,automatic,outside,inside,localFeeds,stop);
            shopSearch=work;
            lineUi.ActiveStock=s;
            System.Threading.ThreadPool.QueueUserWorkItem(work.Run);
        }
        static ShopPlan BuildShop(Planner planner,Stock s,Dictionary<int,int> orders,double[] speeds,
            int[] modes,bool automatic,HashSet<int> outside,HashSet<int> inside,Dictionary<int,LocalFeed> local,Func<bool> stop){
            ShopPlan chosen=null;
            string issue="";
            foreach(int mode in modes){
                if(stop())throw new OperationCanceledException();
                var candidateStock=s.Fresh();
                candidateStock.Mode=mode==3?2:1;
                candidateStock.ShopBoundary=mode==0?0:mode==1?1:2;
                candidateStock.Dock=mode>=4?mode-3:0;
                for(int i=0;i<speeds.Length;i++){
                    try{
                        var candidate=new ShopPlanner(planner,candidateStock,ProductionKind,orders,speeds[i],outside,inside,local).ChooseBus(stop);
                        if(automatic&&mode>=3){
                            var layout=candidate.Layout;
                            int needed=mode!=3?layout.Docks:layout.ShopPorts.Count==0?
                                layout.Layouts.Strips[0].Feeds.Length:layout.ShopPorts.Values.Count(k=>k==InletKind.Box);
                            if(s.Bag(ShopDevice(mode))<needed)break;
                        }
                        bool fits=s.Limit<=0||candidate.Layout.Parts<=s.Limit;
                        bool previous=chosen!=null&&(s.Limit<=0||chosen.Layout.Parts<=s.Limit);
                        if(chosen==null||fits&&!previous||fits&&previous&&ShopPlanner.CompareService(candidate,chosen)<0||
                            !fits&&!previous&&candidate.Layout.Parts<chosen.Layout.Parts)chosen=candidate;
                        if(fits)break;
                    }catch(ShopPlanner.PageLimit ex){
                        // Try the next equipment count with the same recipes and bin targets.
                        issue=ex.Message;
                        if(s.Limits.Count==0)break;
                    }catch(InvalidOperationException ex){issue=ex.Message;break;}
                }
                if(chosen!=null&&(s.Limit<=0||chosen.Layout.Parts<=s.Limit)&&
                    (ShopPlanner.Prompt(chosen)||ShopPlanner.ServedStarter(chosen)))break;
            }
            if(chosen==null)throw new InvalidOperationException(issue==""?"无法生成完整的一体超市":issue);
            if(stop())throw new OperationCanceledException();
            chosen=ShopPlanner.Refit(chosen,stop);
            chosen.Layout.Trial=chosen.Service??chosen.Layout.Forecast(chosen.Chain,chosen.Stock,stop);
            return chosen;
        }
        void ShowShop(ShopPlan chosen){
            shopResult=chosen;chain=chosen.Chain;sheets=chosen.Layout;
            shopKinds=new HashSet<int>(chain.Steps.Select(n=>n.Kind));
            mallUi.Choices.Clear();mallUi.Choices.Add(sheets);lineUi.ActiveStock=chosen.Stock;
        }
        static string SafeName(string s) {
            foreach(char c in System.IO.Path.GetInvalidFileNameChars())s=s.Replace(c,'_');
            return s;
        }
        void ShopInlets(StripInfo row){
            bool batch=row.Form==8;
            var bp=sheets.Layouts.Pages[stagePage];
            var heads=bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId)&&
                b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]>0)
                .OrderByDescending(b=>b.localOffset_y).ToArray();
            bool old=sheets.ShopPorts.Count==0&&!sheets.TowerIn&&!sheets.Bots&&heads.Length>row.Feeds.Length;
            int count=old?heads.Length:row.Feeds.Length;
            bool exact=count==row.InletQuantities.Count;
            string channel=sheets.TowerIn?"需求槽":sheets.Bots?"需求箱":"入口";
            string unit=batch?" 件":" / 分";
            bool rawBatch=batch&&!old&&shopResult!=null&&shopResult.Layout==sheets&&row.Feeds.Any(ShopPlanner.Raw);
            Section("进料明细",batch?"按本批备货量":"按每分钟目标");
            string note=ShopMixed?ShopPortSummary()+"    按各行标注接料，配送箱需同星供货，物流塔需配置运输。":old?"旧图保留原有带头，重新规划可合并入口":sheets.TowerIn?
                "物流塔已设为需求，在供货端设置供应并配备运输机":sheets.Bots?
                "每种材料一个配送箱，需同星供货并配备配送运输机":"按带头图标接入，每种原料只有一个入口";
            Label(body,note,33,70,805,34,14,Blue);
            Rows(body,"ports",32,113,840,335,count,33,(host,i)=>{
                int id=old?heads[i].parameters[0]:row.Feeds[i];
                var port=old?heads[i]:heads.FirstOrDefault(h=>h.parameters[0]==id);
                double qty=exact?row.InletQuantities[i]:batch&&port!=null?port.parameters[1]:PlantBalance.At(row.InputRates,id);
                var line=Round(host,0,0,host.sizeDelta.x,30,RowTone(i),6);
                Label(line,ShopMixed?ShopChannel(id):channel+" "+(i+1),12,0,90,30,13,Mute);
                Icon(line,id,106,4,22);Label(line,World.Name(id),137,0,221,30,14,Ice);
                if(rawBatch&&port!=null){
                    string side="";
                    if(port.outputObj!=null&&port.localOffset_x!=port.outputObj.localOffset_x)
                        side=port.outputObj.localOffset_x<port.localOffset_x?"右端 · ":"左端 · ";
                    double draw=sheets.ShopDraw(shopResult.Chain,id);
                    Label(line,side+"满负荷 "+Num(draw)+" / 分",360,0,237,30,13,Blue);
                }
                Right(line,(rawBatch?"本批 ":"")+Num(qty)+unit,600,0,196,30,14,Teal,true);
            });
            Label(body,rawBatch?"满负荷按图内设备计算。矿机或进料带供料不足时，后排出货会变慢。请预留周转量。":batch?"按单批生产计算，实际还需预留设备和运输的周转量。":"按目标产量计算，同种进料的消耗已合并。",34,450,828,35,14,Mute);
            Rule();ButtonAt(body,trail.Count>0&&trail.Peek()==Page.Goals?"返回超市":"返回建造",662,516,210,52,Back,2,17);
        }
        void PortsPage(){
            var current=sheets.Layouts.Strips[stagePage];
            if(sheets.IntegratedMall&&(current.Form==8||current.Form==9)){ShopInlets(current);return;}
            Section("本页接线表","第 "+(stagePage+1)+" / "+sheets.Level.Count+" 张");
            var rows=sheets.Layouts.Strips;var row=rows[stagePage];
            var wires=sheets.ModuleWires(stagePage+1);
            if(wires!=null){
                Label(body,"供方 → 需方，每分钟建议量。塔号与配船页一致，槽位和带口从 1 起计。",34,71,830,33,13,Blue);
                Rows(body,"ports",32,116,840,330,wires.Count,33,(host,n)=>{
                    var wire=wires[n];
                    var line=Round(host,0,0,host.sizeDelta.x,30,RowTone(n),5);
                    Icon(line,wire.Item,7,4,22);Label(line,World.Name(wire.Item),38,0,183,30,13,Ice);
                    string from=wire.From==null?"外部输入":wire.From.ToString();
                    string to=wire.To==null?(sheets.Surplus.ContainsKey(wire.Item)?"取走副产物":"成品出货"):wire.To.ToString();
                    Label(line,from+"  →  "+to,224,0,438,30,13,Mute);
                    Right(line,Num(wire.Rate)+" / 分",664,0,146,30,13,Teal);
                });
                Label(body,"同料多口按带头标注比例分摊，实际调度由物流塔决定。请接电、补运输机并取走副产物。",34,451,832,36,14,Mute);
                Rule();Pager(body,stagePage,rows.Count,345,522,212,i=>SetPage(i));
                ButtonAt(body,"返回建造",662,516,210,52,Back,2,17);
                return;
            }
            Label(body,sheets.BeltCopies?"每张都是完整产线。下表为本页每分钟的外接需求。":sheets.Modular?"按本页需求核对物流塔，来自其他页的物料由同星物流运输。":sheets.Bots?"依次核对需求箱、供货箱和配送范围":"按带头图标接料，同种材料的分支按每分钟流量分配",34,71,830,33,13,Blue);
            Rows(body,"ports",32,116,840,330,row.Feeds.Length,33,(host,n)=>{
                int id=row.Feeds[n];
                var line=Round(host,0,0,host.sizeDelta.x,30,RowTone(n),5);
                Icon(line,id,7,4,22);Label(line,World.Name(id),38,0,188,30,13,Ice);
                double rate;bool found=row.InputRates.TryGetValue(id,out rate);
                Label(line,found?Num(rate)+" / 分":"旧图未记用量",244,0,176,30,13,Teal);
                var suppliers=sheets.BeltCopies?new List<int>():Enumerable.Range(0,rows.Count).Where(i=>i!=stagePage&&(sheets.Modular?sheets.Layouts.Pages[i].buildings.Any(b=>Stock.Belts.Contains(b.itemId)&&b.outputObj!=null&&Layout.Tower(b.outputObj.itemId)&&b.parameters[0]==id):rows[i].Orders.Any(q=>q.Product==id))).ToList();
                string via=suppliers.Count==0?"外部输入":"来自第 "+string.Join("、",suppliers.Take(5).Select(i=>(i+1).ToString()).ToArray())+(suppliers.Count>5?" 等":"")+" 张";
                Label(line,via,429,0,229,30,13,Mute);
                double all=rows.Sum(r=>PlantBalance.At(r.InputRates,id));
                Right(line,found&&all>rate+.001?"本页用 "+(100*rate/all).ToString("0.#")+"%":"",659,0,151,30,13,Gold);
            });
            Label(body,sheets.BeltCopies?"每条并行线分别进料、出货，按本页合计和各带首标注供料。":sheets.Modular?"还需接通各页电网、配置对端物流塔和运输机，并持续消耗塔中的副产物。":"按目标平均分配。先让各支路都有料，预留缓冲和回堵空间。外借余量也要接到相应入口。",34,451,832,36,15,Mute);
            Rule();Pager(body,stagePage,rows.Count,345,522,212,i=>SetPage(i));
            ButtonAt(body,"返回建造",662,516,210,52,Back,2,17);
        }
        void StageView(){
            var d=sheets.Layouts;
            var bp=d.Pages[stagePage];var row=d.Strips[stagePage];
            bool mall=sheets.IntegratedMall;
            var goods=mall?"一体超市    "+row.Orders.Select(q=>q.Product).Distinct().Count()+" 种建筑":sheets.Single||sheets.Grouped?World.Name(bp.icon0):string.Join("、",row.Orders.Select(q=>q.Product).Distinct().Select(World.Name).ToArray());
            Section("建造");
            Selector(body,652,13,109,33,"更多",delegate{
                var choices=new List<MenuEntry>();
                if(World.Playing){
                    choices.Add(new MenuEntry("找空地",()=>OpenTerrain(bp)));
                    choices.Add(new MenuEntry("验收",OpenMonitor));
                }
                choices.Add(new MenuEntry(mall?"进料明细":"接线表",delegate{Top("ports");Go(Page.Ports);}));
                choices.Add(new MenuEntry("功耗与配船",delegate{Top("facility");Go(Page.Facilities);}));
                if(trail.Count>0&&trail.Peek()!=Page.Goals)
                    choices.Add(new MenuEntry("调整目标",delegate{StartHome();RestoreIntent(PlanSpec.Parse(job.Spec),true);}));
                if(mall){
                    choices.Add(new MenuEntry("材料明细",delegate{Top("bill");Go(Page.SuiteBill);}));
                    choices.Add(new MenuEntry("保存蓝图",SaveSeries));
                }else if(!sheets.Single){
                    choices.Add(new MenuEntry("材料明细",delegate{Top("bill");Go(Page.SuiteBill);}));
                    choices.Add(new MenuEntry("保存整套",SaveSeries));
                }
                return choices;
            },0,164);
            Title(body,(marked.Contains(stagePage)?"已完成   ":"")+goods,34,92,415,49,18);
            Label(body,bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格    ·    "+bp.buildings.Length+" 件",465,93,208,48,15,Mute);
            if(sheets.OnePlacement)ButtonAt(body,"放大",755,98,114,38,delegate{OpenLarge(bp);},1,15);
            else if(d.Pages.Count==1)Right(body,"可一次铺设",678,98,194,38,15,Teal);
            else Pager(body,stagePage,d.Pages.Count,678,98,194,delegate(int k){SetPage(k);});
            if(sheets.OnePlacement||sheets.Modular)PaintPlan(body,bp,42,153,820,237,false);else DrawMap(bp,sheets.Bots,true);
            bool whole=sheets.Grouped&&d.Pages.Count==1;
            Label(body,mall&&ShopMixed?ShopPortSummary()+"    请按进料明细逐项接入":sheets.Bots?(row.Feeds.Any(sheets.Dispatch.Contains)?"标 ×0 的箱子由上游送货，这里不用放运输机。":"接好电网，供货箱需同星、同物品，并在配送范围内。"):(whole?"外部进料    ":sheets.OnePlacement||sheets.Modular?(sheets.TowerIn?"物流塔需求    ":"按带头图标进料    "):"从上到下    ")+string.Join("、",(whole?sheets.NetInlets.Keys.AsEnumerable():row.Feeds).Select(World.Name).ToArray()),34,399,836,39,16,Ice);
            string status=mall?(sheets.TowerIn?"对端物流塔设为供应并配好运输机。通电后从两侧成品箱取货。":
                sheets.Bots?"给需求箱配好配送运输机。通电后从两侧成品箱取货。":
                (row.Form==5?"左上接铁矿，左下接铜矿。":sheets.StonePorts>1?"旧图石矿需接 "+sheets.StonePorts+" 处。":"")+"接通电网后从成品箱取货。"):sheets.Bots?"运输机建议    "+sheets.Flights[stagePage]:
                row.Form==5?"左侧上方接铁矿，下方接铜矿。从右侧的两个箱子取货。":
                sheets.BeltCopies?"并行生产 "+goods+"。各带首分别进料，全部接电出货后达到总目标。":
                sheets.Grouped?"按接线表配置同星物流塔并补充运输机，接通电网，持续取走副产物。":
                sheets.Modular?"本页塔供应 "+goods+"。接通电网并给同星对端配好运输机，副产物需持续取走。":
                sheets.Single?sheets.ConnectionHint:
                sheets.Joined?"从左侧接入原矿，通电后从下方取货。":
                sheets.Level[stagePage]==0?"接好上游和外部原料，成品从箱子取。":"将出料带接到后续页的同名入口，侧出料箱另接分拣器。";
            Label(body,status,34,439,830,38,15,Mute);
            Rule();
            if(World.Playing&&!sheets.OnePlacement)ButtonAt(body,marked.Contains(stagePage)?"撤销本页完成":stagePage+1<d.Pages.Count?"完成本页，下一张":"标记本页完成",32,519,207,46,MarkPage,marked.Contains(stagePage)?1:0,16);
            if(!World.Playing){
                Label(body,"主菜单预览",34,517,206,50,14,Mute);
                Right(body,"进入存档后即可建造",451,517,416,50,15,Blue);
                return;
            }
            string block=PasteBlock(new Entry{Count=bp.buildings.Length});
            if(mall&&World.Limit>0&&bp.buildings.Length>World.Limit)block="需要 "+bp.buildings.Length+" 件，当前上限 "+World.Limit+" 件";
            if(sheets.OnePlacement)Label(body,sheets.Missing>0?"背包还缺 "+sheets.Missing+" 件":"在星球上选择位置并确认",34,517,459,50,14,sheets.Missing>0?Gold:Mute);
            if(block=="")ButtonAt(body,"建造",662,516,210,52,delegate{PreviewPage(bp);},2,18);
            else Right(body,block,551,517,316,50,15,Gold);
        }
    }
}
