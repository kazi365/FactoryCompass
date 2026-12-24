using System;
using System.Collections.Generic;

namespace FactoryCompass {
    // A footprint in metres, in the directions of its own place: centre and
    // half size to the east and to the north, then where it begins and ends.
    internal struct LatitudeBox {
        internal double E,N,W,H,Low,High;
    }

    // A sorter as the game lays it. Both ends start on the grid, then an end
    // at a machine moves to the socket, and the end on a belt follows it
    // sideways. Offsets count from the sorter's own start: cells for places
    // on the grid, metres for sockets.
    internal struct LatitudeArm {
        internal double X,Y,Ax,Ay,Asx,Asy,Bx,By,Bsx,Bsy;
        internal bool BeltA,BeltB,LongA,LongB;
        internal int Face;
        // Half the width of its box, and what the game adds to half the
        // length. At a belt it reaches further.
        internal const double Wide=.26;
        const double Over=-.385,Belt=.35;
        static readonly int[] east={0,1,0,-1},north={1,0,-1,0};

        // The ground around the first sorter, in metres to the east and north.
        struct Ground {
            internal double South,Line,Turn,Radius,Sin,Cos;
            internal void At(double x,double y,out double e,out double n,out double c,out double s){
                double north=South+y*Line,turn=x*Turn;
                e=Radius*Math.Cos(north)*Math.Sin(turn);
                n=Radius*(Math.Sin(north)*Cos-Math.Cos(north)*Sin*Math.Cos(turn));
                double angle=turn*Math.Sin((north+South)*.5);
                c=Math.Cos(angle);s=Math.Sin(angle);
            }
        }
        struct Bar {internal double E,N,Ze,Zn,Half;}
        Bar Lay(Ground ground,double x,double y){
            double ae,an,be,bn,ac,asn,bc,bs,e,n,c,s;
            ground.At(x,y,out ae,out an,out ac,out asn);
            ground.At(x+X,y+Y,out be,out bn,out bc,out bs);
            int fe=east[Face],fn=north[Face];
            if(!BeltA){
                ground.At(x+Ax,y+Ay,out e,out n,out c,out s);
                double me=e+Asx*c-Asy*s-ae,mn=n+Asx*s+Asy*c-an;
                ae+=me;an+=mn;
                if(BeltB&&!LongB){double de=fe*bc-fn*bs,dn=fe*bs+fn*bc,t=me*de+mn*dn;be+=me-de*t;bn+=mn-dn*t;}
            }
            if(!BeltB){
                ground.At(x+Bx,y+By,out e,out n,out c,out s);
                double me=e+Bsx*c-Bsy*s-be,mn=n+Bsx*s+Bsy*c-bn;
                be+=me;bn+=mn;
                if(BeltA&&!LongA){double de=fe*ac-fn*asn,dn=fe*asn+fn*ac,t=me*de+mn*dn;ae+=me-de*t;an+=mn-dn*t;}
            }
            double ze=be-ae,zn=bn-an,length=Math.Sqrt(ze*ze+zn*zn);
            if(length<1e-6){ze=fe;zn=fn;length=1;}
            ze/=length;zn/=length;
            double move=(BeltB?Belt:0)-(BeltA?Belt:0),half=length*.5+Over+(BeltA?Belt:0)+(BeltB?Belt:0);
            return new Bar{E=(ae+be)*.5+ze*move,N=(an+bn)*.5+zn*move,Ze=ze,Zn=zn,Half=Math.Max(.1,half)};
        }
        // Whether two sorters pass each other, the second one dx, dy cells away.
        internal static bool Clear(LatitudeArm a,LatitudeArm b,double row,double dx,double dy,int around,int segments){
            double line=2*Math.PI/(segments*5),south=row*line;
            var ground=new Ground{South=south,Line=line,Turn=2*Math.PI/around,Radius=Latitude.Row/line,Sin=Math.Sin(south),Cos=Math.Cos(south)};
            Bar p=a.Lay(ground,0,0),q=b.Lay(ground,dx,dy);
            double e=q.E-p.E,n=q.N-p.N,cos=Math.Abs(p.Ze*q.Ze+p.Zn*q.Zn),sin=Math.Abs(p.Ze*q.Zn-p.Zn*q.Ze);
            return Math.Abs(e*p.Ze+n*p.Zn)>p.Half+q.Half*cos+Wide*sin||Math.Abs(e*p.Zn-n*p.Ze)>Wide+q.Half*sin+Wide*cos||
                Math.Abs(e*q.Ze+n*q.Zn)>q.Half+p.Half*cos+Wide*sin||Math.Abs(e*q.Zn-n*q.Ze)>Wide+p.Half*sin+Wide*cos;
        }
    }

