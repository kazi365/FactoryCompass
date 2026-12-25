using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    internal sealed partial class Layout {
        internal sealed class JointInput {
            internal readonly int Seed,Span;
            internal readonly bool FollowConsumer;
            internal bool WideEnds,TightEnds,Budgeted;
            internal readonly Func<bool> Stop;
            internal JointInput(int seed,int span,bool followConsumer,Func<bool> stop){
                Seed=seed;Span=span;FollowConsumer=followConsumer;Stop=stop;
            }
        }
        internal JointInput Joint;

        // An optional input ordering for a joint process. Estimate the lengths of
        // links between real taps, including one crossing of the spray spine per
        // coated net. No route or building is committed by the ordering pass.
        struct Seam {
            internal int A,B,Dy;
            internal bool Gate;
        }
        sealed class BatchOrder {
            readonly Block[] blocks;
            readonly List<int>[] lanes;
            readonly int[] px,py,span,high;
            readonly Seam[] links;
            readonly int gutter,aisle,space,margin,goal,areaBudget;
            readonly bool ink;
            int width,height,centre;
            internal BatchOrder(Layout layout,List<Block> items,int seed){
                blocks=items.ToArray();
                int n=items.Count;
                ink=layout.ink;
                // Dense fan-in needs a longer flat lead on both sides of
                // the coating ports and an extra track at the row ends.
                bool wide=layout.Joint!=null && layout.Joint.WideEnds;
                bool tight=layout.Joint!=null && layout.Joint.TightEnds;
                areaBudget=layout.Joint!=null && layout.Joint.Budgeted?layout.MaxArea:0;
                space=ink?(tight?5:(wide?7:5)+seed%3):0;
                margin=layout.paths.Any(c=>c.Trunk)?4:2;
                gutter=wide?4:3;
                aisle=wide || !tight && seed%4==3?2:1;
                goal=layout.targetSpan;
                px=new int[n];py=new int[n];
                var owner=new Dictionary<Band,int>();
                for(int i=0;i<n;i++)foreach(var r in blocks[i].Stages)owner[r]=i;
                var seams=new List<Seam>();
                foreach(var net in layout.paths){
                    Route prior=null;
                    foreach(var r in net.Sources.Concat(net.Sinks.OrderBy(t=>t.Spray))){
                        if(prior!=null || net.External)
                            seams.Add(new Seam{A=prior==null?-1:owner[prior.Row],B=owner[r.Row],
                                Gate=r.Spray&&(prior==null || !prior.Spray),Dy=(prior==null?0:prior.Dy)-r.Dy});
                        prior=r;
                    }
                    if(net.Finish && prior!=null)seams.Add(new Seam{A=-1,B=owner[prior.Row]});
                }
                links=seams.ToArray();
                int across=ink?2:1;
                int count=Math.Max(1,(int)Math.Ceiling(items.Sum(b=>b.Width+gutter)/(double)(goal+gutter)/across));
                lanes=Enumerable.Range(0,(count+1)*across).Select(i=>new List<int>()).ToArray();
                span=new int[across];high=new int[across];
                for(int i=0;i<n;i++)lanes[i%lanes.Length].Add(i);
            }
            int Score(int top){
                int max=0;
                for(int p=0;p<span.Length;p++){
                    int h=1,w=0;
                    for(int k=p;k<lanes.Length;k+=span.Length){
                        var row=lanes[k];
                        if(row.Count==0)continue;
                        int down=0,up=0;
                        foreach(int b in row){
                            down=Math.Max(down,blocks[b].Bottom);up=Math.Max(up,blocks[b].Top);
                        }
                        h+=down;
                        int x=0;
                        foreach(int b in row){
                            px[b]=p==0&&ink?-space-x-blocks[b].Width:space+x+(ink?1:0);
                            py[b]=h;
                            x+=blocks[b].Width+gutter;
                        }
                        w=Math.Max(w,x-gutter);h+=up+1+aisle;
                    }
                    span[p]=w;high[p]=h+1-aisle;
                    max+=Math.Max(0,w-goal);
                }
                centre=ink?margin+span[0]+space:margin;
                width=centre+(ink?space+1+span[1]:span[0])+1;
                height=Math.Max(top,Math.Max(high[0],ink?high[1]:0));
                // Include the western station approach before committing
                // rows. The final mounted footprint still has to pass the
                // exact area, tower clearance and site checks.
                int cost=areaBudget>0?(width+9)*height/3+max*10+Math.Max(0,(width+8)*height-areaBudget):
                    (width+6)*height/3+max*10;
                foreach(var e in links){
                    int b=e.B,a=e.A;
                    int dx=px[b]*2+blocks[b].Width;
                    int x=a<0?-centre*2:px[a]*2+blocks[a].Width;
                    int d=(e.Gate?Math.Abs(x)+Math.Abs(dx):Math.Abs(x-dx))/2;
                    if(a>=0)d+=Math.Abs(py[a]-py[b]+e.Dy);
                    if(e.Gate && (dx<0)==(x<0))d+=26;
                    if(a>=0 && !e.Gate && (dx<0)!=(x<0))d+=22;
                    cost+=d;
                }
                return cost;
            }
            internal void Arrange(Layout layout,int seed){
                int top=layout.coatCount*2+3;
                int score=Score(top),best=int.MaxValue;
                var random=new Random(seed*37+1);
                // Deterministic bounded annealing. Candidate quality is measured by
                // the normal placement, simulation and page gates after routing.
                int budget=Math.Min(22000,blocks.Length*650);
                for(int i=0;i<budget;i++){
                    if((i&255)==0 && layout.Joint.Stop())throw new OperationCanceledException();
                    int a=random.Next(lanes.Length),b=random.Next(lanes.Length);
                    var src=lanes[a];var dst=lanes[b];
                    if(src.Count==0)continue;
                    int k=random.Next(src.Count),v=src[k];
                    bool swap=dst.Count>0 && random.Next(2)==0;
                    if(!swap)src.RemoveAt(k);
                    int j=random.Next(dst.Count+(swap?0:1));
                    if(swap){src[k]=dst[j];dst[j]=v;}else dst.Insert(j,v);
                    int next=Score(top);
                    if(next<best){
                        best=next;
                        layout.boardWidth=width;layout.boardTop=height;layout.drugColumn=centre;
                        for(int t=0;t<blocks.Length;t++){
                            blocks[t].X=px[t]+centre;blocks[t].Y=py[t];
                        }
                    }
                    double temp=(double)(budget-i)/budget;
                    if(next<=score || random.NextDouble()<Math.Exp((score-next)/(1+74*temp*temp)))
                        score=next;
                    else if(swap){dst[j]=src[k];src[k]=v;}
                    else {dst.RemoveAt(j);src.Insert(k,v);}
                }
            }
        }
    }
}
