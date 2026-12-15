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
        Console.WriteLine("PASS 13 early matrix pages, technology, throughput, inputs, clearance and cap rejection");
    }
}
