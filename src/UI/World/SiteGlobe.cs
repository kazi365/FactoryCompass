using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace FactoryCompass {
    // A shared camera survives diagnostic redraws. Geometry belongs to the
    // canvas. No per-pixel texture, extra scene camera or world objects.
    internal sealed class GlobeView {
        internal float Longitude,Latitude,Zoom=1;
        internal int Planet,Entity;
        internal bool Dragging;
        struct Landmark {
            internal Vector3 Start,End;
            internal bool Machine;
            internal Landmark(Vector3 start,Vector3 end,bool machine){Start=start;End=end;Machine=machine;}
        }
        List<Landmark> context=new List<Landmark>();
        WeakReference factory;
        long sampled;
        bool changed;
        Vector3 sampledPlayer;
        IEnumerator<int> reading;
        internal void Reset(){
            if(reading!=null)reading.Dispose();
            reading=null;factory=null;context.Clear();Entity=Planet=0;
        }
        internal bool Tick(long deadline){
            if(Planet==0||Dragging)return false;
            var f=FactoryLocations.Planet(Planet);
            if(f==null||f.entityPool==null){Reset();return false;}
            long tick=GameMain.gameTick;
            if(factory==null||factory.Target!=f||tick<sampled){
                if(reading!=null)reading.Dispose();
                reading=null;context.Clear();factory=new WeakReference(f);
            }else if(reading==null&&tick-sampled<300)return false;
            if(reading==null){sampled=tick;reading=ReadContext(f).GetEnumerator();}
            return ScanBudget.Step(ref reading,deadline)&&changed;
        }
        IEnumerable<int> ReadContext(PlanetFactory f){
            var nextContext=new List<Landmark>();
            int end=Math.Min(f.entityCursor,f.entityPool.Length);
            var traffic=f.cargoTraffic;
            // Bound both traversal and generated UI vertices on industrial planets.
            int step=Math.Max(1,(end+5999)/6000);
            int inspected=0;
            for(int i=1;i<end&&nextContext.Count<3200;i+=step){
                if((inspected++&31)==0)yield return 0;
                var e=f.entityPool[i];
                if(e.id!=i||e.pos.sqrMagnitude<1)continue;
                if(e.assemblerId>0||e.labId>0||e.storageId>0||e.stationId>0||e.powerGenId>0||e.minerId>0){
                    nextContext.Add(new Landmark(e.pos.normalized,Vector3.zero,true));continue;
                }
                int belt=e.beltId;
                if(traffic==null||traffic.beltPool==null||belt<=0||belt>=Math.Min(traffic.beltCursor,traffic.beltPool.Length))continue;
                var b=traffic.beltPool[belt];int next=b.outputId;
                if(b.id!=belt||next<=0||next>=Math.Min(traffic.beltCursor,traffic.beltPool.Length))continue;
                int target=traffic.beltPool[next].entityId;
                if(traffic.beltPool[next].id!=next||target<=0||target>=end||f.entityPool[target].id!=target)continue;
                nextContext.Add(new Landmark(e.pos.normalized,f.entityPool[target].pos.normalized,false));
            }
            var player=GameMain.localPlanet==f.planet&&GameMain.mainPlayer!=null?GameMain.mainPlayer.position:Vector3.zero;
            bool playerMoved=(sampledPlayer-player).sqrMagnitude>.25f;
            if(playerMoved)sampledPlayer=player;
            changed=playerMoved||nextContext.Count!=context.Count;
            for(int i=0;!changed&&i<context.Count;i++){
                if((i&127)==0)yield return 0;
                var a=context[i];var b=nextContext[i];
                changed=a.Machine!=b.Machine||a.Start!=b.Start||a.End!=b.End;
            }
            if(changed)context=nextContext;
        }
        internal void Draw(SiteGlobe globe,VertexHelper mesh){
            var belt=new Color(.42f,.70f,.90f,.34f);
            var building=new Color(.35f,.8f,.94f,.58f);
            foreach(var point in context){
                Vector2 start,finish;
                if(!globe.Project(point.Start,out start))continue;
                if(point.Machine){
                    float half=Mathf.Min(3f,.85f*Zoom);
                    SiteGlobe.Stroke(mesh,start-Vector2.right*half,start+Vector2.right*half,2*half,building);
                }else if(globe.Project(point.End,out finish))
                    SiteGlobe.Stroke(mesh,start,finish,.85f,belt);
            }
        }
        internal void Focus(FactoryPlace point){
            Planet=point.Planet;Entity=point.Entity;
            Turn(point.Position.normalized);
        }
        internal void Turn(Vector3 n){
            Longitude=Mathf.Atan2(n.x,-n.z);
            Latitude=Mathf.Asin(Mathf.Clamp(n.y,-1f,1f));
        }
    }
    internal struct VeinMark {
        internal Vector3 Way;
        internal EVeinType Type;
        internal int Count;
        internal long Amount;
    }
    // What a player needs to see for choosing a place. Filled by the scan of
    // one planet, only drawn from here.
    internal sealed class GlobeMarks {
        internal const int Veins=0,Plant=1,Power=2,Free=3;
        internal bool[] Show;
        internal List<VeinMark> Ores=new List<VeinMark>();
        // Two ends for each link of the grid.
        internal List<Vector3> Links=new List<Vector3>();
        internal Vector3[] Shops=new Vector3[0],Spots=new Vector3[0];
        internal SiteTiles Tiles;
        internal int Chosen=-1;
        static readonly Color[] tones={new Color(.45f,.68f,.92f),new Color(.93f,.55f,.32f),new Color(.68f,.62f,.90f),new Color(.80f,.86f,.92f),
            new Color(.77f,.70f,.58f),new Color(.56f,.58f,.66f),new Color(.62f,.42f,.86f),new Color(.52f,.88f,1f),new Color(.93f,.97f,1f),
            new Color(.88f,.58f,1f),new Color(.45f,.90f,.52f),new Color(.34f,.78f,.66f),new Color(.72f,.90f,.38f),new Color(.95f,.45f,.76f)};
        internal static Color Tone(EVeinType type){return tones[Mathf.Clamp((int)type-1,0,tones.Length-1)];}
        internal static readonly Color Dry=new Color(.38f,.86f,.55f),Wet=new Color(.42f,.58f,.92f),Wire=new Color(1f,.86f,.42f),Shop=new Color(.98f,.62f,.85f);
        // The mesh of one canvas element ends at 65000 corners.
        const int Full=60000;
        internal void Draw(SiteGlobe globe,VertexHelper mesh,GlobeView view){
            Vector2 p,q;
            float grow=Mathf.Min(view.Zoom,3);
            if(Show[Free]&&Tiles!=null)Tiles.Each((way,dry)=>{
                Vector2 at;
                if(mesh.currentVertCount>Full||!globe.Project(way,out at))return;
                float half=2.3f*grow;var tone=dry?Dry:Wet;tone.a=dry?.42f:.26f;
                SiteGlobe.Stroke(mesh,at-Vector2.right*half,at+Vector2.right*half,2*half,tone);
            });
            if(Show[Plant])view.Draw(globe,mesh);
            if(Show[Power]){
                var tone=Wire;tone.a=.6f;
                for(int i=0;i+1<Links.Count&&mesh.currentVertCount<Full;i+=2)
                    if(globe.Project(Links[i],out p)&&globe.Project(Links[i+1],out q))SiteGlobe.Stroke(mesh,p,q,1.1f,tone);
            }
            if(Show[Veins])foreach(var ore in Ores){
                if(mesh.currentVertCount>Full||!globe.Project(ore.Way,out p))continue;
                float size=(3+Mathf.Min(2.5f,ore.Count*.12f))*Mathf.Min(1.6f,.8f+.2f*view.Zoom);
                SiteGlobe.Disk(mesh,p,size+1.3f,new Color(.02f,.06f,.11f),new Color(.02f,.06f,.11f),4);
                SiteGlobe.Disk(mesh,p,size,Tone(ore.Type),Tone(ore.Type),4);
            }
            if(Show[Plant])foreach(var shop in Shops)if(globe.Project(shop,out p)){
                SiteGlobe.Disk(mesh,p,6.5f,new Color(.02f,.06f,.11f),new Color(.02f,.06f,.11f),12);
                SiteGlobe.Disk(mesh,p,5,Shop,Shop,12);
            }
            for(int i=0;i<Spots.Length;i++)if(i!=Chosen)Spot(globe,mesh,i);
            if(Chosen>=0&&Chosen<Spots.Length)Spot(globe,mesh,Chosen);
        }
        void Spot(SiteGlobe globe,VertexHelper mesh,int i){
            Vector2 p;
            if(!globe.Project(Spots[i],out p))return;
            bool on=i==Chosen;
            var fill=on?new Color(1f,.72f,.29f):new Color(.89f,1f,1f);
            if(on)SiteGlobe.Disk(mesh,p,19,new Color(1f,.66f,.15f,.6f),Color.clear,24);
            SiteGlobe.Disk(mesh,p,10.5f,new Color(.02f,.06f,.11f),new Color(.02f,.06f,.11f),20);
            SiteGlobe.Disk(mesh,p,9,fill,fill,20);
            Digit(mesh,p,i+1);
        }
        // Seven strokes, from the top bar clockwise, the middle one last.
        static readonly int[] segments={0,0x06,0x5b,0x4f,0x66,0x6d,0x7d,0x07,0x7f,0x6f};
        static void Digit(VertexHelper mesh,Vector2 at,int n){
            if(n<1||n>9)return;
            const float w=2.4f,h=4.6f;
            var ends=new[]{new Vector2(-w,h),new Vector2(w,h),new Vector2(w,h),new Vector2(w,0),new Vector2(w,0),new Vector2(w,-h),new Vector2(w,-h),new Vector2(-w,-h),
                new Vector2(-w,-h),new Vector2(-w,0),new Vector2(-w,0),new Vector2(-w,h),new Vector2(-w,0),new Vector2(w,0)};
            if(n==1)at.x-=w;
            for(int i=0;i<7;i++)if((segments[n]>>i&1)!=0)SiteGlobe.Stroke(mesh,at+ends[2*i],at+ends[2*i+1],1.7f,new Color(.03f,.07f,.12f));
        }
        internal static int Nearest(SiteGlobe globe,IEnumerable<Vector3> ways,Vector2 at,float reach){
            int best=-1,i=0;Vector2 p;
            foreach(var way in ways){
                if(globe.Project(way,out p)&&(p-at).magnitude<=reach){reach=(p-at).magnitude;best=i;}
                i++;
            }
            return best;
        }
    }
    public sealed class SiteGlobe : MaskableGraphic,IBeginDragHandler,IDragHandler,IEndDragHandler,IScrollHandler,IPointerClickHandler {
        internal GlobeView View;
        internal GlobeMarks Marks;
        // The place on the ground, the numbered spot and the vein under the
        // pointer. The last two are -1 where there is none.
        internal Action<Vector3,int,int> Pick;
        internal Vector3 Target,Player;
        internal Vector3[] Others;
        // Rings of latitude to light up, north and south.
        internal LatitudeZone Zone;
        internal bool Whole;
        GlobeFrame frame;
        float radius;
        Vector2 middle;
        static readonly Color Wire=new Color(.22f,.69f,.88f,.32f),Cyan=new Color(.20f,.92f,.95f,.92f),
            Amber=new Color(1f,.72f,.29f),Pearl=new Color(.89f,1f,1f);
        public void OnBeginDrag(PointerEventData e){View.Dragging=true;}
        public void OnEndDrag(PointerEventData e){View.Dragging=false;}
        protected override void OnDisable(){
            if(View!=null)View.Dragging=false;
            base.OnDisable();
        }
        public void OnDrag(PointerEventData e){
            float k=Mathf.Max(1f,radius*canvas.scaleFactor*View.Zoom);
            View.Longitude-=e.delta.x/k;
            View.Latitude=Mathf.Clamp(View.Latitude-e.delta.y/k,-Mathf.PI*.5f,Mathf.PI*.5f);
            SetVerticesDirty();
        }
        // Letting go after turning the globe is no click.
        public void OnPointerClick(PointerEventData e){
            if(Pick==null||e.dragging)return;
            Vector2 at;Vector3 way;
            if(e.button!=PointerEventData.InputButton.Left||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,e.position,e.pressEventCamera,out at))return;
            int spot=Marks==null?-1:GlobeMarks.Nearest(this,Marks.Spots,at,12);
            int vein=spot>=0||Marks==null||!Marks.Show[GlobeMarks.Veins]?-1:GlobeMarks.Nearest(this,Marks.Ores.Select(v=>v.Way),at,7);
            if(spot>=0)way=Marks.Spots[spot];
            else if(vein>=0)way=Marks.Ores[vein].Way;
            else if(!frame.Unproject(at,out way))return;
            Pick(way,spot,vein);
        }
        public void OnScroll(PointerEventData e){Scale(e.scrollDelta.y>0?1.25f:.8f);}
        internal void Scale(float factor){View.Zoom=Mathf.Clamp(View.Zoom*factor,1,8);SetVerticesDirty();}
        internal static void Stroke(VertexHelper mesh,Vector2 from,Vector2 to,float width,Color tone){
            var d=to-from;
            var edge=new Vector2(-d.y,d.x).normalized*(width*.5f);
            int n=mesh.currentVertCount;
            mesh.AddVert(from-edge,tone,Vector2.zero);mesh.AddVert(from+edge,tone,Vector2.zero);
            mesh.AddVert(to+edge,tone,Vector2.zero);mesh.AddVert(to-edge,tone,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }
        internal static void Disk(VertexHelper mesh,Vector2 center,float size,Color inner,Color outer,int steps){
            int n=mesh.currentVertCount;
            mesh.AddVert(center,inner,Vector2.zero);
            for(int i=0;i<=steps;i++){
                float a=i*(2*Mathf.PI/steps);
                mesh.AddVert(center+new Vector2(Mathf.Sin(a),Mathf.Cos(a))*size,outer,Vector2.zero);
                if(i!=0)mesh.AddTriangle(n,n+i,n+i+1);
            }
        }
        internal bool Project(Vector3 n,out Vector2 point){
            return frame.Project(n,out point);
        }
        void Arc(VertexHelper mesh,bool meridian,int deg){
            Vector2 last=Vector2.zero;
            bool previous=false;
            int step=View.Zoom>3?1:3;
            for(int i=meridian?-90:-180;i<=(meridian?90:180);i+=step){
                Vector2 next;
                bool show=Project(GlobeFrame.Normal((meridian?deg:i)*Mathf.Deg2Rad,(meridian?i:deg)*Mathf.Deg2Rad),out next);
                if(previous&&show)Stroke(mesh,last,next,deg==0?1.35f:.85f,deg==0?new Color(.25f,.74f,.96f,.55f):Wire);
                last=next;previous=show;
            }
        }
        // The side of a ring that faces the viewer, clear to the edge of the disk.
        void Belt(VertexHelper mesh,double from,double to){
            const int across=36;
            var tone=new Color(.20f,.92f,.95f,.34f);
            int rows=Math.Max(1,(int)Math.Ceiling((to-from)/4)),first=mesh.currentVertCount;
            for(int i=0;i<=rows;i++){
                float lat=(float)(from+(to-from)*i/rows)*Mathf.Deg2Rad;
                float k=-Mathf.Tan(lat)*Mathf.Tan(View.Latitude);
                float half=k<=-1?Mathf.PI:k>=1?0:Mathf.Acos(k);
                for(int j=0;j<=across;j++){
                    var n=GlobeFrame.Normal(View.Longitude+half*(2f*j/across-1),lat);
                    mesh.AddVert(middle+new Vector2(Vector3.Dot(frame.Right,n),Vector3.Dot(frame.Up,n))*radius,tone,Vector2.zero);
                    if(i==0||j==0)continue;
                    int v=first+i*(across+1)+j;
                    mesh.AddTriangle(v,v-1,v-across-2);mesh.AddTriangle(v,v-across-2,v-across-1);
                }
            }
        }
        protected override void OnPopulateMesh(VertexHelper mesh){
            mesh.Clear();
            if(View==null)return;
            var r=rectTransform.rect;
            middle=r.center;radius=Mathf.Min(r.width,r.height)*.5f-12;
            if(radius<=0)return;
            frame=GlobeFrame.Look(View.Longitude,View.Latitude,View.Zoom,radius,middle);
            Disk(mesh,middle,radius+11,new Color(.1f,.73f,.9f,.42f),Color.clear,96);
            Disk(mesh,middle,radius+1.3f,Cyan,Cyan,96);
            Disk(mesh,middle,radius,new Color(.026f,.08f,.154f),new Color(.04f,.20f,.31f),96);
            if(Whole)Belt(mesh,-88,88);
            else if(Zone!=null){
                double low=Zone.Bands[0].Degrees(Zone.Bands[0].Near),high=Zone.Bands[Zone.Bands.Length-1].Degrees(Zone.Bands[Zone.Bands.Length-1].Far);
                if(Zone.Middle)Belt(mesh,-high,high);
                else{Belt(mesh,low,high);Belt(mesh,-high,-low);}
            }
            int delta=View.Zoom>2?10:20;
            for(int k=-180;k<180;k+=delta)Arc(mesh,true,k);
            for(int k=-80;k<=80;k+=delta)Arc(mesh,false,k);
            if(Marks!=null)Marks.Draw(this,mesh,View);
            else View.Draw(this,mesh);
            Vector2 p;
            if(Others!=null)foreach(var n in Others)if(Project(n,out p))Disk(mesh,p,2.5f,Cyan,Cyan,6);
            if(Player.sqrMagnitude>.5f&&Project(Player,out p)){
                Disk(mesh,p,6,Pearl,new Color(.79f,.94f,1,.1f),16);Disk(mesh,p,2.8f,Pearl,Pearl,10);
            }
            if(Target.sqrMagnitude>.5f&&Project(Target,out p)){
                Disk(mesh,p,12,new Color(1,.66f,.15f,.65f),Color.clear,24);
                Disk(mesh,p,4,Amber,Amber,16);
                for(int i=0;i<4;i++){
                    Vector2 v=i==0?Vector2.up:i==1?Vector2.down:i==2?Vector2.left:Vector2.right;
                    Stroke(mesh,p+v*6,p+v*11,1.7f,Amber);
                }
            }
        }
    }
    public sealed partial class Assistant {
        readonly GlobeView locationCamera=new GlobeView(),diagnosticCamera=new GlobeView();
        static string Coordinates(Vector3 pos){
            int a,b,c,d;bool n,s,w,e;
            Maths.GetLatitudeLongitude(pos,out a,out b,out c,out d,out n,out s,out w,out e);
            return (n?"北纬":s?"南纬":"纬度")+a+"°"+b.ToString("00")+"′    "+(e?"东经":w?"西经":"经度")+c+"°"+d.ToString("00")+"′";
        }
        void Globe(RectTransform panel,int w,int y,int h,FactoryPlace site,IEnumerable<FactoryPlace> places,GlobeView view){
            if(view.Planet!=site.Planet)view.Reset();
            if(view.Entity!=site.Entity)view.Focus(site);
            var surface=Box(panel,"Globe",4,y,w-8,h).gameObject.AddComponent<SiteGlobe>();
            surface.View=view;surface.Target=site.Position.normalized;
            if(GameMain.localPlanet!=null&&site.Planet==GameMain.localPlanet.id)
                surface.Player=GameMain.mainPlayer.position.normalized;
            surface.Others=places.Where(p=>p.Planet==site.Planet&&p.Entity!=site.Entity)
                .Take(384).Select(p=>p.Position.normalized).ToArray();
            ButtonAt(panel,"+",w-46,y+5,33,32,()=>surface.Scale(1.4f),0,17);
            ButtonAt(panel,"−",w-46,y+42,33,32,()=>surface.Scale(1/1.4f),0,17);
            ButtonAt(panel,"回中",w-61,y+h-33,49,29,()=>{
                view.Focus(site);view.Zoom=1;surface.SetVerticesDirty();
            },0,12);
        }
    }
}
