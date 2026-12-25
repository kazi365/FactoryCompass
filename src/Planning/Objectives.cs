using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Immutable. A background search keeps the weights captured when it started.
    internal sealed class OptimizeWeights {
        internal readonly double Area, Parts, Power, Raw, Construction;
        internal static readonly OptimizeWeights Balanced=new OptimizeWeights(30,25,20,25);
        internal static readonly OptimizeWeights Compact=new OptimizeWeights(45,35,10,10);
        internal static readonly OptimizeWeights Economy=new OptimizeWeights(15,15,55,15);
        internal static readonly OptimizeWeights Resources=new OptimizeWeights(10,10,15,65);
        // A ranking of the frozen pool. Never request a fifth process search.
        internal static readonly OptimizeWeights Build=new OptimizeWeights(10,10,10,10,60);
        internal static readonly OptimizeWeights[] Presets={Balanced,Compact,Economy,Resources};
        internal OptimizeWeights(double area,double parts,double power,double raw,double construction=0) {
            double sum=area+parts+power+raw+construction;
            if(!(sum>0)||double.IsInfinity(sum)||area<0||parts<0||power<0||raw<0||construction<0){
                area=30;parts=25;power=20;raw=25;construction=0;sum=100;
            }
            Area=area/sum;Parts=parts/sum;Power=power/sum;Raw=raw/sum;Construction=construction/sum;
        }
    }

    internal struct Objective {
        internal readonly double Area, Parts, Power, Raw;
        internal Objective(double area,double parts,double power,double raw) {
            Area=area;Parts=parts;Power=power;Raw=raw;
        }
        internal static Objective Min(IEnumerable<Objective> batch) {
            var a=batch.ToArray();
            return new Objective(a.Min(t=>t.Area),a.Min(t=>t.Parts),a.Min(t=>t.Power),a.Min(t=>t.Raw));
        }
        // Identical zero costs are neutral, without 0/0 or an infinite score.
        static double Ratio(double value,double min){return min>0?value/min:1+value;}
        internal double Score(OptimizeWeights w,Objective min) {
            return w.Area*Ratio(Area,min.Area)+w.Parts*Ratio(Parts,min.Parts)+
                w.Power*Ratio(Power,min.Power)+w.Raw*Ratio(Raw,min.Raw);
        }
        // Construction uses total MW and the observed maximum on each axis.
        // Its setup costs are already normalized on the same [0,1] scale.
        internal double BuildScore(OptimizeWeights w,Objective max,double setup) {
            return Score(w,max)+w.Construction*setup;
        }
    }

    public sealed partial class ChainSheets {
        internal double Raw;
        double? readability;

        // Penalties are dimensionless and bounded. Count turns inside a run,
        // not the inlet's initial heading. Preserve the historic MW/raw metrics.
        internal double Readability {
            get {
                if(readability.HasValue)return readability.Value;
                int raised=0,bends=0,belts=0,ports=0;
                double recess=0,thin=0;
                foreach(var page in Layouts.Pages){
                    double w=page.dragBoxSize_x,h=page.dragBoxSize_y;
                    thin+=Math.Max(0,Math.Max(w,h)/Math.Max(1,Math.Min(w,h))-3);
                    if(page.buildings==null)continue;
                    foreach(var b in page.buildings){
                        if(b==null||!Stock.Belts.Contains(b.itemId))continue;
                        belts++;
                        if(b.localOffset_z>0)raised++;
                        var next=b.outputObj;
                        if(next!=null&&Stock.Belts.Contains(next.itemId)&&next.outputObj!=null&&b.yaw!=next.yaw)bends++;
                        if(b.parameters==null||b.parameters.Length<2||b.parameters[0]<=0)continue;
                        int dir=((int)Math.Round(b.yaw/90)+(next==null?4:6))%4;
                        double gap=dir==0?h-1-b.localOffset_y:dir==1?w-1-b.localOffset_x:dir==2?b.localOffset_y:b.localOffset_x;
                        recess+=Math.Max(0,gap-1)/Math.Max(1,dir%2==0?h:w);
                        ports++;
                    }
                }
                readability=Math.Min(.06,(.06*raised+.04*bends)/Math.Max(1,belts)+
                    .012*recess/Math.Max(1,ports)+.004*thin/Math.Max(1,Layouts.Pages.Count));
                return readability.Value;
            }
        }
        internal Objective Metrics {get{return new Objective(Area,Parts,Power,Raw);}}
        internal int Outline {get{return Layouts.Pages.Sum(p=>Layout.Outline(p.dragBoxSize_x,p.dragBoxSize_y));}}
    }

    internal static class RawValuation {
        // Reference prices for imported flows, including imported intermediate
        // products. A locally made acid or diamond already has its own inlets.
        static readonly Dictionary<int,double> price=new Dictionary<int,double>{
            {1000,.2},{1001,1},{1002,1},{1003,1.5},{1004,1.5},{1005,1},{1006,1},{1007,2},
            {1011,1.2},{1012,1.5},{1013,1.5},{1014,2.5},{1015,3},{1016,5},
            {1114,2},{1116,.5},{1117,2},{1120,.5},{1121,1.5},{1208,3}
        };
        // Use a consistent unsprayed primary route for external components.
        // Never expand a secondary product back through its own parent.
        static double Unit(Planner p,int id,Dictionary<int,double> memo,HashSet<int> path) {
            double value;
            if(price.TryGetValue(id,out value)||memo.TryGetValue(id,out value))return value;
            if(!path.Add(id))return 1;
            List<Formula> options;
            Formula f=p!=null&&p.Recipes.TryGetValue(id,out options)?
                options.Where(x=>x.Out[0]==id).OrderBy(x=>Planner.RareInput(x)).ThenBy(x=>x.Id).FirstOrDefault():null;
            value=1; // Unknown drops and external-only items cost one equivalent unit.
            if(f!=null){
                value=0;
                for(int i=0;i<f.In.Length;i++)value+=f.Qty[i]*Unit(p,f.In[i],memo,path);
                value/=f.Amount(id);
            }
            path.Remove(id);
            return memo[id]=value;
        }
        internal static double Total(Planner p,IDictionary<int,double> inlets) {
            var memo=new Dictionary<int,double>();var path=new HashSet<int>();
            double total=0;
            // NetInlets includes net bottles after self-spray, exactly once.
            foreach(var kv in inlets)if(kv.Value>0)total+=kv.Value*Unit(p,kv.Key,memo,path);
            return total;
        }
    }

    internal static class RateInput {
        internal static bool Try(string text,bool seconds,out double perMinute) {
            double v;perMinute=0;
            if(!Expression.Try(text,out v)||v<=0)return false;
            perMinute=seconds?v*60:v;
            return perMinute>=1e-6&&perMinute<=10000;
        }
        internal static string Show(double perMinute,bool seconds) {
            double value=seconds?perMinute/60:perMinute;
            var invariant=System.Globalization.CultureInfo.InvariantCulture;
            string text=value.ToString("R",invariant);
            if(text.IndexOf('E')<0)return text;
            // The expression input accepts decimal points but not exponents.
            var split=text.Split('E');
            int shift=int.Parse(split[1],invariant);
            var mantissa=split[0].TrimStart('-');
            int dot=mantissa.IndexOf('.');
            int pos=(dot<0?mantissa.Length:dot)+shift;
            var digits=mantissa.Replace(".","");
            return (value<0?"-":"")+(pos<=0?"0."+new string('0',-pos)+digits:
                pos>=digits.Length?digits.PadRight(pos,'0'):digits.Insert(pos,"."));
        }
    }
}
