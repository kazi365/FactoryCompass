using FactoryCompass;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Text.RegularExpressions;

public static partial class ChainTests {
#if FC_SPRAY_SAMPLES
    // Record the features available before routing. Use the measured bill
    // for machine counts and the same row capacity as ProcessSearch.Choices.
    public static string SpraySamples;
    static void RecordSpray(string key,AutoPlan model,AutoPlan.Result result){
        var s=model.Stock;
        int[] pitches={4,4,6,8,10,8};
        int width=s.RowSpan>=12?s.RowSpan:60;
        using(var file=new StreamWriter(SpraySamples,true)){
            foreach(var n in model.Chain.Steps){
                var units=result.Pick.Units[n.Id];
                var m=model.Recipes.Machines[n.Recipe.Type].First(x=>x.Id==units[0].FixedMachine);
                int floor=n.Kind==2?ArmTransport.LabHeight(s,n,m):1;
                int capacity=floor*Math.Max(1,width/pitches[n.Kind]);
                file.WriteLine("{0},{1},{2},{3},{4},{5}",key,n.Recipe.Id,n.Recipe.In.Length,
                    units.Count,(units.Count+capacity-1)/capacity,s.Applies(n.Recipe)?1:0);
            }
        }
    }
#endif
    static string Cell(object x) {
        return "\""+Convert.ToString(x,CultureInfo.InvariantCulture).Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ")+"\"";
    }
    static int[] Numbers(string s){return s.Split(',').Select(int.Parse).ToArray();}
    static Planner Vanilla(string file,out Stock stock){
        var names=new Dictionary<int,string>();
        var stacks=new Dictionary<int,int>();
        var models=new Dictionary<int,int>();
        var p=new Planner{Known=id=>true};
        string version="";
        foreach(var line in File.ReadLines(file)){
            var t=line.Split('|');
            if(t[0]=="V"){version=t[1];continue;}
            int k=int.Parse(t[1]);
            if(t[0]=="M"){
                if(!p.Machines.ContainsKey(k))p.Machines[k]=new List<Machine>();
                p.Machines[k].Add(new Machine(int.Parse(t[2]),double.Parse(t[3],CultureInfo.InvariantCulture),double.Parse(t[4],CultureInfo.InvariantCulture)));
            }else if(t[0]=="I"){names[k]=t[2];stacks[k]=int.Parse(t[3]);models[k]=int.Parse(t[4]);}
            else p.Add(new Formula{Id=int.Parse(t[2]),Type=k,Ticks=int.Parse(t[3]),In=Numbers(t[4]),Qty=Numbers(t[5]),
                Out=Numbers(t[6]),Yield=Numbers(t[7]),Productive=t[8]=="1"});
        }
        foreach(var pool in p.Machines.Values)pool.Sort((l,r)=>l.Speed.CompareTo(r.Speed));
        A(version!=""&&p.Recipes.Count==151&&p.Loops.ContainsKey(58)&&p.Loops.ContainsKey(121),"expected vanilla 151 + loops");
        stock=new Stock{Version=version,Name=id=>names[id],Model=id=>models[id],Stack=id=>stacks[id],
            Unlocked=names.ContainsKey,Bag=id=>0,Factory=true,Single=true,Mode=1,LabDepth=3,BoxDepth=2};
        return p;
    }
    sealed class Scenario {
        public string Name;
        public int Id,Rate,Special,Cap,Height,BeltTier,ArmTier;
        public bool Tower,NoStations;
        public Dictionary<int,int> Pins;
        public int Width;
        public Scenario(string n,int id,int rate,bool tower=false,int special=0,int cap=0,int height=0){
            Name=n;Id=id;Rate=rate;Tower=tower;Special=special;Cap=cap;Height=height;
        }
    }
    static IEnumerable<Scenario> Scenarios(Planner p){
        foreach(int id in p.Recipes.Keys.OrderBy(x=>x))
            yield return new Scenario("base-"+id,id,id>=6001&&id<=6006?10:id>=1101&&id<=1113?360:6);
        yield return new Scenario("fraction",1121,360,true,115);
        yield return new Scenario("fraction-high",1121,1800,true,115);
        yield return new Scenario("xray",1120,180,true,58);
        yield return new Scenario("graphite",1109,180,true,58);
        yield return new Scenario("reform",1114,180,true,121);
        yield return new Scenario("iron",1101,3600,true);
        yield return new Scenario("iron-high",1101,7200,true);
        yield return new Scenario("copper",1104,5400,true);
        yield return new Scenario("board",1301,1800,true);
        yield return new Scenario("motor",1203,360,true);
        yield return new Scenario("turbine",1204,180,true);
        yield return new Scenario("processor",1303,120,true);
        yield return new Scenario("cap300",1203,120,true,0,300);
        yield return new Scenario("cap900",1204,360,true,0,900);
        yield return new Scenario("latitude",1303,240,true,0,0,30);
        yield return new Scenario("white",6006,30,true,0,1200);
        yield return new Scenario("rocket",1503,60,true,0,900);
    }
    // Follow only ingredients reachable from the chosen outputs. Every
    // consumer of the same product shares the same pinned recipe. An
    // unpinned silicon leaf means mining. Hydrogen, deuterium and photons
    // use the benchmark's standard external feeds (unless the target).
    static IEnumerable<Dictionary<int,int>> Routes(Planner planner,int target,bool makeHydrogen,List<int> todo,
        HashSet<int> seen,Dictionary<int,int> pins){
        while(todo.Count>0){
            int i=todo[todo.Count-1];todo.RemoveAt(todo.Count-1);
            List<Formula> options;
            if(!seen.Add(i)||!planner.Recipes.TryGetValue(i,out options)||
                i!=target&&(i==1120&&!makeHydrogen||i==1121||i==1208))continue;
            bool mine=i==1003 && i!=target;
            if(!mine&&options.Count==1){todo.AddRange(options[0].In);continue;}
            if(mine)foreach(var next in Routes(planner,target,makeHydrogen,new List<int>(todo),
                new HashSet<int>(seen),new Dictionary<int,int>(pins)))yield return next;
            foreach(var f in options.OrderBy(x=>x.Id)){
                var more=new List<int>(todo);more.AddRange(f.In);
                var path=new Dictionary<int,int>(pins);path.Add(i,f.Id);
                foreach(var next in Routes(planner,target,makeHydrogen,more,new HashSet<int>(seen),path))yield return next;
            }
            yield break;
        }
        yield return pins;
    }
    static IEnumerable<Scenario> RecipeCases(Planner p,bool makeHydrogen){
        int index=0;
        foreach(var sc in Scenarios(p).Where(x=>x.Name.StartsWith("base-"))){
            foreach(var pins in Routes(p,sc.Id,makeHydrogen,new List<int>{sc.Id},new HashSet<int>(),new Dictionary<int,int>())){
                if(makeHydrogen&&(sc.Id==1120||!pins.ContainsKey(1120)))continue;
                string key=String.Join("-",pins.OrderBy(x=>x.Key).Select(x=>x.Key+"r"+x.Value).ToArray());
                yield return new Scenario((makeHydrogen?"hydrogen-":"route-")+(index++)+"-"+sc.Id+(key==""?"":"-"+key),sc.Id,sc.Rate){Pins=pins};
            }
        }
    }
    // Run separately so the historical 151 + 17 scenarios stay comparable.
    static IEnumerable<Scenario> LayoutCases(){
        foreach(bool locked in new[]{false,true}){
            string suffix=locked?"-locked":"";
            yield return new Scenario("site-2311-80x100"+suffix,2311,6){Width=80,Height=100,NoStations=locked};
            yield return new Scenario("site-2311-79x97"+suffix,2311,6){Width=79,Height=97,NoStations=locked};
        }
        // The optimized pass has valid geometry here, but exceeds the cap.
        yield return new Scenario("site-2311-cap",2311,6){Width=80,Cap=2535};
        yield return new Scenario("site-2103-131x153",2103,6){Width=131,Height=153};
        yield return new Scenario("flow-1610",1610,6);
        yield return new Scenario("flow-2014",2014,6);
    }
    // Use the production rates of the normal base cases. Each combination
    // goes through the same planner, blueprint validation and finite supply.
    static IEnumerable<Scenario> FixedTierCases(Planner p){
        int[] products={1101,1103,1116,1203,1204,1301,1303,1501,1613,6001,6004,6006};
        var cases=Scenarios(p).Where(sc=>sc.Name.StartsWith("base-")).ToDictionary(sc=>sc.Id);
        foreach(int id in products)
        for(int belt=1;belt<=3;belt++)
        for(int arm=1;arm<=4;arm++)
            yield return new Scenario("tier-"+id+"-b"+belt+"-a"+arm,id,cases[id].Rate){
                BeltTier=belt,ArmTier=arm};
    }
    // A zero selector means auto. Report the actual installed tiers across
    // every page, including mixed runs, rather than a zero from that selector.
    static string InstalledTiers(HashSet<int> installed,int[] ids){
        var levels=Enumerable.Range(1,ids.Length).Where(i=>installed.Contains(ids[i-1]))
            .Select(i=>i.ToString(CultureInfo.InvariantCulture)).ToArray();
        return levels.Length==0?"0":string.Join("+",levels);
    }
    public static void Benchmark(string file,string dest,string folder,string pattern,string preference,bool layoutChecks,string preset,bool autoSpray,bool fixedTiers=false,bool recipeRoutes=false,bool makeHydrogen=false){
        Stock basic;var p=Vanilla(file,out basic);
#if FC020
        p.Preference=(RoutePreference)Enum.Parse(typeof(RoutePreference),preference,true);
#else
        if(!String.Equals(preference,"Standard",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Legacy source supports Standard only");
#endif
        if(folder!="")Directory.CreateDirectory(folder);
        int total=0,ok=0,pass=0;
        using(var log=new StreamWriter(dest,false,new System.Text.UTF8Encoding(true))){
            log.AutoFlush=true;
            log.WriteLine("case,id,name,goal,limit,height,ok,reason,pages,largest,area,parts,belts,lowBelts,MW,rate,fulfilment,met,ms,tested,ports,towers,pilers,recipe,notes,forecasts,simSeconds,waits,lateRate,preference,width,noStations,preset,raw,blocked,sideBlocked,waiting,processMs,candidates,coaters,bottles,inputs,steadyWaiting,backpressure,fatalBlocked,steadySideBlocked,beltTier,armTier");
            var scenarios=recipeRoutes?RecipeCases(p,makeHydrogen):fixedTiers?FixedTierCases(p):layoutChecks?LayoutCases():Scenarios(p);
            foreach(var sc in scenarios.Where(v=>Regex.IsMatch(v.Name,pattern))){
                var s=basic.Fresh();int id=sc.Id;
                if(sc.Pins!=null)s.RecipeIds=new Dictionary<int,int>(sc.Pins);
                if(fixedTiers){s.BeltTier=sc.BeltTier;s.ArmTier=sc.ArmTier;}
                s.Limit=sc.Cap;s.SiteHeight=sc.Height;s.SiteWidth=sc.Width;
                if(sc.NoStations)s.Unlocked=x=>x!=GameIds.PLS&&x!=GameIds.ILS&&basic.Unlocked(x);
                if(sc.Tower){s.Dock=1;s.StationStack=4;s.Tier=3;}
                if(sc.Special==115)s.Fractionate=true;
                else s.LoopRecipe=sc.Special;
#if FC030
#if FC_CONSTRUCTION
                s.Weights=OptimizeWeights.Build;
#else
                s.Weights=OptimizeWeights.Presets[Array.IndexOf(new[]{"Balanced","Compact","Economy","Resources"},preset)];
#endif
                s.AutoSpray=autoSpray;
#endif
                var task=new AutoPlan{Recipes=p,Product=id,PerMinute=sc.Rate,Stock=s,Family=i=>i,
                    Outside=new HashSet<int>(new[]{1120,1121,1208}.Where(x=>x!=id))};
                if(makeHydrogen)task.Outside.Remove(1120);
#if FC030
                if(layoutChecks)task.Trace=line=>Console.WriteLine(sc.Name+" "+line);
#endif
                var t=Stopwatch.StartNew();
                AutoPlan.Result r=null;AutoPlan model=task;ChainSheets q=null;
                string why="",late="";int forecasts=0;
                double processMs=0,raw=0;
                int candidates=0;
                try {
                    var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>());
                    if(sc.Special==0)search.Run(
                        ()=>false,(m,x)=>{if(x.Complete){model=m;r=x;}});
                    else task.Run(()=>false,x=>{if(x.Complete)r=x;});
                    t.Stop();
                    if(r==null||r.Pick==null)throw new Exception(r==null?"no result":r.Problem);
                    q=r.Pick;
#if FC_SPRAY_SAMPLES
                    if(q.Coaters>0)RecordSpray(sc.Name,model,r);
#endif
#if FC020
                    raw=RawValuation.Total(p,q.NetInlets);
#endif
#if FC030
                    processMs=search.ProcessMs;candidates=search.CandidateCount;
                    A(AutoPlan.Safe(q.Trial)&&q.Trial.Seconds>0,"failed steady state");
                    A(Math.Abs(raw-q.Raw)<1e-6,"raw mismatch");
#endif
                    if(pattern!=".")Console.WriteLine("{0} belt {1} arm {2} v {3} cluster {4} route {5} rate {6:0.##} split {7}",sc.Name,r.Equipment.BeltTier,r.Equipment.ArmTier,r.Equipment.Variant,r.Equipment.Cluster,r.Equipment.Routing,q.Trial.Rate[id],q.FeedSplitters);
                    A(q.Trial!=null&&q.Trial.Rate.ContainsKey(id),"no forecast");
#if FC020
                    forecasts=r.Forecasts;
                    if(q.Trial.LateRate>=0)late=q.Trial.LateRate.ToString("0.#####",CultureInfo.InvariantCulture);
#if FC_CRAFT
                    var tree=CraftProjection.Read(model,r);
                    var manifest=new CraftPlan(model.Recipes,tree,id);
                    var built=manifest.Materials.Where(x=>x.Made).ToDictionary(x=>x.Item);
                    var entries=manifest.Inputs.ToDictionary(x=>x.Item);
                    var actual=q.Layouts.Pages.SelectMany(g=>g.buildings)
                        .Where(b=>b.recipeId>0||b.itemId==GameIds.Fractionator)
                        .ToLookup(b=>b.itemId==GameIds.Fractionator?115:(int)b.recipeId);
                    A(built.Count==q.Units.Count&&built.All(x=>q.Units.ContainsKey(x.Key)&&
                        x.Value.MachineCount==q.Units[x.Key].Count&&
                        x.Value.MachineCount==actual[x.Value.Source.Id].Count()),"craft list equipment");
                    A(entries.Count==q.NetInlets.Count&&entries.All(x=>q.NetInlets.ContainsKey(x.Key)&&
                        Math.Abs(x.Value.InletRate-q.NetInlets[x.Key])<1e-6),"craft list net inputs");
                    A(manifest.Materials.All(x=>x.Level>=2)&&manifest.Inputs.All(x=>x.Source.IsMining==(x.Level==1)),"craft groups");
#endif
                    if(!q.SpecialLine){
#if !FC_CRAFT
                        var tree=RecipeSearch.Route(model,r);
#endif
                        A(tree.Steps.Count==model.Chain.Steps.Count(),"wrong number of stages");
                        A(Math.Abs(tree.MW-q.Power)<1e-5,"power mismatch");
                        var machines=q.Layouts.Pages.SelectMany(g=>g.buildings).Where(a=>a.recipeId>0).ToLookup(a=>a.recipeId);
                        foreach(var step in model.Chain.Steps){
                            var line=tree.Steps[step.Id];
                            A(line.Formula.Id==step.Recipe.Id&&machines[line.Formula.Id].Count()==line.Count,"wrong recipe or machine count "+step.Id);
                            A(!r.Equipment.RecipeIds.ContainsKey(step.Id)||r.Equipment.RecipeIds[step.Id]==line.Formula.Id,"manual recipe ignored");
                            A(Math.Abs(line.Rate-step.Rate)<1e-5,"wrong preview rate");
                        }
                        foreach(var x in model.Chain.Active){
                            double needed=x.Import+(x.Id==q.Drug?q.Bottles:0);
                            A(Math.Abs(needed-PlantBalance.At(tree.Supply,x.Id))<1e-5,"net intake mismatch "+x.Id);
                        }
                        var balance=new Dictionary<int,double>();
                        foreach(var line in tree.Steps.Values){
                            foreach(var change in line.Formula.NetFlow(line.Boost))
                                Plan.Add(balance,change.Key,tree.Runs(line)*change.Value);
                        }
                        foreach(var feed in tree.Supply)Plan.Add(balance,feed.Key,feed.Value);
                        foreach(var vent in tree.Extra)Plan.Add(balance,vent.Key,-vent.Value);
                        Plan.Add(balance,sc.Id,-sc.Rate);
                        if(q.Drug>0)Plan.Add(balance,q.Drug,-q.Bottles);
                        A(balance.Values.All(v=>Math.Abs(v)<1e-5),"tree inputs/outputs fail material balance");
                    }
#endif
#if FC_SUPPLY
                    MeasureSupply(sc,model,r,autoSpray?preset:"Manual");
#endif
                    if(layoutChecks){
                        A(q.Layouts.Pages.Count==1,"expected one page before tower split");
                        A(!q.Layouts.Pages[0].buildings.Any(x=>Layout.Tower(x.itemId)),"unexpected station");
                    }
                    int j=0;
                    foreach(var b in q.Layouts.Pages){
                        Layout.Validate(b);
                        var copy=RoundTrip(b);
                        Layout.Validate(copy);Layout.ValidatePowerClearance(copy);GridCheck(copy);
                        if(!q.SpecialLine)TransportGraph(copy,q);
                        else {
                            var a=copy.buildings;
                            int chosen=q.IsFractionator?115:q.LoopRecipe;
                            int units=a.Count(z=>q.IsFractionator?z.itemId==2314:z.recipeId==chosen);
                            A(chosen>0&&(sc.Special==0||sc.Special==chosen)&&units==q.Units[id].Count&&units>0,
                                "loop recipe or preview machine count");
                            A(a.Any(z=>z.itemId==2020&&z.parameters[0]==1),"no priority return");
                            foreach(var f in a.Where(z=>z.itemId==2314))
                                A(a.Count(z=>z.outputObj==f&&z.outputToSlot==1)==1&&a.Count(z=>z.inputObj==f&&(z.inputFromSlot==0||z.inputFromSlot==2))==2,"fraction ports");
                        }
                        if(sc.Width>0&&b.dragBoxSize_x>sc.Width)throw new Exception("超出场地宽度");
                        if(sc.Cap>0&&b.buildings.Length>sc.Cap)throw new Exception("超过件数上限");
                        if(b.dragBoxSize_y>(sc.Height>0?sc.Height:156))throw new Exception("超出纬线或场地高度");
                        if(folder!="")File.WriteAllText(Path.Combine(folder,sc.Name+"-"+(++j)+".txt"),b.ToBase64String());
                    }
                    // Even when two pins compete for the same co-product,
                    // audit the returned geometry and supply. A dormant pin
                    // must still fail the explicit recipe-selection check.
                    if(sc.Pins!=null)foreach(var pin in sc.Pins)
                        A(model.Chain.Steps.Any(n=>n.Id==pin.Key&&n.Recipe.Id==pin.Value),"route pin ignored "+pin.Key);
                }catch(Exception e){why=e.Message;}
                t.Stop();
                var pieces=q==null?new BlueprintBuilding[0]:q.Layouts.Pages.SelectMany(b=>b.buildings).ToArray();
                var installed=new HashSet<int>(pieces.Select(b=>(int)b.itemId));
                string beltTier=InstalledTiers(installed,Stock.Belts),armTier=InstalledTiers(installed,Stock.Arms);
                if(fixedTiers && why=="" && (beltTier!=sc.BeltTier.ToString() || armTier!=sc.ArmTier.ToString()))
                    why="Installed transport tiers "+beltTier+"/"+armTier+" do not match pins";
                bool success=why=="";
#if FC030
                bool met=success&&AutoPlan.Safe(q.Trial);
#else
                bool met=success&&q.Trial.Fulfilment>=.999999;
#endif
                if(success)ok++;if(met)pass++;total++;
                int recipe=q==null?0:q.SpecialLine?(q.IsFractionator?115:q.LoopRecipe):model.Chain.Nodes[id].Recipe.Id;
                log.WriteLine(string.Join(",",new object[]{sc.Name,id,s.Name(id),sc.Rate,sc.Cap,sc.Height,success?1:0,why,
                    q==null?0:q.Layouts.Pages.Count,q==null?0:q.Layouts.Pages.Max(b=>b.buildings.Length),q==null?0:q.Area,
                    pieces.Length,pieces.Count(b=>Stock.Belts.Contains(b.itemId)),pieces.Count(b=>b.itemId==2001||b.itemId==2002),
                    q==null?0:Math.Round(q.Power,5),q==null?0:Math.Round(PlantBalance.At(q.Trial.Rate,id),5),
                    q==null?"0":q.Trial.Fulfilment.ToString("R",CultureInfo.InvariantCulture),met?1:0,Math.Round(t.Elapsed.TotalMilliseconds,2),r==null?0:r.Tested,
                    pieces.Count(b=>b.outputObj!=null&&Layout.Tower(b.outputObj.itemId)),pieces.Count(b=>Layout.Tower(b.itemId)),
                    pieces.Count(b=>b.itemId==2040),recipe,q==null?"":string.Join(" / ",q.Constraints.ToArray()),forecasts,
                    q==null?0:q.Trial.Seconds,q==null?"":string.Join(" ",q.Trial.Lost.OrderByDescending(v=>v.Value).Take(3).Select(v=>s.Name(v.Key)).ToArray()),late,
                    preference,sc.Width,sc.NoStations?1:0,preset,Math.Round(raw,8),
                    q==null?-1:q.Trial.Blocked,q==null?-1:q.Trial.SideBlocked,q==null?-1:q.Trial.Waiting,
                    Math.Round(processMs,4),candidates,q==null?0:q.Coaters,q==null?0:q.Bottles,
#if FC020
                    q==null?"":string.Join(" ",q.NetInlets.Select(x=>x.Key+"="+x.Value.ToString("R",CultureInfo.InvariantCulture)).ToArray())
#else
                    ""
#endif
#if FC030
                    ,q==null?-1:q.Trial.SteadyWaiting,q==null?-1:q.Trial.Backpressure,
                    q==null?-1:q.Trial.FatalBlocked,q==null?-1:q.Trial.SteadySideBlocked
#else
                    ,"","","",""
#endif
                    ,beltTier,armTier
                }.Select(Cell).ToArray()));
                if(layoutChecks)Console.WriteLine("{0}: {1} {2}",sc.Name,met?"OK":"FAILED",success?"rate="+q.Trial.Rate[id]:why);
                else if(total%25==0||!success)Console.WriteLine("{0}: {1} {2}",total,sc.Name,why);
            }
        }
        Console.WriteLine("Total {0} valid {1} target {2}",total,ok,pass);
        if(layoutChecks&&(total==0||pass!=total))throw new InvalidOperationException("Layout regression: "+pass+"/"+total);
        if(recipeRoutes&&(total==0||pass!=total))throw new InvalidOperationException("Recipe selections: "+pass+"/"+total);
        if(fixedTiers && (total!=144 || pass!=total))throw new InvalidOperationException("Fixed transport tiers: "+pass+"/"+total);
    }
}
