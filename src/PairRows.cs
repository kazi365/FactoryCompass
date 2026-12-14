using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    internal sealed partial class Layout {
        readonly List<Circuit> joinsDirect=new List<Circuit>();
        void PairRows(List<Band> ordered){
            var reserved=new HashSet<Band>();
            // 1:1 transfer is safe only if each pair has the same throughput.
            foreach(var p in paths.Where(p=>!p.External&&!p.Finish&&p.Sources.Count==1&&p.Sinks.Count==1).ToArray()){
                var a=p.Sources[0].Row;var b=p.Sinks[0].Row;
                if(a.N.Kind>1||b.N.Kind>1||b.N.Recipe.In.Length!=1||a.N.Recipe.In.Length>3||
                   a.N.Recipe.Out.Length>1||b.N.Recipe.Out.Length>1||p.Sinks[0].Spray||
                   reserved.Contains(a)||reserved.Contains(b)||a.Jobs.Count!=b.Jobs.Count||
                   a.Jobs.Any(q=>q.FixedMachine!=a.Jobs[0].FixedMachine)||b.Jobs.Any(q=>q.FixedMachine!=b.Jobs[0].FixedMachine))continue;
                a.Bottom=2;b.Top=1;
                a.Positions.Remove(p.Sources[0]);b.Positions.Remove(p.Sinks[0]);
                reserved.Add(a);reserved.Add(b);paths.Remove(p);joinsDirect.Add(p);
                ordered.Remove(a);ordered.Insert(ordered.IndexOf(b),a);
            }
            // Two facing half rows use the same belt cells and one coater per
            // material. The opposite port order keeps every arm within reach.
            foreach(var a in ordered.ToArray()){
                int n=a.Jobs.Count/2,k=a.N.Recipe.In.Length;
                if(reserved.Contains(a)||a.N.Kind>1||a.N.Recipe.Out.Length!=1||k>2||
                    n<2||a.Jobs.Count%2!=0||a.Jobs.Any(q=>q.FixedMachine!=a.Jobs[0].FixedMachine))continue;
                var exit=a.Positions.First(r=>r.Out);
                var path=paths.FirstOrDefault(p=>p.Sources.Contains(exit));
                if(path==null||!path.Finish||path.Sources.Count!=1)continue;
                var b=new Band{N=a.N,Jobs=a.Jobs.Skip(n).ToList(),Pitch=a.Pitch,Top=k+1,Bottom=2,Width=(n-1)*a.Pitch};
                a.Jobs=a.Jobs.Take(n).ToList();a.Width=b.Width;a.Top=2;a.Bottom=1;
                ordered.Insert(ordered.IndexOf(a)+1,b);rows.Add(b);
                exit.Dy=2;exit.Rate/=2;
                var other=new Route{Id=exit.Id,Row=b,Dy=-2,Rate=exit.Rate,Out=true};
                path.Sources.Add(other);b.Positions.Add(other);
                foreach(var r in a.Positions.Where(r=>!r.Out)){
                    r.Dy=-r.Dy;r.Rate/=2;
                    r.Twin=new Route{Id=r.Id,Shared=true,Row=b,Dy=3+k+r.Dy,Rate=r.Rate,Port=k==1?1:1-r.Port};
                    b.Positions.Add(r.Twin);
                }
                one.Paired++;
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
