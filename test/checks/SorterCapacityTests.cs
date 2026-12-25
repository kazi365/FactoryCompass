using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static Need SorterStage(int[] qty,int output,int kind=0){
        return new Need{Id=100,Rate=10000,Kind=kind,Recipe=new Formula{
            Id=200,Type=kind,Ticks=60,In=Enumerable.Range(1,qty.Length).ToArray(),
            Qty=qty,Out=new[]{100},Yield=new[]{output}}};
    }

    static void SorterBoundaries(Stock setup){
        var s=setup.Fresh();s.ArmTier=3;s.LegacyStack=1;
        Eq(120,ArmTransport.Rate(s,GameIds.SorterIII,3));
        // Give the single available input socket to the slower of two
        // equally loaded feeds. Do not count it for both materials.
        Eq(120,ArmTransport.RowLimit(s,SorterStage(new[]{3,3},1),800));
        Eq(360,ArmTransport.RowLimit(s,SorterStage(new[]{3},1),800));
        Eq(120,ArmTransport.RowLimit(s,SorterStage(new[]{1,1,1},1),800));
        Eq(1080,ArmTransport.RowLimit(s,SorterStage(new[]{1},10),2000));
        var side=SorterStage(new[]{1},1,5);
        side.Recipe.Out=new[]{100,101};side.Recipe.Yield=new[]{1,5};
        Eq(72,ArmTransport.RowLimit(s,side,800));
        var boosted=SorterStage(new[]{3,3},1);
        boosted.Gain=1.25;
        Eq(150,ArmTransport.RowLimit(s,boosted,800));
        var related=SorterStage(new[]{5,20,10,20,20},1);
        Eq(9,ArmTransport.RowLimit(s,related,11.25));
        Eq(6,related.OriginalSorterLimit);
        A(related.NearestInputs,"nearest lanes when three inputs are heavy");
        s.IntegratedMall=true;
        A(double.IsPositiveInfinity(ArmTransport.RowLimit(s,related,11.25)),"mall uses its own port model");
        s.IntegratedMall=false;
        A(double.IsPositiveInfinity(ArmTransport.RowLimit(s,SorterStage(new[]{1},1,2),5)),"lab uses column height");
        A(s.Used.Count==0,"sizing consumed stock");
    }

    // Isolate the physical stage from upstream recipe choices. The ray
    // receiver suite below independently exercises the complete ore DAG.
    static void SorterRecipes(Planner p,Stock stock){
        Action<int,int,int,int,double,int> test=(item,recipe,tier,arm,rate,machines)=>{
            var s=stock.Fresh();
            s.Feed=2;s.Tier=tier;s.BeltTier=3;s.ArmTier=arm;s.Limit=3600;
            s.RecipeIds=new Dictionary<int,int>{{item,recipe}};
            var model=new AutoPlan{Recipes=p,Stock=s,Family=k=>k,Product=item,PerMinute=rate,Outside=new HashSet<int>()};
            AutoPlan.Result chosen=null;
            model.Run(()=>false,r=>{if(r.Complete)chosen=r;});
            string name="recipe "+recipe+" at "+rate;
            A(chosen!=null && AutoPlan.Verified(chosen.Pick),name+" flow audit");
            var q=chosen.Pick;var chain=model.Chain;
            A(q.Single && q.Units[item].Count==machines && chain.Nodes[item].Recipe.Id==recipe,name+" equipment");
            if(tier==1)A(!chain.Nodes[item].NearestInputs && q.Parts<=45,name+" retained adequate low-tier row");
            var feed=chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            foreach(var caps in new[]{feed,new Dictionary<int,double>()}){
                var f=q.ForecastSupply(chain,chosen.Equipment,caps,()=>false,21600,false,10800);
                A(f.Seconds==21600&&AutoPlan.Safe(f)&&f.Rate[item]>=rate*FactoryCompass.FlowResult.Target,name+" delivery");
            }
        };
        test(1116,24,3,1,80,3);       // chemical plant
        test(1126,28,3,1,22.5,3);     // two crystal production routes
        test(1126,29,3,1,22.5,4);
        test(1607,142,3,1,45,5);
        test(2310,39,3,1,6,3);
        test(2316,119,3,1,4.5,2);
        test(3004,128,3,1,9,2);
        test(2208,72,1,2,6,2);        // rounding already covers transport
        Console.WriteLine("PASS eight pinned single-stage sorter cases");
    }

    static void SorterCase(Planner p,Stock stock,bool game,int arm,int stack,bool pile,
        double goal,int minimum,string dir,List<string> table,RecipeSearch.Cache cache,bool regular){
        const int product=2208;
        string key=(game?"game":"offline")+"-arm"+arm+"-stack"+stack+(pile?"-pile":"")+"-r"+goal.ToString("0.##");
        var s=stock.Fresh();
        s.Tier=3;s.Single=s.Factory=true;s.BeltTier=3;s.ArmTier=arm;s.LegacyStack=stack;
        s.InGame=game;s.Bag=id=>0;s.Spray=0;s.Limit=3600;
        s.Unlocked=id=>stock.Unlocked(id)&&(pile||id!=GameIds.PileSorter);
        if(regular){
            key="normal-"+key;
            s.Tier=0;s.Limit=45000;
            s.Unlocked=id=>stock.Unlocked(id)&&(pile||id!=GameIds.PileSorter)&&
                id!=GameIds.RecomposingAssembler&&id!=GameIds.NegentropySmelter&&id!=GameIds.SelfEvolutionLab;
            s.MachineIds=p.Recipes.Where(x=>x.Value.First().Type==0).ToDictionary(x=>x.Key,x=>GameIds.AssemblerIII);
        }
        var request=new AutoPlan{Recipes=p,Stock=s,Family=k=>k,Product=product,PerMinute=goal,Outside=new HashSet<int>()};
        var local=new Dictionary<int,LocalFeed>();
        var inside=new HashSet<int>();
        Func<bool> stop=()=>false;
        AutoPlan owner=null;AutoPlan.Result result=null;
        new RecipeSearch(request,local,inside,cache).Run(stop,(m,r)=>{if(r.Complete){owner=m;result=r;}});
        A(result!=null&&result.Pick!=null,key+" "+(result==null?"no result":result.Problem));
        var q=result.Pick;var chain=owner.Chain;var stage=chain.Nodes[product];
        A(AutoPlan.Verified(q)&&q.TransportBound>=.999999,key+" transport audit "+q.TransferProblem);
        A(stage.Machines.Count==minimum&&q.Units[product].Count==minimum,key+" assembly count "+
            stage.Machines.Count+"/"+q.Units[product].Count+" expected "+minimum);
        var feed=chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        A(chain.Steps.Count()>1&&stage.Recipe.In.All(i=>chain.Nodes[i].Recipe!=null)&&
            feed.Keys.All(i=>i>=GameIds.Water&&i<=GameIds.LastRawResource||i==GameIds.Hydrogen||
                i==GameIds.Deuterium||i==GameIds.Photon),key+" automatic cut to intermediate supply");
        if(game)A(q.Missing==q.Parts,key+" empty-bag construction cost");
        // Belts alone or modules joined by towers, but never loose pages.
        if(arm!=1)A(q.Layouts.Pages.Count==1&&(q.Single||q.Grouped&&q.Area<=11424),key+" avoid tower fragments on the full six-port stage");
        var parts=q.Layouts.Pages.SelectMany(bp=>bp.buildings).ToList();
        A(parts.All(b=>s.Unlocked(b.itemId)),key+" unlocked bill");
        var machines=parts.Where(b=>b.recipeId==stage.Recipe.Id).ToList();
        A(machines.Count==minimum&&machines.All(b=>b.itemId==GameIds.AssemblerIII),key+" actual production buildings");
        var arms=parts.Where(b=>Stock.IsArm(b.itemId)).ToList();
        if(arm>0)A(arms.All(b=>b.itemId==Stock.Arms[arm-1]),key+" forced sorter grade");
        if(!pile)A(!arms.Any(b=>b.itemId==GameIds.PileSorter),key+" locked sorter");
        var spans=new List<int>();
        foreach(var unit in machines){
            for(int i=0;i<stage.Recipe.In.Length;i++){
                int item=stage.Recipe.In[i];
                var incoming=arms.Where(b=>b.outputObj==unit&&b.filterId==item).ToList();
                double demand=goal*stage.Recipe.Qty[i]/(stage.Gain*stage.Recipe.Amount(product)*minimum);
                A(incoming.Sum(b=>ArmTransport.Rate(s,b))+1e-7>=demand,key+" material "+item);
                if(stage.Recipe.Qty[i]==stage.Recipe.Qty.Max())spans.AddRange(incoming.Select(ArmTransport.Span));
            }
            A(arms.Where(b=>b.inputObj==unit&&b.filterId==product).Sum(b=>ArmTransport.Rate(s,b))+1e-7>=goal/minimum,key+" export");
        }
        // Reopening the same cache must return the same accepted payloads.
        AutoPlan.Result warm=null;
        if(cache!=null)A(new RecipeSearch(request,local,inside,cache).TryCached((m,r)=>warm=r)&&warm!=null&&warm.Pick!=null&&
            warm.Pick.Layouts.Pages.Select(bp=>bp.ToBase64String().Split('"')[1]).SequenceEqual(
            q.Layouts.Pages.Select(bp=>bp.ToBase64String().Split('"')[1])),key+" cached result");
        Func<Dictionary<int,double>,FactoryCompass.FlowResult> run=caps=>q.Modular?
            q.ForecastModuleSupply(chain,result.Equipment,caps,stop,21600,10800):
            q.ForecastSupply(chain,result.Equipment,caps,stop,21600,false,10800);
        var full=run(new Dictionary<int,double>());
        var net=run(feed);
        foreach(var f in new[]{full,net})
            A(f.Seconds==21600&&AutoPlan.Safe(f)&&PlantBalance.At(f.Rate,product)>=goal*FactoryCompass.FlowResult.Target,
                key+" 6h "+PlantBalance.At(f.Rate,product).ToString("R")+" blocked "+f.FatalBlocked+"/"+f.SideBlocked);
        int page=0;
        foreach(var bp in q.Layouts.Pages){
            var text=bp.ToBase64String();
            var copy=RoundTrip(bp);Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
            GridCheck(copy);TransportGraph(copy,q);
            A(Layout.PasteClearance(copy),key+" paste clearance");
            A(ChainSheets.FitsPage(copy,s),key+" over limit");
            if(q.Modular)ChainSheets.ValidateModule(copy);
            page++;
            if(dir!="")File.WriteAllText(Path.Combine(dir,key+"-"+page+".txt"),text);
        }
        string row=string.Join("\t",new object[]{key,game,arm,stack,pile,goal,minimum,stage.OriginalSorterLimit,stage.SorterLimit,
            string.Join("/",spans.Distinct().OrderBy(x=>x)),chain.Steps.Count(),string.Join("/",feed.Keys.OrderBy(x=>x)),
            page,q.Parts,q.Missing,q.TransportBound,full.Rate[product].ToString("R"),full.FatalBlocked,full.SideBlocked,
            net.Rate[product].ToString("R"),net.FatalBlocked,net.SideBlocked});
        Console.WriteLine("PASS "+row);table.Add(row);
    }

    public static void SorterCapacityChecks(string fixture,string dir,string inventory,bool regular=false){
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Stock stock;var p=Vanilla(fixture,out stock);
        SorterBoundaries(stock);
        SorterRecipes(p,stock);
        var rows=new List<string>{"key\tInGame\tarmTier\tlegacyStack\tpileUnlocked\ttarget\tmachines\toriginalLimit\trowLimit\theavySpans\tstages\tfeeds\tpages\tparts\tmissing\ttransportBound\tfullRate\tfullFatal\tfullSide\tnetRate\tnetFatal\tnetSide"};
        var failures=new List<string>();var cache=new RecipeSearch.Cache();
        foreach(bool game in new[]{false,true}){
            if(inventory!="All"&&game!=(inventory=="InGame"))continue;
            // A cache also prepares every plan the sliders could reach, which
            // takes longer than the plan itself. One case replays it, the
            // others plan the same sheet without.
            var kept=regular&&!game?null:cache;
            Action<int,int,bool,double,int> check=(arm,stack,pile,rate,count)=>{
                try{SorterCase(p,stock,game,arm,stack,pile,rate,count,dir,rows,kept,regular);}
                catch(Exception e){failures.Add(e.Message);Console.WriteLine("FAIL "+e);}
                kept=null;
            };
            if(regular){
                check(3,1,false,11.25,2);
                check(2,1,false,11.25,3);
                check(3,2,false,11.25,1);
                check(0,1,false,11.25,2);
                check(0,1,true,11.25,1);
                continue;
            }
            check(3,1,false,6,1);
            check(3,1,false,6.01,1);
            check(3,1,false,9,1);
            check(3,1,false,9.01,2);
            check(3,1,false,11.25,2);
            check(2,1,false,11.25,3);
            check(1,1,false,11.25,5);
            check(3,2,false,11.25,1);
            check(4,1,true,11.25,1);
            check(0,1,false,11.25,2);
            check(0,1,true,11.25,1);
        }
        if(dir!="")File.WriteAllLines(Path.Combine(dir,inventory+"-sorters.tsv"),rows);
        A(failures.Count==0,string.Join("\n",failures.ToArray()));
        Console.WriteLine("PASS "+(rows.Count-1)+" sorter capacity cases, cache replay, full & net 21600 s");
    }
}
