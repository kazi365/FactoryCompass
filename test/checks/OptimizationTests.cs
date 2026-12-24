using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static void WeightAndGateChecks(){
        var custom=new OptimizeWeights(9,7,2,2);
        Eq(.45,custom.Area);Eq(.35,custom.Parts);Eq(.1,custom.Power);Eq(.1,custom.Raw);
        foreach(var w in OptimizeWeights.Presets)Eq(1,w.Area+w.Parts+w.Power+w.Raw);
        foreach(var w in new[]{new OptimizeWeights(0,0,0,0),new OptimizeWeights(-1,0,0,2),
                              new OptimizeWeights(double.NaN,1,2,3)}){
            Eq(.30,w.Area);Eq(.25,w.Parts);Eq(.20,w.Power);Eq(.25,w.Raw);
        }
        var a=new Objective(10,20,30,40);var b=new Objective(20,10,15,80);
        var min=Objective.Min(new[]{a,b});
        Eq(.3+.25*2+.2*2+.25,a.Score(OptimizeWeights.Balanced,min));
        Eq(1,new Objective().Score(custom,new Objective()));
        var safe=Candidate(20,120,1);safe.Raw=200;safe.Power=100;
        safe.Trial.Backpressure=120;
        A(AutoPlan.Safe(safe.Trial),"meeting the target permits main-lane backpressure");
        A(AutoPlan.Safe(Candidate(1,1,1-1e-10).Trial)&&!AutoPlan.Safe(Candidate(1,1,1-2e-10).Trial),
            "steady fulfilment tolerance");
        var blocked=Candidate(1,1,1);blocked.Trial.FatalBlocked=1;
        var side=Candidate(1,1,1);side.Trial.SteadySideBlocked=1;
        var starved=Candidate(1,1,.999998);starved.Trial.Waiting=100;
        var missing=Candidate(1,1,1,1);var oversized=Candidate(2,121,1);
        A(!AutoPlan.Safe(blocked.Trial)&&!AutoPlan.Safe(side.Trial)&&!AutoPlan.Safe(starved.Trial),"throughput veto");
        foreach(var w in OptimizeWeights.Presets){
            var winner=AutoPlan.Recommend(new[]{blocked,side,starved,missing,oversized,safe},120,w);
            A(winner==safe,"weights cannot override throughput, blockage, stock or page limit");
        }
        A(!ChainSheets.FitsPage(safe.Layouts.Pages.Single(),new Stock{SiteWidth=19}),"site width");
        Console.WriteLine("PASS normalization, relative scoring and hard constraints");
    }

    static void UnitAndSprayChecks(Planner p,Stock basic){
        double sec,min;
        A(RateInput.Try("0.125",true,out sec),"fractional seconds");
        A(RateInput.Try("7.5",false,out min),"fractional minutes");
        Eq(7.5,min);Eq(min,sec);
        for(int i=0;i<20;i++){
            bool seconds=i%2==0;
            A(RateInput.Try(RateInput.Show(min,seconds),seconds,out min),"unit round trip");
        }
        Eq(sec,min);
        foreach(double target in new[]{1e-6,1.0,10000.0,1.23456789}){
            double round;
            A(RateInput.Try(RateInput.Show(target,true),true,out round),"input bounds "+target);
            Eq(target,round);
        }
        var spec=new PlanSpec{Factory=true,Orders=new Dictionary<int,int>{{1101,1}},
            Rates=new Dictionary<int,double>{{1101,min}}};
        Eq(sec,PlanSpec.Parse(spec.Encode()).Rates[1101]);
        var chain=new SupplyChain(p,basic,k=>k,spec.Orders,min,new HashSet<int>(),new PlantBalance(),false);
        Eq(sec,chain.Nodes[1101].Final);Eq(sec,chain.Nodes[1001].Import);
        A(!RateInput.Try("0",false,out min)&&!RateInput.Try("167",true,out min),"invalid goal");
        // Standard route, no spray used in the manufacture of the drug.
        // Diamond = 2, graphene = (6+0.5)/2, nanotubes = (3*3.25+3)/2.
        foreach(var entry in new Dictionary<int,double>{{1141,1},{1142,4},{1143,14.375}})
            Eq(entry.Value,RawValuation.Total(p,new Dictionary<int,double>{{entry.Key,1}}));
        var s=basic.Fresh();s.Tier=2;s.Spray=1;s.SelfSpray=true;s.Grade=3;s.Doses=60;s.Bonus=.25;
        A(s.NetDoses==74,"self-spray must consume one charge");
        // 92.5 ingots require 74 spray charges. One bottle is consumed at
        // the inlet; the self-spray loop must not count another bottle.
        var coated=new SupplyChain(p,s,k=>k,spec.Orders,92.5,new HashSet<int>(),new PlantBalance(),false);
        var line=ChainSheets.One(coated,s);
        Eq(74,line.NetInlets[1001]);Eq(1,line.Bottles);Eq(1,line.NetInlets[1143]);
        Eq(88.375,RawValuation.Total(p,line.NetInlets));
        A(AutoPlan.Safe(line.Forecast(coated,s)),"self-sprayed line");
        Console.WriteLine("PASS 0.125/s = 7.5/min, spec round trip, drug 1 / 4 / 14.375, net 74 charges");
    }

    static void ColliderSideChecks(Planner planner,Stock basic){
        foreach(int belt in new[]{1,2,3}){
            var stock=basic.Fresh();
            stock.BeltTier=belt;stock.ArmTier=1;stock.AutoSpray=true;
            var task=new AutoPlan{Recipes=planner,Product=1122,PerMinute=10,Stock=stock,Family=i=>i,
                Outside=new HashSet<int>{1120,1121,1208}};
            AutoPlan model=null;AutoPlan.Result result=null;
            new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
                ()=>false,(m,r)=>{if(r.Complete){model=m;result=r;}});
            A(result!=null && AutoPlan.Verified(result.Pick),"collider at 10/min with pinned Mk.I sorters");
            var line=result.Pick;
            var page=RoundTrip(line.Layouts.Pages.Single());
            var arms=page.buildings.Where(b=>Stock.IsArm(b.itemId) && b.filterId==1120).ToArray();
            A(arms.Length==2 && arms.All(b=>b.itemId==Stock.Arms[0] && b.inputObj.recipeId==74 &&
                b.outputObj.itemId==Stock.Belts[belt-1]) && arms.Select(b=>b.inputFromSlot).Distinct().Count()==2 &&
                arms.Select(b=>b.outputObj.index).Distinct().Count()==2,"two distinct co-product taps");
            Eq(10,line.NetInlets[1208]);Eq(10,line.Surplus[1120]);
            var feed=line.ForecastSupply(model.Chain,result.Equipment,line.NetInlets,null,21600,false,10800);
            A(AutoPlan.Safe(feed) && feed.Rate[1122]>=10*FactoryCompass.FlowResult.Target &&
                feed.Vented[1120]>=10*FactoryCompass.FlowResult.Target,"collider finite feed and hydrogen outlet");
        }
        Console.WriteLine("PASS collider co-product capacity with pinned Mk.I sorters on all belt tiers");
    }

    public static void OptimizationChecks(string file){
        Stock basic;var p=Vanilla(file,out basic);p.Preference=RoutePreference.Standard;
        WeightAndGateChecks();UnitAndSprayChecks(p,basic);ColliderSideChecks(p,basic);
        const int product=1804;
        // Page preference is applied after the preset winner is chosen.
        // Check the exported default AND the original optimizer winner,
        // reaching the latter through the same switch as the workbench.
        var defaults=new List<ChainSheets>();
        var picks=new List<ChainSheets>();
        var names=new[]{"Balanced","Compact","Economy","Resources"};
        foreach(var weights in OptimizeWeights.Presets){
            var s=basic.Fresh();s.Weights=weights;s.AutoSpray=true;
            var task=new AutoPlan{Recipes=p,Product=product,PerMinute=6,Stock=s,Family=i=>i,
                Outside=new HashSet<int>{1120,1121,1208}};
            var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>());
            AutoPlan.Result result=null;AutoPlan model=null;
            search.Run(()=>false,(m,r)=>{if(r.Complete){result=r;model=m;}});
            A(result!=null&&result.Pick!=null,"1804 "+names[picks.Count]+" "+(result==null?"no result":result.Problem));
            var recommended=result.Pick;
            defaults.Add(recommended);
            var original=result.AlternativePages;
            if(original!=null){
                A(recommended.ModulesBeforePlacement==original && recommended.Level.Count<original.Level.Count &&
                    FairSheet(original,recommended) &&
                    recommended.Power<=original.Power+1e-6 && recommended.TotalMW<=original.TotalMW+1e-6 &&
                    recommended.Missing<=original.Missing && recommended.PackedSupply,"invalid 1804 page trade");
                Eq(recommended.Raw,original.Raw);
                Eq(recommended.Bottles,original.Bottles);
            }
            for(int pass=0;pass<(original==null?1:2);pass++){
                if(pass>0)result.SwitchPages();
                var q=result.Pick;var trial=q.Trial;
                A(AutoPlan.Safe(trial)&&trial.Seconds>0&&trial.Rate[product]>=6-1e-9,"unsafe 1804");
                Eq(1,trial.Fulfilment);Eq(q.Raw,RawValuation.Total(p,q.NetInlets));
                Eq(q.Power,RecipeSearch.Route(model,result).MW);
                foreach(var page in q.Layouts.Pages){
                    A(ChainSheets.FitsPage(page,s),"oversize");
                    var copy=RoundTrip(page);Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
                    GridCheck(copy);TransportGraph(copy,q);
                }
                Console.WriteLine("1804 {0}: area={1} parts={2} MW={3:F4} raw={4:F4} rate={5:F5} fatal/side={6}/{7}",
                    names[picks.Count]+(pass==0?" default":" compact pages"),q.Area,q.Parts,q.Power,q.Raw,trial.Rate[product],trial.FatalBlocked,trial.SteadySideBlocked);
            }
            A(result.Pick==(original??recommended),"1804 compact selection");
            picks.Add(result.Pick);
            result.SwitchPages();
            A(result.Pick==recommended && result.AlternativePages==original,"1804 default round trip");
        }
        // The sheet that gets built counts, not the sum of loose pages. Two
        // presets may agree on it, but none may lose on its own goal.
        A(defaults.Count==4 && defaults.Select(q=>q.Metrics).Distinct().Count()>=3 &&
            defaults[1].Area==defaults.Min(q=>q.Area) && defaults[2].Power<defaults[0].Power &&
            defaults[3].Raw<defaults[0].Raw,"1804 default preset focus");
        Eq(defaults.Min(q=>q.Power),defaults[2].Power);Eq(defaults.Min(q=>q.Raw),defaults[3].Raw);
        A(picks.Count==4&&picks.Select(q=>q.Metrics).Distinct().Count()>=3,"distinct plans");
        A(picks[1].Area==picks.Min(q=>q.Area)&&picks[1].Parts==picks.Min(q=>q.Parts),"compact optimum");
        Eq(picks.Min(q=>q.Power),picks[2].Power);Eq(picks.Min(q=>q.Raw),picks[3].Raw);
        A(picks[1].Area<=picks[0].Area&&picks[1].Parts<=picks[0].Parts&&
            picks[2].Power<picks[0].Power&&picks[3].Raw<picks[0].Raw,"presets must improve their focus");
        Console.WriteLine("PASS 1804 at 6/min: feasible sheets, each preset leads on its own goal");
    }
}
