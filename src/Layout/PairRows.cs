using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    internal sealed partial class Layout {
        readonly List<Circuit> joinsDirect=new List<Circuit>();
        readonly List<Circuit> localTransfers=new List<Circuit>();
        // Every circuit runs a vertical belt from its highest to its lowest
        // row, and overlapping runs each take another side column. Shorten
        // the runs with adjacent swaps while every producer stays above all
        // of its consumers, which trunks and the level order rely on.
        void ImproveOrder(List<Band> ordered){
            int n=ordered.Count;
            if(n<3)return;
            var nets=paths.Select(p=>p.Sources.Concat(p.Sinks).ToArray()).Where(r=>r.Select(q=>q.Row).Distinct().Count()>1).ToList();
            if(nets.Count==0)return;
            // Expand bounds the number of bands. Dense indices let the
            // inner loops walk incident circuits without hashing each pin.
            var touching=new List<int>[n];
            for(int i=0;i<n;i++){ordered[i].OrderIndex=i;touching[i]=new List<int>();}
            for(int k=0;k<nets.Count;k++)
                foreach(var pin in nets[k]){
                    var adjacent=touching[pin.Row.OrderIndex];
                    if(adjacent.Count==0||adjacent[adjacent.Count-1]!=k)adjacent.Add(k);
                }
            var feeds=new bool[n*n];
            // Per item, not per circuit: SelectTrunks may later merge two lanes
            // of one item into a stacked trunk that needs every producer of
            // that item above every consumer.
            var made=new Dictionary<int,HashSet<Band>>();var used=new Dictionary<int,HashSet<Band>>();
            foreach(var p in paths){
                foreach(var a in p.Sources){if(!made.ContainsKey(a.Id))made[a.Id]=new HashSet<Band>();made[a.Id].Add(a.Row);}
                foreach(var b in p.Sinks){if(!used.ContainsKey(b.Id))used[b.Id]=new HashSet<Band>();used[b.Id].Add(b.Row);}
            }
            foreach(var item in made)
                if(used.ContainsKey(item.Key))
                    foreach(var a in item.Value)foreach(var b in used[item.Key])
                        feeds[a.OrderIndex*n+b.OrderIndex]=true;
            var y=new int[n];
            int top=0;
            foreach(var band in ordered){y[band.OrderIndex]=top-band.Top;top-=band.Top+band.Bottom+1;}
            Func<int,int> span=k=>{
                int high=int.MinValue,low=int.MaxValue;
                foreach(var q in nets[k]){int v=y[q.Row.OrderIndex]+q.Dy;if(v>high)high=v;if(v<low)low=v;}
                return high-low;
            };
            var lengths=new int[nets.Count];var trial=new int[nets.Count];
            for(int k=0;k<nets.Count;k++)lengths[k]=span(k);
            var affected=new List<int>();
            var marked=new int[nets.Count];
            int stamp=0;
            for(int pass=0;pass<40;pass++){
                bool moved=false;
                for(int i=0;i+1<n;i++){
                    var a=ordered[i];var b=ordered[i+1];
                    int x=a.OrderIndex,z=b.OrderIndex;
                    if(feeds[x*n+z])continue;
                    // Each touching list has one entry per circuit. Only the
                    // intersection needs deduplication, in stable A-then-B order.
                    affected.Clear();stamp++;
                    foreach(int k in touching[x]){marked[k]=stamp;affected.Add(k);}
                    foreach(int k in touching[z])if(marked[k]!=stamp)affected.Add(k);
                    if(affected.Count==0)continue;
                    int ya=y[x],yb=y[z],head=ya+a.Top;
                    y[z]=head-b.Top;y[x]=head-(b.Top+b.Bottom+1)-a.Top;
                    int delta=0;
                    foreach(int k in affected){trial[k]=span(k);delta+=trial[k]-lengths[k];}
                    if(delta<0){
                        foreach(int k in affected)lengths[k]=trial[k];
                        ordered[i]=b;ordered[i+1]=a;moved=true;
                    }else{y[x]=ya;y[z]=yb;}
                }
                if(!moved)break;
            }
            // Keep alternate shapes on the original search surface. A bounded
            // insertion can cross a plateau where no single swap improves span.
            if(s.Variant%2==0 && n<=64)
                MoveStageBlocks(ordered,nets,feeds);
        }

        // Use row cuts to estimate simultaneous side corridors. One active
        // interval costs a four-cell pitch, split across the two banks. Include
        // the actual machine envelope at each cut, not just the sum of spans.
        void MoveStageBlocks(List<Band> order,List<Route[]> nets,bool[] feeds){
            int n=order.Count;
            int width=order.Max(b=>b.Width),height=order.Sum(b=>b.Top+b.Bottom+1);
            int marginWidth=coatCount>0?20:10;
            var cuts=new int[n+1];
            var positions=new int[n];
            var centers=new int[n];
            Func<List<Band>,long> estimate=trial=>{
                int head=height;
                Array.Clear(cuts,0,cuts.Length);
                for(int i=0;i<n;i++){
                    var b=trial[i];int index=b.OrderIndex;
                    positions[index]=i;centers[index]=head-b.Top;
                    head-=b.Top+b.Bottom+1;
                }
                int length=0,moment=0;
                foreach(var pins in nets){
                    int top=int.MinValue,bottom=int.MaxValue,left=n,right=0;
                    foreach(var r in pins){
                        int index=r.Row.OrderIndex,p=positions[index],cy=centers[index]+r.Dy;
                        left=Math.Min(left,p);right=Math.Max(right,p);
                        top=Math.Max(top,cy);bottom=Math.Min(bottom,cy);
                    }
                    cuts[left]++;cuts[right+1]--;
                    length+=top-bottom;
                    foreach(var r in pins)
                        moment+=Math.Abs(2*(centers[r.Row.OrderIndex]+r.Dy)-top-bottom);
                }
                int active=0,west=0,east=width;
                for(int i=0;i<n;i++){
                    active+=cuts[i];
                    west=Math.Max(west,4*(active/2));
                    east=Math.Max(east,(coatCount>0?width:trial[i].Width)+4*((active+1)/2));
                }
                return 16L*height*(west+east+marginWidth)+32L*length+moment;
            };
            long best=estimate(order);
            var stages=order.Select(b=>b.N).Distinct().ToList();
            int budget=128;
            foreach(var stage in stages){
                var block=order.Where(b=>b.N==stage).ToList();
                var others=order.Where(b=>b.N!=stage).ToList();
                int lo=0,hi=others.Count;
                for(int j=0;j<others.Count;j++){
                    var next=others[j];
                    foreach(var member in block){
                        if(feeds[next.OrderIndex*n+member.OrderIndex])lo=Math.Max(lo,j+1);
                        if(feeds[member.OrderIndex*n+next.OrderIndex])hi=Math.Min(hi,j);
                    }
                }
                if(hi<lo)continue;
                int original=order.IndexOf(block[0]);
                var candidates=Enumerable.Range(lo,hi-lo+1).OrderBy(j=>Math.Abs(j-original))
                    .Take(6).Concat(new[]{lo,hi}).Distinct();
                foreach(int position in candidates){
                    if(--budget<0)return;
                    var trial=new List<Band>(others);
                    trial.InsertRange(position,block);
                    long cost=estimate(trial);
                    if(cost<best){order.Clear();order.AddRange(trial);best=cost;}
                }
            }
        }
        void PairRows(List<Band> ordered){
            var reserved=new HashSet<Band>();
            // 1:1 transfer is safe only if each pair has the same throughput.
            foreach(var p in paths.Where(p=>!p.External&&!p.Finish&&p.Sources.Count==1&&p.Sinks.Count==1).ToArray()){
                var a=p.Sources[0].Row;var b=p.Sinks[0].Row;
                if(a.N.Kind>1||b.N.Kind>1||b.N.Recipe.In.Length>3||a.N.Recipe.In.Length>3||
                   a.N.Recipe.Out.Length>1||b.N.Recipe.Out.Length>1||p.Sinks[0].Spray||
                   reserved.Contains(a)||reserved.Contains(b)||
                   a.Jobs.Any(q=>q.FixedMachine!=a.Jobs[0].FixedMachine)||b.Jobs.Any(q=>q.FixedMachine!=b.Jobs[0].FixedMachine))continue;
                bool same=a.Jobs.Count==b.Jobs.Count;
                if(s.KeepOrder&&(!same||b.N.Recipe.In.Length!=1))continue;
                // The south face keeps the product and up to two other inputs.
                // Reserve those ports before attaching supplementary sorters.
                int slot=1;
                foreach(var r in b.Positions.Where(r=>!r.Out&&r!=p.Sinks[0])){
                    r.Port=slot++;r.Dy=-(2+r.Port);b.Bottom=Math.Max(b.Bottom,-r.Dy);
                }
                a.Bottom=2;b.Top=1;
                if(same){
                    a.Positions.Remove(p.Sources[0]);b.Positions.Remove(p.Sinks[0]);
                    joinsDirect.Add(p);
                }else{
                    // A pile sorter cannot share a drop/pick node with its
                    // opposite number, even on two distinct machine faces.
                    p.Sinks[0].Dy=2;p.Sinks[0].Port=a.Width>b.Width?1:2;
                    p.Sources[0].Shared=p.Sinks[0].Shared=true;
                    localTransfers.Add(p);
                }
                reserved.Add(a);reserved.Add(b);paths.Remove(p);
                ordered.Remove(a);ordered.Insert(ordered.IndexOf(b),a);
            }
            // Two facing half rows use the same belt cells and one coater per
            // material. The opposite port order keeps every arm within reach.
            foreach(var a in ordered.ToArray()){
                int total=a.Jobs.Count,n=(total+1)/2,k=a.N.Recipe.In.Length;
                if(reserved.Contains(a)||a.N.Kind>1||a.N.Recipe.Out.Length!=1||k>3||
                    n<2||s.KeepOrder&&(total%2!=0||k>2)||a.Jobs.Any(q=>q.FixedMachine!=a.Jobs[0].FixedMachine))continue;
                var exit=a.Positions.First(r=>r.Out);
                var path=paths.FirstOrDefault(p=>p.Sources.Contains(exit));
                if(path==null||path.Byproduct||s.KeepOrder&&!path.Finish||path.Sources.Count!=1)continue;
                var b=new Band{N=a.N,Jobs=a.Jobs.Skip(n).ToList(),Pitch=a.Pitch,Top=k+1,Bottom=2,Width=(total-n-1)*a.Pitch};
                // With all three inputs occupied, opposite far pickups
                // intersect even though the six belt nodes are distinct.
                // Shift the lower row one cell, then map the facing ports
                // so the two common columns each leave one cell of clearance.
                if(k==3){b.Offset=1;b.Width++;}
                a.Jobs=a.Jobs.Take(n).ToList();a.Width=(n-1)*a.Pitch;a.Top=2;a.Bottom=1;
                ordered.Insert(ordered.IndexOf(a)+1,b);rows.Add(b);
                exit.Dy=2;
                // Take the lower row's product from its facing side socket
                // to preserve the existing outlet tap and stretchable run.
                var other=new Route{Id=exit.Id,Row=b,Dy=-2,Port=b.Offset==0?0:2,Rate=exit.Rate*(total-n)/total,Out=true};
                exit.Rate-=other.Rate;
                path.Sources.Add(other);b.Positions.Add(other);
                foreach(var r in a.Positions.Where(r=>!r.Out)){
                    r.Dy=-r.Dy;
                    r.Twin=new Route{Id=r.Id,Shared=true,Row=b,Dy=3+k+r.Dy,Rate=r.Rate*(total-n)/total,
                        Port=k==3?2-r.Port:1-r.Port};
                    r.Rate-=r.Twin.Rate;
                    b.Positions.Add(r.Twin);
                }
                one.Paired++;
            }
        }
        // The greater producer count starts on the far side. At every pickup
        // the fraction of producers already passed is at least the fraction of
        // consumers already encountered. A single belt joins unequal rows.
        void LinkShared(Circuit path){
            var from=path.Sources[0];var to=path.Sinks[0];
            if(from.Y!=to.Y)throw new System.IO.InvalidDataException("共带排未对齐");
            var cells=new Dictionary<int,BlueprintBuilding>();
            int high=Math.Max(from.Row.Width,to.Row.Width)+2;
            int step=from.Row.Width>to.Row.Width?-1:1;
            var partings=Partings(from,to,step);
            BlueprintBuilding last=null;
            for(int x=step<0?high:-2;x>=-2&&x<=high;x+=step){
                last=FeedCell(last,x,from.Y);cells[x]=last;
                int next;
                if(partings.TryGetValue(x,out next)){last=null;x=next-step;}
            }
            Attach(from,cells);Attach(to,cells);
            one.Paired++;
        }
        // A sorter takes one of two goods that reach it together. The other
        // one fills the end of the belt and keeps the last producers from
        // working, so such a line stays below its rate for good. A belt that
        // ends at the sorter holds both. Returns the consumers a belt can end
        // at, because both sides make what they use, and where the next starts.
        Dictionary<int,int> Partings(Route from,Route to,int dir){
            var result=new Dictionary<int,int>();
            var stops=Stops(from,from.Row.N.Capacity/from.Row.N.Machines.Count)
                .Concat(Stops(to,-to.Rate/to.Row.Jobs.Count)).OrderBy(p=>p.Key*dir).ToArray();
            double made=0,used=0;
            double left=stops.Sum(p=>Math.Max(0,p.Value)),need=-stops.Sum(p=>Math.Min(0,p.Value));
            for(int i=0;i+1<stops.Length;i++){
                double rate=stops[i].Value;
                if(rate>0)made+=rate;else used-=rate;
                if(rate>0||stops[i+1].Value<0||made+1e-6<used||left-made+1e-6<need-used)continue;
                result.Add(stops[i].Key,stops[i+1].Key);
                left-=made;need-=used;made=used=0;
            }
            return result;
        }
        IEnumerable<KeyValuePair<int,double>> Stops(Route route,double each){
            var band=route.Row;
            for(int i=0;i<band.Units.Count;i++){
                var socket=Position(band,band.Units[i],route.Dy>0?0:2,route.Port);
                int levels=Math.Min(band.Layers,band.Jobs.Count-i*band.Layers);
                yield return new KeyValuePair<int,double>((int)Math.Round(socket.X),each*levels);
            }
        }
        void LinkRows(Circuit path){
            var a=path.Sources[0].Row;var b=path.Sinks[0].Row;
            for(int i=0;i<a.Units.Count;i++){
                double moved=0;
                for(int j=0;j<3&&moved+1e-6<path.Rate/a.Units.Count;j++){
                    int dx=new[]{0,-1,1}[j];
                    Arm(new End(a.Units[i],2,dx),new End(b.Units[i],0,-dx),path.Id);
                    var arm=parts.Last();
                    moved+=ArmTransport.Rate(s,arm);
                    one.Linked++;
                }
            }
        }
        static void TurnLine(BlueprintData bp){
            int width=bp.dragBoxSize_x,height=bp.dragBoxSize_y;
            foreach(var b in bp.buildings){
                float x=b.localOffset_x,x2=b.localOffset_x2;
                b.localOffset_x=b.localOffset_y;b.localOffset_x2=b.localOffset_y2;
                b.localOffset_y=width-1-x;b.localOffset_y2=width-1-x2;
                b.yaw=(b.yaw+90)%360;b.yaw2=(b.yaw2+90)%360;
            }
            bp.dragBoxSize_x=bp.areas[0].width=height;
            bp.dragBoxSize_y=bp.areas[0].height=width;
            bp.cursorOffset_x=height/2;bp.cursorOffset_y=width/2;
        }
        static void ReverseLine(BlueprintData bp){
            foreach(var b in bp.buildings){
                b.localOffset_x=bp.dragBoxSize_x-1-b.localOffset_x;b.localOffset_x2=bp.dragBoxSize_x-1-b.localOffset_x2;
                b.localOffset_y=bp.dragBoxSize_y-1-b.localOffset_y;b.localOffset_y2=bp.dragBoxSize_y-1-b.localOffset_y2;
                b.yaw=(b.yaw+180)%360;b.yaw2=(b.yaw2+180)%360;
            }
        }
    }
}
