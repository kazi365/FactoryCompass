using FactoryCompass;
using System;
using System.Linq;
using System.Collections.Generic;

public static partial class ChainTests {
    static void ExpectSpecialRate(ChainSheets q,Stock s,Dictionary<int,double> limits,double expected,string label){
        var f=q.ForecastSpecialSupply(s,limits);
        int id=q.SpecialProduct;
        // Overfeeding a piled loop can saturate every deuterium outlet.
        // The model must flag the blocked flow, not credit the extra hydrogen.
        bool saturated=q.IsFractionator&&s.Dock!=0&&s.StationStack>1&&limits[GameIds.Hydrogen]>expected+1e-6&&
            Math.Abs(expected-q.FeedSplitters*ArmTransport.Belt(GameIds.Belt(s.BeltTier)))<1e-6;
        A(f.HasFatalStop==saturated&&Math.Abs(f.Rate[id]-expected)<1e-5&&Math.Abs(f.Delivered[id]-expected)<1e-5,
            label+" expected "+expected+", delivered "+f.Rate[id]+", blocked "+f.FatalBlocked);
        A((f.Starved.Count>0)==(expected<q.SpecialTarget-1e-6),label+" starvation");
        if(expected==0)A(!f.First.ContainsKey(id)&&f.Made[id]==0,label+" no output without fresh feed");
        if(expected>0)A(f.First[id]>0&&f.First[id]<f.Seconds,label+" initial travel");
        if(q.IsFractionator){
            A(f.Starved.Values.All(x=>x==GameIds.Hydrogen),label+" fresh hydrogen");
            A(f.Made[id]<=limits[GameIds.Hydrogen]*f.Seconds/60+1e-6,label+" no hydrogen creation");
        }else{
            // A self-loop sorter serves either fresh feed, recycled material,
            // net output or a co-product. Each is limited by its actual span.
            var arms=q.Layouts.Pages.Single().buildings.Where(x=>Stock.Arms.Contains(x.itemId)).ToArray();
            A(arms.Length>0&&arms.All(x=>f.Load.ContainsKey(x.index)&&
                Math.Abs(f.Load[x.index].Limit-ArmTransport.Rate(s,x))<1e-6&&
                f.Load[x.index].Rate<=f.Load[x.index].Limit+1e-6),label+" physical arm capacities");
            if(limits.Count==1&&expected>0&&expected<q.SpecialTarget)
                A(f.Starved.ContainsValue(limits.Keys.Single()),label+" real deficient input");
        }
    }

    static int CheckSpecialInputs(ChainSheets q,Stock s){
        int id=q.SpecialProduct;
        double goal=q.SpecialTarget,capacity=q.Capacity[id];
        string label=id+"@"+goal+" belt"+s.BeltTier+" arm"+s.ArmTier+" dock"+s.Dock;
        // Spare installed towers are not a reason to increase the requested
        // external feed. Keep priming liquid and loop returns out of the budget.
        var net=q.NetInlets.Where(e=>e.Key!=q.Drug).ToDictionary(e=>e.Key,e=>e.Value*goal/capacity);
        var original=q.Trial;
        A(net.Count>0&&!net.ContainsKey(id),label+" fresh inputs only");
        var probe=new SupplyTrial(q,null,s,id,goal);
        var ports=probe.Ports.Where(x=>!x.IsLane).ToArray();
        A(ports.Length==net.Count&&ports.All(x=>Math.Abs(x.Demand-net[x.Item])<1e-6),
            label+" preview fresh feed at target, excluding seed and spray");
        var half=probe.Measure(ports.ToDictionary(x=>x,x=>x.Demand/2));
        A(Math.Abs(half.Suggested-goal/2)<1e-5&&half.Waiting>0,label+" preview uses special flow");
        if(probe.Ports.Any(x=>x.IsLane)){
            var off=probe.Measure(probe.Ports.Where(x=>x.IsLane).ToDictionary(x=>x,x=>0.0));
            A(off.Rate==0,label+" cutting each fresh inlet stalls the loop");
        }
        ExpectSpecialRate(q,s,net,goal,label+" exact");
        ExpectSpecialRate(q,s,net.ToDictionary(e=>e.Key,e=>e.Value/2),goal/2,label+" half");
        ExpectSpecialRate(q,s,net.ToDictionary(e=>e.Key,e=>0.0),0,label+" empty");
        ExpectSpecialRate(q,s,net.ToDictionary(e=>e.Key,e=>e.Value*2*capacity/goal),capacity,label+" excess");
        if(net.Count>1)
            foreach(var e in net)
                ExpectSpecialRate(q,s,new Dictionary<int,double>{{e.Key,e.Value/2}},goal/2,label+" half "+e.Key);
        A(q.Trial==original&&q.Capacity[id]==capacity,label+" no replacement of benchmark");
        return 4+(net.Count>1?net.Count:0);
    }

