using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // A belt crossing a bare field must not make the field disappear.
        // Mark the machine bodies and their three-cell service zones.
        // This works on the final (possibly rotated) export grid.
        internal static int MatrixOpen(BlueprintData bp,int radius){
            int w=bp.dragBoxSize_x,h=bp.dragBoxSize_y,open=w*h;
            var served=new bool[open];
            foreach(var b in bp.buildings){
                if(b.recipeId<=0 || b.localOffset_z!=0)continue;
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                bool turn=TurnedBody(b);
                int dx=BodyPadding(b,!turn)+radius,dy=BodyPadding(b,turn)+radius;
                for(int j=Math.Max(0,y-dy);j<=Math.Min(h-1,y+dy);j++)
                    for(int i=Math.Max(0,x-dx);i<=Math.Min(w-1,x+dx);i++)
                        if(!served[j*w+i]){served[j*w+i]=true;open--;}
            }
            return open;
        }

        // A normal track occupies one cell. Decide the elevation for all
        // crossings of an approach together, before pitch is assigned.
        // If any vertical cannot rise, the horizontal needs a ramp and the
        // adjacent vertical samples must stay at ground level as well.
        static void DenseEnd(BusTrack[] order,int inset){
            foreach(var t in order){t.FirstCross.Clear();t.Bridges.Clear();t.Distance=0;}
            var cross=new Dictionary<int,List<BusTrack>>();
            var lift=new HashSet<int>();
            var inner=new List<BusTrack>();
            foreach(var t in order){
                foreach(int y in new[]{t.Low,t.High}.Distinct()){
                    var at=inner.Where(p=>p.Covers(y)).ToList();
                    if(at.Count==0)continue;
                    cross.Add(y,at);
                    if(at.Any(p=>p.Makeup || y-p.Low<3 || p.High-y<3))lift.Add(y);
                }
                if(!t.Open)inner.Add(t);
            }
            bool changed;
            do{
                changed=false;
                foreach(var c in cross)
                    if(!lift.Contains(c.Key) && (lift.Contains(c.Key-1) || lift.Contains(c.Key+1)))
                        changed|=lift.Add(c.Key);
            }while(changed);
            foreach(var c in cross)
                if(!lift.Contains(c.Key))foreach(var p in c.Value)p.Bridges.Add(c.Key);

            inner.Clear();
            foreach(var t in order){
                int d=inset+1;
                foreach(var p in inner)
                    if(p.Low<=t.High && t.Low<=p.High)d=Math.Max(d,p.Distance+1);
                foreach(int y in new[]{t.Low,t.High}.Distinct()){
                    List<BusTrack> at;
                    if(!lift.Contains(y) || !cross.TryGetValue(y,out at))continue;
                    t.FirstCross[y]=at.Min(p=>p.Distance);
                    d=Math.Max(d,at.Max(p=>p.Distance)+3);
                }
                if(t.Makeup)d=Math.Max(d+2,inner.Select(p=>p.Distance+5).DefaultIfEmpty(0).Max());
                t.Distance=d;
                if(!t.Open)inner.Add(t);
            }
            int first=order.SelectMany(t=>t.FirstCross.Values).DefaultIfEmpty(inset+2).Min();
            int shift=Math.Max(0,inset+2-first);
            if(shift>0)foreach(var t in order){
                t.Distance+=shift;
                foreach(int y in t.FirstCross.Keys.ToArray())t.FirstCross[y]+=shift;
            }
        }

        // Select among sweeps of the interval graph by actual projected
        // width, including ramps and merger housings. Preserve source/sink
        // order and the angular clearance of every bend.
        static void FitDenseEnd(BusTrack[] tracks,int inset){
            var runs=tracks.Where(t=>!t.Open && !t.Makeup).ToArray();
            var pins=tracks.Where(t=>t.Open || t.Makeup).ToArray();
            var sweeps=new[]{
                runs.AsEnumerable(),runs.Reverse(),
                runs.OrderBy(t=>t.High),runs.OrderByDescending(t=>t.Low),
                ColorTracks(runs.OrderBy(t=>t.Low).ToArray()),
                ColorTracks(runs.OrderBy(t=>t.Low).ToArray()).Reverse()
            };
            BusTrack[] chosen=null;
            int best=int.MaxValue;
            foreach(var sweep in sweeps){
                var trial=sweep.Concat(pins).ToArray();
                DenseEnd(trial,inset);
                int cost=trial.Max(t=>t.Distance+(t.Makeup?2:0))*100+
                    trial.Sum(t=>t.Distance*(t.Open?1:2)+t.FirstCross.Count+t.Bridges.Count);
                if(cost<best){best=cost;chosen=trial;}
            }
            DenseEnd(chosen,inset);
        }

        // Improve the order of whole row blocks. Only nets crossing a cut
        // consume a track. Estimate the peak cut and total occupied length
        // for each insertion, giving narrow neighbouring bands priority.
        void ContourOrder(int variant){
            int n=matrixRows.Count;
            if(n<3 || n>40)return;
            var nets=matrixRows.Select(r=>r.Bands.SelectMany(b=>b.Positions)
                .Select(p=>matrixNet[p]).Distinct().ToArray()).ToArray();
            var degree=nets.SelectMany(a=>a).GroupBy(a=>a).ToDictionary(g=>g.Key,g=>g.Count());
            var active=new Dictionary<Circuit,int>();
            var unused=Enumerable.Range(0,n).ToList();
            var order=new List<MatrixRow>();
            while(unused.Count>0){
                int next=-1,score=int.MaxValue;
                foreach(var k in unused){
                    int weight=0;
                    foreach(var net in nets[k]){
                        if(degree[net]<=1)continue;
                        int count;active.TryGetValue(net,out count);
                        if(count==0)weight+=7;
                        else if(count+1==degree[net])weight-=10;
                        else weight-=2;
                    }
                    if(order.Count>0){
                        var previous=order.Last();
                        int pins=previous.Bands.Sum(b=>b.Positions.Count)+matrixRows[k].Bands.Sum(b=>b.Positions.Count);
                        weight+=Math.Max(0,pins-8)*3;
                        weight+=Math.Abs(previous.Width-matrixRows[k].Width)/2;
                    }else weight+=(variant&1)!=0?matrixRows[k].Width:-matrixRows[k].Width;
                    if(weight<score){score=weight;next=k;}
                }
                unused.Remove(next);
                order.Add(matrixRows[next]);
                foreach(var net in nets[next]){
                    int count;active.TryGetValue(net,out count);active[net]=count+1;
                }
            }
            matrixRows=order;
            BalanceCuts();
        }
    }
}
