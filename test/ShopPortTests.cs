using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FactoryCompass;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // The public limited-feed UI accepts single production lines only.
        // Exercise the underlying solver on a continuous shop (no shelf caps).
        internal FlowResult ShopPortSample(SupplyChain plan,Stock s,Dictionary<int,double> caps){
            return SimulateFlow(plan,s,null,true,21600,false,caps,false,10800);
        }
    }
}

public static partial class ChainTests {
    static ShopPlan ShopPortPlan(Planner p,Stock s,int[] products,HashSet<int> buy=null){
        return new ShopPlanner(p,s,k=>k,products.ToDictionary(id=>id,id=>1),1,
            buy??new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
    }

    static void CheckShopGraph(ShopPlan plan){
        var q=plan.Layout;
        var stock=plan.Stock;
        var page=RoundTrip(q.Layouts.Pages.Single());
        Layout.Validate(page);Layout.ValidatePowerClearance(page);GridCheck(page);TransportGraph(page,q);
        InletPolicy.CheckStationAisles(page);
        A(Layout.AccessibleEnds(page)&&Layout.PasteClearance(page),"inaccessible mixed port");
        var actual=InletPolicy.Ports(page);
        var row=q.Layouts.Strips.Single();
        var demand=new ShopDemand(plan.Chain,q.Shelf);
        A(q.HasMixedPorts&&actual.Count==row.Feeds.Length&&q.ShopPorts.Count==actual.Count&&
            new HashSet<int>(actual.Keys).SetEquals(demand.Incoming.Keys),"incorrect external set");
        foreach(var choice in stock.Inlets.Choices)
            A(actual.ContainsKey(choice.Key)&&(int)actual[choice.Key]==choice.Value,"missing manual port "+choice.Key);
        int boxes=0,stations=0,bots=0;
        for(int i=0;i<row.Feeds.Length;i++){
            int id=row.Feeds[i];
            Eq(demand.Incoming[id],row.InletQuantities[i]);
            Eq(plan.Chain.Nodes[id].Import,row.InputRates[id]);
            var expected=InletPolicy.Kind(stock,id);
            A(q.ShopPorts[id]==expected&&actual[id]==expected,"wrong default for "+id);
            if(expected==InletKind.Station)stations++;
            if(expected!=InletKind.Box)continue;
            boxes++;
            var fleet=BoxSupply.Size(stock,id,Math.Max(1,Math.Ceiling(plan.Chain.Nodes[id].Import-1e-7)));
            var used=q.BoxSupplies[id];
            A(used.Count==fleet.Count&&used.Delay==fleet.Delay,"box sized from batch quantity");
            Eq(used.PerSecond,fleet.PerSecond);
            if(!stock.ExternalSender)bots+=used.Count;
        }
        int billed;q.Layouts.Bill.TryGetValue(GameIds.LogisticsBot,out billed);
        A(q.Bots==(boxes>0)&&q.Bots==row.Delivery&&q.Bots==q.Layouts.Delivery.Single()&&
            page.buildings.Count(InletPolicy.ExternalBox)==boxes&&q.BoxSupplies.Count==boxes&&
            q.Couriers==bots&&billed==bots,"wrong delivery bill");
        var towers=page.buildings.Where(b=>Layout.Tower(b.itemId)).ToList();
        A(q.TowerIn==(stations>0)&&q.Docks==towers.Count&&q.Docks<=ShopPlanner.TowerLimit,"wrong tower count");
        int dock=stations==0?0:stock.Dock!=0?stock.Dock:stations>12?2:1;
        A(q.ShopDock==dock&&towers.All(t=>t.itemId==(dock==2?GameIds.ILS:GameIds.PLS)),"wrong station type");
        if(stock.Narrow)A(!Layout.CompactTowers(page),"conservative spacing lost");
        A(page.buildings.Count(b=>Stock.IsBelt(b.itemId)&&b.inputObj!=null&&Layout.Tower(b.inputObj.itemId))==stations,
            "wrong number of tower sockets");
        if(q.Shelf.Count==0)return;
        var fill=q.Forecast(plan.Chain,stock);
        A(!fill.HasFatalStop&&fill.Fulfilment>=.999999&&fill.First.Count==q.Shelf.Count&&
            q.Shelf.All(p=>PlantBalance.At(fill.Made,p.Key)+1e-6>=p.Value),"mixed shop stalled");
    }

    static void ShopPortShelfCases(Planner p,Stock basis,int[] products){
        var settings=basis.Fresh();
        settings.Dock=2;settings.Limits=products.ToDictionary(id=>id,id=>settings.Stack(id));
        var original=ShopPortPlan(p,settings,products);
        var feeds=original.Layout.Layouts.Strips.Single().Feeds;
        int count=0;
        foreach(int id in feeds)foreach(int mode in new[]{1,2,3}){
            var s=settings.Fresh();
            s.Inlets=new InletPolicy(new Dictionary<int,int>{{id,mode}},30);
            var plan=ShopPortPlan(p,s,products);
            CheckShopGraph(plan);
            if(products.Length==10)
                A(new HashSet<int>(feeds).SetEquals(plan.Layout.ShopPorts.Keys),"single port changed the rest of the shop");
            count++;
        }
        for(int scenario=0;scenario<8;scenario++){
            var s=settings.Fresh();
            var ports=new Dictionary<int,int>();
            if(scenario<2){
                // Over twelve inputs still fit in three PLS banks once
                // actual boxes and bare heads are excluded from the count.
                s.Dock=1;
                for(int i=0;i<feeds.Length;i+=scenario==0?2:3)
                    ports[feeds[i]]=scenario==0&&i%4==0?2:1;
            }else if(scenario==2){
                s.Dock=0;
                foreach(int id in feeds)ports[id]=3;
            }else if(scenario==3||scenario==4){
                s.Dock=0;s.Mode=scenario==3?2:1;
                ports[feeds[2]]=scenario==3?1:3;
                ports[feeds[3]]=scenario==3?3:2;
            }else{
                s.Narrow=scenario==5;
                for(int i=0;i<feeds.Length;i++)ports[feeds[i]]=scenario==5?i%3+1:scenario-5;
            }
            s.Inlets=new InletPolicy(ports,30);
            CheckShopGraph(ShopPortPlan(p,s,products));
        }
        Console.WriteLine("{0} products, {1} feeds, {2} one-item edits and 8 preset combinations filled",
            products.Length,feeds.Length,count);
    }

    static void ShopPortContinuous(Planner p,Stock basis){
        var ids=new[]{GameIds.AssemblerI};
        var choices=new Dictionary<int,int>{{GameIds.IronIngot,1},{GameIds.Gear,2},{GameIds.CircuitBoard,3}};
        var buy=new HashSet<int>(choices.Keys);
        var s=basis.Fresh();s.Rates=new Dictionary<int,double>{{ids[0],6}};
        s.Inlets=new InletPolicy(choices,30);
        foreach(bool sender in new[]{false,true}){
            var stock=s.Fresh();stock.ExternalSender=sender;
            var plan=ShopPortPlan(p,stock,ids,buy);
            CheckShopGraph(plan);
            var caps=plan.Chain.Active.Where(stage=>stage.Import>1e-7).ToDictionary(stage=>stage.Id,stage=>stage.Import);
            var flow=plan.Layout.ShopPortSample(plan.Chain,plan.Stock,caps);
            A(flow.Seconds==21600&&!flow.HasFatalStop&&flow.Fulfilment>=FactoryCompass.FlowResult.Target,"six-hour mixed shop supply");
            foreach(int inlet in choices.Keys){
                var missing=new Dictionary<int,double>(caps);missing[inlet]=0;
                var dry=plan.Layout.ShopPortSample(plan.Chain,plan.Stock,missing);
                A(dry.Seconds==21600&&dry.Fulfilment==0,"phantom supply at "+inlet);
            }
            Console.WriteLine("21600 s, sender={0}, output {1:F3}/min, each disconnected input stops production",
                sender,flow.Rate[ids[0]]);
        }
        foreach(int fault in new[]{0,1,2,3}){
            var locked=s.Fresh();
            if(fault==0)locked.CanDeliver=false;
            if(fault==1)locked.CourierMaxAngle=0;
            if(fault==2)locked.Unlocked=id=>id!=GameIds.PLS&&id!=GameIds.ILS&&basis.Unlocked(id);
            if(fault==3){locked.CourierSpeed=.1;locked.Carry=1;}
            bool failed=false;
            try{ShopPortPlan(p,locked,ids,buy);}
            catch(InvalidOperationException ex){failed=ex.Message.Contains(fault==2?"物流塔":"配送");}
            A(failed,"unavailable manual transport silently replaced "+fault);
        }
        Console.WriteLine("Locked technology, range, tower and courier capacity rejected");
    }
    public static void ShopPorts(string fixture){
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Stock s;var p=Vanilla(fixture,out s);
        s.CanDeliver=s.InGame=s.IntegratedMall=s.PreferShopTech=true;
        s.CourierMaxAngle=180;s.CourierSpeed=20;s.Carry=20;s.Limit=45000;s.ShopBoundary=2;
        var products=new[]{2105,2104,2103,2040,2206,2208,2209,2212,2201,2202,2203,2204,2205};
        ShopPortShelfCases(p,s,products.Take(10).ToArray());
        ShopPortShelfCases(p,s,products);
        ShopPortContinuous(p,s);
    }
}
