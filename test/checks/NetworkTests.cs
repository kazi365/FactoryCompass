using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    // Pages merged into fewer towers stay within the page budget. A sheet that
    // sets pages side by side keeps their towers and needs room between them,
    // but never half as much again as the pages and their margins.
    static bool FairSheet(ChainSheets before,ChainSheets after){
        if(!after.Grouped||after.BeltCopies)return after.Docks<before.Docks&&Layout.WithinPageBudget(before.Area,after.Area);
        var pages=after.LogicalPages;
        return (pages==before||FairSheet(before,pages))&&after.Docks==pages.Docks&&
            after.Area<=1.5*pages.Layouts.Pages.Sum(b=>Ground(b));
    }
    // What a page takes among others: a free row all round, and half the
    // distance from its towers to the next ones, 15 m or 29 m by the tower.
    static double Ground(BlueprintData b){
        double west=-1,south=-1,east=b.dragBoxSize_x,north=b.dragBoxSize_y;
        foreach(var t in b.buildings.Where(z=>Layout.Tower(z.itemId))){
            double half=(t.itemId==2104?29:15)*.5/1.2566;
            west=Math.Min(west,t.localOffset_x-half);east=Math.Max(east,t.localOffset_x+half);
            south=Math.Min(south,t.localOffset_y-half);north=Math.Max(north,t.localOffset_y+half);
        }
        return (east-west+1)*(north-south+1);
    }
    // Start with the original one-path test for serial layouts. For manifolds,
    // check every edge, including splitter port stubs and piler connections.
    static HashSet<int> TransportGraph(BlueprintData bp,ChainSheets q){
        var a=bp.buildings;
        var nodes=a.Where(b=>Stock.Belts.Contains(b.itemId)||b.itemId==2020||b.itemId==2040||b.itemId==GameIds.StorageTank).ToArray();
        var next=nodes.ToDictionary(b=>b.index,b=>new List<int>());
        var incoming=nodes.ToDictionary(b=>b.index,b=>0);
        var cargo=nodes.ToDictionary(b=>b.index,b=>new HashSet<int>());
        var consume=nodes.ToDictionary(b=>b.index,b=>new HashSet<int>());
        var feed=new HashSet<int>();
        Action<int,int> link=(i,j)=>{next[i].Add(j);incoming[j]++;};
        foreach(var b in nodes){
            if(b.outputObj!=null&&!Layout.Tower(b.outputObj.itemId))link(b.index,b.outputObj.index);
            if(b.inputObj!=null&&!Layout.Tower(b.inputObj.itemId))link(b.inputObj.index,b.index);
            if(b.outputObj!=null&&Stock.Belts.Contains(b.itemId)&&Stock.Belts.Contains(b.outputObj.itemId)){
                A(Math.Abs(b.localOffset_z-b.outputObj.localOffset_z)<=.501f,"belt step");
            }
        }
        foreach(var arm in a.Where(b=>Stock.Arms.Contains(b.itemId))){
            if(cargo.ContainsKey(arm.outputObj.index))cargo[arm.outputObj.index].Add(arm.filterId);
            if(consume.ContainsKey(arm.inputObj.index))consume[arm.inputObj.index].Add(arm.filterId);
        }
        var queue=new Queue<int>(incoming.Where(x=>x.Value==0).Select(x=>x.Key));int count=0;
        foreach(var i in queue){
            var b=a[i];if(b.parameters==null||b.parameters.Length==0||b.parameters[0]==0)continue;
            feed.Add(b.parameters[0]);cargo[i].Add(b.parameters[0]);
            if(b.parameters[0]==q.Drug)A(b.localOffset_z==0,"drug on ground");
        }
        while(queue.Count>0){
            int i=queue.Dequeue();count++;
            A(cargo[i].Count<=1,"different materials on one lane");
            foreach(var j in next[i]){
                cargo[j].UnionWith(cargo[i]);consume[j].UnionWith(consume[i]);
                if(--incoming[j]==0)queue.Enqueue(j);
            }
            if(next[i].Count!=0)continue;
            if(a[i].parameters!=null&&a[i].parameters.Length>=1)consume[i].Add(a[i].parameters[0]);
            A(cargo[i].Count==1&&(consume[i].SetEquals(cargo[i])||q.Drug!=0&&cargo[i].Contains(q.Drug)),"unserved material at "+i);
        }
        A(count==nodes.Length,"cyclic conveyor");
        return feed;
    }
    static void GridCheck(BlueprintData bp,LatitudeZone zone=null){
        // A plan for another latitude is measured in metres, with the cell
        // widths of every row it can stand on.
        if(zone!=null){A(LatitudeFit.Fits(bp,zone),"no place at "+zone.Name);return;}
        var stations=bp.buildings.Where(b=>b.itemId==2201||b.itemId==2212).ToList();
        Func<BlueprintBuilding,float,float,double> dist=(p,x,y)=>Math.Pow(x-p.localOffset_x,2)+Math.Pow(y-p.localOffset_y,2);
        foreach(var piece in bp.buildings){
            bool arm=Stock.Arms.Contains(piece.itemId);
            if(!arm&&!Layout.Tower(piece.itemId)&&piece.recipeId==0&&piece.itemId!=2040&&piece.itemId!=2313&&piece.itemId!=2314)continue;
            float x=piece.localOffset_x,y=piece.localOffset_y;
            // The game powers a sorter at its pick-up end, within 10.5 or 26.5 m.
            A(stations.Any(p=>dist(p,x,y)<=Math.Pow((p.itemId==2212?26.5:10.5)/1.2579,2)),"power reach");
            if(arm){x=(x+piece.localOffset_x2)/2;y=(y+piece.localOffset_y2)/2;}
            A(stations.Any(p=>dist(p,x,y)<=Math.Pow(p.itemId==2212?21:8.3,2)),"power coverage");
        }
        var group=new HashSet<BlueprintBuilding>{stations.First()};
        while(group.Count<stations.Count){
            int count=group.Count;
            foreach(var p in stations)
                if(group.Any(k=>dist(p,k.localOffset_x,k.localOffset_y)<=Math.Pow(p.itemId==2212&&k.itemId==2212?39:16,2)))group.Add(p);
            A(group.Count>count,"island power");
        }
    }
    static Planner Warper(){
        var p=Make();
        p.Machines[3]=new List<Machine>{new Machine(2309,1,.72),new Machine(2317,2,2.16)};
        p.Machines[4]=new List<Machine>{new Machine(2310,1,12)};
        p.Machines[5]=new List<Machine>{new Machine(2308,1,.96)};
        Action<int,int,int,bool,int[],int[],int[],int[]> Add=(id,k,ticks,inc,materials,qty,output,yields)=>
            p.Add(new Formula{Id=id,Type=k,Ticks=ticks,Productive=inc,In=materials,Qty=qty,Out=output,Yield=yields});
        Add(78,0,600,true,new[]{1209},new[]{1},new[]{1210},new[]{1});
        Add(101,0,360,true,new[]{1112,1127},new[]{4,1},new[]{1209},new[]{1});
        Add(104,4,480,true,new[]{1206,1101,1121},new[]{2,2,10},new[]{1127},new[]{1});
        Add(99,0,240,true,new[]{1204,1104,1123},new[]{2,2,2},new[]{1206},new[]{1});
        Add(31,3,180,true,new[]{1109,1116},new[]{3,1},new[]{1123},new[]{2});
        Add(24,3,360,true,new[]{1114,1005,1000},new[]{6,8,4},new[]{1116},new[]{4});
        Add(16,5,240,true,new[]{1007},new[]{2},new[]{1120,1114},new[]{1,2});
        Add(98,0,120,true,new[]{1203,1202},new[]{2,2},new[]{1204},new[]{1});
        Add(97,0,120,true,new[]{1101,1201,1202},new[]{2,1,1},new[]{1203},new[]{1});
        Add(60,1,120,true,new[]{1109},new[]{1},new[]{1112},new[]{1});
        Add(17,1,120,true,new[]{1006},new[]{2},new[]{1109},new[]{1});
        return p;
    }
    static AutoPlan.Result PlanNetwork(Planner p,Stock s,int id,int rate){
        var task=new AutoPlan{Stock=s,Recipes=p,Product=id,PerMinute=rate,Family=k=>k,Outside=new HashSet<int>{1120,1121,1208}};
        AutoPlan.Result result=null;
        task.Run(()=>false,r=>result=r);
        return result;
    }
    static AutoPlan.Result GetOne(Planner p,Stock s,int id,int rate){
        var result=PlanNetwork(p,s,id,rate);
        A(result!=null&&result.Complete&&result.Pick!=null,"planning "+id+" "+rate+" "+(result==null?"nothing":result.Problem));
        AssertPublished(result.Pick,s);
        return result;
    }
    static void CheckLockedSupply(Planner p,Stock s,int id,int rate,AutoPlan.Result result,params int[] outside){
        A(result!=null&&result.Complete&&result.Pick!=null&&result.Pick.Single&&
            AutoPlan.Verified(result.Pick)&&result.Pick.TransportBound>=.999999,"locked single-page supply "+id);
        var q=result.Pick;
        AssertPublished(q,s);
        var arms=q.Layouts.Pages.Single().buildings.Where(b=>Stock.IsArm(b.itemId)).ToList();
        A(s.ArmTier>0&&result.Equipment.ArmTier==s.ArmTier&&arms.Count>0&&
            arms.All(b=>b.itemId==Stock.Arms[s.ArmTier-1]),"locked grade preserved "+id);
        var chain=new SupplyChain(p,s,k=>k,Basket(id),rate,new HashSet<int>(outside),new PlantBalance(),false);
        var feed=chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
        A(feed.Count>0,"missing supply in locked test "+id);
        foreach(var limits in new[]{feed,new Dictionary<int,double>()}){
            var f=q.ForecastSupply(chain,result.Equipment,limits,()=>false,21600,false,10800);
            A(f.Seconds==21600&&AutoPlan.Safe(f)&&f.Rate[id]>=rate-1e-7,"locked 6h delivery "+id);
        }
    }
    static ChainSheets GeometryOne(Planner p,Stock s,int id,int rate,bool lockedArm=false){
        if(lockedArm){
            // The former grade-II bottleneck now splits the motor demand
            // over two units while keeping both the grade and the target.
            var single=DiagnosticSingle(p,s,id,rate);
            var fixedGrade=PlanNetwork(p,s,id,rate);
            A(s.ArmTier==2&&single.Trial.Backpressure>0&&AutoPlan.Safe(single.Trial)&&
                single.Trial.Rate[id]>=rate-1e-8&&single.TransportBound>=.999999,"locked sorter demand "+id);
            CheckLockedSupply(p,s,id,rate,fixedGrade,1120,1121,1208);
            if(id!=GameIds.BeltI)A(fixedGrade.Pick.Units[1203].Count==2,"two units cover the motor input "+id);
            var automatic=s.Fresh();automatic.ArmTier=0;
            GetOne(p,automatic,id,rate);
            return single;
        }
        var q=GetOne(p,s,id,rate).Pick;
        // The publication test above must succeed first. Keep the separate
        // single-page geometry assertions even when a tower plan wins.
        if(!q.Modular)return q;
        var geometry=DiagnosticSingle(p,s,id,rate);
        if(geometry.Trial.Fulfilment<.999999&&s.ArmTier==0&&s.BeltTier==0){
            // Side-blocked candidates may stop early in the search. A
            // geometry test still needs a full fixed-window measurement.
            var fast=s.Fresh();fast.ArmTier=fast.BeltTier=3;
            geometry=DiagnosticSingle(p,fast,id,rate);
        }
        return geometry;
    }
    static void Matrix(Planner p){
        int fail=0,pass=0;foreach(int i in new[]{1201,1202,1203,1204,1210,1301,1127,1206,1209,2001,2011,1109,2203,2101,2303,2302}){
         foreach(int k in new[]{0,1,2,3,4}){
           var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.BeltTier=3;s.ArmTier=2;s.Routing=k==2?2:k==3?3:0;s.Spray=k==1?1:k==2?2:0;
           if(k==4){s.InGame=true;s.Bag=id=>id==2212||id==2020||id==2040?0:10000;s.Unlocked=id=>id!=2212&&id!=2020&&id!=2040;}
           foreach(int product in p.Recipes.Keys){if(p.Get(product).Type==0)s.MachineIds[product]=2304;}
           try{
            var q=GeometryOne(p,s,i,i==1210?45:i==2303||i==2302||i==1209||i==1127||i==1206?15:90,
                k==2&&(i==1209||i==2001));
            var page=RoundTrip(q.Layouts.Pages.Single());
            GridCheck(page);TransportGraph(page,q);
            if(i==1210)Console.WriteLine("warper sample "+k+" "+q.Parts+" Sat "+q.BillCount(2212)+" poles "+q.BillCount(2201)+" split "+q.FeedSplitters+" rate "+q.Trial.Rate[i]);
            pass++;
           }catch(Exception e){Console.WriteLine("sample fail "+i+" case="+k+" "+e.Message);fail++;}
         }
        }
        A(pass==80&&fail==0,"secondary transport cases");Console.WriteLine("80 combinations OK, incl. spray and locked devices");
    }
    static void TransportTests(){
        var p=Warper();
        var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.BeltTier=3;s.ArmTier=1;
        // One 180/min smelter can idle behind a 90/min output arm. The
        // same physical line fails at 91/min. Only the final 60 seconds
        // count, even when early rejection is enabled.
        var line=s.Fresh();line.Tier=3;line.ArmTier=3;
        foreach(int goal in new[]{90,91}){
            var graph=Build(p,line,Basket(1101),goal);
            var page=ChainSheets.One(graph,line);
            var outlet=page.Layouts.Pages.Single().buildings.Single(b=>Stock.Arms.Contains(b.itemId)&&b.filterId==1101);
            outlet.itemId=GameIds.SorterI;
            var flow=page.Forecast(graph,line,()=>false,false,0,true);
            Eq(90,flow.Rate[1101]);
            A(flow.Seconds==240&&flow.SteadySideBlocked==0,"warm-up must not prune the candidate");
            if(goal==90)A(flow.Backpressure==60&&flow.FatalBlocked==0&&AutoPlan.Safe(flow),
                "rounded final capacity may idle when demand is met");
            else A(flow.FatalBlocked==60&&flow.Backpressure==0&&!AutoPlan.Safe(flow),
                "final outlet bottleneck must veto a real shortfall");
        }
        foreach(int span in new[]{2,3}){
            double cap=90.0/span;
            var arms=Layout.SpanFixture(s.Fresh(),span,cap*1.7);
            A(arms.Length==2&&arms.All(a=>a.parameters[0]==span&&a.itemId==2011),"two real-span arms");
            A(arms.Sum(a=>ArmTransport.Rate(s,a))>=cap*1.7,"sufficient after adding arm");
            A(Layout.SpanFixture(s.Fresh(),span,cap).Length==1,"no spare at capacity");
        }
        A(Math.Abs(ArmTransport.Rate(s,2014,2)-3600.0/7)<.001,"native two-grab transport");
        s.StackInput=4;
        A(ArmTransport.Rate(s,2014,1)==1200&&ArmTransport.Rate(s,2014,3)==600,"four-grab throughput");
        s.Bidirectional=true;s.StackOutput=4;
        A(ArmTransport.Rate(s,2014,3)==7200&&ArmTransport.Layers(s,2014)==4&&ArmTransport.Layers(s,2013)==1,"dual and belt layers");
        s.Bidirectional=false;s.StackInput=2;s.StackOutput=1;s.ArmTier=4;
        var recipe=p.Get(1114);recipe.Ticks=60;recipe.Yield=new[]{4,2};
        var chain=Build(p,s,Basket(1114),360);
        var q=ChainSheets.One(chain,s);
        var bp=q.Layouts.Pages[0];
        A(q.SideOutlets.Count==1,"byproduct has separate exit");
        var good=q.Forecast(chain,s);
        A(good.Rate[1114]>359.9&&good.Vented[1120]>719.9&&good.SteadySideBlocked==0&&AutoPlan.Safe(good),"two goods at design rate");
        var sides=bp.buildings.Where(b=>Stock.Arms.Contains(b.itemId)&&b.filterId==1120).ToList();
        A(sides.Count==3,"each machine discharges hydrogen");
        foreach(var arm in sides)arm.itemId=2011;
        q.Audit(chain,s);
        var slow=q.Forecast(chain,s);
        A(slow.SteadySideBlocked>0&&slow.FatalBlocked>=slow.SteadySideBlocked&&!AutoPlan.Safe(slow)&&slow.Rate[1114]<100,"slow side inserter blocks main yield");
        var pruned=q.Forecast(chain,s,()=>false,false,0,true);
        A(pruned.Seconds==slow.Seconds-60+1&&pruned.SteadySideBlocked>0&&pruned.FatalBlocked>0&&
            !AutoPlan.Safe(pruned),"prune blocked side discharge only inside the measured window");
        A(q.Constraints.Any(x=>x.Contains("副产物")&&x.Contains("分拣不足")),"inserter audit");
        foreach(var arm in sides)arm.itemId=2014;
        var end=bp.buildings[q.SideOutlets.Keys.Single()];end.itemId=2001;
        q.Audit(chain,s);
        var belt=q.Forecast(chain,s);
        A(belt.SteadySideBlocked>0&&belt.FatalBlocked>=belt.SteadySideBlocked&&!AutoPlan.Safe(belt)&&Math.Abs(belt.Rate[1114]-180)<.1&&Math.Abs(belt.Vented[1120]-360)<.1,"belt backpressure");
        A(q.Constraints.Any(x=>x.Contains("副产物")&&x.Contains("出料带不足"))&&!q.Constraints.Any(x=>x.Contains("分拣不足")),"belt audit updates");
        s.StackOutput=2;q.Audit(chain,s);
        A(q.Forecast(chain,s).Rate[1114]>=359.99&&!q.Constraints.Any(x=>x.Contains("出料带不足")),"output research only on stack-fed belt");
        Console.WriteLine("Span 2/3 plus stack tech OK. Synthetic dual-output main {0:F1}, restricted arm {1:F1}, restricted belt {2:F1}, side blocks {3}",good.Rate[1114],slow.Rate[1114],belt.Rate[1114],belt.SteadySideBlocked);
    }
    static void IntegrationTests(){
        var p=Warper();
        p.Machines[2]=new List<Machine>{new Machine(2901,1,.48),new Machine(2902,3,.9)};
        Recipe(p,2,980,6002,360,1,1109,2,1120,2);
        foreach(int dock in new[]{0,1,2}){
            var oil=Inventory(p);oil.Single=oil.Factory=true;oil.Mode=1;
            oil.Dock=dock;oil.ArmTier=oil.BeltTier=3;oil.Variant=3;oil.RowSpan=80;
            var oilChain=Build(p,oil,Basket(1114),450);
            var splitOil=ChainSheets.One(oilChain,oil);
            var sheet=RoundTrip(splitOil.Layouts.Pages.Single());
            GridCheck(sheet);TransportGraph(sheet,splitOil);Layout.Validate(sheet);
            Eq(225,splitOil.Surplus[1120]);
            var quantities=splitOil.SideOutlets.Keys.Select(i=>sheet.buildings[i].parameters[1]).OrderBy(x=>x).ToArray();
            A(quantities.SequenceEqual(new[]{75,150}),"two hydrogen port loads");
            A(splitOil.Constraints.First().Contains("净余合计 225/分"),"show the aggregate in the planner");
            Eq(225,splitOil.Forecast(oilChain,oil).Vented[1120]);
        }
        Console.WriteLine("Byproduct totals 150+75=225/min OK for belts, PLS and ILS");
        var crack=new Formula{Id=58,Type=5,In=new[]{1114,1120},Qty=new[]{1,2},Out=new[]{1120,1109},Yield=new[]{3,1},Ticks=240};
        p.Add(crack);
        p.Add(new Formula{Id=121,Type=5,In=new[]{1114,1120,1006},Qty=new[]{2,1,1},Out=new[]{1114},Yield=new[]{3},Ticks=240});
        var net=SupplyChain.LoopBalance(p,58,1120,90);
        Eq(90,net.Extra[1120]);Eq(90,net.Extra[1109]);Eq(2,net.Seed[1120]);Eq(90,net.Supply[1114]);
        A(!net.Supply.ContainsKey(1120)&&!p.Recipes[1109].Contains(crack),"exclude gross loop input");
        var reform=SupplyChain.LoopBalance(p,121,1114,30);
        Eq(30,reform.Extra[1114]);Eq(30,reform.Supply[1006]);Eq(30,reform.Supply[1120]);Eq(2,reform.Seed[1114]);
        bool failed=false;
        try{Planner.Balance(crack,1114,30);}catch(InvalidOperationException){failed=true;}
        A(failed,"reject nonpositive net cycle");
        var stock=Inventory(p);stock.Single=stock.Factory=true;stock.Mode=1;stock.BeltTier=stock.ArmTier=3;
        stock.RecipeIds[1120]=58;
        failed=false;try{Build(p,stock,Basket(1120),60);}catch(InvalidOperationException ex){failed=ex.Message.Contains("循环");}
        A(failed,"clear loop boundary");stock.RecipeIds.Clear();
        foreach(int tower in new[]{0,1,2})foreach(int rate in new[]{10,15,30}){
            var s=stock.Fresh();s.Dock=tower;s.Rates[1114]=60;s.Rates[6002]=rate;s.Reverse=rate==15;
            var c=Build(p,s,Basket(1114,6002),60,null,1109,1120);
            var q=ChainSheets.One(c,s);
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);var feed=TransportGraph(bp,q);
            Eq(Math.Min(30,2*rate),q.Reuse[1120]);Eq(Math.Max(0,2*rate-30),c.Nodes[1120].Import);
            A(feed.Contains(1120)==(rate>15)&&q.SideOutlets.Count==(rate<15?1:0),"only net intake or surplus");
            A(q.Discharge.Count==2&&!q.Constraints.Any(x=>x.Contains("缺少出料口")),"separate product exits");
            var trial=q.Forecast(c,s);
            Eq(60,trial.Rate[1114]);Eq(rate,trial.Rate[6002]);Eq(Math.Max(0,30-2*rate),PlantBalance.At(trial.Vented,1120));
            if(rate>15){
                var merge=bp.buildings.Single(b=>b.itemId==2020);
                A(merge.parameters[1]==1&&merge.parameters[4]==2,"side input priority");
            }
            var restored=new ChainSheets();restored.RestorePorts(bp);
            A(restored.SideOutlets.Count==q.SideOutlets.Count&&restored.Discharge.Count==2,"restore both types of outlet");
            if(tower==0)continue;
            if(rate<15){
                var exit=bp.buildings[q.SideOutlets.Keys.Single()];
                var t=exit.outputObj;A(Layout.Tower(t.itemId),"byproduct sent to tower");
                int slot=t.parameters[193+4*exit.outputToSlot]-1;
                A(t.parameters[slot*6]==1120&&t.parameters[slot*6+1]==1,"supply surplus hydrogen");
                t.parameters[6*slot]=1114;
                failed=false;try{Layout.Validate(bp);}catch(System.IO.InvalidDataException){failed=true;}
                A(failed,"reject mixed tower slot");
            }
            if(rate==15){
                var pair=bp.buildings.Where(b=>Layout.Tower(b.itemId)).ToArray();
                pair[0].localOffset_x=pair[1].localOffset_x;pair[0].localOffset_y=pair[1].localOffset_y;
                failed=false;try{Layout.Validate(bp);}catch(System.IO.InvalidDataException){failed=true;}
                A(failed,"reject tower overlap");
            }
        }
        foreach(int dock in new[]{1,2})foreach(int grade in new[]{1,2,3}){
            var s=stock.Fresh();s.Dock=dock;s.Spray=1;s.SelfSpray=true;s.Grade=grade;
            s.Bonus=new[]{0,.125,.2,.25}[grade];s.Doses=new[]{0,12,24,60}[grade];
            s.Rates[1114]=60;s.Rates[6002]=30;s.Reverse=grade==2;
            var c=Build(p,s,Basket(1114,6002),60,null,1109,1120);
            var q=ChainSheets.One(c,s);var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);var feed=TransportGraph(bp,q);
            A(feed.Contains(1140+grade)&&q.Docks==2&&q.Coaters>0,"multi-port tower drug feed");
            Eq(q.PlainBottles*s.Doses/new[]{0,12,27,74}[grade],q.Bottles);
            Eq(q.Bottles,q.Layouts.Strips[0].InputRates[1140+grade]);
            A(bp.desc.Contains("自喷环")&&q.Forecast(c,s).Rate[6002]>=29.99,"physical self-spray loop and throughput");
            s.SelfSpray=false;
            var plain=ChainSheets.One(c,s);
            Eq(q.PlainBottles,plain.Bottles);
            A(q.Coaters==plain.Coaters+1,"physical self-spray adds 1 coater");
        }
        stock.Rates.Clear();
        stock.InGame=true;stock.Dock=1;stock.Unlocked=id=>id!=2103;
        var chain=Build(p,stock,Basket(1204),180,null,1202,1203);
        failed=false;try{ChainSheets.One(chain,stock);}catch(InvalidOperationException){failed=true;}
        A(failed,"respect locked towers");
        stock.Unlocked=id=>true;stock.Bag=id=>id==2103?0:10000;stock.Limit=30;
        var shortStock=ChainSheets.One(chain,stock);
        A(shortStock.Missing>=2&&shortStock.Constraints.Any(x=>x.Contains("上限")),"tower inventory and limit");
        foreach(int dock in new[]{0,1,2}){
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Dock=dock;s.ArmTier=s.BeltTier=3;
            s.Spray=1;s.Reverse=true;
            var chain2=Build(p,s,Basket(1210),10,null,1121);
            var wide=ChainSheets.One(chain2,s);s.Narrow=true;
            var slim=ChainSheets.One(chain2,s);
            var bp=RoundTrip(slim.Layouts.Pages.Single());Layout.Validate(bp);GridCheck(bp);TransportGraph(bp,slim);
            A(bp.dragBoxSize_y<=wide.Layouts.Pages[0].dragBoxSize_y&&bp.dragBoxSize_y<=bp.dragBoxSize_x,"short north-south span");
            A(bp.desc.Contains("纬")||bp.desc.Contains("赤道"),"latitude hint");
            if(dock==0)A(slim.Turned,"turn tall blueprints");
            Console.WriteLine("Narrow dock {0}: Y {1} -> {2}, X {3}",dock,wide.Layouts.Pages[0].dragBoxSize_y,bp.dragBoxSize_y,bp.dragBoxSize_x);
        }
        Recipe(p,0,998,7777,120,1,1114,2,1120,2);
        p.External.Add(1120);
        var totals=p.Calculate(7777,30);
        Eq(30,totals.Supply[1120]);Eq(60,totals.Supply[1007]);
        A(!totals.Extra.ContainsKey(1120),"net import in planner");
        var local=Inventory(p);local.Single=local.Factory=true;local.Mode=1;local.BeltTier=local.ArmTier=3;
        var target=GetOne(p,local,7777,30);
        Eq(30,target.Pick.Reuse[1120]);Eq(30,target.Pick.Layouts.Strips.Single().InputRates[1120]);
        A(target.Pick.Trial.Rate[7777]>=29.99,"single final product with internal reuse");
        var tall=GeometryOne(p,local,1210,10);
        local.Narrow=true;
        var candidate=GeometryOne(p,local,1210,10);
        int shortHeight=candidate.Layouts.Pages[0].dragBoxSize_y;
        A(shortHeight<tall.Layouts.Pages[0].dragBoxSize_y&&candidate.Trial.Rate[1210]>=9.99,"prefer latitude at same rate");
        local.Narrow=false;local.SiteHeight=shortHeight;
        var capped=GeometryOne(p,local,1210,10);
        A(capped.Layouts.Pages[0].dragBoxSize_y<=shortHeight,"explicit Y limit");
        Console.WriteLine("Loop balance, 9 byproduct circuits, 6 spray supply networks, slots, collision, electrical and latitude tests OK");
    }
    // Room, load and charge of a tower follow the drones and are checked by
    // TripRules. The fingerprints are about the place of every part.
    static string Places(BlueprintData page){
        foreach(var t in page.buildings.Where(b=>Layout.Tower(b.itemId))){
            for(int i=0;i<5;i++)t.parameters[6*i+3]=0;
            t.parameters[320]=t.parameters[326]=0;
        }
        return page.ToBase64String();
    }
    static void StableLayouts(){
        var p=Warper();
        var encodings=new List<string>();
        var fallback=new List<string>();
        foreach(int index in Enumerable.Range(0,8)){
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.ArmTier=s.BeltTier=3;
            s.Narrow=index==3||index==5;s.Cluster=index==6;s.Spray=index==3||index==5?1:0;
            s.SelfSpray=index==5;s.Dock=index==4?1:index==5?2:0;
            s.Reverse=index==4;s.Outlet=index==1?2:0;
            int product=new[]{1201,1201,1210,1210,1204,1210,1204,1114}[index];
            int goal=new[]{720,2160,10,45,180,10,180,120}[index];
            var c=Build(p,s,Basket(product),goal,null,1120,1121,1208);
            var q=ChainSheets.One(c,s);
            var bp=q.Layouts.Pages.Single();
            bp.time=new DateTime(2026,1,1);
            var copy=RoundTrip(bp);Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
            GridCheck(copy);TransportGraph(copy,q);
            var flow=q.Forecast(c,s);
            encodings.Add(Places(bp)+"|"+flow.Rate[product].ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"|"+flow.SteadySideBlocked);
            var original=s.Fresh();original.KeepLanes=original.KeepOrder=true;
            var legacy=ChainSheets.One(c,original);
            var page=legacy.Layouts.Pages.Single();
            page.time=bp.time;
            var read=RoundTrip(page);Layout.Validate(read);Layout.ValidatePowerClearance(read);
            GridCheck(read);TransportGraph(read,legacy);
            fallback.Add(Places(page));
        }
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            var fingerprint=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",encodings.ToArray())))).Replace("-","");
            Console.WriteLine("Eight normalized layouts and forecasts SHA256 "+fingerprint);
            // Compare uncoated KeepOrder+KeepLanes geometry against d53814a.
            // Fixtures 3 and 5 now route the coater supply above all rows.
            // Arrival timing now depends on belt grade and physical distance,
            // so only the new-layout fingerprints include the simulated rate.
            var uncoated=string.Join("\n",fallback.Where((v,i)=>i!=3&&i!=5).ToArray());
            var old=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(uncoated))).Replace("-","");
            A(old=="4DBF9DFBCAAA2BA63C2278A0692560E4BCF138CDFB4A195AD6801EAEFB0906A6","d53814a fallback geometry changed");
            var allFallback=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",fallback.ToArray())))).Replace("-","");
            A(allFallback=="0CF9CD0C864E08CD26F4BFD285D41F72B0023B7BD9419A48F3B833998226AE71","fallback with new coater clearance");
            var untouched=string.Join("\n",encodings.Where((v,i)=>i!=5).ToArray());
            var seven=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(untouched))).Replace("-","");
            A(seven=="8AD4E3727CB6D39E37D39F034E08D0A8BB074D44B1A67B4656BF18381241A81E","seven compact layouts changed");
            A(fingerprint=="17D83A478CFCC7D61DD65A476FEBD110EE81E03A6F9F0EBF72AA8E1A52DACD99","compact layouts including self-spray");
        }
    }

    static void PackedAndStretched(){
        var p=Make();
        foreach(int product in new[]{1101,1201})
        foreach(int rate in new[]{600,1200,1440})
        foreach(bool reverse in new[]{false,true}){
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Routing=3;
            s.BeltTier=1;s.ArmTier=3;s.MachineIds[1201]=2304;s.Reverse=reverse;
            var plan=Build(p,s,Basket(product),rate);
            var q=ChainSheets.One(plan,s);
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,q);
            int layers=rate==600?2:4;
            int devices=(product==1101?1:2)*(layers-1)*2;
            A(q.FeedPilers==devices&&q.FeedSplitters==devices&&q.Packed.Contains(1001)&&
                (product==1101||q.Packed.Contains(1101)),"west and internal packed banks");
            int marked=bp.buildings.Count(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]==1001);
            A(marked==layers+(rate==1440?1:0),"full four-stack demand needs independent overflow");
            var run=q.Forecast(plan,s,null,true,720);
            A(AutoPlan.Safe(run)&&run.Rate[product]+1e-8>=rate,"packed trunk must not block or starve");
            Eq(360*layers,bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId)).Max(b=>run.Load[b.index].Limit));
            var locked=s.Fresh();locked.Unlocked=id=>id!=2040;
            var bypass=ChainSheets.One(plan,locked);
            A(bypass.FeedPilers==0&&AutoPlan.Safe(bypass.Forecast(plan,locked)),"locked piler fallback");
        }
        foreach(int product in new[]{1101,1201,1301}){
            var s=Inventory(p);s.Factory=s.Single=s.Cluster=true;s.Mode=1;s.Routing=1;
            s.BeltTier=s.ArmTier=3;s.MachineIds[1301]=2304;s.Dock=product==1101?0:2;
            var plan=Build(p,s,Basket(product),360);
            var q=ChainSheets.One(plan,s);
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,q);
            if(product==1201)A(q.Paired>0&&q.Linked==0,"unequal transfer rows share one belt");
            if(product==1301)A(q.Linked>0,"direct transfer with a second material");
            var arms=bp.buildings.Where(b=>Stock.Arms.Contains(b.itemId)).ToList();
            int longEdges=0;
            foreach(var cell in bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId))){
                var next=cell.outputObj;
                if(next==null||!Stock.Belts.Contains(next.itemId))continue;
                double length=Math.Abs(next.localOffset_x-cell.localOffset_x)+Math.Abs(next.localOffset_y-cell.localOffset_y);
                if(length<1.01)continue;
                Eq(1.5,length);Eq(cell.localOffset_z,next.localOffset_z);longEdges++;
                A(!arms.Any(a=>a.inputObj==cell||a.inputObj==next||a.outputObj==cell||a.outputObj==next),"stretched sorter tap");
            }
            var plain=s.Fresh();plain.KeepLanes=true;
            var before=ChainSheets.One(plan,plain);
            var old=before.Forecast(plan,plain);var now=q.Forecast(plan,s);
            A(longEdges>0&&before.Parts-q.Parts==longEdges/2&&q.Parts==q.Layouts.Bill.Values.Sum(),"two spans replace three cells");
            A(AutoPlan.Safe(now)&&now.First[product]==old.First[product]&&now.Waiting==old.Waiting,"span transit and supply");
            Eq(now.Rate[product],old.Rate[product]);
        }
        Console.WriteLine("Packed ingress, four-stack trees, pressure bypass, local links and 1.5-cell transport OK");
    }
    // Match the in-game snapshot. Vanilla recipes 58/121 are not productive.
    static void SnapshotAndLayoutTests(){
        var p=Warper();
        p.Add(new Formula{Id=58,Type=5,Ticks=240,Productive=false,In=new[]{1114,1120},Qty=new[]{1,2},Out=new[]{1120,1109},Yield=new[]{3,1}});
        p.Add(new Formula{Id=121,Type=5,Ticks=240,Productive=false,In=new[]{1114,1120,1006},Qty=new[]{2,1,1},Out=new[]{1114},Yield=new[]{3}});
        foreach(int recipe in new[]{58,121})foreach(bool unlocked in new[]{false,true}){
            int other=recipe==58?121:58;
            var known=p.KnownRecipes(id=>id==98||id==recipe&&unlocked);
            A(known.Contains(98)&&known.Contains(recipe)==unlocked&&!known.Contains(other),"recipe snapshot isolates locked IDs");
            var copy=new Planner{Recipes=p.Recipes,Machines=p.Machines,Known=known.Contains};
            foreach(var pair in p.Loops)copy.Loops.Add(pair.Key,pair.Value);
            var s=Inventory(p);s.Single=s.Factory=true;s.LoopRecipe=recipe;s.Mode=1;s.ArmTier=s.BeltTier=3;
            s.Spray=1;s.Grade=3;s.SelfSpray=true;
            int product=recipe==58?1120:1114;
            var task=new AutoPlan{Stock=s,Recipes=copy,Product=product,PerMinute=180,Family=k=>k,Outside=new HashSet<int>()};
            AutoPlan.Result result=null;task.Run(()=>false,r=>result=r);
            A(result!=null&&result.Complete,"snapshot solve completed");
            if(!unlocked){
                A(result.Pick==null&&result.Problem.Contains("未解锁"),"locked loop stays blocked");
                continue;
            }
            var q=result.Pick;
            A(q!=null&&q.LoopRecipe==recipe&&q.Units[product].Count==12&&q.Coaters==0,"unlocked loop without fictitious bonus");
            s.Spray=2;s.Dock=2;s.StationStack=4;s.DockWarper=true;
            var speed=GetOne(copy,s,product,180).Pick;
            A(speed.Trial.Rate[product]>=180&&speed.Units[product].Count>=7&&speed.Coaters>=3,"boosted loop reserve and coater");
            var bp=RoundTrip(speed.Layouts.Pages.Single());Layout.Validate(bp);GridCheck(bp);
            AssertStraightSprayExit(bp);
        }
        var six=Inventory(p);six.Single=six.Factory=true;six.Mode=1;six.BeltTier=six.ArmTier=3;
        six.LoopRecipe=121;six.Variant=2;six.Dock=2;six.DockWarper=true;six.StationStack=4;
        var reform=ChainSheets.LoopOne(p,six,p.Loops[121],1114,180,k=>k);
        var board=RoundTrip(reform.Layouts.Pages.Single());Layout.Validate(board);GridCheck(board);
        var demand=board.buildings.Single(b=>b.itemId==2104&&b.parameters[1]==2);
        var ports=board.buildings.Where(b=>b.inputObj==demand).Select(b=>(int)b.inputFromSlot).OrderBy(i=>i);
        A(ports.SequenceEqual(new[]{0,1,8,9,10,11})&&demand.parameters[328]==4&&demand.parameters[24]==1210,"six distinct ILS supply ports with warper slot");
        Console.WriteLine("Six-port ILS reforming loop OK");
        var generic=new AutoPlan();
        foreach(string internalText in new[]{"进带端口不匹配","传送带转弯不连续","无法对齐物流带"}){
            var message=generic.DescribeFailure(new System.IO.InvalidDataException(internalText));
            A(message==AutoPlan.LayoutProblem&&generic.LayoutDetail==internalText&&!message.Contains(internalText),"hide geometry details");
        }
        A(generic.DescribeFailure(new InvalidOperationException("分馏塔尚未解锁"))=="分馏塔尚未解锁","preserve unlock hints");
        var plain=Inventory(p);plain.Factory=plain.Single=true;plain.Mode=1;plain.BeltTier=3;plain.StationStack=4;
        plain.Dock=2;plain.Fractionate=true;plain.Routing=1;
        var noPiler=ChainSheets.FractionateOne(plain,1800);
        A(noPiler.FeedPilers==0&&noPiler.Units[1121].Count>=100,"four-stack inlet alone cannot sustain four-stack recirculation");
        Console.WriteLine("Game snapshot 58/121, locked paths, acceleration, geometry errors and recirculation OK");
    }

    static void AssertStraightSprayExit(BlueprintData bp){
        foreach(var coater in bp.buildings.Where(b=>b.itemId==2313)){
            var belt=bp.buildings.Single(b=>Stock.Belts.Contains(b.itemId)&&b.localOffset_x==coater.localOffset_x&&b.localOffset_y==coater.localOffset_y&&b.localOffset_z==coater.localOffset_z);
            var first=belt.outputObj;
            var next=first==null?null:first.outputObj;
            A(first!=null&&next!=null,"spray outlet has a straight approach");
            float dx=first.localOffset_x-belt.localOffset_x,dy=first.localOffset_y-belt.localOffset_y;
            A(Math.Abs(dx*(next.localOffset_y-first.localOffset_y)-dy*(next.localOffset_x-first.localOffset_x))<.001f,"no elbow adjacent to coater");
        }
    }

    static void AdvancedFeatureTests(){
        SnapshotAndLayoutTests();
        var p=Warper();
        // 1. Multi-port ILS + 4-stack station output + warper slot reservation
        {
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.BeltTier=3;s.ArmTier=3;s.Dock=2;s.StationStack=4;s.DockWarper=true;
            s.MachineIds[1101]=2319;s.MachineIds[1201]=2318;
            var c=Build(p,s,Basket(1201),3600,null,1101);
            var q=ChainSheets.One(c,s);
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);TransportGraph(bp,q);
            var flow=q.Forecast(c,s);
            A(flow.Rate[1201]>=3599.9,"4-stack ILS gear 3600 throughput");
            var demandTower=bp.buildings.First(b=>b.itemId==2104&&b.parameters[1]==2);
            A(demandTower.parameters[328]==4,"station pilerCount=4");
            A(demandTower.parameters[24]==1210&&demandTower.parameters[25]==2&&demandTower.parameters[26]==0,"ILS warper slot reserved");
            int inBelts=bp.buildings.Count(b=>b.inputObj==demandTower);
            A(inBelts==1,"4-stack compresses 3600 iron ingot into 1 belt");
            Console.WriteLine("ILS 4-stack + warper slot OK: inBelts={0}, rate={1:F1}",inBelts,flow.Rate[1201]);
        }
        // 2. Physical self-spray loop geometry check (pure belt & ILS, normal & reversed)
        foreach(int dock in new[]{0,2})foreach(bool rev in new[]{false,true}){
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.BeltTier=3;s.ArmTier=3;s.Dock=dock;s.Spray=1;s.SelfSpray=true;s.Grade=3;s.Reverse=rev;
            var c=Build(p,s,Basket(1204),180,null,1202,1203);
            var q=ChainSheets.One(c,s);
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);var feed=TransportGraph(bp,q);
            A(feed.Contains(1143)&&q.Forecast(c,s).Rate[1204]>=179.99,"self-spray loop valid");
            var coaters=bp.buildings.Where(b=>b.itemId==2313).ToArray();
            A(coaters.Length==q.Coaters&&coaters.Length>=3,"self-spray coater included");
            AssertStraightSprayExit(bp);
        }
        Console.WriteLine("Physical self-spray loop (belt/ILS, normal/reverse) OK");
        // 3. Fractionator deuterium loops (belt, PLS, ILS+warper, spray+self-spray, narrow, reverse)
        foreach(int dock in new[]{0,1,2})foreach(int spray in new[]{0,1}){
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.BeltTier=3;s.Dock=dock;s.DockWarper=dock==2;s.StationStack=dock>0?4:1;
            s.Spray=spray;s.SelfSpray=spray==1;s.Grade=3;s.Fractionate=true;s.Narrow=dock==1;s.Reverse=dock==2;
            int target=dock==2?1800:360;
            var q=ChainSheets.FractionateOne(s,target);
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);
            var fracs=bp.buildings.Where(b=>b.itemId==2314).ToArray();
            A(fracs.Length>0&&q.Trial.Rate[1121]>=target-.01,"fractionator count and rate");
            foreach(var node in bp.buildings.Where(b=>b.itemId==2201||b.itemId==2212)){
                int clear=node.itemId==2212?6:3;
                A(fracs.All(f=>Math.Abs(node.localOffset_x-f.localOffset_x)>=clear||Math.Abs(node.localOffset_y-f.localOffset_y)>=clear),"clear fractionator ports and canopy");
            }
            if(spray>0)AssertStraightSprayExit(bp);
            var piles=bp.buildings.Where(b=>b.itemId==2040).ToArray();
            A(piles.Length>0,"fractionation should have return pilers for variant zero");
            foreach(var pile in piles){
                var exit=bp.buildings.Single(b=>b.inputObj==pile);
                var seen=new HashSet<int>();
                while(exit!=null&&Stock.Belts.Contains(exit.itemId)&&seen.Add(exit.index))exit=exit.outputObj;
                A(exit!=null&&(exit.itemId==2020||exit.itemId==2040),"pile the return before the priority junction");
            }
            foreach(var f in fracs){
                int ins=bp.buildings.Count(b=>b.outputObj==f&&b.outputToSlot==1);
                int outs=bp.buildings.Count(b=>b.inputObj==f&&(b.inputFromSlot==0||b.inputFromSlot==2));
                A(ins==1&&outs==2,"fractionator 3-port wiring");
            }
            var splitters=bp.buildings.Where(b=>b.itemId==2020).ToArray();
            A(splitters.Any(sp=>sp.parameters!=null&&sp.parameters[0]==1),"priority loop splitter");
            if(dock==2){
                var ils=bp.buildings.Where(b=>b.itemId==2104).ToArray();
                A(ils.Length>=2&&ils.All(t=>t.parameters[24]==1210),"fractionator ILS warper slots");
            }
            Console.WriteLine("Fractionator dock={0} spray={1} target={2} -> units={3} parts={4} rate={5:F1}",dock,spray,target,fracs.Length,bp.buildings.Length,q.Trial.Rate[1121]);
        }
        Console.WriteLine("Fractionator deuterium loops OK");
        // 4. Self-feeding loop blueprints (X-ray Cracking #58 for H2 & Graphite, Reforming Refine #121 for Refined Oil)
        p.Add(new Formula{Id=58,Type=5,Ticks=240,Productive=true,In=new[]{1114,1120},Qty=new[]{1,2},Out=new[]{1120,1109},Yield=new[]{3,1}});
        p.Add(new Formula{Id=121,Type=5,Ticks=240,Productive=true,In=new[]{1114,1120,1006},Qty=new[]{2,1,1},Out=new[]{1114},Yield=new[]{3}});
        A(p.LoopRecipesFor(1120).Any(f=>f.Id==58)&&p.LoopRecipesFor(1109).Any(f=>f.Id==58)&&p.LoopRecipesFor(1114).Any(f=>f.Id==121),"loop recipe discovery");
        foreach(var spec in new[]{new[]{58,1120,180},new[]{58,1109,180},new[]{121,1114,180}})
        foreach(int dock in new[]{0,2})foreach(int spray in new[]{0,1}){
            int recipeId=spec[0],prod=spec[1],target=spec[2];
            var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.BeltTier=3;s.ArmTier=3;
            s.Dock=dock;s.DockWarper=dock==2;s.StationStack=dock>0?4:1;
            s.Spray=spray;s.SelfSpray=spray==1;s.Grade=3;s.LoopRecipe=recipeId;
            s.Reverse=dock==2&&spray==1;s.Narrow=dock==0&&spray==1;
            var res=GetOne(p,s,prod,target);
            var q=res.Pick;
            var bp=RoundTrip(q.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);
            var refs=bp.buildings.Where(b=>b.recipeId==recipeId).ToArray();
            A(refs.Length>0&&q.LoopRecipe==recipeId&&q.Trial.Rate[prod]>=target-.01,"self-loop count and rate");
            var splitters=bp.buildings.Where(b=>b.itemId==2020).ToArray();
            A(splitters.Any(sp=>sp.parameters!=null&&sp.parameters[0]==1),"self-loop priority splitter");
            if(dock==2){
                var ils=bp.buildings.Where(b=>b.itemId==2104).ToArray();
                A(ils.Length>=2&&ils.All(t=>t.parameters[24]==1210),"self-loop ILS warper slots");
            }
            if(spray==1){
                var coaters=bp.buildings.Where(b=>b.itemId==2313).ToArray();
                A(coaters.Length>=2&&q.Coaters==coaters.Length,"self-loop spray + self-spray");
            }
            Console.WriteLine("SelfLoop recipe={0} prod={1} dock={2} spray={3} -> units={4} parts={5} rate={6:F1}",recipeId,prod,dock,spray,refs.Length,bp.buildings.Length,q.Trial.Rate[prod]);
        }
        Console.WriteLine("Self-feeding loop recipes (X-ray Cracking & Reforming Refine) OK");
    }
    public static void NetworkTests(){
        StableLayouts();
        PackedAndStretched();
        AdvancedFeatureTests();
        IntegrationTests();
        TransportTests();
        var p=Warper();
        foreach(int tier in new[]{2,3}){
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;
            foreach(int id in p.Recipes.Keys){var k=p.Get(id).Type;if(k==0)s.MachineIds[id]=tier==3?2305:2304;if(k==1)s.MachineIds[id]=tier==3?2319:2315;}
            var z=GetOne(p,s,1210,120);
            var q=z.Pick;
            Console.WriteLine("120 tier "+tier+" arm "+z.Equipment.ArmTier+" variant "+q.Variant+" rate "+q.Trial.Rate[1210]+" #"+z.Tested);
            A(q.Trial.Rate[1210]>=119.99,"120 automatic arm search");
        }
        foreach(int rate in new[]{10,45}){
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;
            var q=GeometryOne(p,s,1210,rate);
            var b=RoundTrip(q.Layouts.Pages.Single());
            GridCheck(b);TransportGraph(b,q);
            A(q.BillCount(2212)>0&&q.Trial.Rate[1210]>=rate-.01,"warper target or substations");
            A(q.Discharge.Count==1&&q.Pilers+q.Splitters==0,"direct exit");
            A(q.BillCount(2020)==q.FeedSplitters&&q.BillCount(2040)==q.FeedPilers,"internal counts");
            // With the shortened row order the plain layout (about 1,320 parts)
            // undercuts the iron-branching one (about 1,450), so only cost is fixed.
            if(rate==10)A(q.Parts<1666,"iron branching or cost");
            Console.WriteLine("Warper {0} per min, {1} parts, {2} substations, {3} internal junctions, simulated {4:F2}",rate,q.Parts,q.BillCount(2212),q.FeedSplitters,q.Trial.Rate[1210]);
        }
        foreach(int mode in new[]{0,1,2,3}){
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.BeltTier=1;s.ArmTier=3;s.MachineIds[1201]=2304;
            s.Routing=mode;
            var q=GetOne(p,s,1201,720).Pick;var b=RoundTrip(q.Layouts.Pages.Single());
            GridCheck(b);TransportGraph(b,q);
            A(q.Trial.Rate[1201]>=719.99&&q.Discharge.Count==2,"parallel lanes");
            if(mode==0)A(q.Linked>0&&q.Parts<200,"retry direct links after the stacked lead loses");
            A(q.FeedPilers==0&&!q.Packed.Contains(1101),"never merge saturated pairs");
            q.ReadPorts(b);A(q.RawOutlets==2&&q.Splitters==0&&q.Pilers==0,"restore separates internal routing");
            s.Outlet=1;s.Routing=3;
            var low=GetOne(p,s,1201,30).Pick;A(low.FeedPilers==0&&low.Splitters==1,"avoid empty pilers");
        }
        {
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.BeltTier=1;s.ArmTier=3;s.MachineIds[1201]=2304;
            var automatic=GetOne(p,s,1201,2160).Pick;
            s.Routing=3;
            var trunk=GetOne(p,s,1201,2160).Pick;s.Routing=1;
            var serial=GetOne(p,s,1201,2160).Pick;
            A(automatic.Linked>0&&automatic.Area<Math.Min(trunk.Area,serial.Area)&&
                automatic.Parts<Math.Min(trunk.Parts,serial.Parts)&&
                automatic.Trial.Rate[1201]>=2159.99,"multi-exit direct route beats packed pairs");
            A(trunk.FeedPilers==0&&!trunk.Packed.Contains(1101),"full iron lanes bypass the merge");
            // Isolate the original 2D comparison: a serial route may also
            // use elevated corridors, but the pairs need floor-level ports.
            var plain=s.Fresh();plain.KeepLanes=plain.KeepOrder=true;
            var fixture=Warper();
            // Six 300/min iron lanes feed six 360/min outlets, leaving
            // 16.7% spare on each packed leg of this synthetic fixture.
            fixture.Get(1201).Qty[0]=5;fixture.Get(1201).Yield[0]=6;fixture.Get(1201).Ticks=360;
            var plan=Build(fixture,plain,Basket(1201),2160);
            var before=ChainSheets.One(plan,plain);
            plain.Routing=3;
            var packed=ChainSheets.One(plan,plain);
            A(packed.Area<before.Area&&packed.Parts<before.Parts&&
                AutoPlan.Safe(packed.Forecast(plan,plain))&&trunk.Trial.Rate[1201]>=2159.99,"useful stacks");
            A(packed.FeedPilers==6&&packed.Packed.Contains(1101)&&packed.FeedSplitters==6,"six reserved leaves");
            var bp=RoundTrip(packed.Layouts.Pages.Single());
            A(bp.buildings.Where(x=>x.itemId==2040).Select(x=>x.yaw).Distinct().Count()==2,"mirrored pilers");
            GridCheck(bp);TransportGraph(bp,packed);
            s.Routing=3;s.Outlet=1;
            var both=GetOne(p,s,1201,600).Pick;both.ReadPorts(RoundTrip(both.Layouts.Pages.Single()));
            A(both.FeedPilers==4&&both.Pilers==0&&both.Splitters==2&&both.FeedSplitters==4&&both.Discharge.Count==4,"outlet restored separately");
        }
        foreach(int locked in new[]{0,1,2}){
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.ArmTier=2;s.BeltTier=3;
            if(locked==0){s.InGame=true;s.Bag=i=>i==2212||i==2040||i==2020?0:9999;}
            if(locked==1)s.Unlocked=i=>i!=2212&&i!=2040&&i!=2020;
            if(locked==2){s.Grid=1;s.Routing=1;}
            var q=GeometryOne(p,s,1210,10,locked==0);
            GridCheck(q.Layouts.Pages.Single());
            A(q.BillCount(2212)==0&&q.BillCount(2201)>0&&q.FeedSplitters==0,"availability");
        }
        foreach(int dock in new[]{0,1,2})foreach(int item in new[]{1201,1204})foreach(bool rotate in new[]{true,false}){
            var st=Inventory(p);st.Factory=st.Single=st.Cluster=true;st.Mode=1;st.Dock=dock;st.BeltTier=st.ArmTier=3;st.Reverse=rotate;
            st.MachineIds[1201]=2304;st.MachineIds[1204]=2303;
            st.Trade[1203]=2;st.Trade[1202]=1;
            int goal=item==1201?360:180;
            var c=Build(p,st,Basket(item),goal,null,1203,1202);
            var q=ChainSheets.One(c,st);var page=RoundTrip(q.Layouts.Pages.Single());
            q.Inspect(c,st);GridCheck(page);
            A(q.Trial.Rate[item]>=goal-.001,"facing or direct target");
            A(item==1201?q.Linked==6:q.Paired==1,"paired geometry");
            var towers=page.buildings.Where(b=>Layout.Tower(b.itemId)).ToList();
            A(towers.Count==(dock>0?2:0),"tower groups");
            foreach(var t in towers){
                var con=page.buildings.Where(b=>b.inputObj==t||b.outputObj==t).ToList();
                A(con.Count>0&&t.parameters.Length==2048,"station params");
                foreach(var b in con){
                    int port=b.inputObj==t?b.inputFromSlot:b.outputToSlot;
                    int mode=t.parameters[192+port*4],slot=t.parameters[193+port*4]-1;
                    A(mode==(b.inputObj==t?1:2)&&slot>=0&&slot<4&&t.parameters[slot*6]==b.parameters[0],"port maps to correct item");
                    if(dock==2&&b.parameters[0]==1203)A(t.parameters[slot*6+1]==0&&t.parameters[slot*6+2]==2,"remote");
                }
            }
            int key=page.buildings.First(b=>b.itemId==2003).index;
            A(q.Trial.Load[key].Material>0,"trace");
            q.Replace(new Dictionary<int,int>{{key,2001}},c,st);
            A(q.BillCount(2001)==1&&q.Trial.Load[key].Limit==360,"belt edit");
            q.Replace(new Dictionary<int,int>{{key,2003}},c,st);
            A(q.BillCount(2001)==0&&q.Trial.Rate[item]>=goal-.001,"belt undo");
            bool rejected=false;try{q.Replace(new Dictionary<int,int>{{key,2304}},c,st);}catch(InvalidOperationException){rejected=true;}
            A(rejected&&q.BillCount(2001)==0,"bad replacement rollback");
            st.SiteWidth=5;rejected=false;try{ChainSheets.One(c,st);}catch(SiteTooSmall){rejected=true;}
            A(rejected,"hard bounds");
        }
        Console.WriteLine("12 site, reverse, shared belts, direct transfers, tower port mappings and local edit combinations OK");
        foreach(int side in new[]{1,2}){
            var st=Inventory(p);st.Factory=st.Single=st.Cluster=true;st.Mode=1;st.Dock=1;st.DockSide=side;st.BeltTier=st.ArmTier=3;
            var c=Build(p,st,Basket(1204),180,null,1203,1202);
            var q=ChainSheets.One(c,st);var page=RoundTrip(q.Layouts.Pages.Single());q.Inspect(c,st);
            var tower=page.buildings.Single(b=>b.itemId==2103);
            A(q.Docks==1&&q.Trial.Rate[1204]>=179.99&&tower.parameters[1]==(side==1?2:1),"one-sided tower");
            A((page.buildings[q.Discharge.Keys.First()].outputObj==null)==(side==1),"preserve belt tail");
        }
        Console.WriteLine("Supply-only and demand-only station layouts OK");
        Matrix(p);
        foreach(int rate in new[]{10,45})foreach(int k in new[]{0,1,2,3,4,5,6,7}){
         var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.Grid=k%4;
         if(k>=4)s.Unlocked=i=>i!=2212;
         var q=GeometryOne(p,s,1210,rate);
         var bp=RoundTrip(q.Layouts.Pages.Single());
         GridCheck(bp);TransportGraph(bp,q);
         int sat=q.BillCount(2212),pole=q.BillCount(2201);
         A(q.Trial.Rate[1210]>=rate-.01,"warper throughput");
         if(k==1||k>=4)A(sat==0&&pole>0,"unexpected substation for locked or tower-only plan");
         if(k==2||k==3)A(sat>0,"missing substation");
         if(k==3)A(pole==0,"strict satellite plan used towers");
         A(Stock.AvailableGrid(k%4,true,k<4)==(k>=6?0:k%4),"grid after research change");
         Console.WriteLine("Power {0}/min, setting {1}, satellite unlocked {2}, satellites {3}, towers {4}, rate {5:F2}",rate,k%4,k<4,sat,pole,q.Trial.Rate[1210]);
        }
        A(Stock.AvailableGrid(1,false,true)==0&&Stock.AvailableGrid(1,true,false)==1,"tower availability");
        A(Stock.AvailableGrid(3,true,false)==0&&Stock.AvailableGrid(3,true,true)==3,"satellite selection");
        Console.WriteLine("16 manual/automatic power layouts, placement coverage and grid connectivity OK");
        Console.WriteLine("Power, internal transport and inventory OK");
    }
}

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Exercise the real socket selection and endpoint-to-span conversion.
        internal static BlueprintBuilding[] SpanFixture(Stock stock,int span,double demand){
            var owner=new Band{N=new Need{Kind=0}};
            var layout=new Layout(stock);
            var machine=layout.Piece(2303,0,0);machine.recipeId=98;owner.Units.Add(machine);
            var input=new Route{Id=1202,Dy=span+1,Port=1,Row=owner,Rate=demand};
            owner.Positions.Add(input);
            owner.Positions.Add(new Route{Id=1203,Dy=2,Port=0,Row=owner});
            var cells=new Dictionary<int,BlueprintBuilding>();
            for(int i=-2;i<=2;i++)cells.Add(i,layout.Piece(2003,i,span+1));
            layout.Attach(input,cells);
            return layout.parts.Where(b=>Stock.Arms.Contains(b.itemId)).ToArray();
        }
    }
}
