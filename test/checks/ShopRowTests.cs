using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static ShopPlan RowShop(string fixture,int boundary,params int[] ids){
        Stock basic;var p=Vanilla(fixture,out basic);
        var s=basic.Fresh();
        s.LabDepth=15;s.StationStack=s.StackInput=s.StackOutput=4;s.LegacyStack=6;
        s.Facilities=new FacilityProfile(78.4,200,warpDrive:true);
        var no=new HashSet<int>{2316,2317,2318,2319,2902};
        s.Unlocked=id=>!no.Contains(id)&&basic.Unlocked(id);p.CanBuild=s.Unlocked;
        s.InGame=s.PreferShopTech=s.Bidirectional=s.IntegratedMall=true;s.Bag=id=>99999;
        s.ShopBoundary=boundary;s.Limits=ids.ToDictionary(i=>i,s.Stack);
        return ShopPlanner.Build(p,s,Basket(ids),new[]{1.0,.5,.25},new[]{boundary},boundary==0,k=>k,
            new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>(),()=>false);
    }
    public static void ShopRows(string fixture,string part){
        if(part=="Order"){
            // Every sorter at a machine may be the one the game serves first. The
            // station that goes on to the next recipe must not count for the shelf.
            var plan=RowShop(fixture,1,GameIds.PLS,GameIds.ILS);
            var parts=plan.Layout.Layouts.Pages.Single().buildings;
            int recipe=plan.Chain.Nodes[GameIds.PLS].Recipe.Id;
            var ways=parts.Where(b=>Stock.IsArm(b.itemId)&&b.inputObj.recipeId==recipe).ToArray();
            A(ways.Length==2&&ways.Count(b=>b.outputObj.itemId==GameIds.SmallStorage)==1,"one way to the shelf and one to the next recipe");
            var flow=plan.Layout.Forecast(plan.Chain,plan.Stock);
            Console.WriteLine("shelf of planetary stations "+flow.First[GameIds.PLS]+" s, of interstellar ones "+flow.First[GameIds.ILS]+" s, full "+flow.Seconds+" s");
            A(flow.Fulfilment>=.999999,"both shelves fill");
            A(flow.First[GameIds.PLS]>flow.First[GameIds.ILS],"the forecast counts on the building order that suits it");
            return;
        }
        var shop=RowShop(fixture,0,2003,2013,2020,2102,2103,2104,2206,2210,2305,2308,2309,2310,2311,2314);
        var page=RoundTrip(shop.Layout.Layouts.Pages.Single());
        Layout.Validate(page);Layout.ValidatePowerClearance(page);TransportGraph(page,shop.Layout);
        var all=page.buildings;
        // Machines of one recipe on both sides of a belt that carries the same good.
        int folded=0;
        foreach(var row in all.Where(b=>Stock.IsArm(b.itemId)&&(Stock.IsBelt(b.inputObj.itemId)!=Stock.IsBelt(b.outputObj.itemId)))
            .Select(b=>new{Arm=b,Belt=Stock.IsBelt(b.inputObj.itemId)?b.inputObj:b.outputObj,Maker=Stock.IsBelt(b.inputObj.itemId)?b.outputObj:b.inputObj})
            .Where(x=>x.Maker.recipeId>0)
            .GroupBy(x=>x.Maker.recipeId+" "+x.Arm.filterId+" "+x.Belt.localOffset_y+" "+Stock.IsBelt(x.Arm.inputObj.itemId)))
            if(row.Any(x=>x.Maker.localOffset_y>x.Belt.localOffset_y)&&row.Any(x=>x.Maker.localOffset_y<x.Belt.localOffset_y))folded++;
        var tanks=all.Where(b=>b.itemId==2106).ToArray();
        var rest=all.Where(b=>b.itemId!=2106&&!Stock.IsBelt(b.itemId)&&!Stock.IsArm(b.itemId)).ToArray();
        // Rows and columns that only the tanks and the belts to them need.
        double left=rest.Min(b=>b.localOffset_x),right=rest.Max(b=>b.localOffset_x),low=rest.Min(b=>b.localOffset_y),high=rest.Max(b=>b.localOffset_y);
        double beyond=tanks.Max(t=>Math.Max(Math.Max(left-t.localOffset_x,t.localOffset_x-right),Math.Max(low-t.localOffset_y,t.localOffset_y-high)));
        Console.WriteLine("sheet "+page.dragBoxSize_x+"x"+page.dragBoxSize_y+" cells "+shop.Layout.Area+" parts "+all.Length+" shared belts "+folded+
            " tanks "+tanks.Length+" beyond "+beyond+" full "+shop.Layout.Trial.Seconds+" s");
        A(shop.Layout.Trial.Fulfilment>=.999999&&!shop.Layout.Trial.HasFatalStop,"all shelves fill");
        A(folded>0,"long rows of the parts share their belts");
        A(shop.Layout.Area<=25000,"a shop of 14 kinds from ore on 25,000 cells: "+shop.Layout.Area);
        // Belts beside the outermost machines take two cells anyway.
        A(beyond<=2,"tanks stand between the rows, not outside");
    }
}
