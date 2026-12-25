using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Test the original masks with the normal router before spending a
        // construction slot. Its session cache compares every pin and both
        // obstacle planes. A cache miss only costs a fresh identical route.
        sealed partial class PatchBoard {
            // A bounded congestion estimate, using the same pins, two decks
            // and indivisible ramps as production. Nothing is emitted.
            internal int RoughCost(int allowance,int heightLimit,int lengthLimit,out int hotX,out int hotY){
                int n=fixedCell.Length;
                used=new int[n];fee=new int[n];visits=new Visit[n];queue=new Item[Math.Min(n,256)];
                int[] cutsX=new int[width],cutsY=new int[height];
                hotX=hotY=-1;
                var order=links.OrderBy(g=>g.Target==0?Edge(g.Source):Estimate(g.Source,g.Target)).ToArray();
                int pressure=0;
                for(int pass=0;pass<2;pass++){
                    penalty=28+12*pass;
                    foreach(var gap in order){
                        if(pass>0 && !Contested(gap))continue;
                        Mark(gap,-1);gap.Cells.Clear();
                        if(!Find(gap))return int.MaxValue;
                        Mark(gap,1);
                    }
                    pressure=0;
                    for(int i=0;i<n;i++){
                        if(used[i]==0)continue;
                        fee[i]+=12*used[i];
                        if(used[i]<2)continue;
                        fee[i]+=36;
                        int load=(used[i]-1)*(used[i]-1);
                        pressure+=load;
                        cutsX[X(i)]+=load*(pass+1);
                        cutsY[Y(i)]+=load*(pass+1);
                    }
                    if(pressure==0)break;
                }
                if(pressure>0){
                    hotX=Array.IndexOf(cutsX,cutsX.Max());
                    hotY=Array.IndexOf(cutsY,cutsY.Max());
                }
                int pieces=0,roof=0;
                foreach(var gap in links)foreach(var p in gap.Cells){pieces++;if(p>=layer)roof++;}
                int narrow=Math.Min(height+3,width),wide=Math.Max(height+3,width);
                int over=Math.Max(0,narrow-heightLimit)+Math.Max(0,wide-lengthLimit+1);
                return 68*pressure+pieces*2+roof+4*Math.Max(0,pieces-allowance)+
                    39*over+width*height/6+Math.Max(0,width*height-lengthLimit*heightLimit)/3;
            }
        }

        static FoldSketch Probe(SupplyChain plan,Stock stock,FoldSketch q,int h,int longest,int belts,bool feedback){
            var g=PinModel(plan,stock,q);
            g.Sketch=q;
            PatchBoard board;
            var nets=g.PinShelves(out board);
            int rails=nets.Sum(m=>m.Tracks.Sum(t=>Math.Abs(t.Hi-t.Lo)+1))+g.parts.Count(p=>Stock.IsBelt(p.itemId));
            int x,y;
            int cost=board.RoughCost(belts-rails,h,longest,out x,out y);
            q.Score=cost==int.MaxValue?cost:cost+2*rails;
            if(!feedback || x<0)return null;
            // A conflict is a price on one cut, not a reason to enlarge the
            // entire factory. Move a bank, or stagger just the rows adjacent
            // to the busiest channel. Rebuild the mask from block anchors.
            var candidate=new FoldSketch{Width=q.Width,Height=q.Height,Spine=q.Spine,Mode=q.Mode,
                Pass=q.Pass,Priority=q.Priority,Coupled=true,Joint=q.Joint,X=(int[])q.X.Clone(),Y=(int[])q.Y.Clone()};
            bool column=g.ink && Math.Abs(x-q.Spine)<=7 || q.Height+3>=h;
            if(column){
                int cut=x<q.Spine?Math.Min(x,q.Spine-1):Math.Max(x,q.Spine+1);
                if(cut<q.Spine){
                    for(int i=0;i<q.X.Length;i++)if(q.X[i]>cut)candidate.X[i]++;
                    candidate.Spine++;
                }else{
                    for(int i=0;i<q.X.Length;i++)if(q.X[i]>=cut)candidate.X[i]++;
                }
                candidate.Width++;
            }else{
                for(int i=0;i<q.Y.Length;i++)if(q.Y[i]>=y)candidate.Y[i]++;
                candidate.Height++;
            }
            if(candidate.Width*candidate.Height>30000)return null;
            var check=PinModel(plan,stock,candidate);
            var blocks=check.PrepareShelves(true);
            check.boardWidth=candidate.Width;check.boardTop=candidate.Height;check.drugColumn=candidate.Spine;
            for(int i=0;i<blocks.Count;i++){blocks[i].X=candidate.X[i];blocks[i].Y=candidate.Y[i];}
            candidate.Key=check.FoldKey(blocks);
            return candidate;
        }

        // Preserve the order in which a shared belt in the measured plan
        // served its different recipes. The reference contributes no XY
        // positions. A splitter or fork without a clear sequence is ignored.
        internal sealed class FeedOrder {
            readonly Dictionary<int,Dictionary<int,int>> priority=new Dictionary<int,Dictionary<int,int>>();
            internal FeedOrder(BlueprintData reference){
                var taps=reference.buildings.Where(b=>Stock.IsArm(b.itemId) && b.inputObj!=null &&
                    Stock.IsBelt(b.inputObj.itemId) && b.outputObj!=null && b.outputObj.recipeId>0)
                    .GroupBy(b=>(int)b.filterId);
                foreach(var set in taps){
                    if(set.Key==0 || set.Select(a=>a.outputObj.recipeId).Distinct().Count()<2)continue;
                    var rank=new Dictionary<int,int>();
                    int end=-1;
                    foreach(var a in set){
                        int steps=0;
                        var b=a.inputObj;
                        while(b.outputObj!=null && Stock.IsBelt(b.outputObj.itemId) && steps<reference.buildings.Length){
                            b=b.outputObj;steps++;
                        }
                        if(steps>=reference.buildings.Length || end>=0 && end!=b.index){rank.Clear();break;}
                        end=b.index;
                        int old,key=a.outputObj.recipeId;
                        if(!rank.TryGetValue(key,out old)||steps>old)rank[key]=steps;
                    }
                    if(rank.Count>1)priority[set.Key]=rank;
                }
            }
            internal Dictionary<int,int> For(int id){
                Dictionary<int,int> index;return priority.TryGetValue(id,out index)?index:null;
            }
        }
        static bool ReplayTracks(NetRun n,FeedOrder original){
            if(original==null || n.Net.Trunk)return false;
            var rank=original.For(n.Net.Id);
            if(rank==null)return false;
            var tracks=n.Tracks;
            for(int i=0;i<tracks.Count;){
                var a=tracks[i].Tap;
                if(a==null || a.Out){i++;continue;}
                int end=i+1;
                while(end<tracks.Count && tracks[end].Tap!=null && !tracks[end].Tap.Out &&
                    tracks[end].Tap.Spray==a.Spray)end++;
                var sorted=tracks.GetRange(i,end-i).OrderByDescending(t=>{
                    int index;return rank.TryGetValue(t.Tap.Row.N.Recipe.Id,out index)?index:-1;
                }).ToArray();
                for(int p=0;p<sorted.Length;p++)tracks[i+p]=sorted[p];
                i=end;
            }
            n.Net.Segments=tracks.Where(t=>t.Tap!=null).Select(t=>t.Tap).ToList();
            return true;
        }
        sealed class FoldFeedback {
            internal int Tried, Clashes, Costly, Detour, Demand;
        }

        static Layout PinModel(SupplyChain plan,Stock original,FoldSketch input){
            var stock=original.Fresh();
            input.Configure(stock);
            var g=new Layout(stock){Joint=input.Joint,Refinement=input.Pass,Fit=RowFit.Slide,
                one=new ChainSheets(stock.Facilities),denseSmelting=true,routeFreeEnds=true};
            g.SelectLineBelt();
            g.targetSpan=input.Joint==null?g.ShelfSpan(plan):input.Joint.Span;
            g.Expand(plan,true);
            return g;
        }

        static bool Routable(SupplyChain plan,Stock original,FoldSketch input,int limit,FoldFeedback record){
            if(input.Joint==null)return true;
            try{
                var g=PinModel(plan,original,input);
                g.Sketch=input;
                PatchBoard board;
                var nets=g.PinShelves(out board);
                record.Tried++;
                try{board.Connect();}
                catch(InvalidOperationException){record.Clashes++;return false;}
                int pinned=0,links=0,estimate=0;
                foreach(var n in nets){
                    foreach(var t in n.Tracks){
                        pinned+=1+Math.Abs(t.Hi-t.Lo);
                        if(t.Lead==null)continue;
                        links+=t.Lead.Cells.Count;
                        estimate+=board.Estimate(t.Lead.Source,t.Lead.Target);
                    }
                    if(n.Exit!=null)links+=n.Exit.Cells.Count;
                }
                record.Demand+=estimate;
                record.Detour+=Math.Max(0,links-estimate);
                if(pinned+links>limit)record.Costly++;
                return true;
            }catch(InvalidOperationException){return false;}catch(InvalidDataException){return false;}
        }

        internal static IEnumerable<List<FoldSketch>> FoldChoices(SupplyChain plan,Stock stock,int w,int h,
            BlueprintData reference,int belts,bool coated,Func<bool> stop){
            var prior=Shortlist(plan,stock,w*h,coated,stop);
            var feedback=new FoldFeedback();
            var ready=new List<FoldSketch>();
            // Keep every routable incumbent. Only start a repair round if
            // none survived the original physical and production checks.
            foreach(var input in prior){
                if(stop())throw new OperationCanceledException();
                if(!Routable(plan,stock,input,belts,feedback))continue;
                ready.Add(input);
            }
            if(ready.Count>0)yield return ready;
            int spare=prior.Count-ready.Count;
            if(spare<1 || feedback.Clashes==0 || stock.WestBank)yield break;
            var alternatives=new Dictionary<string,FoldSketch>();
            var order=new FeedOrder(reference);
            for(int seed=0;seed<32;seed++){
                if(stop())throw new OperationCanceledException();
                try{
                    var q=Repack(plan,stock,w,h,belts,coated,feedback,seed,stop);
                    if(q==null || alternatives.ContainsKey(q.Key))continue;
                    q.Priority=order;
                    var shift=Probe(plan,stock,q,h,Math.Max(w,h),belts,seed%4==0);
                    if(q.Score!=int.MaxValue)alternatives.Add(q.Key,q);
                    if(shift!=null && !alternatives.ContainsKey(shift.Key)){
                        Probe(plan,stock,shift,h,Math.Max(w,h),belts,false);
                        if(shift.Score<q.Score)alternatives.Add(shift.Key,shift);
                    }
                }catch(InvalidOperationException){}catch(InvalidDataException){}
            }
            if(alternatives.Count>0)
                yield return alternatives.Values.OrderBy(x=>x.Score).ThenBy(x=>x.Key,StringComparer.Ordinal).Take(spare).ToList();
        }

        // A feed may visit many rows. A shortest order can snake in either
        // direction. Keep sources, uncoated consumers, the gate and coated
        // consumers separate; in particular no tap can jump across the gate.
        static int TrackLength(List<TapRun> list,Circuit c,PatchBoard board){
            int lo=0,hi=0,left=0,right=0;
            foreach(var t in list){
                int a=left==0?(c.External?board.Estimate(0,t.Lo):0):
                    Math.Min(lo+board.Estimate(left,t.Lo),hi+board.Estimate(right,t.Lo));
                int b=right==0?(c.External?board.Estimate(0,t.Hi):0):
                    Math.Min(lo+board.Estimate(left,t.Hi),hi+board.Estimate(right,t.Hi));
                left=t.Hi;right=t.Lo;
                lo=a;hi=t.Tap==null||t.Tap.Dir==1?1000000:b;
            }
            if(c.Finish){lo+=board.Estimate(left,0);hi+=board.Estimate(right,0);}
            return Math.Min(lo,hi);
        }

        static void OrderTracks(NetRun n,PatchBoard board){
            var tracks=n.Tracks;
            if(n.Net.Trunk || tracks.Count<2 || tracks.Count>32)return;
            int best=TrackLength(tracks,n.Net,board);
            for(int pass=0;pass<3;pass++){
                int from=-1,to=0;
                for(int i=0;i<tracks.Count-1;i++){
                    var a=tracks[i].Tap;
                    if(a==null)continue;
                    for(int j=i+1;j<tracks.Count;j++){
                        var b=tracks[j].Tap;
                        if(b==null || b.Out!=a.Out || b.Spray!=a.Spray)break;
                        tracks.Reverse(i,j-i+1);
                        int cost=TrackLength(tracks,n.Net,board);
                        tracks.Reverse(i,j-i+1);
                        if(cost<best){best=cost;from=i;to=j;}
                    }
                }
                if(from<0)break;
                tracks.Reverse(from,to-from+1);
            }
            n.Net.Segments=tracks.Where(t=>t.Tap!=null).Select(t=>t.Tap).ToList();
        }

        static FoldSketch Repack(SupplyChain plan,Stock original,int w,int h,int belts,bool spray,
            FoldFeedback feedback,int seed,Func<bool> stop){
            double side=Math.Sqrt(w*h);
            double across=Math.Max(side,Math.Max(w,h)-4);
            int width=(int)Math.Round(spray?
                (seed%4==0?.35*side:seed%4==1?.42*side:seed%4==2?.43*across:.53*across):
                (seed%3==0?.6:seed%3==1?.82:1)*side);
            var q=new FoldSketch{Mode=seed%3==0?4:-1,Coupled=true,Pass=spray?(seed%2==0?5:9):0,
                Joint=new JointInput(seed,Math.Max(10,width),spray&&seed%2==0,stop)};
            var g=PinModel(plan,original,q);
            var blocks=g.PrepareShelves(true);
            if(g.aligned || g.ink!=spray || blocks.Count<2 || blocks.Count>84)return null;
            var search=new PanelSearch(g,blocks,feedback,w,h,belts,seed);
            search.Run(g,seed,stop);
            q.Width=g.boardWidth;q.Height=g.boardTop;q.Spine=g.drugColumn;
            if(q.Width*q.Height>30000)return null;
            q.X=blocks.Select(b=>b.X).ToArray();q.Y=blocks.Select(b=>b.Y).ToArray();
            q.Key=g.FoldKey(blocks);
            return q;
        }

        // Compact geometry model. Each evaluation moves complete blocks,
        // estimates both directions of every tap and charges traffic through
        // the free rows on either side of the coating spine.
        sealed class PanelSearch {
            struct Tap {
                internal int Block,Start,End,Rise;
                internal bool Spray;
            }
            sealed class Net {
                internal Tap[] Ports;
                internal bool External,Finish;
                internal int Gate;
            }
            readonly Block[] blocks;
            readonly Net[] nets;
            readonly List<int>[] shelves;
            readonly int[] x,y,xBest,yBest,span,top;
            readonly int aisle,gutter,space,panels,spanGoal,minHeight,shortLimit,longLimit,budget;
            readonly int demand,congestion;
            readonly bool follow;
            int width,height,spine;
            int best=int.MaxValue;

            internal PanelSearch(Layout g,List<Block> items,FoldFeedback f,int w,int h,int belts,int seed){
                blocks=items.ToArray();
                int n=items.Count;
                panels=g.ink?2:1;
                bool busy=f.Clashes*2>=f.Tried;
                bool longRuns=f.Demand>0 && f.Detour>f.Demand/2;
                aisle=1+(seed/2)%2;
                gutter=busy?2+seed/4%3:2;
                space=g.ink?(busy?6:5)+seed/3%3:0;
                shortLimit=h;
                longLimit=Math.Max(w,h);
                budget=belts;
                demand=f.Costly>0||longRuns?4:2;
                congestion=busy?3:1;
                spanGoal=g.targetSpan;
                follow=g.Joint.FollowConsumer;
                minHeight=g.ink?g.coatCount*2+3:0;
                x=new int[n];y=new int[n];xBest=new int[n];yBest=new int[n];
                span=new int[panels];top=new int[panels];
                int count=Math.Max(2,(int)Math.Ceiling(items.Sum(b=>b.Width+gutter)/(double)(spanGoal+gutter)/panels));
                shelves=Enumerable.Range(0,(count+1)*panels).Select(i=>new List<int>()).ToArray();
                var owner=new Dictionary<Band,int>();
                for(int i=0;i<n;i++){
                    shelves[i%shelves.Length].Add(i);
                    foreach(var b in blocks[i].Stages)owner.Add(b,i);
                }
                nets=g.paths.Select(c=>{
                    var p=c.Sources.Concat(c.Sinks.OrderBy(r=>r.Spray)).Select(r=>{
                        var row=r.Row;
                        int offset=row.Offset;
                        if(r.Dy==0)offset+=3;
                        else offset+=(int)Math.Round(g.Position(row,new BlueprintBuilding(),r.Dy>0?0:2,r.Port).X);
                        return new Tap{Block=owner[row],Start=offset,End=offset+row.Width,Rise=r.Dy,Spray=r.Spray};
                    }).ToArray();
                    return new Net{Ports=p,External=c.External,Finish=c.Finish,Gate=Array.FindIndex(p,b=>b.Spray)};
                }).ToArray();
            }
            int Edge(int a,int b){return Math.Min(Math.Min(a,width-1-a),Math.Min(b,height-1-b));}
            int Score(){
                for(int p=0;p<panels;p++){
                    int level=1,w=0;
                    for(int k=p;k<shelves.Length;k+=panels){
                        var shelf=shelves[k];
                        if(shelf.Count==0)continue;
                        int down=0,up=0;
                        foreach(int a in shelf){
                            down=Math.Max(down,blocks[a].Bottom);up=Math.Max(up,blocks[a].Top);
                        }
                        level+=down;
                        int run=0;
                        foreach(int a in shelf){
                            x[a]=panels==1?run:p==0?-space-run-blocks[a].Width:space+1+run;
                            y[a]=level;
                            run+=blocks[a].Width+gutter;
                        }
                        w=Math.Max(w,run-gutter);
                        level+=up+1+aisle;
                    }
                    top[p]=level-aisle+1;span[p]=w;
                }
                spine=panels==1?1:span[0]+space+2;
                width=panels==1?span[0]+2:spine+space+span[1]+2;
                height=panels==1?top[0]:Math.Max(minHeight,Math.Max(top[0],top[1]));
                if(panels==2 && congestion>1){
                    for(int i=0;i<y.Length;i++){
                        int p=x[i]<0?0:1;
                        int room=height-top[p];
                        if(room>0)y[i]+=(room*y[i])/Math.Max(1,top[p]);
                    }
                }
                int wire=panels==1?0:minHeight,turns=0,pressure=0;
                foreach(var net in nets){
                    int prevL=0,prevR=0,prevY=0,l=0,r=0;
                    bool first=true;
                    var ports=net.Ports;
                    for(int i=0;i<ports.Length;i++){
                        var t=ports[i];
                        int a=x[t.Block]+t.Start+spine,b=x[t.Block]+t.End+spine,v=y[t.Block]+t.Rise;
                        if(i==net.Gate){
                            int sign=a<spine?-1:1;
                            int gy=follow||first?v:(v+prevY)/2;
                            gy=Math.Max(2,Math.Min(height-3,gy));
                            int from=spine-sign;
                            int lead=first?Edge(from,gy):Math.Min(l+Math.Abs(from-prevL),r+Math.Abs(from-prevR))+Math.Abs(prevY-gy);
                            if(!first && (prevL-spine)*sign>0)pressure+=12;
                            if(first && Math.Min(gy,height-1-gy)>space)pressure+=4;
                            wire+=5+lead;
                            prevL=prevR=spine+3*sign;prevY=gy;first=false;l=r=0;
                        }
                        int dy=Math.Abs(v-prevY);
                        int left=first?(net.External?Edge(b,v):0):Math.Min(l+Math.Abs(b-prevL),r+Math.Abs(b-prevR))+dy;
                        int right=first?(net.External?Edge(a,v):0):Math.Min(l+Math.Abs(a-prevL),r+Math.Abs(a-prevR))+dy;
                        if(!first && dy>0){
                            if(a!=prevL&&b!=prevR&&b!=prevL&&a!=prevR)turns++;
                            if(dy>2 && Math.Min(left,right)>dy+Math.Min(l,r)+3)pressure+=2;
                        }
                        wire+=b-a+1;
                        prevL=a;prevR=b;prevY=v;l=left;r=right;first=false;
                    }
                    wire+=Math.Min(l+(net.Finish?Edge(prevL,prevY):0),r+(net.Finish?Edge(prevR,prevY):0));
                }
                int wide=Math.Max(width,height),narrow=Math.Min(width,height);
                int excess=Math.Max(0,narrow-shortLimit)+Math.Max(0,wide-longLimit+1);
                return width*height/4+excess*39+Math.Abs(width-height)*3+
                    wire*demand+Math.Max(0,wire-budget)*4+pressure*congestion+turns*4;
            }

            internal void Run(Layout g,int seed,Func<bool> stop){
                var rand=new Random(seed*113+7);
                int rounds=Math.Min(4400,blocks.Length*164);
                int last=Score();
                for(int k=0;k<rounds;k++){
                    if((k&127)==0 && stop())throw new OperationCanceledException();
                    var a=shelves[rand.Next(shelves.Length)];
                    if(a.Count==0)continue;
                    var b=shelves[rand.Next(shelves.Length)];
                    int i=rand.Next(a.Count),v=a[i];
                    bool swap=b.Count>0 && rand.Next(2)==1;
                    if(!swap)a.RemoveAt(i);
                    int j=rand.Next(b.Count+(swap?0:1));
                    if(swap){a[i]=b[j];b[j]=v;}else b.Insert(j,v);
                    int cost=Score();
                    if(cost<best){
                        best=cost;g.boardWidth=width;g.boardTop=height;g.drugColumn=spine;
                        Array.Copy(x,xBest,x.Length);Array.Copy(y,yBest,y.Length);
                    }
                    double t=1-(double)k/rounds;
                    if(cost<=last || rand.NextDouble()<Math.Exp((last-cost)/(1+110*t*t)))last=cost;
                    else if(swap){b[j]=a[i];a[i]=v;}else{b.RemoveAt(j);a.Insert(i,v);}
                }
                for(int i=0;i<blocks.Length;i++){
                    blocks[i].X=xBest[i]+g.drugColumn;blocks[i].Y=yBest[i];
                }
            }
        }
    }
}
