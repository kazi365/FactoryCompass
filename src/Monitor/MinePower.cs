using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // Poles for the machines of one plan: every machine covered, all poles in
    // one grid, and a line to the grid that is there already. A long line
    // stands on towers with a wider reach where the player has them.
    internal sealed class MinePower {
        const float Loose=.3f;
        const int Steps=6000,Longest=40;
        // The way left counts for more than the poles so far. Without that every
        // spot of a wide oval is tried before the line passes an obstacle.
        const double Hurry=1.5;
        // Metres of way that foundations under a pole are worth.
        const float Dive=5;
        readonly MineGround ground;
        readonly MineModel pole,far;
        readonly MineBox[] standing;
        // Off the player's belts between their pieces too, and on foundations
        // where it has to be. Large miners keep the poles they have always had.
        readonly bool aside;
        readonly List<MineSpot> placed=new List<MineSpot>();
        // Grid nodes near enough to matter, those of a fed grid first.
        readonly MineNode[] fed,every;
        MinePower(MineGround ground,MineModel pole,MineModel far,IEnumerable<MineBox> standing,bool aside){
            this.ground=ground;this.pole=pole;this.far=far!=null&&far.Link>pole.Link?far:null;this.standing=standing.ToArray();this.aside=aside;
            float edge=ground.Range+30;
            every=ground.Nodes.Where(n=>(n.At-ground.Middle).magnitude<edge).ToArray();
            fed=every.Where(n=>n.Live).OrderBy(n=>(n.At-ground.Middle).sqrMagnitude).Take(300).ToArray();
        }
        // How many fields no pole leads to, by way of the others or not. The game
        // links two nodes within the longer of their two reaches.
        internal static List<List<KeyValuePair<Vector3,float>>> Apart(List<KeyValuePair<Vector3,float>> grid,List<List<KeyValuePair<Vector3,float>>> fields){
            var left=fields.Where(f=>f.Count>0).ToList();var live=grid;
            while(left.Count>0&&live.Count>0){
                var next=left.Where(f=>f.Any(a=>live.Any(b=>(a.Key-b.Key).sqrMagnitude<=Math.Max(a.Value,b.Value)*Math.Max(a.Value,b.Value)))).ToList();
                left.RemoveAll(next.Contains);
                live=next.SelectMany(f=>f).ToList();
            }
            return left;
        }
        // A machine that no pole reaches: the field it counted on has moved or is
        // not there.
        internal static bool Bare(MinePlan plan,IEnumerable<MineNode> nodes){
            return plan.Miners.Any(m=>!nodes.Any(n=>Inside(n,m.Spot)));
        }
        internal static void Join(MineGround ground,MinePlan plan,MineModel machine,MineModel pole,Func<bool> stop,MineModel far=null){
            var spots=plan.Miners.Select(m=>m.Spot).ToArray();
            float near=ground.Gap();
            plan.Gap=near;
            if(pole==null){
                plan.Powered=spots.All(s=>ground.Nodes.Any(n=>n.Live&&Inside(n,s)));
                if(plan.Powered)plan.Gap=0;
                return;
            }
            new MinePower(ground,pole,far,spots.SelectMany(s=>machine.Boxes.Select(s.Box)).Concat(MineSearch.Along(plan)),machine.Ported).Run(plan,spots,stop);
        }
        // PowerSystem.OnNodeAdded measures from the place on the ground to the
        // place of the machine, both on the same height.
        static bool Inside(MineNode node,MineSpot machine){return (node.At-machine.At).magnitude<=node.Cover-Loose;}
        void Run(MinePlan plan,MineSpot[] machines,Func<bool> stop){
            var open=machines.Where(m=>!fed.Any(n=>Inside(n,m))).ToList();
            if(open.Count==0){plan.Powered=true;plan.Gap=0;return;}
            var spots=Around(open);
            var chosen=new List<MineSpot>();
            while(open.Count>0&&!stop()){
                MineSpot best=default(MineSpot);int most=0;float away=0;bool dry=false;
                foreach(var s in spots){
                    int count=open.Count(m=>(m.At-s.At).magnitude<=pole.Cover-Loose);
                    if(count==0||!Spaced(s.At,chosen))continue;
                    // A second dry pole costs no foundations. Only use water
                    // if none on land can reach any remaining machine.
                    bool land=!aside||ground.Dry(s,pole);
                    if(!land&&dry||land==dry&&count<most)continue;
                    float far=Away(s.At,chosen);
                    if(land==dry&&count==most&&far>=away)continue;
                    best=s;most=count;away=far;dry=land;
                }
                // Too crowded for a pole: the player has to help with the rest.
                if(most==0)break;
                chosen.Add(best);
                open.RemoveAll(m=>(m.At-best.At).magnitude<=pole.Cover-Loose);
            }
            bool covered=open.Count==0;
            // One pole after the other joins what is connected already.
            var goals=new List<MineNode>(fed);bool grid=false,whole=true;
            var left=chosen.OrderBy(s=>Away(s.At,new List<MineSpot>())).ToList();
            var joined=new List<MineSpot>();
            if(left.Count>0){
                var way=goals.Count==0?null:Lead(left[0].At,goals,chosen,plan.Towers,stop);
                grid=way!=null;
                if(grid)joined.AddRange(way);
                placed.AddRange(plan.Towers);
                joined.Add(left[0]);left.RemoveAt(0);
            }
            while(left.Count>0&&!stop()){
                var next=left.OrderBy(s=>joined.Min(j=>(j.At-s.At).sqrMagnitude)).First();
                left.Remove(next);
                var ends=joined.Select(j=>new MineNode{At=j.At,Link=pole.Link}).ToList();
                if(grid)ends.AddRange(fed);
                ends.AddRange(plan.Towers.Select(t=>new MineNode{At=t.At,Link=far.Link}));
                var way=Route(next.At,ends,chosen.Concat(joined).ToList(),pole,stop);
                if(way==null)whole=false;else joined.AddRange(way);
                joined.Add(next);
            }
            plan.Poles.AddRange(joined);
            if(aside)plan.WetPoles=joined.Count(s=>!ground.Dry(s,pole))+plan.Towers.Count(s=>!ground.Dry(s,far));
            plan.Powered=covered&&whole&&grid;
            plan.Gap=grid?0:fed.Length==0||joined.Count==0?ground.Gap():fed.Min(n=>joined.Min(j=>(j.At-n.At).magnitude-Math.Max(n.Link,pole.Link)));
        }
        // How far a spot is from the grid and from the poles chosen so far.
        float Away(Vector3 at,List<MineSpot> chosen){
            float a=fed.Length==0?0:fed.Min(n=>(n.At-at).magnitude),b=chosen.Count==0?0:chosen.Min(c=>(c.At-at).magnitude);
            return a+b;
        }
        List<MineSpot> Around(List<MineSpot> machines){
            var list=new List<MineSpot>();
            int reach=(int)pole.Cover;
            foreach(var m in machines){
                var flat=MineSpot.Of(m.At,ground.Height,0);
                for(int x=-reach;x<=reach;x++)for(int y=-reach;y<=reach;y++){
                    if(x*x+y*y>pole.Cover*pole.Cover)continue;
                    var s=MineSpot.Of(flat.Place(new Vector3(x,0,y)),ground.Height,0);
                    if(Stands(s,pole))list.Add(s);
                }
            }
            return list;
        }
        bool Stands(MineSpot s,MineModel m){
            foreach(var b in m.Boxes){
                var box=s.Box(b);
                if(aside&&ground.OnBelt(box))return false;
                foreach(var w in standing)if(MineBox.Meet(box,w,MineGround.Spare))return false;
            }
            return Spaced(s.At,placed)&&ground.Free(s,m,aside);
        }
        // CheckBuildConditions keeps 3.5 m between two nodes of any kind.
        bool Spaced(Vector3 at,List<MineSpot> own){
            foreach(var n in every)if((n.At-at).sqrMagnitude<3.6f*3.6f)return false;
            foreach(var o in own)if((o.At-at).sqrMagnitude<3.6f*3.6f)return false;
            return true;
        }
        sealed class Stop {
            internal MineSpot Spot;
            internal Stop Before;
            internal int Count;
            internal float Rest;
        }
        static float Rest(Vector3 at,List<MineNode> goals,MineModel m){
            return goals.Min(g=>(g.At-at).magnitude-Math.Max(g.Link,m.Link))+Loose;
        }
        // From the field to the grid. The poles are returned, or null when there
        // is no way. A gap that one pole closes gets no tower.
        List<MineSpot> Lead(Vector3 from,List<MineNode> goals,List<MineSpot> own,List<MineSpot> towers,Func<bool> stop){
            if(far==null)return Route(from,goals,own,pole,stop);
            if(Rest(from,goals,pole)<=pole.Link){
                var near=Route(from,goals,own,pole,stop);
                if(near!=null&&near.Count<=1)return near;
            }
            var way=Route(from,goals,own,far,stop);
            if(way==null)return Route(from,goals,own,pole,stop);
            towers.AddRange(way);
            return new List<MineSpot>();
        }
        // Few of `m` between a pole and any of the goals, round what stands in
        // the way. Null when there is no way.
        List<MineSpot> Route(Vector3 from,List<MineNode> goals,List<MineSpot> own,MineModel m,Func<bool> stop){
            Func<Vector3,float> rest=at=>Rest(at,goals,m);
            var open=new SortedDictionary<double,Stop>();var seen=new HashSet<long>();
            Action<Stop> add=s=>{
                double key=s.Count+(aside&&!ground.Dry(s.Spot,m)?Dive:0)+Hurry*Math.Max(0,s.Rest)/(m.Link-Loose)+s.Rest*1e-4;
                while(open.ContainsKey(key))key+=1e-9;
                open.Add(key,s);
            };
            var first=new Stop{Spot=MineSpot.Of(from,ground.Height,0),Rest=Rest(from,goals,pole)};
            if(first.Rest<=0)return new List<MineSpot>();
            add(first);
            for(int k=0;k<Steps&&open.Count>0&&!stop();k++){
                var key=open.Keys.First();var now=open[key];open.Remove(key);
                if(now.Rest<=0){
                    var way=new List<MineSpot>();
                    for(var s=now;s.Before!=null;s=s.Before)way.Add(s.Spot);
                    return way;
                }
                if(now.Count>=Longest)continue;
                foreach(float part in new[]{1f,.85f,.7f,.5f,.3f})for(int turn=0;turn<360;turn+=15){
                    float length=(m.Link-Loose)*part;
                    double a=turn*Math.PI/180;
                    var s=MineSpot.Of(now.Spot.Place(new Vector3((float)Math.Sin(a)*length,0,(float)Math.Cos(a)*length)),ground.Height,0);
                    long cell=((Mathf.RoundToInt(s.At.x/2)+512L)*1048576+Mathf.RoundToInt(s.At.y/2)+512)*1048576+Mathf.RoundToInt(s.At.z/2)+512;
                    if((s.At-ground.Middle).magnitude>ground.Range||seen.Contains(cell))continue;
                    if((s.At-now.Spot.At).magnitude>m.Link-.1f||!Spaced(s.At,own)||!Stands(s,m))continue;
                    seen.Add(cell);
                    add(new Stop{Spot=s,Before=now,Count=now.Count+1,Rest=rest(s.At)});
                }
            }
            return null;
        }
    }
}
