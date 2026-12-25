using System;
using System.Linq;
using System.Text;
using System.IO;
using System.Collections.Generic;

namespace FactoryCompass {
    internal sealed partial class Layout {
        internal FoldSketch Sketch;

        // This object carries row anchors only. It contains no game buildings,
        // routes, grid objects, belt grades, power positions or station sockets.
        internal sealed class FoldSketch {
            internal JointInput Joint;
            internal int Pass, Mode, Width, Height, Spine;
            internal int[] X,Y;
            internal string Key;
            internal int Score;
            internal bool Coupled;
            internal FeedOrder Priority;
            internal void Configure(Stock stock){
                stock.FoldPorts=true;
                stock.FoldLinks=Mode>=0&&Mode<3 ? 0 : int.MaxValue;
                stock.TightShelves=Mode!=0;
                stock.Shelves=Mode<0?4:new[]{4,6,2,4,3}[Mode];
            }
        }

        void RestoreFold(List<Block> blocks){
            if(blocks.Count!=Sketch.X.Length)
                throw new InvalidOperationException("折行工序分组已改变");
            boardWidth=Sketch.Width;boardTop=Sketch.Height;drugColumn=Sketch.Spine;
            for(int i=0;i<blocks.Count;i++){
                blocks[i].X=Sketch.X[i];blocks[i].Y=Sketch.Y[i];
            }
            if(FoldKey(blocks)!=Sketch.Key)
                throw new InvalidOperationException("折行端口与原工序不匹配");
        }

        string FoldKey(List<Block> blocks){
            var buf=new StringBuilder();
            buf.Append(boardWidth).Append('/').Append(boardTop).Append('/').Append(drugColumn);
            // Include stage offsets, not just the bounding rectangle. Two
            // same-size layouts can order the consumers very differently.
            foreach(var b in blocks){
                foreach(var row in b.Stages)
                    buf.Append('|').Append(row.OrderIndex).Append(',').Append(row.N.Id)
                        .Append(',').Append(b.X+row.Offset).Append(',').Append(b.Y)
                        .Append(',').Append(row.Width);
            }
            return buf.ToString();
        }

        // A cut through the coating spine has much less free capacity
        // than a cut through empty floor.  Count demand for each column and
        // row of the sketch, without committing any cells or running A*.
        sealed class Cuts {
            readonly int[] x,y,px,py;
            internal int Wire,Turns;
            internal Cuts(int width,int height){
                x=new int[width];y=new int[height];
                px=new int[width];py=new int[height];
            }
            internal void Stamp(Block b){
                for(int i=b.X;i<b.X+b.Width;i++)px[i]+=b.Height-1;
                for(int i=b.Y-b.Bottom;i<=b.Y+b.Top;i++)py[i]+=b.Width;
            }
            internal void Add(int u,int v,int a,int b){
                if(u!=a && v!=b)Turns++;
                Wire+=Math.Abs(u-a)+Math.Abs(v-b);
                for(int i=Math.Max(0,Math.Min(u,a));i<Math.Min(x.Length,Math.Max(u,a));i++)x[i]++;
                for(int i=Math.Max(0,Math.Min(v,b));i<Math.Min(y.Length,Math.Max(v,b));i++)y[i]++;
            }
            internal void Edge(int a,int b){
                int d=Math.Min(Math.Min(a,x.Length-1-a),Math.Min(b,y.Length-1-b));
                if(d==a)Add(a,b,0,b);
                else if(d==b)Add(a,b,a,0);
                else if(d==x.Length-1-a)Add(a,b,x.Length-1,b);
                else Add(a,b,a,y.Length-1);
            }
            static int Pressure(int[] flow,int[] taken,int width){
                int sum=0;
                for(int i=0;i<flow.Length;i++){
                    int free=Math.Max(1,width-taken[i]/2);
                    sum+=flow[i]*flow[i]*16/free;
                }
                return sum;
            }
            internal int Cost {get{return Pressure(x,px,y.Length)+Pressure(y,py,x.Length);}}
        }

        int SprayedEstimate(List<Block> blocks){
            var cuts=new Cuts(boardWidth,boardTop);
            foreach(var b in blocks){
                cuts.Stamp(b);
                foreach(var row in b.Stages){row.Y=b.Y;row.Offset+=b.X;}
            }
            var gates=new Dictionary<Circuit,int>();
            int last=0;
            foreach(var c in paths.Where(c=>c.Sinks.Any(p=>p.Spray)).OrderBy(GateTarget)){
                last=Math.Min(boardTop-1-2*(coatCount-gates.Count),Math.Max(last+2,(int)Math.Round(GateTarget(c))));
                gates.Add(c,last);
            }
            foreach(var c in paths){
                int x=-1,y=0;
                bool paint=false;
                foreach(var p in c.Sources.Concat(c.Sinks.OrderBy(q=>q.Spray))){
                    if(!paint&&p.Spray){
                        int sign=c.Sinks.Where(r=>r.Spray).Average(r=>r.Row.Offset)<drugColumn?-1:1;
                        int start=drugColumn-sign;
                        if(x>=0)cuts.Add(x,y,start,gates[c]);else cuts.Edge(start,gates[c]);
                        x=drugColumn+3*sign;y=gates[c];paint=true;
                    }
                    int a=p.Row.Offset,b=a+p.Row.Width,ty=p.Y;
                    if(x>=0?Math.Abs(x-b)<Math.Abs(x-a):a>boardWidth-1-b){int n=a;a=b;b=n;}
                    if(x>=0)cuts.Add(x,y,a,ty);else if(c.External)cuts.Edge(a,ty);
                    cuts.Add(a,ty,b,ty);
                    x=b;y=ty;
                }
                if(c.Finish&&x>=0)cuts.Edge(x,y);
            }
            return boardWidth*boardTop+6*cuts.Wire+cuts.Cost+12*cuts.Turns;
        }

