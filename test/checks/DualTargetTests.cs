using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    // Both cases use a lower tier that is itself a supported shelf product.
    // The measured local surplus would normally allow an automatic cut.
    static Dictionary<int,LocalFeed> DualSurplus(int item){
        return new Dictionary<int,LocalFeed>{{item,new LocalFeed{Stock=100,Made=3600,Measured=true}}};
    }
    static double DualConsumption(Need consumer,int component,double goal,bool batch){
        var recipe=consumer.Recipe;
        double cycles=goal/(consumer.Gain*recipe.Amount(consumer.Id));
        return (batch?Math.Ceiling(cycles):cycles)*recipe.Qty[Array.IndexOf(recipe.In,component)];
    }
    static void DualLine(ProductionWorkspace ws,Planner planner,Stock basis,RecipeSearch.Cache cache,
        int component,bool import,bool warm){
        var target=ws.Selected;
        double goal;
        A(!target.Inventory,"expected a rate target");
        A(RateInput.Try(target.Rate,target.Seconds,out goal),"invalid rate");
        var outside=new HashSet<int>();
        if(import)outside.Add(component);
        var pins=new HashSet<int>();
        var inside=ws.IndependentInputs(false,pins,outside);
        A(pins.Count==0&&!inside.Contains(target.Item)&&inside.Contains(component)!=import,"rate target boundary");
        var request=new AutoPlan{Recipes=planner,Product=target.Item,PerMinute=goal,Stock=basis.Fresh(),
            Family=k=>k,Outside=outside};
        var search=new RecipeSearch(request,DualSurplus(component),inside,cache);
        AutoPlan model=null;
        AutoPlan.Result result=null;
        search.Run(()=>false,(m,r)=>{if(r.Complete){model=m;result=r;}});
        A(result!=null&&result.Pick!=null,result==null?"missing line":result.Problem);
        A(search.CacheHit==warm,"wrong cached boundary");
        var q=result.Pick;var chain=model.Chain;var final=chain.Nodes[target.Item];
        new Assistant(ws).CheckNotice(chain,component,!import);
        Eq(goal,final.Final);
        A(chain.Steps.Count(n=>n.IsFinal)==1&&q.Shelf.Count==0,"shelf goal leaked into line");
        var child=chain.Nodes[component];
        double need=DualConsumption(final,component,goal,false);
        Eq(need,child.Input);
        Eq(import?need:0,child.Import);
        A(q.NetInlets.ContainsKey(component)==import&&q.Units.ContainsKey(component)!=import&&
          chain.Steps.Any(n=>n.Id==component)!=import,"wrong line stage or inlet");
        A(!result.AutomaticFeeds.Contains(component),"implicit line connection");
        AssertPublished(q,result.Equipment);
        var caps=chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        var flow=q.Modular?q.ForecastModuleSupply(chain,result.Equipment,caps,()=>false,21600,10800):
            q.ForecastSupply(chain,result.Equipment,caps,()=>false,21600,false,10800);
        A(flow.Seconds==21600&&AutoPlan.Safe(flow)&&PlantBalance.At(flow.Rate,target.Item)>=goal*FactoryCompass.FlowResult.Target,
            "line failed six-hour net supply");
        Console.WriteLine("Line {0} goal={1}/min component={2} import={3}/min cached={4} 6h={5:F4}/min",
            target.Item,goal,component,child.Import,search.CacheHit,flow.Rate[target.Item]);
    }

    static void DualShop(ProductionWorkspace ws,Planner planner,Stock basis,int component,bool import){
        var target=ws.Selected;
        A(target.Inventory,"expected an inventory target");
        var s=basis.Fresh();
        s.IntegratedMall=true;s.ShopBoundary=2;
        s.Limits=ws.Shelves.ToDictionary(row=>row.Item,row=>row.Shelf);
        var orders=ws.Shelves.ToDictionary(row=>row.Item,row=>1);
        var buy=new HashSet<int>();var pins=new HashSet<int>();
        if(import)buy.Add(component);
        bool ownShelf=orders.ContainsKey(component);
        // What another target makes is not on offer, but the shop is free to buy it.
        var claimed=ws.IndependentInputs(true,pins,buy);
        A(pins.Count==0&&!claimed.Overlaps(orders.Keys)&&claimed.Contains(component)==(!import&&!ownShelf),"shelf boundary");
        var feeds=ShopPlanner.Unclaimed(DualSurplus(component),claimed);
        A(feeds.ContainsKey(component)!=claimed.Contains(component),"claimed supply on offer");
        var plan=new ShopPlanner(planner,s,k=>k,orders,1,buy,pins,feeds).ChooseBus(()=>false);
        CheckBus(plan,true);
        var q=plan.Layout;
        var demand=new ShopDemand(plan.Chain,q.Shelf);
        var final=plan.Chain.Nodes[target.Item];
        bool made=plan.Chain.Steps.Any(n=>n.Id==component);
        A(made||!ownShelf,"ordered item imported");
        A(!made||!import,"bought item is made");
        new Assistant(ws).CheckNotice(plan.Chain,component,made&&!ownShelf);
        double needed=DualConsumption(final,component,target.Shelf,true);
        Eq(needed+(ownShelf?s.Limits[component]:0),demand.Total[component]);
        Eq(made?0:needed,PlantBalance.At(demand.Incoming,component));
        A(plan.External.Contains(component)!=made&&q.Layouts.Strips.Single().Feeds.Contains(component)!=made,"wrong shop stage or inlet");
        A(!plan.External.Overlaps(orders.Keys)&&q.Shelf.Count==orders.Count,"ordered item imported or shelf lost");
        var flow=q.Forecast(plan.Chain,plan.Stock);
        A(flow.Fulfilment>=.999999&&flow.FatalBlocked==0&&flow.SideBlocked==0,"shop stalled");
        foreach(var row in ws.Shelves){
            Eq(row.Shelf,demand.Goals[row.Item]);
            A(PlantBalance.At(flow.Made,row.Item)+1e-6>=row.Shelf,"shelf not filled");
        }
        Console.WriteLine("Shop {0} cap={1} component={2} import={3} units ownShelf={4} filled={5}s",
            target.Item,target.Shelf,component,PlantBalance.At(demand.Incoming,component),ownShelf,flow.Seconds);
    }

    static string Size(ShopPlan q){return q.Layout.Parts+" parts "+q.Layout.Docks+" towers full after "+q.Layout.Trial.Seconds+" s";}
    // A choice about one common material must not change the rest of the shop.
    static void ChosenSources(Planner planner,Stock basis){
        var logistics=new[]{2003,2014,2103,2104,2105};
        var wide=new[]{2003,2014,2102,2103,2104,2105,2106,2201,2202,2205,2211,2212,2301,2302,2305,2306,2307,2308,2309,2310,2311,2312,2313};
        Func<int[],int[],int,int[],int[],ShopPlan> build=(ids,modes,limit,buy,make)=>{
            var s=basis.Fresh();s.InGame=s.IntegratedMall=s.Single=s.Factory=true;s.Bag=i=>99999;s.Limit=limit;s.Mode=1;
            s.PreferShopTech=s.Bidirectional=true;s.StackInput=s.StackOutput=4;
            s.Unlocked=i=>i<2316||i>2319;s.Limits=ids.ToDictionary(i=>i,s.Stack);
            return ShopPlanner.Build(planner,s,Basket(ids),new[]{1.0,.5,.25},modes,modes.Length>1,i=>i,new HashSet<int>(buy),new HashSet<int>(make),
                new Dictionary<int,LocalFeed>(),()=>false);
        };
        var none=new int[0];var auto=new[]{4,5,0};
        foreach(var ids in new[]{logistics,wide}){
            var plain=build(ids,auto,0,none,none);
            // The large shop takes half a minute each time. Iron goes into
            // nearly all of it, strange matter was the one that failed.
            foreach(int item in ids==wide?new[]{1101,1127}:new[]{1101,1104,1201,1127}){
                var bought=build(ids,auto,0,new[]{item},none);var made=build(ids,auto,0,none,new[]{item});
                Console.WriteLine("Choice "+ids.Length+" for "+item+": plain "+Size(plain)+", bought "+Size(bought)+", made "+Size(made));
                // By the forecast. It said 141 against 63 minutes for bought iron,
                // and the game's own code needed 68 against 58.
                foreach(var q in new[]{bought,made}){
                    CheckBus(q,true);
                    A(q.Layout.Shelf.Count==ids.Length&&q.Layout.Trial.Fulfilment>=.999999,"shelves with a choice for "+item);
                    A(q.Layout.Parts<=3*plain.Layout.Parts&&q.Layout.Trial.Seconds<=2.5*plain.Layout.Trial.Seconds+600,"a choice for "+item+" blew the shop up: "+q.Layout.Parts+" parts "+q.Layout.Trial.Seconds+" s");
                }
                A(!bought.Chain.Steps.Any(n=>n.Id==item),"bought "+item+" is made");
                A(made.Chain.Steps.Any(n=>n.Id==item)==made.Chain.Nodes.ContainsKey(item),"chosen step "+item);
            }
        }
        // Only raw materials come in, whatever carries them, and nothing is
        // bought to save time.
        var early=new[]{2001,2011,2101,2201,2203,2302};
        foreach(var ids in new[]{early,logistics,wide})foreach(int mode in new[]{0,1,4,5}){
            var own=build(ids,new[]{mode},0,none,none);
            CheckBus(own,true);
            var trial=own.Layout.Trial;
            Console.WriteLine("Raw "+ids.Length+" mode "+mode+": "+own.Layout.Layouts.Pages[0].dragBoxSize_x+"x"+own.Layout.Layouts.Pages[0].dragBoxSize_y+" "+own.Layout.Parts+" parts, first pieces after "+trial.First.Values.Max()+" s, full after "+trial.Seconds+" s");
            A(own.Layout.InSections&&own.Hastened.Length==0&&own.Layout.Layouts.Strips[0].Feeds.All(id=>ShopPlanner.Raw(id)||id==GameIds.Hydrogen||id==GameIds.Deuterium||id==2207),"parts from outside, mode "+mode);
            A(trial.First.Count==ids.Length&&trial.Fulfilment>=.999999&&trial.FatalBlocked==0,"shelves of the raw shop, mode "+mode);
        }
        // A blueprint that may not be that large buys parts, and says so.
        var small=build(logistics,new[]{0},1500,none,none);
        A(small.Layout.Parts<=1500&&small.OrePreviewParts>1500&&small.External.Any(ShopPlanner.Component),"shop above the blueprint limit");
        // One feed more than the stations hold is no reason to make a dozen steps more.
        var many=new[]{2003,2014,2020,2030,2103,2105,2106,2201,2209,2304,2306,2310,2311,2313,2315};
        foreach(int mode in new[]{4,5}){
            var full=build(many,new[]{mode},0,none,none);
            CheckBus(full,true);
            Console.WriteLine("Stations "+mode+": "+full.Layout.Parts+" parts, full after "+full.Layout.Trial.Seconds+" s, "+full.Chain.Steps.Count()+" steps");
            A(full.Layout.Trial.Fulfilment>=.999999&&full.Layout.Trial.Seconds<=3600,"slow tower shop "+mode+" "+full.Layout.Trial.Seconds);
        }
    }

    static void DualPair(Planner planner,Stock basis,int product,int component){
        var ws=new ProductionWorkspace();
        var line=ws.Add(product,basis.Stack(product),false);
        var shelf=ws.Add(product,basis.Stack(product),true);
        var part=ws.Add(component,basis.Stack(component),true);
        A(line.Key!=shelf.Key&&ws.Targets.Count==3,"duplicate target collapsed");
        line.Rate="6";shelf.SetShelf(2*basis.Stack(product),basis.Stack(product));
        var cache=new RecipeSearch.Cache();
        ws.Select(line);
        DualLine(ws,planner,basis,cache,component,false,false);
        DualLine(ws,planner,basis,cache,component,true,false);
        // Changing the independent bin cannot affect this line's bill or cache key.
        shelf.SetShelf(basis.Stack(product),basis.Stack(product));
        DualLine(ws,planner,basis,cache,component,false,true);

        ws.Remove(part);
        var other=ws.Add(component,basis.Stack(component),false);
        other.Rate="37";
        ws.Select(shelf);
        DualShop(ws,planner,basis,component,false);
        DualShop(ws,planner,basis,component,true);
        // Neither independent rate contributes to batch quantities.
        line.Rate="72";other.Rate="141";
        DualShop(ws,planner,basis,component,false);
        ws.Add(component,basis.Stack(component),true);
        ws.Select(shelf);
        DualShop(ws,planner,basis,component,false);
    }

    public static void DualTargets(string fixture){
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Stock stock;var planner=Vanilla(fixture,out stock);
        stock.Limit=45000;stock.InGame=true;
        DualPair(planner,stock,GameIds.BeltII,GameIds.BeltI);
        DualPair(planner,stock,GameIds.SorterII,GameIds.SorterI);
        ChosenSources(planner,stock);
        Console.WriteLine("Dual-target notices and callbacks passed. 6 line simulations at 21600 s, 8 shops to full shelves.");
    }
}
