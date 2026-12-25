using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FactoryCompass;

// Rows with shared aisles whose ingredients are sprayed. Every lane that
// brings an ingredient passes one coater before its first sorter, and one belt
// above the lanes serves all coaters.
public static partial class ChainTests {
    static int coatChecks,coatForms;
    static void Coat(bool ok,string what){coatChecks++;A(ok,what);}
    static string CoatNumber(double v){return v.ToString("0.#",CultureInfo.InvariantCulture);}

    static void CoatedForm(ChainSheets q,Need stage,Stock s,string what){
        var page=q.Layouts.Pages.Single();
        var ground=new Dictionary<long,BlueprintBuilding>();var raised=new Dictionary<long,BlueprintBuilding>();
        Func<double,double,long> cell=(x,y)=>(long)Math.Round(x)*100000+(long)Math.Round(y);
        foreach(var b in page.buildings)if(Stock.IsBelt(b.itemId)){
            if(Math.Abs(b.localOffset_x-Math.Round(b.localOffset_x))>.01||Math.Abs(b.localOffset_y-Math.Round(b.localOffset_y))>.01)continue;
            if(b.localOffset_z<.01f)ground[cell(b.localOffset_x,b.localOffset_y)]=b;
            else if(Math.Abs(b.localOffset_z-1)<.01f)raised[cell(b.localOffset_x,b.localOffset_y)]=b;
        }
        var formula=stage.Recipe;
        var flow=new SheetFlow(page,r=>formula.Out,r=>formula.In);
        var coaters=page.buildings.Where(b=>b.itemId==GameIds.SprayCoater).ToArray();
        int drug=GameIds.Proliferator(s.Grade);
        var covered=new HashSet<BlueprintBuilding>();
        var seen=new HashSet<int>();
        foreach(var c in coaters){
            // The bottles themselves are sprayed in front of the drug belt.
            BlueprintBuilding belt;
            Coat(ground.TryGetValue(cell(c.localOffset_x,c.localOffset_y),out belt),what+" coater without a belt");
            int item=flow.At(belt.index).Single();
            if(item==drug){Coat(s.SelfSpray,what+" coats bottles");continue;}
            Coat(formula.In.Contains(item),what+" coats "+item);
            seen.Add(item);
            // The game wants the belt straight to both sides of the coater.
            bool turned=((int)Math.Round(c.yaw/90)&1)==0;
            for(int i=-1;i<=1;i++){
                BlueprintBuilding near;
                Coat(ground.TryGetValue(cell(c.localOffset_x+(turned?0:i),c.localOffset_y+(turned?i:0)),out near)&&
                    flow.At(near.index).Contains(item),what+" belt bends at the coater of "+item);
            }
            // Its proliferator arrives a cell behind it, one level up.
            double way=c.yaw*Math.PI/180;
            BlueprintBuilding above;
            Coat(raised.TryGetValue(cell(c.localOffset_x-Math.Sin(way),c.localOffset_y-Math.Cos(way)),out above)&&
                flow.At(above.index).Single()==drug,what+" no proliferator for "+item);
            for(var b=belt;b!=null&&Stock.IsBelt(b.itemId)&&covered.Add(b);b=b.outputObj){}
        }
        Coat(seen.SetEquals(formula.In),what+" leaves goods without a coater");
        foreach(var arm in page.buildings.Where(b=>Stock.IsArm(b.itemId)&&b.outputObj!=null&&b.outputObj.recipeId>0&&Stock.IsBelt(b.inputObj.itemId)))
            Coat(covered.Contains(arm.inputObj),what+" sorter takes goods in front of the coater");
        double doses=stage.Rate/(stage.Gain*formula.Amount(stage.Id))*formula.Qty.Sum();
        Coat(Math.Abs(q.Bottles-doses/s.NetDoses)<1e-6,what+" bottles "+q.Bottles+" instead of "+doses/s.NetDoses);
        Coat(q.Coaters==coaters.Length-(s.SelfSpray?1:0)||q.Coaters==coaters.Length,what+" counts "+q.Coaters+" of "+coaters.Length+" coaters");
        coatForms++;
    }

