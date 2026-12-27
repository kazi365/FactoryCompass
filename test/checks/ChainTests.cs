using System;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;
public static partial class ChainTests {
    // Keep testing the geometry of historical single-page layouts even
    // when v0.3.0 rejects their flow and ships tower modules instead.
    static ChainSheets DiagnosticSingle(Planner p,Stock s,int id,int rate,HashSet<int> outside=null){
        var task=new AutoPlan{Stock=s,Recipes=p,Product=id,PerMinute=rate,Family=k=>k,Outside=outside??new HashSet<int>{1120,1121,1208}};
        task.Chain=new SupplyChain(p,s,task.Family,Basket(id),rate,task.Outside,new PlantBalance(),false);
        var result=task.SolveOne(task.Chain.Steps.Sum(n=>n.Machines.Count),()=>false);
        var q=result.Pick;q.Trial=q.Forecast(task.Chain,result.Equipment);
        A(q.Single&&q.Trial.Seconds>0,"expected measured single geometry");
        var b=RoundTrip(q.Layouts.Pages.Single());
        Layout.Validate(b);Layout.ValidatePowerClearance(b);GridCheck(b);TransportGraph(b,q);
        return q;
    }
    static void AssertPublished(ChainSheets q,Stock s){
        A(AutoPlan.Safe(q.Trial)&&q.Trial.Seconds>0&&q.Layouts.Pages.All(b=>ChainSheets.FitsPage(b,s)),"unsafe result published");
        foreach(var page in q.Layouts.Pages){
            var b=RoundTrip(page);
            Layout.Validate(b);Layout.ValidatePowerClearance(b);GridCheck(b);
            if(q.Modular)ChainSheets.ValidateModule(b);
        }
    }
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
            var task=new AutoPlan{Stock=s,Recipes=p,Product=1204,PerMinute=180,Family=k=>k,Outside=new HashSet<int>()};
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
            A(result!=null&&result.Complete,"single plan "+i);
            var q=result.Pick==null||result.Pick.Modular?DiagnosticSingle(p,inv,1204,180,buy):result.Pick;
            if(result.Pick==null){
                A(!AutoPlan.Safe(q.Trial)&&!string.IsNullOrEmpty(result.Problem),"unsafe pinned grade rejected");
                inv.ArmTier=0;
                AutoPlan.Result recovered=null;task.Run(()=>false,z=>recovered=z);
                inv.ArmTier=1+i%4;
                A(recovered!=null&&recovered.Pick!=null,"retry unlocked arms "+i+" "+result.Problem);
                AssertPublished(recovered.Pick,inv);
            }else AssertPublished(result.Pick,inv);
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
    static ChainSheets Candidate(int width,int parts,double rate,int missing=0){
        var v=new ChainSheets{Missing=missing,Trial=new FactoryCompass.FlowResult{Fulfilment=rate}};
        v.Layouts.Pages.Add(new BlueprintData{dragBoxSize_x=width,dragBoxSize_y=10,
            buildings=Enumerable.Range(0,parts).Select(i=>new BlueprintBuilding{index=i}).ToArray()});
        return v;
    }
    static Plan Selected(Planner p,int id,int goal,Dictionary<int,LocalFeed> feeds,int outside=0,int inside=0){
        var s=Inventory(p);s.Mode=1;s.Factory=s.Single=true;
        var source=new AutoPlan{Stock=s,Recipes=p,Product=id,PerMinute=goal,Family=k=>k,Outside=new HashSet<int>()};
        if(outside>0)source.Outside.Add(outside);
        var keep=new HashSet<int>();if(inside>0)keep.Add(inside);
        Plan plan=null;
        new RecipeSearch(source,feeds,keep).Run(()=>false,(model,r)=>{
            A(r.Complete&&r.Pick!=null,"no automatic recipe: "+r.Problem);
            AssertPublished(r.Pick,s);
            A(r.Pick.Trial.Fulfilment>.999,"recipe must deliver");
            plan=RecipeSearch.Route(model,r);
            A(plan.FromLayout&&plan.Steps[id].Formula.Id==model.Stock.RecipeIds[id],"stale recipe in route");
            foreach(int input in r.AutomaticFeeds)
                A(feeds[input].Covers(plan.Supply[input]),"automatic connection over budget");
        });
        A(plan!=null&&source.Outside.Count==(outside>0?1:0),"missing plan or automatic feed became a manual override");
        return plan;
    }
    static void IngredientChoices(){
        // Mk.III -> particle broadband -> nanotubes. Keep unrelated inputs
        // external to exercise the actual recipes without a full LDB dump.
        var p=Make();
        p.Machines[3]=new List<Machine>{new Machine(GameIds.ChemicalPlant,1,.72)};
        Recipe(p,0,47,2305,240,1,2304,1,1402,8,1305,2);
        Recipe(p,0,36,1402,480,1,1124,2,1113,2,1115,1);
        Recipe(p,3,33,1124,240,2,1123,3,1106,1);
        Recipe(p,3,35,1124,240,2,1015,6);
        Recipe(p,1,37,1113,120,1,1105,1);
        Recipe(p,0,62,1113,90,2,1013,1);
        // These are imports in this trimmed fixture. Without confirmed
        // supplies, the automatic planner can validly prefer raw crystals.
        var feeds=new Dictionary<int,LocalFeed>{
            {1123,new LocalFeed{Stock=100,Made=360,Measured=true}},
            {1106,new LocalFeed{Stock=100,Made=120,Measured=true}},
            {1105,new LocalFeed{Stock=100,Made=240,Measured=true}}
        };
        var basic=Selected(p,2305,15,feeds);
        Eq(360,basic.Supply[1123]);Eq(120,basic.Supply[1106]);
        A(p.ChooseRecipe(1124,35)&&p.ChooseRecipe(1113,37),"choose two ingredients");
        feeds[1402]=new LocalFeed{Stock=100,Made=1000,Measured=true};
        feeds[1124]=new LocalFeed{Stock=100,Made=1000,Measured=true};
        p.Preference=RoutePreference.Rare;
        var rare=Selected(p,2305,15,feeds);
        A(rare.Steps[1124].Formula.Id==35&&rare.Steps[1113].Formula.Id==37,"ingredient choices lost to preference or local supply");
        Eq(120,rare.Required(1402));Eq(240,rare.Required(1124));Eq(720,rare.Supply[1015]);
        A(!rare.Supply.ContainsKey(1106)&&!rare.Supply.ContainsKey(1123),"stale inputs after ingredient change");
        A(p.Route(rare,2305).Any(e=>e.Item==1015&&e.Parent==1124),"missing nested route");
        feeds.Remove(1402);feeds.Remove(1124);
        var external=Selected(p,2305,15,feeds,1124);
        A(!external.Steps.ContainsKey(1124)&&external.Supply.ContainsKey(1124),"external input lost to ingredient choice");
        A(p.ChooseRecipe(1124,0)&&p.ChosenRecipe(1113)==37,"individual reset changed sibling");
        p.Preference=RoutePreference.Standard;
        A(Selected(p,2305,15,feeds).Steps[1124].Formula.Id==33,"auto recipe not restored");
        p.Known=r=>r!=35;
        A(!p.ChooseRecipe(1124,35)&&!p.ChooseRecipe(1124,36)&&p.ChosenRecipe(1124)==0,"locked or unrelated ingredient recipe");
        A(p.ChooseRecipe(2305,47),"choose product");
        p.ClearIngredientRecipes(2305);
        A(p.ChosenRecipe(2305)==47&&p.Choices.Count==1,"reset changed product choice");
        p.Choices.Clear();p.Known=r=>true;
        Recipe(p,3,31,1123,180,2,1109,3,1116,1);
        p.Add(new Formula{Id=32,Type=3,Ticks=120,In=new[]{1011},Qty=new[]{2},
            Out=new[]{1123,1120},Yield=new[]{2,1}});
        p.Preference=RoutePreference.Rare;
        feeds.Clear();
        A(p.ChooseRecipe(1123,31),"choose graphene");
        var branch=Selected(p,1124,60,feeds);
        A(branch.Steps[1124].Formula.Id==33&&branch.Steps[1123].Formula.Id==31,"automatic parent hid selected ingredient");
        A(p.ChooseRecipe(1124,35)&&!Selected(p,1124,60,feeds).Steps.ContainsKey(1123),"explicit parent override");
        A(p.ChooseRecipe(1124,33)&&Selected(p,1124,60,feeds).Steps[1123].Formula.Id==31,"return to previous branch");
        Console.WriteLine("Nested Mk.III ingredient recipe checks OK");
    }
    static void SiliconSource(){
        var p=Make();
        Recipe(p,1,59,1105,120,1,1003,2);
        A(!p.HasIngredientChoices(1003),"missing silicon recipe must not offer smelting");
        Recipe(p,1,34,1003,600,1,1005,10);
        p.External.Add(1003);
        var local=new Dictionary<int,LocalFeed>{{1003,new LocalFeed{Made=1000,Stock=100,Measured=true}}};
        var raw=Selected(p,1105,100,local);
        Eq(200,raw.Supply[1003]);Eq(200,p.Calculate(1105,100).Supply[1003]);
        A(p.Route(raw,1105).Any(e=>e.Item==1003&&e.Toggle&&e.External),"gather silicon by default");
        p.Known=r=>r!=34;
        A(!p.ChooseRecipe(1003,34),"locked silicon smelting");
        p.Known=r=>true;
        A(p.ChooseRecipe(1003,34),"choose stone smelting");
        var smelt=Selected(p,1105,100,local);
        Eq(2000,smelt.Supply[1005]);Eq(2000,p.Calculate(1105,100).Supply[1005]);
        A(smelt.Steps[1003].Formula.Id==34&&!smelt.Supply.ContainsKey(1003)&&
            p.Route(smelt,1105).Any(e=>e.Item==1003&&e.Toggle&&!e.External&&e.Expandable)&&
            p.Route(smelt,1105).Any(e=>e.Item==1005&&!e.Toggle),"stone source in blueprint and tree");
        A(p.ChooseRecipe(1003,0),"restore gathering");
        Eq(200,Selected(p,1105,100,local).Supply[1003]);
        Eq(100,Selected(p,1003,10,local).Supply[1005]);
        Console.WriteLine("Silicon source, unlock, local supply, reset and direct target OK");
    }
    static void AutomaticRecipes(){
        var p=Make();var feeds=new Dictionary<int,LocalFeed>();
        var board=new LocalFeed{Nominal=600,Inventory=600,Stock=50,Made=100,Used=40};
        feeds.Add(1301,board);
        A(Selected(p,2011,60,feeds).Steps.ContainsKey(1301),"inventory is not output");
        board.Measured=true;board.Stock=0;
        A(Selected(p,2011,60,feeds).Steps.ContainsKey(1301),"no pickup point");
        board.Stock=50;board.Used=41;
        A(Selected(p,2011,60,feeds).Steps.ContainsKey(1301),"partially supplied");
        board.Used=40;
        var plan=Selected(p,2011,60,feeds);
        A(!plan.Steps.ContainsKey(1301)&&!plan.Supply.ContainsKey(1002),"covered branch must collapse");
        Eq(60,plan.Supply[1301]);
        A(p.Route(plan,2011).Any(e=>e.Item==1301&&e.External),"route/source mismatch");
        A(Selected(p,2011,61,feeds).Steps.ContainsKey(1301),"stale supply on goal change");
        A(Selected(p,2011,60,feeds,0,1301).Steps.ContainsKey(1301),"manual self production ignored");
        feeds.Clear();
        A(Selected(p,2011,60,feeds,1301).Supply.ContainsKey(1301),"manual feed ignored");
        Recipe(p,0,510,1301,60,2,1011,1);
        A(Selected(p,1301,60,feeds).Steps[1301].Formula.Id==50,"cannot assume a rare raw material");
        feeds.Add(1011,new LocalFeed{Stock=5,Measured=true,Made=30});
        A(Selected(p,1301,60,feeds).Steps[1301].Formula.Id==510,"available alternate raw material ignored");
        A(Selected(p,2011,60,feeds).Steps[1301].Formula.Id==510,"available nested recipe ignored");
        p.Known=k=>k!=510;
        A(Selected(p,1301,60,feeds).Steps[1301].Formula.Id==50,"locked alternative selected");
        var chemistry=Warper();
        chemistry.Add(new Formula{Id=32,Type=3,Ticks=120,In=new[]{1011},Qty=new[]{2},
            Out=new[]{1123,1120},Yield=new[]{2,1}});
        feeds[1011].Made=89;
        A(Selected(chemistry,1123,90,feeds).Steps[1123].Formula.Id==31,"insufficient fire ice");
        feeds[1011].Made=90;
        var graphene=Selected(chemistry,1123,90,feeds);
        A(graphene.Steps[1123].Formula.Id==32,"fire ice bypass");
        Eq(90,graphene.Supply[1011]);Eq(45,graphene.Extra[1120]);
        A(Selected(chemistry,1120,45,feeds).Steps[1120].Formula.Id==32,"hydrogen from fire ice");
        bool published=false;
        var source=new AutoPlan{Stock=Inventory(p),Recipes=p,Product=2011,PerMinute=60,Family=k=>k,Outside=new HashSet<int>()};
        new RecipeSearch(source,feeds,new HashSet<int>()).Run(()=>true,(m,r)=>published=true);
        A(!published,"stale search published");
    }
    static void AutomaticSelection(){
        var ready=Candidate(10,75,.89);
        var full=Candidate(24,122,1,4);
        A(AutoPlan.Recommend(new[]{ready,full},150)==full,"target comes before missing items");
        A(AutoPlan.Recommend(new[]{ready,full},100)==ready,"blueprint limit is respected");
        var compact=Candidate(12,82,1);
        var fewer=Candidate(18,80,1);
        var bigger=Candidate(19,120,1);
        var smallest=Candidate(11,113,1);
        A(AutoPlan.Recommend(new[]{full,bigger,fewer,compact,smallest})==compact,"relative footprint and material cost");
        A(AutoPlan.Recommend(new[]{smallest,compact,fewer,bigger,full})==compact,"selection does not depend on candidate order");
        A(AutoPlan.Recommend(new[]{Candidate(10,80,1,3),bigger})==bigger,"prefer complete stock at equal throughput");
        var warn=Candidate(8,44,1);warn.Constraints.Add("bottleneck");
        A(AutoPlan.Recommend(new[]{warn,bigger})==bigger,"prefer a stable layout");
        var higher=Candidate(19,108,.90);
        A(AutoPlan.Recommend(new[]{ready,higher})==higher,"best attainable throughput when all short");
        A(AutoPlan.Recommend(new[]{Candidate(12,90,1.5),compact})==compact,"do not buy unrequested capacity");
        Console.WriteLine("Automatic selection checks OK");
    }
    static Planner ShopExample(){
        var p=Make();
        Recipe(p,1,59,1105,120,1,1003,2);
        Recipe(p,1,63,1103,180,1,1101,3);
        Recipe(p,1,57,1110,120,1,1005,2);
        Recipe(p,0,11,1111,120,2,1110,3);
        Recipe(p,0,12,1401,120,1,1202,4,1111,2);
        Recipe(p,0,53,1302,120,1,1105,2,1104,1);
        Recipe(p,0,64,2204,300,1,1101,10,1108,4,1201,4,1202,4);
        Recipe(p,0,67,2205,360,1,1104,10,1105,10,1301,5);
        Recipe(p,0,15,2308,360,1,1103,10,1108,10,1301,6,1401,6);
        Recipe(p,0,22,2309,300,1,1103,8,1108,8,1110,8,1301,2);
        Recipe(p,0,109,2313,180,1,1103,4,1401,2,1301,2,1302,2);
        Recipe(p,0,13,2202,180,1,2201,1,1401,3);
        Recipe(p,0,10,2901,180,1,1101,8,1110,4,1301,4,1202,4);
        Recipe(p,0,48,2301,120,1,1101,4,1301,2,1202,2,1201,2);
        return p;
    }
    static void CheckBus(ShopPlan plan,bool edited=false){
        var q=plan.Layout;
        var bp=q.Layouts.Pages.Single();
        var strip=q.Layouts.Strips.Single();
        var feeds=strip.Feeds;
        var heads=bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]>0&&!q.SideOutlets.ContainsKey(b.index)).ToList();
        var inputs=q.Bots?bp.buildings.Where(b=>b.itemId==2107&&b.parameters[1]==2).Select(b=>(int)b.filterId):heads.Select(b=>b.parameters[0]);
        A(feeds.Length==feeds.Distinct().Count()&&(q.InSections||plan.Stock.ShopFold?inputs.Distinct():inputs).OrderBy(i=>i).SequenceEqual(feeds.OrderBy(i=>i)),"exactly one port per ingredient: feeds "+string.Join(" ",feeds.OrderBy(i=>i).Select(i=>i.ToString()).ToArray())+" ports "+string.Join(" ",inputs.OrderBy(i=>i).Select(i=>i.ToString()).ToArray()));
        // A shop that makes every part takes an ore in wherever it is smelted,
        // and one in blocks takes a part in at every block that needs it.
        if(q.InSections||plan.Stock.ShopFold&&!q.Bots)for(int i=0;i<feeds.Length;i++){
            var ports=heads.Where(b=>b.parameters[0]==feeds[i]).ToArray();
            double sum=ports.Sum(b=>(double)b.parameters[1]);
            A(q.TowerIn||sum>=strip.InletQuantities[i]-1e-6&&sum<=strip.InletQuantities[i]+ports.Length,"inlets of "+feeds[i]+" add up");
        }
        A(strip.InletQuantities.Count==feeds.Length&&strip.InletQuantities.All(n=>n>0),"complete inlet quantities");
        A(!q.Single&&q.Joined&&q.IntegratedMall,"dedicated shared bus");
        if(edited){
            A(strip.Ore==feeds.All(ShopPlanner.Raw),"ore label follows actual supply");
            var bill=new ShopDemand(plan.Chain,q.Shelf).Incoming;
            // Whole batches may ask for a little more of a by-product than one
            // filling gives. The refineries on the sheet run on and make it.
            if(q.InSections)foreach(int id in bill.Keys.Except(feeds).Where(id=>plan.Chain.Nodes[id].Reused>1e-7).ToArray())bill.Remove(id);
            // The other way round, what no belt could bring back comes in anew.
            if(q.InSections)foreach(int id in feeds.Except(bill.Keys).Where(id=>plan.Chain.Nodes[id].Reused>1e-7).ToArray())
                bill[id]=strip.InletQuantities[Array.IndexOf(feeds,id)];
            A(new HashSet<int>(feeds).SetEquals(bill.Keys),"manual supply matches demand: feeds "+string.Join(" ",feeds.Except(bill.Keys).Select(i=>i.ToString()).ToArray())+" demand "+string.Join(" ",bill.Where(x=>!feeds.Contains(x.Key)).Select(x=>x.Key+":"+x.Value).ToArray()));
            for(int i=0;i<feeds.Length;i++)Eq(bill[feeds[i]],strip.InletQuantities[i]);
        }else A(strip.Ore?feeds.All(ShopPlanner.Raw):!feeds.Any(ShopPlanner.Raw)&&plan.Chain.Steps.All(n=>n.Kind==0),"mixed shop boundary");
        A(!q.Bots||heads.Count==0,"no exposed dispenser input belts");
        if(q.TowerIn){
            int slots=plan.Stock.Dock==1||plan.Stock.DockWarper?4:5;
            // Several groups of towers may serve a shop that makes every part.
            A((q.InSections||q.Docks==(feeds.Length+slots-1)/slots&&q.Docks<=ShopPlanner.TowerLimit)&&
                bp.buildings.Count(b=>Layout.Tower(b.itemId))==q.Docks&&
                heads.All(h=>h.inputObj!=null&&Layout.Tower(h.inputObj.itemId)||
                    q.InSections&&q.Constraints.Any(c=>c.Contains(plan.Stock.Name(h.parameters[0]))&&c.Contains("不进塔"))),"station inputs not connected");
        }
        var arms=bp.buildings.Where(b=>Stock.Arms.Contains(b.itemId)).ToList();
        foreach(var n in plan.Chain.Steps.Where(n=>n.IsFinal)){
            A(arms.Any(b=>b.filterId==n.Id&&b.inputObj.recipeId==n.Recipe.Id&&b.outputObj.itemId==2101&&b.outputObj.parameters[10]==n.Id),"missing filtered output");
        }
        Layout.Validate(bp);var parsed=RoundTrip(bp);Layout.Validate(parsed);
        Layout.ValidatePowerClearance(parsed);GridCheck(parsed);TransportGraph(parsed,q);
    }
    static void ShopLimits(){
        // Neither endpoint occupies x=6, but the ground belt does.
        var tip=new BlueprintBuilding{itemId=2001,localOffset_x=6.5f,localOffset_y=8};
        var start=new BlueprintBuilding{itemId=2001,localOffset_x=5,localOffset_y=8,outputObj=tip};
        var pole=new BlueprintBuilding{itemId=2201,localOffset_x=6,localOffset_y=8};
        var clash=new BlueprintData{buildings=new[]{start,tip,pole}};
        bool collision=false;
        try{Layout.ValidatePowerClearance(clash);}catch(System.IO.InvalidDataException){collision=true;}
        A(collision,"tower on a stretched belt segment");
        pole.localOffset_y=9;Layout.ValidatePowerClearance(clash);
        var p=ShopExample();var orders=Basket(2204,2205,2308,2309,2313);
        var s=Inventory(p);s.Factory=s.Single=s.IntegratedMall=true;
        s.Mode=1;s.Tier=1;s.Limit=300;s.Unlocked=id=>id!=2212;
        s.Stack=id=>id==2308||id==2309?30:50;
        foreach(int id in orders.Keys)s.Limits[id]=s.Stack(id);
        var stock=new Dictionary<int,LocalFeed>();
        var want=new HashSet<int>();var keep=new HashSet<int>();
        Func<ShopPlan> plan=()=>new ShopPlanner(p,s,k=>k,orders,1,want,keep,stock).Choose();
        var first=plan();
        CheckBus(first);
        A(ShopPlanner.Prompt(first),"avoid extended starts at the last of five bins");
        A(first.Layout.Area<=13*17&&first.Layout.Parts<=110&&first.External.Count<=10,
            "tighten the five-product bus without adding more connections");
        A(first.Layout.Layouts.Pages.Single().buildings.Any(b=>Stock.Arms.Contains(b.itemId)&&
            b.inputObj.recipeId>0&&b.outputObj.recipeId>0),"direct short intermediate hop");
        var speedPaper=first.Layout.Layouts.Pages.Single();
        var tracks=speedPaper.buildings.Where(b=>Stock.Belts.Contains(b.itemId)).ToList();
        var picks=speedPaper.buildings.Where(b=>Stock.Arms.Contains(b.itemId)).ToList();
        int slowSeconds=first.Service.Seconds;
        foreach(var belt in tracks)belt.itemId=GameIds.BeltIII;
        var swiftBelts=first.Layout.Forecast(first.Chain,first.Stock);
        A(swiftBelts.First.Values.Max()<first.Service.First.Values.Max(),"fast belts shorten cold start");
        Eq(1800,ChainSheets.ShopLaneRate(speedPaper.buildings,first.External.First()));
        foreach(var belt in tracks)belt.itemId=GameIds.BeltI;
        foreach(var arm in picks)arm.itemId=GameIds.SorterIII;
        A(first.Layout.Forecast(first.Chain,first.Stock).Seconds<slowSeconds,"long grabs benefit from faster sorters");
        foreach(var arm in picks)arm.itemId=GameIds.SorterI;
        Eq(360,ArmTransport.Belt(2001));Eq(720,ArmTransport.Belt(2002));Eq(1800,ArmTransport.Belt(2003));
        Eq(90,ArmTransport.Rate(s,2011,1));Eq(30,ArmTransport.Rate(s,2011,3));
        var mix=s.Fresh();mix.InGame=true;mix.Tier=0;
        mix.Bag=id=>id==2013?12:id==2003?30:id==2011||id==2001||id==2303||id==2302||id==2101||id==2201?900:0;
        var mixed=new ShopPlanner(p,mix,k=>k,orders,1,want,keep,stock).Choose();
        CheckBus(mixed);
        A(mixed.Layout.Area<=13*17&&ShopPlanner.Prompt(mixed),"mixed inventory keeps the shop compact");
        var devices=mixed.Layout.Layouts.Pages.Single().buildings;
        A(devices.Count(b=>b.itemId==2013)==12&&devices.Count(b=>b.itemId==2003)==30,"mixed stock actual quantity");
        A(devices.Any(b=>b.itemId==2013&&ArmTransport.Span(b)==3)&&
            !devices.Any(b=>b.itemId==2013&&b.outputObj.itemId==2101),"reserve quick sorters for demanding transfers");
        var ample=s.Fresh();ample.Limit=1200;
        var quick=new ShopPlanner(p,ample,k=>k,orders,1,want,keep,stock).Choose();
        A(ShopPlanner.Prompt(quick)&&quick.External.Count>0,"a larger build limit alone must not force slow ore processing");
        var ten=Basket(2001,2011,2101,2201,2202,2203,2301,2302,2303,2901);
        foreach(var basket in new[]{ten,Basket(ten.Keys.Concat(orders.Keys).ToArray())}){
            var group=s.Fresh();
            group.Stack=id=>id==2001?300:id==2011?200:id==2201||id==2202?100:s.Stack(id);
            group.Limits=basket.Keys.ToDictionary(id=>id,group.Stack);
            var built=new ShopPlanner(p,group,k=>k,basket,1,want,keep,stock).Choose();
            CheckBus(built);
            A(built.Layout.Area<=(basket.Count==10?20*18:32*20)&&ShopPlanner.Prompt(built),"compact shared lanes and prompt delivery");
            A(built.Layout.Parts<=300&&built.Service.Fulfilment>=.999999&&
                basket.Keys.All(id=>built.Layout.Shelf[id]==group.Stack(id)&&built.Service.First.ContainsKey(id)),
                "all ten/fifteen capped shelves delivered");
        }
        var opening=Inventory(p);
        opening.Factory=opening.Single=opening.IntegratedMall=true;
        opening.Tier=1;opening.Mode=1;opening.Limit=150;
        opening.Stack=id=>id==2001?300:id==2011?200:50;
        var trio=Basket(2001,2011,2303);
        foreach(var id in trio.Keys)opening.Limits[id]=opening.Stack(id);
        var started=new ShopPlanner(p,opening,k=>k,trio,6,want,keep,stock).Choose();
        CheckBus(started);
        A(started.Layout.Balanced&&started.Layout.Parts<=150&&started.Service.First.Count==3&&
            started.Service.First.Values.Max()<=60,"all starter shelves must receive within the first simulated minute");
        A(started.Layout.Layouts.Strips.Single().Feeds.Length==2&&started.Layout.Units[1101].Count==5,"dedicated smelter groups, one ore head each");
        foreach(int mode in new[]{1,2,3}){
            var t=s.Fresh();t.Limit=900;t.Mode=mode==1?2:1;t.Dock=mode>1?mode-1:0;
            var sample=new ShopPlanner(p,t,k=>k,orders,1,want,keep,stock).Choose();
            CheckBus(sample);
            int bound=mode==1?25*20:mode==2?27*23:21*28;
            A(sample.Layout.Area<=bound&&sample.Layout.Parts<=300,"compact logistics footprint "+mode+" "+sample.Layout.Area+" "+sample.Layout.Parts);
            var page=sample.Layout.Layouts.Pages.Single().buildings;
            if(mode==1){
                var depots=page.Where(b=>b.itemId==2107&&b.parameters[1]==2);
                A(depots.Select(b=>b.localOffset_x).Distinct().Count()==2,"two staggered demand box rows");
            }else{
                var towers=page.Where(b=>Layout.Tower(b.itemId)).ToList();
                int expected=mode==2?3:2,pitch=mode==2?12:25;
                A(towers.Count==expected&&towers.All(x=>x.localOffset_x==towers[0].localOffset_x)&&
                    towers.Select((x,i)=>x.localOffset_y-i*pitch).Distinct().Count()==1,"compact tower bank");
                if(mode==2)A(sample.Layout.Parts<=185&&sample.Layout.Area<=520&&sample.Service.First.Values.Max()<=30,
                    "third PLS saves belts and reaches all five bins early");
            }
            var early=t.Fresh();early.Limit=300;
            var budget=new ShopPlanner(p,early,k=>k,orders,1,want,keep,stock).Choose();
            CheckBus(budget);
            A(budget.Layout.Parts<=300&&budget.Layout.Area<=bound&&ShopPlanner.Prompt(budget),"five logistics products under the 300 piece cap "+mode);
            A(sample.Layout.Bots==(mode==1)&&sample.Layout.TowerIn==(mode>1),"supply mode");
            A(sample.Layout.Forecast(sample.Chain,sample.Stock).Fulfilment>.999,"logistics reached all five bins");
        }
        var common=Basket(2001,2011,2101,2201,2202,2203,2301,2302,2303,2901);
        foreach(var order in new[]{common,Basket(common.Keys.Concat(orders.Keys).ToArray())}){
            foreach(int mode in new[]{1,2,3}){
                var t=s.Fresh();t.Mode=mode==1?2:1;t.Dock=mode-1;
                t.Limit=order.Count==10?300:900;
                t.Stack=i=>i==2001?300:i==2011?200:i==2201||i==2202?100:s.Stack(i);
                t.Limits=order.Keys.ToDictionary(i=>i,i=>t.Stack(i));
                var result=new ShopPlanner(p,t,k=>k,order,1,want,keep,stock).Choose();
                CheckBus(result);
                A(result.Layout.Parts<=t.Limit&&result.Layout.Shelf.Count==order.Count,"logistics shop size "+mode+"/"+order.Count);
                A(result.Service!=null&&result.Service.First.Count==order.Count,"all logistics bins served");
                if(mode==1){
                    var parts=result.Layout.Layouts.Pages.Single().buildings;
                    var iron=parts.Single(b=>b.itemId==2107&&b.parameters[1]==2&&b.filterId==1101).inputObj;
                    var slots=parts.Where(b=>Stock.Arms.Contains(b.itemId)&&b.inputObj==iron).Select(b=>b.inputFromSlot);
                    A(slots.Distinct().Count()==3,"parallel iron pickups from a single demand box");
                }
            }
        }
        var sh=AutoPlan.BestGoal(first.Chain,first.Stock,first.Layout,()=>false);
        var bp=sh.Layouts.Pages.Single();
        A(sh.IntegratedMall&&sh.Parts==bp.buildings.Length&&sh.Parts<=300,"five-product cap");
        A(sh.Shelf.Count==orders.Count&&orders.Keys.All(i=>sh.Shelf[i]==s.Stack(i)),"preserve five shelves");
        A(sh.Trial.Fulfilment>.999&&orders.Keys.All(sh.Trial.First.ContainsKey),"all five products delivered");
        A(first.Required>0&&first.Chain.Steps.Count()>orders.Count,"work upstream when the cap allows");
        Layout.Validate(bp);
        var restored=new BlueprintData();
        A(restored.FromBase64String(bp.ToBase64String())==BlueprintDataIOError.OK,"shop roundtrip");Layout.Validate(restored);
        var needs=new ShopDemand(first.Chain,sh.Shelf);
        Eq(740,needs.Total[1103]);Eq(740,needs.Total[1108]);Eq(590,needs.Total[1301]);
        var input=sh.Layouts.Strips.Single();
        foreach(var id in input.Feeds){
            Eq(first.Chain.Nodes[id].Import,input.InputRates[id]);
            A(needs.Incoming.ContainsKey(id),"missing batch input");
            A(bp.buildings.Any(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>1&&
                b.parameters[0]==id&&b.parameters[1]>0),"unsigned shop port");
        }
        s.Limits[2205]=100;
        var after=plan();var more=new ShopDemand(after.Chain,after.Layout.Shelf);
        Eq(840,more.Total[1301]);Eq(740,more.Total[1103]);
        s.Limits.Clear();
        foreach(int id in orders.Keys)s.Rates[id]=2;
        s.Rates[2205]=4;
        var production=plan();
        var rates=new ShopDemand(production.Chain,production.Layout.Shelf);
        A(!rates.Batch&&production.Layout.Parts<=300,"continuous stock is a rate");
        Eq(40,rates.Total[1301]);Eq(44,rates.Total[1103]);
        GridCheck(bp);TransportGraph(bp,sh);
        s.Rates.Clear();s.Limit=0;
        stock[1301]=new LocalFeed{Made=20,Used=5,Measured=true,Stock=10};
        var connected=plan();
        A(connected.External.Contains(1301)&&connected.Required==connected.External.Count-1,"credit only verified local circuits on a component-only bus");
        A(connected.Chain.Steps.All(n=>n.Kind==0)&&connected.Layout.Layouts.Strips.Single().Feeds.All(i=>!ShopPlanner.Raw(i)),"no ore or furnace on part bus");
        keep.Add(1301);
        A(plan().Chain.Steps.Any(n=>n.Id==1301),"explicit production overrides local availability");
        keep.Clear();stock[1301].Used=6;
        A(!plan().External.Contains(1301),"insufficient local surplus");
        want.Add(1301);A(plan().External.Contains(1301),"manual import");
        want.Clear();stock.Clear();
        s.Limit=60;
        var tiny=plan();
        A(tiny.Layout.Parts>60&&tiny.Layout.Constraints.Count>0&&tiny.Layout.Layouts.Pages.Count==1,
            "too small cap must stay visible, not split or drop products");
        s.Limit=300;
        Recipe(p,0,89,2002,60,3,2001,3,1204,1);
        Recipe(p,0,92,2003,60,3,2002,3,1205,1,1123,1);
        Recipe(p,0,88,2012,60,2,2011,2,1203,1);
        Recipe(p,0,90,2013,60,2,2012,2,1204,1);
        foreach(int id in new[]{1203,1204,1205,1123})Recipe(p,0,600+id,id,120,1,1301,2,1202,1);
        orders=Basket(2001,2002,2003,2011,2012,2013);
        foreach(int id in orders.Keys)s.Limits[id]=s.Stack(id);
        var tiers=plan();
        var together=tiers.Layout;
        A(together.Layouts.Pages.Count==1&&together.Parts<=300&&together.Shelf.Count==6,"linked tiers under cap");
        A(!tiers.External.Overlaps(orders.Keys),"no importing an ordered lower tier");
        GridCheck(together.Layouts.Pages.Single());TransportGraph(together.Layouts.Pages.Single(),together);
        A(together.Forecast(tiers.Chain,tiers.Stock).Fulfilment>.999,"delivered all linked tiers");
        Console.WriteLine("Five-product shop: "+sh.Parts+"/300, 6 linked tiers: "+together.Parts+"/300");
    }
    static void IntegratedMalls(){
        var p=Make();
        Recipe(p,1,57,1110,120,1,1005,2);
        Recipe(p,0,11,1111,120,2,1110,3);
        Recipe(p,0,12,1401,120,1,1202,4,1111,2);
        Recipe(p,0,13,2202,180,1,2201,1,1401,3);
        Recipe(p,0,10,2901,180,1,1101,8,1110,4,1301,4,1202,4);
        Recipe(p,0,48,2301,120,1,1101,4,1301,2,1202,2,1201,2);
        Recipe(p,0,600,2320,180,1,1301,2,1401,2,1111,1);
        var four=Basket(2001,2011,2101,2201);
        var wireless=Basket(2001,2011,2101,2201,2202);
        var rich=Basket(2001,2011,2101,2201,2202,2203,2301,2302,2303,2901);
        foreach(var orders in new[]{Basket(2001,2011),Basket(2001,2011,2303),four,
                Basket(2001,2011,2101,2201,2203,2303,2302),Basket(2301,2302,2303,2901,2203),wireless,rich,Basket(2320,2101)}){
            var s=Inventory(p);s.Factory=s.Single=s.IntegratedMall=true;s.Mode=1;s.Tier=1;s.Limit=60;
            s.Stack=i=>i==2001?300:i==2011?200:i==2201||i==2202?100:50;
            foreach(int id in orders.Keys)s.Limits[id]=s.Stack(id);
            var c=Build(p,s,orders,orders.Count==3?6:1);
            var shop=ChainSheets.Compare(c,s).Single();
            var bp=shop.Layouts.Pages.Single();var row=shop.Layouts.Strips.Single();
            A(shop.Joined&&shop.OnePlacement&&shop.IntegratedMall&&!shop.Bots,"only integrated mall");
            A(shop.Parts==bp.buildings.Length&&shop.Layouts.Bill.Values.Sum()==shop.Parts,"whole bill");
            A((shop.Parts>60)==shop.Constraints.Any(t=>t.Contains("当前蓝图上限")),"limit preserves one preview");
            A(row.Feeds.All(i=>i==1001||i==1002||i==1005),"no handoff belts");
            A(orders.Keys.All(i=>shop.Shelf.ContainsKey(i)&&shop.Shelf[i]==s.Stack(i)),"one filtered shelf per product");
            var restored=new BlueprintData();
            A(restored.FromBase64String(bp.ToBase64String())==BlueprintDataIOError.OK,"integrated roundtrip");
            Layout.Validate(restored);
            if(orders==wireless||orders==rich){
                // A raw-only preview must keep every furnace. Apply the old
                // compact blueprint limits to the end-user planning entry point.
                var early=s.Fresh();early.Limit=orders==wireless?150:300;
                var chosenBudget=new ShopPlanner(p,early,k=>k,orders,1,new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
                A(chosenBudget.Layout.Parts<=early.Limit&&chosenBudget.Layout.Shelf.Count==orders.Count,"compact early shop");
                A(chosenBudget.Layout.Forecast(chosenBudget.Chain,chosenBudget.Stock).Fulfilment>.999,"compact shop delivered");
                CheckBus(chosenBudget);
                foreach(int recipe in new[]{57,11,12,13})A(restored.buildings.Any(b=>b.recipeId==recipe),"glass to wireless tower");
            }
            var trial=shop.Forecast(c,s);
            var chosen=AutoPlan.BestGoal(c,s,shop,()=>false);
            A(chosen.Trial.Fulfilment+1e-6>=trial.Fulfilment||chosen.Parts<=s.Limit&&shop.Parts>s.Limit,"automatic selection honors target and tech");
            A(chosen.IntegratedMall&&chosen.Layouts.Pages.Count==1&&chosen.Shelf.Count==orders.Count,"automatic mall is one connected plan");
            A(shop.Trial==null,"working forecast leaves the original preview untouched");
            bool stopped=false;
            try{AutoPlan.BestGoal(c,s,shop,()=>true);}catch(OperationCanceledException){stopped=true;}
            A(stopped,"stale goal canceled");
            A(orders.Keys.All(i=>trial.First.ContainsKey(i)),"every mall product reaches storage");
            if(orders==wireless||orders==rich||orders==four)A(trial.Fulfilment>.999,"refill reached all shelves");
        }
        var continuous=Inventory(p);continuous.Factory=continuous.Single=continuous.IntegratedMall=true;
        continuous.Mode=1;continuous.Tier=1;
        foreach(int id in wireless.Keys)continuous.Rates[id]=2;
        var line=Build(p,continuous,wireless,2);
        var live=new ShopPlanner(p,continuous,k=>k,wireless,2,new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
        CheckBus(live);
        var made=live.Layout;line=live.Chain;
        A(made.Layouts.Pages.Count==1&&made.Forecast(line,continuous).Fulfilment>.999,"continuous mall draws to demand");
        var mixed=Inventory(p);mixed.Factory=mixed.Single=mixed.IntegratedMall=true;
        mixed.Tier=1;mixed.Mode=1;mixed.Stack=i=>i==2001?300:i==2011?200:i==2201||i==2202?100:50;
        foreach(int id in rich.Keys)mixed.Rates[id]=2;
        var fullLine=Build(p,mixed,rich,2);
        var mix=ChainSheets.Make(fullLine,mixed);
        A(mix.Layouts.Pages.Count==1&&mix.Layouts.Strips.Single().Feeds.All(ShopPlanner.Raw),"continuous ore bus");
        GridCheck(mix.Layouts.Pages.Single());TransportGraph(mix.Layouts.Pages.Single(),mix);
        mixed.Limit=300;
        var within=new ShopPlanner(p,mixed,k=>k,rich,2,new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
        CheckBus(within);
        A(within.Layout.Parts<=300&&within.Layout.Forecast(within.Chain,within.Stock).Fulfilment>.999,"balanced coil branches");
        var tall=Inventory(p);tall.Factory=tall.Single=tall.IntegratedMall=true;tall.BoxDepth=2;tall.Limits[2320]=3100;
        var custom=Build(p,tall,Basket(2320),2);var stacked=ChainSheets.Make(custom,tall);
        A(!stacked.Single&&stacked.IntegratedMall&&stacked.OnePlacement&&stacked.Shelf[2320]==3100&&stacked.Layouts.Bill[2101]==2,"stacked outlet storage");
        var many=Build(p,tall,Basket(Enumerable.Repeat(2320,19).ToArray()),1);
        var large=ChainSheets.Make(many,tall);
        A(large.Layouts.Pages.Count==1&&large.Units[2320].Count>=19,"respect explicit machine count across rows");
        Console.WriteLine("Integrated mall checks OK");
    }
    public static void Run(){
        AutomaticSelection();AutomaticRecipes();IngredientChoices();SiliconSource();
        ShopLimits();IntegratedMalls();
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
