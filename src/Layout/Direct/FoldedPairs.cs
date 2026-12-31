using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // How the two halves of a long row share the belts between them.
        sealed class FoldPlan {
            // The good of each belt from the upper half down, and the belt that
            // each socket reaches or -1.
            internal DenseLane[] Lanes;
            internal int[] Upper,Lower;
            // Cells the lower half stands to the right of and below the upper one.
            internal int Shift,Drop;
            internal int Top,Bottom;
            // What the sorters of one machine carry in a minute, in products.
            internal double Made;
        }
        readonly Dictionary<Need,FoldPlan> folds=new Dictionary<Need,FoldPlan>();
        // Two halves need more ground across than one row. Shorter rows left as
        // much bare ground beside them as they saved: over 13 shops the parts
        // took 9.6 % less ground from six machines on, and 8.1 % from two on.
        const int FoldLeast=6;
        // A sorter reaches three cells, so no more belts fit between the halves.
        const int FoldLanes=3;

        FoldPlan FoldFor(SupplyChain plan,Need stage){
            FoldPlan f;
            if(folds.TryGetValue(stage,out f))return f;
            // Labs stand in stacks and colliders are too wide to gain from it.
            if(s.FoldLongRows&&s.Shelves>0&&stage.Kind!=2&&stage.Kind!=4&&!s.Applies(stage.Recipe)&&stage.Machines.Count>=FoldLeast&&
                stage.Machines.All(q=>q.FixedMachine==stage.Machines[0].FixedMachine)){
                double most=stage.Machines.Max(q=>UnitCapacity(plan,stage,q));
                f=PlanFold(stage,most)??PlanFold(stage,Math.Min(most,stage.Rate/stage.Machines.Count*1.05));
            }
            return folds[stage]=f;
        }
        // Every machine makes this much in a minute, and its sorters keep up.
        FoldPlan PlanFold(Need stage,double made){
            var recipe=stage.Recipe;int kind=stage.Kind,pitch=Pitch(kind),arm=s.Fresh().Take(Stock.Arms);
            var goods=DenseLanes(stage,made/(stage.Gain*recipe.Amount(stage.Id)));
            bool inside=goods.Count<=FoldLanes;
            if(!inside){
                // The product leaves on the outer faces, as from a single row.
                if(recipe.Out.Length>1||recipe.In.Length>FoldLanes||kind>1)return null;
                goods.RemoveAll(g=>g.Out);
            }
            int north=DenseNorth(kind),south=DenseSouth(kind);
            var body=new BlueprintBuilding{itemId=(short)stage.Machines[0].FixedMachine};
            if(kind==5)body.yaw=body.yaw2=90;
            var band=new Band{N=stage,Pitch=pitch};
            Func<int,float[]> face=side=>Enumerable.Range(0,DenseSockets(kind)).Select(p=>Position(band,body,side,p).X).ToArray();
            float[] up=face(2),down=face(0);
            DenseAisle best=null;int shift=0;
            for(int k=0;k<pitch&&(best==null||best.Fill<1);k++)
                foreach(var order in Orders(goods)){
                    var a=DenseTaps(order,up,down.Select(x=>x+k).ToArray(),pitch,arm);
                    if(a==null||best!=null&&a.Fill<=best.Fill+.004)continue;
                    best=a;shift=k;
                }
            // DenseTaps takes a thousandth off for each sorter.
            if(best==null||best.Fill<.996)return null;
            int drop=south+best.Lanes.Length-1+north;
            // Two assemblers back to back need a free row between them, two smelters do not.
            return new FoldPlan{Made=made,Lanes=best.Lanes,Upper=best.Upper,Lower=best.Lower,Shift=shift,Drop=drop,
                Top=inside?north-1:north,Bottom=drop+(inside&&kind==1?south-1:south)};
        }
        static IEnumerable<DenseLane[]> Orders(List<DenseLane> goods){
            if(goods.Count<2){yield return goods.ToArray();yield break;}
            foreach(var first in goods)
                foreach(var rest in Orders(goods.Where(g=>g!=first).ToList()))yield return new[]{first}.Concat(rest).ToArray();
        }

        void FoldBand(Band a,Circuit path,FoldPlan f){
            int total=a.Jobs.Count,n=(total+1)/2,south=DenseSouth(a.N.Kind);
            var b=new Band{N=a.N,Jobs=a.Jobs.Skip(n).ToList(),Pitch=a.Pitch,Width=(total-n-1)*a.Pitch,Even=a.Even,Upper=a};
            a.Jobs=a.Jobs.Take(n).ToList();a.Width=Math.Max((n-1)*a.Pitch,f.Shift+b.Width);
            a.Fold=f;a.Lower=b;a.Top=f.Top;a.Bottom=f.Bottom;
            foreach(var r in a.Positions.ToArray()){
                int lane=Array.FindIndex(f.Lanes,g=>g.Item==r.Id&&g.Out==r.Out);
                if(lane>=0){r.Lane=lane;r.Dy=-(south+lane);continue;}
                r.Dy=DenseNorth(a.N.Kind);r.Port=0;
                var other=new Route{Id=r.Id,Row=b,Dy=-south,Out=true,Rate=r.Rate*(total-n)/total};
                r.Rate-=other.Rate;path.Sources.Add(other);b.Positions.Add(other);
            }
            one.Paired++;
        }
        IEnumerable<End> FoldTaps(Route r){
            var a=r.Row;
            foreach(var m in a.Units)for(int p=0;p<a.Fold.Upper.Length;p++)
                if(a.Fold.Upper[p]==r.Lane)yield return Position(a,m,2,p);
            foreach(var m in a.Lower.Units)for(int p=0;p<a.Fold.Lower.Length;p++)
                if(a.Fold.Lower[p]==r.Lane)yield return Position(a.Lower,m,0,p);
        }
        void AttachFold(Route r,Dictionary<int,BlueprintBuilding> cells){
            foreach(var socket in FoldTaps(r)){
                var belt=new End(cells[(int)Math.Round(socket.X)],socket.X);
                if(r.Out)Arm(socket,belt,r.Id);else Arm(belt,socket,r.Id);
            }
        }
    }
}
