using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Closed intervals on one endcap. A free port is a point interval.
        // Crossings are taken on the approach, never under a sorter or on
        // the bend. Distance is measured outward from the edge of the row.
        sealed class BusTrack {
            internal int Side,Low,High,Distance;
            internal bool Open,Makeup;
            internal readonly List<int> Bridges=new List<int>();
            internal float Deck(int y){
                return Bridges.Count==0?0:Math.Max(0,1-.5f*Bridges.Min(j=>Math.Abs(j-y)));
            }
            internal readonly Dictionary<int,int> FirstCross=new Dictionary<int,int>();
            internal bool Covers(int y){return Low<=y && y<=High;}
            internal float Height(int y,int distance){
                int start;
                if(!FirstCross.TryGetValue(y,out start))return 0;
                return .5f*Math.Max(0,Math.Min(2,Math.Min(distance-start+2,Distance-distance-1)));
            }
        }
        sealed class RibbonPath {
            internal Circuit Net;
            internal List<Ribbon> Runs;
            internal int Sign,Lock,Gate=-1;
        }
        List<BusTrack> matrixTracks;
        List<RibbonPath> circuits;
        bool matrixSpray;
        static int Alternate(int dir,int i){return (i&1)==0?dir:-dir;}
        int OrientationCost(RibbonPath path,int sign,List<BusTrack> allocated){
            int score=0;
            for(int i=0;i<path.Runs.Count;i++){
                var run=path.Runs[i];
                if(run.Taps.Count==0)continue;
                int lo=run.Taps.Min(t=>t.Row.Offset),hi=run.Taps.Max(t=>t.Row.Offset+t.Row.Width);
                int dir=Alternate(sign,i);
                if(i!=0 || path.Net.External)score+=dir>0?lo:matrixWidth-1-hi;
                if(i+1!=path.Runs.Count || path.Net.Finish)score+=dir>0?matrixWidth-1-hi:lo;
            }
            for(int i=0;i<path.Runs.Count-1;i++){
                int side=Alternate(sign,i),a=path.Runs[i].Y,b=path.Runs[i+1].Y;
                int lo=Math.Min(a,b),hi=Math.Max(a,b);
                foreach(var t in allocated.Where(k=>k.Side==side)){
                    if(t.Open){if(t.Low>=lo && t.Low<=hi)score+=6;}
                    else if(t.High>=lo && t.Low<=hi)score+=t.Covers(a)!=t.Covers(b)?10:1;
                }
            }
            foreach(var t in allocated.Where(k=>!k.Open)){
                if(path.Net.External && -sign==t.Side && t.Covers(path.Runs[0].Y))score+=6;
                if(path.Net.Finish && Alternate(sign,path.Runs.Count-1)==t.Side && t.Covers(path.Runs.Last().Y))score+=6;
            }
            return score;
        }
        // Greedily extract whole, mutually disjoint color classes before
        // computing ramps. A chain of overlaps no longer forces a tower of
        // tracks even when two colors can cover the entire projection.
        static IEnumerable<BusTrack> ColorTracks(BusTrack[] original){
            var pending=original.Where(t=>!t.Open && !t.Makeup).ToList();
            var free=pending.OrderBy(t=>t.Low).ThenBy(t=>t.High).ToList();
            var colors=new List<List<BusTrack>>();
            foreach(var t in free){
                var prior=colors.Where(c=>c.Last().High<t.Low).OrderByDescending(c=>c.Last().High).FirstOrDefault();
                if(prior==null){prior=new List<BusTrack>();colors.Add(prior);}
                prior.Add(t);
            }
            // Short intervals inside long ones do not require bridges.
            foreach(var c in colors.OrderBy(k=>k.Average(t=>t.High-t.Low)))
                foreach(var t in c)yield return t;
            foreach(var t in original.Where(v=>v.Open||v.Makeup))yield return t;
        }
        void MatrixBus(int variant){
            foreach(var c in paths){
                if(c.Sources.Any(t=>lateralExits.Contains(t)))continue;
                var rails=ribbons.Where(t=>t.Net==c && !t.Direct).ToArray();
                if(rails.Length==0)continue;
                var line=new RibbonPath{Net=c,Runs=new List<Ribbon>()};
                var order=rails.GroupBy(t=>t.Producer?0:t.Spray?2:1).OrderBy(g=>g.Key);
                foreach(var g in order){
                    var segment=g.OrderBy(r=>r.Y).ToList();
                    if(line.Runs.Count>0){
                        int previous=line.Runs.Last().Y;
                        if(Math.Abs(segment.Last().Y-previous)<Math.Abs(segment[0].Y-previous))segment.Reverse();
                    }else if((variant&2)!=0)segment.Reverse();
                    if(variant==FlowFanout && c.External && !segment[0].Producer)
                        segment.Reverse();
                    if(variant==FlowRecycle && segment.Count>1 && !segment[0].Producer){
                        // Let the consumer draining a by-product take its
                        // other inputs before competing downstream branches.
                        segment=segment.OrderByDescending(r=>r.Taps.Any(t=>t.Row.Positions.Any(
                            pin=>!pin.Out && matrixNet[pin].Byproduct)))
                            .ThenBy(r=>r.Taps.Sum(t=>t.Rate)).ToList();
                    }
                    line.Runs.AddRange(segment);
                }
                if(rails.Length==1 && rails[0].Producer && rails[0].Taps.Any(t=>!t.Out)){
                    var from=rails[0].Taps.Single(t=>t.Out).Row;
                    var to=rails[0].Taps.Single(t=>!t.Out).Row;
                    line.Lock=Math.Sign(2*(to.Offset-from.Offset)+to.Width-from.Width);
                }
                line.Gate=line.Runs.FindIndex(t=>t.Spray);
                if(line.Gate>=0){
                    matrixSpray=true;
                    line.Runs[line.Gate].Gate=true;
                    line.Lock=Alternate(1,line.Gate);
                }
                if(c.Trunk)line.Lock=Alternate(1,line.Runs.FindIndex(t=>!t.Producer));
                else if(c.External && InletPolicy.Kind(s,c.Id)!=InletKind.Belt)line.Lock=1;
                if(c.Finish){
                    int exit=s.Dock>0 && s.DockSide!=1 && s.Outlet==0?-1:1;
                    if(variant>=FlowFold && line.Gate>=0 && Alternate(line.Lock,line.Runs.Count-1)!=exit){
                        if(exit<0){
                            // A coated by-product can exit only to a west
                            // bank. Fold it back along the free outer edge.
                            int y=ribbons.Max(r=>r.Y)+1;
                            var tip=new Ribbon{Y=y,Net=c};
                            ribbons.Add(tip);line.Runs.Add(tip);
                        }else exit=-exit;
                    }
                    line.Lock=Alternate(exit,line.Runs.Count-1);
                }
                circuits.Add(line);
            }
            foreach(var p in circuits.OrderByDescending(k=>k.Lock!=0).ThenByDescending(k=>k.Runs.Count)){
                int east=OrientationCost(p,1,matrixTracks),west=OrientationCost(p,-1,matrixTracks);
                p.Sign=p.Lock!=0?p.Lock:east==west?(variant%2==0?1:-1):east<west?1:-1;
                for(int i=0;i<p.Runs.Count;i++){
                    var r=p.Runs[i];r.Direction=Alternate(p.Sign,i);
                    if(i==0 && p.Net.External && !p.Net.Trunk){
                        r.Before=new BusTrack{Side=-r.Direction,Low=r.Y,High=r.Y,Open=true};
                        matrixTracks.Add(r.Before);
                    }
                    if(i+1<p.Runs.Count){
                        var next=p.Runs[i+1];
                        r.After=next.Before=new BusTrack{Side=r.Direction,Low=Math.Min(r.Y,next.Y),High=Math.Max(r.Y,next.Y),Makeup=p.Net.Trunk && r.Producer && !next.Producer};
                        matrixTracks.Add(r.After);
                    }else if(p.Net.Finish){
                        r.After=new BusTrack{Side=r.Direction,Low=r.Y,High=r.Y,Open=true};
                        matrixTracks.Add(r.After);
                    }
                }
            }
            foreach(var r in lateralExits)matrixTracks.Add(new BusTrack{Side=s.Dock>0 && s.DockSide!=1?-1:1,Low=r.Row.Y,High=r.Row.Y,Open=true});
            foreach(int side in new[]{-1,1}){
                var colored=new List<BusTrack>();
                int clearance=matrixSpray && side<0?4:0;
                // Paint nested intervals inside-out. A color is reusable
                // once two projected intervals are disjoint.
                var pending=matrixTracks.Where(t=>t.Side==side).OrderBy(t=>t.Open).ThenBy(t=>t.Makeup).ThenBy(t=>t.High-t.Low).ThenBy(t=>t.Low).ToArray();
                if(variant>=8 && variant<18 || variant==FlowRecycle || variant==FlowOuter)pending=ColorTracks(pending).ToArray();
                if(variant>=FlowFold){
                    if((variant==FlowFold || variant==FlowFanout) && pending.Length>1)FitDenseEnd(pending,clearance);
                    else DenseEnd(pending,clearance);
                    colored.AddRange(pending.Where(t=>!t.Open));
                    pending=new BusTrack[0];
                }
                foreach(var t in pending){
                    int distance=clearance+1;
                    foreach(var inner in colored){
                        if(t.Low>inner.High || inner.Low>t.High)continue;
                        distance=Math.Max(distance,inner.Distance+1);
                        foreach(int y in new[]{t.Low,t.High}){
                            if(!inner.Covers(y))continue;
                            // If every crossing can be cleared vertically,
                            // one short bridge frees all its horizontal leads.
                            if(variant!=0 && inner.Bridges.Contains(y))continue;
                            int first;
                            if(!t.FirstCross.TryGetValue(y,out first) || inner.Distance<first)t.FirstCross[y]=inner.Distance;
                            distance=Math.Max(distance,inner.Distance+3);
                        }
                    }
                    if(t.FirstCross.Count>0){
                        int shift=Math.Max(0,clearance+2-t.FirstCross.Values.Min());
                        if(shift>0){
                            foreach(var inner in colored){
                                inner.Distance+=shift;
                                foreach(int y in inner.FirstCross.Keys.ToArray())inner.FirstCross[y]+=shift;
                            }
                            distance+=shift;
                            foreach(int y in t.FirstCross.Keys.ToArray())t.FirstCross[y]+=shift;
                        }
                    }
                    if(t.Makeup){
                        if(side>0 || t.Low==t.High)throw new InvalidOperationException("优先合流端口冲突");
                        distance=Math.Max(distance+2,colored.Select(k=>k.Distance+5).DefaultIfEmpty(0).Max());
                    }
                    t.Distance=distance;
                    if(!t.Open){
                        colored.Add(t);
                        if(variant!=0 && !t.Makeup && t.High-t.Low>=6){
                            foreach(var other in pending.Where(p=>p.Distance==0)){
                                foreach(int y in new[]{other.Low,other.High})
                                    if(y>=t.Low+3 && y<=t.High-3)t.Bridges.Add(y);
                            }
                            // A lead crossing two tracks must be entirely
                            // level or entirely raised at both projections.
                            t.Bridges.RemoveAll(y=>pending.Any(p=>p!=t && !p.Open && p.Covers(y) &&
                                y!=p.Low && y!=p.High));
                        }
                    }
                }
                var ports=matrixTracks.Where(t=>t.Side==side && t.Open).ToList();
                if(ports.Count==0)continue;
                int edge=Math.Max(ports.Max(p=>p.Distance),colored.Select(k=>k.Distance+(k.Makeup?3:1)).DefaultIfEmpty(1).Max());
                // A signed inlet, and the last machine pickup, must refer
                // to separate nodes. Tower leads need a level approach.
                if(s.Dock!=0 || s.Inlets!=null || s.Outlet!=0 || colored.Any(k=>k.Makeup))foreach(var p in ports)p.Distance=edge;
            }
        }
        int BusX(BusTrack t){return t.Side<0?-t.Distance:matrixWidth-1+t.Distance;}
        void MatrixBelts(int variant){
            foreach(var p in circuits){
                BlueprintBuilding last=null;
                var c=p.Net;
                c.Segments=p.Runs.Where(t=>t.Taps.Count>0).Select(t=>t.Taps[0]).ToList();
                foreach(var lane in p.Runs){
                    BlueprintBuilding start=null;
                    if(last!=null){
                        int y=(int)last.localOffset_y;
                        int step=Math.Sign(lane.Y-y);
                        for(int j=y+step;j!=lane.Y;j+=step)last=FeedCell(last,BusX(lane.Before),j,lane.Before.Deck(j));
                        if(lane.Before.Makeup){
                            int x=BusX(lane.Before);
                            var junction=JunctionAt(Splitter,x,lane.Y);
                            int face=step>0?2:0;
                            Port(junction,face,last);
                            junction.parameters[face]=1;junction.parameters[4]=1<<face;
                            var inlet=FeedCell(null,x-2,lane.Y);
                            inlet.parameters=new[]{c.Id,(int)Math.Ceiling(c.Rate-1e-7)};
                            Port(junction,3,FeedCell(inlet,x-1,lane.Y));
                            start=Port(junction,1);
                            last=start;
                            one.FeedSplitters++;
                        }
                    }
                    int dir=lane.Direction;
                    int begin=lane.Before!=null?BusX(lane.Before):dir==1?lane.Lo:lane.Hi;
                    int end=lane.After!=null?BusX(lane.After):dir==1?lane.Hi:lane.Lo;
                    if(lane.Taps.Count!=0 && (!matrixSpray || variant>=8 && !lane.Gate) && s.Dock==0 && s.Inlets==null && s.Outlet==0){
                        if(lane.Before!=null && lane.Before.Open && lane.Before.FirstCross.Count==0 && !matrixTracks.Any(t=>!t.Open && t.Side==-dir && t.Covers(lane.Y)))
                            begin=dir==1?lane.Lo-1:lane.Hi+1;
                        if(lane.After!=null && lane.After.Open && lane.After.FirstCross.Count==0 && !matrixTracks.Any(t=>!t.Open && t.Side==dir && t.Covers(lane.Y)))
                            end=dir==1?lane.Hi+1:lane.Lo-1;
                    }
                    if((end-begin)*dir<0)throw new InvalidOperationException("共带方向不可达");
                    if(begin==end)end+=dir;
                    var cells=new Dictionary<int,BlueprintBuilding>();
                    if(start!=null){cells.Add(begin+1,start);begin+=2;}
                    var partings=lane.Producer && lane.Taps.Any(t=>!t.Out)?
                        Partings(lane.Taps.Single(t=>t.Out),lane.Taps.Single(t=>!t.Out),dir):new Dictionary<int,int>();
                    for(int x=begin;;x+=dir){
                        int distance=x<0?-x:x-matrixWidth+1;
                        float z=0;
                        if(distance>0){
                            var t=(x<0)==(dir>0)?lane.Before:lane.After;
                            if(t!=null)z=t.Height(lane.Y,distance);
                        }
                        var b=FeedCell(last,x,lane.Y,z);
                        if(last==null && c.External && !c.Trunk)b.parameters=new[]{c.Id,(int)Math.Ceiling(c.Rate-1e-7)};
                        cells.Add(x,b);last=b;
                        if(x==end)break;
                        int next;
                        if(partings.TryGetValue(x,out next)){last=null;x=next-dir;}
                    }
                    if(lane.Gate)MatrixGate(-3,lane.Y,dir);
                    foreach(var tap in lane.Taps){
                        tap.Dir=dir;tap.Begin=begin;tap.End=end;
                        tap.Shared=lane.Taps.Count>1;
                        Attach(tap,cells);
                    }
                }
                if(c.Finish)RecordOutput(c,last);
            }
            foreach(var r in lateralExits){
                var b=r.Row;
                var port=matrixTracks.Single(t=>t.Open && t.Low==b.Y);
                BlueprintBuilding first=null,last=null;
                int firstX=b.Offset+port.Side*PadY(b.N.Kind);
                int length=Math.Max(1,port.Side*(BusX(port)-firstX));
                for(int j=0;j<=length;j++){
                    int x=firstX+j*port.Side;
                    last=FeedCell(last,x,b.Y,port.Height(b.Y,x<0?-x:x-matrixWidth+1));
                    if(first==null)first=last;
                }
                Arm(new End(b.Units[0],port.Side<0?3:1,0),new End(first,first.localOffset_x),r.Id);
                RecordOutput(matrixNet[r],last);
            }
        }
    }
}
