using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FactoryCompass;

// Changing a rate starts the next search before the last one has stopped, and
// the game may sign its own files meanwhile. Neither may disturb the other.
// The plan is shown before the ones it can be compared with are ready.
public static partial class ChainTests {
    sealed class ParallelOrder {
        internal string Name;
        internal int Id;
        internal double Rate;
    }
    static List<BlueprintData> PlanPages(Planner recipes,Stock basic,ParallelOrder order){
        var stock=basic.Fresh();
        stock.Weights=OptimizeWeights.Balanced;
        var model=new AutoPlan{Recipes=recipes,Product=order.Id,PerMinute=order.Rate,Stock=stock,Family=k=>k,
            Outside=new HashSet<int>(new[]{1120,1121,1208})};
        AutoPlan.Result result=null;
        new RecipeSearch(model,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,r)=>{if(r.Complete)result=r;});
        if(result==null||result.Pick==null)throw new Exception(order.Name+" has no plan");
        return result.Pick.Layouts.Pages;
    }
    static string PageText(IEnumerable<BlueprintData> pages){
        return string.Join("\n",pages.Select(p=>BlueprintCopy.Body(p)).ToArray());
    }
    static AutoPlan FrameMaterial(Planner recipes,Stock basic,OptimizeWeights weights){
        var stock=basic.Fresh();
        stock.Weights=weights;
        return new AutoPlan{Recipes=recipes,Product=1125,PerMinute=30,Stock=stock,Family=k=>k,
            Outside=new HashSet<int>(new[]{1120,1121,1208})};
    }
    static RecipeSearch Search(AutoPlan model,RecipeSearch.Cache pool){
        return new RecipeSearch(model,new Dictionary<int,LocalFeed>(),new HashSet<int>(),pool);
    }
    // Half of the processes for frame material need two pages and four towers.
    // The others fit one sheet, which is twice as large until it is folded.
    static void ShownFirst(Planner recipes,Stock basic){
        var pool=new RecipeSearch.Cache();
        AutoPlan.Result shown=null;
        int notices=0;
        string early=null;
        var search=Search(FrameMaterial(recipes,basic,OptimizeWeights.Balanced),pool);
        search.Prepared=()=>notices++;
        search.Run(()=>false,(m,r)=>{
            A(shown==null&&r.Complete&&r.Preparing&&r.Alternatives==null&&pool.Count==0&&notices==0,"plan shown first");
            shown=r;early=PageText(r.Pick.Layouts.Pages);
        });
        A(shown!=null&&notices==1&&!shown.Preparing&&pool.Count==1&&PageText(shown.Pick.Layouts.Pages)==early&&
            shown.Alternatives!=null&&shown.Alternatives.Count>1,"comparison follows without touching the plan");
        var q=shown.Pick;
        A(q.Single&&q.Docks==0&&q.Parts<=485&&q.Area<=1353,"one folded sheet replaces two pages with towers");
        foreach(var weights in OptimizeWeights.Presets.Concat(new[]{OptimizeWeights.Build})){
            AutoPlan.Result warm=null,alone=null;
            A(Search(FrameMaterial(recipes,basic,weights),pool).TryCached((m,r)=>warm=r)&&!warm.Preparing&&warm.Alternatives!=null,
                "other preferences switch at once");
            Search(FrameMaterial(recipes,basic,weights),null).Run(()=>false,(m,r)=>alone=r);
            A(PageText(warm.Pick.Layouts.Pages)==PageText(alone.Pick.Layouts.Pages),"switched plan equals its own search");
            if(weights==OptimizeWeights.Balanced)A(warm.Pick==q,"same plan from the cache");
            if(weights==OptimizeWeights.Economy)A(warm.Pick.Power<=24.96+1e-9,"power stays the priority");
        }
        // A new request ends the rest early. Saving or building the plan on
        // screen hands it out: it can still be compared, but is not cached.
        foreach(bool save in new[]{false,true}){
            var other=new RecipeSearch.Cache();
            AutoPlan.Result last=null;
            bool stop=false;
            search=Search(FrameMaterial(recipes,basic,OptimizeWeights.Balanced),other);
            search.Run(()=>stop,(m,r)=>{last=r;if(save)other.Detach(r.Pick);else stop=true;});
            A(last!=null&&AutoPlan.Verified(last.Pick)&&PageText(last.Pick.Layouts.Pages)==early&&!last.Preparing&&
                last.Problem==""&&other.Count==0,"plan left alone after "+(save?"saving":"a new request"));
            A(save?last.Alternatives!=null&&last.Alternatives.Count==shown.Alternatives.Count:last.Alternatives==null,
                "comparison after "+(save?"saving":"a new request"));
        }
        // A single slider at its end samples one more direction. Its plan can
        // be compared before the four presets behind it are ready.
        var single=new RecipeSearch.Cache();
        var area=new OptimizeWeights(1,0,0,0);
        AutoPlan.Result far=null,near=null;
        int waiting=-1;
        search=Search(FrameMaterial(recipes,basic,area),single);
        search.Prepared=()=>waiting=Search(FrameMaterial(recipes,basic,OptimizeWeights.Balanced),single).TryCached((m,r)=>{})?1:0;
        search.Run(()=>false,(m,r)=>{far=r;A(r.Preparing&&single.Count==0,"single slider shown first");});
        A(waiting==0&&!far.Preparing&&far.Alternatives!=null,"single slider compared first");
        A(Search(FrameMaterial(recipes,basic,area),single).TryCached((m,r)=>near=r)&&near.Pick==far.Pick,"single slider cached");
        A(Search(FrameMaterial(recipes,basic,OptimizeWeights.Balanced),single).TryCached((m,r)=>near=r)&&
            PageText(near.Pick.Layouts.Pages)==early,"presets follow a single slider");
        Console.WriteLine("Shown first: the plan stays as shown, "+shown.Alternatives.Count+" alternatives follow, five preferences match their own searches.");
    }
    public static void Parallel(string fixture,int rounds){
        Stock basic;
        var recipes=Vanilla(fixture,out basic);
        ShownFirst(recipes,basic);
        var orders=new[]{
            new ParallelOrder{Name="processors",Id=1303,Rate=90},
            new ParallelOrder{Name="frame material",Id=1125,Rate=30},
            new ParallelOrder{Name="structure matrix",Id=6003,Rate=10},
            new ParallelOrder{Name="Casimir crystals",Id=1126,Rate=6}
        };
        var alone=new string[orders.Length];
        int pages=0;
        for(int i=0;i<orders.Length;i++){
            // One after another first, then with helpers.
            int helpers=Workers.Helpers;
            Workers.Helpers=0;
            var plan=PlanPages(recipes,basic,orders[i]);
            Workers.Helpers=helpers;
            alone[i]=PageText(plan);
            A(PageText(PlanPages(recipes,basic,orders[i]))==alone[i],orders[i].Name+": helpers change the plan");
            foreach(var page in plan){
                pages++;
                string text=page.ToBase64String();
                A(BlueprintCopy.Body(page)==text.Split('"')[1],orders[i].Name+": page text differs from the game's");
                var copy=BlueprintCopy.Of(page);
                A(copy!=null&&copy!=page&&copy.ToBase64String()==text,orders[i].Name+": copy differs from the page");
                var read=new BlueprintData();
                A(read.FromBase64String(text)==BlueprintDataIOError.OK&&read.isValid==copy.isValid&&
                    read.buildings.Zip(copy.buildings,(a,b)=>
                        (a.inputObj==null?-1:a.inputObj.index)==(b.inputObj==null?-1:b.inputObj.index)&&
                        (a.outputObj==null?-1:a.outputObj.index)==(b.outputObj==null?-1:b.outputObj.index)).All(ok=>ok),
                    orders[i].Name+": copy has different connections");
            }
        }
        // The game's own signature, over and over, as when it saves metadata.
        var sample=Encoding.UTF8.GetBytes(alone[0]);
        string signature=MD5F.Compute(sample);
        bool end=false;
        int signed=0,spoiled=0;
        var game=new Thread(()=>{
            while(!Volatile.Read(ref end)){
                signed++;
                if(MD5F.Compute(sample)!=signature)spoiled++;
            }
        });
        game.Start();
        var problems=new List<string>();
        try{
            for(int round=0;round<rounds;round++){
                var workers=orders.Select((order,i)=>new Thread(()=>{
                    string problem=null;
                    try{
                        if(PageText(PlanPages(recipes,basic,order))!=alone[i])problem=order.Name+" came out differently beside other searches";
                    }catch(Exception e){problem=order.Name+": "+e.Message;}
                    if(problem!=null)lock(problems)problems.Add(problem);
                })).ToArray();
                foreach(var w in workers)w.Start();
                foreach(var w in workers)w.Join();
            }
        }finally{
            Volatile.Write(ref end,true);
            game.Join();
        }
        A(problems.Count==0,string.Join("; ",problems.Distinct().ToArray()));
        A(signed>0&&spoiled==0,spoiled+" of "+signed+" game signatures were spoiled by planning");
        Console.WriteLine("Parallel planning: "+pages+" pages copied exactly, "+rounds*orders.Length+
            " plans unchanged beside three others, "+signed+" game signatures intact.");
    }
}
