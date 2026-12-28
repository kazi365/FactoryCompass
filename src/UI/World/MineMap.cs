using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    // A field seen from above, north on top, in metres round its middle. Made
    // on the worker together with the plan, only drawn from here.
    internal sealed class MineSketch {
        internal struct Dot {
            internal Vector2 At;
            // Belongs to the field, is worked by this plan, or by a miner
            // that stands already.
            internal bool Own,Mined,Taken;
        }
        internal readonly List<Dot> Veins=new List<Dot>();
        internal readonly List<Vector2[]> Machines=new List<Vector2[]>(),Walls=new List<Vector2[]>();
        // Outlines that need foundations first.
        internal readonly HashSet<Vector2[]> Wet=new HashSet<Vector2[]>();
        internal readonly List<Vector2> Poles=new List<Vector2>();
        internal readonly List<Vector2> Links=new List<Vector2>();
        // Pieces of belt from one end to the other, and for each outlet its
        // place and the way the ore goes on.
        internal readonly List<Vector2> Belts=new List<Vector2>(),Outlets=new List<Vector2>();
        internal Vector2 Middle;
        internal float Half=10;
        internal static MineSketch Of(MineGround ground,MinePlan plan,MineModel machine,MineModel pole,int group){
            var s=new MineSketch();
            var flat=MineSpot.Of(ground.Middle,ground.Height,0);
            Func<Vector3,Vector2> see=p=>{var d=p-flat.At;return new Vector2(Vector3.Dot(d,flat.Right),Vector3.Dot(d,flat.Forward));};
            Func<MineBox,Vector2[]> outline=b=>new[]{see(b.At-b.X*b.Half.x-b.Z*b.Half.z),see(b.At+b.X*b.Half.x-b.Z*b.Half.z),
                see(b.At+b.X*b.Half.x+b.Z*b.Half.z),see(b.At-b.X*b.Half.x+b.Z*b.Half.z)};
            var mined=new HashSet<int>(plan.Miners.SelectMany(m=>m.Veins));
            foreach(var v in ground.Veins)
                if((v.At-ground.Middle).sqrMagnitude<3600)s.Veins.Add(new Dot{At=see(v.At),Own=v.Group==group,Mined=mined.Contains(v.Id),Taken=v.Taken});
            foreach(var m in plan.Miners)foreach(var b in machine.Boxes){var line=outline(m.Spot.Box(b));s.Machines.Add(line);if(m.Wet)s.Wet.Add(line);}
            foreach(var k in plan.Knots)if(k.Next>=0){s.Belts.Add(see(k.Spot.At));s.Belts.Add(see(plan.Knots[k.Next].Spot.At));}
            foreach(var l in plan.Lanes){var end=plan.Knots[l.Outlet].Spot;s.Outlets.Add(see(end.At));s.Outlets.Add(see(end.At+end.Forward)-see(end.At));}
            foreach(var w in ground.Walls)if((w.At-ground.Middle).sqrMagnitude<3600)s.Walls.Add(outline(w));
            // The game links every pair within reach, the nearest one is
            // enough to see where the line runs.
            var ends=ground.Nodes.Where(n=>n.Live).ToList();
            foreach(var p in plan.Poles){
                s.Poles.Add(see(p.At));
                var near=ends.Where(n=>(n.At-p.At).magnitude<=Math.Max(n.Link,pole.Link)).OrderBy(n=>(n.At-p.At).sqrMagnitude).Take(1).ToArray();
                if(near.Length>0){s.Links.Add(see(p.At));s.Links.Add(see(near[0].At));}
                ends.Add(new MineNode{At=p.At,Link=pole.Link});
            }
            var seen=s.Veins.Where(v=>v.Own).Select(v=>v.At).Concat(s.Machines.SelectMany(m=>m)).Concat(s.Belts).ToArray();
            if(seen.Length==0)return s;
            var low=new Vector2(seen.Min(p=>p.x),seen.Min(p=>p.y));var high=new Vector2(seen.Max(p=>p.x),seen.Max(p=>p.y));
            s.Middle=(low+high)*.5f;
            s.Half=Math.Max(10,Math.Max((high.x-low.x)*.5f,(high.y-low.y)*.5f)+3);
            return s;
        }
    }
    public sealed class MineMap : MaskableGraphic {
        internal MineSketch Sketch;
        internal Color Ore;
        static readonly Color Pole=new Color(1f,.86f,.42f),Machine=new Color(.30f,.83f,.91f,.20f),Edge=new Color(.30f,.83f,.91f,.9f),
            Wall=new Color(.45f,.55f,.68f,.35f),Dark=new Color(.02f,.06f,.11f),Belt=new Color(.93f,.96f,.98f),Idle=new Color(.45f,.55f,.64f);
        protected override void OnPopulateMesh(VertexHelper mesh){
            mesh.Clear();
            if(Sketch==null)return;
            var r=rectTransform.rect;float k=Mathf.Min(r.width,r.height)*.5f/Sketch.Half;
            Func<Vector2,Vector2> on=p=>r.center+(p-Sketch.Middle)*k;
            Func<Vector2,bool> inside=p=>p.x>r.xMin+5&&p.x<r.xMax-5&&p.y>r.yMin+5&&p.y<r.yMax-5;
            foreach(var w in Sketch.Walls){
                var c=w.Select(on).ToArray();
                if(c.All(inside))Quad(mesh,c,Wall);
            }
            foreach(var m in Sketch.Machines){
                var c=m.Select(on).ToArray();
                if(!c.All(inside))continue;
                Quad(mesh,c,Machine);
                for(int i=0;i<4;i++)SiteGlobe.Stroke(mesh,c[i],c[(i+1)%4],1.4f,Sketch.Wet.Contains(m)?Pole:Edge);
            }
            for(int i=0;i+1<Sketch.Belts.Count;i+=2){
                Vector2 a=on(Sketch.Belts[i]),b=on(Sketch.Belts[i+1]);
                if(inside(a)&&inside(b))SiteGlobe.Stroke(mesh,a,b,2.2f,Belt);
            }
            for(int i=0;i+1<Sketch.Outlets.Count;i+=2){
                Vector2 at=on(Sketch.Outlets[i]),way=Sketch.Outlets[i+1].normalized,side=new Vector2(-way.y,way.x);
                if(!inside(at))continue;
                int n=mesh.currentVertCount;
                foreach(var p in new[]{at+side*6,at+way*10,at-side*6})mesh.AddVert(p,Belt,Vector2.zero);
                mesh.AddTriangle(n,n+1,n+2);
            }
            for(int i=0;i+1<Sketch.Links.Count;i+=2){
                Vector2 a=on(Sketch.Links[i]),b=on(Sketch.Links[i+1]);
                if(!inside(a)&&!inside(b))continue;
                // Cut where the line leaves the picture.
                if(!inside(a)){var t=a;a=b;b=t;}
                if(!inside(b)){
                    float low=0,high=1;
                    for(int n=0;n<12;n++){float half=(low+high)*.5f;if(inside(Vector2.Lerp(a,b,half)))low=half;else high=half;}
                    b=Vector2.Lerp(a,b,low);
                }
                SiteGlobe.Stroke(mesh,a,b,1.3f,Pole);
            }
            float size=Mathf.Clamp(k*.55f,2.5f,6);
            foreach(var v in Sketch.Veins){
                var at=on(v.At);
                if(!inside(at))continue;
                SiteGlobe.Disk(mesh,at,size+1.2f,Dark,Dark,10);
                var tone=v.Mined?Ore:Idle;
                if(!v.Own&&!v.Mined)tone.a=.45f;
                SiteGlobe.Disk(mesh,at,v.Mined?size:size*.7f,tone,tone,10);
            }
            foreach(var p in Sketch.Poles){
                var at=on(p);
                if(inside(at)){SiteGlobe.Disk(mesh,at,4.6f,Dark,Dark,4);SiteGlobe.Disk(mesh,at,3.6f,Pole,Pole,4);}
            }
        }
        static void Quad(VertexHelper mesh,Vector2[] c,Color tone){
            int n=mesh.currentVertCount;
            foreach(var p in c)mesh.AddVert(p,tone,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }
    }
}
