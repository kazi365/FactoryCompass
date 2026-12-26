using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    // A candidate can first fit after route refinement. Replaying the same
    // input with its published bill as a cap must not lose that solution.
    static void RefinedBillChecks(){
        var p=Warper();
        var stock=Inventory(p);
        stock.Factory=stock.Single=true;stock.Mode=1;stock.BeltTier=stock.ArmTier=3;
        var local=new Dictionary<int,LocalFeed>{
            {1301,new LocalFeed{Measured=true,Made=300,Used=180,Stock=500,Nominal=500}},
            {1104,new LocalFeed{Measured=true,Made=60,Stock=1}},
            {1101,new LocalFeed{Measured=true,Made=120,Stock=10}}
        };
        var pool=new RecipeSearch.Cache();
        int bill=0;
        foreach(int offset in new[]{0,-1,0,1,0}){
            var s=stock.Fresh();s.Limit=bill+offset;
            var run=new AutoPlan{Recipes=p,Stock=s,Family=k=>k,Product=2011,PerMinute=90,Outside=new HashSet<int>{1120}};
            AutoPlan.Result result=null;
            new RecipeSearch(run,local,new HashSet<int>(),pool).Run(()=>false,(m,r)=>result=r);
            if(offset<0 && (result==null||result.Pick==null))continue;
            A(result!=null && result.Pick!=null && result.Pick.Single && AutoPlan.Verified(result.Pick) &&
                result.Pick.Trial.Rate[run.Product]>=run.PerMinute*FactoryCompass.FlowResult.Target &&
                (s.Limit==0 || result.Pick.Parts<=s.Limit) &&
                Layout.AccessibleEnds(result.Pick.Layouts.Pages[0]),"published cap and projected leads");
            if(bill==0)bill=result.Pick.Parts;
        }
        Console.WriteLine("PASS refined bill and neighbouring limits, parts "+bill);
    }

    static void ConstructionChecks(Func<OptimizeWeights,AutoPlan> setup,RecipeSearch.Cache pool,
        Dictionary<int,LocalFeed> local,HashSet<int> inside){
        var build=OptimizeWeights.Build;
        Eq(1,build.Area+build.Parts+build.Power+build.Raw+build.Construction);
        // Trade a little area for a straight ground run. An interior label
        // must not count as another physical hookup.
        Func<int,bool,ConstructionCost> sample=(width,raised)=>{
            var graph=Candidate(width,4,1);
            var a=graph.Layouts.Pages[0].buildings;
            graph.Trial.Rate[1]=1;
            graph.Layouts.Strips.Add(new StripInfo());
            for(int i=0;i<a.Length;i++){
                a[i]=new BlueprintBuilding{index=i,itemId=GameIds.BeltI,localOffset_x=i,
                    localOffset_z=raised && i==2?1:0,yaw=90,parameters=new[]{1,2}};
                if(i>0)a[i-1].outputObj=a[i];
            }
            return new ConstructionCost(graph,1,-1,()=>false);
        };
        var small=sample(10,true);var clear=sample(11,false);
        A(small.Ports==2&&small.Belts==4&&small.Raised==1&&small.Readability>clear.Readability,"marked through line");
        var ranked=AutoPlan.Rank(new List<ConstructionCost>{small,clear,sample(12,true),sample(11,false)},build,false);
        A(ranked.Count==2&&ranked[0]==clear&&ranked[1]==small,"construction Pareto, duplicate and dominated");

        AutoPlan.Result warm=null,independent=null; AutoPlan model=null;
        var times=new List<double>();
        for(int i=0;i<21;i++){
            var task=setup(build);
            var clock=Stopwatch.StartNew();
            var probe=new RecipeSearch(task,local,inside,pool);
            bool hit=probe.TryCached((m,r)=>{model=m;warm=r;});
            clock.Stop();
            times.Add(clock.Elapsed.TotalMilliseconds);
            A(hit&&probe.CacheHit&&probe.SampledDirections==0&&warm.Tested==0&&warm.Forecasts==0,"construction warm search");
        }
        times.Sort();
        A(times[19]<5,"construction switch latency");
        var cold=new RecipeSearch(setup(build),local,inside);
        cold.Run(()=>false,(m,r)=>independent=r);
        A(cold.SampledDirections==4&&independent!=null&&AutoPlan.Verified(independent.Pick)&&
            PagePayload(warm.Pick)==PagePayload(independent.Pick),"construction cold reproducibility");
        var points=warm.Alternatives;
        A(points.Count>1&&points[0]==warm.Current&&points.All(a=>points.All(b=>a==b||!a.NoWorse(b))),
            "all construction points non-dominated");
        var q=warm.Pick;
        Eq(warm.Current.Feed,q.NetInlets.Values.Sum());
        Eq(warm.Current.TotalMW,q.TotalMW);
        Eq(warm.Current.Raw,RawValuation.Total(model.Recipes,q.NetInlets));
        Eq(warm.Current.Rate,q.Trial.Rate[model.Product]);
        var inputs=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        var trial=q.Modular?q.ForecastModuleSupply(model.Chain,warm.Equipment,inputs,null,21600,10800):
            q.ForecastSupply(model.Chain,warm.Equipment,inputs,null,21600,false,10800);
        A(AutoPlan.Safe(trial)&&trial.Rate[model.Product]>=model.PerMinute*FactoryCompass.FlowResult.Target,"construction finite feed");
        Console.WriteLine("CACHE Construction hits=21/21 median={0:F4} p95={1:F4} max={2:F4} ms points={3} pages={4} ports={5}",
            times[10],times[19],times[20],points.Count,warm.Current.Pages,warm.Current.Ports);
    }

    static string PagePayload(ChainSheets pick){
        return string.Join("\n",pick.Layouts.Pages.Select(b=>b.ToBase64String().Split('"')[1]).ToArray());
    }

    static void SharedLeaderChecks(Func<OptimizeWeights,AutoPlan> setup,
        Dictionary<int,LocalFeed> local,HashSet<int> inside){
        // A compacted solar sail and a power-saving machine substitution.
        // Both must be reachable from Balanced without a second search.
        foreach(var id in new[]{1501,2206}){
            var pool=new RecipeSearch.Cache();
            var seed=setup(id==1501?OptimizeWeights.Compact:OptimizeWeights.Economy);
            seed.Product=id;
            AutoPlan.Result other=null;
            new RecipeSearch(seed,local,inside,pool).Run(()=>false,(m,r)=>other=r);
            var task=setup(OptimizeWeights.Balanced);
            task.Product=id;
            var search=new RecipeSearch(task,local,inside,pool);
            AutoPlan model=null; AutoPlan.Result result=null;
            A(search.TryCached((m,r)=>{model=m;result=r;}) && search.SampledDirections==0 &&
                result.Tested==0 && result.Forecasts==0,"shared leader warm "+id);
            var q=result.Pick;
            A(AutoPlan.Verified(q) && q.Area<=(id==1501?464:460) && q.Parts<=(id==1501?167:142) &&
                q.Power<=(id==1501?4.92:4.77)+1e-9 && !q.DominantLayout(other.Pick),"shared leader costs "+id);
            Eq(RecipeSearch.Route(model,result).MW,q.Power);
            Eq(result.Current.TotalMW,q.TotalMW);
            A(result.Alternatives!=null && result.Equipment.Weights==OptimizeWeights.Balanced,"shared leader context");
            pool.Detach(q);
            A(pool.Count==0,"shared leader eviction");
        }
    }

    static void SprayDecisionChecks(Func<OptimizeWeights,AutoPlan> setup,
        Dictionary<int,LocalFeed> local,HashSet<int> inside){
        var pool=new RecipeSearch.Cache();
        var seed=setup(OptimizeWeights.Balanced);
        seed.Product=1610;
        AutoPlan.Result coated=null;
        new RecipeSearch(seed,local,inside,pool).Run(()=>false,(m,r)=>coated=r);
        A(coated.Pick.Coaters>0 && coated.Pick.Raw<=338.4712+1e-6 && coated.Pick.Power<=14.91+1e-6,
            "balanced spray floor");
        var line=coated.Pick;
        Eq(line.Bottles,4.3712);
        A(line.Coaters<=18 && line.Area<=5160 && line.Parts<=1460,"serial spray sharing");
        var buildings=line.Layouts.Pages.Single().buildings;
        var gates=buildings.Where(b=>b.itemId==GameIds.SprayCoater).ToArray();
        var rail=buildings.Single(b=>Stock.IsBelt(b.itemId) && b.parameters!=null && b.parameters.Length>=2 &&
            b.parameters[0]==line.Drug);
        var spine=new HashSet<BlueprintBuilding>();
        for(var b=rail;b!=null;b=b.outputObj)
            A(Stock.IsBelt(b.itemId) && spine.Add(b),"continuous spray supply");
        A(gates.Length==line.Coaters && gates.All(g=>spine.Any(b=>b.localOffset_z==1 &&
            Math.Abs(g.localOffset_x-b.localOffset_x)+Math.Abs(g.localOffset_y-b.localOffset_y)==1)),
            "all gates on one shared supply");
        foreach(var w in new[]{OptimizeWeights.Compact,OptimizeWeights.Resources,OptimizeWeights.Balanced}){
            var task=setup(w);
            task.Product=1610;
            var search=new RecipeSearch(task,local,inside,pool);
            AutoPlan model=null; AutoPlan.Result result=null;
            A(search.TryCached((m,r)=>{model=m;result=r;}) && result.Tested==0 && result.Forecasts==0,
                "paired process warm");
            var q=result.Pick;
            Eq(RecipeSearch.Route(model,result).MW,q.Power);
            if(w==OptimizeWeights.Compact){
                A(q.Coaters==0 && q.Bottles==0 && result.Equipment.Spray==0 &&
                    result.CoatedAlternativeRaw>0 && result.CoatedAlternativeRaw<q.Raw && q.Area<5160,
                    "explicit measured uncoated process");
            }else{
                A(q.Coaters>0 && q.Raw<=338.4712+1e-6 && result.CoatedAlternativeRaw==0,"protected spray choice");
                if(w==OptimizeWeights.Balanced)A(q==coated.Pick,"spray switch changed cached owner");
            }
        }
    }

    static void StarterPageChecks(Stock basic){
        // Synthetic tradeoff: the low-power recipe needs parallel copies,
        // the faster recipe fits a single page at the same input rate.
        var p=new Planner{Known=id=>true};
        p.Machines[1]=new List<Machine>{new Machine(2302,1,.01)};
        p.Machines[0]=new List<Machine>{new Machine(2303,.75,.27)};
        Recipe(p,1,1,1301,720,1,1001,1);
        Recipe(p,0,50,1301,60,1,1001,1);
        var s=basic.Fresh();
        s.InGame=true;s.Limit=60;s.BeltTier=1;s.ArmTier=1;s.Grid=1;s.Bag=id=>1000;
        s.Unlocked=id=>id==1001||id==1301||id==2001||id==2011||id==2201||id==2302||id==2303;
        var pool=new RecipeSearch.Cache();
        Func<OptimizeWeights,RecipeSearch> search=w=>{
            var stock=s.Fresh();stock.Weights=w;
            var model=new AutoPlan{Recipes=p,Product=1301,PerMinute=60,Stock=stock,
                Family=i=>i,Outside=new HashSet<int>()};
            return new RecipeSearch(model,new Dictionary<int,LocalFeed>(),new HashSet<int>(),pool);
        };
        Func<RecipeSearch,ChainSheets> solve=probe=>{
            AutoPlan.Result r=null;
            probe.Run(()=>false,(m,x)=>r=x);
            A(r!=null&&r.Complete&&AutoPlan.Verified(r.Pick),"starter routes "+(r==null?"missing":r.Problem));
            return r.Pick;
        };
        var power=new OptimizeWeights(0,0,1,0);
        var first=solve(search(OptimizeWeights.Balanced));
        A(first.Single&&first.Layouts.Pages[0].buildings.Any(b=>b.recipeId==50),"starter single route");
        var axis=solve(search(power));
        var warm=search(power);
        var selected=solve(warm);
        A(warm.CacheHit&&axis.Single&&PagePayload(first)==PagePayload(axis)&&
            PagePayload(axis)==PagePayload(selected),"starter single route after weight switch");
        var locked=s.Unlocked;
        s.Unlocked=id=>id==2002||locked(id);
        A(solve(search(power)).BeltCopies,"green belt unlock restores the power preference");
        s.Unlocked=locked;
        p.Recipes[1301].Single(f=>f.Id==50).Qty[0]=2;
        pool.Clear();
        A(solve(search(power)).BeltCopies,"cannot double an unverified inlet to save a page");
    }

    // The rules of the pool that need no clock.
    public static void CacheRuleChecks(string file){
        RefinedBillChecks();
        Stock basic;
        var p=Vanilla(file,out basic);p.Preference=RoutePreference.Standard;
        StarterPageChecks(basic);
        int[] items=File.ReadLines(file).Where(x=>x.StartsWith("I|")).Select(x=>int.Parse(x.Split('|')[1])).OrderBy(i=>i).ToArray();
        var local=new Dictionary<int,LocalFeed>();
        var inside=new HashSet<int>();
        Func<OptimizeWeights,AutoPlan> setup=w=>CacheOrder(p,basic,items,w);
        SharedLeaderChecks(setup,local,inside);
        SprayDecisionChecks(setup,local,inside);
        Console.WriteLine("PASS starter pages, shared leaders and spray decisions from one pool");
    }

    static AutoPlan CacheOrder(Planner p,Stock basic,int[] items,OptimizeWeights w){
        var s=basic.Fresh();s.AutoSpray=true;s.Weights=w;
        return new AutoPlan{Recipes=p,Product=1804,PerMinute=6,Stock=s,Family=i=>i,
            Outside=new HashSet<int>{1120,1121,1208},ItemIds=items,Technology="1001=1+"};
    }

    public static void CacheChecks(string file){CacheRun(file,false);}
    // Every weight setting searched again from nothing. Takes as long as all
    // the rest, so it can run beside it.
    public static void CacheColdChecks(string file){CacheRun(file,true);}
    static void CacheRun(string file,bool fromNothing){
        Stock basic;
        var p=Vanilla(file,out basic);p.Preference=RoutePreference.Standard;
        int[] items=File.ReadLines(file).Where(x=>x.StartsWith("I|")).Select(x=>int.Parse(x.Split('|')[1])).OrderBy(i=>i).ToArray();
        var local=new Dictionary<int,LocalFeed>();
        var inside=new HashSet<int>();
        var pool=new RecipeSearch.Cache();
        Func<OptimizeWeights,AutoPlan> setup=w=>CacheOrder(p,basic,items,w);
        var balanced=OptimizeWeights.Balanced;
        var first=new RecipeSearch(setup(balanced),local,inside,pool);
        AutoPlan.Result initial=null;
        first.Run(()=>false,(m,r)=>initial=r);
        A(initial!=null&&initial.Complete&&AutoPlan.Verified(initial.Pick),"pool seed "+(initial==null?"missing":initial.Problem));
        A(pool.Count==1&&first.SampledDirections==4&&first.FrontierCount>=4&&!first.CacheHit,"cold directions");
        var profiles=OptimizeWeights.Presets.Concat(new[]{new OptimizeWeights(5,20,20,55),new OptimizeWeights(70,10,15,5)}).ToArray();
        var names=new[]{"Balanced","Compact","Economy","Resources","ManualA","ManualB"};
        var times=profiles.Select(v=>new List<double>()).ToArray();
        var results=new AutoPlan.Result[profiles.Length];
        var clock=new Stopwatch();
        ChainSheets construction=null;
        int buildHits=0;
        // Interleave all six weight settings. Time construction, exact input
        // signature, LRU lookup, ranking and publication on the frozen model.
        for(int pass=0;pass<(fromNothing?1:22);pass++)for(int i=0;i<profiles.Length;i++){
            var model=setup(profiles[i]);
            model.Outside=new HashSet<int>{1208,1121,1120};
            clock.Restart();
            var warm=new RecipeSearch(model,local,inside,pool);
            bool hit=warm.TryCached((m,r)=>results[i]=r);
            clock.Stop();
            A(hit&&warm.CacheHit&&warm.SampledDirections==0&&results[i].Tested==0&&results[i].Forecasts==0,"unexpected search "+names[i]);
            if(pass>0){
                times[i].Add(clock.Elapsed.TotalMilliseconds);
                var build=new RecipeSearch(setup(OptimizeWeights.Build),local,inside,pool);
                AutoPlan.Result result=null;
                A(build.TryCached((m,r)=>result=r) && build.CacheHit && build.SampledDirections==0 &&
                    result.Tested==0 && result.Forecasts==0 && (construction==null || result.Pick==construction),
                    "interleaved construction "+names[i]);
                construction=result.Pick;
                buildHits++;
            }
        }
        if(fromNothing)for(int i=0;i<profiles.Length;i++){
            var cold=new RecipeSearch(setup(profiles[i]),local,inside);
            AutoPlan.Result independent=null;
            cold.Run(()=>false,(m,r)=>independent=r);
            var q=results[i].Pick;
            A(independent!=null&&AutoPlan.Verified(independent.Pick)&&!ReferenceEquals(q,independent.Pick)&&
                q.Metrics.Equals(independent.Pick.Metrics)&&PagePayload(q)==PagePayload(independent.Pick),"independent "+names[i]);
            Eq(q.Trial.Fulfilment,independent.Pick.Trial.Fulfilment);
        }
        if(fromNothing){Console.WriteLine("PASS {0} searches from nothing agree with the pool",profiles.Length);return;}
        Console.WriteLine("CACHE interleaved Construction hits={0}/{1}",buildHits,21*profiles.Length);
        for(int i=0;i<profiles.Length;i++){
            times[i].Sort();
            Console.WriteLine("CACHE {0} hits=21/21 median={1:F4} p95={2:F4} max={3:F4} ms",names[i],times[i][10],times[i][19],times[i][20]);
            A(times[i][19]<5,"slow cached weight switch "+names[i]);
        }

        ConstructionChecks(setup,pool,local,inside);
        Action<string,Action<AutoPlan>> miss=(name,mutate)=>{
            var model=setup(balanced);mutate(model);
            A(!new RecipeSearch(model,local,inside,pool).TryCached((m,r)=>{}),"stale hit "+name);
        };
        miss("product",m=>m.Product++);
        miss("exact rate",m=>m.PerMinute+=1e-11);
        miss("outside+",m=>m.Outside.Add(1101));
        miss("outside-",m=>m.Outside.Remove(1120));
        miss("bag",m=>m.Stock.Bag=id=>id==1001?1:0);
        miss("unlock",m=>m.Stock.Unlocked=id=>id!=1001&&basic.Unlocked(id));
        miss("technology",m=>m.Technology+="2");
        miss("width",m=>m.Stock.SiteWidth=80);
        miss("height",m=>m.Stock.SiteHeight=40);
        miss("limit",m=>m.Stock.Limit=300);
        miss("labs",m=>m.Stock.LabDepth++);
        miss("dock",m=>m.Stock.Dock=2);
        miss("warp",m=>m.Stock.DockWarper=true);
        miss("stack",m=>m.Stock.StationStack++);
        miss("fleet",m=>m.Stock.Facilities=new FacilityProfile(shipCarry:300));
        miss("delivery",m=>m.Stock.CourierSpeed++);
        miss("coat",m=>m.Stock.AutoSpray=false);
        miss("grade",m=>m.Stock.Grade--);
        miss("equipment",m=>m.Stock.MachineIds=new Dictionary<int,int>{{m.Product,GameIds.AssemblerI}});
        miss("coating mask",m=>m.Stock.SprayRecipes=new HashSet<int>());
        miss("shelf layout",m=>m.Stock.Shelves++);
        miss("tower bank",m=>m.Stock.WestBank=true);
        miss("coating space",m=>m.Stock.NarrowCoating=true);
        miss("shelf spacing",m=>m.Stock.TightShelves=true);
        miss("row length",m=>m.Stock.RowScale=1.2);
        miss("recipe",m=>m.Stock.RecipeIds=new Dictionary<int,int>{{1804,1}});
        A(p.ChooseRecipe(1124,35),"select ingredient for cache check");
        miss("ingredient recipe",m=>{});
        p.ChooseRecipe(1124,0);
        p.Preference=RoutePreference.Rare;miss("route",m=>{});p.Preference=RoutePreference.Standard;
        local[1001]=new LocalFeed{Inventory=1};miss("planet",m=>{});local.Clear();
        inside.Add(1120);miss("inside",m=>{});inside.Clear();

        var offline=setup(balanced);offline.ItemIds=null;
        var priorKey=PlanKey.Capture(offline,local,inside);
        offline.Stock.Model=item=>item==1001?basic.Model(item)+1:basic.Model(item);
        A(!priorKey.Equals(PlanKey.Capture(offline,local,inside)),"offline model metadata");
        initial.Equipment.Trade[1001]=123;
        A(new RecipeSearch(setup(balanced),local,inside,pool).TryCached((m,r)=>
            A(!r.Equipment.Trade.ContainsKey(1001),"preview dictionaries must be independent")),"repeat preview");
        var axis=new OptimizeWeights(0,1,0,0);
        var extra=new RecipeSearch(setup(axis),local,inside,pool);
        extra.Run(()=>false,(m,r)=>A(AutoPlan.Verified(r.Pick),"axis feasibility"));
        A(extra.SampledDirections==1&&pool.Count==1,"one missing direction");
        A(new RecipeSearch(setup(axis),local,inside,pool).TryCached((m,r)=>{}),"axis memo");
        A(new RecipeSearch(setup(balanced),local,inside,pool).TryCached((m,r)=>A(r.Pick==initial.Pick,"order dependence")),"base front");
        pool.Detach(initial.Pick);A(pool.Count==0,"editable graph eviction");
        // Any order will do to see that a closed session stores nothing.
        var brief=setup(balanced);brief.Product=1101;brief.PerMinute=1;
        var stale=new RecipeSearch(brief,local,inside,pool);
        pool.Clear();
        stale.Run(()=>false,(m,r)=>{});
        A(pool.Count==0,"previous session published");
        new RecipeSearch(setup(balanced),local,inside,pool).Run(()=>true,(m,r)=>A(false,"cancelled publication"));
        A(pool.Count==0,"cancelled entry");

        var small=new RecipeSearch.Cache(2);
        Func<int,RecipeSearch> tiny=rate=>{
            var input=setup(balanced);input.Product=1101;input.PerMinute=rate;
            return new RecipeSearch(input,local,inside,small);
        };
        Action<AutoPlan,AutoPlan.Result> ok=(m,r)=>A(AutoPlan.Verified(r.Pick),"LRU seed");
        tiny(1).Run(()=>false,ok);tiny(2).Run(()=>false,ok);
        A(tiny(1).TryCached(ok),"touch LRU");
        tiny(3).Run(()=>false,ok);
        A(small.Count==2&&tiny(1).TryCached(ok)&&!tiny(2).TryCached(ok)&&tiny(3).TryCached(ok),"LRU order");
        small.Clear();A(!tiny(1).TryCached(ok),"clear on reload");
        Console.WriteLine("PASS Pareto pool, {0} points, 126/126 warm hits, invalidation, lazy axis, LRU and session guards",first.FrontierCount);
    }
}
