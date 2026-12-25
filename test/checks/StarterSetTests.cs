using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FactoryCompass;

// The recommended first goals. They follow the technology of the save, and each
// can be built with it: one sheet, no more parts than a blueprint may have.
public static partial class ChainTests {
    static readonly int[] TechStage={1,3,4,5,6,7};
    static string SetText(StarterSet set){
        return (set.Now?"*":"")+set.Name+" "+string.Join(" ",set.Goals.Select(g=>(g.Open?"":"-")+(g.Item>0?g.Item+"@"+g.Rate:
            string.Join("+",g.Shelves.Select(i=>i.ToString()).ToArray()))).ToArray())+" / "+string.Join(" ",set.Taken.Select(g=>g.Item.ToString()).ToArray());
    }
    static List<StarterSet> SetsAt(int level){
        return StarterSet.For(TechStage[level],TechParts[level],i=>TechItem(level,i),i=>TechItem(level,i));
    }
    static void SetRules(){
        const string first="2001+2011+2303",full="2001+2011+2101+2201+2203+2303+2302",tower="2003+2013+2304+2103",both=tower+"+2104";
        string locked="中期 -6003@60 -6004@60 -"+both+" / 6003 6004",end="后期 -6006@1000 -1503@60 / 6006 1503",
            start="开局 6001@60 6002@60 "+full+" / 6001 6002 0";
        var want=new[]{
            "*开局 6001@60 -6002@60 "+first+" / 6001 0|"+locked+"|"+end,
            "*"+start+"|"+locked+"|"+end,
            start+"|*中期 6003@60 -6004@60 "+tower+" / 6003 0|"+end,
            start+"|*中期 6003@60 6004@60 "+both+" / 6003 6004 0|"+end,
            start+"|中期 6003@60 6004@60 "+both+" / 6003 6004 0|*后期 6005@60 -6006@1000 1503@60 / 6005 1503",
            start+"|中期 6003@60 6004@60 "+both+" / 6003 6004 0|*后期 6006@1000 1503@60 / 6006 1503"};
        for(int i=0;i<want.Length;i++){
            string got=string.Join("|",SetsAt(i).Select(s=>SetText(s)).ToArray());
            A(got==want[i],"level "+i+": "+got+" instead of "+want[i]);
        }
        // The main menu knows no save. Nothing is locked there.
        var menu=StarterSet.For(1,int.MaxValue,i=>true,i=>true);
        A(menu.All(s=>s.Open&&s.Goals.All(g=>g.Open))&&menu[0].Now&&menu[0].Goals.Last().Shelves.Length==7,"main menu");
    }
    static void SetLine(Planner recipes,Stock s,int level,int item,double rate){
        var task=new AutoPlan{Recipes=recipes,Product=item,PerMinute=rate,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(new[]{1120,1121,1208})};
        AutoPlan.Result best=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,x)=>{if(x.Complete)best=x;});
        A(best!=null&&best.Pick!=null,"level "+level+" cannot plan "+item);
        var q=best.Pick;
        A(q.Layouts.Pages.Count==1&&q.Parts<=s.Limit,"level "+level+", "+item+" takes "+q.Layouts.Pages.Count+" sheets and "+q.Parts+" parts");
        A(AutoPlan.Verified(q)&&PlantBalance.At(q.Trial.Rate,item)>=rate*FactoryCompass.FlowResult.Target,"level "+level+", "+item+" misses its rate");
        foreach(var b in q.Layouts.Pages[0].buildings)A(s.Unlocked(b.itemId),"level "+level+", "+item+" uses "+b.itemId);
        Console.WriteLine("level "+level+"  "+item+" at "+rate.ToString(CultureInfo.InvariantCulture)+": "+q.Parts+" of "+s.Limit+" parts");
    }
    static void SetShop(Planner recipes,Stock basic,int level,int[] shelves,bool ores){
        var s=TechStock(basic,level);
        s.Limits=shelves.ToDictionary(i=>i,s.Stack);s.Prep=new Dictionary<int,Request>();
        foreach(int r in new[]{1,2,3,4,5,6,50}){
            var f=recipes.Recipes.Values.SelectMany(x=>x).First(x=>x.Id==r);
            s.Prep[r]=new Request(f.Out[0],r,f.Type,f.In,f.Qty);
        }
        s.IntegratedMall=s.Factory=s.Single=true;s.Mode=1;
        ShopPlan plan=null;
        foreach(double speed in new[]{1.0,.5,.25})try{
            plan=new ShopPlanner(recipes,s,i=>i,Basket(shelves),speed,new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).ChooseBus(()=>false);
            if(plan.Layout.Parts<=s.Limit)break;
        }catch(ShopPlanner.PageLimit){}
        A(plan!=null,"level "+level+" cannot plan its shop");
        plan=ShopPlanner.Refit(plan,()=>false);
        var q=plan.Layout;var run=plan.Service??q.Forecast(plan.Chain,plan.Stock,()=>false);
        A(q.Layouts.Pages.Count==1&&q.Parts<=s.Limit,"level "+level+", the shop takes "+q.Layouts.Pages.Count+" sheets and "+q.Parts+" parts");
        A(run!=null&&run.First.Count==shelves.Length&&run.Fulfilment>=.999999,"level "+level+", the shop leaves a shelf empty");
        if(ores)A(q.NetInlets.Keys.All(i=>i<=GameIds.LastRawResource),"level "+level+", the shop needs "+string.Join(" ",q.NetInlets.Keys.Select(i=>i.ToString()).ToArray()));
        Console.WriteLine("level "+level+"  shop of "+shelves.Length+": "+q.Parts+" of "+s.Limit+" parts, all in stock after "+run.First.Values.Max()+" s");
    }
    public static void StarterSetChecks(string fixture,int[] levels){
        SetRules();
        Stock basic;var recipes=Vanilla(fixture,out basic);
        foreach(int level in levels){
            var now=SetsAt(level).Single(s=>s.Now);
            // What an earlier level had already is planned there. The two orders of
            // the last phase are simulated with the other large ones.
            foreach(var goal in now.Taken){
                if(goal.Item==0)SetShop(recipes,basic,level,goal.Shelves,level<2);
                else if(level==0||!TechItem(level-1,goal.Item)&&goal.Item!=1503&&goal.Rate<1000)SetLine(recipes,TechStock(basic,level),level,goal.Item,goal.Rate);
            }
        }
        Console.WriteLine("Starter sets OK");
    }
}
