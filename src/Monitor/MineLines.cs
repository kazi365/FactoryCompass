using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // What the player asked for. Sides go north, east, south, west, below
    // zero the best of them is taken.
    internal sealed class MineWish {
        internal int Side=-1;
        internal MineModel Belt;
        internal double Tech=1;
    }
    // One piece of belt of a plan.
    internal sealed class MineKnot {
        internal MineSpot Spot;
        // Metres above the ground.
        internal float Lift;
        // Where it runs on to and by which slot, and the miner that fills it.
        internal int Next=-1,Slot=1,Miner=-1;
        internal Vector3 At {get{return Spot.At+Spot.Up*Lift;}}
    }
    // One belt out of the field, with everything that runs into it.
    internal sealed class MineLane {
        internal int Outlet,Machines;
        internal double Made,Rate;
    }
    // A straight way across the field.
    internal sealed class MineTrack {
        // Across the field, and where its first piece lies on the way out.
        internal float X,Zero;
        // The first piece that can be used, and the one the ore leaves by.
        internal int Start,End;
        // Goes its own way round things, X and Zero say nothing then.
        internal bool Winding;
        internal MineSpot[] Spots;
        internal float[] Lifts;
    }
    // From the outlet of one miner to its track.
    internal sealed class MineFeed {
        internal MineTrack Track;
        internal int Node;
        // The miner stands at the beginning of the track and faces along it.
        internal bool Head;
        internal bool Left;
        internal MineSpot[] Spots;
        internal float[] Lifts;
        // The belt from piece to piece, the last one ends on the track.
        internal MineBox[] Hops;
        // Metres between two belts that have nothing to do with each other.
        internal const float Lane=.9f;
        internal bool Apart(MineFeed o){
            foreach(var x in Spots)foreach(var y in o.Spots)if((x.At-y.At).sqrMagnitude<Lane*Lane)return false;
            return true;
        }
    }

    // Miners that need a belt. The belts come first: straight ways out of the
    // field on the chosen side. Then machines are put along them that reach
    // the belt with a short piece of their own.
    //
    // A piece of its own is a must. CheckBuildConditions of the paste tool
    // keeps one source for each belt, and a belt in front of it wins over a
    // miner, so a miner that points at the middle of a belt is left without.
    internal sealed partial class MineSearch {
        // Pieces of belt are this far apart. The game takes up to 2.3 m.
        const float Hop=1.25f;
        // A belt may climb 0.6 m for each metre of its own length.
        const float Climb=.68f;
        const float Lane=MineFeed.Lane;
        const int MostLanes=4,Worth=3,Alike=5;
        const float LongestFeed=8;
        readonly MineWish wish;
        // The side the belts leave on, and why there is no plan.
        internal int Side=-1;
        // Which way the belts really run, in degrees from north.
        internal float Yaw;
        internal string Why="";
        // Veins that one belt can take.
        int slots;

        // A spot of a machine seen along the tracks: x across, z outwards.
        struct Stand {
            internal Choice From;
            internal float X,Z,Fx,Fz,Low,High;
        }
        static readonly int[] Leans={0,15,-15,30,-30,45};
        sealed class Field {
            internal int Side,Covered;
            internal float Yaw;
            // Straight to the chosen side, and how far the field reaches there.
            // A slanted belt has to leave the field on that side as well.
            internal Vector2 Out;
            internal float Border;
            internal bool Outside(Vector2 at){return Vector2.Dot(at,Out)>=Border;}
            internal MineSpot Frame;
            internal Stand[] Stands;
            internal List<MineTrack> Tracks;
            internal readonly List<MineTrack> Used=new List<MineTrack>();
            internal List<Choice> Picks=new List<Choice>();
            internal Mask Reach;
        }
        // Straight lines on the ground stay straight on this plane.
        static Vector2 Flat(MineSpot frame,Vector3 at){
            var p=at*(frame.At.magnitude/Vector3.Dot(at,frame.Up));
            return new Vector2(Vector3.Dot(p,frame.Right),Vector3.Dot(p,frame.Forward));
        }
        List<List<MinePose>> AlongBelts(Func<bool> stop){
            var plans=new List<List<MinePose>>();
            if(wish.Belt==null||wish.Belt.Speed<=0){Why="要先解锁传送带。";return plans;}
            double each=ResourceSurvey.PerMinute(miner.Period,10000,wish.Tech);
            slots=(int)Math.Floor(OreSource.OutletRate(wish.Belt.Speed,CargoPath.kCargoLength,1)/each+1e-6);
            int sunk=targets.Count(ground.Sunk);
            if(sunk>0){Why="有 "+sunk+" 个矿点在水面以下，机器够不着。先在上面铺地基把矿抬上来，再回来规划。";return plans;}
            var spots=Choices(stop,40,0);
            if(stop())return plans;
            if(spots.Length==0){Why="没有放得下的位置，先拆掉旁边的建筑。";return plans;}
            Field best=null;
            // Slanted belts where straight ones leave something over.
            foreach(int lean in Leans)for(int side=0;side<4&&!stop();side++){
                if(wish.Side>=0&&side!=wish.Side||best!=null&&best.Covered==targets.Length)continue;
                var field=Across(side,side*90+lean,spots);
                while(field.Used.Count<MostLanes&&!stop()&&Widen(field)){}
                if(field.Used.Count>0&&(best==null||Better(field,best)))best=field;
            }
            if(best==null||stop()){
                Why=wish.Side<0?"传送带从哪一侧都出不去，先拆掉旁边的建筑或传送带。":"传送带从这一侧出不去，换一侧试试，或拆掉挡路的建筑和传送带。";
                return plans;
            }
            Side=best.Side;Yaw=best.Yaw;
            // The usual spots are enough to choose the belts. For the machines
            // along them those in between count as well.
            Func<MineSpot,bool> close=s=>{
                var port=Flat(best.Frame,s.Place(miner.Port));var face=(port-Flat(best.Frame,s.At)).normalized;
                var at=new Stand{X=port.x,Z=port.y,Fx=face.x,Fz=face.y,Low=port.x,High=port.x};
                return best.Used.Any(t=>Node(at,t)>=0);
            };
            foreach(var off in new[]{new Vector3(.5f,.5f,0),new Vector3(.5f,0,Turn/2),new Vector3(0,.5f,Turn/2),new Vector3(0,0,Turn/2)})
                best.Stands=best.Stands.Concat(Stands(best,Choices(stop,40,0,off.x,off.y,off.z,close))).ToArray();
            var all=Beside(best,stop);
            if(stop())return plans;
            together.Clear();
            for(int i=0;i<all.Length;i++)all[i].Id=i;
            var plain=Greedy(all);
            int covered=plain.Aggregate(new Mask(),(m,c)=>m.Or(c.Reach)).Count;
            // Belt after belt can come out better than all belts at once.
            if(best.Covered>covered||best.Covered==covered&&best.Picks.Count<plain.Count){plain=best.Picks;covered=best.Covered;}
            GreedyMachines=plain.Count;GreedyVeins=covered;
            var rows=Rows(all,plain,stop).Select(r=>r.Picks.ToList()).ToList();
            if(stop()||rows.Count==0)return plans;
            // What the straight belts leave over gets machines of its own.
            if(Sum(rows[Enough-1]).Count<targets.Length)rows=Mend(best,rows,spots,stop);
            foreach(var row in rows)plans.Add(row.Select(c=>c.Pose).ToList());
            return plans;
        }
        static bool Better(Field a,Field b){
            if(a.Covered!=b.Covered)return a.Covered>b.Covered;
            if(a.Picks.Count!=b.Picks.Count)return a.Picks.Count<b.Picks.Count;
            return a.Used.Count<b.Used.Count;
        }

        Stand[] Stands(Field f,Choice[] spots){
            return spots.Select(c=>{
                var spot=c.Pose.Spot;
                var port=Flat(f.Frame,spot.Place(miner.Port));var face=(port-Flat(f.Frame,spot.At)).normalized;
                var s=new Stand{From=c,X=port.x,Z=port.y,Fx=face.x,Fz=face.y,Low=float.MaxValue,High=float.MinValue};
                foreach(var b in c.Boxes)for(int i=-1;i<=1;i+=2)for(int k=-1;k<=1;k+=2){
                    float x=Flat(f.Frame,b.At+b.X*(b.Half.x*i)+b.Z*(b.Half.z*k)).x;
                    s.Low=Math.Min(s.Low,x);s.High=Math.Max(s.High,x);
                }
                return s;
            }).ToArray();
        }
        Field Across(int side,float yaw,Choice[] spots){
            var f=new Field{Side=side,Yaw=yaw,Frame=MineSpot.Of(ground.Middle,ground.Height,yaw)};
            f.Stands=Stands(f,spots);
            var ore=ground.Veins.Where(v=>v.Group==group).Select(v=>Flat(f.Frame,v.At)).ToArray();
            float low=ore.Min(p=>p.x)-6,high=ore.Max(p=>p.x)+6,from=ore.Min(p=>p.y)-10,edge=ore.Max(p=>p.y)+1.5f;
            double turn=(side*90-yaw)*Math.PI/180;
            f.Out=new Vector2((float)Math.Sin(turn),(float)Math.Cos(turn));f.Border=ore.Max(p=>Vector2.Dot(p,f.Out))+1.5f;
            f.Tracks=new List<MineTrack>();
            for(float x=low;x<=high;x++){var t=Track(f,x,from,Math.Max(edge,(f.Border-x*f.Out.x)/f.Out.y));if(t!=null)f.Tracks.Add(t);}
            return f;
        }
        // Null when the ore cannot get out along this line.
        MineTrack Track(Field f,float x,float from,float edge){
            int first=(int)Math.Ceiling((edge-from)/Hop),count=first+9;
            var t=new MineTrack{X=x,Zero=from,Spots=new MineSpot[count],Lifts=new float[count]};
            var shut=new bool[count];
            for(int i=0;i<count;i++){
                t.Spots[i]=Along(f.Frame,x,from+i*Hop,0,1);
                t.Lifts[i]=ground.Lift(t.Spots[i]);
                if(t.Lifts[i]<0){shut[i]=true;t.Lifts[i]=0;}
            }
            Slope(t.Lifts,Hop*Climb);
            for(int i=0;i<count;i++)if(!ground.Passes(t.Spots[i],t.Lifts[i])||
                i+1<count&&!ground.Passes(High(t.Spots[i],t.Lifts[i]),High(t.Spots[i+1],t.Lifts[i+1])))shut[i]=true;
            // Two more pieces must fit, so that the player can go on.
            for(t.End=first;t.End<count-2;t.End++)if(t.Lifts[t.End]<.001f&&!shut[t.End]&&!shut[t.End+1]&&!shut[t.End+2])break;
            if(t.End>=count-2)return null;
            for(t.Start=t.End;t.Start>0&&!shut[t.Start-1];)t.Start--;
            return t.End-t.Start<2?null:t;
        }
        static Vector3 High(MineSpot spot,float lift){return spot.At+spot.Up*lift;}
        // A place on the plane of the frame, turned the way x and z point.
        MineSpot Along(MineSpot frame,float x,float z,float dx,float dz){
            var spot=MineSpot.Of(frame.Place(new Vector3(x,0,z)),ground.Height,0);
            var way=frame.Right*dx+frame.Forward*dz;
            return MineSpot.Of(spot.At,ground.Height,(float)(Math.Atan2(Vector3.Dot(way,spot.Right),Vector3.Dot(way,spot.Forward))*180/Math.PI));
        }
        // Climbs early enough and comes down no faster.
        static void Slope(float[] lifts,float step){
            for(int i=1;i<lifts.Length;i++)lifts[i]=Math.Max(lifts[i],lifts[i-1]-step);
            for(int i=lifts.Length-2;i>=0;i--)lifts[i]=Math.Max(lifts[i],lifts[i+1]-step);
        }

        // The piece of the track a machine can send its ore to, or -1. It goes
        // on the way the machine faces, with a turn of up to 50 degrees, and
        // comes in from the side: CargoTraffic.AlterBeltConnections takes
        // anything steeper than 45 degrees for the belt behind.
        static int Node(Stand s,MineTrack t){
            float across=t.X-s.X,wide=Math.Abs(across);
            if(wide<Lane||wide>LongestFeed||t.X>s.Low-.35f&&t.X<s.High+.35f)return -1;
            float ahead=s.Fx*across>.05f?across*s.Fz/s.Fx:s.Fz<0?-LongestFeed:LongestFeed;
            ahead=Math.Max(-wide*.9f,Math.Min(wide*.9f,ahead));
            // Pieces of the track are counted from its first one.
            int node=Mathf.RoundToInt((s.Z+ahead-t.Zero)/Hop);
            node=Math.Max(t.Start,Math.Min(t.End-1,node));
            float along=t.Zero+node*Hop-s.Z;
            if(Math.Abs(along)>wide*.97f)return -1;
            return (s.Fx*across+s.Fz*along)/Math.Sqrt(across*across+along*along)<.64?-1:node;
        }
        // A machine must not stand on another track, nor send its ore across.
        static bool Clear(Stand s,MineTrack own,List<MineTrack> tracks){
            foreach(var t in tracks){
                if(t==own)continue;
                if(t.X>s.Low-.35f&&t.X<s.High+.35f)return false;
                if(t.X>Math.Min(s.X,own.X)-Lane&&t.X<Math.Max(s.X,own.X)+Lane)return false;
            }
            return true;
        }
        // The machine with its own piece of belt, or null when that does not fit.
        // The outlet lies inside the machine: the game lets its first three
        // pieces touch it, and going forward the next one is always clear.
        Choice Feed(Field f,Stand s,MineTrack t,int node){
            float across=t.X-s.X,along=t.Zero+node*Hop-s.Z,length=(float)Math.Sqrt(across*across+along*along);
            int hops=Math.Max(1,(int)Math.Ceiling(length/1.3f));
            var feed=new MineFeed{Track=t,Node=node,Left=across>0,Spots=new MineSpot[hops],Lifts=new float[hops],Hops=new MineBox[hops]};
            var lifts=new float[hops+1];
            for(int i=0;i<hops;i++){
                feed.Spots[i]=Along(f.Frame,s.X+across*i/hops,s.Z+along*i/hops,across,along);
                lifts[i]=ground.Lift(feed.Spots[i]);
                if(lifts[i]<0)return null;
            }
            lifts[hops]=t.Lifts[node];
            Slope(lifts,length/hops*Climb);
            if(lifts[0]>.001f||lifts[hops]>t.Lifts[node]+.001f)return null;
            for(int i=0;i<hops;i++){
                if(!ground.Passes(feed.Spots[i],lifts[i]))return null;
                feed.Lifts[i]=lifts[i];
                var from=High(feed.Spots[i],lifts[i]);var to=i+1<hops?High(feed.Spots[i+1],lifts[i+1]):High(t.Spots[node],t.Lifts[node]);
                if(!ground.Passes(from,to))return null;
                feed.Hops[i]=MineGround.Hop(from,to);
            }
            return With(s.From,feed);
        }
        int made;
        Choice With(Choice c,MineFeed feed){
            return new Choice{Id=1000000+made++,Reach=c.Reach,Boxes=c.Boxes,
                Pose=new MinePose{Spot=c.Pose.Spot,Offset=c.Pose.Offset,Veins=c.Pose.Veins,Wet=c.Pose.Wet,Feed=feed}};
        }
        // Machines at the beginning of a track, which is then their own belt.
        readonly Dictionary<MineTrack,List<Choice>> heads=new Dictionary<MineTrack,List<Choice>>();
        List<Choice> Heads(Field f,MineTrack t){
            List<Choice> list;
            if(heads.TryGetValue(t,out list))return list;
            heads[t]=list=new List<Choice>();
            for(int i=t.Start;i<t.End-1;i++){
                if(t.Lifts[i]>.001f)continue;
                var port=t.Spots[i];
                var offset=Frame.Offset(port.At-port.Forward*miner.Port.z);
                var spot=Frame.Spot(offset,Along(f.Frame,t.X,t.Zero+i*Hop-miner.Port.z,0,1).Yaw);
                var ids=new List<int>();
                if(!Reached(spot,ids))continue;
                var reach=new Mask();
                for(int k=0;k<targets.Length;k++)if(ids.Contains(targets[k].Id))reach.Set(k);
                if(reach.None||!ground.Free(spot,miner,true))continue;
                list.Add(With(new Choice{Reach=reach,Boxes=miner.Boxes.Select(spot.Box).ToArray(),Pose=new MinePose{Spot=spot,Offset=offset,Veins=ids.ToArray(),Wet=!ground.Dry(spot,miner)}},
                    new MineFeed{Track=t,Node=i,Head=true,Spots=new MineSpot[0],Lifts=new float[0],Hops=new MineBox[0]}));
            }
            return list;
        }

        // Adds the track that brings the most, with its machines. False when
        // none is worth a belt of its own. While a belt is too small for its
        // machine, any vein left is worth it.
        bool Widen(Field f){
            List<Choice> best=null;MineTrack track=null;int most=0;float length=0;
            int worth=f.Used.Count==0||f.Picks.Any(p=>p.Load>slots)?1:Worth;
            foreach(var t in f.Tracks){
                if(f.Used.Any(u=>Math.Abs(u.X-t.X)<3)||f.Picks.Any(p=>Crossed(f,p,t)))continue;
                var picks=Fill(f,t);
                int gain=picks.Aggregate(f.Reach,(m,c)=>m.Or(c.Reach)).Count-f.Covered;
                if(gain<worth)continue;
                float all=picks.Sum(p=>p.Feed.Spots.Length*Hop)+(t.End-picks.Min(p=>p.Feed.Node))*Hop;
                if(gain<most||gain==most&&(picks.Count>best.Count||picks.Count==best.Count&&all>=length))continue;
                best=picks;track=t;most=gain;length=all;
            }
            if(best==null)return false;
            f.Used.Add(track);f.Picks.AddRange(best);
            f.Reach=best.Aggregate(f.Reach,(m,c)=>m.Or(c.Reach));f.Covered=f.Reach.Count;
            return true;
        }
        static bool Crossed(Field f,Choice c,MineTrack t){
            foreach(var b in c.Boxes){
                float middle=Flat(f.Frame,b.At).x;
                float half=Math.Abs(Vector3.Dot(b.X,f.Frame.Right))*b.Half.x+Math.Abs(Vector3.Dot(b.Z,f.Frame.Right))*b.Half.z;
                if(Math.Abs(t.X-middle)<half+.4f)return true;
            }
            if(c.Feed.Spots.Length==0)return false;
            float port=Flat(f.Frame,c.Feed.Spots[0].At).x;
            return t.X>Math.Min(port,c.Feed.Track.X)-Lane&&t.X<Math.Max(port,c.Feed.Track.X)+Lane;
        }
        struct Try {internal Stand Stand;internal Choice Done;internal int Node;internal Mask Reach;internal int Load;internal float Way;}
        // Machines along one more track, always the best next one.
        List<Choice> Fill(Field f,MineTrack t){
            var tries=new List<Try>();
            foreach(var s in f.Stands){
                if(s.From.Reach.Less(f.Reach).None)continue;
                int node=Node(s,t);
                if(node<0||!Clear(s,t,f.Used))continue;
                tries.Add(new Try{Stand=s,Node=node,Reach=s.From.Reach,Load=s.From.Load,Way=Math.Abs(t.X-s.X)});
            }
            foreach(var h in Heads(f,t))if(!f.Used.Any(u=>Crossed(f,h,u)))tries.Add(new Try{Done=h,Reach=h.Reach,Load=h.Load});
            var picks=new List<Choice>();var reach=f.Reach;int load=0;
            var gone=new bool[tries.Count];
            while(f.Picks.Count+picks.Count<Most){
                int best=-1;float score=0;
                for(int i=0;i<tries.Count;i++){
                    if(gone[i]||picks.Count>0&&load+tries[i].Load>slots)continue;
                    int gain=tries[i].Reach.Less(reach).Count;
                    if(gain==0){gone[i]=true;continue;}
                    float value=gain*1000+tries[i].Load*10-tries[i].Way;
                    if(value>score){score=value;best=i;}
                }
                if(best<0)break;
                gone[best]=true;
                var c=tries[best].Done??Feed(f,tries[best].Stand,t,tries[best].Node);
                if(c==null||!f.Picks.All(p=>Fits(p,c))||!picks.All(p=>Fits(p,c)))continue;
                picks.Add(c);reach=reach.Or(c.Reach);load+=c.Load;
            }
            return picks;
        }
        // All machines worth a look along the chosen tracks, a few for each set
        // of veins, those with the shortest way first.
        Choice[] Beside(Field f,Func<bool> stop){
            var list=new List<Choice>(f.Picks);
            foreach(var t in f.Used){
                if(stop())break;
                var near=new List<Try>();
                foreach(var s in f.Stands){
                    int node=Node(s,t);
                    if(node>=0&&Clear(s,t,f.Used))near.Add(new Try{Stand=s,Node=node,Way=Math.Abs(t.X-s.X)});
                }
                foreach(var same in near.GroupBy(n=>n.Stand.From.Reach)){
                    var kept=new List<Choice>();
                    foreach(var n in same.OrderBy(n=>n.Way)){
                        if(kept.Any(k=>k.Feed.Node==n.Node&&k.Feed.Left==n.Stand.X<t.X))continue;
                        var c=Feed(f,n.Stand,t,n.Node);
                        if(c==null)continue;
                        kept.Add(c);
                        if(kept.Count>=Alike)break;
                    }
                    list.AddRange(kept);
                }
                list.AddRange(Heads(f,t).Where(h=>!list.Contains(h)&&!f.Used.Any(u=>u!=t&&Crossed(f,h,u))));
            }
            return list.OrderByDescending(c=>c.Reach.Count).ThenByDescending(c=>c.Load).ToArray();
        }

        // Two machines on one track need a place each.
        static bool Shares(Choice a,Choice b){
            var x=a.Feed;var y=b.Feed;
            if(x.Track!=y.Track)return true;
            if(x.Head||y.Head){
                if(x.Head&&y.Head)return false;
                // The belt begins at the first of them.
                if(x.Head?y.Node<=x.Node:x.Node<=y.Node)return false;
            }else if(x.Node==y.Node&&x.Left==y.Left)return false;
            return true;
        }
        bool Room(IEnumerable<Choice> picks,Choice c){
            if(c.Feed==null)return true;
            int load=c.Load,with=0;
            foreach(var p in picks)if(p.Feed.Track==c.Feed.Track){load+=p.Load;with++;}
            // One machine alone may bring more than the belt takes.
            return with==0||load<=slots;
        }
        static bool Beside(Choice a,Choice b){
            return Beside(a.Feed,b.Boxes)&&Beside(b.Feed,a.Boxes)&&a.Feed.Apart(b.Feed);
        }
        static bool Beside(MineFeed feed,MineBox[] boxes){
            foreach(var hop in feed.Hops)foreach(var b in boxes)if(MineBox.Meet(hop,b,MineGround.Spare))return false;
            return true;
        }

        // The belts of a finished choice of machines, and what they carry.
        void Lay(MinePlan plan,double each){
            plan.Rate=0;
            foreach(var lane in plan.Miners.Select((m,i)=>new {Pose=m,Index=i}).GroupBy(m=>m.Pose.Feed.Track)){
                var t=lane.Key;int from=lane.Min(m=>m.Pose.Feed.Node),first=plan.Knots.Count-from;
                for(int i=from;i<=t.End;i++)plan.Knots.Add(new MineKnot{Spot=t.Spots[i],Lift=t.Lifts[i],Next=i<t.End?first+i+1:-1});
                foreach(var m in lane){
                    var feed=m.Pose.Feed;
                    if(feed.Head){plan.Knots[first+feed.Node].Miner=m.Index;continue;}
                    for(int i=0;i<feed.Spots.Length;i++){
                        bool last=i==feed.Spots.Length-1;
                        plan.Knots.Add(new MineKnot{Spot=feed.Spots[i],Lift=feed.Lifts[i],Miner=i==0?m.Index:-1,
                            Next=last?first+feed.Node:plan.Knots.Count+1,Slot=last?feed.Left?2:3:1});
                    }
                }
                int count=lane.Count();double ore=lane.Sum(m=>m.Pose.Veins.Length)*each;
                // Several never bring more than the belt takes. One alone may,
                // and then stacks what it makes.
                double rate=Math.Min(ore,OreSource.OutletRate(wish.Belt.Speed,CargoPath.kCargoLength,ore));
                plan.Lanes.Add(new MineLane{Outlet=first+t.End,Machines=count,Made=ore,Rate=rate});
                plan.Rate+=rate;plan.Blocked+=ore-rate;
            }
            foreach(var k in plan.Knots)if(k.Next>=0)plan.Length+=(plan.Knots[k.Next].At-k.At).magnitude;
        }
        // The belts as walls for poles, without gaps between the pieces, and
        // the place where the player goes on.
        internal static IEnumerable<MineBox> Along(MinePlan plan){
            foreach(var k in plan.Knots){
                var hop=MineGround.Hop(k.At,k.Next<0?k.At+k.Spot.Forward*(2*Hop):plan.Knots[k.Next].At);
                hop.Half+=new Vector3(.07f,.07f,.3f);
                yield return hop;
            }
        }
        // BlueprintUtils.RefreshBuildPreview: a level of a belt is 4/3 metres.
        const float Level=1.3333333f;
        // The belt holds both links, to the next one and to its miner.
        void AddBelts(MinePlan plan,List<BlueprintBuilding> parts){
            if(plan.Knots.Count==0)return;
            int first=parts.Count;
            foreach(var k in plan.Knots){
                var part=Part(parts.Count,wish.Belt,Frame.Offset(k.Spot.At),k.Spot.Yaw,new int[0]);
                part.localOffset_z=part.localOffset_z2=k.Lift/Level;
                parts.Add(part);
            }
            for(int i=0;i<plan.Knots.Count;i++){
                var k=plan.Knots[i];var part=parts[first+i];
                if(k.Next>=0){part.outputObj=parts[first+k.Next];part.tempOutputObjIdx=first+k.Next;part.outputFromSlot=0;part.outputToSlot=k.Slot;}
                if(k.Miner>=0){part.inputObj=parts[k.Miner];part.tempInputObjIdx=k.Miner;part.inputFromSlot=0;part.inputToSlot=1;}
            }
        }
    }
}
