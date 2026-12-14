using System;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;
public static partial class ChainTests {
    static void LiveChecks(){
        var p=Make();Recipe(p,0,97,1203,120,1,1101,2,1201,1,1202,1);Recipe(p,0,98,1204,120,1,1203,2,1202,2);
        p.Get(1204).Productive=true;
        RecoveryTests();OutletTests(p);
        var durations=new List<long>();
        for(int i=0;i<16;i++){
            var s=Inventory(p);s.Factory=true;s.Mode=1;s.BeltTier=1+i%3;s.ArmTier=1+(i/2)%4;
            s.Feed=i<8?0:2;
            int unit=Stock.Pools[0][i%4],smelt=Stock.Pools[1][(i/3)%3];
            s.Spray=i<8?0:i<12?1:2;
            foreach(int id in p.Recipes.Keys)s.MachineIds[id]=p.Get(id).Type==0?unit:smelt;
            var task=new AutoPlan{Stock=s,Recipes=p,Product=1204,PerMinute=180,Family=k=>k,Priority=i%3,Outside=new HashSet<int>()};
            AutoPlan.Result delivered=null;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            task.Run(()=>false,z=>delivered=z);durations.Add(timer.ElapsedMilliseconds);
            A(delivered!=null&&delivered.Complete&&delivered.Pick!=null,"live "+i+" "+(delivered==null?"none":delivered.Problem));
            var winner=delivered.Pick;var parts=winner.Layouts.Pages.SelectMany(b=>b.buildings).ToList();
            A(parts.Where(b=>Stock.Belts.Contains(b.itemId)).All(b=>b.itemId==Stock.Belts[s.BeltTier-1]),"wrong belt");
            A(parts.Where(b=>Stock.Arms.Contains(b.itemId)).All(b=>b.itemId==Stock.Arms[s.ArmTier-1]),"wrong arm");
            A(parts.Where(b=>b.recipeId==98).All(b=>b.itemId==unit),"assembler");
            if(i<8)A(parts.Where(b=>b.recipeId==1).All(b=>b.itemId==smelt),"smelter");
            else A(parts.All(b=>b.recipeId==0||b.recipeId==98),"final only");
            double speed=p.Machines[0].First(m=>m.Id==unit).Speed;
            Eq(Math.Ceiling(180/(30*speed*(s.Spray==1?1.25:s.Spray==2?2:1))),winner.Units[1204].Count);
            foreach(var bp in winner.Layouts.Pages){
                Layout.Validate(bp);var copy=new BlueprintData();
                A(copy.FromBase64String(bp.ToBase64String())==BlueprintDataIOError.OK&&copy.buildings.Length==bp.buildings.Length,"live read");
            }
            if(i<4)Console.WriteLine("180/min Mk"+(i+1)+" final "+winner.Units[1204].Count+" belts "+s.BeltTier+" arms "+s.ArmTier+" candidates "+delivered.Tested+" time "+durations.Last()+"ms");
        }
        foreach(int i in new[]{0,1,2,3,4,5}){
            var inv=Inventory(p);inv.Factory=true;inv.Mode=1;
            if(i!=0)foreach(int id in p.Recipes.Keys.Where(z=>p.Get(z).Type==0))inv.MachineIds[id]=2305;
            if(i==2)inv.BeltTier=3;
            if(i==3)inv.ArmTier=1;
            if(i==4)inv.Unlocked=id=>id!=2014&&id!=2013&&id!=2003;
            if(i==5){inv.InGame=true;inv.Bag=id=>id==2014||id==2013||id==2003?0:5000;}
            var t=new AutoPlan{Stock=inv,Recipes=p,Product=1204,PerMinute=180,Family=k=>k,Outside=new HashSet<int>()};
            AutoPlan.Result z0=null;
            t.Run(()=>false,z=>z0=z);
            A(z0!=null&&z0.Complete&&z0.Pick!=null,"auto transport "+i);
            var bill=z0.Pick.Layouts.Bill;
            if(i<=2)A(z0.Pick.Trial.Fulfilment>=.999999,"insufficient auto rate "+z0.Pick.Trial.Rate[1204]);
            if(i==0)A(z0.Pick.Level.Count<=10&&z0.Pick.Level.Count(x=>x==0)==1,"split final group");
            if(i==2)A(!bill.ContainsKey(2001)&&!bill.ContainsKey(2002)&&bill.ContainsKey(2003),"manual belt");
            if(i==3)A(bill.ContainsKey(2011)&&!bill.ContainsKey(2012)&&!bill.ContainsKey(2013)&&!bill.ContainsKey(2014),"manual arm");
            if(i>=4)A(!bill.ContainsKey(2014)&&!bill.ContainsKey(2013)&&!bill.ContainsKey(2003),"stock or tech");
            if(i==5)A(z0.Pick.Missing==0,"missing equipment");
            var replay=ChainSheets.Compare(t.Chain,z0.Equipment).First(r=>r.Key==z0.Pick.Key);
            A(replay.Layouts.Bill.Count==bill.Count&&replay.Layouts.Bill.All(b=>bill[b.Key]==b.Value),"plan replay");
            Console.WriteLine("auto "+i+" rate "+z0.Pick.Trial.Rate[1204]+" belt "+z0.Equipment.BeltTier+" arm "+z0.Equipment.ArmTier+" pages "+z0.Pick.Level.Count+" tests "+z0.Tested);
        }
        for(int i=0;i<6;i++){
            var inv=Inventory(p);inv.Single=inv.Factory=true;inv.Mode=1;
            inv.BeltTier=1+i%3;inv.ArmTier=1+i%4;
            inv.Spray=i/2;inv.Grade=3;inv.Doses=60;inv.Bonus=.25;inv.Acc=1;
            var buy=new HashSet<int>();
            if(i%3>0)buy.Add(1203);
            if(i%3==2)buy.Add(1202);
            var task=new AutoPlan{Stock=inv,Recipes=p,Product=1204,PerMinute=180,Family=k=>k,Outside=buy};
            AutoPlan.Result result=null;
            task.Run(()=>false,z=>result=z);
            A(result!=null&&result.Complete&&result.Pick!=null,"single plan "+i);
            var q=result.Pick;
            A(q.Single&&q.Layouts.Pages.Count==1&&q.Discharge.Count>0,"one connected page");
            var bp=q.Layouts.Pages[0];Layout.Validate(bp);
            var objects=bp.buildings;
            A(!objects.Any(b=>b.itemId==2101||b.itemId==2107),"no automatic storage");
            A((inv.Spray>0)==(q.Coaters>0)&&q.Coaters==objects.Count(b=>b.itemId==2313),"coaters");
            var belts=objects.Where(b=>b.itemId>=2001&&b.itemId<=2003).ToList();
            var arms=objects.Where(b=>b.itemId>=2011&&b.itemId<=2014).ToList();
            A(belts.All(b=>b.itemId==2000+inv.BeltTier)&&arms.All(b=>b.itemId==2010+inv.ArmTier),"tiers");
            HashSet<int> feed;
            if(q.FeedSplitters+q.FeedPilers>0)feed=TransportGraph(bp,q);
            else{
                var linked=new HashSet<int>(belts.Where(b=>b.outputObj!=null).Select(b=>b.outputObj.index));
                var visited=new HashSet<int>();
                feed=new HashSet<int>();
                foreach(var root in belts.Where(b=>!linked.Contains(b.index))){
                    var path=new HashSet<int>();BlueprintBuilding tail=null;
                    for(var k=root;k!=null;k=k.outputObj){
                        A(visited.Add(k.index),"cycle or merge");
                        tail=k;path.Add(k.index);
                    }
                    int mark=root.parameters!=null&&root.parameters.Length>0?root.parameters[0]:0;
                    if(mark>0)feed.Add(mark);
                    if(q.Drug>0&&mark==q.Drug){A(root.localOffset_z==0,"drug inlet at ground level");continue;}
                    var goods=new HashSet<int>(arms.Where(a=>path.Contains(a.outputObj.index)).Select(a=>a.filterId));
                    if(mark>0)goods.Add(mark);
                    A(goods.Count==1&&goods.First()>0,"mixed or missing source");
                    var sinks=arms.Where(a=>path.Contains(a.inputObj.index)).ToList();
                    A(sinks.All(a=>goods.Contains(a.filterId)),"wrong consumer");
                    A(sinks.Count>0||q.Discharge.ContainsKey(tail.index)&&goods.Contains(1204),"stranded belt");
                }
                A(visited.Count==belts.Count,"belt loop");
            }
            var expected=new HashSet<int>(buy);
            if(i%3!=2){expected.Add(1001);expected.Add(1002);}
            if(q.Drug!=0)expected.Add(q.Drug);
            A(feed.SetEquals(expected),"external feed selection "+i);
            Console.WriteLine("one page "+i+" parts="+objects.Length+" external="+string.Join(",",feed.Select(x=>x.ToString()).ToArray())+" coaters="+q.Coaters);
        }
        {
            var inv=Inventory(p);inv.Single=inv.Factory=true;inv.Mode=1;
            inv.BeltTier=3;inv.ArmTier=4;inv.MachineIds[1204]=2318;
            inv.Spray=1;inv.Grade=3;inv.Doses=60;inv.Bonus=.25;inv.Acc=1;
            var task=new AutoPlan{Stock=inv,Recipes=p,Product=1204,PerMinute=10000,Family=k=>k,Outside=new HashSet<int>{1202,1203}};
            AutoPlan.Result result=null;
            task.Run(()=>false,z=>result=z);
            A(result!=null&&result.Complete&&result.Pick!=null,"parallel outlets "+(result==null?"none":result.Problem));
            var q=result.Pick;
            int lanes=q.Discharge.Values.Count(id=>id==1204);
            double rate=q.Trial.Rate[1204];
            Console.WriteLine("Turbines 10000/min, outlets="+lanes+", simulated/min="+rate+", nominal/min="+q.Capacity[1204]);
            A(lanes>=6&&rate>=9999.99,"parallel belts counted at single belt limit");
            A(rate<=1800*lanes+.01 && rate<=q.Capacity[1204]+.01,"exceeds belts or workshop capacity");
            // Remove all but one receiving connection and run the same factory again.
            foreach(int end in q.Discharge.Keys.Skip(1).ToArray())q.Discharge.Remove(end);
            double one=q.Forecast(task.Chain,result.Equipment).Rate[1204];
            A(one>0&&one<=1800.01,"single outlet must still obey its own throughput");
            Console.WriteLine("Same layout, one connected outlet, simulated/min="+one);
        }
        var blocked=Inventory(p);blocked.BeltTier=3;blocked.Unlocked=i=>i!=2003;
        bool rejected=false;try{blocked.Take(Stock.Belts);}catch(InvalidOperationException){rejected=true;}
        A(rejected,"locked tier silently changed");
        var test=new AutoPlan{Stock=Inventory(p),Recipes=p,Product=1204,PerMinute=180,Family=k=>k,Outside=new HashSet<int>()};
        bool stale=false;test.Run(()=>true,x=>stale=true);A(!stale,"discard stale");
        Console.WriteLine("16 independent live layouts PASS");
    }
    static int checks;
    static void A(bool pass,string note){checks++;if(!pass)throw new Exception(note);}
    static void Eq(double expected,double actual){A(Math.Abs(actual-expected)<.0000001,expected+" != "+actual);}
    static void Recipe(Planner p,int k,int id,int product,int ticks,int yieldCount,params int[] pairs) {
        var x=new Formula{Id=id,Type=k,Ticks=ticks,Out=new[]{product},Yield=new[]{yieldCount},
            In=pairs.Where((v,i)=>i%2==0).ToArray(),Qty=pairs.Where((v,i)=>i%2!=0).ToArray()};
        p.Add(x);
    }
    static Planner Make() {
        var p=new Planner{Known=id=>true};
        p.Machines[0]=new List<Machine>{new Machine(2303,.75,.27),new Machine(2304,1,.54),new Machine(2305,1.5,1.08),new Machine(2318,3,2.7)};
        p.Machines[1]=new List<Machine>{new Machine(2302,1,.36),new Machine(2315,2,1.44),new Machine(2319,3,2.88)};
        Recipe(p,1,1,1101,60,1,1001,1); Recipe(p,1,2,1102,90,1,1001,1);
        Recipe(p,1,3,1104,60,1,1002,1); Recipe(p,1,4,1108,60,1,1005,1);
        Recipe(p,0,5,1201,60,1,1101,1); Recipe(p,0,6,1202,60,2,1102,2,1104,1);
        Recipe(p,0,50,1301,60,2,1101,2,1104,1);
        Recipe(p,0,7,2203,240,1,1101,6,1201,1,1202,3);Recipe(p,0,8,2201,60,1,1101,2,1202,1);
        Recipe(p,0,45,2303,120,1,1101,4,1201,8,1301,4);Recipe(p,0,56,2302,180,1,1101,4,1108,2,1301,4,1202,2);
        Recipe(p,0,84,2001,60,3,1101,2,1201,1);Recipe(p,0,85,2011,60,1,1101,1,1301,1);
        Recipe(p,0,86,2101,120,1,1101,4,1108,4);
        Recipe(p,0,501,2306,120,1,2303,1,1301,6,1201,4,9009,5);
        return p;
    }
    static Stock Inventory(Planner p) {
        var s=new Stock{Compact=true,CanDeliver=true,Name=i=>i.ToString(),Version="0.10.35.29659",
            Bag=id=>1000,Unlocked=id=>true,Model=id=>id==2303?65:id==2302?62:id==2001?35:id==2011?41:id==2101?51:id==2201?44:id==2107?371:65};
        foreach(int i in new[]{1101,1102,1104,1108,1201,1202,1301}) {
            Formula f=p.Get(i);s.Prep[f.Id]=new Request(i,f.Id,f.Type,f.In,f.Qty);
        }
        return s;
    }
    static Dictionary<int,int> Basket(params int[] ids){return ids.GroupBy(i=>i).ToDictionary(g=>g.Key,g=>g.Count());}
    static SupplyChain Build(Planner p,Stock s,Dictionary<int,int> orders,int goal,PlantBalance planet=null,params int[] buy) {
        return new SupplyChain(p,s,i=>i,orders,goal,new HashSet<int>(buy),planet??new PlantBalance(),planet!=null);
    }
    static void Validate(SupplyChain c,ChainSheets d,Stock s){
        var pages=d.Layouts.Pages;
        A(pages.Count>0&&pages.Count==d.Level.Count,"pages");
        int depots=0,total=0;
        var done=new HashSet<int>(c.Active.Where(n=>n.Import>0).Select(n=>n.Id));
        for(int j=0;j<pages.Count;j++){
            var bp=pages[j];A(s.Limit<=0||bp.buildings.Length<=s.Limit,"limit");
            if(j>0)A(d.Level[j]<=d.Level[j-1],"order");
            A(d.Layouts.Strips[j].Feeds.All(done.Contains),"missing earlier stage");
            foreach(var q in d.Layouts.Strips[j].Orders)done.Add(q.Product);
            var copy=new BlueprintData();A(copy.FromBase64String(bp.ToBase64String())==BlueprintDataIOError.OK,"read");Layout.Validate(copy);
            total+=bp.buildings.Length;
            var devices=copy.buildings.Where(b=>b.itemId==2107).ToArray();
            depots+=devices.Count(b=>b.parameters[1]==2&&!d.Dispatch.Contains(b.filterId))*4;
            depots+=devices.Count(b=>b.parameters[1]==1&&d.Dispatch.Contains(b.filterId))*3;
            A(devices.All(b=>b.parameters[3]==0),"manual fleet");
            A(!d.Bots||d.Flights[j].Length>0,"missing instructions");
            A(!d.Bots?devices.Length==0:devices.Count(b=>b.parameters[1]==1)==(d.Level[j]==0?0:d.Layouts.Strips[j].Orders.Count),"supply");
        }
        A(total+d.Couriers==d.Layouts.Bill.Values.Sum()&&depots<=d.Couriers&&(!d.Bots?d.Couriers==0:d.Layouts.Bill[5003]==d.Couriers),"bill");
        foreach(var n in c.Steps)A(d.Capacity[n.Id]+1e-7>=n.Rate,"shortage");
    }
    public static void Run(){
        var p=Make();var s=Inventory(p);
        var trio=Basket(2001,2011,2303);
        var seven=Basket(2001,2011,2101,2201,2203,2303,2302);
        var c=Build(p,s,trio,2);
        Eq(38,c.Nodes[1001].Input);Eq(5,c.Nodes[1002].Input);Eq(10,c.Nodes[1301].Rate);
        Eq(50.0/3,c.Nodes[1201].Rate);A(c.Stages==3,"stages");
        var sheets=ChainSheets.Make(c,s);Validate(c,sheets,s);
        A(sheets.Joined,"trio one plan");
        var world=new PlantBalance();world.Count(p.Get(1201),.25);world.Count(p.Get(2001),.1);
        Eq(9,world.Free(1201));
        A(Build(p,s,trio,2,world).Nodes[1201].Borrow==0,"offline source requires confirmation");
        world.Confirmed.Add(1201);
        c=Build(p,s,trio,2,world);Eq(9,c.Nodes[1201].Import);Eq(29,c.Nodes[1001].Input);
        var u=ChainSheets.Make(c,s);Validate(c,u,s);A(!u.Joined,"partial must stage");
        c=Build(p,s,trio,2,null,1301);Eq(10,c.Nodes[1301].Import);Eq(28,c.Nodes[1001].Input);
        A(!c.Active.Any(n=>n.Id==1002),"unused raw");
        p.Known=id=>id!=50;
        c=Build(p,s,trio,2);A(c.Nodes[1301].Boundary=="科技未解锁","tech");
        p.Known=id=>true;
        s.InGame=true;s.Bag=id=>id==2318?1:id==2319?1:id==5003?0:100;
        c=Build(p,s,trio,6);A(c.Steps.SelectMany(t=>t.Machines).Count(t=>t.FixedMachine==2318)==1,"shared inventory");
        s=Inventory(p);
        foreach(int mode in new[]{1,2})foreach(int speed in new[]{2,6,12})foreach(var b in new[]{trio,seven,Basket(2306,2303,2011),Basket(2101,2101,2203),Basket(2001,2001,2011,2201)}){
            s.Mode=mode;
            foreach(int limit in new[]{0,60,150}){
                s.Limit=limit;
                c=Build(p,s,b,speed);var d=ChainSheets.Make(c,s);Validate(c,d,s);
            }
        }
        s=Inventory(p);s.Mode=2;
        c=Build(p,s,trio,6);var candidates=ChainSheets.Compare(c,s);
        Console.WriteLine("Candidates "+string.Join(" ",candidates.Select(q=>q.Title+"/"+q.Parts).ToArray()));
        var split=candidates.First(x=>!x.Joined);Validate(c,split,s);
        A(split.Dispatch.SetEquals(new[]{1101}),"multi-stage pull starvation");
        A(split.Couriers==26 && split.Layouts.Pages.Count==3 && split.Flights[0].Contains("1101各×3"),"fleet allocation");
        A(split.Flights[1].Contains("1101×0")&&split.Flights[2].Contains("1101×0"),"disable both peers");
        s.CourierSpeed=12;s.Carry=16;
        A(ChainSheets.Compare(c,s).First(x=>!x.Joined).Couriers<split.Couriers,"technology");
        s=Inventory(p);s.InGame=true;s.Limit=150;s.Tier=1;s.Mode=1;s.Bag=id=>id==2302?2:500;
        var low=ChainSheets.Make(Build(p,s,trio,2),s);
        A(low.Missing==0&&low.Layouts.Bill[2302]==2,"stock before layout");
        s.Mode=0;s.Bag=id=>id==5003?0:500;
        var ordinary=trio.Keys.Select(id=>p.Get(id)).Select(f=>new Request(f.Out[0],f.Id,f.Type,f.In,f.Qty)).ToList();
        A(!Draft.Solve(ordinary,s).Delivery.Contains(true),"no couriers");
        s.ExternalSender=true;
        A(Draft.Solve(ordinary,s).Delivery.Contains(true),"push supplier");
        s.ExternalSender=false;s.Shape=2;s.Feed=2;s.Mode=1;
        var fixedRow=ChainSheets.Make(Build(p,s,trio,2),s);
        A(fixedRow.Layouts.Strips.Single().Form==2 && fixedRow.Layouts.Strips[0].Feeds.Contains(1101),"explicit components");
        s=Inventory(p);s.Mode=1;s.Rates[2303]=5;s.Rates[2001]=1;
        s.Limits[2303]=49;s.Stack=id=>id==2303?10:100;
        c=Build(p,s,trio,2);Eq(5,c.Nodes[2303].Final);Eq(1,c.Nodes[2001].Final);
        A(ChainSheets.Make(c,s).Shelf[2303]==50,"storage rounding");
        s=Inventory(p);s.Mode=2;s.Limit=150;s.Tier=1;
        s.Limits[2001]=300;s.Limits[2011]=200;s.Limits[2303]=50;
        s.Stack=id=>id==2303?50:id==2001?300:200;
        c=Build(p,s,trio,6);var tight=ChainSheets.Make(c,s);
        A(tight.Balanced&&tight.Parts<=150&&tight.Flights.Count==1&&tight.Couriers==8,"compact priority and limits");
        A(tight.Shelf.Count==3&&tight.FillMinutes>0&&tight.Installed==tight.Parts+5&&tight.ServiceArea>tight.Area,"site comparison");
        foreach(var kv in tight.Shelf)A(kv.Value==s.Limits[kv.Key],"one full stack");
        s.ExternalSender=true;
        A(ChainSheets.Make(c,s).Couriers==0,"external carriers");
        s=Inventory(p);s.Mode=1;var pair=Basket(2001,2011);
        var alternatives=ChainSheets.Compare(Build(p,s,pair,2),s);
        A(alternatives.First().Layouts.Strips.Single().Form==5&&alternatives.First().Area<=144,"starter shop");
        A(alternatives.Any(o=>o.Joined&&o.Layouts.Strips[0].Form==1),"flat row still available");
        s=Inventory(p);
        Recipe(p,0,550,2400,60,1,2401,2);Recipe(p,0,551,2401,60,1,2400,1);bool cycle=false;
        try{Build(p,s,Basket(2400),2);}catch(InvalidOperationException){cycle=true;}
        A(cycle,"loop");
        p=Make();s=Inventory(p);s.Mode=1;s.Factory=true;s.Tier=1;s.BoxDepth=2;s.LabDepth=3;
        Recipe(p,0,97,1203,120,1,1101,2,1201,1,1202,1);Recipe(p,0,98,1204,120,1,1203,2,1202,2);
        c=Build(p,s,Basket(1204),120);Eq(1200,c.Nodes[1001].Input);Eq(240,c.Nodes[1002].Input);
        int[] counts={57,34,25,19};int[] variants={19,16,1,1};
        for(int tier=1;tier<=4;tier++){
            s.Tier=tier;s.Variant=variants[tier-1];
            c=Build(p,s,Basket(1204),120);
            A(c.Steps.Sum(n=>n.Machines.Count)==counts[tier-1],"machine count");
            var runs=ChainSheets.Compare(c,s);
            var rate=runs.Max(v=>v.Forecast(c,s).Rate[1204]);
            foreach(var option in runs){
                Eq(720,option.Layouts.Strips.Sum(row=>PlantBalance.At(row.InputRates,1101)));
                Eq(480,option.Layouts.Strips.Sum(row=>PlantBalance.At(row.InputRates,1202)));
            }
            A(rate>119.9&&rate<130,"turbine forecast "+tier+" "+rate);
        }
        s.Tier=1;s.Variant=0;
        p.Machines[2]=new List<Machine>{new Machine(2901,1,.48)};
        Recipe(p,2,9,6001,180,1,1301,1,1202,1);
        s.Limits[6001]=3500;
        c=Build(p,s,Basket(6001),60);
        var lab=ChainSheets.Make(c,s);var top=lab.Layouts.Pages.Last();
        A(top.buildings.Count(x=>x.itemId==2901)==3,"lab count");
        A(top.buildings.Count(x=>x.itemId==2101)==2,"double box");
        A(top.buildings.Where(x=>x.itemId==2101).Sum(x=>30-x.parameters[0])==35,"slot count");
        A(top.buildings.Where(x=>x.localOffset_z>0).All(x=>x.inputObj!=null&&x.inputFromSlot==15),"parent slots");
        Eq(45,lab.Forecast(c,s).Rate[6001]);
        s.Mode=2;Eq(30,ChainSheets.Make(c,s).Forecast(c,s).Rate[6001]);s.Mode=1;
        s.Spray=1;p.Get(6001).Productive=true;c=Build(p,s,Basket(6001),60);Eq(48,c.Nodes[1202].Input);
        s.Spray=2;c=Build(p,s,Basket(6001),60);Eq(2,c.Nodes[6001].Machines.Count);
        LiveChecks();Console.WriteLine(checks+" chain checks OK");
    }
}
