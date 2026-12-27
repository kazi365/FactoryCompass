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
                ResetFactory();lineUi.LineSpec.Zone=restored==null?ZoneHere().Index:restored.Zone;
                mallUi.MallMode=1;mallUi.MallShape=mallUi.MallFeed=0;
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
                ConfigureFactory(s);PlaceStock(s);
                int[] items=FreezeStock(s);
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
                    PlanShop(s,trio,items);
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
        void PlanShop(Stock s,bool trio,int[] items){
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
            shopKey=PlanKey.Shop(new AutoPlan{Recipes=recipes,Family=ProductionKind,Stock=s,Outside=outside,ItemIds=items},inside,orders,shopMode);
            var kept=shopShelf.Find(shopKey,s,localFeeds);
            if(kept!=null){ShowShop(kept);return;}
            var work=new ShopSearch{Ticket=AtWorkspace?shopTicket:null,Key=shopKey,Local=localFeeds};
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
                .OrderBy(b=>b.localOffset_x).ThenByDescending(b=>b.localOffset_y).ToLookup(b=>b.parameters[0]);
            // A shop in blocks takes one material in at several places.
            bool several=row.Feeds.Any(id=>heads[id].Count()>1),exact=row.Feeds.Length==row.InletQuantities.Count;
            string channel=sheets.TowerIn?"需求槽":sheets.Bots?"需求箱":"带头";
            bool rawBatch=batch&&shopResult!=null&&shopResult.Layout==sheets&&row.Feeds.Any(ShopPlanner.Raw);
            Section("进料明细");
            string note=ShopMixed?ShopPortSummary()+"。配送箱只收同一颗星球的货，物流塔要配运输机。":
                sheets.TowerIn?"物流塔已经设为需求。把供货那边的塔设为供应，并放好运输机。":
                sheets.Bots?"每种材料一个配送箱，要由同一颗星球供货，并放好配送运输机。":several?"按带头上的图标送料。同一种材料有几个带头时，按带头上的数字分。":"按带头上的图标送料，每种材料只有一个入口。";
            Label(body,note,28,66,848,26,13,Mute);
            Label(body,"入口",36,98,100,24,12,Ghost);Label(body,"材料",146,98,200,24,12,Ghost);
            if(rawBatch)Right(body,"设备全开 / 分",470,98,160,24,12,Ghost);
            Right(body,batch?"做一批要 / 件":"每分钟要 / 件",690,98,178,24,12,Ghost);
            Rows(body,"ports",24,124,856,372,row.Feeds.Length,37,(host,i)=>{
                int id=row.Feeds[i];
                var ports=heads[id].ToArray();var port=ports.FirstOrDefault();
                double qty=exact?row.InletQuantities[i]:batch&&port!=null?ports.Sum(p=>p.parameters[1]):PlantBalance.At(row.InputRates,id);
                float w=host.sizeDelta.x;
                var line=Round(host,0,0,w,34,C(0x203650,.45f),6);
                string side="";
                if(rawBatch&&!several&&port!=null&&port.outputObj!=null&&port.localOffset_x!=port.outputObj.localOffset_x)
                    side=port.outputObj.localOffset_x<port.localOffset_x?"，右端":"，左端";
                Label(line,(ShopMixed?ShopChannel(id):several?channel:channel+" "+(i+1))+(ports.Length>1?" × "+ports.Length:"")+side,12,0,106,34,13,Mute);
                Icon(line,id,122,5,24);Label(line,World.Name(id),153,0,150,34,14,Ice);
                if(ports.Length>1)Label(line,"从左到右 "+string.Join(" / ",ports.Select(p=>Num(p.parameters[1])).ToArray()),306,0,250,34,12,Ghost);
                if(rawBatch&&port!=null)Right(line,Num(sheets.ShopDraw(shopResult.Chain,id)),446,0,160,34,13,Ice);
                Right(line,Num(qty),w-190,0,178,34,14,Ice,true);
            });
            Label(body,rawBatch?"「设备全开」是图里机器都在转时的用量，送料跟不上，后面的成品会出得慢。":batch?"按做一批算，路上和机器里还会占一些，请多备一点。":"按目标产量算，同种材料已经合并。",28,506,848,40,12,Ghost);
        }
        void PortsPage(){
            var current=sheets.Layouts.Strips[stagePage];
            if(sheets.IntegratedMall&&(current.Form==8||current.Form==9)){ShopInlets(current);return;}
            var rows=sheets.Layouts.Strips;var row=rows[stagePage];
            bool many=rows.Count>1;
            Section("接线表");
            int listHeight=many?344:372;
            string foot;
            var wires=sheets.ModuleWires(stagePage+1);
            if(wires!=null){
                Label(body,"塔的编号和「功耗与配船」里一致，槽位和塔口都从 1 数起。",28,66,848,26,13,Mute);
                Label(body,"材料",60,98,150,24,12,Ghost);Label(body,"从",244,98,190,24,12,Ghost);
                Label(body,"到",470,98,190,24,12,Ghost);Right(body,"每分钟 / 件",690,98,178,24,12,Ghost);
                Rows(body,"ports",24,124,856,listHeight,wires.Count,37,(host,n)=>{
                    var wire=wires[n];
                    float w=host.sizeDelta.x;
                    var line=Round(host,0,0,w,34,C(0x203650,.45f),6);
                    Icon(line,wire.Item,8,5,24);Label(line,World.Name(wire.Item),40,0,172,34,13,Ice);
                    Label(line,wire.From==null?"外面送来":wire.From.ToString(),220,0,218,34,13,wire.From==null?Gold:Mute);
                    Label(line,wire.To==null?(sheets.Surplus.ContainsKey(wire.Item)?"副产物，要取走":"成品，送出去"):wire.To.ToString(),446,0,218,34,13,wire.To==null?Teal:Mute);
                    Right(line,Num(wire.Rate),w-190,0,178,34,14,Ice,true);
                });
                foot="同一种材料有几个口时，按带头标的数字分配，实际由物流塔调度。记得通电、放运输机、取走副产物。";
            }else{
                Label(body,sheets.BeltCopies?"每张都是一条完整的产线，下面是这一张每分钟要送的量。":
                    sheets.Modular?"核对这一张的物流塔，别张做的材料由同星运输机送来。":
                    sheets.Bots?"依次核对需求箱、供货箱和配送范围。":"按带头上的图标送料，同种材料有分支时按数字分配。",28,66,848,26,13,Mute);
                bool shared=rows.Count>1;
                Label(body,"材料",60,98,150,24,12,Ghost);
                if(shared)Label(body,"从哪来",300,98,190,24,12,Ghost);
                if(shared)Right(body,"占整套",520,98,120,24,12,Ghost);
                Right(body,"每分钟 / 件",690,98,178,24,12,Ghost);
                Rows(body,"ports",24,124,856,listHeight,row.Feeds.Length,37,(host,n)=>{
                    int id=row.Feeds[n];
                    float w=host.sizeDelta.x;
                    var line=Round(host,0,0,w,34,C(0x203650,.45f),6);
                    Icon(line,id,8,5,24);Label(line,World.Name(id),40,0,226,34,14,Ice);
                    double rate;bool found=row.InputRates.TryGetValue(id,out rate);
                    if(shared){
                        var suppliers=sheets.BeltCopies?new List<int>():Enumerable.Range(0,rows.Count).Where(i=>i!=stagePage&&(sheets.Modular?sheets.Layouts.Pages[i].buildings.Any(b=>Stock.Belts.Contains(b.itemId)&&b.outputObj!=null&&Layout.Tower(b.outputObj.itemId)&&b.parameters[0]==id):rows[i].Orders.Any(q=>q.Product==id))).ToList();
                        Label(line,suppliers.Count==0?"外面送来":"第 "+string.Join("、",suppliers.Take(5).Select(i=>(i+1).ToString()).ToArray())+(suppliers.Count>5?" 等":"")+" 张",276,0,214,34,13,suppliers.Count==0?Gold:Mute);
                        double all=rows.Sum(r=>PlantBalance.At(r.InputRates,id));
                        Right(line,found&&all>0?(100*rate/all).ToString("0.#")+"%":"",496,0,120,34,13,Mute);
                    }
                    Right(line,found?Num(rate):"旧图没有记录",w-190,0,178,34,14,found?Ice:Ghost,found);
                });
                foot=sheets.BeltCopies?"每条线各自送料、出货，按带头标的数字供料。":
                    sheets.Modular?"还要接通每张的电网，配好对面的物流塔和运输机，并一直取走副产物。":
                    "先把每条支路都铺满料，产量才会稳定。用本星现有的材料，也要接到对应的入口。";
            }
            Label(body,foot,28,many?474:506,848,40,12,Ghost);
            if(many)Pager(body,stagePage,rows.Count,346,528,212,i=>SetPage(i));
        }
        void StageView(){
            var d=sheets.Layouts;
            var bp=d.Pages[stagePage];var row=d.Strips[stagePage];
            bool mall=sheets.IntegratedMall,many=d.Pages.Count>1,done=PageDone(stagePage);
            int total=job.Total,rest=total-marked.Count;
            var names=row.Orders.Select(q=>q.Product).Distinct().ToArray();
            var goods=mall?"建筑超市":sheets.Single||sheets.Grouped?World.Name(bp.icon0):string.Join("、",names.Select(World.Name).ToArray());
            Section("建造");
            Selector(body,674,13,105,33,"更多",delegate{
                var choices=new List<MenuEntry>();
                choices.Add(new MenuEntry(mall?"进料明细":"接线表",delegate{Top("ports");Go(Page.Ports);}));
                choices.Add(new MenuEntry("材料明细",delegate{Top("bill");Go(Page.SuiteBill);}));
                choices.Add(new MenuEntry("功耗与配船",delegate{Top("facility");Go(Page.Facilities);}));
                if(World.Playing&&total>1)choices.Add(new MenuEntry("只建这一张",BuildOnePage));
                if(World.Playing)choices.Add(new MenuEntry("施工验收",OpenMonitor));
                if(trail.Count>0&&trail.Peek()!=Page.Goals)
                    choices.Add(new MenuEntry("调整目标",delegate{StartHome();RestoreIntent(PlanSpec.Parse(job.Spec),true);}));
                if(mall||!sheets.Single)choices.Add(new MenuEntry(mall?"保存蓝图":"保存整套",SaveSeries));
                return choices;
            },0,164);
            Title(body,goods+(mall?"，"+names.Length+" 种":""),28,66,396,34,17);
            Right(body,(done?"已完成    ":"")+bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格    "+bp.buildings.Length+" 件",430,66,234,34,13,done?Teal:Mute);
            if(many)Pager(body,stagePage,d.Pages.Count,684,65,196,delegate(int k){SetPage(k);});
            else if(sheets.OnePlacement)ButtonAt(body,"放大查看",786,66,94,32,delegate{OpenLarge(bp);},0,13);
            if(sheets.OnePlacement||sheets.Modular)PaintPlan(Border(body,24,106,856,292,Ink,LineC,6),bp,6,6,842,278,false);
            else DrawMap(bp,sheets.Bots,true,130);
            bool whole=sheets.Grouped&&!many;
            string feeds=string.Join("、",(whole?sheets.NetInlets.Keys.AsEnumerable():row.Feeds).Select(World.Name).ToArray());
            Label(body,mall&&ShopMixed?ShopPortSummary()+"，每种怎么接见「进料明细」":
                sheets.Bots?(row.Feeds.Any(sheets.Dispatch.Contains)?"标着 ×0 的箱子由上游送货，不用放运输机":"供货箱要在同一颗星球、放同一种物品，并在配送范围内"):
                (whole?"要送进来：":sheets.OnePlacement||sheets.Modular?(sheets.TowerIn?"物流塔要的材料：":"从带头送进来："):"从上到下依次送：")+feeds,28,406,848,28,14,Ice);
            string status=job.Copies>1?"同一"+(many?"套":"张")+"图要建 "+job.Copies+" 份才到总产量。接上电网，给塔放好运输机，每份都要单独供料。":mall?(sheets.TowerIn?"对面的物流塔设为供应，放好运输机。通电以后，成品到两侧的箱子里取。":
                sheets.Bots?"给需求箱放好配送运输机。通电以后，成品到两侧的箱子里取。":
                (row.Form==5?"左上接铁矿，左下接铜矿。":sheets.StonePorts>1?"旧图的石矿要接 "+sheets.StonePorts+" 处。":"")+"接上电网，成品到箱子里取。"):
                sheets.Bots?"建议放的运输机："+sheets.Flights[stagePage]:
                row.Form==5?"左边上面接铁矿，下面接铜矿。成品在右边的两个箱子里。":
                sheets.BeltCopies?"每张都是完整的产线，各自送料、出货，全部建好才到总产量。":
                sheets.Grouped?"塔的供需已经设好。接上电网，给塔放好运输机。原料要有别的塔供货，副产物要一直取走。":
                sheets.Modular?"这张的物流塔供应"+goods+"。接上电网，给同星的对面塔放好运输机，副产物要一直取走。":
                sheets.Single?sheets.ConnectionHint:
                sheets.Joined?"从左边接原矿，通电以后在下面取货。":
                sheets.Level[stagePage]==0?"接好原料，成品到箱子里取。":"把出料带接到后面那张的同名入口，侧面的出料箱要另接分拣器。";
            Label(body,status,28,434,848,40,13,Mute,TextAnchor.UpperLeft,false,true);
            Tile(body,24,490,856,1,LineC);
            string block=World.Playing?PasteBlock(new Entry{Count=bp.buildings.Length}):"";
            if(mall&&World.Playing&&World.Limit>0&&bp.buildings.Length>World.Limit)block="这张要 "+bp.buildings.Length+" 件，超过蓝图上限 "+World.Limit+" 件";
            bool step=World.Playing&&!sheets.OnePlacement;
            int left=step?198:28;
            if(step)ButtonAt(body,done?"撤销完成":stagePage+1<d.Pages.Count?"完成，下一张":"标记完成",24,522,160,42,MarkPage,0,14);
            BuildStatus(sheets,left,518,594-left,rest<1?job.Copies:(rest+d.Pages.Count-1)/d.Pages.Count);
            string plan=job.Copies>1&&rest>0?"剩下的 "+rest+" 张依次找空地，放不下的留到别的星球":total>1&&rest>1?"剩下的 "+rest+" 张依次找空地，可以撤销":"自动在附近找空地，可以撤销";
            Label(body,block!=""?block:World.Playing?plan:"",left,544,(World.Playing?582:686)-left,20,12,block!=""?Gold:Ghost);
            bool ready=World.Playing&&block=="";
            if(World.Playing)HintOn(ButtonAt(body,"自己选位置",586,522,96,42,ready?(Action)delegate{PreviewPage(bp);}:null,ready?0:4,14),HandTip);
            ButtonAt(body,total<2?"建造":rest<1?"再建一套":rest<total?"建完剩下的":job.Copies>1?"建造 "+total+" 张":"建造整套",690,522,190,42,ready?(Action)BuildJob:null,ready?2:4,16);
        }
        // The same first line on every page that can build. The shortfall is
        // the last thing in the way, so it opens the list of what is missing.
        void BuildStatus(ChainSheets q,int x,int y,int width,int times=1){
            var bill=times<2?q.Layouts.Bill:q.Layouts.Bill.ToDictionary(p=>p.Key,p=>p.Value*times);
            int missing=!World.Playing?0:times<2?q.Missing:bill.Sum(p=>Math.Max(0,p.Value-World.Have(p.Key)));
            bool lacking=World.Playing&&missing>0;
            string text=!World.Playing?"进入存档后可以建造":lacking?(times<2?"背包还缺 ":times+" 张还缺 ")+missing+" 件":"建造用料已备齐";
            Label(body,text,x,y,Math.Min(width,150),24,14,lacking?Gold:World.Playing?Teal:Ice);
            if(!lacking)return;
            RectTransform link=null;
            link=ButtonAt(body,"看缺什么",x+14+text.Sum(c=>c>127?14:8),y-1,72,25,()=>ShowMissing(link,bill),5,12);
            HintOn(link,"列出还缺的设备，点一下就能查哪里有货");
        }
        void ShowMissing(RectTransform anchor,Dictionary<int,int> bill){
            var lacking=bill.Where(p=>World.Have(p.Key)<p.Value).OrderByDescending(p=>p.Value-World.Have(p.Key)).ToArray();
            if(lacking.Length==0){Alert("背包里已经够了，可以直接建造。");return;}
            CloseFlyout();ClearHint();
            int shown=Math.Min(lacking.Length,9);
            float w=340,h=86+34*shown;
            flyout=Box(window,"Missing",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,()=>CloseFlyout());
            var layer=Box(flyout,"List",0,0,w,h);
            PlaceNear(anchor,layer,false);
            var card=FloatCard(layer,w,h);
            Title(card,"还缺 "+lacking.Length+" 种设备",16,8,180,30,14);
            Right(card,"背包 / 需要",190,8,134,30,12,Mute);
            Rows(card,"missing",10,42,(int)w-20,34*shown,lacking.Length,34,(host,i)=>{
                int id=lacking[i].Key,need=lacking[i].Value;
                float width=host.sizeDelta.x;
                var line=Round(host,0,0,width,31,C(0x203650,.5f),5);
                Icon(line,id,7,4,23);Label(line,World.Name(id),37,0,width-150,31,13,Ice);
                Right(line,World.Have(id)+" / "+need,width-112,0,102,31,13,Gold,true);
                ActionOn(line,delegate{CloseFlyout();FindItem(id);});
            });
            Label(card,"点一种，看哪里有货、哪里在生产",16,h-38,w-32,28,12,Ghost);
        }
    }
}
