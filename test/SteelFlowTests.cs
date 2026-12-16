using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static FactoryCompass.FlowResult WithOre(ChainSheets sheets,SupplyChain plan,Stock stock,double rate){
        return sheets.ForecastSupply(plan,stock,new Dictionary<int,double>{{GameIds.IronOre,rate}});
    }

    public static void SteelFlowChecks(Planner p,Stock stock,SupplyChain plan,ChainSheets q){
        const int ore=GameIds.IronOre, iron=GameIds.IronIngot, steel=GameIds.Steel;
        var original=q.Trial;
        var page=q.Layouts.Pages.Single();
        var parts=page.buildings;
        var head=parts.Single(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]==ore);
        var pickups=parts.Where(a=>Stock.Arms.Contains(a.itemId)&&a.filterId==ore).ToLookup(a=>a.inputObj);
        var taps=new List<BlueprintBuilding>();
        for(var tile=head;tile!=null;tile=tile.outputObj)
            if(pickups[tile].Any())taps.Add(pickups[tile].First());
        A(taps.Count==5,"five iron pickups along one belt");
        foreach(double feed in new[]{0,180,240,267,270,300,360}){
            var r=WithOre(q,plan,stock,feed);
            double expected=Math.Min(300,feed)/3;
            A(Math.Abs(r.Rate[steel]-expected)<1e-6,"ore-limited steel "+feed);
            A((r.Fulfilment>=FactoryCompass.FlowResult.Target)==(feed>=270),"steel target "+feed);
            A(Math.Abs(r.Load[head.index].Rate-3*expected)<1e-6,"raw belt head "+feed);
            if(feed>=270)A(r.Starved.Count==0,"idle spare capacity is not starvation");
            if(feed==180||feed==270){
                for(int i=0;i<5;i++){
                    var take=taps[i];
                    int furnace=take.outputObj.index;
                    double available=Math.Max(0,feed-i*60);
                    A(Math.Abs(r.Load[take.inputObj.index].Rate-available)<1e-6,"belt remainder "+i);
                    A(Math.Abs(r.Load[furnace].Rate-Math.Min(60,available))<1e-6,"smelter uptake "+i);
                    A(r.Starved.ContainsKey(furnace)==(feed==180&&i>=3),"starved tail "+i);
                }
                if(feed==180)A(r.Starved.Count(x=>x.Value==ore)==2&&r.Starved.Count(x=>x.Value==iron)==2,
                    "two iron/steel pairs lack input");
            }
        }
        A(original==q.Trial&&Math.Abs(q.Forecast(plan,stock).Rate[steel]-100)<1e-6,"full-feed forecast preserved");
        foreach(double bad in new[]{-1,double.NaN,double.PositiveInfinity}){
            bool rejected=false;
            try{WithOre(q,plan,stock,bad);}catch(ArgumentOutOfRangeException){rejected=true;}
            A(rejected,"invalid supply");
        }

        // Test throughput in isolation on a detached page. Never export these
        // artificial capacity changes or modify the selected blueprint.
        var probe=RoundTrip(page);
        q.Layouts.Pages[0]=probe;
        try{
            var slow=probe.buildings.Where(a=>Stock.Arms.Contains(a.itemId)&&a.filterId==ore).ToArray();
            foreach(var a in slow)a.parameters[0]=2;
            var limited=WithOre(q,plan,stock,300);
            A(Math.Abs(limited.Rate[steel]-75)<1e-6,"two-grid Mk.I arms cap five ore feeds at 225/min");
            foreach(var a in slow)a.itemId=GameIds.SorterII;
            A(Math.Abs(WithOre(q,plan,stock,300).Rate[steel]-100)<1e-6,"upgraded ore sorters");
        }finally{q.Layouts.Pages[0]=page;}

        var yellow=SteelStock(stock,1,1);
        var larger=Build(p,yellow,Basket(steel),130);
        var dual=SteelRun(p,yellow,130).Pick;
        A(dual.Single&&Math.Abs(WithOre(dual,larger,yellow,390).Rate[steel]-130)<1e-6&&
            Math.Abs(WithOre(dual,larger,yellow,360).Rate[steel]-120)<1e-6,
            "two inlet belts share one supply budget");
        var probeLanes=new SupplyTrial(dual,larger,yellow,steel,130);
        var lanes=probeLanes.Ports.Where(x=>x.IsLane).OrderBy(x=>x.Demand).ToArray();
        var total=probeLanes.Ports.Single(x=>!x.IsLane);
        A(lanes.Length==2&&lanes.All(x=>x.Limit==360)&&total.Count==2&&total.Limit==720,
            "deterministic aggregate and individual delivery points");
        var caps=new Dictionary<SupplyTrial.Port,double>{{lanes[0],390},{lanes[1],0}};
        var skew=probeLanes.Measure(caps);
        A(!skew.Met&&skew.OverCapacity&&Math.Abs(skew.Rate-60)<1e-5&&skew.Missing==ore,
            "excess feed on one belt cannot reach a disconnected row");
        caps[lanes[0]]=150;caps[lanes[1]]=240;
        A(probeLanes.Measure(caps).Met,"balanced feed can serve both rows");
        caps.Add(total,390);
        bool conflict=false;
        try{probeLanes.Measure(caps);}catch(ArgumentException){conflict=true;}
        A(conflict,"do not double-count aggregate and lane rates");
        foreach(double bad in new[]{-1,double.NaN,double.PositiveInfinity}){
            bool rejected=false;
            try{probeLanes.Measure(new Dictionary<SupplyTrial.Port,double>{{lanes[0],bad}});}
            catch(ArgumentOutOfRangeException){rejected=true;}
            A(rejected,"reject invalid per-belt delivery");
        }
        var longRow=Build(p,yellow,Basket(steel),181);
        var warmed=WithOre(ChainSheets.One(longRow,yellow),longRow,yellow,543);
        A(Math.Abs(warmed.Rate[steel]-181)<1e-6&&warmed.Starved.Count==0,
            "last pair starts after upstream buffer warm-up");
        var green=SteelStock(stock,2,1);
        var one=SteelRun(p,green,130).Pick;
        var greenPlan=Build(p,green,Basket(steel),130);
        var input=one.Layouts.Pages.Single().buildings.Single(b=>Stock.Belts.Contains(b.itemId)&&
            b.parameters.Length>0&&b.parameters[0]==ore);
        A(input.itemId==GameIds.BeltII&&Math.Abs(WithOre(one,greenPlan,green,390).Rate[steel]-130)<1e-6,
            "green belt carries 390/min");
        try{
            input.itemId=GameIds.BeltI;
            A(Math.Abs(WithOre(one,greenPlan,green,390).Rate[steel]-120)<1e-6,"yellow inlet caps feed at 360/min");
        }finally{input.itemId=GameIds.BeltII;}
        Console.WriteLine("PASS steel ore 180/270/300 -> 60/90/100, tail starvation, belt and arm throughput");
    }
}
