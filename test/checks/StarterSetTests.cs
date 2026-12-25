using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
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
        return StarterSet.For(TechStage[level],TechParts[level],i=>TechItem(level,i)?new int[0]:new[]{1});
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
        var menu=StarterSet.For(1,int.MaxValue,i=>new int[0]);
        A(menu.All(s=>s.Open&&s.Goals.All(g=>g.Open))&&menu[0].Now&&menu[0].Goals.Last().Shelves.Length==7,"main menu");
    }
    // The way to the first sheet, as the game's technology table has it (Techs,
    // 0.10.35.0): technology, those before it, what it brings.
    static readonly int[][][] FirstTechs={
        new[]{new[]{1001},new int[0],new[]{2201,2203,2301}},
        new[]{new[]{1002},new[]{1001},new[]{6001,2901}},
        new[]{new[]{1201},new[]{1001},new[]{2303}},
        new[]{new[]{1401},new[]{1001},new[]{2302}},
        new[]{new[]{1601},new[]{1001},new[]{2001,2011,2101}},
        new[]{new[]{2101},new int[0],new int[0]},
        new[]{new[]{2701},new[]{2101},new int[0]}};
    static List<StarterSet> SetsWith(Planner recipes,params int[] done){
        return StarterSet.For(1,done.Contains(2701)?150:0,NeedsWith(recipes,done).For);
    }
    static StarterNeeds NeedsWith(Planner recipes,params int[] done){
        Func<int,int> brings=i=>FirstTechs.Where(t=>t[2].Contains(i)).Select(t=>t[0][0]).FirstOrDefault();
        // Whatever comes later stands behind one technology of its own.
        Func<int,int> tech=i=>brings(i)>0?brings(i):i>=2001&&i<3000||i>=6002&&i<=6006||i==1503?9000+i:0;
        var needs=new StarterNeeds{Recipes=i=>recipes.Ranked(i),Kind=i=>i,Tech=done.Contains,Item=i=>tech(i)==0||done.Contains(tech(i)),
            ItemTech=tech,RecipeTech=r=>tech(recipes.Recipes.Values.SelectMany(x=>x).First(f=>f.Id==r).Out[0]),
            Before=t=>FirstTechs.Where(x=>x[0][0]==t).SelectMany(x=>x[1]),Blueprints=done.Contains(2701)?0:2701};
        needs.Recipe=r=>{int t=needs.RecipeTech(r);return t==0||done.Contains(t);};
        return needs;
    }
    static string Ids(IEnumerable<int> ids){return string.Join(" ",ids.Select(i=>i.ToString()).ToArray());}
    // Round 91e7dec in the game: with 1001 and 1002 alone the panel offered the
    // blue line, which nobody can lay without belts, machines and blueprints.
    static void FirstSteps(Planner recipes){
        int[] basics={1001,1201,1401,1601,2101,2701};
        var set=SetsWith(recipes)[0];
        A(set.Now&&!set.Open&&Ids(set.Needs)==Ids(basics),"new save waits for "+Ids(set.Needs));
        set=SetsWith(recipes,1001,1002)[0];
        A(!set.Open&&Ids(set.Needs)=="1201 1401 1601 2101 2701"&&!set.Goals[0].Open,"blue matrix alone opens the set: "+Ids(set.Needs));
        // Any order of the rest, and one left out each time.
        foreach(int left in basics.Where(t=>t!=1001&&t!=2101)){
            var some=SetsWith(recipes,basics.Concat(new[]{1002}).Where(t=>t!=left).ToArray())[0];
            A(!some.Open&&Ids(some.Needs)==left.ToString(),"without "+left+": "+Ids(some.Needs));
        }
        set=SetsWith(recipes,basics)[0];
        A(set.Open&&!set.Goals[0].Open&&Ids(set.Goals[0].Needs)=="1002"&&set.Goals[2].Open,"the shop comes before the first matrix");
        A(Ids(set.Taken.SelectMany(g=>g.Item>0?new[]{g.Item}:g.Shelves))=="2001 2011 2303","only the shop is taken");
        set=SetsWith(recipes,basics.Concat(new[]{1002}).ToArray())[0];
        A(set.Open&&set.Goals[0].Open&&!set.Goals[1].Open,"blue and the shop");
        // The page without a drawing names equipment only. Neither blueprints nor
        // the parts that can come from outside keep the last step from being drawn.
        A(Ids(NeedsWith(recipes,1001,1002).Line(6001))=="1601","blue matrix without belts");
        A(Ids(NeedsWith(recipes,1001,1601).Line(1301))=="1201","circuit without assemblers");
        A(Ids(NeedsWith(recipes,1001).Line(0))=="1601"&&NeedsWith(recipes,1001,1601).Line(0).Length==0,"belts and sorters");
        A(NeedsWith(recipes,1001,1201,1601).Line(1301).Length==0,"nothing left to research");
        Console.WriteLine("The way to the first sheet OK");
    }
    // One row of the game's technology table: what comes before it, the recipes
    // and the blueprint limit it brings, and the dearest matrix it costs.
    sealed class TechRow {
        internal readonly int Id,Limit,Matrix;
        internal readonly int[] Before,Brings;
        internal TechRow(string line){
            var part=line.Split('|');
            Func<string,int[]> list=s=>s.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            Id=int.Parse(part[0]);Before=list(part[1]);Brings=list(part[2]);Limit=int.Parse(part[3]);
            Matrix=list(part[4]).Where(i=>i>=GameIds.BlueMatrix&&i<=GameIds.WhiteMatrix).DefaultIfEmpty(0).Max();
        }
    }
    // A save that researches one technology after the other. The stage is the
    // plugin's own rule, asked of the game's own record of the research.
    sealed class ResearchLog {
        readonly Dictionary<int,TechRow> table;
        readonly Planner recipes;
        readonly GameHistoryData history=(GameHistoryData)FormatterServices.GetUninitializedObject(typeof(GameHistoryData));
        int limit;
        internal ResearchLog(Planner recipes,Dictionary<int,TechRow> table,IEnumerable<int> done){
            this.recipes=recipes;this.table=table;
            history.recipeUnlocked=new HashSet<int>();history.featureKeys=new HashSet<int>();
            history.techStates=new Dictionary<int,TechState>();
            foreach(int id in done)Add(id);
        }
        internal bool Has(int id){return history.TechUnlocked(id);}
        internal void Add(int id){
            history.techStates[id]=new TechState(true,0,0,0,0,0);
            foreach(int r in table[id].Brings)history.recipeUnlocked.Add(r);
            limit=Math.Max(limit,table[id].Limit);
        }
        int Bringer(int recipe){return table.Values.Where(t=>t.Brings.Contains(recipe)).Select(t=>t.Id).FirstOrDefault();}
        internal List<StarterSet> Sets(){
            // As GameHistoryData.ItemUnlocked: one recipe of it is enough.
            Func<int,IEnumerable<int>> makes=i=>recipes.Recipes.ContainsKey(i)?recipes.Recipes[i].Select(f=>f.Id):new int[0];
            var needs=new StarterNeeds{Recipes=i=>recipes.Ranked(i),Kind=i=>i,Tech=Has,Recipe=history.RecipeUnlocked,
                Item=i=>makes(i).Any(history.RecipeUnlocked),ItemTech=i=>makes(i).Select(Bringer).FirstOrDefault(),RecipeTech=Bringer,
                Before=t=>table[t].Before,Blueprints=limit>0?0:table.Values.Where(t=>t.Limit>0).Min(t=>t.Id)};
            return StarterSet.For(World.Stage(history),limit,needs.For);
        }
    }
    // Round 509c6fc in the game: the solar sail orbit (1503) and the purple matrix
    // (1312) together moved the recommendation to the last phase, where nothing was
    // open yet, and no card said any more what suits the save.
    static void ResearchOrders(Planner recipes,string[] rows){
        var table=rows.Select(l=>new TechRow(l)).ToDictionary(t=>t.Id);
        int[] sail={1501,1502,1503,1312},purple={1312,1501,1502,1503};
        // The save of that round: all that costs no more than the yellow matrix,
        // apart from these four and what stands behind them.
        Func<int,Func<TechRow,bool>,bool> any=null;
        any=(id,test)=>test(table[id])||table[id].Before.Any(b=>any(b,test));
        var first=table.Keys.Where(id=>!any(id,t=>t.Matrix>GameIds.YellowMatrix||sail.Contains(t.Id))).ToArray();
        foreach(var order in new[]{sail,purple}){
            var save=new ResearchLog(recipes,table,first);
            string done="yellow technology";
            for(int i=0;;i++){
                var sets=save.Sets();var now=sets.Where(s=>s.Now).ToArray();
                A(now.Length==1&&now[0]==sets[1]&&now[0].Open,"after "+done+" the panel recommends "+
                    string.Join(" ",now.Select(s=>s.Name+(s.Open?"":", which waits for "+s.Needs.Length+" technologies")).ToArray()));
                if(i==order.Length)break;
                save.Add(order[i]);done+=", "+order[i];
            }
            var last=save.Sets();
            A(last[1].Taken.Count()==3&&!last[2].Open,"purple is part of the set: "+SetText(last[1])+"|"+SetText(last[2]));
            int far=last[2].Needs.Length;
            foreach(int id in last[2].Needs)save.Add(id);
            last=save.Sets();
            A(last[2].Now&&last[2].Open,"the last phase is open and not recommended: "+SetText(last[2]));
            Console.WriteLine("Research "+Ids(order)+": the middle set all the way, the last one after "+far+" more");
        }
        // Any other way through the table, from the red matrix on. Whatever can be
        // built, one card says so.
        var basics=new[]{1111,1201,1401,1601,2101,2701};
        var start=new HashSet<int>();
        Action<int> with=null;
        with=id=>{if(start.Add(id))foreach(int b in table[id].Before)with(b);};
        foreach(int id in basics)with(id);
        int steps=0;
        for(int seed=1;seed<=12;seed++){
            var random=new Random(seed);var save=new ResearchLog(recipes,table,start);int at=0;
            while(true){
                var ready=table.Values.Where(t=>!save.Has(t.Id)&&t.Before.All(save.Has)).ToArray();
                if(ready.Length==0)break;
                // Upgrades change nothing here.
                foreach(var t in ready.Where(t=>t.Brings.Length==0&&t.Limit==0))save.Add(t.Id);
                ready=ready.Where(t=>!save.Has(t.Id)).ToArray();
                if(ready.Length==0)continue;
                int next=ready[random.Next(ready.Length)].Id;save.Add(next);steps++;
                var sets=save.Sets();int now=sets.FindIndex(s=>s.Now);
                A(sets.Count(s=>s.Now)==1&&sets[now].Open&&now>=at,"way "+seed+", after "+next+": "+string.Join("|",sets.Select(s=>SetText(s)).ToArray()));
                at=now;
            }
            A(at==2,"way "+seed+" ends in the last phase");
        }
        Console.WriteLine("Twelve other ways through "+table.Count+" technologies, "+steps+" steps OK");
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
    // `techs`: the technology table of the game, a line for each, see TechRow.
    public static void StarterSetChecks(string fixture,int[] levels,string[] techs){
        SetRules();
        Stock basic;var recipes=Vanilla(fixture,out basic);
        FirstSteps(recipes);
        ResearchOrders(recipes,techs);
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