    // Two parts of a plan a fixed number of cells apart. Off the equator the
    // meridians close in: the parts come closer, and they turn against each
    // other, so their corners meet before their sides do. The answer depends
    // on the row alone, and one plan repeats the same few pairs many times.
    internal sealed class LatitudePair {
        internal enum Rule {Bodies,Belt,Apart,Step,Arms}
        // The game reads belts as balls of this size.
        internal const double Ball=.23;
        // Left free between bodies that only just pass each other.
        const double Slack=.004;
        readonly Rule rule;
        readonly LatitudeBox a,b;
        readonly double fraction,dx,dy,limit;
        readonly int segments,far;
        readonly sbyte[] known;
        readonly LatitudeArm first,second;
        internal int Number;
        internal Rule Kind {get{return rule;}}

        // Rows count from the equator, the first part stands on row + fraction.
        // limit: the least distance, or the longest one squared for a step.
        internal LatitudePair(Rule rule,LatitudeBox a,LatitudeBox b,double fraction,double dx,double dy,double limit,int segments){
            this.rule=rule;this.a=a;this.b=b;this.fraction=fraction;this.dx=dx;this.dy=dy;this.limit=limit;this.segments=segments;
            far=segments*5/4+2;known=new sbyte[2*far+1];
        }
        internal LatitudePair(LatitudeArm first,LatitudeArm second,double fraction,double dx,double dy,int segments){
            rule=Rule.Arms;this.first=first;this.second=second;this.fraction=fraction;this.dx=dx;this.dy=dy;this.segments=segments;
            far=segments*5/4+2;known=new sbyte[2*far+1];
        }
        internal bool Holds(int row,int around){
            int k=row+far;
            if(k<0||k>=known.Length)return false;
            if(known[k]==0)known[k]=(sbyte)(Holds((double)row,around)?1:-1);
            return known[k]>0;
        }
        bool Holds(double row,int around){
            if(rule==Rule.Arms)return LatitudeArm.Clear(first,second,row+fraction,dx,dy,around,segments);
            double line=2*Math.PI/(segments*5),radius=Latitude.Row/line;
            double south=(row+fraction)*line,north=(row+fraction+dy)*line,turn=dx*2*Math.PI/around;
            // The second part seen from the first, on the ground around it.
            double x=radius*Math.Cos(north)*Math.Sin(turn);
            double y=radius*(Math.Sin(north)*Math.Cos(south)-Math.Cos(north)*Math.Sin(south)*Math.Cos(turn));
            if(rule==Rule.Apart||rule==Rule.Step){
                double sink=radius*(1-Math.Sin(north)*Math.Sin(south)-Math.Cos(north)*Math.Cos(south)*Math.Cos(turn));
                double square=x*x+y*y+sink*sink;
                return rule==Rule.Apart?square>=limit*limit:square<=limit;
            }
            if(rule==Rule.Belt){
                double e=Math.Max(0,Math.Abs(x-a.E)-a.W),n=Math.Max(0,Math.Abs(y-a.N)-a.H);
                return e*e+n*n>(Ball+Slack)*(Ball+Slack);
            }
            // Bodies stand upright on a ball: they come closer below the
            // ground, where some begin, and part above it.
            double lean=1+Math.Max(a.Low,b.Low)/radius;x*=lean;y*=lean;
            double angle=turn*Math.Sin((south+north)*.5),c=Math.Cos(angle),s=Math.Sin(angle),side=Math.Abs(s);
            x+=b.E*c-b.N*s-a.E;y+=b.E*s+b.N*c-a.N;
            double u=x*c+y*s,v=y*c-x*s;
            return Math.Abs(x)>=a.W+b.W*c+b.H*side+Slack||Math.Abs(y)>=a.H+b.H*c+b.W*side+Slack||
                Math.Abs(u)>=b.W+a.W*c+a.H*side+Slack||Math.Abs(v)>=b.H+a.H*c+a.W*side+Slack;
        }
    }
}
