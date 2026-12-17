using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FactoryCompass {
    // The planner is independent of the game, UI and save. All flows use items/minute.
    public sealed class Expression {
        string s;
        int p;
        bool Eat(char c) { if (p>=s.Length || s[p]!=c) return false; ++p; return true; }
        double Value() {
            if(Eat('-')) return -Value();
            if(Eat('+')) return Value();
            if(Eat('(')) { double v=Sum(); if(!Eat(')')) throw new FormatException(); return v; }
            int i=p;
            while(p<s.Length && ((s[p]>='0' && s[p]<='9') || s[p]=='.')) ++p;
            return Double.Parse(s.Substring(i,p-i), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }
        double Product() {
            double x=Value();
            while(true) {
                if(Eat('*')) x*=Value();
                else if(Eat('/')) { double d=Value(); if(d==0) throw new DivideByZeroException(); x/=d; }
                else return x;
            }
        }
        double Sum() {
            double x=Product();
            while(true) { if(Eat('+')) x+=Product(); else if(Eat('-')) x-=Product(); else return x; }
        }
        public static bool Try(string txt, out double value) {
            value=0;
            if(String.IsNullOrWhiteSpace(txt) || txt.Length>64) return false;
            try {
                Expression e=new Expression();
                e.s=txt.Replace(" ","").Replace("×","*").Replace("÷","/").Replace("（","(").Replace("）",")").Replace("＋","+").Replace("－","-").Replace("。",".");
                double x=e.Sum();
                if(e.p!=e.s.Length || Double.IsNaN(x) || Double.IsInfinity(x) || Math.Abs(x)>1e12) return false;
                value=x; return true;
            } catch(FormatException) { return false; } catch(ArithmeticException) { return false; }
        }
    }

    public sealed class Machine {
        public int Id;
        public double Speed,MW;
        public Machine(int id,double speed,double mw) { Id=id; Speed=speed; MW=mw; }
    }
    public sealed class Formula {
        public int Id,Type,Ticks;
        public int[] In,Qty,Out,Yield;
        public bool Productive;
        internal Dictionary<int,double> NetFlow(double yield) {
            var net=new Dictionary<int,double>();
            for(int j=0;j<In.Length;j++)Plan.Add(net,In[j],-Qty[j]);
            for(int j=0;j<Out.Length;j++)Plan.Add(net,Out[j],Yield[j]*yield);
            return net;
        }
        public int Amount(int product) {
            int a=0;
            for(int i=0;i<Out.Length;++i) if(Out[i]==product) a+=Yield[i];
            return a;
        }
    }
    public sealed class Line {
        public int Product;
        public Machine Machine;
        public Formula Formula;
        public double Rate,Equivalent,Factor,Boost;
        public double Count { get { return Math.Max(1.0,Math.Ceiling(Equivalent-1e-8)); } }
        internal double? InstalledMW=null;
        public double MW { get { return InstalledMW??Count*Machine.MW*Factor; } }
    }
    public sealed class Plan {
        public Dictionary<int,Line> Steps=new Dictionary<int,Line>();
        public Dictionary<int,double> Supply=new Dictionary<int,double>(), Extra=new Dictionary<int,double>();
        public List<int> Order=new List<int>();
        public bool Loop;
        internal bool FromLayout=false;
        public double Cycles;
        public readonly Dictionary<int,double> Seed=new Dictionary<int,double>();
        public double Machines { get { return Steps.Values.Sum(x=>x.Count); } }
        internal double Runs(Line line) {
            if(Seed.Count>0)return Cycles;
            return line.Rate/(Math.Max(1,line.Formula.Amount(line.Product))*line.Boost);
        }
        // Each branch is a customer's gross intake. Total feed is net of
        // reuse, and a shared line already covers all of its customers.
        internal double Required(int id) {
            Line line; double rate;
            if(Steps.TryGetValue(id,out line))return line.Rate;
            return Supply.TryGetValue(id,out rate)?rate:0;
        }
        internal double SprayDoses(int mode) {
            if(mode==0)return 0;
            double doses=0;
            foreach(var l in Steps.Values){
                var f=l.Formula;
                if(f.Id==115&&l.Product==GameIds.Deuterium){doses+=l.Rate;continue;}
                if(mode==1&&(!f.Productive||FromLayout&&l.Boost<=1))continue;
                // Closed loops already know their required cycles from net yield.
                double cycles=Runs(l);
                doses+=cycles*f.Qty.Sum();
            }
            return doses;
        }
        internal double CourierMW=0;
        public double MW { get { return CourierMW+Steps.Values.Sum(x=>x.MW); } }
        internal static void Add(Dictionary<int,double> table,int id,double n) {
            double v; table.TryGetValue(id,out v); table[id]=v+n;
        }
    }
    // One edge per ingredient, in recipe order. Repeated ingredients remain
    // visible under each parent. Shared subtrees are expanded only once.
    public sealed class RecipeEdge {
        public int Item,Parent,Depth,Quantity;
        public double PerMinute;
        public double Amount(int unit) { return unit==0?Quantity:unit==2?PerMinute/60:PerMinute; }
        public bool Last,Toggle,External,Expandable,Shared,Return,Byproduct;
    }
    public enum RoutePreference { Standard, Rare, Economy }
    public sealed class Planner {
        public RoutePreference Preference;
        // The route tree and the top selector share one choice per product.
        // The UI passes stable recipe IDs, while Choices stores list indices.
        internal int ChosenRecipe(int item){
            int index;List<Formula> options;
            return Choices.TryGetValue(item,out index)&&Recipes.TryGetValue(item,out options)&&
                index>=0&&index<options.Count?options[index].Id:0;
        }
        internal bool HasIngredientChoices(int item){
            List<Formula> options;
            if(!Recipes.TryGetValue(item,out options))return false;
            // Silicon has one recipe plus a gathering source.
            return item==GameIds.SiliconOre
                ?options.Any(f=>f.Id==RecipeIds.SiliconFromStone&&f.In.Length==1&&f.In[0]==GameIds.Stone)
                :options.Count>1;
        }
        internal bool ChooseRecipe(int item,int recipe){
            if(recipe==0){Choices.Remove(item);return true;}
            List<Formula> options;
            if(!Recipes.TryGetValue(item,out options))return false;
            int index=options.FindIndex(f=>f.Id==recipe);
            if(index<0||Known!=null&&!Known(recipe))return false;
            Choices[item]=index;
            return true;
        }
        internal void ClearIngredientRecipes(int product){
            foreach(int id in Choices.Keys.Where(k=>k!=product).ToArray())Choices.Remove(id);
        }
        internal static bool RareInput(Formula f){
            return f.In.Any(i=>i>=1011&&i<=GameIds.MonopoleMagnet);
        }
        // One ordering for theory, the graph, and the layout search. A saved
        // recipe ID is a constraint. Choices is the legacy zero-based UI index.
        internal IEnumerable<Formula> Ranked(int id,int pin=0) {
            List<Formula> fs;
            if(!Recipes.TryGetValue(id,out fs)||fs.Count==0)return Enumerable.Empty<Formula>();
            int index;
            if(pin==0&&Choices.TryGetValue(id,out index)&&index>=0)pin=fs[index%fs.Count].Id;
            if(pin!=0)return fs.Where(f=>f.Id==pin);
            if(fs.Count==1)return fs;
            return fs.OrderBy(f=>Known!=null&&!Known(f.Id))
                .ThenBy(f=>Preference==RoutePreference.Rare&&!RareInput(f))
                .ThenBy(f=>f.Out[0]!=id)
                .ThenBy(f=>Preference==RoutePreference.Economy?Cost(f,id):0)
                .ThenBy(f=>f.Id);
        }
        double Cost(Formula f,int id) {
            var m=GetMachine(f.Type,id);
            return m==null?double.MaxValue:f.Ticks*(1+m.MW)/(m.Speed*f.Amount(id));
        }
        public Dictionary<int,List<Formula>> Recipes=new Dictionary<int,List<Formula>>();
        public Dictionary<int,List<Machine>> Machines=new Dictionary<int,List<Machine>>();
        public Dictionary<int,int> Choices=new Dictionary<int,int>();
        public Dictionary<int,int> ByType=new Dictionary<int,int>(), ByProduct=new Dictionary<int,int>();
        public HashSet<int> External=new HashSet<int>();
        public Func<int,bool> CanBuild,Known;
        public double Bonus=.25,Acc=1,Power=2.5;
        public int Tier, Spray; // 0 base, 1/2 intermediate, 3 highest, 4 best unlocked
        public bool Chain=true;
        // A single self-feeding recipe is soluble by net yield. Keep it
        // separate from recursive expansion until a primed loop can be routed.
        public readonly Dictionary<int,Formula> Loops=new Dictionary<int,Formula>();
        // Capture on the game thread. A loop is intentionally absent from Recipes.
        internal HashSet<int> KnownRecipes(Func<int,bool> unlocked){
            return new HashSet<int>(Recipes.Values.SelectMany(group=>group).Select(f=>f.Id)
                .Concat(Loops.Keys).Distinct().Where(unlocked));
        }
        public List<Formula> LoopRecipesFor(int product){
            var list=new List<Formula>();
            foreach(var f in Loops.Values){
                if(!f.Out.Contains(product)||!Machines.ContainsKey(f.Type))continue;
                int loopId=0,loopCount=0;
                for(int i=0;i<f.In.Length;i++)if(f.Out.Contains(f.In[i])){loopId=f.In[i];loopCount++;}
                if(loopCount!=1)continue;
                int inIdx=Array.IndexOf(f.In,loopId);
                if(f.Amount(loopId)>f.Qty[inIdx])list.Add(f);
            }
            list.Sort((a,b)=>a.Id.CompareTo(b.Id));
            return list;
        }
        public static Plan Balance(Formula f,int product,double perMinute,double bonus=0){
            if(f==null||f.Ticks<=0||!(perMinute>0&&perMinute<=1e9))throw new ArgumentException("循环配方或目标无效");
            double yield=bonus>0&&f.Productive?1+bonus:1;
            var net=f.NetFlow(yield);
            var result=new Plan();
            for(int j=0;j<f.In.Length;j++)
                if(f.Out.Contains(f.In[j]))Plan.Add(result.Seed,f.In[j],f.Qty[j]);
            double gain;
            if(result.Seed.Count==0||!net.TryGetValue(product,out gain)||gain<=0)
                throw new InvalidOperationException("该循环没有正的净产出");
            result.Cycles=perMinute/gain;
            foreach(var entry in net){
                if(entry.Value<0)result.Supply[entry.Key]=-entry.Value*result.Cycles;
                if(entry.Value>0)result.Extra[entry.Key]=entry.Value*result.Cycles;
            }
            return result;
        }
        public void Add(Formula f) {
            if(f.Ticks<=0 || f.Out==null || f.In==null || f.Out.Length!=f.Yield.Length || f.In.Length!=f.Qty.Length || f.Yield.Any(n=>n<=0)) return;
            if(f.In.Intersect(f.Out).Any()){Loops[f.Id]=f;return;}
            foreach(int n in f.Out.Distinct()) {
                List<Formula> list;
                if(!Recipes.TryGetValue(n,out list)) Recipes[n]=list=new List<Formula>();
                list.Add(f);
            }
        }
        public Formula Get(int id) {return Ranked(id).FirstOrDefault();}
        public Machine GetMachine(int type,int product=0) {
            List<Machine> ms;
            if(!Machines.TryGetValue(type,out ms) || ms.Count==0) return null;
            int id;
            if((product>0 && ByProduct.TryGetValue(product,out id)) || ByType.TryGetValue(type,out id)) {
                Machine selected=ms.FirstOrDefault(x=>x.Id==id);
                if(selected!=null) return selected;
            }
            if(Tier==4 && CanBuild!=null) return ms.LastOrDefault(x=>CanBuild(x.Id))??ms[0];
            if(Tier==4) return ms[0];
            return ms[Math.Min(Tier,ms.Count-1)];
        }
        // Installed final machines at full speed, no spray, before belt and internal demand limits.
        public double FinalCapacity(int product,int recipeId,int machineId,int count) {
            List<Formula> fs;
            if(!Recipes.TryGetValue(product,out fs) || count<=0) return 0;
            Formula f=fs.FirstOrDefault(q=>q.Id==recipeId);
            List<Machine> ms;
            if(f==null || !Machines.TryGetValue(f.Type,out ms)) return 0;
            Machine machine=ms.FirstOrDefault(q=>q.Id==machineId);
            return machine==null ? 0 : count*machine.Speed*3600.0*f.Amount(product)/f.Ticks;
        }
        public List<RecipeEdge> Route(Plan plan,int product,HashSet<int> folded=null) {
            var rows=new List<RecipeEdge>();
            var expanded=new HashSet<int>();
            var path=new HashSet<int>();
            WalkRoute(plan,product,0,rows,expanded,path,folded);
            return rows;
        }
        void WalkRoute(Plan plan,int parent,int depth,List<RecipeEdge> rows,
                       HashSet<int> expanded,HashSet<int> path,HashSet<int> folded) {
            Line stage;
            if(depth>=48||!plan.Steps.TryGetValue(parent,out stage)||!path.Add(parent))return;
            var f=stage.Formula;
            bool special=plan.Seed.Count!=0||f.Id==115&&parent==GameIds.Deuterium;
            for(int i=0;i<f.In.Length;i++){
                int id=f.In[i];
                bool recycle=special&&plan.Seed.ContainsKey(id);
                bool silicon=id==GameIds.SiliconOre;
                bool toggle=!special&&!path.Contains(id)&&(silicon?HasIngredientChoices(id):
                    id>GameIds.LastRawResource&&Recipes.ContainsKey(id));
                bool outside=toggle&&(plan.FromLayout||silicon?plan.Supply.ContainsKey(id):External.Contains(id));
                bool build=!special&&!outside&&!path.Contains(id)&&plan.Steps.ContainsKey(id);
                bool shared=build&&!expanded.Add(id);
                rows.Add(new RecipeEdge{Item=id,Parent=parent,Depth=depth,Quantity=f.Qty[i],PerMinute=plan.Runs(stage)*f.Qty[i],
                    Last=i+1==f.In.Length,Toggle=toggle,External=outside,Return=recycle,Shared=shared,
                    Byproduct=!special&&!build&&!outside&&!plan.Supply.ContainsKey(id),
                    Expandable=build&&!shared});
                if(build&&!shared&&(folded==null||!folded.Contains(id)))
                    WalkRoute(plan,id,depth+1,rows,expanded,path,folded);
            }
            path.Remove(parent);
        }
        public Plan Calculate(int product,double perMinute) {
            if(!(perMinute>0) || perMinute>1e9) throw new ArgumentOutOfRangeException("perMinute");
            Plan a=new Plan();
            Expand(a,new HashSet<int>(),product,perMinute);
            foreach(int id in a.Extra.Keys.Intersect(a.Supply.Keys).ToArray()){
                double reuse=Math.Min(a.Extra[id],a.Supply[id]);
                if((a.Extra[id]-=reuse)<1e-7)a.Extra.Remove(id);
                if((a.Supply[id]-=reuse)<1e-7)a.Supply.Remove(id);
            }
            return a;
        }
        void Expand(Plan a,HashSet<int> stack,int id,double rate) {
            Formula f=Get(id);
            Machine m=f==null ? null : GetMachine(f.Type,id);
            bool loop=stack.Contains(id) || stack.Count>=48;
            bool supplied=id==GameIds.SiliconOre?ChosenRecipe(id)!=RecipeIds.SiliconFromStone:External.Contains(id);
            if(m==null || loop || (f.Out.Length==2&&a.Steps.Values.Any(x=>x.Product!=id&&x.Formula.Id==f.Id)) || (stack.Count>0 && (!Chain || supplied))) {
                Plan.Add(a.Supply,id,rate); a.Loop|=loop; return;
            }
            bool gain=Spray==1 && f.Productive;
            double yield=gain ? 1+Bonus : 1;
            double speed=Spray==2 ? 1+Acc : 1;
            double cycles=rate/f.Amount(id)/yield;
            Line line;
            if(!a.Steps.TryGetValue(id,out line)) {
                line=new Line { Product=id, Machine=m, Formula=f, Factor=gain||Spray==2 ? Power : 1, Boost=yield };
                a.Steps[id]=line; a.Order.Add(id);
            }
            line.Rate+=rate;
            line.Equivalent+=cycles*f.Ticks/(3600.0*m.Speed*speed);
            for(int j=0;j<f.Out.Length;++j)
                if(f.Out[j]!=id) Plan.Add(a.Extra,f.Out[j],cycles*f.Yield[j]*yield);
            stack.Add(id);
            for(int i=0;i<f.In.Length;++i)
                if(f.Qty[i]>0) Expand(a,stack,f.In[i],cycles*f.Qty[i]);
            stack.Remove(id);
        }
    }
}