    // Reducing one segment of the actual return should limit repeated passes,
    // even when the fresh quota greatly exceeds the conversion rate.
    static void FractionBottleneck(Stock basic){
        var s=basic.Fresh();s.BeltTier=3;s.Routing=1;s.Fractionate=true;
        var q=ChainSheets.FractionateOne(s,18);
        var limited=new Dictionary<int,double>{{GameIds.Hydrogen,100}};
        ExpectSpecialRate(q,s,limited,18,"one fast tower");
        var tail=q.Layouts.Pages.Single().buildings.Single(x=>Stock.Belts.Contains(x.itemId)&&
            x.outputObj!=null&&x.outputObj.itemId==GameIds.Splitter&&x.outputToSlot==0);
        tail.itemId=GameIds.BeltI;
        tail.modelIndex=(short)s.Model(GameIds.BeltI);
        var slow=q.ForecastSpecialSupply(s,limited);
        A(Math.Abs(slow.Rate[GameIds.Deuterium]-3.6)<1e-6,"one slow return limits all passes");
        limited[GameIds.Hydrogen]=3;
        var cold=q.ForecastSpecialSupply(s,limited,null,1200);
        var warm=q.ForecastSpecialSupply(s,limited);
        A(cold.Rate[GameIds.Deuterium]<2.99&&Math.Abs(warm.Rate[GameIds.Deuterium]-3)<1e-6,
            "cold return differs from steady makeup");
        foreach(double bad in new[]{-1.0,double.PositiveInfinity,double.NaN}){
            bool rejected=false;
            try{q.ForecastSpecialSupply(s,new Dictionary<int,double>{{GameIds.Hydrogen,bad}});}
            catch(ArgumentOutOfRangeException){rejected=true;}
            A(rejected,"invalid makeup");
        }
    }

    // Only this in-memory fixture is downgraded. The search preference still
    // says tier III, so deriving speeds from the preference would fail here.
    static void RefinerySorterMargin(ChainSheets q,Stock s){
        var arms=q.Layouts.Pages.Single().buildings.Where(x=>Stock.Arms.Contains(x.itemId)).ToArray();
        foreach(var arm in arms){
            arm.itemId=GameIds.SorterI;
            arm.modelIndex=(short)s.Model(GameIds.SorterI);
        }
        var limits=q.NetInlets.Where(e=>e.Key!=q.Drug).ToDictionary(e=>e.Key,e=>e.Value);
        var flow=q.ForecastSpecialSupply(s,limits);
        A(Math.Abs(flow.Rate[GameIds.RefinedOil]-189)<1e-6,"accelerated reforming with tier I arms");
        foreach(int item in new[]{GameIds.Coal,GameIds.RefinedOil}){
            var arm=arms.First(x=>x.filterId==item&&
                (item==GameIds.Coal?x.outputObj:x.inputObj).itemId==GameIds.Refinery);
            var load=flow.Load[arm.index];
            double limit=item==GameIds.Coal?30:90;
            A(Math.Abs(load.Limit-limit)<1e-6&&Math.Abs(load.Rate-limit*.9)<1e-6,
                "three-tile coal input and one-tile gross oil output");
        }
    }

    static int CheckReturnLayout(ChainSheets before,ChainSheets after,Stock s){
        int id=before.SpecialProduct;
        var old=before.Layouts.Pages.Single();
        var bp=after.Layouts.Pages.Single();
        var copy=RoundTrip(bp);
        Layout.Validate(copy);Layout.ValidatePowerClearance(copy);GridCheck(copy);
        if(s.Spray>0)AssertStraightSprayExit(copy);
        A(before.Capacity[id]==after.Capacity[id] && before.Units[id].Count==after.Units[id].Count &&
            before.FeedSplitters==after.FeedSplitters && before.FeedPilers==after.FeedPilers &&
            before.Discharge.Count==after.Discharge.Count && before.SideOutlets.Count==after.SideOutlets.Count,
            "special loop sizing and outlets");
        A(bp.dragBoxSize_x<=old.dragBoxSize_x && bp.dragBoxSize_y<=old.dragBoxSize_y &&
            Layout.Approaches(copy).Fits(Layout.Approaches(old)),"special return envelope");
        if(before.Area==after.Area)return 0;
        A(before.DominantLayout(after) && Layout.AccessibleEnds(copy),"special return cost and leads");
        AssertPublished(after,s);
        return 1;
    }

