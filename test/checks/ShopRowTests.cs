using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

namespace FactoryCompass {
    internal sealed partial class Layout {
        internal static int[][] ShopFeedRows(Stock stock,SupplyChain plan){
            var l=new Layout(stock);
            l.SelectLineBelt();
            l.Expand(plan,false);
            return l.paths.Where(c=>c.External).Select(c=>c.Sinks.Select(r=>r.Row.Jobs.Count).ToArray()).ToArray();
        }
    }
    public sealed partial class ChainSheets {
        // One piece a second enters a belt. After 5 seconds it gets to a sorter that
        // takes .4 of it, and after 12 to one that would take everything.
        internal static double[] BeltStopSample(){
            var first=new BeltStop{Travel=5,Passed=new double[8]};
            var last=new BeltStop{Before=first,Travel=7};
            var entered=new double[13];
            double taken=0;
            var seen=new double[61];
            for(int second=1;second<=60;second++){
                first.Reach(second,entered);last.Reach(second,entered);
                foreach(var stop in new[]{first,last}){
                    double sent=Math.Max(0,Math.Min(stop==first?.4:10,stop.Free(taken)));
                    stop.Taken+=sent;taken+=sent;
                    if(stop==last)seen[second]=sent;
                }
                entered[second%entered.Length]=second;
                first.Passed[second%first.Passed.Length]=first.Arrived-first.Taken;
            }
            return seen.Concat(new[]{first.Taken,last.Taken,taken}).ToArray();
        }
    }
}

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
        if(part=="Same"){
            // The game plans with helpers at work and may have none to spare.
            var texts=new List<string>();
            int helpers=Workers.Helpers;
            foreach(int many in new[]{helpers,0}){
                Workers.Helpers=many;
                try{
                    var one=RowShop(fixture,0,2003,2013,2020,2103,2206,2303,2305,2309);
                    texts.Add(BlueprintCopy.Body(one.Layout.Layouts.Pages.Single()));
                    Console.WriteLine(many+" helpers: "+one.Layout.Area+" cells, "+one.Layout.Docks+" towers");
                }finally{Workers.Helpers=helpers;}
            }
            A(helpers>0,"helpers at work");
            A(texts[0]==texts[1],"the same shop with helpers and without");
            return;
        }
        if(part=="Close"){
            // Every second one of 45 goods. No close rows passed the trial for the
            // thirteen steps from glass to titanium alloy, so they stood far apart
            // and the sheet took 27,200 cells. With aisles of one width between the
            // sections it still took 23,400.
            var many=RowShop(fixture,0,2001,2003,2012,2014,2030,2101,2103,2105,2107,2202,2204,2206,2209,2211,2213,2302,2304,2306,2308,2310,2312,2314,2901);
            Console.WriteLine("23 kinds on "+many.Layout.Area+" cells, full "+many.Layout.Trial.Seconds+" s");
            A(many.Layout.Trial.Fulfilment>=.999999&&!many.Layout.Trial.HasFatalStop,"all 23 shelves fill");
            A(many.Layout.Area<=23000,"close rows and aisles for 23 kinds: "+many.Layout.Area);
            return;
        }
        if(part=="Order"){
            // A closed shop makes its parts in line sections, outside the shelf
            // layout. An empty bag must not turn their main feeds into slow belts.
            Stock basis;
            var planner=Vanilla(fixture,out basis);
            // Two exits ordered at 870/min each round up to eight 120/min
            // smelters apiece. They cannot both take ore from one 1800/min belt.
            var cold=basis.Fresh();
            cold.InGame=cold.ShopClosed=cold.PreferShopTech=cold.Factory=cold.Single=true;
            cold.BeltTier=3;cold.ArmTier=3;cold.Dock=2;cold.StationStack=1;
            cold.ShopMachines[1]=2315;
            cold.ExitLanes=new Dictionary<int,double[]>{{1101,new[]{870.0,870.0}}};
            var ingots=new SupplyChain(planner,cold,k=>k,new Dictionary<int,int>{{1101,1}},1740,
                new HashSet<int>{1001},new PlantBalance(),false,false,new Dictionary<int,double>());
            var feeds=Layout.ShopFeedRows(cold,ingots);
            Console.WriteLine("Cold shop feed rows "+string.Join(" / ",feeds.Select(a=>string.Join("+",a))));
            A(feeds.SelectMany(a=>a).Sum()==16,"rounded smelter rows");
            A(feeds.All(a=>a.Sum()*120<=1800),"cold shop ore peak exceeds a belt");
            var stacked=cold.Fresh();stacked.StationStack=2;
            A(Layout.ShopFeedRows(stacked,ingots).Length==1,"two layers can serve both rows");
            var ground=stacked.Fresh();ground.Dock=0;
            A(Layout.ShopFeedRows(ground,ingots).Length==2,"an outside belt cannot borrow a station's stack");
            var exact=cold.Fresh();
            exact.ExitLanes=new Dictionary<int,double[]>{{1101,new[]{810.0,930.0}}};
            var boundaryRows=Layout.ShopFeedRows(exact,ingots);
            A(boundaryRows.Length==1&&boundaryRows[0].Sum()==15,"a full belt still fits");
            var shared=exact.Fresh();
            shared.ShelfPeaks=new Dictionary<int,List<double>>{{1101,new List<double>{1800,0}}};
            var reserved=Layout.ShopFeedRows(shared,ingots).SelectMany(a=>a).ToArray();
            A(reserved.Sum()>15&&reserved.Contains(8),"reserve only on the shared shelf exit");
            var equal=shared.Fresh();
            equal.ExitLanes=new Dictionary<int,double[]>{{1101,new[]{869.1,869.9}}};
            var tied=Layout.ShopFeedRows(equal,ingots).SelectMany(a=>a).ToArray();
            A(tied.Length==2&&tied[0]==tied[1]&&tied[0]>8,"outlets with the same label can trade places");
            var tap=new BlueprintBuilding{itemId=2001};
            var relay=new BlueprintBuilding{itemId=2001,outputObj=new BlueprintBuilding{itemId=2001}};
            var direct=new BlueprintBuilding{recipeId=1};
            var far=new BlueprintBuilding{recipeId=2};
            var links=new[]{new[]{tap,direct},new[]{tap,relay},new[]{relay.outputObj,far},new[]{relay.outputObj,tap}};
            var reached=ChainSheets.ShelfTargets(tap,links.ToLookup(a=>a[0],a=>a[1])).ToArray();
            A(reached.Length==2&&reached.Contains(direct)&&reached.Contains(far),"count direct and relayed shelf consumers once");
            var line=basis.Fresh();
            line.InGame=line.ShopClosed=line.PreferShopTech=true;
            line.IntegratedMall=false;line.Bag=id=>0;
            foreach(int tier in Enumerable.Range(1,Stock.Belts.Length)){
                line.Unlocked=id=>Array.IndexOf(Stock.Belts,id)<tier;
                for(int choice=0;choice<=tier;choice++){
                    var sample=line.Fresh();sample.BeltTier=choice;
                    A(sample.Take(Stock.Belts)==Stock.Belts[(choice==0?tier:choice)-1],
                      "closed shop feed, unlocked "+tier+", selected "+choice);
                }
                if(tier<Stock.Belts.Length){
                    var locked=line.Fresh();locked.BeltTier=tier+1;
                    bool rejected=false;
                    try{locked.Take(Stock.Belts);}catch(InvalidOperationException){rejected=true;}
                    A(rejected,"unavailable manual belt must be rejected");
                }
            }
            var starter=line.Fresh();starter.PreferShopTech=false;
            starter.Bag=id=>id==Stock.Belts[0]?100:0;
            A(starter.Take(Stock.Belts)==Stock.Belts[0],"starter shop uses available belts");
            line.ShopClosed=false;
            A(line.Take(Stock.Belts)==Stock.Belts[0],"a regular line still follows inventory");
            // Five cells east, up a ramp, two cells east and three north.
            var way=new List<float[]>();
            for(int x=0;x<5;x++)way.Add(new float[]{x,0,0});
            way.Add(new float[]{5,0,.5f});
            for(int x=6;x<9;x++)way.Add(new float[]{x,0,1});
            for(int y=1;y<4;y++)way.Add(new float[]{8,y,1});
            foreach(int axis in new[]{0,1})foreach(int by in new[]{-9,-3,-2,2,7}){
                var next=Layout.StretchWay(way,axis,by);
                // Three cells of a straight piece can go when one has to stay.
                A((next!=null)==(axis==0?by>=-3:by>=-2),"way along "+axis+" by "+by);
                if(next==null)continue;
                A(next.Count==way.Count+by,"every cell between the ends counts: "+next.Count);
                A(next.Skip(1).Zip(next,(b,a)=>Math.Abs(b[0]-a[0])+Math.Abs(b[1]-a[1])).All(d=>d==1),"no gap in a stretched way");
                A(next.Count(c=>c[2]==.5f)==1,"the ramp stays");
                var end=next.Last();
                A(end[0]==8+(axis==0?by:0)&&end[1]==3+(axis==1?by:0),"the end moves with its section");
            }
            var seen=ChainSheets.BeltStopSample();
            A(seen.Take(13).All(v=>v<1e-9)&&seen[13]>0,"nothing reaches the end of a belt before its time: "+string.Join(" ",seen.Take(16)));
            A(Enumerable.Range(20,41).All(i=>Math.Abs(seen[i]-.6)<1e-9),"the end of a belt gets what the first sorter leaves");
            A(Math.Abs(seen[61]-.4*55)<1e-9&&Math.Abs(seen[62]-.6*48)<1e-9&&Math.Abs(seen[63]-seen[61]-seen[62])<1e-9,"goods under way are not taken: "+seen[61]+" "+seen[62]);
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
            A(flow.First[GameIds.PLS]>150,"the shelf of planetary stations may be served last");
            // With the other order the next shelf waits until this one is full.
            A(flow.First[GameIds.ILS]>200,"the next recipe may be served last");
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
            if(row.Any(x=>x.Maker.localOffset_y>x.Belt.localOffset_y&&row.Any(y=>y.Maker.localOffset_y<y.Belt.localOffset_y&&
                Math.Abs(y.Belt.localOffset_x-x.Belt.localOffset_x)<=8)))folded++;
        var tanks=all.Where(b=>b.itemId==2106).ToArray();
        var rest=all.Where(b=>b.itemId!=2106&&!Stock.IsBelt(b.itemId)&&!Stock.IsArm(b.itemId)).ToArray();
        // Rows and columns that only the tanks and the belts to them need.
        double left=rest.Min(b=>b.localOffset_x),right=rest.Max(b=>b.localOffset_x),low=rest.Min(b=>b.localOffset_y),high=rest.Max(b=>b.localOffset_y);
        double beyond=tanks.Max(t=>Math.Max(Math.Max(left-t.localOffset_x,t.localOffset_x-right),Math.Max(low-t.localOffset_y,t.localOffset_y-high)));
        Console.WriteLine("sheet "+page.dragBoxSize_x+"x"+page.dragBoxSize_y+" cells "+shop.Layout.Area+" parts "+all.Length+" shared belts "+folded+
            " tanks "+tanks.Length+" beyond "+beyond+" last first "+shop.Layout.Trial.First.Values.DefaultIfEmpty(0).Max()+" s full "+shop.Layout.Trial.Seconds+" s");
        A(shop.Layout.Shelf.Keys.All(id=>shop.Layout.Trial.First.ContainsKey(id)),"every shelf receives its first item");
        A(shop.Layout.Trial.Fulfilment>=.999999&&!shop.Layout.Trial.HasFatalStop,"all shelves fill");
        A(folded>0,"long rows of the parts share their belts");
        // 23,142 before the sections were drawn together.
        A(shop.Layout.Area<=22300,"a shop of 14 kinds from ore on 22,300 cells: "+shop.Layout.Area);
        // Belts beside the outermost machines take two cells anyway.
        A(beyond<=2,"tanks stand between the rows, not outside");
    }
}
