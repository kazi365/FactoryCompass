using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static void CheckWires(ChainSheets q,int final,double rate){
        var external=new Dictionary<int,double>();
        double output=0;
        for(int number=1;number<=q.Level.Count;number++){
            var wires=q.ModuleWires(number);
            A(wires!=null&&wires.Count>0,"missing tower handoff");
            foreach(var wire in wires){
                A(wire.Rate>0,"empty transfer");
                foreach(var end in new[]{wire.From,wire.To}.Where(x=>x!=null)){
                    var page=q.Layouts.Pages[end.Page-1];
                    var tower=page.buildings.Where(b=>Layout.Tower(b.itemId)).ElementAt(end.Tower-1);
                    A(end.Demand==(end==wire.To)&&tower.parameters[193+4*(end.Port-1)]==end.Slot&&
                        tower.parameters[(end.Slot-1)*6]==wire.Item&&
                        tower.parameters[192+4*(end.Port-1)]==(end.Demand?1:2),"wrong tower, slot or port");
                }
                if(wire.From==null)Plan.Add(external,wire.Item,wire.Rate);
                if(wire.To==null&&wire.Item==final)output+=wire.Rate;
            }
            var received=wires.Where(w=>w.To!=null&&w.To.Page==number&&
                (w.From==null||w.From.Page!=number)).ToLookup(w=>w.Item);
            var inputs=q.Layouts.Strips[number-1].InputRates;
            A(received.Count==inputs.Count,"wire intake count");
            foreach(var entry in inputs)Eq(entry.Value,received[entry.Key].Sum(w=>w.Rate));
        }
        Eq(rate,output);
        A(external.Count==q.NetInlets.Count,"extra external material");
        foreach(var entry in q.NetInlets)Eq(entry.Value,external[entry.Key]);
    }

    static void RefineBanks(Planner p,Stock basic){
        var stock=basic.Fresh();
        stock.Tier=stock.BeltTier=stock.ArmTier=3;
        stock.Dock=1;stock.StationStack=4;
        var graph=Build(p,stock,Basket(6006),18,null,1120,1121,1208);
        var model=new AutoPlan{Recipes=p,Product=6006,PerMinute=18,Stock=stock,Chain=graph};
        Stock chosen;
        var before=ChainSheets.Modules(graph,stock,()=>false,out chosen);
        before.Raw=RawValuation.Total(p,before.NetInlets);
        int count=0;
        bool cancelled=false;
        try{before.RefineModules(model,()=>true,ref count);}catch(OperationCanceledException){cancelled=true;}
        A(cancelled&&count==0,"module cancellation");
        var saved=before.Layouts.Pages.Select(bp=>bp.ToBase64String().Split('"')[1]).ToArray();
        var after=before.RefineModules(model,()=>false,ref count);
        A(saved.SequenceEqual(before.Layouts.Pages.Select(bp=>bp.ToBase64String().Split('"')[1])),"mutated cached modules");
        A(AutoPlan.Verified(after)&&after.Modular&&after.PackedSupply&&before.DominantLayout(after)&&
            after.Level.Count<before.Level.Count&&after.Raw<=before.Raw+1e-9,"module refinement");
        AssertPublished(after,stock);
        CheckWires(after,6006,18);
        var samples=new ChainSheets.ModuleSamples();
        var feed=graph.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        before.ForecastModuleSupply(graph,chosen,feed,null,21600,10800,null,samples);
        int prior=samples.Hits;
        var cached=after.ForecastModuleSupply(graph,chosen,feed,null,21600,10800,null,samples);
        var exact=after.ForecastModuleSupply(graph,chosen,feed,null,21600,10800);
        A(samples.Hits>prior&&cached.Fulfilment==exact.Fulfilment&&cached.Worst==exact.Worst&&
            cached.Waiting==exact.Waiting&&cached.SteadyWaiting==exact.SteadyWaiting&&
            cached.Backpressure==exact.Backpressure&&cached.FatalBlocked==exact.FatalBlocked&&
            cached.SteadySideBlocked==exact.SteadySideBlocked&&cached.Rate.SequenceEqual(exact.Rate)&&
            cached.Delivered.SequenceEqual(exact.Delivered)&&cached.Starved.SequenceEqual(exact.Starved)&&
            cached.Lost.SequenceEqual(exact.Lost),"tower replay changed the observed sample");
        Console.WriteLine("PASS unchanged modules reused {0} observations after joins",samples.Hits-prior);
        Console.WriteLine("PASS module refinement, pages {0}->{1} area {2}->{3} trials {4}",
            before.Level.Count,after.Level.Count,before.Area,after.Area,count);
    }

    // Isolate the last pass from joins and automatic recipe selection.
    // Both station transfers and parallel no-station copies must survive
    // the same page budgets, with the exact external material balance.
    static void ModuleRowFit(Planner p,Stock basic,bool belts){
        int id=belts?1301:1203;
        var s=basic.Fresh();
        s.Tier=s.BeltTier=s.ArmTier=3;
        if(belts)s.Unlocked=x=>x!=GameIds.PLS&&x!=GameIds.ILS&&basic.Unlocked(x);
        else{s.Dock=1;s.StationStack=4;}
        var graph=Build(p,s,Basket(id),120);
        var model=new AutoPlan{Recipes=p,Product=id,PerMinute=120,Stock=s,Chain=graph};
        Stock chosen;
        var before=ChainSheets.Modules(graph,s,()=>false,out chosen,true);
        before.Raw=RawValuation.Total(p,before.NetInlets);
        var original=before.Layouts.Pages.Select(bp=>bp.ToBase64String().Split('"')[1]).ToArray();
        int trials=0;
        s.KeepLanes=true;
        A(before.RefineModules(model,()=>false,ref trials,null,ChainSheets.ModulePass.RowFit)==before &&
            trials==0,"module lane lock");
        s.KeepLanes=false;
        var after=before.RefineModules(model,()=>false,ref trials,null,ChainSheets.ModulePass.RowFit);
        A(after.ClosedRows && after.PackedSupply && after.BeltCopies==belts &&
            before.DominantLayout(after) && after.Area<before.Area && after.Level.SequenceEqual(before.Level),
            "module row fit "+id);
        A(original.SequenceEqual(before.Layouts.Pages.Select(bp=>bp.ToBase64String().Split('"')[1])),
            "changed the cached partition");
        for(int i=0;i<after.Level.Count;i++){
            var a=before.Layouts.Pages[i];var b=after.Layouts.Pages[i];
            A(b.dragBoxSize_x<=a.dragBoxSize_x && b.dragBoxSize_y<=a.dragBoxSize_y &&
                b.buildings.Length<=a.buildings.Length,"larger individual page");
            A(belts?Layout.AccessibleEnds(b)&&Layout.Approaches(b).Fits(Layout.Approaches(a)):
                Layout.SameStationService(a,b),"changed handoff");
        }
        if(belts){
            A(after.ModuleWires(1)==null && AutoPlan.Verified(after),"unexpected transfers");
            foreach(var page in after.Layouts.Pages){
                var copy=RoundTrip(page);
                Layout.Validate(copy);Layout.ValidatePowerClearance(copy);GridCheck(copy);
                TransportGraph(copy,after);
            }
        }else{
            CheckWires(after,id,120);
            AssertPublished(after,s);
        }
        var feed=graph.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        var full=after.ForecastModuleSupply(graph,chosen,feed,null,21600,10800);
        A(AutoPlan.Safe(full),"tightened module supply "+id);
        Eq(120,full.Rate[id]);
        Console.WriteLine("PASS module rows {0} pages={1} area {2}->{3} parts {4}->{5}",
            id,after.Level.Count,before.Area,after.Area,before.Parts,after.Parts);
    }

    static void SharedModuleInput(Planner p,Stock basic,bool belts){
        var s=basic.Fresh();
        s.Tier=1;s.BeltTier=s.ArmTier=3;
        if(belts)s.Unlocked=id=>id!=GameIds.PLS&&id!=GameIds.ILS&&basic.Unlocked(id);
        else{s.Dock=1;s.StationStack=4;}
        int product=belts?1103:1203;
        var chain=Build(p,s,Basket(product),120);
        Stock chosen;
        var q=ChainSheets.Modules(chain,s,()=>false,out chosen);
        var original=q.Trial;
        A(q.Modular&&q.BeltCopies==belts,"expected modular line");
        if(belts)A(q.ModuleWires(1)==null,"no tower routes for independent copies");
        else CheckWires(q,product,120);
        A(q.Layouts.Strips.Count(r=>r.InputRates.ContainsKey(1001))>=2,"shared iron intake");
        double need=chain.Nodes[1001].Import;
        Eq(need,q.NetInlets[1001]);
        var cap=new Dictionary<int,double>{{1001,need}};
        if(!belts){
            var memo=new ChainSheets.ModuleSamples();
            q.ForecastModuleSupply(chain,chosen,cap,null,21600,10800,null,memo);
            int hits=memo.Hits;
            bool cancelled=false;
            try{q.ForecastModuleSupply(chain,chosen,cap,()=>true,21600,10800,null,memo);}
            catch(OperationCanceledException){cancelled=true;}
            A(cancelled&&memo.Hits==hits,"module cache ignored cancellation");
            var shorter=q.ForecastModuleSupply(chain,chosen,cap,null,1800,900,null,memo);
            A(shorter.Seconds==1800&&memo.Hits==hits,"module sample duration isolation");
            var other=chosen.Fresh();other.LegacyStack++;
            q.ForecastModuleSupply(chain,other,cap,null,21600,10800,null,memo);
            A(memo.Hits==hits,"sorter research invalidation");
            cap[1001]=need*.5;
            var limited=q.ForecastModuleSupply(chain,other,cap,null,21600,10800,null,memo);
            Eq(60,limited.Rate[product]);
            A(memo.Hits==hits,"fresh rates required on both iron consumers");
            cap[1001]=need;
        }
        var full=q.ForecastModuleSupply(chain,chosen,cap,null,1800);
        A(AutoPlan.Safe(full)&&full.Seconds==1800&&full.Starved.Count==0,"nominal modular supply");
        Eq(120,full.Rate[product]);
        cap[1001]=need/2;
        var half=q.ForecastModuleSupply(chain,chosen,cap,null,1800);
        Eq(60,half.Rate[product]);
        A(!AutoPlan.Safe(half)&&half.Worst>0&&half.Starved.ContainsValue(1001),"iron shortage not detected");
        cap[1001]=0;
        var empty=q.ForecastModuleSupply(chain,chosen,cap);
        Eq(0,empty.Rate[product]);
        Eq(0,PlantBalance.At(empty.Delivered,1101));
        var parts=q.Layouts.Pages.SelectMany(page=>page.buildings).ToArray();
        A(empty.Starved.Keys.All(index=>index>=0&&index<parts.Length&&parts[index].recipeId>0),"global building IDs");
        if(belts)A(empty.Starved.Values.Count(x=>x==1001)>=q.Layouts.Pages.Count,"independent copies diagnosed separately");
        A(q.Trial==original&&AutoPlan.Safe(q.Trial),"audit changed the selected layout");
        bool stopped=false;
        try{q.ForecastModuleSupply(chain,chosen,cap,()=>true);}catch(OperationCanceledException){stopped=true;}
        A(stopped,"cancellation ignored");
        foreach(double invalid in new[]{-1,double.NaN,double.PositiveInfinity}){
            cap[1001]=invalid;
            bool rejected=false;
            try{q.ForecastModuleSupply(chain,chosen,cap);}catch(ArgumentOutOfRangeException){rejected=true;}
            A(rejected,"invalid intake");
        }
        Console.WriteLine("PASS {0} id={1} pages={2} iron={3} full={4:F3} half={5:F3} zero={6:F3}",
            belts?"copies":"towers",product,q.Layouts.Pages.Count,need,full.Rate[product],half.Rate[product],empty.Rate[product]);
    }

    static void ModuleCoproduct(Planner p,Stock basic){
        var s=basic.Fresh();
        s.Tier=1;s.BeltTier=s.ArmTier=3;s.Dock=1;s.StationStack=4;
        s.RecipeIds=new Dictionary<int,int>{{1123,32}};
        var chain=Build(p,s,Basket(1126),120,null,1120,1118);
        Stock chosen;
        var q=ChainSheets.Modules(chain,s,()=>false,out chosen);
        A(q.Modular&&!q.BeltCopies&&q.Layouts.Pages.Count==2,"separate graphene supply");
        CheckWires(q,1126,120);
        Eq(120,q.ModuleWires(2).Where(w=>w.Item==1120&&w.From!=null&&w.To!=null).Sum(w=>w.Rate));
        Eq(1320,q.NetInlets[1120]);
        Eq(120,chain.Nodes[1120].Reused);
        // Casimir crystal uses 12 H each. Of 1440 H/min at target, 120
        // comes from graphene. Halving EXTERNAL H therefore allows 65/min.
        var cap=new Dictionary<int,double>{{1120,660}};
        Eq(65,q.ForecastModuleSupply(chain,chosen,cap,null,1800).Rate[1126]);
        cap[1120]=0;
        Eq(10,q.ForecastModuleSupply(chain,chosen,cap,null,1800).Rate[1126]);
        cap[1011]=120;
        Eq(5,q.ForecastModuleSupply(chain,chosen,cap,null,1800).Rate[1126]);
        Console.WriteLine("PASS coproduct id=1126 half external H=65 recycled only=10 half fire ice=5");
    }

    static void ModuleExports(Planner p,Stock basic,int id){
        var s=basic.Fresh();
        s.Weights=OptimizeWeights.Presets[0];s.AutoSpray=false;
        var task=new AutoPlan{Recipes=p,Product=id,PerMinute=6,Stock=s,Family=i=>i,
            Outside=new HashSet<int>{1120,1121,1208}};
        AutoPlan.Result r=null;AutoPlan model=task;
        var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>());
        search.Run(()=>false,(m,x)=>{if(x.Complete){model=m;r=x;}});
        A(r!=null&&AutoPlan.Verified(r.Pick),"missing verified layout "+id);
        var q=r.Pick;
        var stock=r.Equipment;
        // A folded factory can fit the height cap without stations. Exercise
        // the module transport independently on that same production graph.
        if(!q.Modular){
            A(q.Single&&q.Layouts.Pages.Count==1,"expected a complete single factory "+id);
            q=ChainSheets.Modules(model.Chain,model.Stock,()=>false,out stock);
        }
        A(q.Modular&&AutoPlan.Verified(q),"missing modular layout "+id);
        A(q.Layouts.Pages.Any(page=>ChainSheets.ModuleOutputs(page).Count>1),"expected multiple exports "+id);
        var net=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        var full=q.ForecastModuleSupply(model.Chain,stock,net,null,21600);
        A(AutoPlan.Safe(full)&&full.Seconds==21600,"multi-output tower imbalance "+id);
        Eq(6,full.Rate[id]);
        Console.WriteLine("PASS multiple exports id={0} pages={1} full={2:F3} blocked={3}",id,q.Layouts.Pages.Count,full.Rate[id],full.FatalBlocked);
    }

    static void RecycleSupplyChecks(Planner p,Stock basic,int id) {
        var s=basic.Fresh();
        // The return belt of a whole line. With towers a set of modules may win.
        s.Unlocked=x=>basic.Unlocked(x)&&!Layout.Tower(x);
        s.Weights=OptimizeWeights.Presets[0];s.AutoSpray=false;
        var task=new AutoPlan{Recipes=p,Product=id,PerMinute=6,Stock=s,Family=i=>i,
            Outside=new HashSet<int>{1120,1121,1208}};
        AutoPlan.Result r=null;AutoPlan model=task;
        var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>());
        search.Run(()=>false,(m,x)=>{if(x.Complete){model=m;r=x;}});
        A(r!=null&&AutoPlan.Verified(r.Pick)&&r.Pick.Single,"missing single page "+id);
        var q=r.Pick;
        var net=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        var f=q.ForecastSupply(model.Chain,r.Equipment,net,null,21600,false,10800);
        A(q.Reuse.ContainsKey(GameIds.Hydrogen)&&net.ContainsKey(GameIds.Hydrogen),"missing priority merge");
        A(f.First.ContainsKey(id)&&f.SideBlocked==0&&f.Rate[id]>0,"closed co-product outlet "+id);
        Console.WriteLine("PASS startup id={0} first={1}s output={2:F6} side={3}",id,f.First[id],f.Rate[id],f.SideBlocked);
    }

    // One module consumes both iron ore and ingots from another module.
    // A shorter shared line used to starve outlet 1205 just enough
    // to lower final output, even though full supply looked identical.
    static void LimitedMinerOutput(Planner p,Stock basic){
        var s=basic.Fresh();
        s.Weights=OptimizeWeights.Presets[0];
        s.AutoSpray=false;
        s.RecipeIds=new Dictionary<int,int>{{1117,54},{1123,31},{1124,35},{1126,28}};
        var task=new AutoPlan{Recipes=p,Product=2316,PerMinute=6,Stock=s,Family=i=>i,
            Outside=new HashSet<int>{1120,1121,1208}};
        AutoPlan.Result r=null;AutoPlan model=task;
        var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>());
        search.Run(()=>false,(m,x)=>{if(x.Complete){model=m;r=x;}});
        A(r!=null && AutoPlan.Verified(r.Pick),"missing miner layout");
        var modules=r.Pick.Modular?r.Pick:r.AlternativePages;
        A(modules!=null && modules.Modular && AutoPlan.Verified(modules),"missing miner modules");
        foreach(var pin in s.RecipeIds)
            A(model.Chain.Steps.Any(n=>n.Id==pin.Key&&n.Recipe.Id==pin.Value),"miner recipe changed");
        var feed=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        Eq(2016,feed[1001]);
        feed[1001]*=.5;
        var weak=modules.ForecastModuleSupply(model.Chain,r.Pick.Modular?r.Equipment:r.AlternativeEquipment,feed,null,21600,10800);
        // The forecast for modules drains every export at its full rate for
        // ever. With a fifth to spare that leaves no ore for the last page and
        // it says 0, while the game's own code makes 3.0 a minute from these
        // modules, as from the merged sheet (0.10.35, 150 minutes). So judge
        // the sheet that the player gets.
        double made=weak.Rate[2316];
        if(r.Pick.Single){
            made=r.Pick.ForecastSupply(model.Chain,r.Equipment,feed,null,21600,false,10800).Rate[2316];
            A(made+1e-6>=weak.Rate[2316],"merged miner lost output at half iron ore "+made);
        }
        A(made>=3-1e-6,"miner rate at half iron ore "+made);
        Console.WriteLine("PASS miner with half iron ore {0:F8}/min",made);
    }

    // Native paste uses the exported yaw, even when the component was
    // rotated once before mounting and again with the entire sheet.
    static void MountedClearance(BlueprintData page){
        var poles=page.buildings.Where(b=>Layout.GridPiece(b)).ToArray();
        foreach(var b in page.buildings){
            bool rotated=((int)Math.Round(b.yaw/90)&1)!=0;
            int x,y;
            switch(b.itemId){
            case GameIds.Refinery:x=1;y=3;break;  // three cells behind, two in front
            case GameIds.ChemicalPlant:
            case GameIds.QuantumChemicalPlant:x=3;y=2;break;
            case GameIds.ParticleCollider:x=5;y=2;break;
            default:continue;
            }
            foreach(var pole in poles){
                int halo=pole.itemId==GameIds.SatelliteSubstation?3:0;
                if(b.itemId==GameIds.Refinery){
                    double turn=b.yaw*Math.PI/180,ahead=(pole.localOffset_x-b.localOffset_x)*Math.Sin(turn)+(pole.localOffset_y-b.localOffset_y)*Math.Cos(turn);
                    if(ahead>2.5+halo)continue;
                }
                A(Math.Abs(pole.localOffset_x-b.localOffset_x)>(rotated?y:x)+halo ||
                    Math.Abs(pole.localOffset_y-b.localOffset_y)>(rotated?x:y)+halo,
                    "power intersects rotated body "+b.itemId+" yaw="+b.yaw);
            }
        }
    }
    static void PlacementChecks(Planner p,Stock basic){
        var s=basic.Fresh();
        s.Limit=0;
        A(ChainSheets.PasteBudget(s)==LayoutLimits.PageParts,"offline paste budget");
        s.Limit=1048576;
        A(ChainSheets.PasteBudget(s)==LayoutLimits.PageParts,"generator ceiling after final tech");
        var left=new BlueprintBuilding{itemId=GameIds.ChemicalPlant,localOffset_x=5,localOffset_y=4};
        var right=new BlueprintBuilding{itemId=GameIds.ChemicalPlant,localOffset_x=12,localOffset_y=4};
        var edge=new BlueprintData{dragBoxSize_y=122,buildings=new[]{left,right}};
        A(!Layout.PasteClearance(edge),"tight chemical row at outer latitude");
        edge.dragBoxSize_y=48;
        A(Layout.PasteClearance(edge),"tight chemical row near equator");
        edge.dragBoxSize_y=128;
        left.itemId=GameIds.ParticleCollider;left.localOffset_y=17;
        A(!Layout.PasteClearance(edge),"raised collider aisle at outer latitude");
        s.Limit=3600;s.AutoSpray=true;s.Weights=OptimizeWeights.Balanced;
        var task=new AutoPlan{Recipes=p,Product=6005,PerMinute=120,Stock=s,Family=i=>i,
            Outside=new HashSet<int>{1120,1121,1208}};
        AutoPlan.Result result=null;AutoPlan model=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete){model=m;result=r;}});
        A(result!=null && result.Pick!=null && result.Pick.Level.Count==1,"green 120 single paste");
        var whole=result.Pick;
        var original=result.AlternativePages;
        A(whole.Single && !whole.Grouped && whole.ReducedPages && whole.OnePlacement &&
            original==whole.ModulesBeforePlacement && !original.OnePlacement && original.Level.Count>1,
            "retain compact modules and rebuild the graph");
        A(Layout.WithinPageBudget(4483,5603)&&!Layout.WithinPageBudget(4483,5604)&&
            !Layout.WithinPageBudget(4483,9280),"page budget rounding");
        edge.dragBoxSize_x=20;
        A(!Layout.NoLargeYard(edge),"empty tower yard");
        A(whole.Layouts.Strips.Single().Feeds.OrderBy(x=>x).SequenceEqual(whole.NetInlets.Keys.OrderBy(x=>x)),
            "intra-page imports leaked into the supply list");
        var stations=whole.Layouts.Pages.Single().buildings.Where(b=>Layout.Tower(b.itemId)).ToArray();
        A(stations.Length==3 && stations.All(t=>t.itemId==GameIds.PLS),"shared four-slot banks");
        var slots=stations.SelectMany(t=>Enumerable.Range(0,4).Select(i=>t.parameters[6*i])).ToArray();
        A(slots.OrderBy(i=>i).SequenceEqual(whole.NetInlets.Keys.Concat(new[]{6005}).OrderBy(i=>i)),
            "intermediate, duplicate or missing station slot");
        A(slots.Count(i=>i==whole.Drug)==1 && Layout.NoLargeYard(whole.Layouts.Pages.Single()),"coating and clearance");
        var frozen=original.Layouts.Pages.Select(b=>b.ToBase64String()).ToArray();
        int tests=0,forecasts=0;
        var cap=model.Stock.Fresh();cap.Limit=900;
        var smaller=new AutoPlan{Product=model.Product,PerMinute=model.PerMinute,Stock=cap,Chain=model.Chain};
        var limited=original.ReducePages(smaller,()=>false,ref tests,ref forecasts);
        A(limited.Modular && limited.ReducedPages && limited.LargestPage<=cap.Limit &&
            limited.Level.Count<original.Level.Count,"green 120 tight paste cap");
        var feed=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        foreach(var q in new[]{whole,limited}){
            // On a small cap the modules may be cheaper side by side.
            A(FairSheet(original,q)&&(q.Modular?q.Docks<=original.Docks:q.Docks<original.Docks) &&
                q.Power<=original.Power+1e-7 && q.TotalMW<=original.TotalMW+1e-7,"physical bill");
            Eq(q.Raw,original.Raw);
            Eq(q.Bottles,original.Bottles);
            A(q.NetInlets.Count==original.NetInlets.Count && q.Units.Count==original.Units.Count,"process boundary");
            foreach(var entry in original.NetInlets)Eq(entry.Value,q.NetInlets[entry.Key]);
            foreach(var entry in original.Units){
                int machines=q.Units[entry.Key].Count;
                int recipe=model.Chain.Nodes[entry.Key].Recipe.Id;
                A(machines>0 && machines<=entry.Value.Count &&
                    machines==q.Layouts.Pages.Sum(b=>b.buildings.Count(t=>t.recipeId==recipe)),
                    "machine count for "+entry.Key);
            }
            if(q.Modular){
                CheckWires(q,6005,120);
                var index=q.EncodeWires();
                var saved=new ChainSheets(s.Facilities){Grouped=true,TowerIn=true,TowerOut=true};
                foreach(var entry in q.ExternalRates)saved.ExternalRates.Add(entry.Key,entry.Value);
                saved.Level.AddRange(q.Level);
                saved.Layouts.Pages.AddRange(q.Layouts.Pages.Select(b=>RoundTrip(b)));
                saved.Layouts.Strips.AddRange(q.Layouts.Strips);
                saved.RestoreWires(index);
                CheckWires(saved,6005,120);
                A(saved.EncodeWires()==index,"saved port allocation changed");
            }
            var pieces=q.Layouts.Pages.SelectMany(b=>b.buildings).ToArray();
            A(q.Layouts.Bill.Sum(x=>x.Value)==pieces.Length,"bill size");
            foreach(var g in pieces.GroupBy(b=>b.itemId))A(g.Count()==q.BillCount(g.Key),"bill item");
            foreach(var page in q.Layouts.Pages){
                var copy=RoundTrip(page);
                Layout.Validate(copy);Layout.ValidatePowerClearance(copy);GridCheck(copy);
                MountedClearance(copy);
                A(Layout.PasteClearance(copy),"outer latitude clearance");
                ChainSheets.ValidateModule(copy);TransportGraph(copy,q);
            }
            var stock=q==whole?result.Equipment:q.PageEquipment??result.AlternativeEquipment;
            var full=q.Single?q.ForecastSupply(model.Chain,stock,feed,null,21600,false,10800):
                q.ForecastModuleSupply(model.Chain,stock,feed,null,21600,10800);
            A(AutoPlan.Safe(full)&&full.Rate[6005]>=120*FactoryCompass.FlowResult.Target,"finite tower transfers");
            var cutoff=feed.ToDictionary(e=>e.Key,e=>0.0);
            var empty=q.Single?q.ForecastSupply(model.Chain,stock,cutoff,null,1800):
                q.ForecastModuleSupply(model.Chain,stock,cutoff,null,1800);
            Eq(PlantBalance.At(empty.Rate,6005),0);
            if(q.Single){
                var half=feed.ToDictionary(e=>e.Key,e=>e.Value*.5);
                var weak=q.ForecastSupply(model.Chain,stock,half,null,21600,false,10800);
                A(Math.Abs(weak.Rate[6005]-60)<.1,"half input rate");
            }
            A(empty.Starved.Count>0 && empty.Starved.Keys.All(i=>i>=0&&i<pieces.Length&&pieces[i].recipeId>0),
                "starvation index after power replacement");
        }
        result.SwitchPages();
        A(result.Pick==original && result.Current.Area==original.Area,"restore compact construction");
        result.SwitchPages();
        A(result.Pick==whole && result.Current.Area==whole.Area && result.Current.Pages==1,"restore combined construction");
        bool cancelled=false;
        try{original.ReducePages(model,()=>true,ref tests,ref forecasts);}catch(OperationCanceledException){cancelled=true;}
        A(cancelled && original.Layouts.Pages.Select(b=>b.ToBase64String()).SequenceEqual(frozen),"immutable source");
        Console.WriteLine("PASS green 120 compact={0}, cap 3600={1}, cap 900={2}, towers={3}",
            original.Level.Count,whole.Level.Count,limited.Level.Count,whole.Docks);
    }

    // Keep the factory mass balance independent of reserve machines.
    // The search must export the real per-station settings, not just a
    // forecast with infinite intermediate stock.
    static void HighFlowStations(Planner p,Stock basic){
        var s=basic.Fresh();
        s.Factory=s.Single=true;s.Mode=1;s.LabDepth=15;s.BoxDepth=8;
        s.StackInput=s.StackOutput=s.LegacyStack=s.StationStack=4;
        s.Bidirectional=s.AutoStationStack=s.CanDeliver=s.InGame=true;
        s.Limit=LayoutLimits.SheetParts;s.Dock=s.Spray=0;
        s.Weights=OptimizeWeights.Presets[0];
        var bag=new HashSet<int>{2003,2014,2201,2319,2318,2317,2902,2308,2310,2103};
        s.Bag=id=>bag.Contains(id)?100000:0;
        var third=s.Fresh();third.ArmTier=3;third.LegacyStack=1;
        var stage=new Need{Id=100,Kind=0,Rate=360,Recipe=new Formula{
            Id=200,Type=0,Ticks=60,In=new[]{1,2},Qty=new[]{3,3},Out=new[]{100},Yield=new[]{1}}};
        var fast=new Machine(2318,3,1);
        Eq(3,RecipeSearch.EstimateUnits(stage,third,fast));
        Eq(2,RecipeSearch.EstimateUnits(stage,s,fast));
        Eq(8,RecipeSearch.EstimateUnits(stage,s,new Machine(2303,.75,1)));
        A(double.IsPositiveInfinity(stage.OriginalSorterLimit),"estimates must not mutate routing");
        var slow=new FacilityProfile(8,25);
        Eq(300,ChainSheets.ModuleBuffer(slow,270,false));
        Eq(600,ChainSheets.ModuleBuffer(slow,510,true));
        Eq(700,ChainSheets.ModuleBuffer(slow,720,false));
        Eq(200,ChainSheets.ModuleBuffer(new FacilityProfile(60,25),720,false));
        Eq(600,ChainSheets.ModuleBuffer(new FacilityProfile(60,200),720,true));
        Eq(5000,ChainSheets.ModuleBuffer(slow,30000,true));
        // a trickle needs no room for full loads
        Eq(100,ChainSheets.ModuleBuffer(new FacilityProfile(78.4,200),60,true));
        Eq(200,ChainSheets.ModuleBuffer(new FacilityProfile(78.4,200),300,true));
        var outside=new HashSet<int>{1120,1121,1208};
        Func<Stock,int,SupplyChain> chain=(equipment,rate)=>new SupplyChain(p,equipment.Fresh(),
            i=>i,new Dictionary<int,int>{{6006,1}},rate,outside,new PlantBalance(),false);
        A(chain(s,60).ModuleTargets==null,"small chain");
        // Iron runs full and stands behind many goods: its tower module gets
        // one spare furnace. The plan itself and a short chain stay as they are.
        var shared=chain(s,60);
        A(shared.Spares!=null && shared.Spares.ContainsKey(1101),"spare furnaces");
        A(shared.Steps.All(n=>n.InstalledMinimum==0),"plan without spare furnaces");
        var iron=shared.Nodes[1101];
        Eq(iron.Capacity/iron.Machines.Count*(iron.Machines.Count+1),shared.Spares[1101]);
        AutoPlan.Result steady=null;
        new RecipeSearch(new AutoPlan{Recipes=p,Stock=s,Product=6006,PerMinute=60,Family=i=>i,Outside=outside},
            new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,r)=>{if(r.Complete)steady=r;});
        A(steady!=null && PlantBalance.At(steady.Pick.Capacity,1101)>=1.05*iron.Rate,"spare furnace on the sheet");
        A(new SupplyChain(p,s.Fresh(),i=>i,new Dictionary<int,int>{{1303,1}},600,outside,new PlantBalance(),false).Spares==null,"short chain");
        var limited=s.Fresh();limited.Limit=300;
        bool rejected=false;
        try{chain(limited,1000);}catch(MachineBudgetExceeded){rejected=true;}
        A(rejected,"machine budget still enforced");
        foreach(Action<Stock> change in new Action<Stock>[]{
            x=>x.Dock=2,x=>x.Limit=45000,x=>x.StackOutput=1,x=>x.AutoSpray=true,
            x=>x.SiteHeight=110,x=>x.ArmTier=3,x=>x.BeltTier=2}){
            var manual=s.Fresh();change(manual);
            A(chain(manual,1000).ModuleTargets==null,"constrained chain");
        }
        var high=chain(s,1000);
        A(high.ModuleTargets!=null,"multi-consumer reserve");
        Eq(1000,high.ModuleTargets[6006]);
        var task=new AutoPlan{Recipes=p,Stock=s,Product=6006,PerMinute=1000,Family=i=>i,Outside=outside};
        AutoPlan.Result winner=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>())
            .Run(()=>false,(m,r)=>{if(r.Complete)winner=r;});
        A(winner!=null && winner.Pick!=null && winner.Pick.Layouts.Pages.Count==1,"large single sheet");
        var q=winner.Pick;
        Eq(4375,q.NetInlets[1120]);
        var copy=new BlueprintData();
        A(copy.FromBase64String(q.Layouts.Pages[0].ToBase64String())==BlueprintDataIOError.OK,"station round trip");
        var parts=copy.buildings;
        var towers=parts.Where(b=>b.itemId==GameIds.PLS).ToArray();
        A(towers.Length>0 && towers.All(t=>t.parameters[320]==1000000 && t.parameters[326]>=1 && t.parameters[326]<=10),
            "charging power and dispatch threshold");
        A(towers.Any(t=>t.parameters[328]<4) && towers.Any(t=>t.parameters[328]==4),"size ports independently");
        A(parts.Count(b=>b.recipeId==75)==84,"final labs");
        A(parts.Count(b=>b.recipeId==99)*45>=parts.Count(b=>b.recipeId==104)*15,
            "rounded particle container capacity");
        foreach(var b in parts.Where(b=>Stock.IsBelt(b.itemId) && b.inputObj!=null && b.inputObj.itemId==GameIds.PLS))
            A(b.parameters[1]<=ArmTransport.Belt(b.itemId)*b.inputObj.parameters[328]+1e-6,"stack width");
        Console.WriteLine("PASS high flow station round trip, {0} parts, {1} towers",parts.Length,towers.Length);
    }

    // A trip costs 0.8 MJ and 40 kJ a metre for both ways, paid by the tower
    // that sends the drone: most of all the one that wants the goods.
    static void TripRules(){
        var drones=new FacilityProfile(78.4,100);
        Func<int,int,int,int,BlueprintBuilding[]> tower=(id,x,way,rate)=>{
            var t=new BlueprintBuilding{itemId=(short)id,localOffset_x=x,parameters=new int[2048]};
            var a=t.parameters;
            a[0]=1101;a[1]=way;a[3]=100;a[193]=1;a[320]=id==GameIds.PLS?100000:1000000;a[326]=50;
            var belt=new BlueprintBuilding{itemId=2003,localOffset_x=x,parameters=new[]{1101,rate}};
            if(way==1)belt.outputObj=t;else belt.inputObj=t;
            return new[]{t,belt};
        };
        Action<BlueprintBuilding[],int,int> expect=(t,charge,room)=>{
            Eq(charge,t[0].parameters[320]);Eq(room,t[0].parameters[3]);Eq(1,t[0].parameters[326]);
        };
        // 126 m apart: small flows keep the lowest setting of the slider
        var from=tower(GameIds.PLS,0,1,3000);var to=tower(GameIds.PLS,100,2,3000);
        TowerTrips.Fit(from.Concat(to),drones);
        expect(from,100000,800);expect(to,100000,700);
        from=tower(GameIds.PLS,0,1,12000);to=tower(GameIds.PLS,100,2,12000);
        TowerTrips.Fit(from.Concat(to),drones);
        expect(from,100000,2500);expect(to,250000,2400);
        // six a minute: a full load would take half an hour, and the customer
        // keeps no more than it uses while a drone is on its way
        from=tower(GameIds.PLS,0,1,6);to=tower(GameIds.PLS,100,2,6);
        TowerTrips.Fit(from.Concat(to),drones);
        Eq(1,from[0].parameters[326]);Eq(1,to[0].parameters[326]);Eq(20,to[0].parameters[3]);
        // two customers of the same goods: the small one gets its drones off
        // first, or the large one books every load
        from=tower(GameIds.PLS,0,1,780);to=tower(GameIds.PLS,100,2,720);var small=tower(GameIds.PLS,60,2,60);
        TowerTrips.Fit(from.Concat(to).Concat(small),drones);
        Eq(1,from[0].parameters[326]);Eq(10,to[0].parameters[326]);Eq(1,small[0].parameters[326]);
        // no partner on the sheet, an interstellar tower, and one that was set before
        to=tower(GameIds.PLS,0,2,12000);TowerTrips.Fit(to,drones);Eq(450000,to[0].parameters[320]);
        to=tower(GameIds.ILS,0,2,12000);TowerTrips.Fit(to,drones);Eq(1000000,to[0].parameters[320]);
        to=tower(GameIds.PLS,0,2,300);to[0].parameters[320]=1000000;to[0].parameters[3]=3000;
        TowerTrips.Fit(to,drones);expect(to,1000000,3000);
        // Goods from another star: what is used while a ship is away and its
        // load, two loads where the ship fills up, never more than fits.
        foreach(int way in new[]{1,2})foreach(int rate in new[]{60,600,6000}){
            var ships=new FacilityProfile(78.4,100,1600,1600000,1000,true);
            var star=tower(GameIds.ILS,0,0,rate);star[0].parameters[2]=way;star[0].parameters[3]=5000;
            if(way==1){star[1].inputObj=null;star[1].outputObj=star[0];}
            TowerTrips.Fit(star,ships);
            double load=1000,use=rate/60.0*TowerEstimate.RoundTrip(ships,10)+(way==1?2:1)*load;
            Eq((int)Math.Min(10000,100*Math.Ceiling(use/100)),star[0].parameters[3]);
            // Six trips a minute of 1.2 GJ are more than the 60 MW it starts with.
            A(rate<6000||way==1?star[0].parameters[320]==1000000:star[0].parameters[320]>2000000&&star[0].parameters[320]<=5000000,"charge for ships");
        }
        Console.WriteLine("PASS tower charge and stores follow the trips");
    }

    public static void ModuleSupplyChecks(string file){
        TripRules();
        Stock basic;
        var p=Vanilla(file,out basic);
        HighFlowStations(p,basic);
        PlacementChecks(p,basic);
        RefineBanks(p,basic);
        ModuleRowFit(p,basic,true);
        ModuleRowFit(p,basic,false);
        LimitedMinerOutput(p,basic);
        foreach(int id in new[]{1304,2902})RecycleSupplyChecks(p,basic,id);
        SharedModuleInput(p,basic,true);
        SharedModuleInput(p,basic,false);
        ModuleCoproduct(p,basic);
        foreach(int id in new[]{1130,1305,1803,1611})ModuleExports(p,basic,id);
    }
}
