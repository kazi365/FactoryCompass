using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static bool Lab(BlueprintBuilding b){
        return b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab;
    }

    static ChainSheets ScaleCase(Planner p,Stock s,int product,int rate,string name,string folder,bool full=false,bool search=false){
        var task=new AutoPlan{Recipes=p,Product=product,PerMinute=rate,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(full?new[]{1120,1121,1208}:p.Get(product).In)};
        AutoPlan.Result result=null;
        if(search)new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete)result=r;});
        else task.Run(()=>false,r=>{if(r.Complete)result=r;});
        A(result!=null&&result.Pick!=null,name+" "+(result==null?"no result":result.Problem));
        var q=result.Pick;
        A(AutoPlan.Safe(q.Trial)&&q.Trial.Rate[product]>=rate-1e-6&&q.TransportBound>=.999999,name+" throughput");
        int pageNumber=0;
        foreach(var bp in q.Layouts.Pages){
            var copy=RoundTrip(bp);
            A(ChainSheets.FitsPage(copy,s),name+" page limit");
            Layout.ValidatePowerClearance(copy);
            GridCheck(copy);
            if(q.BeltCopies)A(copy.icon0==product&&!copy.buildings.Any(b=>Layout.Tower(b.itemId)),"independent belt page");
            if(q.Modular&&!q.BeltCopies)ChainSheets.ValidateModule(copy);
            else TransportGraph(copy,q);
            foreach(var b in copy.buildings.Where(Lab)){
                A(b.localOffset_z<=3*(Math.Min(15,s.LabDepth)-1),name+" technology");
                if(b.localOffset_z==0)continue;
                var lower=b.inputObj;
                A(lower.itemId==b.itemId&&lower.recipeId==b.recipeId&&b.inputFromSlot==15&&b.inputToSlot==14&&
                  lower.localOffset_x==b.localOffset_x&&lower.localOffset_y==b.localOffset_y&&
                  lower.localOffset_z+3==b.localOffset_z,name+" vertical link");
            }
            pageNumber++;
            if(folder!="")File.WriteAllText(Path.Combine(folder,name+"-"+pageNumber.ToString("000")+".txt"),copy.ToBase64String());
        }
        var labs=q.Layouts.Pages.SelectMany(bp=>bp.buildings).Where(Lab).ToArray();
        A(labs.Length==q.Units.Values.SelectMany(x=>x).Count(job=>job.Kind==2),name+" installed count");
        Console.WriteLine("PASS {0} pages={1} parts={2} labs={3} bases={4} levels={5} rate={6:F4} fatal={7} side={8} backpressure={9}",
            name,pageNumber,q.Parts,labs.Length,labs.Count(b=>b.localOffset_z==0),labs.Length==0?0:1+labs.Max(b=>b.localOffset_z)/3,
            q.Trial.Rate[product],q.Trial.FatalBlocked,q.Trial.SteadySideBlocked,q.Trial.Backpressure);
        return q;
    }

    static void ExpectBases(ChainSheets q,int count,int bases){
        var labs=q.Layouts.Pages.Single().buildings.Where(Lab).ToArray();
        A(labs.Length==count&&labs.Count(b=>b.localOffset_z==0)==bases,"incorrect lab or footprint count");
    }

    public static void ScaleChecks(string file,string folder){
        if(folder!="")Directory.CreateDirectory(folder);
        Stock basic;var p=Vanilla(file,out basic);
        var s=basic.Fresh();
        s.Tier=1;s.BeltTier=s.ArmTier=3;s.LabDepth=15;
        s.Unlocked=id=>id!=GameIds.PLS&&id!=GameIds.ILS&&basic.Unlocked(id);
        int[] rates={600,480,480,480,2005,180},counts={30,48,64,80,401,45};
        for(int i=0;i<6;i++){
            var q=ScaleCase(p,s,6001+i,rates[i],"matrix-"+(6001+i)+"-"+rates[i],folder,false,i==0);
            ExpectBases(q,counts[i],(counts[i]+14)/15);
            if(i==0){
                var bad=RoundTrip(q.Layouts.Pages.Single());
                bad.buildings.First(b=>Lab(b)&&b.localOffset_z>0).inputFromSlot=0;
                bool rejected=false;
                try{Layout.Validate(bad);}catch(InvalidDataException){rejected=true;}
                A(rejected,"bad vertical slot accepted");
            }
        }
        ExpectBases(ScaleCase(p,s,6005,3000,"green-600-labs",folder),600,40);
        ExpectBases(ScaleCase(p,s,6001,620,"blue-partial",folder),31,3);
        s.LabDepth=1;ExpectBases(ScaleCase(p,s,6001,600,"blue-flat",folder),30,30);
        s.LabDepth=3;ExpectBases(ScaleCase(p,s,6001,600,"blue-tech3",folder),30,10);
        s.LabDepth=15;s.ArmTier=1;
        ExpectBases(ScaleCase(p,s,6001,600,"blue-slow",folder),30,8);
        s.ArmTier=3;s.Tier=2;
        ExpectBases(ScaleCase(p,s,6001,600,"blue-evolution",folder),10,2);
        s.Tier=1;
        foreach(int limit in new[]{300,900}){
            s.Limit=limit;
            var split=ScaleCase(p,s,6005,2005,"green-limit"+limit,folder);
            A((limit==300?split.BeltCopies:split.Single)&&split.Docks==0&&split.LargestPage<=limit,"locked station fallback");
            foreach(var input in split.NetInlets){
                Eq(input.Value,split.Layouts.Strips.Sum(row=>row.InputRates[input.Key]));
                Eq(1002.5,input.Value);
            }
        }
        var motors=ScaleCase(p,s,1203,4200,"motors-4200",folder,true);
        A(motors.BeltCopies&&motors.Units.Sum(u=>u.Value.Count)>400&&motors.LargestPage<=900,
            "independent complete production chains");
        A(motors.NetInlets.Keys.All(id=>id==1001||id==1002),"no missing intermediates");
        s.Limit=300;s.LabDepth=3;
        var blue=ScaleCase(p,s,6001,7200,"blue-7200",folder,true);
        A(blue.BeltCopies&&blue.LargestPage<=300&&blue.Units.Values.Sum(x=>x.Count)>400,"large locked-tech plan");
        s.Limit=10;
        var impossible=new AutoPlan{Recipes=p,Product=6001,PerMinute=600,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(p.Get(6001).In)};
        AutoPlan.Result failed=null;
        impossible.Run(()=>false,r=>{if(r.Complete)failed=r;});
        A(failed!=null&&failed.Pick==null&&!String.IsNullOrEmpty(failed.Problem),"impossible page cap");
        s.Limit=0;s.LabDepth=15;
        s.Tier=0;s.InGame=true;s.Bag=id=>id==GameIds.SelfEvolutionLab?1:10000;
        var mixed=ScaleCase(p,s,6001,660,"blue-mixed",folder);
        ExpectBases(mixed,31,3);
        A(mixed.BillCount(GameIds.SelfEvolutionLab)==1,"mixed inventory");
        s=basic.Fresh();s.LabDepth=15;s.Tier=1;s.BeltTier=s.ArmTier=3;s.Limit=300;
        var big=ScaleCase(p,s,6006,900,"white-900",folder,true);
        var modules=big.ModulesBeforePlacement??big;
        A(big.Modular&&modules.Level.Count>400&&big.LargestPage<=300,"large tower plan");
        A(big.Level.Count<=modules.Level.Count && big.Parts<=modules.Parts &&
          big.Level.Count==big.Layouts.Pages.Count,"large physical page count");
        var spec=new PlanSpec{Factory=true,Choice=big.Key,Orders=Basket(6006)};
        A(PlanSpec.Parse(spec.Encode()).Choice==big.Key,"large plan round trip");
        spec.Choice="SB"+new string('7',LayoutLimits.Pages);
        A(PlanSpec.Parse(spec.Encode()).Choice==spec.Choice,"maximal plan round trip");
        spec.Choice+="7";
        bool refused=false;
        try{PlanSpec.Parse(spec.Encode());}catch(InvalidDataException){refused=true;}
        A(refused,"oversized saved plan accepted");
    }
}
