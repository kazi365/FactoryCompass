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
        internal Vector2 Span;
        internal bool Small;
        internal static MineSketch Of(MineGround ground,MinePlan plan,MineModel machine,MineModel pole,int group,MineModel far=null){
            var s=new MineSketch{Small=machine.Ported};
            var flat=MineSpot.Of(ground.Middle,ground.Height,0);
            Func<Vector3,Vector2> see=p=>{var d=p-flat.At;return new Vector2(Vector3.Dot(d,flat.Right),Vector3.Dot(d,flat.Forward));};
            Func<MineBox,Vector2[]> outline=b=>new[]{see(b.At-b.X*b.Half.x-b.Z*b.Half.z),see(b.At+b.X*b.Half.x-b.Z*b.Half.z),
                see(b.At+b.X*b.Half.x+b.Z*b.Half.z),see(b.At-b.X*b.Half.x+b.Z*b.Half.z)};
            var mined=new HashSet<int>(plan.Miners.SelectMany(m=>m.Veins));
            foreach(var v in ground.Veins)
                if((v.At-ground.Middle).sqrMagnitude<3600)s.Veins.Add(new Dot{At=see(v.At),Own=v.Group==group,Mined=mined.Contains(v.Id),Taken=v.Taken});
            // Small collider feet are part of the same rig, not extra miners.
            foreach(var m in plan.Miners){
                var body=machine.Boxes.OrderByDescending(b=>b.Half.x*b.Half.z).First();
                var line=outline(m.Spot.Box(body));s.Machines.Add(line);if(m.Wet)s.Wet.Add(line);
            }
            foreach(var k in plan.Knots)if(k.Next>=0){s.Belts.Add(see(k.Spot.At));s.Belts.Add(see(plan.Knots[k.Next].Spot.At));}
            foreach(var l in plan.Lanes){var end=plan.Knots[l.Outlet].Spot;s.Outlets.Add(see(end.At));s.Outlets.Add(see(end.At+end.Forward)-see(end.At));}
            foreach(var w in ground.Walls)if((w.At-ground.Middle).sqrMagnitude<3600)s.Walls.Add(outline(w));
            // The game links every pair within reach, the nearest one is
            // enough to see where the line runs.
            var ends=ground.Nodes.Where(n=>n.Live).ToList();
            foreach(var t in plan.Poles.Select(p=>new {p.At,pole.Link}).Concat(plan.Towers.Select(p=>new {p.At,far.Link}))){
                var p=t;
                s.Poles.Add(see(p.At));
                var near=ends.Where(n=>(n.At-p.At).magnitude<=Math.Max(n.Link,p.Link)).OrderBy(n=>(n.At-p.At).sqrMagnitude).Take(1).ToArray();
                if(near.Length>0){s.Links.Add(see(p.At));s.Links.Add(see(near[0].At));}
                ends.Add(new MineNode{At=p.At,Link=p.Link});
            }
            var seen=s.Veins.Where(v=>v.Own).Select(v=>v.At).Concat(s.Machines.SelectMany(m=>m)).Concat(s.Belts).ToArray();
            if(seen.Length==0)return s;
            var low=new Vector2(seen.Min(p=>p.x),seen.Min(p=>p.y));var high=new Vector2(seen.Max(p=>p.x),seen.Max(p=>p.y));
            s.Middle=(low+high)*.5f;
            s.Span=high-low;
            return s;
        }
    }
    public sealed class MineMap : MaskableGraphic {
        internal MineSketch Sketch;
        internal Color Ore;
        static readonly Color Pole=new Color(.45f,.74f,1),Amber=new Color(1,.75f,.25f),
            Edge=new Color(.42f,.9f,.91f),Core=new Color(.085f,.31f,.40f),Rim=new Color(.1f,.47f,.53f),
            Wall=new Color(.45f,.55f,.68f,.21f),Dark=new Color(.02f,.06f,.11f),Belt=new Color(.56f,.75f,.86f),Idle=new Color(.45f,.55f,.64f);
        static void Arrow(VertexHelper mesh,Vector2 at,Vector2 way,float size,Color tone){
            var side=new Vector2(-way.y,way.x)*size;
            int n=mesh.currentVertCount;
            mesh.AddVert(at+side,tone,Vector2.zero);mesh.AddVert(at+way*size*1.55f,tone,Vector2.zero);mesh.AddVert(at-side,tone,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);
        }
        static void Rig(VertexHelper mesh,Vector2[] c,bool fill,bool small){
            var edge=fill?Amber:Edge;
            var center=(c[0]+c[2])*.5f;
            var x=(c[1]-c[0])*.5f;var y=(c[3]-c[0])*.5f;
            float hub=Mathf.Min(x.magnitude,y.magnitude);
            Quad(mesh,c,Core);
            for(int j=0;j<4;j++)SiteGlobe.Stroke(mesh,c[j],c[(j+1)%4],fill?2.5f:1.4f,edge);
            if(hub<4)return;
            foreach(int side in new[]{-1,1}){
                var rail=center+x*(side*.74f);
                SiteGlobe.Stroke(mesh,rail-y*.72f,rail+y*.72f,hub*.26f,Rim);
            }
            SiteGlobe.Disk(mesh,center,hub*.65f,Dark,Dark,12);
            SiteGlobe.Disk(mesh,center,hub*.48f,Core,Rim,12);
            SiteGlobe.Disk(mesh,center,hub*.26f,edge,edge,8);
            if(small)SiteGlobe.Stroke(mesh,center-y*.87f-x*.5f,center-y*.87f+x*.5f,2,edge);
        }
        protected override void OnPopulateMesh(VertexHelper mesh){
            mesh.Clear();
            if(Sketch==null)return;
            var r=rectTransform.rect;
            float k=Mathf.Min((r.width-82)/Mathf.Max(19,Sketch.Span.x),(r.height-66)/Mathf.Max(19,Sketch.Span.y));
            Func<Vector2,Vector2> on=p=>r.center+(p-Sketch.Middle)*k;
            Func<Vector2,bool> inside=p=>p.x>r.xMin+6&&p.x<r.xMax-6&&p.y>r.yMin+6&&p.y<r.yMax-6;
            var grid=new Color(.45f,.69f,.8f,.075f);
            float step=Mathf.Max(24,k*4);
            for(float x=r.center.x%step+r.xMin+step;x<r.xMax;x+=step)
                SiteGlobe.Stroke(mesh,new Vector2(x,r.yMin+5),new Vector2(x,r.yMax-5),1,grid);
            for(float y=r.yMin+step;y<r.yMax;y+=step)
                SiteGlobe.Stroke(mesh,new Vector2(r.xMin+5,y),new Vector2(r.xMax-5,y),1,grid);
            Arrow(mesh,new Vector2(r.xMin+21,r.yMax-41),Vector2.up,5,Belt);
            foreach(var w in Sketch.Walls){
                if(mesh.currentVertCount>11000)break;
                var c=w.Select(on).ToArray();
                if(c.All(inside))Quad(mesh,c,Wall);
            }
            for(int i=0;i+1<Sketch.Links.Count;i+=2){
                Vector2 a=on(Sketch.Links[i]),b=on(Sketch.Links[i+1]);
                if(!inside(a)&&!inside(b))continue;
                var v=(b-a).normalized;
                for(float d=0;d<(b-a).magnitude;d+=9){
                    var start=a+v*d;var end=start+v*4;
                    if(inside(start)&&inside(end))SiteGlobe.Stroke(mesh,start,end,1.35f,new Color(.35f,.68f,1,.6f));
                }
            }
            float size=Mathf.Clamp(k*.49f,3,6);
            foreach(var v in Sketch.Veins){
                var at=on(v.At);
                if(!inside(at)||mesh.currentVertCount>26000)continue;
                var tone=v.Mined?Ore:Idle;
                if(!v.Own&&!v.Mined)tone.a=.36f;
                SiteGlobe.Disk(mesh,at,size+1.1f,Dark,Dark,8);
                SiteGlobe.Disk(mesh,at,v.Mined?size:size*.7f,Color.Lerp(tone,Color.white,.38f),tone,6);
            }
            for(int i=0;i+1<Sketch.Belts.Count&&mesh.currentVertCount<48000;i+=2){
                Vector2 a=on(Sketch.Belts[i]),b=on(Sketch.Belts[i+1]);
                if(!inside(a)||!inside(b))continue;
                SiteGlobe.Stroke(mesh,a,b,5.2f,Dark);
                SiteGlobe.Stroke(mesh,a,b,3.2f,Belt);
                if(i%8==0)Arrow(mesh,(a+b)*.5f,(b-a).normalized,3.6f,Color.white);
            }
            foreach(var m in Sketch.Machines){
                var c=m.Select(on).ToArray();
                if(c.All(inside))Rig(mesh,c,Sketch.Wet.Contains(m),Sketch.Small);
            }
            for(int i=0;i+1<Sketch.Outlets.Count;i+=2){
                Vector2 at=on(Sketch.Outlets[i]),way=Sketch.Outlets[i+1].normalized;
                if(inside(at))Arrow(mesh,at,way,6.5f,Color.white);
            }
            foreach(var p in Sketch.Poles){
                var at=on(p);
                if(inside(at)){SiteGlobe.Disk(mesh,at,6,Dark,Dark,4);SiteGlobe.Disk(mesh,at,5,Pole,Pole,4);}
            }
        }
        static void Quad(VertexHelper mesh,Vector2[] c,Color tone){
            int n=mesh.currentVertCount;
            foreach(var p in c)mesh.AddVert(p,tone,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }
    }
}
