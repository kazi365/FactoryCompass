using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;

public static partial class ChainTests {
    static void ReceiverEdges(){
        var p=Warper();var s=Inventory(p);
        s.Factory=s.Single=true;s.Mode=1;s.Tier=3;s.Dock=1;s.StationStack=1;s.BeltTier=3;
        foreach(int lanes in new[]{2,4}){
            int full=1800*lanes;
            var parallel=GetOne(p,s,1101,full).Pick;
            A(parallel.Pilers==0&&parallel.Discharge.Count==lanes&&parallel.Trial.Rate[1101]>=full-1e-6,"full lanes remain independent");
            int goal=1440*lanes;
            s.Routing=3;
            var pick=GetOne(p,s,1101,goal).Pick;
            s.Routing=0;
            var bp=RoundTrip(pick.Layouts.Pages.Single());
            Layout.Validate(bp);GridCheck(bp);TransportGraph(bp,pick);
            int west=bp.buildings.Count(b=>b.inputObj!=null&&Layout.Tower(b.inputObj.itemId));
            int east=bp.buildings.Count(b=>b.outputObj!=null&&Layout.Tower(b.outputObj.itemId));
            A(west==lanes&&east==1&&pick.Pilers==2*(lanes-1),"tower output research only applies to departures");
            A(Math.Abs(pick.Trial.Rate[1101]-goal)<1e-4,"merged inlet accepts full throughput");
            Console.WriteLine("StationStack=1 iron {0}/min west={1}, east={2}, pilers={3}, area={4}, trial={5:F2}",goal,west,east,pick.Pilers,pick.Area,pick.Trial.Rate[1101]);
        }
        var low=s.Fresh();low.Routing=3;low.InGame=true;low.Bag=id=>id==GameIds.Piler?4:5000;
        A(GetOne(p,low,1101,5760).Pick.Discharge.Count==2,"four pilers support two pairs only");
        low.Bag=id=>id==GameIds.Splitter?2:5000;
        A(GetOne(p,low,1101,5760).Pick.Discharge.Count==2,"reserve third splitter for 4:1");
        low.Bag=id=>id==GameIds.Splitter?3:id==GameIds.Piler?6:5000;
        A(GetOne(p,low,1101,5760).Pick.Discharge.Count==1,"exact 4:1 stock");
        var locked=s.Fresh();locked.Unlocked=id=>id!=GameIds.Splitter;
        A(GetOne(p,locked,1101,3600).Pick.Pilers==0,"locked junction fallback");
    }
    static void ModuleEdges(){
        var p=Warper();var s=Inventory(p);
        s.Factory=s.Single=s.InGame=true;s.Mode=1;s.Tier=3;s.Limit=250;
        s.Bag=id=>Stock.Arms.Contains(id)?(id==2012?1000:0):Stock.Belts.Contains(id)?(id==2002?3000:0):1000;
        var single=GetOne(p,s,1203,120).Pick;
        A(!single.Modular&&single.Layouts.Pages.Count==1&&single.Parts<=s.Limit&&single.Docks==0&&
            single.Missing==0&&single.Trial.Rate[1203]>=119.999,"compact motor line fits 250 parts without stations");
        // Keep the multi-page inventory and handoff checks below the single-page threshold.
        s.Limit=single.Parts-1;
        var a=GetOne(p,s,1203,120).Pick;
        A(a.Modular&&a.Layouts.Pages.Count>=2&&a.Layouts.Pages.Count<6&&a.Docks>=a.Layouts.Pages.Count&&a.Docks<=2*a.Layouts.Pages.Count&&a.LargestPage<=s.Limit,"pack small stages under page limit");
        A(a.Missing==0&&a.BillCount(2012)>0&&a.BillCount(2002)>0,"stocked grades before fastest tiers");
        A(Math.Abs(a.Trial.Rate[1203]-120)<1e-5&&a.NetInlets.Count==2,"packed output and imports");
        var graph=Build(p,s,Basket(1203),120);
        foreach(var n in graph.Active)A(Math.Abs(n.Import-PlantBalance.At(a.NetInlets,n.Id))<1e-5,"net material conservation");
        foreach(var page in a.Layouts.Pages){
            var bp=RoundTrip(page);
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);ChainSheets.ValidateModule(bp);
            var towers=bp.buildings.Where(x=>Layout.Tower(x.itemId)).ToList();
            A(towers.Count>=1&&towers.Count<=2&&
                bp.buildings.Any(port=>towers.Contains(port.inputObj))&&bp.buildings.Any(port=>towers.Contains(port.outputObj)),
                "module must connect both demand and supply ports");
        }
        Console.WriteLine("motor 120/min, cap {3}, MkII stock, {0} pages {1} towers {2} missing",a.Layouts.Pages.Count,a.Docks,a.Missing,s.Limit);
        var scarce=s.Fresh();
        int belts=a.BillCount(2002);
        scarce.Bag=id=>id==2002?belts-1:id==2003?100: s.Bag(id);
        var b=GetOne(p,scarce,1203,120).Pick;
        A(b.BillCount(2003)>0&&b.Trial.Fulfilment>=.999999,"reserve stock across pages and upgrade");
        var pinned=s.Fresh();pinned.BeltTier=3;pinned.ArmTier=3;
        var c=GetOne(p,pinned,1203,120).Pick;
        A(c.BillCount(2002)==0&&c.BillCount(2012)==0&&c.Missing>0,"explicit grade locks");
        var mid=s.Fresh();mid.Limit=600;mid.InGame=false;mid.Dock=1;mid.StationStack=4;
        var line=GetOne(p,mid,1210,30).Pick;
        A(line.Modular&&line.LargestPage<=600&&line.Layouts.Pages.Count<=6&&line.Docks<=12,"multi-stage 600-piece warper");
        A(Math.Abs(line.Trial.Rate[1210]-30)<1e-5,"partial exports retain their internal consumers");
        var available=new HashSet<int>(line.NetInlets.Keys);
        bool multi=false;
        for(int i=0;i<line.Layouts.Pages.Count;i++){
            var bp=RoundTrip(line.Layouts.Pages[i]);var row=line.Layouts.Strips[i];
            var outputs=ChainSheets.ModuleOutputs(bp);
            A(row.Feeds.All(available.Contains)&&row.Orders.All(o=>outputs.Contains(o.Product)),"topological page handoff");
            A(bp.shortDesc.StartsWith("模块 "+(i+1).ToString("00")),"page numbering after packing");
            available.UnionWith(outputs);
            if(outputs.Count>1)multi=true;
        }
        A(multi&&available.Contains(1210),"shared intermediates exported on packed pages");
        var oil=Inventory(p);oil.Factory=oil.Single=true;oil.Mode=1;oil.Feed=2;oil.Dock=1;
        var refining=Build(p,oil,Basket(1114),2880);
        Stock chosen;
        var bank=ChainSheets.Modules(refining,oil,()=>false,out chosen);
        A(bank.Trial.Fulfilment>=.999999&&bank.Layouts.Pages.Count==1,"recover starved feed without an extra tower page");
        Console.WriteLine("warper 30/min cap 600: {0} pages {1} towers, largest {2}",line.Layouts.Pages.Count,line.Docks,line.LargestPage);
    }

    static void SpecialSockets(){
        var p=Warper();var s=Inventory(p);
        s.Factory=s.Single=true;s.Mode=1;s.Tier=2;s.Feed=2;s.BeltTier=3;s.ArmTier=1;
        // Exercise the last free south port while the byproduct owns the other one.
        p.Add(new Formula{Id=888,Type=4,Ticks=90,In=new[]{1212,1108},Qty=new[]{3,1},Out=new[]{1198,1199},Yield=new[]{3,1}});
        p.Add(new Formula{Id=889,Type=5,Ticks=90,In=new[]{1007},Qty=new[]{3},Out=new[]{1196,1197},Yield=new[]{3,1}});
        // Three chemical inputs leave just port 7 for a second long-span arm.
        p.Add(new Formula{Id=890,Type=3,Ticks=240,In=new[]{1007,1008,1000},Qty=new[]{3,2,1},Out=new[]{1195},Yield=new[]{1}});
        foreach(int id in new[]{1123,1198,1196,1195}){
            int target=id==1123?80:id==1195?30:120;
            var graph=Build(p,s,Basket(id),target);var a=ChainSheets.One(graph,s);
            var trial=a.Forecast(graph,s,()=>false);
            var bp=RoundTrip(a.Layouts.Pages.Single());
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,a);
            var machine=bp.buildings.Single(x=>x.recipeId==p.Get(id).Id);
            var arms=bp.buildings.Where(x=>Stock.Arms.Contains(x.itemId)).ToList();
            var slots=arms.Select(x=>x.inputObj==machine?x.inputFromSlot:x.outputToSlot).OrderBy(x=>x).ToArray();
            var expected=id==1123?new[]{0,1,2,5}:id==1198?new[]{0,1,2,6,7,8}:id==1195?new[]{0,1,2,5,7}:new[]{0,1,2,3,4};
            A(arms.All(x=>x.inputObj!=null&&x.outputObj!=null)&&slots.SequenceEqual(expected),"special sockets "+id);
            A(Math.Abs(trial.Rate[id]-target)<1e-5,"special low tier arm rate "+id);
            Console.WriteLine("machine {0} arms {1} rate {2:F2}",machine.itemId,arms.Count,trial.Rate[id]);
        }
    }

    static void SearchEdges(){
        var p=Warper();
        var ordinary=new Formula{Type=0,Ticks=120};
        var chem=new Formula{Type=3,Ticks=120};
        p.ByProduct[2201]=2304;p.ByProduct[2203]=2305;p.ByProduct[1123]=2317;
        double slow=RecipeSearch.MachineWork(p,ordinary,2201,60);
        double fast=RecipeSearch.MachineWork(p,ordinary,2203,60);
        double quantum=RecipeSearch.MachineWork(p,chem,1123,60);
        A(quantum==3600&&fast==4800&&slow==7200,"rank same recipe ticks by 2x, 1.5x, 1x machine speeds");
        var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Tier=3;
        var single=DiagnosticSingle(p,s,1203,120);
        var published=GetOne(p,s,1203,120).Pick;
        AssertPublished(published,s);
        s.Limit=300;
        var winner=GetOne(p,s,1203,120).Pick;
        AssertPublished(winner,s);
        A(winner.Single && winner.Parts<=300 && winner.Docks==0 && AutoPlan.Safe(winner.Trial),
            "automatic motor line fits cap 300 without requesting stations");
        s.Limit=200;
        var compact=GetOne(p,s,1203,120).Pick;
        A(compact.Single&&compact.Parts<=s.Limit&&compact.Docks==0&&AutoPlan.Verified(compact),
            "mixed rows avoid forced motor pagination");
        // Exercise both sides of the actual single-page cost boundary.
        // A fixed limit can become a single page as routing improves.
        s.Limit=compact.Parts-1;
        var split=GetOne(p,s,1203,120).Pick;
        AssertPublished(split,s);
        // Preserve the actual spare upstream capacity through the
        // ranking, publication and page-limit tests.
        A(single.Trial.Backpressure>0&&AutoPlan.Safe(single.Trial)&&single.Trial.FatalBlocked==0,
            "full upstream belts with sufficient motor output");
        A(published.Single&&published.Docks==0&&published.Trial.Backpressure>0&&
            published.Trial.Seconds==single.Trial.Seconds&&published.Trial.Rate[1203]>=120-1e-8,
            "do not prune a balanced motor line or replace it with towers");
        A(split.Modular&&split.LargestPage<=s.Limit&&split.Trial.Backpressure>0&&split.Trial.FatalBlocked==0&&split.Trial.SteadySideBlocked==0,
            "preserve nonfatal pressure across tower pages");
        var choices=new[]{single,split};
        A(RecipeSearch.Shortlist(choices,s).Single()==split,"cap applies per page");
        s.Limit=0;
        var bp=single.Layouts.Pages[0];bp.dragBoxSize_y=156;
        A(RecipeSearch.Shortlist(choices,s).Single()==single,"safe single wins");
        bp.dragBoxSize_y=157;
        A(RecipeSearch.Shortlist(choices,s).Single()==split,"high latitude risk loses to buildable modules");
        bp.dragBoxSize_y=156;single.Trial.Fulfilment=.9;
        A(RecipeSearch.Shortlist(choices,s).Single()==split,"underperforming single");
    }

    static void ShopEdges(){
        var p=Warper();
        foreach(int count in new[]{8,10,12,15,16}){
            var s=Inventory(p);s.Single=s.Factory=s.IntegratedMall=true;s.Tier=2;s.Mode=1;s.Limit=900;
            var orders=new Dictionary<int,int>();var external=new HashSet<int>();
            for(int j=0;j<count;j+=3){
                int[] ids=Enumerable.Range(7800+count*20+j,Math.Min(3,count-j)).ToArray();
                int product=8500+count*20+j;orders[product]=1;external.UnionWith(ids);
                p.Add(new Formula{Id=product,Type=0,Ticks=120,In=ids,Qty=ids.Select(id=>1).ToArray(),Out=new[]{product},Yield=new[]{1}});
            }
            Func<ShopPlan> build=()=>new ShopPlanner(p,s,k=>k,orders,6,external,new HashSet<int>(),new Dictionary<int,LocalFeed>()).Choose();
            Action reject=()=>{
                bool failed=false;
                try{build();}catch(InvalidOperationException ex){failed=ex.Message.Contains("分组");}
                A(failed,"tower slot or budget limit gives grouping advice");
            };
            s.Dock=count==8||count==12?1:2;
            // Three stations hold 15 goods, a fourth one takes the sixteenth.
            if(count>15){s.StationLimit=3;reject();s.StationLimit=ShopPlanner.TowerLimit;}
            foreach(int mode in new[]{0,1,2}){
                s.Narrow=mode==1;s.SiteWidth=mode==2?200:0;
                var r=build();var q=r.Layout;
                var bp=RoundTrip(q.Layouts.Pages.Single());
                Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,q);
                var ys=bp.buildings.Where(x=>Layout.Tower(x.itemId)).Select(x=>x.localOffset_y).OrderBy(y=>y).ToArray();
                int pitch=s.Dock==1?(mode==0?12:18):(mode==0?24:28);
                int towers=count<=10?2:count>15?4:3;
                if(towers==2&&mode==0)pitch++;
                // Three interstellar stations stand in two columns, half a
                // pitch apart. The game wants 29 m between any two of them and
                // 15 m between planetary ones, also where cells are narrowest.
                int step=s.Dock==2&&towers>2?pitch/2:pitch;
                A(ys.Length==towers&&ys.Select((y,i)=>y-step*i).Distinct().Count()==1,"tower bank spacing");
                var bank=bp.buildings.Where(x=>Layout.Tower(x.itemId)).ToArray();
                double cell=mode==0?1.102:1.043;
                A(bank.All(a=>bank.All(b=>a==b||Math.Sqrt(Math.Pow((a.localOffset_x-b.localOffset_x)*cell,2)+
                    Math.Pow((a.localOffset_y-b.localOffset_y)*1.2566,2))>(s.Dock==2?29:15))),"stations too close for the game");
                A(bp.desc.Contains(Layout.EquatorAdvice)==(mode==0),"compact tower latitude warning");
                A(r.Service.Fulfilment>=.999999&&q.Layouts.Strips.Single().Feeds.Length==count,"all shop inputs reach their consumers");
                Console.WriteLine("shop {0} inputs, pitch={1} tiles, {2} parts",count,pitch,q.Parts);
            }
            if(count<=10)continue;
            s.SiteWidth=0;s.Narrow=false;s.Limit=100;reject();
            if(count==15){s.Limit=900;s.DockWarper=true;s.StationLimit=3;reject();}
        }
    }

    static void FractionEdges(){
        var p=Warper();var s=Inventory(p);s.Factory=s.Single=s.Fractionate=true;s.Mode=1;s.BeltTier=3;
        A(ChainSheets.StackUse(1,24,.01)==1&&ChainSheets.StackUse(4,0,.01)==1,"single cargo or freshly repacked");
        A(ChainSheets.StackUse(4,20,.01)<ChainSheets.StackUse(4,6,.01)&&
            ChainSheets.StackUse(4,6,.01)<1,"progressive stack decay");
        var longRing=ChainSheets.FractionateOne(s,1400);
        s.Variant=3;
        var shortRings=ChainSheets.FractionateOne(s,1400);
        int n=longRing.Units[1121].Count;
        A(n==22&&shortRings.Units[1121].Count==n,"compare same number of fractionators");
        double actual=longRing.Trial.Rate[1121],repacked=shortRings.Trial.Rate[1121];
        double ideal=7200*(1-Math.Pow(.99,n));
        A(actual<ideal&&actual>=1400&&Math.Abs(actual-longRing.Capacity[1121])<1e-5,"derated long ring sizes correctly");
        A(repacked>actual&&Math.Abs(repacked-2*7200*ChainSheets.FractionYield(4,n/2,.01))<1e-5,
            "each piler bank resets its own segment");
        // Keep all 22 fractionators and reduce the product collector to
        // 360/min. Even a lower delivery target must not hide an outlet jam.
        foreach(var k in longRing.Discharge.Keys)longRing.Layouts.Pages.Single().buildings[k].itemId=GameIds.BeltI;
        longRing.SpecialTarget=300;
        var capped=longRing.Forecast(null,s);
        A(capped.Rate[1121]>=300&&capped.Fulfilment==1&&capped.FatalBlocked>0&&
            capped.Backpressure==0&&!AutoPlan.Safe(capped),"blocked deuterium outlet overrides fulfilled demand");
        s.Variant=0;
        var boundary=ChainSheets.FractionateOne(s,1420);
        A(boundary.Units[1121].Count>n&&boundary.Trial.Rate[1121]>=1420,"add capacity near crossover");
        Console.WriteLine("22 fractionators, ideal {0:F2}, one ring {1:F2}, two short rings {2:F2}",ideal,actual,repacked);
    }

    static void PackingEdges(){
        var p=Warper();
        var s=Inventory(p);
        s.Factory=s.Single=true;s.Mode=1;s.Tier=3;s.Limit=200;
        var line=GetOne(p,s,1203,120).Pick;
        var page=RoundTrip(line.Layouts.Pages.Single());
        Layout.Validate(page);Layout.ValidatePowerClearance(page);GridCheck(page);
        A(page.buildings.Where(b=>b.recipeId>0).GroupBy(b=>b.localOffset_y)
            .Any(g=>g.Select(b=>b.recipeId).Distinct().Count()>1),"multiple recipes share a physical shelf");
        A(line.Parts<=200&&line.PackedSupply,"mixed shelves meet the six-hour inlet budget");
        // Native paste checks the outer body even where no sorter is
        // mounted. Keep the station approach clear after a quarter turn.
        foreach(int product in new[]{1114,1116})
        foreach(int dock in new[]{1,2}){
            var setup=s.Fresh();setup.Limit=0;setup.Dock=dock;setup.BeltTier=3;setup.ArmTier=4;
            var graph=Build(p,setup,Basket(product),24);
            var input=setup.Fresh();input.WestBank=true;input.Shelves=1;
            var packed=ChainSheets.AssembleOne(graph,input,false,true,null,true);
            var capped=ChainSheets.AssembleOne(graph,input.Fresh(),false,true,null,true,
                maxArea:packed.Area,maxParts:packed.Parts);
            var candidate=capped.Layouts.Pages.Single();
            candidate.time=packed.Layouts.Pages.Single().time;
            A(candidate.ToBase64String()==packed.Layouts.Pages.Single().ToBase64String(),
                "equal cost caps must preserve the entire shelf");
            foreach(bool floor in new[]{false,true}){
                bool rejected=false;
                try{
                    ChainSheets.AssembleOne(graph,input.Fresh(),false,true,null,true,
                        maxArea:floor?1:int.MaxValue,maxParts:floor?int.MaxValue:1);
                }catch(InvalidOperationException){rejected=true;}
                A(rejected,"impossible fixed footprint must be rejected");
            }
            var sheet=RoundTrip(packed.Layouts.Pages.Single());
            Layout.Validate(sheet);Layout.ValidatePowerClearance(sheet);GridCheck(sheet);
            var stations=sheet.buildings.Where(b=>Layout.Tower(b.itemId)).ToList();
            A(stations.Count>0 && sheet.buildings.Any(b=>b.recipeId>0),"wide-machine tower fixture");
            foreach(var t in stations)
            foreach(var b in sheet.buildings.Where(b=>b.recipeId>0)){
                float across=packed.Turned ? b.localOffset_y-t.localOffset_y : b.localOffset_x-t.localOffset_x;
                A(Math.Abs(across)>=7,"refinery and chemical plant clear the station approach");
            }
        }
        foreach(int dock in new[]{1,2}){
            var setup=s.Fresh();setup.Limit=0;setup.Dock=dock;setup.DockWarper=dock==2;
            var graph=Build(p,setup,Basket(1203),120);
            var input=setup.Fresh();input.WestBank=true;
            var bank=ChainSheets.AssembleOne(graph,input,false,true,null,true);
            var bp=RoundTrip(bank.Layouts.Pages.Single());
            Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);
            ChainSheets.ValidateModule(bp);
            var tower=bp.buildings.Single(b=>Layout.Tower(b.itemId));
            var belt=bp.buildings.Where(b=>b.inputObj==tower||b.outputObj==tower).ToArray();
            A(belt.Any(b=>b.inputObj==tower)&&belt.Any(b=>b.outputObj==tower),
                "one tower has departures and returns");
            A(belt.Select(b=>b.inputObj==tower?b.inputFromSlot:b.outputToSlot).Distinct().Count()==belt.Length,
                "each station connection owns a different port");
            if(dock==2)A(tower.parameters[24]==GameIds.SpaceWarper,"reserved warper slot");
            A(AutoPlan.Safe(bank.Forecast(graph,setup)),"west return throughput");
            var again=ChainSheets.AssembleOne(graph,input.Fresh(),false,true,null,true);
            // Blueprint headers include the wall-clock export time.
            again.Layouts.Pages.Single().time=bank.Layouts.Pages.Single().time;
            A(again.Layouts.Pages.Single().ToBase64String()==bank.Layouts.Pages.Single().ToBase64String(),
                "stable station port order");
        }
    }

    public static void UpgradeTests(){
        PackingEdges();
        A(Layout.LaneEdge(21,false)==25 && Layout.LaneEdge(21,true)==26,
            "a trunk taking the outermost column needs an extra cell");
        FractionEdges();
        ShopEdges();
        SearchEdges();
        SpecialSockets();
        ModuleEdges();
        ReceiverEdges();
        var p=Warper();
        var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Tier=3;
        p.Add(new Formula{Id=9,Type=1,Ticks=240,In=new[]{1006},Qty=new[]{4},Out=new[]{1104,1109},Yield=new[]{1,1}});
        Recipe(p,1,917,1109,60,2,1011,1);
        Action<int> match=id=>{
            A(p.Get(1109).Id==id,"recipe order in theory");
            var graph=Build(p,s,Basket(1109),60);
            A(graph.Nodes[1109].Recipe.Id==id,"recipe order in demand graph");
        };
        match(17);
        p.Preference=RoutePreference.Rare;match(917);
        p.Known=id=>id!=917;match(17);
        p.Known=id=>true;p.Preference=RoutePreference.Economy;match(917);
        p.Choices[1109]=p.Recipes[1109].FindIndex(f=>f.Id==9);match(9);
        var root=new AutoPlan{Stock=s,Recipes=p,Product=1109,PerMinute=60,Outside=new HashSet<int>(),Family=i=>i};
        AutoPlan.Result chosen=null;AutoPlan model=null;
        new RecipeSearch(root,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,r)=>{model=m;chosen=r;});
        A(chosen!=null&&chosen.Pick!=null&&chosen.Equipment.RecipeIds[1109]==9,"pinned secondary recipe");
        var tree=RecipeSearch.Route(model,chosen);
        A(tree.Steps[1109].Formula.Id==9&&tree.Extra[1104]==60&&tree.Supply[1006]==240,"dual output preview");
        A(chosen.Pick.Layouts.Pages.Single().buildings.Any(b=>b.recipeId==9),"recipe in blueprint");
        p=Warper();s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Tier=3;s.Dock=1;s.StationStack=4;
        var reserved=s.Fresh();reserved.Routing=3;reserved.BeltTier=3;
        var fast=GetOne(p,reserved,1101,5760);
        A(fast.Forecasts>0&&fast.Forecasts<fast.Tested&&fast.Pick.Trial.Seconds>0,"shortlist requires complete forecast");
        A(fast.Pick.Discharge.Count==1&&fast.Pick.Pilers==6&&fast.Pick.FeedSplitters==3,"80% inbound load and two levels of east stacking");
        var fullIn=GetOne(p,s,1101,7200).Pick;
        A(fullIn.FeedSplitters==0&&fullIn.Discharge.Count==4&&fullIn.Pilers==0,"no chained splitter or saturated merge at 100% load");
        var iron=RoundTrip(fast.Pick.Layouts.Pages.Single());
        GridCheck(iron);TransportGraph(iron,fast.Pick);
        A(iron.buildings.Count(b=>b.outputObj!=null&&Layout.Tower(b.outputObj.itemId))==1,"one tower receiver");
        var bad=RoundTrip(iron);
        var tap=bad.buildings.First(b=>b.itemId==GameIds.Splitter);
        int gap=Enumerable.Range(0,4).Single(k=>!bad.buildings.Any(b=>
            b.outputObj==tap&&b.outputToSlot==k||b.inputObj==tap&&b.inputFromSlot==k));
        var extraBelt=new BlueprintBuilding{itemId=2003,index=bad.buildings.Length,
            localOffset_x=tap.localOffset_x+new[]{0,1,0,-1}[gap],localOffset_y=tap.localOffset_y+new[]{1,0,-1,0}[gap]};
        bad.buildings=bad.buildings.Concat(new[]{extraBelt}).ToArray();
        bool collision=false;
        try{Layout.Validate(bad);}catch(InvalidDataException e){collision=e.Message=="传送带占用分流器空口";}
        A(collision,"native paste rejects ground belts at a splitter's unused port");
        var locked=s.Fresh();locked.Unlocked=id=>id!=GameIds.Piler;
        A(GetOne(p,locked,1101,7200).Pick.Pilers==0,"locked piler fallback");
        var fixedGrade=s.Fresh();fixedGrade.BeltTier=3;
        A(GetOne(p,fixedGrade,1203,120).Pick.Layouts.Pages.SelectMany(page=>page.buildings).All(b=>!Stock.Belts.Contains(b.itemId)||b.itemId==2003),"manual belt pin");
        p.Add(new Formula{Id=740,Type=4,Ticks=120,In=new[]{1208},Qty=new[]{2},Out=new[]{1122,1120},Yield=new[]{2,2}});
        var anti=GetOne(p,s,1122,30).Pick.Layouts.Pages.Single().buildings;
        var collider=anti.First(b=>b.itemId==GameIds.ParticleCollider);
        A(anti.Where(b=>Layout.Tower(b.itemId)).All(b=>Math.Abs(b.localOffset_x-collider.localOffset_x)>8),
            "collider body clears the station port stub");
        var cap=s.Fresh();cap.Limit=100;cap.Dock=0;
        var modules=GetOne(p,cap,1203,120).Pick;
        A(modules.Modular&&modules.LargestPage<=cap.Limit&&modules.TowerIn&&modules.TowerOut,"automatic tower split");
        A(modules.Trial.Rate[1203]>=119.999&&modules.NetInlets.Keys.OrderBy(i=>i).SequenceEqual(new[]{1001,1002}),"intermediate rates cancel");
        foreach(var page in modules.Layouts.Pages){
            var b=RoundTrip(page);Layout.Validate(b);GridCheck(b);ChainSheets.ValidateModule(b);
            A(b.buildings.Any(x=>x.inputObj!=null&&Layout.Tower(x.inputObj.itemId)) &&
                b.buildings.Any(x=>x.outputObj!=null&&Layout.Tower(x.outputObj.itemId)),"each page independent");
        }
        cap.Limit=1;
        var tiny=new AutoPlan{Stock=cap,Recipes=p,Product=1203,PerMinute=120,Outside=new HashSet<int>(),Family=i=>i};
        AutoPlan.Result error=null;tiny.Run(()=>false,r=>error=r);
        A(error!=null&&error.Pick==null&&!String.IsNullOrEmpty(error.Problem),"impossible cap");
        cap.Unlocked=id=>id!=GameIds.PLS&&id!=GameIds.ILS;
        A(!ChainSheets.MaySplit(cap),"no undeveloped towers");
        var frac=s.Fresh();frac.Fractionate=true;frac.BeltTier=3;
        var ring=GetOne(p,frac,1121,360).Pick;
        double normal=ring.Trial.Rate[1121];
        A(normal>0&&ring.Trial.First[1121]>0,"fractionator warms up");
        var hydrogen=ring.Layouts.Pages.Single().buildings.First(b=>b.outputObj!=null&&b.outputObj.itemId==GameIds.Fractionator);
        hydrogen.itemId=2001;
        A(ring.Forecast(null,frac).Rate[1121]<normal*.5,"slower recirculation lowers actual output");
        ring.Discharge.Clear();
        var sealedRing=ring.Forecast(null,frac);
        Eq(0,sealedRing.Rate[1121]);
        A(sealedRing.FatalBlocked>0&&!AutoPlan.Safe(sealedRing),"closed fractionator outlet");
        p.Add(new Formula{Id=58,Type=5,Ticks=240,In=new[]{1114,1120},Qty=new[]{1,2},Out=new[]{1120,1109},Yield=new[]{3,1}});
        p.Add(new Formula{Id=121,Type=5,Ticks=240,In=new[]{1114,1120,1006},Qty=new[]{2,1,1},Out=new[]{1114},Yield=new[]{3}});
        foreach(var id in new[]{58,121}){
            var loop=s.Fresh();loop.LoopRecipe=id;
            int product=id==58?1120:1114;
            var q=GetOne(p,loop,product,180).Pick;
            A(q.Trial.First[product]>0&&q.Trial.Rate[product]>=179.999,"primed net outflow");
            q.Discharge.Clear();
            Eq(0,q.Forecast(null,loop).Rate[product]);
        }
        Console.WriteLine("0.2.1 recipe parity, surplus, Top-K, locked equipment, stacking, modules, slow and blocked loops OK");
    }
}
