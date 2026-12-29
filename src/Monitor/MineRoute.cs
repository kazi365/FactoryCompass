using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // The veins that straight belts leave over. For each of them one more
    // machine is put down, and its ore finds its own way round everything that
    // stands there: onto a belt with room, or out of the field by itself.
    internal sealed partial class MineSearch {
        const int MostMended=20;
        // Metres of detour that are better than one more belt out of the field.
        const float NewBelt=15;
        // Metres in front of an outlet that stay free for the player.
        // Keep the outlet corridor free through the entire routing grid.
        const float Ahead=22;
        static readonly int[] StepX={0,1,1,1,0,-1,-1,-1},StepZ={1,1,0,-1,-1,-1,0,1};
        // The ground round the field in cells of a metre, seen along the belts.
        sealed class Net {
            internal int W,H;
            internal float X,Z,Edge;
            internal MineSpot[] Spots;
            internal float[] Lifts;
            internal bool[] Shut,Busy;
            // Whether a belt can run from a cell in each of four directions:
            // 0 not looked at yet, 1 yes, 2 no.
            internal byte[] Open;
            internal int At(int x,int z){return z*W+x;}
        }
        // Where a way can end: beside a piece of belt, or outside of the field.
        struct End {
            internal MineTrack Track;
            internal int Node;
            internal bool Left;
            internal Vector2 Way;
        }
        // The ways from every cell, one for each direction the ore arrives in.
        sealed class Ways {
            internal int[] Cost,Next;
            internal readonly List<End> Ends=new List<End>();
        }
        struct Leaving {
            internal Stand Stand;
            internal Ways Ways;
            internal int State,Cost;
        }
        // What is laid already.
        sealed class Built {
            internal readonly List<MineBox> Machines=new List<MineBox>(),Hops=new List<MineBox>();
            internal readonly List<Vector2> Pieces=new List<Vector2>();
            internal readonly Dictionary<MineTrack,int> First=new Dictionary<MineTrack,int>(),Load=new Dictionary<MineTrack,int>();
            internal readonly HashSet<string> Taken=new HashSet<string>();
        }

        Net Survey(Field f){
            var ore=targets.Select(v=>Flat(f.Frame,v.At)).ToArray();
            var net=new Net{X=ore.Min(p=>p.x)-16,Z=ore.Min(p=>p.y)-16,Edge=ore.Max(p=>p.y)+1.5f};
            net.W=(int)(ore.Max(p=>p.x)+16-net.X)+1;net.H=(int)(net.Edge+20-net.Z)+1;
            int n=net.W*net.H;
            net.Spots=new MineSpot[n];net.Lifts=new float[n];net.Shut=new bool[n];net.Busy=new bool[n];net.Open=new byte[n*4];
            for(int z=0;z<net.H;z++)for(int x=0;x<net.W;x++){
                int i=net.At(x,z);
                net.Spots[i]=Along(f.Frame,net.X+x,net.Z+z,0,1);
                net.Lifts[i]=ground.Lift(net.Spots[i]);
                net.Shut[i]=net.Lifts[i]<0||!ground.Passes(net.Spots[i],net.Lifts[i]);
            }
            return net;
        }
        bool Runs(Net net,int from,int step){
            int to=from+StepX[step]+StepZ[step]*net.W;
            // The way back is the same.
            int slot=(step<4?from:to)*4+(step&3);
            if(net.Open[slot]==0)net.Open[slot]=(byte)(ground.Passes(High(net.Spots[from],net.Lifts[from]),High(net.Spots[to],net.Lifts[to]))?1:2);
            return net.Open[slot]==1;
        }
        Built Standing(Field f,List<Choice> picks){
            var b=new Built();
            foreach(var p in picks){
                var feed=p.Feed;var t=feed.Track;
                b.Machines.AddRange(p.Boxes);b.Hops.AddRange(feed.Hops.Select(Padded));
                for(int i=0;i<feed.Spots.Length;i++)Pave(b,f,feed.Spots[i].At,i+1<feed.Spots.Length?feed.Spots[i+1].At:t.Spots[feed.Node].At);
                int node;b.First[t]=b.First.TryGetValue(t,out node)?Math.Min(node,feed.Node):feed.Node;
                int load;b.Load.TryGetValue(t,out load);b.Load[t]=load+p.Load;
                b.Taken.Add(b.First.Keys.ToList().IndexOf(t)+(feed.Head?"":feed.Left?"L":"R")+feed.Node);
            }
            foreach(var x in b.First){
                var t=x.Key;
                for(int i=x.Value;i<t.End;i++){
                    b.Hops.Add(Padded(MineGround.Hop(High(t.Spots[i],t.Lifts[i]),High(t.Spots[i+1],t.Lifts[i+1]))));
                    Pave(b,f,t.Spots[i].At,t.Spots[i+1].At);
                }
                // The place where the player goes on.
                var end=t.Spots[t.End];var on=end.At+end.Forward*Ahead;
                b.Hops.Add(Exit(end));Pave(b,f,end.At,on);
            }
            return b;
        }
        // Keep a swept belt clear at both ends, also on sharp turns.
        static MineBox Padded(MineBox hop){
            hop.Half.z+=.24f;
            return hop;
        }
        static void Pave(Built b,Field f,Vector3 from,Vector3 to){
            Vector2 p=Flat(f.Frame,from),q=Flat(f.Frame,to);
            int parts=Math.Max(1,(int)Math.Ceiling((q-p).magnitude/.4f));
            for(int i=0;i<=parts;i++)b.Pieces.Add(p+(q-p)*((float)i/parts));
        }
        static void Mark(Net net,Built b,Field f){
            Array.Clear(net.Busy,0,net.Busy.Length);
            foreach(var p in b.Pieces)
                for(int z=Math.Max(0,(int)(p.y-net.Z)-1);z<=Math.Min(net.H-1,(int)(p.y-net.Z)+2);z++)
                    for(int x=Math.Max(0,(int)(p.x-net.X)-1);x<=Math.Min(net.W-1,(int)(p.x-net.X)+2);x++)
                        if((new Vector2(net.X+x,net.Z+z)-p).sqrMagnitude<Lane*Lane)net.Busy[net.At(x,z)]=true;
            foreach(var m in b.Machines){
                var c=Flat(f.Frame,m.At);int r=(int)Math.Ceiling(m.Round)+1;
                for(int z=Math.Max(0,(int)(c.y-net.Z)-r);z<=Math.Min(net.H-1,(int)(c.y-net.Z)+r);z++)
                    for(int x=Math.Max(0,(int)(c.x-net.X)-r);x<=Math.Min(net.W-1,(int)(c.x-net.X)+r);x++){
                        int i=net.At(x,z);
                        if(!net.Busy[i]&&m.Near(MineGround.Ball(net.Spots[i],net.Lifts[i]),MineGround.BeltBall+.1f))net.Busy[i]=true;
                    }
            }
        }
        // From the ends back to every cell. A way turns by 45 degrees at most
        // from one piece to the next.
        Ways Trace(Net net,Built b,Field f,int load,bool joinOnly=false){
            int n=net.W*net.H*8;
            var w=new Ways{Cost=new int[n],Next=new int[n]};
            for(int i=0;i<n;i++)w.Cost[i]=int.MaxValue;
            // Costs are small whole numbers, so a row of lists is enough to
            // take the cheapest first.
            var queue=new List<List<int>>();
            Action<int,int,int> put=(state,cost,next)=>{
                if(cost>=w.Cost[state])return;
                w.Cost[state]=cost;w.Next[state]=next;
                while(queue.Count<=cost)queue.Add(null);
                if(queue[cost]==null)queue[cost]=new List<int>();
                queue[cost].Add(state);
            };
            int number=-1;
            foreach(var x in b.First){
                number++;
                var t=x.Key;
                if(b.Load[t]+load>slots)continue;
                for(int node=x.Value;node<t.End;node++){
                    var at=Flat(f.Frame,t.Spots[node].At);var on=(Flat(f.Frame,t.Spots[node+1].At)-at).normalized;
                    int cx=(int)Math.Round(at.x-net.X),cz=(int)Math.Round(at.y-net.Z);
                    for(int z=Math.Max(0,cz-2);z<=Math.Min(net.H-1,cz+2);z++)for(int a=Math.Max(0,cx-2);a<=Math.Min(net.W-1,cx+2);a++){
                        int i=net.At(a,z);
                        if(net.Shut[i]||net.Busy[i])continue;
                        var way=at-new Vector2(net.X+a,net.Z+z);float length=way.magnitude;
                        // CargoTraffic.AlterBeltConnections: closer than 45
                        // degrees to the belt it would come in from behind.
                        if(length>1.9f||Math.Abs(Vector2.Dot(way/length,on))>.68f)continue;
                        bool left=on.x*way.y-on.y*way.x<0;
                        if(b.Taken.Contains(number+(left?"L":"R")+node))continue;
                        w.Ends.Add(new End{Track=t,Node=node,Left=left,Way=way/length});
                        for(int d=0;d<8;d++)if(Vector2.Dot(Toward(d),way/length)>.7f)put(i*8+d,(int)(length*10),-w.Ends.Count);
                    }
                }
            }
            if(!joinOnly&&b.First.Count<MostMended)for(int z=Math.Max(0,(int)Math.Ceiling(net.Edge-net.Z));z<net.H-10;z++)for(int a=0;a<net.W;a++){
                int i=net.At(a,z);bool open=net.Lifts[i]<.001f&&f.Outside(new Vector2(net.X+a,net.Z+z));
                for(int k=0;open&&k<10;k++){int j=i+k*net.W;open=!net.Busy[j]&&(k>3||!net.Shut[j]&&Runs(net,j,0));}
                if(!open||b.Machines.Any(m=>MineBox.Meet(Exit(net.Spots[i]),m,.2f)))continue;
                w.Ends.Add(new End{Way=new Vector2(0,1)});
                foreach(int d in new[]{0,1,7})put(i*8+d,(int)(NewBelt*10),-w.Ends.Count);
            }
            for(int cost=0;cost<queue.Count;cost++){
                if(queue[cost]==null)continue;
                for(int k=0;k<queue[cost].Count;k++){
                    int state=queue[cost][k];
                    if(w.Cost[state]!=cost)continue;
                    int cell=state/8,d=state&7,x=cell%net.W-StepX[d],z=cell/net.W-StepZ[d];
                    if(x<0||z<0||x>=net.W||z>=net.H)continue;
                    int from=net.At(x,z);
                    if(net.Shut[from]||net.Busy[from]||!Runs(net,from,d))continue;
                    int step=((d&1)==0?10:14)+(int)(Math.Abs(net.Lifts[from]-net.Lifts[cell])*10);
                    for(int turn=-1;turn<=1;turn++)put(from*8+((d+turn+8)&7),cost+step+(turn==0?0:2),state);
                }
                queue[cost]=null;
            }
            return w;
        }
        static MineBox Exit(MineSpot s){
            var box=MineGround.Hop(s.At,s.At+s.Forward*Ahead);
            box.At+=s.Up*.3f;box.Half.x=.36f;box.Half.y=.5f;
            return box;
        }
        static Vector2 Toward(int step){return new Vector2(StepX[step],StepZ[step]).normalized;}
        // The cheapest way from the outlet of a machine, or -1.
        static int Leave(Net net,Ways w,Stand s,out int cost){
            int best=-1;cost=int.MaxValue;
            int cx=(int)Math.Round(s.X-net.X),cz=(int)Math.Round(s.Z-net.Z);
            for(int z=Math.Max(0,cz-2);z<=Math.Min(net.H-1,cz+2);z++)for(int x=Math.Max(0,cx-2);x<=Math.Min(net.W-1,cx+2);x++){
                float dx=net.X+x-s.X,dz=net.Z+z-s.Z,length=(float)Math.Sqrt(dx*dx+dz*dz);
                if(length<.8f||length>1.9f||(dx*s.Fx+dz*s.Fz)/length<.7f)continue;
                for(int d=0;d<8;d++){
                    int state=net.At(x,z)*8+d;
                    if(w.Cost[state]==int.MaxValue||Vector2.Dot(Toward(d),new Vector2(dx,dz)/length)<.9f)continue;
                    int all=w.Cost[state]+(int)(length*10);
                    if(all<cost){cost=all;best=state;}
                }
            }
            return best;
        }
        // The machine with its way, or null when that does not fit after all.
        Choice Follow(Net net,Ways w,Built b,Field f,Stand s,int state){
            var cells=new List<int>();
            while(state>=0){cells.Add(state/8);state=w.Next[state];}
            var end=w.Ends[-state-1];bool join=end.Track!=null;
            int count=cells.Count+1;
            var at=new List<Vector2>{new Vector2(s.X,s.Z)};
            at.AddRange(cells.Select(c=>new Vector2(net.X+c%net.W,net.Z+c/net.W)));
            var spots=new MineSpot[count];var lifts=new float[count+(join?1:0)];
            for(int i=0;i<count;i++){
                var way=i+1<count?at[i+1]-at[i]:end.Way;
                spots[i]=Along(f.Frame,at[i].x,at[i].y,way.x,way.y);
                lifts[i]=ground.Lift(spots[i]);
                if(lifts[i]<0)return null;
            }
            if(join)lifts[count]=end.Track.Lifts[end.Node];
            // Pieces are a metre apart or more, and the first may be closer.
            Slope(lifts,.8f*Climb);
            if(lifts[0]>.001f||(join?lifts[count]>end.Track.Lifts[end.Node]+.001f:lifts[count-1]>.001f))return null;
            var hops=new MineBox[join?count:count-1];
            for(int i=0;i<count;i++)if(!ground.Passes(spots[i],lifts[i]))return null;
            for(int i=0;i<hops.Length;i++){
                var from=High(spots[i],lifts[i]);var to=i+1<count?High(spots[i+1],lifts[i+1]):High(end.Track.Spots[end.Node],end.Track.Lifts[end.Node]);
                if(i==0&&!Forward(s,from,to)||!ground.Passes(from,to))return null;
                hops[i]=MineGround.Hop(from,to);var swept=Padded(hops[i]);
                foreach(var m in b.Machines)if(MineBox.Meet(swept,m,MineGround.Spare))return null;
                // Only the first three pieces may touch their own machine.
                if(i>1)foreach(var m in s.From.Boxes)if(MineBox.Meet(swept,m,MineGround.Spare))return null;
            }
            if(!join&&s.From.Boxes.Any(m=>MineBox.Meet(Exit(spots[count-1]),m,.2f)))return null;
            if(join)return With(s.From,new MineFeed{Track=end.Track,Node=end.Node,Left=end.Left,Spots=spots,Lifts=lifts.Take(count).ToArray(),Hops=hops});
            var track=new MineTrack{Start=0,End=count-1,Spots=spots,Lifts=lifts,Winding=true};
            return With(s.From,new MineFeed{Track=track,Node=0,Head=true,Spots=new MineSpot[0],Lifts=new float[0],Hops=new MineBox[0]});
        }
        Net net;
        Stand[] between;
        static Mask Sum(IEnumerable<Choice> picks){return picks.Aggregate(new Mask(),(m,c)=>m.Or(c.Reach));}
        // The rows of machines, carried on until nothing is left over. A
        // machine of the straight belts may stand in the way, so rows without
        // each of them are carried on as well.
        List<List<Choice>> Mend(Field f,List<List<Choice>> rows,Choice[] spots,Func<bool> stop){
            net=Survey(f);
            between=Stands(f,spots.Concat(Choices(stop,40,0,.5f,.5f,Turn/2)).ToArray());
            var start=rows[Enough-1];
            var best=rows.Take(Enough).ToList();int most=Sum(start).Count;
            var from=new List<List<Choice>>{start};
            for(int n=Enough-1;n>0;n--)from.Add(rows[n-1]);
            from.AddRange(start.Select((c,i)=>start.Where((o,k)=>k!=i).ToList()).Where(r=>r.Count>0));
            foreach(var row in from){
                if(stop())return best;
                // Not fewer machines than there are for all of it.
                int end=most==targets.Length?best.Count-1:MostMended;
                if(row.Count>=end)continue;
                var more=Carry(f,row,end,false,stop);
                int covered=more.Count==0?0:Sum(more[more.Count-1]).Count;
                if(covered<most||covered==most&&row.Count+more.Count>=best.Count)continue;
                best=rows.Take(row.Count).Concat(more).ToList();most=covered;
            }
            Enough=best.Count;
            // With fewer machines the straight belts may do better.
            for(int n=0;n<Enough-1&&n<rows.Count;n++)if(Sum(rows[n]).Count>Sum(best[n]).Count)best[n]=rows[n];
            return best;
        }
        // A second ordering for the same route search. A miner facing out
        // leaves its neighbours room to feed their belts. Favour open arcs,
        // but stop rewarding separation once the next sector is free.
        static int Perimeter(Stand s,MineSpot frame,Vector2[] occupied,Mask reached){
            var c=s.From;
            int extra=c.Reach.Less(reached).Count;
            if(c.Reach.Count<RingReach)return extra;
            var radial=Flat(frame,c.Pose.Spot.At).normalized;
            float nearest=-1;
            foreach(var axis in occupied)nearest=Math.Max(nearest,Vector2.Dot(radial,axis));
            // A gap of about 60 degrees earns up to three extra veins
            // in the search order only. Final plans compete on actual flow.
            int space=(int)Math.Round(12*Math.Min(1f,2*(1-nearest)));
            int facing=(int)Math.Round(5*(radial.x*s.Fx+radial.y*s.Fz));
            return 8+space+facing+extra+4*Math.Min(c.Load,7)+Math.Max(0,c.Load-7);
        }
        // The four-vein floor comes first. Give miners below six a second
        // pass, keeping richer positions when they pay for themselves.
        const int RingGoal=6;
        Stand[][] seats;
        // Limit optional moves per belt grade, independently of frame time.
        // Running out of attempts keeps the last complete, non-losing layout.
        int layoutsLeft,sitesLeft,routesLeft;
        void StartMoves(bool alternate){
            // Keep a separate allowance for rescuing a short miner from
            // another layout, even if the first one exhausted its search.
            layoutsLeft=alternate?10:36;
            sitesLeft=alternate?6000:18000;
            routesLeft=alternate?8:24;
        }
        bool MovesLeft {get{return layoutsLeft>0&&sitesLeft>0&&routesLeft>0;}}
        List<Choice> Balance(Field f,List<Choice> row,double each,Func<bool> stop){
            if(targets.Length<RingReach||row.All(c=>c.Reach.Count>=RingGoal)||stop())return row;
            // Only the seats are reusable across speeds. The paths and
            // spare capacity of the remaining belts depend on the grade.
            if(seats==null){
                var distinct=new HashSet<Choice>();
                seats=between.Concat(f.Stands).Where(s=>s.From.Reach.Count>=RingReach&&distinct.Add(s.From))
                    .GroupBy(s=>s.From.Reach.Count).OrderByDescending(g=>g.Key).Select(g=>g.ToArray()).ToArray();
            }
            var current=row;
            foreach(int goal in new[]{RingReach,RingGoal}){
                if(seats.Length==0||seats[0][0].From.Reach.Count<goal)break;
                if(goal==RingGoal&&current.Any(c=>c.Reach.Count<RingReach))break;
                foreach(var old in current.Where(c=>c.Reach.Count<goal).OrderBy(c=>c.Reach.Count)){
                    if(!MovesLeft||stop())return current;
                    if(!current.Contains(old))continue;
                    var around=current.Where(c=>c!=old).OrderBy(c=>(c.Pose.Spot.At-old.Pose.Spot.At).sqrMagnitude).ToList();
                    var best=Replace(f,current,new[]{old},goal,each,stop);
                    if(best==null)foreach(var other in around.Take(goal==RingReach?around.Count:2)){
                        best=Replace(f,current,new[]{old,other},goal,each,stop);
                        if(best!=null||!MovesLeft||stop())break;
                    }
                    if(best==null&&!stop()){
                        // A belt can pin a second neighbour behind the first.
                        for(int j=1;j<Math.Min(goal==RingReach?4:2,around.Count)&&best==null&&!stop();j++)
                            for(int i=0;i<j&&best==null&&MovesLeft&&!stop();i++)
                                best=Replace(f,current,new[]{old,around[i],around[j]},goal,each,stop);
                    }
                    if(best!=null)current=best;
                }
            }
            return current;
        }
        List<Choice> Replace(Field f,List<Choice> row,Choice[] moved,int goal,double each,Func<bool> stop){
            var rest=row.Where(c=>!moved.Contains(c)).ToList();
            var cover=Sum(row);
            double floor=Delivered(row,each);
            int good=moved.Count(c=>c.Reach.Count>=RingGoal);
            Func<List<Choice>,int,List<Choice>> fit=null;
            fit=(placed,i)=>{
                if(stop())return null;
                var missing=cover.Less(Sum(placed));
                if(i>0&&missing.None&&Delivered(placed,each)+.001>=floor&&
                    (goal==RingReach||placed.Skip(rest.Count).Count(c=>c.Reach.Count>=RingGoal)>good)&&
                    (goal==RingReach||LargestGap(placed)<=Math.Max(2*Math.PI/3,LargestGap(row))+.001)&&
                    (placed.All(c=>c.Reach.Count>=RingReach)||Thin(placed).Count==placed.Count))return placed;
                if(i==moved.Length||!MovesLeft)return null;
                // Cover what the other positions cannot, leaving shared veins
                // available for whichever replacement can work them best.
                var need=missing.Less(Sum(moved.Skip(i+1)));
                int minimum=i==0?goal:RingReach;
                int tries=goal==RingReach&&i+1<moved.Length?4:2;
                // The last position must supply every remaining vein and
                // enough raw ore, even with unlimited belt capacity.
                double shortfall=0;
                if(i+1==moved.Length){
                    minimum=Math.Max(minimum,missing.Count);
                    if(goal==RingGoal&&placed.Skip(rest.Count).Count(c=>c.Reach.Count>=RingGoal)<=good)
                        minimum=Math.Max(minimum,RingGoal);
                    shortfall=floor-placed.Sum(c=>c.Load)*each;
                }
                foreach(var next in Seat(f,placed,moved[i],need,minimum,shortfall,each,stop).Take(tries)){
                    var hit=fit(new List<Choice>(placed){next},i+1);
                    if(hit!=null)return hit;
                }
                return null;
            };
            return fit(rest,0);
        }
        // Keep the untouched belts. Look up paths only for positions which
        // clear the whole machine and all the existing connections.
        static bool Blocked(Choice c,Built built){
            foreach(var m in c.Boxes){
                foreach(var o in built.Machines)if(MineBox.Meet(m,o,MineGround.Spare))return true;
                foreach(var o in built.Hops)if(MineBox.Meet(m,o,MineGround.Spare))return true;
            }
            return false;
        }
        IEnumerable<Choice> Seat(Field f,List<Choice> rest,Choice old,Mask missing,int minimum,double shortfall,double each,Func<bool> stop){
            if(!MovesLeft||stop())yield break;
            layoutsLeft--;
            var built=Standing(f,rest);
            var ways=new Dictionary<int,Ways>();
            var offered=new List<Choice>();
            foreach(var level in seats){
                if(level[0].From.Reach.Count<minimum||stop())yield break;
                foreach(var s in level.Where(a=>a.From.Load*each+.001>=shortfall&&missing.Less(a.From.Reach).None)
                    .OrderBy(a=>(a.From.Pose.Spot.At-old.Pose.Spot.At).sqrMagnitude)){
                    if(sitesLeft<=0)yield break;
                    sitesLeft--;
                    if(offered.Any(p=>p.Reach.Equals(s.From.Reach)&&(p.Pose.Spot.At-s.From.Pose.Spot.At).sqrMagnitude<1))continue;
                    if(Blocked(s.From,built))continue;
                    int key=0,bit=1;
                    foreach(var t in built.Load){if(t.Value+s.From.Load<=slots)key|=bit;bit<<=1;}
                    Ways w;
                    if(!ways.TryGetValue(key,out w)){
                        if(routesLeft<=0||stop())yield break;
                        routesLeft--;
                        // A previous yield may have tried another machine on the same grid.
                        Mark(net,built,f);
                        ways[key]=w=Trace(net,built,f,s.From.Load);
                    }
                    int cost,state=Leave(net,w,s,out cost);
                    if(state<0)continue;
                    var pick=Follow(net,w,built,f,s,state);
                    if(pick==null)continue;
                    offered.Add(pick);
                    yield return pick;
                }
            }
        }
        // If a building blocks the final crossbar, try merging between
        // miners. Reserve every footprint and keep the original as fallback.
        List<Choice> Rewire(Field f,List<Choice> row,double each,Func<bool> stop){
            if(row.Count<2||slots<=0||stop())return null;
            var plan=new MinePlan();
            plan.Miners.AddRange(row.Select(c=>c.Pose));
            Lay(plan,each);
            if(plan.Lanes.Count<2||plan.Lanes.OrderBy(l=>l.Made).Take(2).Sum(l=>l.Made)>slots*each+.0001)return null;
            var picks=new List<Choice>(row);
            bool changed=false;
            foreach(var s in Stands(f,row.ToArray()).OrderByDescending(x=>x.Z)){
                if(stop())return null;
                // A shared trunk still has other machines depending on it.
                if(picks.Count(p=>p.Feed.Track==s.From.Feed.Track)>1)continue;
                var built=Standing(f,picks.Where(c=>c!=s.From).ToList());
                if(!built.Load.Values.Any(load=>load+s.From.Load<=slots))continue;
                Mark(net,built,f);
                var ways=Trace(net,built,f,s.From.Load,true);
                int cost,state=Leave(net,ways,s,out cost);
                if(state<0)continue;
                var pick=Follow(net,ways,built,f,s,state);
                if(pick==null)continue;
                picks[picks.IndexOf(s.From)]=pick;
                changed=true;
            }
            return changed&&Delivered(picks,each)+.001>=plan.Rate?picks:null;
        }
        // One machine more at a time, each step is a plan of its own.
        List<List<Choice>> Carry(Field f,List<Choice> picks,int end,bool whole,Func<bool> stop,bool separate=false,bool perimeter=false){
            var steps=new List<List<Choice>>();
            var reach=Sum(picks);var now=new List<Choice>(picks);
            while(now.Count<end&&!stop()&&(whole||reach.Count<targets.Length)){
                var built=Standing(f,now);Mark(net,built,f);
                if(separate)foreach(var t in built.First.Keys)built.Load[t]=slots;
                var ways=new Dictionary<int,Ways>();
                Choice found=null;
                var occupied=perimeter?now.Select(c=>Flat(f.Frame,c.Pose.Spot.At).normalized).ToArray():null;
                var ranked=between.Select(s=>new {Stand=s,Gain=perimeter?Perimeter(s,f.Frame,occupied,reach):
                    whole?s.From.Load:s.From.Reach.Less(reach).Count});
                foreach(var level in ranked.Where(s=>s.Gain>0).GroupBy(s=>s.Gain).OrderByDescending(g=>g.Key)){
                    if(stop())return steps;
                    var able=new List<Leaving>();
                    foreach(var x in level){
                        var s=x.Stand;
                        if(Blocked(s.From,built))continue;
                        // Belts with the same room left have the same ways.
                        int key=0,bit=1;foreach(var t in built.Load){if(t.Value+s.From.Load<=slots)key|=bit;bit<<=1;}
                        Ways w;
                        if(!ways.TryGetValue(key,out w))ways[key]=w=Trace(net,built,f,s.From.Load);
                        int cost,state=Leave(net,w,s,out cost);
                        if(state>=0)able.Add(new Leaving{Stand=s,Ways=w,State=state,Cost=cost});
                    }
                    foreach(var a in able.OrderBy(a=>a.Cost).Take(60)){
                        found=Follow(net,a.Ways,built,f,a.Stand,a.State);
                        if(found!=null)break;
                    }
                    if(found!=null)break;
                }
                if(found==null)break;
                now.Add(found);reach=reach.Or(found.Reach);
                steps.Add(new List<Choice>(now));
            }
            return steps;
        }
    }
}