    static void CoatedStep(Planner recipes,Stock basic,int item,double rate,int zone,int spray,bool bottles){
        var s=basic.Fresh();
        s.LabDepth=15;s.StationStack=s.StackInput=s.StackOutput=4;s.LegacyStack=6;s.AutoStationStack=true;s.Limit=LayoutLimits.PageParts;
        s.Facilities=new FacilityProfile(78.4,200,warpDrive:true);
        s.Dock=1;s.ShortDock=true;s.Feed=0;s.BeltTier=3;s.ArmTier=4;
        if(zone>0){s.Zone=Latitude.Zones(200)[zone];s.SiteHeight=s.Zone.Rows;}
        s.Spray=recipes.Spray=spray;s.SelfSpray=bottles;
        var f=recipes.Ranked(item).First();
        s.RecipeIds=new Dictionary<int,int>{{item,f.Id}};s.Rates=new Dictionary<int,double>{{item,rate}};
        var plan=new SupplyChain(recipes,s,i=>i,new Dictionary<int,int>{{item,1}},rate,new HashSet<int>(f.In),new PlantBalance(),false);
        var stage=plan.Steps.Single();
        string what=item+" at "+CoatNumber(rate)+", zone "+zone+", spray "+spray+(bottles?" with bottles":"");
        Coat(s.Applies(stage.Recipe),what+" is not sprayed");
        // Every shape that can be drawn, not only the smallest.
        int drawn=0;
        foreach(var form in new Layout(s.Fresh()).DenseForms(plan)){
            if(drawn==4)break;
            ChainSheets q;
            try{q=ChainSheets.DenseBuild(plan,s,form);}
            catch(InvalidOperationException){continue;}
            catch(System.IO.InvalidDataException){continue;}
            drawn++;
            CoatedForm(q,stage,s,what+", rows "+form.Rows+" split "+form.Split+" sides "+form.Sides);
        }
        Coat(drawn>0,what+" has no shape");
        int candidates=0,trials=0;
        var best=ChainSheets.DensePick(plan,s,()=>false,ref candidates,ref trials);
        Coat(best!=null&&AutoPlan.Verified(best)&&PlantBalance.At(best.Trial.Rate,item)>=rate*FactoryCompass.FlowResult.Target,what+" misses its rate");
        Coat(LatitudeFit.Fits(best.Layouts.Pages[0],Latitude.Zones(200)[zone]),what+" does not fit its latitude");
        Console.WriteLine(what+": "+stage.Machines.Count+" machines, "+best.Coaters+" coaters, "+best.Area+" cells, "+best.Parts+" parts, "+drawn+" shapes");
    }

    public static void CoatedRowsChecks(string fixture){
        Stock basic;var recipes=Vanilla(fixture,out basic);
        // Item and rate, two to six ingredients, one of every kind of machine.
        var steps=new[]{
            new KeyValuePair<int,double>(1301,3600),new KeyValuePair<int,double>(1205,900),
            new KeyValuePair<int,double>(1106,3000),new KeyValuePair<int,double>(6003,1000),new KeyValuePair<int,double>(6006,400),
            new KeyValuePair<int,double>(1117,900),new KeyValuePair<int,double>(1114,900),new KeyValuePair<int,double>(1127,300)};
        // Rows of colliders are often left without room for power off the
        // equator, sprayed or not. Two rows of chemical plants or six
        // ingredients need more than the 15 rows of the highest zone. The
        // planner has other rows for them there.
        foreach(var step in steps)for(int zone=0;zone<(step.Key==1127?1:step.Key==6006||step.Key==1117?3:4);zone++){
            CoatedStep(recipes,basic,step.Key,step.Value,zone,1,false);
            if(zone==0){
                CoatedStep(recipes,basic,step.Key,step.Value,zone,2,false);
                CoatedStep(recipes,basic,step.Key,step.Value,zone,1,true);
            }
        }
        Console.WriteLine("Coated rows: "+coatForms+" shapes, "+coatChecks+" checks passed.");
    }
}