        int EstimateFold(List<Block> blocks){
            int span=boardWidth,depth=boardTop;
            var owner=new Dictionary<Band,Block>();
            foreach(var b in blocks)foreach(var r in b.Stages)owner[r]=b;
            int internalRun=0,access=0;
            foreach(var c in paths){
                int x=-1,y=0;
                bool painted=false;
                foreach(var t in c.Sources.Concat(c.Sinks.OrderBy(a=>a.Spray))){
                    var b=owner[t.Row];
                    int tx=b.X+t.Row.Offset+t.Row.Width/2+(t.Dy==0?3:0);
                    int ty=b.Y+t.Dy;
                    if(t.Spray && !painted){
                        // The coating gate is on the shared spine. Count both
                        // legs even when two consumers sit on the same panel.
                        if(x>=0)internalRun+=Math.Abs(x-drugColumn)+Math.Abs(y-ty);
                        else access+=Math.Min(ty,depth-1-ty);
                        x=drugColumn;y=ty;painted=true;
                    }
                    if(x>=0)internalRun+=Math.Abs(tx-x)+Math.Abs(ty-y);
                    else if(c.External)access+=Math.Min(Math.Min(tx,span-1-tx),Math.Min(ty,depth-1-ty));
                    x=tx;y=ty;
                }
                if(c.Finish&&x>=0)access+=Math.Min(Math.Min(x,span-1-x),Math.Min(y,depth-1-y));
            }
            return span*depth+4*Math.Abs(span-depth)+7*access+6*internalRun;
        }

        static FoldSketch Outline(SupplyChain plan, Stock original,int seed,int span,bool coated,Func<bool> stop){
            var input=new FoldSketch{Mode=seed<0?-1-seed:-1};
            if(seed>=0){
                // Test narrow and broad panels around the measured envelope.
                // The spray spine uses the same gate spacing as ProcessPages.
                int width=coated?Math.Max(10,(int)Math.Round((.32+.05*(seed%6))*span)):span;
                input.Pass=coated?(seed%2==0?5:9):0;
                input.Joint=new JointInput(seed,width,coated&&seed%2==0,stop);
            }
            var layout=PinModel(plan,original,input);
            var blocks=layout.PrepareShelves();
            input.Width=layout.boardWidth;input.Height=layout.boardTop;input.Spine=layout.drugColumn;
            if(input.Width*input.Height>30000)return null;
            input.X=blocks.Select(b=>b.X).ToArray();
            input.Y=blocks.Select(b=>b.Y).ToArray();
            input.Key=layout.FoldKey(blocks);
            input.Score=coated && input.Joint!=null ? layout.SprayedEstimate(blocks) : layout.EstimateFold(blocks);
            return input;
        }

        internal static List<FoldSketch> Shortlist(SupplyChain plan,Stock stock,int area,bool coated,Func<bool> stop){
            int span=Math.Max(12,(int)Math.Ceiling(Math.Sqrt(area)));
            var unique=new Dictionary<string,FoldSketch>();
            // Plain shelves can also use the original direct-link templates.
            // Coated pages require the two panels and their shared spray gate.
            for(int seed=coated?0:-5;seed<96;seed++){
                if(stop())throw new OperationCanceledException();
                try{
                    var sketch=Outline(plan,stock,seed,span,coated,stop);
                    if(sketch==null)continue;
                    FoldSketch prior;
                    if(!unique.TryGetValue(sketch.Key,out prior)||prior.Score>sketch.Score)
                        unique[sketch.Key]=sketch;
                }catch(InvalidOperationException){}catch(InvalidDataException){}
            }
            const int budget=12;
            var ranked=unique.Values.OrderBy(p=>p.Score).ThenBy(p=>p.Key,StringComparer.Ordinal);
            if(!coated)return ranked.Take(budget).ToList();
            // Small panels tend to win on wire estimates but often saturate
            // the same corridor. Give each panel width a chance; redistribute
            // spare slots when two shapes collapse to an identical sketch.
            return ranked.GroupBy(p=>p.Joint.Span)
                .SelectMany(group=>group.Select((p,i)=>new{Sketch=p,Rank=i}))
                .OrderBy(x=>x.Rank).ThenBy(x=>x.Sketch.Score)
                .ThenBy(x=>x.Sketch.Key,StringComparer.Ordinal)
                .Take(budget).Select(x=>x.Sketch).ToList();
        }
    }
}
