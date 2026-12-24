using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;

public static partial class ChainTests {
    static Stock EarlyMatrixStock(Stock source,int limit,int height){
        var s=source.Fresh();
        s.Limit=limit;s.LabDepth=height;s.InGame=true;
        s.Bag=i=>1000;
        s.Unlocked=i=>i<2000||i==6001||new[]{2001,2011,2101,2201,2302,2303,2901}.Contains(i);
        return s;
    }
    static AutoPlan.Result SearchBlue(Planner p,Stock s,int rate,int copper){
        var task=new AutoPlan{Recipes=p,Product=6001,PerMinute=rate,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(copper==1104?new[]{1104}:new int[0])};
        AutoPlan.Result result=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete)result=r;});
        A(result!=null,"matrix search returned no result");
        return result;
    }
    static void Blue(Planner p,Stock source,int goal,int limit,int height,int copper,string folder,bool rotate=false){
        var s=EarlyMatrixStock(source,limit,height);
        if(rotate){s.SiteWidth=17;s.SiteHeight=12;s.Narrow=true;s.Reverse=true;}
        var r=SearchBlue(p,s,goal,copper);
        string name=String.Format("blue-{0}-{1}-{2}-{3}",goal,limit,height,copper)+(rotate?"-turn":"");
        var q=r.Pick;
        A(q!=null,name+" "+r.Problem);
        A(q.Single&&!q.Modular&&q.Layouts.Pages.Count==1&&q.Parts<=limit,name+" avoid page split");
        A(AutoPlan.Verified(q)&&q.Trial.Rate[6001]+1e-7>=goal,name+" measured production");
        A(q.NetInlets.Count==2&&q.NetInlets[1001]==2*goal&&q.NetInlets[copper]==goal,name+" preserved inputs");
        var bp=RoundTrip(q.Layouts.Pages.Single());
        A(ChainSheets.FitsPage(bp,s),name+" cap/site");
        Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,q);
        var labs=bp.buildings.Where(b=>b.recipeId==9).ToArray();
        int count=(goal+19)/20;
        A(labs.Length==count&&labs.All(b=>b.itemId==2901&&b.localOffset_z<height*3),name+" allowed lab stack");
        int bases=labs.Count(b=>b.inputObj==null);
        A(bases==(count+height-1)/height,name+" fully packed bases");
        A(bp.buildings.Count(b=>b.recipeId==1)==(goal+59)/60&&bp.buildings.Count(b=>b.recipeId==2)==(goal+39)/40,
            name+" iron and magnets");
        A(bp.buildings.All(b=>s.Unlocked(b.itemId)),name+" no advanced equipment");
        if(goal<=60){
            var transfers=bp.buildings.Where(b=>b.itemId==2011&&b.inputObj!=null&&b.outputObj!=null&&
                b.inputObj.itemId==2302&&b.outputObj.itemId==2303).ToList();
            A(transfers.All(b=>ArmTransport.Span(b)>=2),name+" native direct sorter clearance");
            A(transfers.Where(b=>b.inputObj.recipeId==1).Sum(b=>ArmTransport.Rate(s,b))>goal,
                name+" iron sorter headroom");
        }
        if(folder!=""){
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,name+".txt"),bp.ToBase64String());
        }
        Console.WriteLine(name+" pages=1 "+bp.dragBoxSize_x+"x"+bp.dragBoxSize_y+" parts="+q.Parts+
            " labs="+labs.Length+" bases="+bases+" rate="+q.Trial.Rate[6001].ToString("0.###"));
    }
    // Two furnaces of each metal and one lab column used to miss the
    // 150-piece cut even though every lane fits at the selected grades.
    static void BlueColumn(Planner p,Stock source,int goal,int assembler,int furnace,int lab,int height,int belt,int arm,string folder,int columns=1){
        var s=EarlyMatrixStock(source,150,height);
        var early=s.Unlocked;
        s.Unlocked=i=>early(i)||i==assembler||i==furnace||i==lab||
            Stock.Belts.Take(belt).Contains(i)||Stock.Arms.Take(arm).Contains(i);
        s.BeltTier=belt;s.ArmTier=arm;
        s.MachineIds=new Dictionary<int,int>{{1202,assembler},{1301,assembler},{6001,lab}};
        var task=new AutoPlan{Recipes=p,Product=6001,PerMinute=goal,Stock=s,Family=i=>i,Outside=new HashSet<int>()};
        AutoPlan owner=null;AutoPlan.Result result=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete){owner=m;result=r;}});
        string key=columns==1?"blue-column-"+goal+"-"+lab:"blue-start-"+goal;
        A(result!=null&&result.Pick!=null,key+" "+(result==null?"no result":result.Problem));
        var q=result.Pick;
        A(AutoPlan.Verified(q)&&q.Single&&q.Docks==0&&q.Parts<=150,key+" verified single page");
        var bp=RoundTrip(q.Layouts.Pages.Single());
        Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,q);
        A(Layout.PasteClearance(bp)&&ChainSheets.FitsPage(bp,s),key+" placement");
        var labs=bp.buildings.Where(b=>b.recipeId==9).ToArray();
        A(labs.Count(b=>b.inputObj==null)==columns&&labs.All(b=>b.itemId==lab&&b.localOffset_z<height*3),key+" lab stack");
        A(bp.buildings.Count(b=>b.itemId==assembler)==2*columns&&bp.buildings.All(b=>s.Unlocked(b.itemId)),key+" machines");
        if(columns>1){
            var marks=bp.buildings.Where(b=>Stock.IsBelt(b.itemId)&&b.parameters.Length>=2).ToArray();
            A(q.Discharge.Count==columns&&marks.Count(b=>b.parameters[0]==6001)==columns,key+" split outlets");
            foreach(int ore in new[]{1001,1002})
                A(marks.Count(b=>b.parameters[0]==ore&&b.parameters[1]==q.NetInlets[ore]/columns)==columns,key+" split feeds");
        }
        A(q.NetInlets.Count==2&&q.NetInlets[1001]==2*goal&&q.NetInlets[1002]==goal,key+" exact ore");
        var flow=q.ForecastSupply(owner.Chain,result.Equipment,q.NetInlets,()=>false,3600,false,1800);
        A(AutoPlan.Safe(flow)&&flow.Rate[6001]>=goal*FactoryCompass.FlowResult.Target,key+" finite feed");
        if(folder!="")File.WriteAllText(Path.Combine(folder,key+".txt"),bp.ToBase64String());
        Console.WriteLine(key+" parts="+q.Parts+" labs="+labs.Length+" net="+flow.Rate[6001].ToString("0.###"));
    }

    public static void StarterMatrixChecks(string fixture,string folder){
        Stock s;var p=Vanilla(fixture,out s);
        foreach(int cu in new[]{1104,1002})
            foreach(int rate in new[]{30,45,60,90})
                Blue(p,s,rate,150,3,cu,folder);
        Blue(p,s,45,150,2,1104,folder);
        Blue(p,s,45,150,2,1002,folder);
        Blue(p,s,45,150,1,1104,folder);
        Blue(p,s,45,60,3,1104,folder);
        Blue(p,s,45,150,3,1104,folder,true);
        var tiny=EarlyMatrixStock(s,10,3);
        A(SearchBlue(p,tiny,45,1104).Pick==null,"must not bypass the piece cap");
        var flat=EarlyMatrixStock(s,150,1);flat.SiteHeight=3;flat.SiteWidth=3;
        A(SearchBlue(p,flat,45,1104).Pick==null,"must not bypass the site cap");
        BlueColumn(p,s,100,2304,2302,2901,6,1,2,folder);
        BlueColumn(p,s,120,2304,2302,2901,6,1,2,folder);
        BlueColumn(p,s,180,2305,2315,2901,9,1,2,folder);
        BlueColumn(p,s,180,2305,2315,2902,3,1,2,folder);
        BlueColumn(p,s,360,2318,2319,2902,6,2,3,folder);
        BlueColumn(p,s,100,2303,2302,2901,3,1,1,folder,2);
        BlueColumn(p,s,120,2303,2302,2901,3,1,1,folder,2);
        Console.WriteLine("PASS 13 early matrix pages, 5 high-rate columns, 2 paired banks, technology, throughput, inputs, clearance and cap rejection");
    }
}
