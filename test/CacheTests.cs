using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static string PagePayload(ChainSheets pick){
        return string.Join("\n",pick.Layouts.Pages.Select(b=>b.ToBase64String().Split('"')[1]).ToArray());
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

    public static void CacheChecks(string file){
        Stock basic;
        var p=Vanilla(file,out basic);p.Preference=RoutePreference.Standard;
        StarterPageChecks(basic);
        int[] items=File.ReadLines(file).Where(x=>x.StartsWith("I|")).Select(x=>int.Parse(x.Split('|')[1])).OrderBy(i=>i).ToArray();
        var local=new Dictionary<int,LocalFeed>();
        var inside=new HashSet<int>();
        var pool=new RecipeSearch.Cache();
        Func<OptimizeWeights,AutoPlan> setup=w=>{
            var s=basic.Fresh();s.AutoSpray=true;s.Weights=w;
            return new AutoPlan{Recipes=p,Product=1804,PerMinute=6,Stock=s,Family=i=>i,
                Outside=new HashSet<int>{1120,1121,1208},ItemIds=items,Technology="1001=1+"};
        };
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
        // Interleave all six weight settings. Time construction, exact input
        // signature, LRU lookup, ranking and publication on the frozen model.
        for(int pass=0;pass<22;pass++)for(int i=0;i<profiles.Length;i++){
            var model=setup(profiles[i]);
            model.Outside=new HashSet<int>{1208,1121,1120};
            clock.Restart();
            var warm=new RecipeSearch(model,local,inside,pool);
            bool hit=warm.TryCached((m,r)=>results[i]=r);
            clock.Stop();
            A(hit&&warm.CacheHit&&warm.SampledDirections==0&&results[i].Tested==0&&results[i].Forecasts==0,"unexpected search "+names[i]);
            if(pass>0)times[i].Add(clock.Elapsed.TotalMilliseconds);
        }
        for(int i=0;i<profiles.Length;i++){
            var cold=new RecipeSearch(setup(profiles[i]),local,inside);
            AutoPlan.Result independent=null;
            cold.Run(()=>false,(m,r)=>independent=r);
            var q=results[i].Pick;
            A(independent!=null&&AutoPlan.Verified(independent.Pick)&&!ReferenceEquals(q,independent.Pick)&&
                q.Metrics.Equals(independent.Pick.Metrics)&&PagePayload(q)==PagePayload(independent.Pick),"independent "+names[i]);
            Eq(q.Trial.Fulfilment,independent.Pick.Trial.Fulfilment);
            times[i].Sort();
            Console.WriteLine("CACHE {0} hits=21/21 median={1:F4} p95={2:F4} max={3:F4} ms",names[i],times[i][10],times[i][19],times[i][20]);
            A(times[i][19]<5,"slow cached weight switch "+names[i]);
        }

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
        miss("recipe",m=>m.Stock.RecipeIds=new Dictionary<int,int>{{1804,1}});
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
        var stale=new RecipeSearch(setup(balanced),local,inside,pool);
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
