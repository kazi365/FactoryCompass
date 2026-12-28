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
    }
    // One number of machines on a field, ready to be built.
    internal sealed class MinePlan {
        internal readonly List<MinePose> Miners=new List<MinePose>();
        internal readonly List<MineSpot> Poles=new List<MineSpot>();
        // Veins of the field worked by this plan, and all it has free.
        internal int Covered,Free;
        // Items a minute with full power, and what the ground holds for it.
        internal double Rate,Reserve;
        // Watts with every machine running.
        internal double Work;
        // Metres from the last pole to the grid: zero when joined, infinite
        // without a grid, NaN without a pole to build.
        internal float Gap=float.NaN;
        internal bool Powered;
        internal BlueprintData Sheet;
        // The cell the paste tool points at, and the middle of the machines.
        internal Vector3 Pos,Center;
    }

    // Where the machines of one field stand. Runs on a worker.
    internal sealed class MineSearch {
        internal const int Most=12;
        const int Kept=6,Width=40,Tries=60,Extra=3;
        const float Turn=15;
        // Set of veins, by their place in the list of the field.
        struct Mask : IEquatable<Mask> {
            internal ulong A,B;
            internal const int Size=128;
            internal void Set(int i){if(i<64)A|=1ul<<i;else B|=1ul<<(i-64);}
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
        internal readonly MineFrame Frame;
        internal readonly bool Oil;
        internal int Free {get{return targets.Length;}}
        // How many machines work all that can be worked. More of them share
        // veins, which adds to the rate and empties the field sooner.
        internal int Enough;
        // Machines and veins of the plain way: always the best next place.
        internal int GreedyMachines,GreedyVeins;

        internal MineSearch(MineGround ground,MineModel miner,int group,EVeinType type){
            this.ground=ground;this.miner=miner;this.group=group;this.type=type;Oil=miner.Oil;
            targets=ground.Veins.Where(v=>v.Group==group&&v.Type==type&&!v.Taken&&v.Amount>0).Take(Mask.Size).ToArray();
            near=ground.Veins.Where(v=>v.Type!=EVeinType.Oil).ToArray();
            Frame=new MineFrame(ground.Middle,ground.Segments,ground.Radius);
        }
        // One plan for each number of machines, the one with a single machine
        // first.
        internal List<List<MinePose>> Run(Func<bool> stop){
            var plans=new List<List<MinePose>>();
            if(targets.Length==0)return plans;
            if(Oil){
                var wells=Wells(stop);
                for(int n=1;n<=wells.Count;n++)plans.Add(wells.Take(n).ToList());
                Enough=plans.Count;
                return plans;
            }
            var all=Choices(stop);
            if(all.Length==0||stop())return plans;
            var plain=Greedy(all);
            GreedyMachines=plain.Count;GreedyVeins=plain.Aggregate(new Mask(),(m,c)=>m.Or(c.Reach)).Count;
            foreach(var row in Rows(all,plain,stop))plans.Add(row.Picks.Select(c=>c.Pose).ToList());
            return plans;
        }

        // Every spot worth a look: a metre apart, in steps of 15 degrees. Of
        // the spots that work the same veins a few are kept, because the
        // machines must not stand in each other.
        Choice[] Choices(Func<bool> stop){
            var kept=new Dictionary<Mask,List<MinePose>>();
            var frame=MineSpot.Of(ground.Middle,ground.Height,0);
            float west=float.MaxValue,east=float.MinValue,south=float.MaxValue,north=float.MinValue;
            foreach(var v in targets){
                var d=v.At.normalized*ground.Height-frame.At;
                float x=Vector3.Dot(d,frame.Right),y=Vector3.Dot(d,frame.Forward);
                west=Math.Min(west,x);east=Math.Max(east,x);south=Math.Min(south,y);north=Math.Max(north,y);
            }
            for(float x=west-9;x<=east+9;x++){
                if(stop())break;
                for(float y=south-9;y<=north+9;y++)for(float yaw=0;yaw<360;yaw+=Turn){
                    // The middle of the reach is what matters, the machine
                    // stands ten metres in front of it.
                    var middle=MineSpot.Of(frame.Place(new Vector3(x,0,y)),ground.Height,yaw);
                    int rough=0;
                    foreach(var v in targets)if((v.At-middle.At).sqrMagnitude<121)rough++;
                    if(rough==0)continue;
                    var offset=Frame.Offset(middle.At+middle.Forward*10);
                    var spot=Frame.Spot(offset,yaw);
                    var reach=new Mask();var ids=new List<int>();
                    if(!Reached(spot,ids)||ids.Count==0)continue;
                    for(int i=0;i<targets.Length;i++)if(ids.Contains(targets[i].Id))reach.Set(i);
                    if(reach.None)continue;
                    List<MinePose> list;
                    if(!kept.TryGetValue(reach,out list))kept[reach]=list=new List<MinePose>();
                    if(list.Any(p=>(p.Spot.At-spot.At).sqrMagnitude<9))continue;
                    if(list.Count>=Kept||!ground.Free(spot,miner))continue;
                    list.Add(new MinePose{Spot=spot,Offset=offset,Veins=ids.ToArray()});
                }
            }
            int id=0;
            return kept.SelectMany(k=>k.Value.Select(p=>new {k.Key,Pose=p})).OrderByDescending(c=>c.Key.Count).ThenByDescending(c=>c.Pose.Veins.Length)
                .Select(c=>new Choice{Id=id++,Pose=c.Pose,Reach=c.Key,Boxes=miner.Boxes.Select(c.Pose.Spot.Box).ToArray()}).ToArray();
        }
        // False when the game would see two kinds of ore, or might count a
        // vein differently.
        bool Reached(MineSpot spot,List<int> ids){
            foreach(var v in near){
                if((v.At-spot.At).sqrMagnitude>420)continue;
                var side=MineGround.Covers(spot,v.At);
                if(side==MineGround.Reach.Out)continue;
                if(side==MineGround.Reach.Edge||v.Type!=type)return false;
                ids.Add(v.Id);
            }
            return true;
        }
        readonly Dictionary<long,bool> together=new Dictionary<long,bool>();
        bool Fits(Choice a,Choice b){
            if(a==b)return false;
            if((a.Pose.Spot.At-b.Pose.Spot.At).sqrMagnitude>45*45)return true;
            long key=a.Id<b.Id?a.Id*4294967296L+b.Id:b.Id*4294967296L+a.Id;
            bool fits;
            if(!together.TryGetValue(key,out fits)){
                fits=true;
                foreach(var x in a.Boxes)foreach(var y in b.Boxes)if(fits&&MineBox.Meet(x,y,MineGround.Spare))fits=false;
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
                    if(more>gain&&picked.All(p=>Fits(p,c))){gain=more;best=c;}
                }
                if(best==null)break;
                picked.Add(best);reach=reach.Or(best.Reach);
            }
            return picked;
        }
        // For each number of machines the rows with the most veins are carried
        // on. The plain way takes part, so the outcome is never worse.
        List<Row> Rows(Choice[] all,List<Choice> plain,Func<bool> stop){
            var best=new List<Row>();
            var rows=new List<Row>{new Row{Picks=new Choice[0]}};
            var follow=new Row{Picks=new Choice[0]};
            int end=plain.Count;bool whole=false;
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
                        if(!row.Picks.All(p=>Fits(p,c)))continue;
                        next.Add(Join(row,c));taken++;
                    }
                }
                if(n<plain.Count){follow=Join(follow,plain[n]);next.Add(follow);}
                if(next.Count==0)break;
                rows=next.OrderByDescending(r=>r.Reach.Count).ThenByDescending(r=>r.Total)
                    .GroupBy(r=>r.Reach).SelectMany(g=>g.Take(3)).Take(whole?8:Width).ToList();
                // From here on another machine only shares veins.
                bool more=best.Count==0||rows[0].Reach.Count>best[best.Count-1].Reach.Count;
                if(more)Enough=n+1;
                best.Add(rows[0]);
                if(whole)continue;
                if(rows[0].Reach.Count==targets.Length||n+1==plain.Count){whole=true;end=Math.Min(Most,Enough+Extra);}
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

        // The numbers a player decides on, before anything stands.
        // MinerComponent.InternalUpdate: every vein in reach adds its share to
        // the speed, and an item costs `cost` of the vein it comes from.
        internal MinePlan Plan(List<MinePose> poses,double tech,double cost,bool endless){
            var plan=new MinePlan{Free=targets.Length};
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
            return plan;
        }
        // One cell of plan with everything at its offset from there.
        internal void Draw(MinePlan plan,MineModel pole,string name,string version){
            var parts=new List<BlueprintBuilding>();
            foreach(var m in plan.Miners)parts.Add(Part(parts.Count,miner,m.Offset,m.Spot.Yaw,
                // The first 2048 numbers belong to its station. Left at zero the
                // game keeps its own settings and adds the veins behind them.
                miner.Large?new int[2048]:new int[0]));
            foreach(var p in plan.Poles)parts.Add(Part(parts.Count,pole,Frame.Offset(p.At),0,new int[0]));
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
