using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    // A plan that was drawn once is shown again without a search as long as
    // the player asks for the same thing. A running factory changes the bag
    // and the stocks every second, and that must not count as a new question.
    public static void PlanShelf(string file){
        Stock basic;
        var p=Vanilla(file,out basic);p.Preference=RoutePreference.Standard;
        int[] items=File.ReadLines(file).Where(x=>x.StartsWith("I|")).Select(x=>int.Parse(x.Split('|')[1])).OrderBy(i=>i).ToArray();
        basic.InGame=true;
        var none=new HashSet<int>();
        Func<int,double,bool,AutoPlan> order=(id,rate,closed)=>{
            var s=basic.Fresh();s.AutoSpray=true;s.Weights=OptimizeWeights.Balanced;s.Closed=closed;
            return new AutoPlan{Recipes=p,Product=id,PerMinute=rate,Stock=s,Family=i=>i,Outside=new HashSet<int>(),ItemIds=items,Technology="1001=1+"};
        };
        // Whole lines repeated, sections and a plain line. The first two never
        // reached the older pool at all.
        var orders=Workers.Map(3,i=>{
            var m=i==0?order(1210,90,true):i==1?order(GameIds.WhiteMatrix,60,true):order(1804,6,false);
            if(i<2)m.Stock.Zone=Latitude.Zones(200)[0];
            if(i==2)m.Outside=new HashSet<int>{1120,1121,1208};
            var clock=Stopwatch.StartNew();
            AutoPlan model=null;AutoPlan.Result result=null;
            new RecipeSearch(m,new Dictionary<int,LocalFeed>(),none,new RecipeSearch.Cache()).Run(()=>false,(a,r)=>{if(r.Complete){model=a;result=r;}});
            A(result!=null&&AutoPlan.Verified(result.Pick),"plan to keep "+m.Product+" "+(result==null?"":result.Problem));
            return Tuple.Create(m,model,result,clock.Elapsed.TotalSeconds);
        });
        A(orders[1].Item3.Pick.InSections||orders[1].Item3.Pick.Modular,"a long line in sections or copies");
        var shelf=new PlanShelf();
        foreach(var o in orders)shelf.Keep(PlanKey.Request(o.Item1,none),o.Item2,o.Item3.Copy(),o.Item3);
        foreach(var o in orders){
            var q=o.Item3.Pick;
            var again=order(o.Item1.Product,o.Item1.PerMinute,o.Item1.Stock.Closed);again.Outside=new HashSet<int>(o.Item1.Outside);again.Stock.Zone=o.Item1.Stock.Zone;
            int belts=q.Layouts.Bill.Where(b=>Stock.IsBelt(b.Key)).Sum(b=>b.Value),all=q.Layouts.Bill.Values.Sum();
            again.Stock.Bag=id=>Stock.IsBelt(id)?1000000:0;again.Technology="1001=1+,3001=7+";
            // The planet makes plenty of everything. No sheet relies on it.
            var busy=items.ToDictionary(i=>i,i=>new LocalFeed{Measured=true,Made=100000,Stock=5000+i,Inventory=i});
            AutoPlan model=null;AutoPlan.Result seen=null;
            var clock=Stopwatch.StartNew();
            int recounted=0;
            bool hit=shelf.Find(PlanKey.Request(again,none),again.Stock,busy,(m,r)=>{model=m;seen=r;},x=>recounted++);
            double ms=clock.Elapsed.TotalMilliseconds;
            A(hit&&seen.Pick==q&&seen.Repeat==o.Item3.Repeat&&seen.Complete&&!seen.Preparing,"kept plan "+again.Product);
            A(q.Missing==all-belts&&seen.Pick.Layouts.Short==all-belts,"shortfall follows the bag "+again.Product);
            A(model.Stock.Bag==again.Stock.Bag&&seen.Equipment.Bag==again.Stock.Bag&&
                (seen.AlternativeEquipment==null||seen.AlternativeEquipment.Bag==again.Stock.Bag),"bag of the kept plan");
            A(recounted>0,"the older pool lets go of a recounted sheet");
            recounted=0;shelf.Find(PlanKey.Request(again,none),again.Stock,busy,(m,r)=>{},x=>recounted++);
            A(recounted==0,"the same bag leaves the older pool alone");
            seen.Equipment.MachineIds[1]=2;seen.SwitchPages();
            AutoPlan.Result third=null;
            A(shelf.Find(PlanKey.Request(again,none),again.Stock,busy,(m,r)=>third=r)&&third.Pick==q&&
                !third.Equipment.MachineIds.ContainsKey(1),"a switched view leaves the kept plan alone");
            Console.WriteLine("SHELF {0} planned in {1:F1} s, shown again in {2:F1} ms, parts {3}, sheets {4} x {5}, {6}",again.Product,o.Item4,ms,
                q.Parts,q.Layouts.Pages.Count,seen.Repeat,q.InSections?"sections":q.Modular?"modules":"line");
        }
        var plain=orders[2];
        Action<string,Action<AutoPlan>> miss=(name,change)=>{
            var m=order(1804,6,false);m.Outside=new HashSet<int>{1120,1121,1208};change(m);
            A(!shelf.Find(PlanKey.Request(m,none),m.Stock,new Dictionary<int,LocalFeed>(),(a,r)=>{}),"stale plan after "+name);
        };
        miss("product",m=>m.Product=1210);
        miss("rate",m=>m.PerMinute=7);
        miss("weights",m=>m.Stock.Weights=OptimizeWeights.Compact);
        miss("supply",m=>m.Outside.Remove(1208));
        miss("unlock",m=>m.Stock.Unlocked=id=>id!=1001&&basic.Unlocked(id));
        miss("belt",m=>m.Stock.BeltTier=2);
        miss("machine",m=>m.Stock.MachineIds=new Dictionary<int,int>{{1804,GameIds.AssemblerI}});
        miss("closed",m=>m.Stock.Closed=true);
        miss("tower",m=>m.Stock.Dock=2);
        miss("blueprint limit",m=>m.Stock.Limit=300);
        miss("latitude",m=>m.Stock.Zone=Latitude.Zones(200)[1]);
        miss("spray",m=>m.Stock.AutoSpray=false);
        var inside=new HashSet<int>{1303};
        var own=order(1804,6,false);own.Outside=new HashSet<int>{1120,1121,1208};
        A(!shelf.Find(PlanKey.Request(own,inside),own.Stock,new Dictionary<int,LocalFeed>(),(a,r)=>{}),"stale plan after making it here");

        // Goods taken from the planet have to be there still.
        var key=PlanKey.Request(plain.Item1,none);
        var borrowed=plain.Item3.Copy();var need=plain.Item2.Chain.Active.First(n=>n.Import>1e-7);
        borrowed.AutomaticFeeds=new HashSet<int>{need.Id};
        Func<double,bool> with=made=>{
            shelf.Keep(key,plain.Item2,borrowed,borrowed);
            return shelf.Find(key,plain.Item1.Stock,new Dictionary<int,LocalFeed>{{need.Id,new LocalFeed{Measured=true,Made=made,Stock=100}}},(a,r)=>{});
        };
        A(with(need.Import*2)&&!with(need.Import*.5)&&with(need.Import),"local supply of a kept plan");

        // The player left while the comparison was still being drawn.
        var early=plain.Item3.Copy();early.Preparing=true;early.Alternatives=null;
        shelf.Keep(key,plain.Item2,early.Copy(),early);
        AutoPlan.Result view=null;
        A(shelf.Find(key,plain.Item1.Stock,new Dictionary<int,LocalFeed>(),(a,r)=>view=r)&&view.Unfinished&&!view.Preparing,"broken off comparison");
        early.Alternatives=plain.Item3.Alternatives??new List<ConstructionCost>().AsReadOnly();
        A(shelf.Find(key,plain.Item1.Stock,new Dictionary<int,LocalFeed>(),(a,r)=>view=r)&&!view.Unfinished&&view.Alternatives!=null,"late comparison");

        // The editor found that the sheet does not hold its rate.
        var good=plain.Item3.Pick.Trial;
        shelf.Keep(key,plain.Item2,plain.Item3.Copy(),plain.Item3);
        plain.Item3.Pick.Trial=null;
        A(!shelf.Find(key,plain.Item1.Stock,new Dictionary<int,LocalFeed>(),(a,r)=>{}),"a sheet that failed its measurement");
        plain.Item3.Pick.Trial=good;
        shelf.Keep(key,plain.Item2,plain.Item3.Copy(),plain.Item3);

        int before=shelf.Count;
        shelf.Forget(plain.Item3.Pick.RankingCopy());
        A(shelf.Count==before-1,"an edited sheet is not kept");
        for(int i=1;i<=20;i++){var m=order(1804,i+100,false);shelf.Keep(PlanKey.Request(m,none),plain.Item2,plain.Item3.Copy(),plain.Item3);}
        A(shelf.Count==16&&!shelf.Find(PlanKey.Request(order(1804,104,false),none),basic,new Dictionary<int,LocalFeed>(),(a,r)=>{})&&
            shelf.Find(PlanKey.Request(order(1804,105,false),none),basic,new Dictionary<int,LocalFeed>(),(a,r)=>{}),"oldest plan leaves first");
        shelf.Clear();A(shelf.Count==0,"another save");
        ShopShelf(p,basic,items);
        Console.WriteLine("PASS plans kept while bag, stocks and unrelated research change");
    }
    static void ShopShelf(Planner p,Stock basic,int[] items){
        var none=new HashSet<int>();
        Func<int[],Stock> order=ids=>{
            var s=basic.Fresh();s.InGame=s.IntegratedMall=s.Single=s.Factory=true;s.Bag=i=>99999;s.Limit=45000;s.Mode=1;
            s.PreferShopTech=s.Bidirectional=true;s.StackInput=s.StackOutput=4;
            s.Limits=ids.ToDictionary(i=>i,s.Stack);
            return s;
        };
        Func<Stock,HashSet<int>,HashSet<int>,int,PlanKey> key=(s,buy,make,route)=>
            PlanKey.Shop(new AutoPlan{Recipes=p,Family=i=>i,Stock=s,Outside=buy,ItemIds=items},make,s.Limits.Keys.ToDictionary(i=>i,i=>1),route);
        Func<Stock,HashSet<int>,int[],Dictionary<int,LocalFeed>,ShopPlan> build=(s,buy,modes,local)=>
            ShopPlanner.Build(p,s,s.Limits.Keys.ToDictionary(i=>i,i=>1),new[]{1.0,.5,.25},modes,modes.Length>1,i=>i,buy,none,local,()=>false);
        var goods=new[]{2003,2014,2103,2104,2105};
        var bare=new Dictionary<int,LocalFeed>();
        var first=order(goods);
        var clock=Stopwatch.StartNew();
        var plan=build(first,none,new[]{4,5,0},bare);
        double seconds=clock.Elapsed.TotalSeconds;
        var shelf=new ShopShelf();shelf.Keep(key(first,none,none,0),plan,bare);
        var again=order(goods);again.Bag=id=>Stock.IsBelt(id)?1000000:0;
        clock.Restart();
        var seen=shelf.Find(key(again,none,none,0),again,bare);
        double ms=clock.Elapsed.TotalMilliseconds;
        var bill=plan.Layout.Layouts.Bill;
        A(seen!=null&&seen.Layout==plan.Layout&&seen.Chain==plan.Chain&&seen.Service==plan.Service,"kept shop");
        A(seen.Layout.Missing==bill.Where(b=>!Stock.IsBelt(b.Key)).Sum(b=>b.Value),"shortfall of a kept shop");
        A(seen.Stock.Bag==again.Bag&&seen.Stock.Dock==plan.Stock.Dock&&seen.Stock.Mode==plan.Stock.Mode&&seen.Stock.Limit==plan.Stock.Limit&&
            seen.Stock.ShopFold==plan.Stock.ShopFold&&seen.Stock.ShopBoundary==plan.Stock.ShopBoundary&&
            seen.Stock.Limits.Count==plan.Stock.Limits.Count,"equipment of a kept shop");
        Console.WriteLine("SHELF shop planned in {0:F1} s, shown again in {1:F1} ms, parts {2}",seconds,ms,plan.Layout.Parts);
        Action<string,PlanKey> miss=(name,k)=>A(shelf.Find(k,again,bare)==null,"stale shop after "+name);
        miss("another good",key(order(new[]{2003,2014,2103,2104}),none,none,0));
        var more=order(goods);more.Limits[2003]*=2;miss("a larger bin",key(more,none,none,0));
        miss("a bought part",key(again,new HashSet<int>{1301},none,0));
        miss("a part made here",key(again,none,new HashSet<int>{1301},0));
        miss("another supply",key(again,none,none,5));
        var belt=order(goods);belt.BeltTier=1;miss("another belt",key(belt,none,none,0));
        var recipe=order(goods);recipe.RecipeIds=new Dictionary<int,int>{{1109,17}};miss("another recipe",key(recipe,none,none,0));
        var limit=order(goods);limit.Limit=3600;miss("another blueprint limit",key(limit,none,none,0));
        var zone=order(goods);zone.Zone=Latitude.Zones(200)[1];miss("another latitude",key(zone,none,none,0));
        A(shelf.Count==1,"a miss leaves the kept shop");

        // Parts left to the planet have to come from there still. What the
        // planet lacked in the first place is only counted again.
        var bus=order(goods);
        var chosen=build(bus,none,new[]{2},bare);
        var bought=chosen.Chain.Active.Where(n=>n.Import>1e-7&&!ShopPlanner.Raw(n.Id)).ToArray();
        A(bought.Length>0&&chosen.Arranged!=null&&chosen.Required==bought.Length,"parts on the bus "+bought.Length+" "+chosen.Required);
        Func<double,Dictionary<int,LocalFeed>> made=share=>bought.ToDictionary(n=>n.Id,n=>new LocalFeed{Measured=true,Made=n.Import*share,Stock=100});
        var k2=key(bus,none,none,2);
        shelf.Keep(k2,chosen,bare);
        var rich=shelf.Find(k2,bus,made(2));
        A(rich!=null&&rich.Required==0&&shelf.Find(k2,bus,bare).Required==bought.Length,"needs of a kept shop follow the planet");
        shelf.Keep(k2,chosen,made(2));
        A(shelf.Find(k2,bus,made(1.5))!=null&&shelf.Find(k2,bus,made(.5))==null&&shelf.Count==1,"local parts of a kept shop");
        shelf.Drop(key(first,none,none,0));A(shelf.Count==0,"shop drawn afresh");
    }
}