    static void DedicatedProcessChecks(Planner planner,Stock basic){
        var s=basic.Fresh();
        s.Single=false;s.Factory=true;s.LabDepth=1;s.Feed=2;s.Shape=1;
        s.Tier=1;s.BeltTier=3;s.ArmTier=4;s.CanDeliver=true;
        int count=0;
        foreach(int mode in new[]{1,2})foreach(int id in new[]{6005,6006,1114,1123,1121,1122}){
            s.Mode=mode;
            var plan=Build(planner,s,new Dictionary<int,int>{{id,12}},5);
            var raw=s.Fresh();raw.KeepLanes=true;
            var split=ChainSheets.Make(plan,raw);
            var joined=ChainSheets.Make(plan,s);
            var page=RoundTrip(joined.Layouts.Pages.Single());
            Layout.Validate(page);Layout.ValidatePowerClearance(page);GridCheck(page);
            foreach(var arm in page.buildings.Where(b=>Stock.IsArm(b.itemId)&&b.filterId==id&&
                b.inputObj.itemId==GameIds.ParticleCollider&&b.outputObj.itemId==GameIds.SmallStorage))
                A(Math.Abs(arm.localOffset_y2-arm.localOffset_y)>2.3&&Math.Abs(arm.localOffset_x2-arm.localOffset_x)<1,
                    "collider output socket too close");
            A(split.Layouts.Pages.Count>1&&joined.Area<=split.Area&&joined.Parts<=split.Parts&&
                joined.Units[id].Count==split.Units[id].Count&&joined.Couriers<=split.Couriers&&
                joined.TransportBound>=.999999&&Layout.AccessibleEnds(page),"join dedicated stage "+id);
            var trial=joined.Forecast(plan,s);
            A(AutoPlan.Safe(trial)&&trial.Fulfilment>=.999999,"joined process supply "+id);
            var limits=s.Fresh();
            limits.Limit=joined.Parts;
            A(ChainSheets.Make(plan,limits).Layouts.Pages.Count==1,"allow exactly full process page");
            limits.Limit--;
            var capped=ChainSheets.Make(plan,limits);
            A(capped.Layouts.Pages.Count>1&&capped.LargestPage<=limits.Limit,"dedicated process page cap");
            limits.Limit=0;limits.SiteWidth=page.dragBoxSize_x-1;
            A(ChainSheets.Make(plan,limits).Layouts.Pages.Count>1,"dedicated process site width");
            count++;
        }
        // 400/min fits a fast belt. Neither a 360/min belt nor a depot
        // with 4 items per trip and 6 m/s can feed the whole row.
        s.Mode=1;
        var labs=Build(planner,s,new Dictionary<int,int>{{6001,20}},20);
        A(ChainSheets.Make(labs,s).Layouts.Pages.Count==1,"full lab bank on fast belt");
        s.BeltTier=1;
        A(ChainSheets.Make(labs,s).Layouts.Pages.Count>1,"preserve parallel slow belts");
        s.Mode=2;s.BeltTier=3;s.Carry=4;s.CourierSpeed=6;
        A(ChainSheets.Make(labs,s).Layouts.Pages.Count>1,"preserve parallel supply boxes");
        // Even with sufficient nominal capacity the shared depot's arrival
        // schedule can leave the far end short during the measured window.
        s.LabDepth=3;s.Carry=8;
        foreach(int id in new[]{1117,1130})foreach(int tier in new[]{3,4}){
            s.ArmTier=tier;
            var plan=Build(planner,s,new Dictionary<int,int>{{id,30}},8);
            var stage=ChainSheets.Make(plan,s);
            A(AutoPlan.Safe(stage.Forecast(plan,s)),"delivery rate at the last machine "+id+"/"+tier);
        }
        Console.WriteLine("Dedicated stages OK: {0} single pages, rate, area, limits, belt and courier capacity",count);
    }

    public static void SpecialSupplyChecks(string file){
        Stock basic;
        var planner=Vanilla(file,out basic);
        DedicatedProcessChecks(planner,basic);
        int lines=0,runs=0,shortRings=0,shortLoops=0;
        foreach(int tier in new[]{1,2,3,4}){
            var s=basic.Fresh();
            s.BeltTier=tier==4?1:tier;s.ArmTier=tier;
            s.Dock=tier==4?0:tier-1;s.StationStack=4;
            if(tier==1)s.Routing=1;
            if(tier>=3){s.Spray=2;s.Grade=3;s.SelfSpray=true;}
            if(tier==4){s.StackInput=4;s.StackOutput=4;}
            s.Fractionate=true;
            foreach(int target in new[]{3,180,1800}){
                if(target==1800&&tier==1)continue; // more than ten unstacked rings
                var q=ChainSheets.FractionateOne(s,target);
                shortRings+=CheckReturnLayout(ChainSheets.BuildFractionateOne(s,target),q,s);
                runs+=CheckSpecialInputs(q,s);lines++;
            }
            s.Fractionate=false;
            foreach(int id in new[]{GameIds.Hydrogen,GameIds.Graphite,GameIds.RefinedOil}){
                s.LoopRecipe=id==GameIds.RefinedOil?121:58;
                var q=ChainSheets.LoopOne(planner,s,planner.Loops[s.LoopRecipe],id,180,k=>k);
                shortLoops+=CheckReturnLayout(ChainSheets.BuildLoopOne(planner,s,planner.Loops[s.LoopRecipe],id,180,k=>k),q,s);
                runs+=CheckSpecialInputs(q,s);lines++;
                if(tier==3&&id==GameIds.RefinedOil)RefinerySorterMargin(q,s);
            }
        }
        FractionBottleneck(basic);
        A(shortRings>0 && shortLoops>0,"compact both ring and refinery returns");
        Console.WriteLine("Tighter return layouts: {0} fractionation and {1} refinery",shortRings,shortLoops);
        Console.WriteLine("Special supply OK: {0} layouts, {1} feed cases, slow return, cold start and sorter checks",lines,runs);
    }
}
