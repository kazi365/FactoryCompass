using System;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Candidate shelf order only. Actual footprints, belt paths, power and
        // page bounds are still built and checked by the regular pipeline.
        sealed class FoldRows {
            struct Pin {
                internal Block Owner;
                internal int Offset, Rise;
                internal int X { get { return Owner.X+Offset; } }
                internal int Y { get { return Owner.Y+Rise; } }
            }
            struct Wire {
                internal Pin From,To;
            }
            readonly List<Block>[] rows;
            readonly int[] widths;
            const int Edge=1,Spacing=1;
            readonly List<Wire> wires=new List<Wire>();
            readonly List<Pin> ends=new List<Pin>();
            int width,height;
            readonly int[] skyline;
            internal FoldRows(Layout layout,List<Block> blocks,int seed) {
                // Estimate the number of lanes from the real blocks, then
                // explore both sides of the square-envelope estimate.
                int span=blocks.Sum(b=>b.Width+Spacing);
                skyline=new int[span];
                int near=Math.Max(2,(int)Math.Sqrt(span/blocks.Average(b=>b.Height)));
                int count=Math.Min(blocks.Count,near+seed%2);
                rows=Enumerable.Range(0,count).Select(i=>new List<Block>()).ToArray();
                widths=new int[count];
                var owner=new Dictionary<Band,Block>();
                int k=0;
                foreach(var b in blocks.OrderByDescending(z=>z.Height)){
                    rows[k++*count/blocks.Count].Add(b);
                    foreach(var r in b.Stages)owner[r]=b;
                }
                foreach(var c in layout.paths){
                    Pin prev=default(Pin);
                    foreach(var tap in c.Sources.Concat(c.Sinks)){
                        var b=tap.Row;
                        var mark=new Pin{Owner=owner[b],Offset=b.Offset+b.Width/2+(tap.Dy==0?3:0),Rise=tap.Dy};
                        if(prev.Owner!=null)wires.Add(new Wire{From=prev,To=mark});
                        else if(c.External)ends.Add(mark);
                        prev=mark;
                    }
                    if(c.Finish&&prev.Owner!=null)ends.Add(prev);
                }
            }
            int Score(){
                width=0;height=0;
                for(int i=0;i<rows.Length;i++){
                    int x=0;
                    foreach(var b in rows[i])x+=b.Width+Spacing;
                    widths[i]=x-Spacing;
                    width=Math.Max(width,widths[i]);
                }
                Array.Clear(skyline,0,width);
                for(int i=0;i<rows.Length;i++){
                    int left=(width-widths[i])/2;
                    foreach(var b in rows[i]){
                        int top=0;
                        for(int x=left;x<left+b.Width;x++)top=Math.Max(top,skyline[x]);
                        b.X=left+Edge;b.Y=top+b.Bottom+Edge;
                        top+=b.Height;
                        height=Math.Max(height,top);
                        for(int x=left;x<left+b.Width;x++)skyline[x]=top;
                        left+=b.Width+Spacing;
                    }
                }
                width+=2*Edge;height+=2*Edge;
                // The estimate is only for shortlisting. Real wire lengths,
                // vertical transitions and all feeds are checked after routing.
                int cost=width*height+4*Math.Abs(width-height);
                foreach(var p in ends)cost+=7*Math.Min(Math.Min(p.X,width-1-p.X),Math.Min(p.Y,height-1-p.Y));
                foreach(var w in wires)cost+=6*(Math.Abs(w.From.X-w.To.X)+Math.Abs(w.From.Y-w.To.Y));
                return cost;
            }
            internal void Place(Layout layout,List<Block> blocks,int seed){
                // Each restart uses the same neighbourhood and cooling
                // schedule. No product, recipe, or saved geometry is consulted.
                var rand=new Random(seed*37+1);
                var sx=new int[blocks.Count];
                var sy=new int[blocks.Count];
                int last=Score(),best=last;
                layout.boardWidth=width;layout.boardTop=height;
                for(int k=0;k<blocks.Count;k++){sx[k]=blocks[k].X;sy[k]=blocks[k].Y;}
                int limit=blocks.Count*180;
                for(int round=0;round<limit;round++){
                    if(round%128==0&&layout.Joint.Stop())throw new OperationCanceledException();
                    var a=rows[rand.Next(rows.Length)];
                    var b=rows[rand.Next(rows.Length)];
                    if(a.Count==0)continue;
                    int i=rand.Next(a.Count);
                    var block=a[i];
                    bool swap=b.Count>0&&rand.Next(2)==1;
                    if(!swap)a.RemoveAt(i);
                    int j=rand.Next(b.Count+(swap?0:1));
                    if(swap){a[i]=b[j];b[j]=block;}else b.Insert(j,block);
                    int score=Score();
                    if(score<best){
                        best=score;layout.boardWidth=width;layout.boardTop=height;
                        for(int k=0;k<blocks.Count;k++){sx[k]=blocks[k].X;sy[k]=blocks[k].Y;}
                    }
                    double t=1-round/(double)limit;
                    if(score<=last||rand.NextDouble()<Math.Exp((last-score)/(1+130*t*t)))last=score;
                    else if(swap){b[j]=a[i];a[i]=block;}
                    else{b.RemoveAt(j);a.Insert(i,block);}
                }
                for(int k=0;k<blocks.Count;k++){blocks[k].X=sx[k];blocks[k].Y=sy[k];}
            }
        }
    }
}
