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
        var inside=ws.IndependentInputs(true,pins,buy);
        A(pins.Count==0&&!inside.Overlaps(orders.Keys)&&inside.Contains(component)==(!import&&!ownShelf),"shelf boundary");
        var plan=new ShopPlanner(planner,s,k=>k,orders,1,buy,inside,DualSurplus(component)).ChooseBus(()=>false);
        CheckBus(plan,true);
        var q=plan.Layout;
        var demand=new ShopDemand(plan.Chain,q.Shelf);
        var final=plan.Chain.Nodes[target.Item];
        new Assistant(ws).CheckNotice(plan.Chain,component,!import&&!ownShelf);
        double needed=DualConsumption(final,component,target.Shelf,true);
        Eq(needed+(ownShelf?s.Limits[component]:0),demand.Total[component]);
        Eq(import?needed:0,PlantBalance.At(demand.Incoming,component));
        A(plan.External.Contains(component)==import&&q.Layouts.Strips.Single().Feeds.Contains(component)==import&&
            plan.Chain.Steps.Any(n=>n.Id==component)!=import,"wrong shop stage or inlet");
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
        Console.WriteLine("Dual-target notices and callbacks passed. 6 line simulations at 21600 s, 8 shops to full shelves.");
    }
}
