using System;using System.Collections.Generic;using System.Globalization;using System.IO;using System.Linq;using FactoryCompass;
// Plans one order the way the panel does and saves every sheet as product-rate-number.txt.
public static partial class ChainTests {
    static string Setting(string name){return Environment.GetEnvironmentVariable(name)??"";}
    static double Setting(string name,double other){double v;return double.TryParse(Setting(name),NumberStyles.Float,CultureInfo.InvariantCulture,out v)?v:other;}
    // The simulator has the game's assemblies but no planner. Carry the
    // admissible lower rows with the sheet, bound to its export signature.
    static void SaveRows(string path,string text,LatitudeZone zone){
        var page=new BlueprintData();
        if(page.FromBase64String(text)!=BlueprintDataIOError.OK)throw new InvalidDataException("sheet not readable");
        var fit=new LatitudeFit(page,false,zone.Segments);
        var rows=new List<string>{text.Substring(text.LastIndexOf('"')+1)};
        // Keep every legal lower row. Try the centre of each band first,
        // breaking half-row ties towards the equator on either hemisphere.
        var bands=Latitude.Bands(zone.Segments).Where(b=>zone.Holds(b.Low)&&zone.Holds(b.High));
        foreach(var band in bands.OrderBy(b=>b.High<0).ThenBy(b=>b.Near)){
            int free=band.Rows-fit.Rows;
            string label=Path.GetFileName(path)+" band "+band.Low+".."+band.High;
            if(free<0)throw new InvalidDataException(label+" too tall: "+fit.Rows);
            var sites=Enumerable.Range(band.Low,free+1)
                .Select(r=>new{Row=r,Forward=fit.At(band,r),Back=fit.At(band,r,true),Offset=Math.Abs(2*(r-band.Low)-free)})
                .Where(p=>p.Forward||p.Back).ToArray();
            string span=sites.Length==0?"none":sites.First().Row+".."+sites.Last().Row;
            // Count both headings at each distinct central row. Offset is
            // twice the distance to the exact centre, also for negative rows.
            int hits=sites.Where(p=>p.Offset<=1).Sum(p=>(p.Forward?1:0)+(p.Back?1:0));
            int required=free%2==0?2:4;
            Console.WriteLine("ROWS "+label+" starts "+sites.Length+" range "+span+
                " yaw0 "+sites.Count(p=>p.Forward)+" yaw180 "+sites.Count(p=>p.Back)+" centre "+hits+"/"+required);
            if(hits!=required)throw new InvalidDataException(label+" centre placements "+hits+"/"+required);
            foreach(var p in sites.OrderBy(p=>p.Offset).ThenBy(p=>Math.Abs(2*p.Row+fit.Rows-1))){
                if(p.Forward)rows.Add(p.Row+":0");
                if(p.Back)rows.Add(p.Row+":180");
            }
        }
        File.WriteAllLines(Path.ChangeExtension(path,".rows"),rows);
    }
    static string Took(System.Diagnostics.Stopwatch clock){return clock.Elapsed.TotalSeconds.ToString("0.0",CultureInfo.InvariantCulture);}
    // A shop that fills one stack of every building. The list beside the sheet
    // tells the simulation what is due and how many couriers the plan asks for.
    static void Shop(Planner recipes,Stock s,int[] ids,string name,string folder){
        s.IntegratedMall=true;s.ShopBoundary=(int)Setting("FC_SHOP_FROM",0);s.Limits=ids.ToDictionary(i=>i,s.Stack);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        // The same call as the panel: a supply picked by hand, or every one that is unlocked.
        int mode=s.Dock>0?s.Dock+3:s.Mode==2?3:s.ShopBoundary;
        var modes=mode>0?new[]{mode}:new[]{4,5,3,0}.Where(m=>m==0||s.Unlocked(ShopPlanner.Device(m))&&(m!=3||s.CanDeliver)).ToArray();
        var plan=ShopPlanner.Build(recipes,s,Basket(ids),new[]{1.0,.5,.25},modes,mode==0,k=>k,
            new HashSet<int>(Setting("FC_OUT").Split(new[]{'+'},StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)),new HashSet<int>(),new Dictionary<int,LocalFeed>(),()=>false);
        string took=Took(clock);
        var q=plan.Layout;var page=q.Layouts.Pages.Single();var flow=q.Trial??q.Forecast(plan.Chain,plan.Stock);
        // A timed-out prediction otherwise looks like a very generous
        // deadline, so even a shop the panel marks incomplete would pass.
        if(flow.Fulfilment<.999999||ids.Any(id=>!flow.First.ContainsKey(id)))
            throw new InvalidOperationException("预计无法备齐所有货架");
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,name+"-01.txt"),text=page.ToBase64String();
        File.WriteAllText(path,text);SaveRows(path,text,s.Zone??Latitude.Zones(Latitude.Stock)[0]);
        File.WriteAllLines(Path.ChangeExtension(path,".shelf"),new[]{"seconds:"+flow.Seconds.ToString("0",CultureInfo.InvariantCulture)}
            .Concat(q.Shelf.OrderBy(x=>x.Key).Select(x=>"shelf:"+x.Key+":"+x.Value)).Concat(q.BoxSupplies.OrderBy(x=>x.Key).Select(x=>"box:"+x.Key+":"+x.Value.Count)));
        foreach(string note in q.Constraints)Console.WriteLine("NOTE "+note);
        Console.WriteLine("SHOP "+q.Shelf.Count+" shelves "+q.BoxSupplies.Count+" boxes "+q.Docks+" towers full after "+(flow.Seconds/60.0).ToString("0.0",CultureInfo.InvariantCulture)+" min by the forecast");
        Console.WriteLine("PLAN 1 sheets "+q.Area+" cells "+q.Parts+" parts "+q.Power.ToString("0.0",CultureInfo.InvariantCulture)+" MW "+took+" s first_s "+took+" total_s "+took);
    }
    public static void Sheets(string fixture,string order,string folder){
        var part=order.Split(',');int id=int.Parse(part[0]);double rate=double.Parse(part[1],CultureInfo.InvariantCulture);
        Stock basic;var recipes=Vanilla(fixture,out basic);var s=basic.Fresh();
        // late research: labs 15 high, towers and sorters stacking four
        if(Setting("FC_LATE")=="1"){s.LabDepth=15;s.StationStack=4;s.StackInput=4;s.StackOutput=4;s.LegacyStack=6;}
        int tech;if(int.TryParse(Setting("FC_TECH"),out tech))s=TechStock(basic,tech);
        // as the panel does: towers pick their own stacks, the drones are those of the research
        s.AutoStationStack=Setting("FC_STACK")!="fixed";
        s.Facilities=new FacilityProfile(Setting("SIM_SPEED",78.4),(int)Setting("SIM_CARRY",200),warpDrive:true);
        int zone;if(int.TryParse(Setting("FC_ZONE"),out zone)&&zone>0){s.Zone=Latitude.Zones(200)[zone];s.SiteHeight=s.Zone.Rows;}
        int spray;if(int.TryParse(Setting("FC_SPRAY"),out spray)&&spray>0){s.Spray=spray;recipes.Spray=spray;}
        // the panel's own choice: only steps that are worth their proliferator, and bottles that are coated themselves
        s.AutoSpray=s.Spray==1&&Setting("FC_SPRAY_PICK")=="1";s.SelfSpray=s.Spray>0&&Setting("FC_SPRAY_BOTTLE")=="1";
        // the tower picked for the entries: 1 planetary, 2 interstellar
        int dock;if(int.TryParse(Setting("FC_DOCK"),out dock)){s.Dock=dock;s.DockWarper=dock==2;}
        // what a player has: goods not researched yet as 2318+2319, a bag with so many of everything, recipes as 1210:79
        if(Setting("FC_LOCK")!=""){var no=new HashSet<int>(Setting("FC_LOCK").Split('+').Select(int.Parse));var had=s.Unlocked;s.Unlocked=i=>!no.Contains(i)&&had(i);recipes.CanBuild=s.Unlocked;}
        int bag;if(int.TryParse(Setting("FC_BAG"),out bag)){s.InGame=true;s.Bag=i=>bag;s.PreferShopTech=true;s.Bidirectional=true;}
        // grades picked by hand: belt, sorter, assembler, smelter, chemical plant; 0 is automatic
        if(Setting("FC_GEAR")!=""){
            var gear=Setting("FC_GEAR").Split(',').Select(int.Parse).ToArray();
            s.BeltTier=gear[0];s.ArmTier=gear[1];s.ShopMachines=new Dictionary<int,int>();
            int[] kinds={0,1,3};
            for(int i=0;i<3;i++)if(gear[i+2]>0)s.ShopMachines[kinds[i]]=Stock.Pools[kinds[i]][gear[i+2]-1];
        }
        if(Setting("FC_RECIPE")!="")foreach(var x in Setting("FC_RECIPE").Split('+').Select(x=>x.Split(':')))recipes.Choices[int.Parse(x[0])]=int.Parse(x[1]);
        // belts only, and goods made on the sheet that never enter a tower
        if(Setting("FC_BELT")=="1"){var known=s.Unlocked;s.Unlocked=i=>i!=GameIds.PLS&&i!=GameIds.ILS&&known(i);}
        s.Closed=Setting("FC_CLOSED")=="1";
        // most parts of one blueprint, as the research allows
        int most;if(int.TryParse(Setting("FC_LIMIT"),out most))s.Limit=most;
        // goods with an entry picked by hand, as 1000:1+1005:2 with 1 belt, 2 box, 3 tower
        if(Setting("FC_IN")!=""){
            s.Inlets=new InletPolicy(Setting("FC_IN").Split('+').Select(x=>x.Split(':')).ToDictionary(x=>int.Parse(x[0]),x=>int.Parse(x[1])),30);
            s.CanDeliver=true;s.Carry=100;s.CourierSpeed=24;s.CourierMaxAngle=180;
        }
        if(Setting("FC_SHOP")!=""){Shop(recipes,s,Setting("FC_SHOP").Split('+').Select(int.Parse).ToArray(),part[0]+"-"+part[1],folder);return;}
        var task=new AutoPlan{Recipes=recipes,Product=id,PerMinute=rate,Stock=s,Family=i=>i,Outside=new HashSet<int>(new[]{1120,1121,1208}.Concat(Setting("FC_OUT").Split(new[]{'+'},StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)).Where(x=>x!=id))};
        // threads that help, 0 for none; versions before 0.4.7 have no helpers
        var workers=typeof(AutoPlan).Assembly.GetType("FactoryCompass.Workers");
        if(workers!=null&&Setting("FC_HELPERS")!="")workers.GetProperty("Helpers",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).SetValue(null,(int)Setting("FC_HELPERS",0),null);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        if(s.Closed)task.Trace=x=>{if(x.StartsWith("COPIES")||x.StartsWith("SECTIONS"))Console.WriteLine(clock.Elapsed.TotalSeconds.ToString("0.0")+" s "+x);};
        AutoPlan.Result best=null;string first="";
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>(),null).Run(()=>clock.Elapsed.TotalSeconds>540,(m,x)=>{if(first==""&&x.Pick!=null)first=Took(clock);if(x.Complete)best=x;});
        string took=Took(clock);
        if(best==null||best.Pick==null){Console.WriteLine("PLAN none "+took+" s "+(best==null?"":(best.Problem??"").Replace('\n',' ')));return;}
        Directory.CreateDirectory(folder);foreach(var old in Directory.GetFiles(folder,"*.txt"))File.Delete(old);
        // versions before 0.4.7 never ask for the same sheet twice. The figures and the simulation are those of one sheet
        var repeat=typeof(AutoPlan.Result).GetField("Repeat",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        int times=repeat==null?1:(int)repeat.GetValue(best);
        if(times>1){rate/=times;part[1]=rate.ToString("0.###",CultureInfo.InvariantCulture);Console.WriteLine("PASTE "+times+" times "+part[1]+" per minute each");}
        var pages=best.Pick.Layouts.Pages;int n=0;
        foreach(var b in pages){
            string path=Path.Combine(folder,part[0]+"-"+part[1]+"-"+(++n).ToString("00")+".txt"),text=b.ToBase64String();
            File.WriteAllText(path,text);
            SaveRows(path,text,s.Zone??Latitude.Zones(Latitude.Stock)[0]);
        }
        // versions before 0.4.7 do not measure it
        var ringed=typeof(AutoPlan).Assembly.GetType("FactoryCompass.Layout").GetMethod("RingedYards",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        Console.WriteLine("SIZE "+string.Join(" ",pages.Select(b=>b.dragBoxSize_x+"x"+b.dragBoxSize_y).ToArray()));
        // ground that belts and machines close in: the share of the largest piece and of all of it, on the worst sheet
        if(ringed!=null){
            var yards=pages.Select(b=>((int[])ringed.Invoke(null,new object[]{b,7})).Select(x=>100.0*x/(b.dragBoxSize_x*b.dragBoxSize_y)).ToArray()).ToArray();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,"RINGED {0:0.0} {1:0.0}",yards.Max(x=>x[0]),yards.Max(x=>x[1])));
        }
        // how full every step runs, and what it makes with its spare machines
        if(Setting("FC_STEPS")=="1")foreach(var step in best.Equipment==null?new Need[0]:new SupplyChain(recipes,best.Equipment,i=>i,new Dictionary<int,int>{{id,1}},rate,task.Outside,new PlantBalance(),false).Steps.ToArray())
            Console.WriteLine("STEP "+step.Id+" recipe "+step.Recipe.Id+" rate "+step.Rate.ToString("0.#",CultureInfo.InvariantCulture)+" machines "+step.Machines.Count+" load "+step.Load.ToString("0.000",CultureInfo.InvariantCulture)+" on the sheet "+(best.Pick.Capacity.ContainsKey(step.Id)?best.Pick.Capacity[step.Id]/step.Capacity:0).ToString("0.000",CultureInfo.InvariantCulture)+" from "+string.Join("+",step.Recipe.In.Select(i=>i.ToString()).ToArray()));
        var made=new HashSet<int>(best.Pick.Units.Keys);made.Remove(id);
        var towers=pages.SelectMany(b=>b.buildings).Where(b=>b.itemId==GameIds.PLS||b.itemId==GameIds.ILS).ToArray();
        Console.WriteLine("TOWERS "+towers.Length+" slots with goods made here "+towers.Sum(t=>Enumerable.Range(0,t.itemId==GameIds.PLS?4:5).Count(k=>made.Contains(t.parameters[6*k])))+" copies "+(best.Pick.Modular?best.Pick.LogicalPages.Level.Count:1)+(best.Pick.Modular?" modular":" line")+" steps "+made.Count);
        Console.WriteLine("PLAN "+n+" sheets "+best.Pick.Area+" cells "+best.Pick.Parts+" parts "+best.Pick.Power.ToString("0.0",CultureInfo.InvariantCulture)+" MW "+took+" s first_s "+first+" total_s "+took);
    }
}
