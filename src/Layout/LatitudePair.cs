using System;
using System.Collections.Generic;

namespace FactoryCompass {
    // A footprint in metres, in the directions of its own place: centre and
    // half size to the east and to the north, then where it begins and ends.
    internal struct LatitudeBox {
        internal double E,N,W,H,Low,High;
    }

    // Two parts of a plan a fixed number of cells apart. Off the equator the
    // meridians close in: the parts come closer, and they turn against each
    // other, so their corners meet before their sides do. The answer depends
    // on the row alone, and one plan repeats the same few pairs many times.
    internal sealed class LatitudePair {
        internal enum Rule {Bodies,Belt,Apart,Step}
        // The game reads belts as balls of this size.
        internal const double Ball=.23;
        // Bodies that touch count as hit. Leave half a centimetre.
        const double Slack=.005;
        readonly Rule rule;
        readonly LatitudeBox a,b;
        readonly double fraction,dx,dy,limit;
        readonly int segments,far;
        readonly sbyte[] known;
        // Broken even on the equator, where the plan was drawn: the numbers
        // here are too coarse for it, so it must not decide the latitude.
        internal readonly bool Odd;
        internal int Number;
        internal Rule Kind {get{return rule;}}

        // Rows count from the equator, the first part stands on row + fraction.
        // limit: the least distance, or the longest one squared for a step.
        internal LatitudePair(Rule rule,LatitudeBox a,LatitudeBox b,double fraction,double dx,double dy,double limit,int segments){
            this.rule=rule;this.a=a;this.b=b;this.fraction=fraction;this.dx=dx;this.dy=dy;this.limit=limit;this.segments=segments;
            far=segments*5/4+2;known=new sbyte[2*far+1];
            Odd=!Holds(-fraction-dy*.5,segments*5);
        }
        internal bool Holds(int row,int around){
            int k=row+far;
            if(k<0||k>=known.Length)return false;
            if(known[k]==0)known[k]=(sbyte)(Holds((double)row,around)?1:-1);
            return known[k]>0;
        }
        bool Holds(double row,int around){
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
            double angle=turn*Math.Sin((south+north)*.5),c=Math.Cos(angle),s=Math.Sin(angle),side=Math.Abs(s);
            x+=b.E*c-b.N*s-a.E;y+=b.E*s+b.N*c-a.N;
            double u=x*c+y*s,v=y*c-x*s;
            return Math.Abs(x)>=a.W+b.W*c+b.H*side+Slack||Math.Abs(y)>=a.H+b.H*c+b.W*side+Slack||
                Math.Abs(u)>=b.W+a.W*c+a.H*side+Slack||Math.Abs(v)>=b.H+a.H*c+a.W*side+Slack;
        }
    }
}
