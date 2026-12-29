using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    internal sealed class MinePose {
        internal MineSpot Spot;
        internal Vector2 Offset;
        // Veins the game will hand to this machine.
        internal int[] Veins;
        // The player has to lay foundations under it first.
        internal bool Wet;
        // The belt from its outlet, for a miner that needs one.
        internal MineFeed Feed;
    }
    // One number of machines on a field, ready to be built.
    internal sealed class MinePlan {
        internal readonly List<MinePose> Miners=new List<MinePose>();
        internal readonly List<MineSpot> Poles=new List<MineSpot>();
        // The long way to the grid, on towers with a wide reach.
        internal readonly List<MineSpot> Towers=new List<MineSpot>();
        internal readonly List<MineKnot> Knots=new List<MineKnot>();
        internal readonly List<MineLane> Lanes=new List<MineLane>();
        // Veins of the field worked by this plan, and all it has free.
        internal int Covered,Free;
        // Short reaches retained for coverage in the ordinary ring only.
        internal int ShortMiners;
        internal bool BelowRingRate;
        // Machines and poles that need foundations first.
        internal int Wet,WetPoles;
        // Items a minute with full power, and what the ground holds for it.
        internal double Rate,Reserve;
        // Items a minute the belts have no room for, and metres of belt.
        internal double Blocked,Length;
        // Square metres of the box round machines and belts.
        internal double Area;
        // Watts with every machine running.
        internal double Work;
        // Metres from the last pole to the grid: zero when joined, infinite
        // without a grid, NaN without a pole to build.
        internal float Gap=float.NaN;
        internal bool Powered;
        internal BlueprintData Sheet;
        // Retain the last feasible stage when an extra junction would
        // consume the last blueprint slots or the only space for a pole.
        internal MinePlan BeforeMerge;
        internal IEnumerable<MinePlan> Stages(){
            for(var p=this;p!=null;p=p.BeforeMerge)yield return p;
        }
        // The cell the paste tool points at, and the middle of the machines.
        internal Vector3 Pos,Center;
    }

    // Where the machines of one field stand. Runs on a worker.
    internal sealed partial class MineSearch {
        internal const int Most=12;
        const int Kept=6,Width=40,WideAlong=120,Tries=60;
        const float Turn=15;
        // Set of veins, by their place in the list of the field.
        struct Mask : IEquatable<Mask> {
            internal ulong A,B;
            internal const int Size=128;
            internal void Set(int i){if(i<64)A|=1ul<<i;else B|=1ul<<(i-64);}
            internal bool Has(int i){return ((i<64?A>>i:B>>(i-64))&1)!=0;}
            internal Mask And(Mask o){return new Mask{A=A&o.A,B=B&o.B};}
            internal Mask Or(Mask o){return new Mask{A=A|o.A,B=B|o.B};}
            internal Mask Less(Mask o){return new Mask{A=A&~o.A,B=B&~o.B};}
            internal bool None {get{return (A|B)==0;}}
            internal int Count {get{return Bits(A)+Bits(B);}}
            public bool Equals(Mask o){return A==o.A&&B==o.B;}
            public override bool Equals(object o){return o is Mask&&Equals((Mask)o);}
            public override int GetHashCode(){return (A*31+B).GetHashCode();}
            static int Bits(ulong v){
                v-=(v>>1)&0x5555555555555555ul;
                v=(v&0x3333333333333333ul)+((v>>2)&0x3333333333333333ul);
                return (int)(((v+(v>>4)&0x0f0f0f0f0f0f0f0ful)*0x0101010101010101ul)>>56);
            }
        }
        sealed class Choice {
            internal int Id;
            internal MinePose Pose;
            internal Mask Reach;
            internal MineBox[] Boxes;
            internal MineFeed Feed {get{return Pose.Feed;}}
            internal int Load {get{return Pose.Veins.Length;}}
        }
        sealed class Row {
            internal Choice[] Picks;
            internal Mask Reach;
            internal int Total;
        }
        readonly MineGround ground;
        readonly MineModel miner;
        readonly int group;
        readonly EVeinType type;
        readonly MineVein[] targets,near;
        // PlanetPhysics.HashPhysBlock of each vein near by.
        readonly int[] blocks;
        internal readonly MineFrame Frame;
        internal readonly bool Oil;
        internal int Free {get{return targets.Length;}}
        // How many machines work all that can be worked. More of them share
        // veins, which adds to the rate and empties the field sooner.
        internal int Enough;
        // Machines and veins of the plain way: always the best next place.
        internal int GreedyMachines,GreedyVeins;

        internal MineSearch(MineGround ground,MineModel miner,int group,EVeinType type,MineWish wish=null){
            this.wish=wish??new MineWish();this.ground=ground;this.miner=miner;this.group=group;this.type=type;Oil=miner.Oil;
            targets=ground.Veins.Where(v=>v.Group==group&&v.Type==type&&!v.Taken&&v.Amount>0).Take(Mask.Size).ToArray();
            near=ground.Veins.Where(v=>v.Type!=EVeinType.Oil).ToArray();
            blocks=near.Select(v=>PlanetPhysics.HashPhysBlock(v.At)).ToArray();
            Frame=new MineFrame(ground.Middle,ground.Segments,ground.Radius);
        }
        // One plan for each number of machines, the one with a single machine
        // first.
        internal List<List<MinePose>> Run(Func<bool> stop){
            var plans=new List<List<MinePose>>();
            if(targets.Length==0)return plans;
            if(miner.Ported)return AlongBelts(stop);
            if(Oil){
                var wells=Wells(stop);
                for(int n=1;n<=wells.Count;n++)plans.Add(wells.Take(n).ToList());
                Enough=plans.Count;
                return plans;
            }
            var all=Choices(stop,Kept,3);
            if(all.Length==0||stop())return plans;
            var plain=Greedy(all);
            GreedyMachines=plain.Count;GreedyVeins=plain.Aggregate(new Mask(),(m,c)=>m.Or(c.Reach)).Count;
            foreach(var row in Rows(all,plain,stop))plans.Add(row.Picks.Select(c=>c.Pose).ToList());
            if(!wish.Full&&plans.Count>0){
                var few=Ranked(tight.Select(r=>Plan(Needed(r.Picks).Select(c=>c.Pose).ToList(),1,1,false)),false).First().Miners;
                Enough=few.Count;plans[Enough-1]=few;
            }
            return plans;
        }

        // Every spot worth a look: a metre apart, in steps of 15 degrees. Of
        // the spots that work the same veins only `most` are kept, `apart`
        // metres from each other, because the machines must not stand in each
        // other. The spots can be moved and turned off the usual ones.
        Choice[] Choices(Func<bool> stop,int most,float apart,float right=0,float up=0,float turned=0,Func<MineSpot,bool> wanted=null){
            var kept=new Dictionary<Mask,List<Raw>>();
            foreach(var r in Raws(stop,right,up,turned)){
                if(wanted!=null&&!wanted(r.Pose.Spot))continue;
                List<Raw> list;
                if(!kept.TryGetValue(r.Reach,out list))kept[r.Reach]=list=new List<Raw>();
                var at=r.Pose.Spot.At;
                if(apart>0&&list.Any(p=>(p.Pose.Spot.At-at).sqrMagnitude<apart*apart)||list.Count>=most)continue;
                lock(r)if(!r.Known){
                    r.Known=true;r.Free=ground.Free(r.Pose.Spot,miner,miner.Ported);
                    if(r.Free){r.Pose.Wet=miner.Ported&&!ground.Dry(r.Pose.Spot,miner);r.Boxes=miner.Boxes.Select(r.Pose.Spot.Box).ToArray();}
                }
                if(r.Free)list.Add(r);
            }
            int id=0;
            return kept.Values.SelectMany(k=>k).OrderByDescending(r=>r.Reach.Count).ThenByDescending(r=>r.Pose.Veins.Length)
                .Select(r=>new Choice{Id=id++,Pose=r.Pose,Reach=r.Reach,Boxes=r.Boxes}).ToArray();
        }
        // A spot that works at least one vein. Whether the machine fits there
        // is only looked up when it matters.
        sealed class Raw {
            internal MinePose Pose;
            internal Mask Reach;
            internal MineBox[] Boxes;
            internal bool Known,Free;
        }
        // Each side the belts could leave on asks for the same spots again.
        // The searches of the sides share them, whoever is first works them out.
        sealed class Shelf {internal List<Raw> All;}
        Dictionary<Vector3,Shelf> shelves=new Dictionary<Vector3,Shelf>();
        List<Raw> Raws(Func<bool> stop,float right,float up,float turned){
            Shelf shelf;var key=new Vector3(right,up,turned);
            lock(shelves)if(!shelves.TryGetValue(key,out shelf))shelves[key]=shelf=new Shelf();
            lock(shelf){
                if(shelf.All!=null)return shelf.All;
                var all=Reaching(stop,right,up,turned);
                // Cut short it is no use to anyone.
                if(!stop())shelf.All=all;
                return all;
            }
        }
        List<Raw> Reaching(Func<bool> stop,float right,float up,float turned){
            var all=new List<Raw>();
            float ahead=MineGround.Ahead(miner),round=MineGround.Rough(miner);
            var frame=MineSpot.Of(ground.Middle,ground.Height,0);
            float west=float.MaxValue,east=float.MinValue,south=float.MaxValue,north=float.MinValue;
            foreach(var v in targets){
                var d=v.At.normalized*ground.Height-frame.At;
                float x=Vector3.Dot(d,frame.Right),y=Vector3.Dot(d,frame.Forward);
                west=Math.Min(west,x);east=Math.Max(east,x);south=Math.Min(south,y);north=Math.Max(north,y);
            }
            for(float x=west-9+right;x<=east+9;x++){
                if(stop())break;
                for(float y=south-9+up;y<=north+9;y++){
                    var place=frame.Place(new Vector3(x,0,y));
                    var there=place.normalized*ground.Height;int rough=0;
                    foreach(var v in targets)if((v.At-there).sqrMagnitude<round*round)rough++;
                    if(rough==0)continue;
                    for(float yaw=turned;yaw<360;yaw+=Turn){
                        // The middle of the reach is what matters, the machine
                        // stands in front of it.
                        var middle=MineSpot.Of(place,ground.Height,yaw);
                        var offset=Frame.Offset(middle.At+middle.Forward*ahead);
                        var spot=Frame.Spot(offset,yaw);
                        var reach=new Mask();var ids=new List<int>();
                        if(!Reached(spot,ids)||ids.Count==0)continue;
                        for(int i=0;i<targets.Length;i++)if(ids.Contains(targets[i].Id))reach.Set(i);
                        if(reach.None)continue;
                        all.Add(new Raw{Pose=new MinePose{Spot=spot,Offset=offset,Veins=ids.ToArray()},Reach=reach});
                    }
                }
            }
            return all;
        }
        // False when the game would see two kinds of ore, or might count a
        // vein differently.
        bool Reached(MineSpot spot,List<int> ids){
            float far=MineGround.Far(miner);int home=-1;var middle=spot.At-spot.Forward*(miner.Large?10:1.2f);
            for(int i=0;i<near.Length;i++){
                var v=near[i];
                if((v.At-spot.At).sqrMagnitude>far*far)continue;
                var side=MineGround.Covers(miner,spot,v.At);
                if(side==MineGround.Reach.Out)continue;
                if(side==MineGround.Reach.Edge||v.Type!=type)return false;
                if(home<0)home=PlanetPhysics.HashPhysBlock(middle);
                if(!MineGround.Seen(miner,middle,home,blocks[i]))return false;
                ids.Add(v.Id);
            }
            return true;
        }
        readonly Dictionary<long,bool> together=new Dictionary<long,bool>();
        bool Fits(Choice a,Choice b){
            if(a==b||a.Feed!=null&&!Shares(a,b))return false;
            if((a.Pose.Spot.At-b.Pose.Spot.At).sqrMagnitude>45*45)return true;
            long key=a.Id<b.Id?a.Id*4294967296L+b.Id:b.Id*4294967296L+a.Id;
            bool fits;
            if(!together.TryGetValue(key,out fits)){
                fits=true;
                foreach(var x in a.Boxes)foreach(var y in b.Boxes)if(fits&&MineBox.Meet(x,y,MineGround.Spare))fits=false;
                if(fits&&a.Feed!=null)fits=Beside(a,b);
                together[key]=fits;
            }
            return fits;
        }
        List<Choice> Greedy(Choice[] all){
            var picked=new List<Choice>();var reach=new Mask();
            while(picked.Count<Most){
                Choice best=null;int gain=0;
                foreach(var c in all){
                    int more=c.Reach.Less(reach).Count;
                    if(more>gain&&picked.All(p=>Fits(p,c))&&Room(picked,c)){gain=more;best=c;}
                }
                if(best==null)break;
                picked.Add(best);reach=reach.Or(best.Reach);
            }
            return picked;
        }
        // Without the machines whose veins the others work as well.
        static List<Choice> Needed(IEnumerable<Choice> row){
            var left=row.ToList();
            for(int i=left.Count-1;i>=0&&left.Count>1;i--){
                var rest=new Mask();
                for(int k=0;k<left.Count;k++)if(k!=i)rest=rest.Or(left[k].Reach);
                if(left[i].Reach.Less(rest).None)left.RemoveAt(i);
            }
            return left;
        }
        // Every row found that works as much as the best with as few machines.
        List<Row> tight=new List<Row>();
        // For each number of machines the rows with the most veins are carried
        // on. The plain way takes part, so the outcome is never worse.
        List<Row> Rows(Choice[] all,List<Choice> plain,Func<bool> stop){
            var best=new List<Row>();
            var rows=new List<Row>{new Row{Picks=new Choice[0]}};
            var follow=new Row{Picks=new Choice[0]};
            int end=plain.Count;bool whole=false;
            // Along belts the first machines decide where there is room for the
            // later ones, so more of the beginnings are kept.
            int wide=miner.Ported?WideAlong:Width;
            var order=new long[all.Length];
            for(int n=0;n<end&&!stop();n++){
                var next=new List<Row>();
                foreach(var row in rows){
                    // The most new veins first, then the most veins at all.
                    int open=0,taken=0;
                    foreach(var c in all){
                        int gain=c.Reach.Less(row.Reach).Count;
                        if(gain>0||whole)order[open++]=c.Id-((gain*256L+Math.Min(255,c.Pose.Veins.Length))<<32);
                    }
                    Array.Sort(order,0,open);
                    for(int k=0;k<open&&taken<Tries;k++){
                        var c=all[(int)(order[k]&0xffffffffL)];
                        if(!row.Picks.All(p=>Fits(p,c))||!Room(row.Picks,c))continue;
                        next.Add(Join(row,c));taken++;
                    }
                }
                if(n<plain.Count){follow=Join(follow,plain[n]);next.Add(follow);}
                if(next.Count==0)break;
                rows=next.OrderByDescending(r=>r.Reach.Count).ThenByDescending(r=>r.Total)
                    .GroupBy(r=>r.Reach).SelectMany(g=>g.Take(3)).Take(whole?8:wide).ToList();
                // From here on another machine only shares veins.
                bool more=best.Count==0||rows[0].Reach.Count>best[best.Count-1].Reach.Count;
                if(more&&(!whole||!miner.Ported)){
                    Enough=n+1;int full=rows[0].Reach.Count;
                    tight=next.Where(r=>r.Reach.Count==full).Take(400).ToList();
                }
                best.Add(rows[0]);
                if(whole)continue;
                if(rows[0].Reach.Count==targets.Length||n+1==plain.Count){
                    if(miner.Ported&&!wish.Full)break;
                    whole=true;end=Most;
                }
            }
            return best;
        }
        static Row Join(Row row,Choice c){
            return new Row{Picks=row.Picks.Concat(new[]{c}).ToArray(),Reach=row.Reach.Or(c.Reach),Total=row.Total+c.Pose.Veins.Length};
        }
        // An extractor stands right on its well, only the turn is free.
        List<MinePose> Wells(Func<bool> stop){
            var list=new List<MinePose>();var standing=new List<MineBox>();
            foreach(var v in targets.OrderByDescending(v=>v.Amount)){
                if(stop()||list.Count>=Most)break;
                for(float yaw=0;yaw<360;yaw+=Turn){
                    var offset=Frame.Offset(v.At);var spot=Frame.Spot(offset,yaw);
                    var boxes=miner.Boxes.Select(spot.Box).ToArray();
                    if(boxes.Any(b=>standing.Any(o=>MineBox.Meet(b,o,MineGround.Spare)))||!ground.Free(spot,miner))continue;
                    standing.AddRange(boxes);
                    list.Add(new MinePose{Spot=spot,Offset=offset,Veins=new[]{v.Id}});
                    break;
                }
            }
            return list;
        }

        // All veins first. Then either the most ore that leaves, or the fewest
        // machines and of those the least ground for the ore they bring.
        internal static IOrderedEnumerable<MinePlan> Ranked(IEnumerable<MinePlan> plans,bool full){
            if(!full)return plans.OrderByDescending(p=>p.Covered).ThenBy(p=>p.Miners.Count).ThenBy(p=>Math.Round(p.Blocked,4)).ThenBy(p=>p.Lanes.Count)
                .ThenBy(p=>Math.Round(p.Area/Math.Max(1,p.Rate),4)).ThenBy(p=>p.Length);
            // Among plans retaining the original rate, prefer fewer exceptions.
            // A lower rate is a last resort under blueprint or power constraints.
            return plans.OrderByDescending(p=>p.Covered).ThenBy(p=>p.BelowRingRate?int.MaxValue:p.ShortMiners)
                .ThenByDescending(p=>Math.Round(p.Rate,4)).ThenBy(p=>p.Lanes.Count)
                .ThenByDescending(p=>p.Miners.Count).ThenBy(p=>p.Wet).ThenBy(p=>p.Length);
        }
        // Limits count belts and power poles too. If no plan fits, retain
        // the best one so the page can explain what is missing.
        // Without `wire` nobody asked for poles. With it a plan may give up a
        // merge to make room for one, but where machines are to be few neither
        // veins nor another machine.
        internal static MinePlan SelectPlan(IEnumerable<MinePlan> plans,int limit,Action<MinePlan> wire,Func<bool> stop,bool full){
            MinePlan first=null,fit=null;
            foreach(var plan in Ranked(plans.SelectMany(p=>p.Stages()),full)){
                if(stop())return null;
                if(!full&&fit!=null&&(plan.Covered<fit.Covered||plan.Miners.Count!=fit.Miners.Count))break;
                int parts=plan.Miners.Count+plan.Knots.Count;
                if(first!=null&&limit>0&&parts>limit)continue;
                if(wire!=null)wire(plan);
                if(first==null)first=plan;
                if(limit>0&&parts+plan.Poles.Count+plan.Towers.Count>limit)continue;
                if(fit==null)fit=plan;
                if(wire==null||plan.Powered)return plan;
                if(float.IsInfinity(plan.Gap))break;
            }
            return fit??first;
        }
        // The numbers a player decides on, before anything stands.
        // MinerComponent.InternalUpdate: every vein in reach adds its share to
        // the speed, and an item costs `cost` of the vein it comes from.
        internal MinePlan Plan(List<MinePose> poses,double tech,double cost,bool endless){
            var plan=new MinePlan{Free=targets.Length,Wet=poses.Count(p=>p.Wet)};
            plan.Miners.AddRange(poses);
            var veins=ground.Veins.ToDictionary(v=>v.Id);
            var reached=new HashSet<int>(poses.SelectMany(p=>p.Veins));
            plan.Covered=targets.Count(v=>reached.Contains(v.Id));
            double each=ResourceSurvey.PerMinute(miner.Period,10000,tech);
            plan.Rate=poses.Sum(p=>Oil?p.Veins.Sum(i=>(double)veins[i].Amount*VeinData.oilSpeedMultiplier):p.Veins.Length)*each;
            plan.Reserve=Oil?double.NaN:endless||cost<=0?double.PositiveInfinity:reached.Sum(i=>{
                // Miners that stand there already take their share.
                int own=poses.Count(p=>p.Veins.Contains(i));
                return (double)veins[i].Amount*own/(own+veins[i].Miners);
            })/cost;
            plan.Work=poses.Count*(double)miner.Work*60;
            if(miner.Ported)Lay(plan,each);
            int shortMiners=wish.Ring&&miner.Ported?poses.Count(p=>targets.Count(v=>p.Veins.Contains(v.Id))<RingReach):0;
            foreach(var stage in plan.Stages()){
                stage.ShortMiners=shortMiners;
                stage.BelowRingRate=wish.Ring&&stage.Rate+.001<ringFloor;
                stage.Area=Ground(stage);
            }
            return plan;
        }
        // The smallest box round everything, turned as it fits best.
        double Ground(MinePlan plan){
            var frame=MineSpot.Of(ground.Middle,ground.Height,0);var points=plan.Knots.Select(k=>Flat(frame,k.Spot.At)).ToList();
            foreach(var m in plan.Miners)foreach(var body in miner.Boxes){
                var b=m.Spot.Box(body);
                for(int i=-1;i<=1;i+=2)for(int k=-1;k<=1;k+=2)points.Add(Flat(frame,b.At+b.X*(b.Half.x*i)+b.Z*(b.Half.z*k)));
            }
            double least=double.MaxValue;
            for(int turn=0;turn<90;turn+=15){
                double c=Math.Cos(turn*Math.PI/180),s=Math.Sin(turn*Math.PI/180);
                double wide=points.Max(p=>p.x*c+p.y*s)-points.Min(p=>p.x*c+p.y*s),high=points.Max(p=>p.y*c-p.x*s)-points.Min(p=>p.y*c-p.x*s);
                least=Math.Min(least,wide*high);
            }
            return least;
        }
        // One cell of plan with everything at its offset from there.
        internal void Draw(MinePlan plan,MineModel pole,string name,string version,MineModel far=null){
            var parts=new List<BlueprintBuilding>();
            foreach(var m in plan.Miners)parts.Add(Part(parts.Count,miner,m.Offset,m.Spot.Yaw,
                // The first 2048 numbers belong to its station. Left at zero the
                // game keeps its own settings and adds the veins behind them.
                miner.Large?new int[2048]:new int[0]));
            AddBelts(plan,parts);
            foreach(var p in plan.Poles)parts.Add(Part(parts.Count,pole,Frame.Offset(p.At),0,new int[0]));
            foreach(var p in plan.Towers)parts.Add(Part(parts.Count,far,Frame.Offset(p.At),0,new int[0]));
            plan.Sheet=new BlueprintData{time=DateTime.Now,gameVersion=version,shortDesc=name,desc="",author="",externalFields="",customVersion="",
                layout=EIconLayout.OneIcon,icon0=miner.Item,dragBoxSize_x=1,dragBoxSize_y=1,primaryAreaIdx=0,
                areas=new[]{new BlueprintArea{index=0,parentIndex=-1,tropicAnchor=0,areaSegments=ground.Segments,width=1,height=1}},
                buildings=parts.ToArray()};
            var middle=plan.Miners.Aggregate(Vector3.zero,(sum,m)=>sum+m.Spot.At)/plan.Miners.Count;
            plan.Pos=Frame.Anchor*ground.Height;plan.Center=middle.normalized*ground.Height;
        }
        static BlueprintBuilding Part(int index,MineModel m,Vector2 at,float yaw,int[] settings){
            return new BlueprintBuilding{index=index,areaIndex=0,itemId=(short)m.Item,modelIndex=(short)m.Model,
                localOffset_x=at.x,localOffset_x2=at.x,localOffset_y=at.y,localOffset_y2=at.y,yaw=yaw,yaw2=yaw,parameters=settings,content=""};
        }
    }
}
