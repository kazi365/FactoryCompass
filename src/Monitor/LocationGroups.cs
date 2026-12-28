using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    internal sealed class OutputHistory {
        struct Reading {
            internal long Tick,Output;
        }
        readonly Queue<Reading> samples=new Queue<Reading>();
        FactoryPlace source;
        Reading left,last;
        bool hasLeft;
        // Interpolate only the boundary of the last minute. Unobserved
        // machines, reset counters and paused time never imply zero output.
        internal void Sample(FactoryPlace p){
            p.Rate=p.Seconds=0;
            if(!p.Counter)return;
            if(!p.Matches(source)||source.Component!=p.Component||p.Tick<last.Tick||
                p.Tick-last.Tick>3600||p.Output<last.Output){
                samples.Clear();hasLeft=false;
            }
            if(samples.Count==0||p.Tick>last.Tick){
                last=new Reading{Tick=p.Tick,Output=p.Output};samples.Enqueue(last);
            }
            source=p;
            long start=p.Tick-3600;
            while(samples.Count>0&&samples.Peek().Tick<start){left=samples.Dequeue();hasLeft=true;}
            var first=samples.Peek();
            double made=p.Output-first.Output;
            p.Seconds=(p.Tick-first.Tick)/60.0;
            if(hasLeft&&first.Tick>start){
                made+=(double)(first.Output-left.Output)*(first.Tick-start)/(first.Tick-left.Tick);
                p.Seconds=60;
            }
            p.Rate=p.Seconds<1?0:made*60/p.Seconds;
        }
    }

    internal sealed class LocationGroup {
        internal readonly List<FactoryPlace> Units=new List<FactoryPlace>();
        internal int Running;
        internal long Amount;
        internal double Rate,Seconds=60;
        internal bool Measured=true;
        internal FactoryPlace Center;
        internal FactoryPlace Head {get{return Units[0];}}
        internal void Add(FactoryPlace p){
            Units.Add(p);Amount+=p.Amount;
            if(p.Running)Running++;
            Rate+=p.Rate;Seconds=Math.Min(Seconds,p.Seconds);Measured&=p.Counter;
        }
        internal void Finish(){
            Center=FactoryPlace.CenterOf(Units.ToArray(),Head.Stock?"库存中心":"产线中心");
        }
        internal static IEnumerable<LocationGroup> Ordered(IEnumerable<LocationGroup> groups,int local,Vector3 player,bool stocks){
            var set=groups.Where(g=>g.Head.Stock==stocks);
            if(!stocks)return set.OrderByDescending(g=>g.Measured&&g.Seconds>=60)
                .ThenByDescending(g=>g.Measured&&g.Seconds>=60?g.Rate:0).ThenByDescending(g=>g.Running)
                .ThenBy(g=>g.Head.Planet!=local).ThenBy(g=>g.Head.Planet).ThenBy(g=>g.Head.Entity);
            return set.OrderBy(g=>g.Head.Kind==PlaceKind.Demand).ThenBy(g=>g.Head.Planet!=local).ThenBy(g=>!g.Head.Shop)
                .ThenBy(g=>g.Head.Kind).ThenBy(g=>g.Head.Planet==local?(g.Center.Position-player).sqrMagnitude:0)
                .ThenByDescending(g=>g.Amount).ThenBy(g=>g.Head.Entity);
        }
    }

    internal static class LocationGroups {
        const float Reach=50f;
        struct Cell : IEquatable<Cell> {
            internal int Planet,Item,Key,X,Y,Z;
            public bool Equals(Cell b){return Planet==b.Planet&&Item==b.Item&&Key==b.Key&&X==b.X&&Y==b.Y&&Z==b.Z;}
            public override bool Equals(object obj){return obj is Cell&&Equals((Cell)obj);}
            public override int GetHashCode(){unchecked{return ((((Planet*397+Item)*397+Key)*397+X)*397+Y)*397+Z;}}
        }
        static int Root(int[] parent,int i){
            while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}
            return i;
        }
        // A continuous chain of neighbours is one line even if its endpoints
        // are further apart than the threshold. A tower remains a distinct stop.
        internal static IEnumerable<int> Build(List<FactoryPlace> hits,List<LocationGroup> result){
            var buckets=new Dictionary<Cell,List<int>>();
            var parent=new int[hits.Count];
            int work=0;
            for(int i=0;i<hits.Count;i++){
                if((i&15)==0)yield return 0;
                var p=hits[i];parent[i]=i;
                if(p.Kind!=PlaceKind.Producer&&p.Kind!=PlaceKind.Box&&p.Kind!=PlaceKind.Tank)continue;
                var c=new Cell{Planet=p.Planet,Item=p.Item,Key=p.Kind==PlaceKind.Box?p.Shop?int.MinValue+2:int.MinValue:p.Kind==PlaceKind.Tank?int.MinValue+1:
                    p.Recipe>0?p.Recipe:-p.Proto,X=(int)Math.Floor(p.Position.x/Reach),
                    Y=(int)Math.Floor(p.Position.y/Reach),Z=(int)Math.Floor(p.Position.z/Reach)};
                List<int> neighbors;
                for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++){
                    var cell=c;cell.X+=x;cell.Y+=y;cell.Z+=z;
                    if(!buckets.TryGetValue(cell,out neighbors))continue;
                    foreach(int j in neighbors){
                        if((++work&127)==0)yield return 0;
                        if((p.Position-hits[j].Position).sqrMagnitude>Reach*Reach)continue;
                        int a=Root(parent,i),b=Root(parent,j);
                        if(a!=b)parent[Math.Max(a,b)]=Math.Min(a,b);
                    }
                }
                if(!buckets.TryGetValue(c,out neighbors))buckets[c]=neighbors=new List<int>();
                neighbors.Add(i);
            }
            var lookup=new Dictionary<int,LocationGroup>();
            for(int i=0;i<hits.Count;i++){
                if((i&63)==0)yield return 0;
                int key=Root(parent,i);
                LocationGroup g;
                if(!lookup.TryGetValue(key,out g)){
                    lookup.Add(key,g=new LocationGroup());result.Add(g);
                }
                g.Add(hits[i]);
            }
            for(int i=0;i<result.Count;i++){
                if((i&31)==0)yield return 0;
                result[i].Finish();
            }
        }
    }
}
