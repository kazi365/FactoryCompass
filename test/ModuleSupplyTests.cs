using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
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
        A(q.Layouts.Strips.Count(r=>r.InputRates.ContainsKey(1001))>=2,"shared iron intake");
        double need=chain.Nodes[1001].Import;
        Eq(need,q.NetInlets[1001]);
        var cap=new Dictionary<int,double>{{1001,need}};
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

    public static void ModuleSupplyChecks(string file){
        Stock basic;
        var p=Vanilla(file,out basic);
        foreach(int id in new[]{1304,2902})RecycleSupplyChecks(p,basic,id);
        SharedModuleInput(p,basic,true);
        SharedModuleInput(p,basic,false);
        ModuleCoproduct(p,basic);
        foreach(int id in new[]{1130,1305,1803,1611})ModuleExports(p,basic,id);
    }
}
