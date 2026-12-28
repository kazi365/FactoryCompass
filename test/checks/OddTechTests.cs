using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FactoryCompass;

// Saves that went straight for one technology and left the rest behind, planned
// with a preference other than the default. Everything on the sheet has to be
// known in that save, and the sheet has to keep its rate.
public static partial class ChainTests {
    sealed class OddSave {
        internal readonly HashSet<int> Techs=new HashSet<int>();
        internal readonly HashSet<int> Recipes=new HashSet<int>(),Items=new HashSet<int>();
        internal int Limit;
        readonly Dictionary<int,TechRow> table;
        readonly Planner all;
        internal OddSave(Planner recipes,Dictionary<int,TechRow> techs){
            all=recipes;table=techs;
            var taught=new HashSet<int>(techs.Values.SelectMany(t=>t.Brings));
            foreach(var f in recipes.Recipes.Values.SelectMany(x=>x).Where(f=>!taught.Contains(f.Id)))Learn(f.Id);
        }
        void Learn(int recipe){
            if(!Recipes.Add(recipe))return;
            foreach(var f in all.Recipes.Values.SelectMany(x=>x).Where(f=>f.Id==recipe))Items.UnionWith(f.Out);
        }
        // The technology with all that stands before it, and no more.
        internal void Add(int tech){
            if(!Techs.Add(tech))return;
            foreach(int t in table[tech].Before)Add(t);
            foreach(int r in table[tech].Brings)Learn(r);
            Limit=Math.Max(Limit,table[tech].Limit);
        }
        internal int Teacher(int recipe){return table.Values.Where(t=>t.Brings.Contains(recipe)).Select(t=>t.Id).FirstOrDefault();}
        // What the first recipe of every step takes, with a machine for it.
        internal void Reach(int item,HashSet<int> seen=null){
            seen=seen??new HashSet<int>();
            if(item<=GameIds.LastRawResource||item==1120||item==1121||item==1208||!seen.Add(item)||!all.Recipes.ContainsKey(item))return;
            var f=all.Ranked(item).First();
            Know(f.Id);
            foreach(int i in f.In)Reach(i,seen);
            var pool=all.Machines[f.Type].Select(m=>m.Id).ToArray();
            if(!pool.Any(Items.Contains))Building(pool.First(id=>all.Recipes.ContainsKey(id)));
        }
        internal void Building(int id){if(!Items.Contains(id))Know(all.Recipes[id].First().Id);}
        void Know(int recipe){
            if(Recipes.Contains(recipe))return;
            int tech=Teacher(recipe);
            A(tech>0,"no technology teaches recipe "+recipe);
            Add(tech);
        }
    }
    public static void OddTechChecks(string fixture,string[] techs,int[] picked){
        SetRules();
        Stock basic;var recipes=Vanilla(fixture,out basic);
        var table=techs.Select(l=>new TechRow(l)).ToDictionary(t=>t.Id);
        var names=new Dictionary<OptimizeWeights,string>{{OptimizeWeights.Compact,"compact"},{OptimizeWeights.Economy,"economy"},{OptimizeWeights.Build,"build"}};
        // product, rate, parts a blueprint may have at least, buildings researched out of turn
        var cases=new[]{
            new{Item=6002,Rate=60.0,Parts=1,Early=new int[0]},                    // no assembler Mk.II, no faster belt
            new{Item=6003,Rate=30.0,Parts=1,Early=new[]{2003}},                   // the last belt before the middle sorter
            new{Item=6003,Rate=60.0,Parts=300,Early=new[]{2103,2315}},              // plane smelters and towers
            new{Item=1205,Rate=30.0,Parts=900,Early=new[]{2305,2107}},              // the last assembler, and couriers without towers
            new{Item=1303,Rate=60.0,Parts=900,Early=new[]{2013,2313}},              // the last sorter and the coater
        };
        A(picked.All(i=>i>=0&&i<cases.Length),"no such case");
        foreach(var c in picked.Length==0?cases:picked.Select(i=>cases[i])){
            var save=new OddSave(recipes,table);
            save.Reach(c.Item);
            foreach(int id in c.Early)save.Building(id);
            // a sheet can be pasted at all
            foreach(int id in new[]{2001,2011,2201})save.Building(id);
            if(save.Limit<c.Parts)save.Add(table.Values.Where(t=>t.Limit>=c.Parts).OrderBy(t=>t.Limit).First().Id);
            var known=recipes.Known;
            recipes.Known=save.Recipes.Contains;
            try{
                var picks=new Dictionary<string,ChainSheets>();
                foreach(var w in names){
                    var s=basic.Fresh();
                    s.InGame=true;s.Limit=save.Limit;s.LabDepth=3;s.Bag=i=>0;s.Weights=w.Key;s.AutoSpray=save.Items.Contains(GameIds.SprayCoater);
                    s.Unlocked=i=>i<=GameIds.LastRawResource||save.Items.Contains(i);
                    string who=c.Item+" with "+save.Techs.Count+" technologies, "+w.Value;
                    var task=new AutoPlan{Recipes=recipes,Product=c.Item,PerMinute=c.Rate,Stock=s,Family=i=>i,Outside=new HashSet<int>{1120,1121,1208}};
                    AutoPlan.Result best=null;
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,x)=>{if(x.Complete)best=x;});
                    A(best!=null&&best.Pick!=null,who+": no plan, "+(best==null?"":best.Problem));
                    var q=picks[w.Value]=best.Pick;
                    A(AutoPlan.Verified(q)&&PlantBalance.At(q.Trial.Rate,c.Item)>=c.Rate*FactoryCompass.FlowResult.Target,who+" misses its rate");
                    foreach(var page in q.Layouts.Pages){
                        A(page.buildings.Length<=s.Limit,who+": "+page.buildings.Length+" parts, the save allows "+s.Limit);
                        Layout.Validate(RoundTrip(page));
                        foreach(var b in page.buildings){
                            A(save.Items.Contains(b.itemId),who+" uses building "+b.itemId);
                            A(b.recipeId==0||save.Recipes.Contains(b.recipeId),who+" uses recipe "+b.recipeId);
                        }
                    }
                    Console.WriteLine(who+": "+q.Area+" cells, "+q.Parts+" parts, "+q.TotalMW.ToString("0.0",CultureInfo.InvariantCulture)+" MW, "+q.Layouts.Pages.Count+" sheets, limit "+s.Limit+", "+clock.Elapsed.TotalSeconds.ToString("0.0",CultureInfo.InvariantCulture)+" s");
                }
                A(picks["compact"].Area<=picks["economy"].Area&&picks["economy"].TotalMW<=picks["compact"].TotalMW+1e-6,c.Item+": the preferences work against themselves");
            }finally{recipes.Known=known;}
        }
        Console.WriteLine("Odd technology OK");
    }
}
