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
        internal int[] FeedSpeeds=new int[0];
        internal double Tech=1;
        // All the ore the belts can take, with machines that share veins.
        // Otherwise few machines on little ground.
        internal bool Full;
        // The way players go round a field: less than all the ore, but every
        // machine is worth its place. Only together with Full.
        internal bool Ring;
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
        const int MostLanes=4,Worth=3,Alike=5,Alternatives=12;
        const float LongestFeed=8;
        readonly MineWish wish;
        // The side the belts leave on, and why there is no plan.
        internal int Side=-1;
        // Which way the belts really run, in degrees from north.
        internal float Yaw;
        internal string Why="";
        // Veins that one belt can take.
        int slots,feedSpeed;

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
            if(wish.Side<0&&!wish.Full)return BestSide(stop);
            double each=ResourceSurvey.PerMinute(miner.Period,10000,wish.Tech);
            // Size the branches independently of the final trunks. Otherwise
            // a wider first trunk grabs a different side of the ore and can
            // leave less room for miners even on an empty field. Combine()
            // uses the actual selected belt, including on these branches.
            var speeds=wish.FeedSpeeds.Concat(new[]{wish.Belt.Speed}).Where(s=>s>0&&s<=wish.Belt.Speed).Distinct().OrderBy(s=>s).ToArray();
            var limits=speeds.Select(s=>(int)Math.Floor(OreSource.OutletRate(s,CargoPath.kCargoLength,1)/each+1e-6)).ToArray();
            slots=limits[0];
            int sunk=targets.Count(ground.Sunk);
            if(sunk>0){Why="有 "+sunk+" 个矿点在水面以下，机器够不着。先在上面铺地基把矿抬上来，再回来规划。";return plans;}
            var spots=Choices(stop,40,0);
            if(stop())return plans;
            if(spots.Length==0){Why="没有放得下的位置，先拆掉旁边的建筑。";return plans;}
            Laid laid=null;
            if(wish.Full){
                var fields=Cross(spots,stop);
                if(fields.Count>0&&!stop())laid=Settle(fields[0],spots,stop);
            }else{
                // Machines that share a belt only the fast one carries may do
                // with less ground or a machine less, or with more. A second
                // choice of belts rarely helps once there is a plan.
                var ways=new List<Laid>();
                foreach(int limit in new[]{limits[0],limits[limits.Length-1]}.Distinct()){
                    slots=limit;
                    var there=Cross(spots,stop);
                    foreach(var f in there.Where(f=>f.Covered==there[0].Covered).Take(ways.Count==0?2:1)){
                        if(stop())return plans;
                        var way=Settle(f,spots,stop);
                        if(way!=null)ways.Add(way);
                    }
                }
                if(ways.Count>0)laid=Tightest(ways,stop);
            }
            if(laid==null&&!stop())
                Why=wish.Side<0?"传送带从哪一侧都出不去，先拆掉旁边的建筑或传送带。":Shut;
            if(laid==null||stop())return plans;
            Side=laid.Field.Side;Yaw=laid.Field.Yaw;Enough=laid.Enough;
            GreedyMachines=laid.GreedyMachines;GreedyVeins=laid.GreedyVeins;
            var rows=laid.Rows;
            if(!wish.Full)rows=rows.Take(Enough).ToList();
            else rows=Spread(laid,spots,speeds,limits,each,stop);
            foreach(var row in rows)plans.Add(row.Select(c=>c.Pose).ToList());
            return plans;
        }
        // Straight belts to each side allowed, those that work the most first.
        // Slanted ones where these leave something over.
        List<Field> Cross(Choice[] spots,Func<bool> stop){
            var fields=new List<Field>();
            foreach(int lean in Leans)for(int side=0;side<4&&!stop();side++){
                if(wish.Side>=0&&side!=wish.Side||(wish.Full||lean!=0)&&fields.Any(f=>f.Covered==targets.Length))continue;
                var field=Across(side,side*90+lean,spots);
                while(field.Used.Count<MostLanes&&!stop()&&Widen(field)){}
                if(field.Used.Count>0)fields.Add(field);
            }
            return fields.OrderByDescending(f=>f.Covered).ThenBy(f=>f.Picks.Count).ThenBy(f=>f.Used.Count).ToList();
        }
        // Every side is worked out in full, any may do with less ground or a
        // machine less. They share the spots and the ground, which is only read.
        List<List<MinePose>> BestSide(Func<bool> stop){
            var sides=Workers.Map(4,i=>{
                var s=new MineSearch(ground,miner,group,type,new MineWish{Side=i,Belt=wish.Belt,FeedSpeeds=wish.FeedSpeeds,Tech=wish.Tech}){shelves=shelves};
                s.found=s.AlongBelts(stop);
                return s;
            });
            if(stop())return new List<List<MinePose>>();
            var able=sides.Where(s=>s.found.Count>0).ToList();
            if(able.Count==0){
                Why=sides.All(s=>s.Why==sides[0].Why)&&sides[0].Why!=Shut?sides[0].Why:"传送带从哪一侧都出不去，先拆掉旁边的建筑或传送带。";
                return new List<List<MinePose>>();
            }
            var few=able.Select(s=>s.Plan(s.found[s.Enough-1],wish.Tech,1,false)).ToList();
            var best=able[few.IndexOf(Ranked(few,false).First())];
            Side=best.Side;Yaw=best.Yaw;Enough=best.Enough;GreedyMachines=best.GreedyMachines;GreedyVeins=best.GreedyVeins;
            return best.found;
        }
        List<List<MinePose>> found;
        const string Shut="传送带从这一侧出不去，换一侧试试，或拆掉挡路的建筑和传送带。";
        // One choice of belts with the machines along them.
        sealed class Laid {
            internal Field Field;
            internal Choice[] All;
            internal List<List<Choice>> Rows,Alike;
            internal int Enough,GreedyMachines,GreedyVeins;
        }
        // Of the ways with the fewest machines the one on the least ground.
        Laid Tightest(List<Laid> ways,Func<bool> stop){
            int most=ways.Max(w=>Sum(w.Rows[w.Enough-1]).Count);
            ways=ways.Where(w=>Sum(w.Rows[w.Enough-1]).Count==most).ToList();
            int few=ways.Min(w=>w.Enough);
            Laid best=null;List<Choice> row=null;MinePlan plan=null;
            foreach(var w in ways.Where(w=>w.Enough==few)){
                // Combine() lays the merges along it.
                Yaw=w.Field.Yaw;
                foreach(var r in w.Alike.OrderBy(Belts).Take(Alternatives)){
                    if(stop())return ways[0];
                    var p=Plan(r.Select(c=>c.Pose).ToList(),wish.Tech,1,false);
                    if(plan!=null&&Ranked(new[]{plan,p},false).First()==plan)continue;
                    best=w;row=r;plan=p;
                }
            }
            best.Rows[few-1]=row;
            return best;
        }
        // Metres of belt before anything is merged.
        static float Belts(List<Choice> row){
            return row.Sum(c=>c.Feed.Spots.Length*Hop)+row.GroupBy(c=>c.Feed.Track).Sum(t=>(t.Key.End-t.Min(c=>c.Feed.Node))*Hop);
        }
        Laid Settle(Field best,Choice[] spots,Func<bool> stop){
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
            if(stop())return null;
            together.Clear();
            for(int i=0;i<all.Length;i++)all[i].Id=i;
            var plain=Greedy(all);
            int covered=plain.Aggregate(new Mask(),(m,c)=>m.Or(c.Reach)).Count;
            // Belt after belt can come out better than all belts at once.
            if(best.Covered>covered||best.Covered==covered&&best.Picks.Count<plain.Count){plain=best.Picks;covered=best.Covered;}
            var rows=Rows(all,plain,stop).Select(r=>r.Picks.ToList()).ToList();
            if(stop()||rows.Count==0)return null;
            var alike=tight.Select(r=>r.Picks.ToList()).ToList();
            net=null;
            // What the straight belts leave over gets machines of its own.
            if(Sum(rows[Enough-1]).Count<targets.Length){rows=Mend(best,rows,spots,stop);alike.Clear();}
            if(alike.Count==0)alike.Add(rows[Enough-1]);
            if(!wish.Full){
                alike=alike.Select(Needed).ToList();
                int few=alike.Min(r=>r.Count);
                alike=alike.Where(r=>r.Count==few).ToList();
                Enough=few;rows[few-1]=alike[0];
                Shrink(best,rows,alike,spots,stop);
            }
            return new Laid{Field=best,All=all,Rows=rows,Alike=alike,Enough=Enough,GreedyMachines=plain.Count,GreedyVeins=covered};
        }
        // Machines that do not stand along straight belts sometimes work the
        // same veins with one less.
        void Shrink(Field f,List<List<Choice>> rows,List<List<Choice>> alike,Choice[] spots,Func<bool> stop){
            int covered=Sum(rows[Enough-1]).Count;
            if(Enough<2||covered>Enough*(long)spots.Max(s=>s.Reach.Count)-spots.Max(s=>s.Reach.Count))return;
            if(net==null){net=Survey(f);between=Stands(f,spots.Concat(Choices(stop,40,0,.5f,.5f,Turn/2)).ToArray());}
            Func<bool,bool> attempt=load=>{
                var found=Carry(f,new List<Choice>(),Enough-1,load,stop,load).FirstOrDefault(r=>Sum(r).Count>=covered);
                if(found==null)return false;
                found=Needed(found);
                rows[found.Count-1]=found;Enough=found.Count;
                alike.Clear();alike.Add(found);
                return true;
            };
            foreach(bool load in new[]{false,true})if(Enough>1&&!stop())attempt(load);
            if(Enough!=3||stop())return;
            // Two that work it all between them are too few to be met by chance.
            var masks=between.GroupBy(s=>s.From.Reach).ToDictionary(g=>g.Key,g=>g.ToArray());var kinds=masks.Keys.ToArray();var usual=between;
            var pairs=new List<KeyValuePair<Mask,Mask>>();
            for(int i=0;i<kinds.Length;i++)for(int k=i+1;k<kinds.Length;k++)if(kinds[i].Or(kinds[k]).Count>=covered)pairs.Add(new KeyValuePair<Mask,Mask>(kinds[i],kinds[k]));
            foreach(var pair in pairs.OrderByDescending(p=>Math.Min(masks[p.Key].Length,masks[p.Value].Length)).Take(Alternatives)){
                if(stop())break;
                between=masks[pair.Key].Concat(masks[pair.Value]).ToArray();
                if(attempt(false))break;
            }
            between=usual;
        }
        // More machines than the veins need, as long as more ore leaves.
        List<List<Choice>> Spread(Laid laid,Choice[] spots,int[] speeds,int[] limits,double each,Func<bool> stop){
            var best=laid.Field;var all=laid.All;
            // Complete coverage is the starting point. Go round the other
            // faces of the patch, sharing veins even when the first trunk
            // cannot reach them. Only compare ore that can actually leave.
            if(net==null){
                net=Survey(best);
                between=Stands(best,spots.Concat(Choices(stop,40,0,.5f,.5f,Turn/2)).ToArray());
            }
            var start=laid.Rows[laid.Enough-1];
            var extra=Carry(best,start,MostMended,true,stop);
            if(!stop()){
                // Also try independent feeds. An early merge may strand
                // enough free space across several belts for a whole miner.
                extra.AddRange(Carry(best,new List<Choice>(),MostMended,true,stop,true));
            }
            // A short first route can wall off the far half of a patch. Try
            // the perimeter before committing to any trunk, for both modes.
            if(!stop()&&targets.Length>=RingReach)
                extra.AddRange(Carry(best,new List<Choice>(),MostMended,true,stop,true,true));
            // A faster feed can merge earlier and block a useful seat. Retain
            // the best complete layout of each slower grade, including its
            // local moves. All plans use the selected belt when built.
            var prior=new List<List<Choice>>();
            var peaks=new List<List<Choice>>();
            ringFloor=0;
            for(int i=0;i<limits.Length&&!stop();i++){
                slots=limits[i];feedSpeed=speeds[i];
                if(i>0&&slots!=limits[i-1])
                    extra.AddRange(Rows(all,Greedy(all),stop).Select(r=>r.Picks.ToList()));
                if(stop())break;
                var rows=new List<List<Choice>>(laid.Rows);
                seen.Clear();
                foreach(var row in extra)Keep(rows,row,each);
                Smaller(rows,each);
                bool final=i==limits.Length-1;
                var choices=BalancedRows(best,rows,each,stop,prior,final);
                if(!wish.Ring){
                    var top=choices.OrderByDescending(r=>Sum(r).Count).ThenByDescending(r=>Delivered(r,each)).First();
                    if(!final)peaks.Add(top);
                    else foreach(var p in peaks)if(Sum(top).Less(Sum(p)).None&&Delivered(p,each)>Delivered(top,each)+.001)choices.Add(p);
                }
                if(final)return choices;
            }
            return new List<List<Choice>>();
        }
        void Smaller(List<List<Choice>> rows,double each){
            // Redundant miners can be removed without changing the remaining
            // connections. Retain the strongest smaller covers too.
            for(int i=rows.Count-1;i>0;i--){
                var line=rows[i];
                for(int j=0;j<line.Count;j++){
                    var subset=new List<Choice>(line);subset.RemoveAt(j);
                    Keep(rows,subset,each);
                }
            }
            int reached=rows.Max(r=>Sum(r).Count);
            Enough=rows.FindIndex(r=>Sum(r).Count==reached)+1;
        }
        // The game pays each miner for every vein it reaches, including
        // those its neighbours work. Keep a light miner only for unique ore.
        const int RingReach=4;
        double ringFloor;
        readonly List<List<Choice>> seen=new List<List<Choice>>();
        List<List<Choice>> Round(List<List<Choice>> rows,double each){
            var few=Needed(rows[Enough-1]);
            int covered=Sum(few).Count;
            var best=new SortedDictionary<int,List<Choice>>{{few.Count,few}};
            foreach(var row in seen.Concat(rows)){
                if(Sum(row).Count<covered)continue;
                var ring=Thin(row);
                List<Choice> old;
                if(!best.TryGetValue(ring.Count,out old)||Prefer(ring,old,each,true))best[ring.Count]=ring;
            }
            return best.Values.ToList();
        }
        List<List<Choice>> BalancedRows(Field f,List<List<Choice>> rows,double each,Func<bool> stop,List<List<Choice>> prior,bool final){
            var rings=Round(rows,each);
            var peak=rings.OrderByDescending(r=>Delivered(r,each)).ThenByDescending(r=>r.Count).First();
            var cover=Sum(peak);
            double carried=ringFloor;
            ringFloor=Delivered(peak,each);
            StartMoves(false);
            var improved=Balance(f,peak,each,stop);
            if(improved!=peak)rings.Add(improved);
            // A second starting layout can free an outlying vein when
            // moving the closest neighbours still leaves a gap.
            if(improved.Any(p=>p.Reach.Count<RingReach)&&!stop()){
                var next=rings.Where(r=>r!=peak&&r!=improved&&cover.Less(Sum(r)).None)
                    .OrderByDescending(r=>Delivered(r,each)).FirstOrDefault();
                if(next!=null){
                    StartMoves(true);
                    var other=Balance(f,next,each,stop);
                    if(other!=next&&Delivered(other,each)+.001>=ringFloor)rings.Add(other);
                }
            }
            // Protect the amount delivered before upgrading. Repricing a
            // previously blocked miner must not force an avoidable exception.
            var local=rings.OrderByDescending(r=>Delivered(r,each)).First();
            if(prior.Count>0&&cover.Less(Sum(prior.Last())).None)ringFloor=Math.Max(ringFloor,carried);
            foreach(var p in prior.Distinct())if(cover.Less(Sum(p)).None)rings.Add(p);
            var winner=rings.Where(r=>cover.Less(Sum(r)).None&&Delivered(r,each)+.001>=ringFloor)
                .OrderBy(r=>r.Count(p=>p.Reach.Count<RingReach)).ThenByDescending(r=>Delivered(r,each))
                .ThenByDescending(r=>r.Count).First();
            if(!final){
                prior.Add(local);
                prior.Add(winner);
                ringFloor=Delivered(winner,each);
            }
            // Neither mode should miss a better layout found for the other.
            if(!wish.Ring){
                double best=rows.Where(r=>Sum(r).Count>=cover.Count).Max(r=>Delivered(r,each));
                foreach(var r in rings)if(Delivered(r,each)>best+.001)rows.Add(r);
                return rows;
            }
            Enough=1;
            if(!final)return rings;
            // A tight blueprint limit may only fit the old, shorter route.
            foreach(var option in new[]{winner,peak}.Distinct()){
                var joined=Rewire(f,option,each,stop);
                if(joined!=null)rings.Add(joined);
            }
            return rings;
        }
        static List<Choice> Thin(List<Choice> row){
            var left=new List<Choice>(row);
            foreach(var c in row.Where(p=>p.Reach.Count<RingReach).OrderBy(p=>p.Reach.Count)){
                var rest=new Mask();
                foreach(var other in left)if(other!=c)rest=rest.Or(other.Reach);
                if(c.Reach.Less(rest).None)left.Remove(c);
            }
            return left;
        }
        // Use the tangent plane at the ore, not blueprint grid offsets,
        // which change scale at the latitude boundaries.
        double LargestGap(List<Choice> row){
            var frame=MineSpot.Of(ground.Middle,ground.Height,0);
            var angles=row.Select(c=>{
                var p=Flat(frame,c.Pose.Spot.At);
                return Math.Atan2(p.y,p.x);
            }).OrderBy(a=>a).ToArray();
            double gap=angles[0]+2*Math.PI-angles[angles.Length-1];
            for(int i=1;i<angles.Length;i++)gap=Math.Max(gap,angles[i]-angles[i-1]);
            return gap;
        }
        void Keep(List<List<Choice>> rows,List<Choice> row,double each){
            seen.Add(row);
            if(row.Count>rows.Count)rows.Add(row);
            else if(Prefer(row,rows[row.Count-1],each))rows[row.Count-1]=row;
        }
        bool Prefer(List<Choice> a,List<Choice> b,double each,bool ring=false){
            int coverage=Sum(a).Count-Sum(b).Count;
            if(coverage!=0)return coverage>0;
            double gain=Delivered(a,each)-Delivered(b,each);
            if(Math.Abs(gain)>.001)return gain>0;
            if(ring){
                int sparse=a.Count(p=>p.Reach.Count<RingReach)-b.Count(p=>p.Reach.Count<RingReach);
                if(sparse!=0)return sparse<0;
                double gap=LargestGap(a)-LargestGap(b);
                if(Math.Abs(gap)>.001)return gap<0;
            }
            int exits=a.Select(p=>p.Feed.Track).Distinct().Count()-b.Select(p=>p.Feed.Track).Distinct().Count();
            if(exits!=0)return exits<0;
            if(a.Count!=b.Count)return a.Count>b.Count;
            return a.Sum(p=>p.Feed.Spots.Length)<b.Sum(p=>p.Feed.Spots.Length);
        }
        double Delivered(List<Choice> row,double each){
            return row.GroupBy(c=>c.Feed.Track).Sum(l=>{
                double made=l.Sum(c=>c.Load)*each;
                return Math.Min(made,OreSource.OutletRate(feedSpeed,CargoPath.kCargoLength,made));
            });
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
        // What lies across the field does not depend on how much a belt takes.
        readonly Dictionary<float,Field> across=new Dictionary<float,Field>();
        Field Across(int side,float yaw,Choice[] spots){
            Field f;
            if(across.TryGetValue(yaw,out f))return new Field{Side=side,Yaw=yaw,Frame=f.Frame,Stands=f.Stands,Out=f.Out,Border=f.Border,Tracks=f.Tracks};
            across[yaw]=f=new Field{Side=side,Yaw=yaw,Frame=MineSpot.Of(ground.Middle,ground.Height,yaw)};
            f.Stands=Stands(f,spots);
            var ore=ground.Veins.Where(v=>v.Group==group).Select(v=>Flat(f.Frame,v.At)).ToArray();
            float low=ore.Min(p=>p.x)-6,high=ore.Max(p=>p.x)+6,from=ore.Min(p=>p.y)-10,edge=ore.Max(p=>p.y)+1.5f;
            double turn=(side*90-yaw)*Math.PI/180;
            f.Out=new Vector2((float)Math.Sin(turn),(float)Math.Cos(turn));f.Border=ore.Max(p=>Vector2.Dot(p,f.Out))+1.5f;
            f.Tracks=new List<MineTrack>();
            for(float x=low;x<=high;x++){var t=Track(f,x,from,Math.Max(edge,(f.Border-x*f.Out.x)/f.Out.y));if(t!=null)f.Tracks.Add(t);}
            return Across(side,yaw,spots);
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
                if(i==0&&!Forward(s,from,to)||!ground.Passes(from,to))return null;
                feed.Hops[i]=MineGround.Hop(from,to);
            }
            return With(s.From,feed);
        }
        // The rise over a vein counts towards the first turn. Check the
        // actual 3D direction, not just its projection into the field.
        static bool Forward(Stand s,Vector3 from,Vector3 to){
            return Vector3.Dot(s.From.Pose.Spot.Forward,(to-from).normalized)>.61f;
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
            Combine(plan);
            foreach(var stage in plan.Stages())
                foreach(var k in stage.Knots)if(k.Next>=0)stage.Length+=(stage.Knots[k.Next].At-k.At).magnitude;
        }
        // Fit whole sources into as few belts as possible before deciding
        // where they meet. Visit neighbouring sources first to favour short
        // runs. A lone miner can stack. Mixed lanes cannot assume stacks.
        static int[] Pack(MineLane[] lanes,double capacity){
            int n=lanes.Length,best=n,visits=0;
            var answer=Enumerable.Range(0,n).ToArray();
            var bins=new double[n];var trial=new int[n];
            int min=(int)Math.Ceiling(lanes.Sum(l=>Math.Min(capacity,l.Made))/capacity-1e-7);
            Action<int,int> place=null;
            place=(i,used)=>{
                if(used>=best||best==min||++visits>30000)return;
                if(i==n){best=used;Array.Copy(trial,answer,n);return;}
                double amount=Math.Min(capacity,lanes[i].Made);
                for(int k=used-1;k>=0;k--){
                    if(bins[k]+amount>capacity+.0001)continue;
                    trial[i]=k;bins[k]+=amount;place(i+1,used);bins[k]-=amount;
                }
                trial[i]=used;bins[used]=amount;place(i+1,used+1);bins[used]=0;
            };
            place(0,0);
            return answer;
        }
        internal void Combine(MinePlan plan){
            if(plan.Lanes.Count<2)return;
            var frame=MineSpot.Of(ground.Middle,ground.Height,Yaw);
            Func<MineLane,Vector2> end=l=>Flat(frame,plan.Knots[l.Outlet].Spot.At);
            double capacity=OreSource.OutletRate(wish.Belt.Speed,CargoPath.kCargoLength,1);
            while(plan.Lanes.Count>1){
                var lanes=plan.Lanes.OrderBy(l=>end(l).x).ToArray();
                var packed=Pack(lanes,capacity);
                var pairs=from i in Enumerable.Range(0,lanes.Length)
                          from j in Enumerable.Range(i+1,lanes.Length-i-1)
                          where lanes[i].Made+lanes[j].Made<=capacity+.0001
                          orderby packed[i]!=packed[j],j-i,Math.Max(end(lanes[i]).y,end(lanes[j]).y),end(lanes[j]).x-end(lanes[i]).x
                          select new {A=lanes[i],B=lanes[j],Bridge=j>i+1};
                bool joined=false;
                foreach(var pair in pairs){
                    var a=pair.A;var b=pair.B;
                    if(end(b).y>end(a).y){var swap=a;a=b;b=swap;}
                    if(Connect(plan,frame,a,b,pair.Bridge)||Connect(plan,frame,b,a,pair.Bridge)){joined=true;break;}
                }
                if(!joined)break;
            }
        }
        bool Connect(MinePlan plan,MineSpot frame,MineLane trunk,MineLane arm,bool bridge){
            var a=Flat(frame,plan.Knots[trunk.Outlet].At);
            var b=Flat(frame,plan.Knots[arm.Outlet].At);
            float width=Math.Abs(a.x-b.x);
            if(width<.77f)return false;
            // Parallel junctions may share a row. Only the obstacles in
            // the interval between these two stems can force a longer run.
            float low=Math.Min(a.x,b.x),high=Math.Max(a.x,b.x);
            float z=Math.Max(a.y,b.y)+Hop;
            foreach(var m in plan.Miners)foreach(var box in miner.Boxes){
                var obstacle=m.Spot.Box(box);
                var pos=Flat(frame,obstacle.At);float span=obstacle.Round+.5f;
                if(pos.x+span>=low&&pos.x-span<=high)z=Math.Max(z,pos.y+span);
            }
            foreach(var knot in plan.Knots){
                var pos=Flat(frame,knot.At);
                if(pos.x>=low-Lane&&pos.x<=high+Lane)z=Math.Max(z,pos.y+Hop);
            }
            // Cross unrelated ground outlets one level above. Both legs
            // climb before the junction and the combined belt descends.
            if(bridge)z+=3*Hop;
            // The first transverse run may cross a building even when
            // both approaches are clear. Keep the nearest clear junction.
            for(int extra=0;extra<=8;extra++)
                if(JoinAt(plan,frame,trunk,arm,bridge,a,b,z+extra*Hop,0))return true;
            // On adjacent lanes the shorter stem can step in before it
            // meets a wall. Leave space for the final turn into the trunk.
            if(!bridge&&width>=4*Hop&&a.y-b.y>=3*Hop){
                int across=(int)Math.Round(width/Hop);
                for(int step=2;step<=Math.Min(5,across-2);step++)
                    if(JoinAt(plan,frame,trunk,arm,false,a,b,z,step))return true;
            }
            return false;
        }
        bool JoinAt(MinePlan plan,MineSpot frame,MineLane trunk,MineLane arm,bool bridge,Vector2 a,Vector2 b,float z,int turn){
            int over=Math.Max(1,(int)Math.Round(Math.Abs(a.x-b.x)/Hop));
            var main=Stretch(frame,a,z);
            int join=main.Count-1;
            var side=new List<MineKnot>();
            if(turn>0){
                float bend=b.y+Hop;
                side.Add(new MineKnot{Spot=Along(frame,b.x,bend,0,1)});
                for(int i=1;i<=turn;i++)side.Add(new MineKnot{Spot=Along(frame,b.x+(a.x-b.x)*i/over,bend,a.x-b.x,0)});
                b=new Vector2(b.x+(a.x-b.x)*turn/over,bend);
                over-=turn;
            }
            side.AddRange(Stretch(frame,b,z));
            float lift=bridge?Level:0;
            if(bridge)for(int i=0;i<3;i++){
                main[join-i].Lift=lift*(3-i)/3;
                side[side.Count-1-i].Lift=lift*(3-i)/3;
            }
            for(int i=1;i<=(bridge?4:2);i++)main.Add(new MineKnot{Spot=Along(frame,a.x,z+i*Hop,0,1),Lift=lift*Math.Max(0,3-i)/3});
            for(int j=1;j<over;j++)side.Add(new MineKnot{Spot=Along(frame,b.x+(a.x-b.x)*j/over,z,a.x-b.x,0),Lift=lift});
            side.Add(main[join]);
            var exit=main[main.Count-1].Spot;
            if(!ground.Passes(exit.At,exit.At+exit.Forward*(2*Hop)))return false;
            if(!OpenPath(plan,trunk.Outlet,main)||!OpenPath(plan,arm.Outlet,side))return false;
            // Only the two former outlets change. Older links are immutable.
            var prior=new MinePlan{BeforeMerge=plan.BeforeMerge,Free=plan.Free,Covered=plan.Covered,Wet=plan.Wet,
                Rate=plan.Rate,Reserve=plan.Reserve,Blocked=plan.Blocked,Work=plan.Work};
            prior.Miners.AddRange(plan.Miners);
            prior.Knots.AddRange(plan.Knots);
            foreach(var line in plan.Lanes){
                var k=plan.Knots[line.Outlet];
                prior.Knots[line.Outlet]=new MineKnot{Spot=k.Spot,Lift=k.Lift,Slot=k.Slot,Miner=k.Miner};
                prior.Lanes.Add(new MineLane{Machines=line.Machines,Outlet=line.Outlet,Made=line.Made,Rate=line.Rate});
            }
            plan.BeforeMerge=prior;
            int node=plan.Knots.Count+join;
            trunk.Outlet=Extend(plan,trunk.Outlet,main);
            side.RemoveAt(side.Count-1);
            var last=plan.Knots[Extend(plan,arm.Outlet,side)];
            last.Next=node;last.Slot=b.x<a.x?2:3;
            trunk.Machines+=arm.Machines;trunk.Made+=arm.Made;trunk.Rate+=arm.Rate;
            plan.Lanes.Remove(arm);
            return true;
        }
        List<MineKnot> Stretch(MineSpot frame,Vector2 from,float z){
            int count=Math.Max(1,(int)Math.Round((z-from.y)/Hop));
            var steps=new List<MineKnot>();
            for(int j=1;j<=count;j++)steps.Add(new MineKnot{Spot=Along(frame,from.x,from.y+(z-from.y)*j/count,0,1)});
            return steps;
        }
        bool OpenPath(MinePlan plan,int start,List<MineKnot> path){
            var from=plan.Knots[start].At;
            foreach(var s in path){
                float low=ground.Lift(s.Spot);
                if(low<0||low>s.Lift||!ground.Passes(s.Spot,s.Lift)||!ground.Passes(from,s.At))return false;
                var hop=MineGround.Hop(from,s.At);
                foreach(var m in plan.Miners)foreach(var box in miner.Boxes)
                    if(MineBox.Meet(hop,m.Spot.Box(box),MineGround.Spare))return false;
                for(int i=0;i<plan.Knots.Count;i++){
                    var k=plan.Knots[i];
                    if(i==start||k.Next==start)continue;
                    if(k.Next>=0&&MineBox.Meet(hop,MineGround.Hop(k.At,plan.Knots[k.Next].At),MineGround.Spare))return false;
                }
                from=s.At;
            }
            return true;
        }
        static int Extend(MinePlan plan,int start,List<MineKnot> path){
            foreach(var s in path){
                plan.Knots[start].Next=plan.Knots.Count;
                start=plan.Knots.Count;
                plan.Knots.Add(s);
            }
            return start;
        }
        // The belts as walls for poles, without gaps between the pieces, and
        // the place where the player goes on.
        internal static IEnumerable<MineBox> Along(MinePlan plan){
            foreach(var k in plan.Knots){
                yield return MineGround.Clearance(k.At,k.Next<0?k.At+k.Spot.Forward*(2*Hop):plan.Knots[k.Next].At);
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
