using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // A ribbon is a straight run with any number of taps on either
        // face. The key is a capacity partition, not just the item id.
        sealed class Ribbon {
            internal Circuit Net;
            internal readonly List<Route> Taps=new List<Route>();
            internal int Y,Direction,Lo,Hi;
            internal bool Direct,Gate;
            internal bool Producer {get{return Taps.Any(p=>p.Out);}}
            internal bool Spray {get{return Taps.Any(p=>p.Spray);}}
            internal BusTrack Before,After;
            internal bool Accepts(Route r){
                if(r.Spray!=Spray)return false;
                if(r.Out==Producer && Taps.All(p=>p.Out==r.Out))return true;
                // Never pick up uncoated output on the way to its coater.
                return Net.Sinks.Count==1 && Net.Sources.Count==1 &&
                    !Net.Sinks[0].Spray && !Net.Finish && !Net.External;
            }
        }
        List<Ribbon> ribbons;
        List<Route> lateralExits;
        sealed class Faces {
            internal Ribbon[] South,North;
            internal Faces Previous;
            internal int Cost;
        }
        static Ribbon[] Side(List<Ribbon> rails,int mask,int bit){
            var side=new List<Ribbon>();
            for(int i=0;i<rails.Count;i++)if(((mask>>i)&1)==bit)side.Add(rails[i]);
            return side.ToArray();
        }
        static bool FitsFace(Ribbon[] face){
            return face.Length<=3 && face.SelectMany(r=>r.Taps).GroupBy(t=>t.Row).All(g=>g.Count()<=3);
        }
        // Each common rail saves one track and the two endcap bends.
        // A four-wide gap may have a common centre but no four-cell arm.
        static List<Ribbon> Boundary(Ribbon[] below,Ribbon[] above,bool bind,out int saving){
            saving=0;
            var l=new List<Ribbon>(below);
            var common=new List<Ribbon>();
            var r=new List<Ribbon>();
            foreach(var rail in above){
                var shared=l.FirstOrDefault(p=>p.Net==rail.Net && rail.Taps.All(p.Accepts));
                if(shared==null){r.Add(rail);continue;}
                l.Remove(shared);common.Add(shared);
                if(bind)shared.Taps.AddRange(rail.Taps);
                saving+=shared.Producer!=rail.Producer?16:12;
            }
            int count=l.Count+common.Count+r.Count;
            if(count>4 || common.Count>0 && Math.Max(l.Count,r.Count)+common.Count>3)return null;
            if(!bind)return l;
            return l.Concat(common).Concat(r.AsEnumerable().Reverse()).ToList();
        }
        void MatrixChannels(int variant){
            var empty=new Ribbon[0];
            var front=new List<Faces>{new Faces{North=empty,South=empty}};
            foreach(var row in matrixRows){
                foreach(var b in row.Bands){
                    foreach(var tap in b.Positions){
                        if(tap.Out && tap.Dy==0){lateralExits.Add(tap);continue;}
                        var net=matrixNet[tap];
                        var rail=row.Rails.FirstOrDefault(t=>t.Net==net && t.Accepts(tap));
                        if(rail==null){rail=new Ribbon{Net=net};row.Rails.Add(rail);}
                        rail.Taps.Add(tap);
                    }
                }
                if(row.Rails.Count>6)throw new InvalidOperationException("矩阵端口不足");
                if(variant==FlowFold || variant==FlowFanout){
                    var order=row.Rails.OrderBy(p=>variant==FlowFanout && p.Net.External?1:0)
                        .ThenByDescending(p=>p.Taps.Sum(t=>t.Rate)).ToArray();
                    row.Rails.Clear();row.Rails.AddRange(order);
                }
                var choices=new List<Faces>();
                for(int mask=0;mask<(1<<row.Rails.Count);mask++){
                    var up=Side(row.Rails,mask,1);var down=Side(row.Rails,mask,0);
                    if(!FitsFace(up)||!FitsFace(down))continue;
                    var candidate=new Faces{South=down,North=up,Cost=int.MaxValue};
                    int bias=Math.Abs(up.Length-down.Length);
                    if((variant&1)==1)bias+=down.Count(p=>p.Producer);
                    if(variant==FlowFold)bias+=up.Count(p=>p.Net.External)*2;
                    if(variant>=3){
                        if(matrixRows[0]==row)bias+=down.Count(p=>p.Spray)*3;
                        if(matrixRows.Last()==row)bias+=up.Count(p=>p.Spray)*3;
                    }
                    foreach(var previous in front){
                        int credit;
                        if(Boundary(previous.North,down,false,out credit)==null)continue;
                        int cost=previous.Cost-credit+bias;
                        if(variant>=2){
                            // Producer and coated consumer keep separate rails,
                            // but their endcap return can be one tile long.
                            foreach(var rail in previous.North)
                                foreach(var other in down)
                                    if(rail.Net==other.Net && rail.Spray!=other.Spray)cost-=8;
                        }
                        if(cost>=candidate.Cost)continue;
                        candidate.Cost=cost;candidate.Previous=previous;
                    }
                    if(candidate.Previous!=null)choices.Add(candidate);
                }
                if(choices.Count==0)throw new InvalidOperationException("走廊超过四轨");
                front=choices;
            }
            var states=new Stack<Faces>();
            for(var p=front.OrderBy(t=>t.Cost).First();p.Previous!=null;p=p.Previous)states.Push(p);
            int y=0;
            Ribbon[] prior=empty;
            for(int i=0;i<=matrixRows.Count;i++){
                var state=states.Count==0?null:states.Pop();
                int saved;
                var channel=Boundary(prior,state==null?empty:state.South,true,out saved);
                foreach(var rail in channel){
                    rail.Y=y++;ribbons.Add(rail);
                    if(variant%2==0 && channel.Count==1 && rail.Taps.Count==2 &&
                        rail.Taps[0].Out!=rail.Taps[1].Out){
                        var a=rail.Taps[0].Row;var b=rail.Taps[1].Row;
                        rail.Direct=a.N.Kind<2 && b.N.Kind<2 && a.Offset==b.Offset &&
                            a.Pitch==b.Pitch && a.Width==b.Width && a!=b;
                    }
                }
                if(state==null)break;
                var row=matrixRows[i];
                y+=row.South;
                foreach(var b in row.Bands)b.Y=y;
                y+=row.North+1;prior=state.North;
            }
            if(y>(variant>=FlowFold?948:156) || matrixWidth>948)throw new InvalidOperationException("矩阵超出可粘贴范围");
            foreach(var lane in ribbons)
                foreach(var tap in lane.Taps)tap.Dy=lane.Y-tap.Row.Y;
        }

        // Reserve a distinct physical socket and a distinct pickup column
        // for every overlapping arm. Fast materials prefer the near face.
        sealed class MatrixTapSpan {
            internal int X,Lo,Hi;
            internal double Socket;
        }
        bool MatrixSockets(Route[] taps,int index,List<MatrixTapSpan> used,int mask){
            if(index==taps.Length)return true;
            var tap=taps[index];var b=tap.Row;
            if(index>0 && taps[index-1].Row!=b)mask=0;
            int side=tap.Dy>0?0:2;
            var options=Enumerable.Range(0,b.N.Kind==3?4:3).Where(port=>(mask&(1<<port))==0);
            var lane=matrixRail[tap];
            if(lane.Producer && lane.Taps.Any(p=>!p.Out))
                options=options.OrderBy(port=>Position(b,b.Units[0],side,port).X*lane.Direction*(tap.Out?1:-1));
            else if(lane.Before==null && lane.After!=null || lane.Before!=null && lane.After==null)
                options=options.OrderBy(port=>Position(b,b.Units[0],side,port).X*lane.Direction*(lane.Before!=null?1:-1));
            foreach(int port in options){
                int saved=used.Count;
                bool ok=true;
                foreach(var m in b.Units){
                    var pos=Position(b,m,side,port);
                    int x=(int)Math.Round(pos.X),lo=Math.Min(b.Y,lane.Y),hi=Math.Max(b.Y,lane.Y);
                    if(Math.Abs(pos.Y-lane.Y)>3.48 || Math.Abs(pos.Y-lane.Y)<.9 ||
                        used.Any(u=>(u.X==x || Math.Abs(u.Socket-pos.X)<.55) && u.Lo<=hi && u.Hi>=lo)){ok=false;break;}
                    used.Add(new MatrixTapSpan{X=x,Lo=lo,Hi=hi,Socket=pos.X});
                }
                tap.Port=port;
                if(ok && MatrixSockets(taps,index+1,used,mask|(1<<port)))return true;
                used.RemoveRange(saved,used.Count-saved);
            }
            return false;
        }
        Dictionary<Route,Ribbon> matrixRail;
        void MatrixTaps(int variant){
            foreach(var r in ribbons)foreach(var t in r.Taps)matrixRail.Add(t,r);
            for(int i=0;i<=matrixRows.Count;i++){
                var used=new List<MatrixTapSpan>();
                var combined=new List<Route>();
                for(int j=0;j<2;j++){
                    int k=i-1+j;
                    if(k<0 || k>=matrixRows.Count)continue;
                    foreach(var b in matrixRows[k].Bands){
                        var taps=b.Positions.Where(t=>j==0?t.Dy>0:t.Dy<0)
                            .OrderByDescending(t=>Math.Abs(t.Dy)).ToArray();
                        if(variant>=FlowFold)combined.AddRange(taps);
                        else if(!MatrixSockets(taps,0,used,0))throw new InvalidOperationException("相向分拣器没有独立落点");
                    }
                }
                if(combined.Count!=0 && !MatrixSockets(combined.ToArray(),0,used,0))throw new InvalidOperationException("走廊两面分拣器冲突");
            }
            foreach(var lane in ribbons){
                if(lane.Taps.Count==0)continue;
                if(lane.Direct){
                    var a=lane.Taps.First(t=>t.Out).Row;var b=lane.Taps.First(t=>!t.Out).Row;
                    int side=a.Y<b.Y?0:2;
                    for(int i=0;i<a.Units.Count;i++){
                        Arm(Position(a,a.Units[i],side,0),Position(b,b.Units[i],2-side,0),a.N.Id);
                        one.Linked++;
                    }
                    continue;
                }
                lane.Lo=int.MaxValue;lane.Hi=int.MinValue;
                foreach(var t in lane.Taps){
                    var b=t.Row;
                    int side=t.Dy>0?0:2;
                    lane.Lo=Math.Min(lane.Lo,(int)Math.Round(Position(b,b.Units.First(),side,t.Port).X));
                    lane.Hi=Math.Max(lane.Hi,(int)Math.Round(Position(b,b.Units.Last(),side,t.Port).X));
                }
                // A shared buffer in the forecast cannot establish physical
                // reachability. Check both ends against the actual belt order.
                if(lane.Producer && lane.Taps.Any(t=>!t.Out)){
                    var a=lane.Taps.Single(t=>t.Out);
                    var b=lane.Taps.Single(t=>!t.Out);
                    Func<Route,int[]> columns=t=>t.Row.Units.Select(m=>lane.Direction*
                        (int)Math.Round(Position(t.Row,m,t.Dy>0?0:2,t.Port).X)).ToArray();
                    var supply=columns(a);var demand=columns(b);
                    if(supply.Min()>=demand.Min() || supply.Max()>=demand.Max())
                        throw new InvalidOperationException("共带存在逆向取料");
                }
                if(lane.Taps.Count>1)one.Paired++;
            }
        }
    }
}
