using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
namespace FactoryCompass {
    // Keep the blueprint and its overlays under the pointer together. Both
    // rectangles have the same size and a top-left pivot at the fitted scale.
    public sealed class PreviewZoom : MonoBehaviour, IScrollHandler, IDragHandler {
        internal RectTransform Map;
        void Place(Vector2 at,float scale){
            var bounds=Map.rect.size*(scale-1);
            Map.localScale=new Vector3(scale,scale,1);
            Map.anchoredPosition=new Vector2(Mathf.Clamp(at.x,-bounds.x,0),Mathf.Clamp(at.y,0,bounds.y));
        }
        public void OnScroll(PointerEventData e){
            Vector2 point;
            if(e.scrollDelta.y==0||!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)transform,e.position,e.enterEventCamera,out point))return;
            float prior=Map.localScale.x;
            float scale=Mathf.Clamp(prior*(e.scrollDelta.y>0?1.25f:.8f),1,8);
            Place(point+(Map.anchoredPosition-point)*(scale/prior),scale);
            e.Use();
        }
        public void OnDrag(PointerEventData e){
            var view=(RectTransform)transform;
            Vector2 a,b;
            if(e.button==PointerEventData.InputButton.Left&&Map.localScale.x>1&&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(view,e.position-e.delta,e.pressEventCamera,out a)&&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(view,e.position,e.pressEventCamera,out b))
                Place(Map.anchoredPosition+b-a,Map.localScale.x);
        }
    }

    // One batched UI mesh per displayed sheet, several for a very large one.
    // Local coordinates are the actual blueprint offsets.
    public sealed class PlanDrawing:MaskableGraphic {
        internal BlueprintData Data;
        internal float Scale;
        internal float InsetX,InsetY;
        // Where on the planet the plan is shown. Null draws square cells.
        internal LatitudeSpot Site;
        internal bool Small,ShowGrid,Heat;
        internal int SelectedIndex=-1;
        // Drawn over a dimmed sheet: only what has to do with one material.
        internal SheetFlow Flow;
        internal int Good;
        static readonly Color lane=new Color(.38f,1,.72f),laneDark=new Color(.02f,.17f,.14f);
        bool Lit {get{return Flow!=null;}}
        internal bool Shows(BlueprintBuilding b){return Flow==null||Flow.Role(b,Good)!=SheetFlow.None;}
        Color Frame(BlueprintBuilding b){
            if(!Lit)return Tint(b.index,edge);
            return Flow.Role(b,Good)==SheetFlow.Uses?new Color(.42f,.74f,1f):lane;
        }
        Color Surface(BlueprintBuilding b){
            if(!Lit)return baseFill;
            int role=Flow.Role(b,Good);
            return role==SheetFlow.Makes?new Color(.07f,.46f,.38f):role==SheetFlow.Uses?new Color(.09f,.25f,.42f):baseFill;
        }
        internal Dictionary<int,LoadInfo> Rates;
        // A UI mesh holds 65,000 corners. Copies on top of this one draw the
        // later parts of the same list: belts, bodies, sorters.
        internal const int Vast=6000;
        PlanDrawing root;
        int part;
        BlueprintBuilding[] shown;
        readonly List<PlanDrawing> layers=new List<PlanDrawing>();
        List<BlueprintBuilding> order;
        HashSet<int> medication;
        bool[] passed;
        bool Huge {get{return shown.Length>=Vast;}}
        int Share {get{return Huge?4700:2800;}}
        public override void SetVerticesDirty(){
            order=null;
            base.SetVerticesDirty();
            foreach(var layer in layers)if(layer!=null)layer.SetVerticesDirty();
        }
        void Layers(float width,float height){
            int need=Math.Max(1,(shown.Length+Share-1)/Share);
            while(layers.Count<need-1){
                var go=new GameObject("Layer",typeof(RectTransform));
                go.transform.SetParent(transform,false);go.transform.SetSiblingIndex(layers.Count);
                var layer=go.AddComponent<PlanDrawing>();
                layer.root=this;layer.part=layers.Count+1;layer.raycastTarget=false;
                layers.Add(layer);
            }
            foreach(var layer in layers){
                var t=layer.rectTransform;
                t.anchorMin=t.anchorMax=t.pivot=new Vector2(0,1);
                t.anchoredPosition=Vector2.zero;t.sizeDelta=new Vector2(width,height);
                layer.gameObject.SetActive(layer.part<need);
            }
        }
        Color BeltTone(BlueprintBuilding b){
            return Tint(b.index,medication.Contains(b.index)?new Color(.97f,.54f,.86f):BeltColor(b.itemId));
        }
        void Arrange(){
            var belts=new List<BlueprintBuilding>();var bodies=new List<BlueprintBuilding>();var arms=new List<BlueprintBuilding>();
            foreach(var b in shown)(Stock.Belts.Contains(b.itemId)?belts:Stock.Arms.Contains(b.itemId)?arms:bodies).Add(b);
            medication=new HashSet<int>();
            foreach(var start in belts.Where(b=>b.parameters.Length>0&&b.parameters[0]>=GameIds.ProliferatorI&&b.parameters[0]<=GameIds.ProliferatorIII))
                for(var p=start;p!=null&&medication.Add(p.index);p=p.outputObj){}
            passed=null;
            if(Huge){
                // One line for a straight run instead of one for every belt.
                passed=new bool[Data.buildings.Length];
                foreach(var a in belts){
                    var b=a.outputObj;var c=b==null?null:b.outputObj;
                    if(c==null||b.inputObj!=null||!Stock.Belts.Contains(b.itemId)||BeltTone(a)!=BeltTone(b))continue;
                    float x=b.localOffset_x-a.localOffset_x,y=b.localOffset_y-a.localOffset_y;
                    float u=c.localOffset_x-b.localOffset_x,v=c.localOffset_y-b.localOffset_y;
                    if(Mathf.Abs(x*v-y*u)>.01f||x*u+y*v<=0)continue;
                    // A meridian bends a little on the way to the pole.
                    if(Site!=null&&Mathf.Abs(y)>.1f&&Mathf.RoundToInt(b.localOffset_y)%8==0)continue;
                    passed[b.index]=true;
                }
                belts.RemoveAll(b=>passed[b.index]);
            }
            order=belts;order.AddRange(bodies);order.AddRange(arms);
        }
        Color Tint(int index,Color original){
            LoadInfo l;
            if(Lit)return lane;
            return Heat&&Rates!=null&&Rates.TryGetValue(index,out l)&&l.Busy?new Color(1f,.36f,.28f):original;
        }
        internal static Color BeltColor(int v){
            if(v==GameIds.BeltI)return new Color(.98f,.76f,.27f);
            if(v==GameIds.BeltII)return new Color(.35f,.87f,.55f);
            return new Color(.34f,.73f,1f);
        }
        internal static Color ArmColor(int v){
            return v==GameIds.SorterI?new Color(1f,.61f,.29f):v==GameIds.SorterII?new Color(.5f,1f,.43f):v==GameIds.SorterIII?new Color(.33f,.91f,1f):new Color(.83f,.61f,1f);
        }
        static readonly Color edge=new Color(.22f,.82f,.76f),baseFill=new Color(.07f,.26f,.30f),slot=new Color(.44f,.59f,.71f);
        // Cells narrow towards the pole while machines keep their size, so
        // only the distance from the middle column changes.
        float Ratio(float y){return Site==null?1:(float)Site.Ratio(y);}
        float Middle {get{return (Data.dragBoxSize_x-1)*.5f;}}
        internal Vector2 At(float x,float y){
            return new Vector2(InsetX+Scale*(Middle+(x-Middle)*Ratio(y)),-InsetY+Scale*y);
        }
        internal Vector2 Cell(Vector2 p){
            float y=(p.y+InsetY)/Scale;
            return new Vector2(Middle+((p.x-InsetX)/Scale-Middle)/Ratio(y),y);
        }
        // Grid lines of the band around the plan. They end where the next
        // band begins, which has another number of cells.
        void Graticule(VertexHelper vh,float w,float h,Color tone){
            int step=Mathf.Max(1,Mathf.CeilToInt(18/Scale));
            float a=(float)Site.LineOf(Site.Band.Low-.5),b=(float)Site.LineOf(Site.Band.High+.5);
            float low=Mathf.Min(a,b),high=Mathf.Max(a,b),bottom=(InsetY-h)/Scale,top=InsetY/Scale;
            float from=Mathf.Max(low,bottom),to=Mathf.Min(high,top);
            if(to<=from)return;
            for(float y=Mathf.Ceil(from/step)*step;y<=to;y+=step)Line(vh,new Vector2(0,Scale*y-InsetY),new Vector2(w,Scale*y-InsetY),.64f,tone);
            int parts=Mathf.Clamp(Mathf.CeilToInt((to-from)/12),1,14),reach=Mathf.CeilToInt(w/(Scale*step*1.4f))+1;
            float column=Mathf.Round(Middle/step)*step;
            for(int k=-reach;k<=reach;k++)for(int i=0;i<parts;i++){
                var p=At(column+k*step,Mathf.Lerp(from,to,i/(float)parts));
                var q=At(column+k*step,Mathf.Lerp(from,to,(i+1)/(float)parts));
                if(Mathf.Min(p.x,q.x)>=0&&Mathf.Max(p.x,q.x)<=w)Line(vh,p,q,.64f,tone);
            }
            var rim=new Color(.30f,.74f,.90f,.55f);
            if(low>bottom)Line(vh,new Vector2(0,Scale*low-InsetY),new Vector2(w,Scale*low-InsetY),1.3f,rim);
            if(high<top)Line(vh,new Vector2(0,Scale*high-InsetY),new Vector2(w,Scale*high-InsetY),1.3f,rim);
        }
        static void Quad(VertexHelper vh,Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color color){
            int i=vh.currentVertCount;
            vh.AddVert(a,color,Vector2.zero);vh.AddVert(b,color,Vector2.zero);
            vh.AddVert(c,color,Vector2.zero);vh.AddVert(d,color,Vector2.zero);
            vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i+2,i+3,i);
        }
        static void Line(VertexHelper vh,Vector2 a,Vector2 b,float width,Color color){
            Vector2 direction=(b-a).normalized;
            Vector2 offset=new Vector2(-direction.y,direction.x)*(width*.5f);
            Quad(vh,a-offset,a+offset,b+offset,b-offset,color);
        }
        static void Block(VertexHelper vh,Vector2 p,float w,float h,Color col){
            Line(vh,p-Vector2.right*w*.5f,p+Vector2.right*w*.5f,h,col);
        }
        static void Pad(VertexHelper vh,Vector2 p,float w,float h,float border,Color frame,Color fill){
            Block(vh,p,w,h,frame);
            if(h>border*2&&w>border*2)Block(vh,p,w-2*border,h-2*border,fill);
        }
        internal void Configure(BlueprintData bp,float width,float height,bool small,LatitudeSpot site=null){
            Data=bp;Small=small;raycastTarget=false;Site=site;
            shown=Lit?bp.buildings.Where(Shows).ToArray():bp.buildings;
            float wide=Mathf.Max(Ratio(0),Ratio(bp.dragBoxSize_y-1),Ratio((bp.dragBoxSize_y-1)*.5f));
            // Generators reach further past their grid points than machines.
            float past=bp.buildings.Any(b=>PowerBody(b).width>0)?4:0,breadth=(bp.dragBoxSize_x-1)*wide+4f+past;
            // The degrees stand at the right edge. A long sheet leaves them room.
            float room=width-(small||site==null?4:44);
            Scale=Mathf.Min((room-4)/breadth,(height-5)/(bp.dragBoxSize_y+3.5f+past));
            Scale=Mathf.Max(.08f,Mathf.Min(small?9f:24f,Scale));
            float middle=Mathf.Min(width*.5f,room-breadth*Scale*.5f);
            InsetX=middle-(bp.dragBoxSize_x-1)*Scale*.5f;
            InsetY=(height+(bp.dragBoxSize_y-1)*Scale)*.5f;
            Layers(width,height);SetVerticesDirty();
        }
        // Ground outline in cells, relative to the grid point.
        static Rect PowerBody(BlueprintBuilding b){
            int id=b.itemId;
            if(id==GameIds.ArtificialStar)return new Rect(-3,-3,6,6);
            if(id==GameIds.RayReceiver)return new Rect(-2.4f,-1.9f,4.8f,3.8f);
            if(id!=GameIds.ThermalPlant&&id!=GameIds.FusionPlant)return default(Rect);
            return Mathf.Abs(b.yaw-180)<1?new Rect(-1.15f,-3.5f,3.25f,6.6f):new Rect(-2.1f,-3.1f,3.25f,6.6f);
        }
        protected override void OnPopulateMesh(VertexHelper vh){
            vh.Clear();
            var plan=root??this;
            if(plan.Data!=null)plan.Draw(vh,part);
        }
        void Draw(VertexHelper vh,int layer){
            if(order==null)Arrange();
            if(layer==0&&!Lit)DrawGrid(vh);
            for(int i=layer*Share,end=Math.Min(order.Count,i+Share);i<end&&vh.currentVertCount<=57000;i++){
                var b=order[i];
                if(Stock.Belts.Contains(b.itemId))DrawBelt(vh,b);
                else if(Stock.Arms.Contains(b.itemId))DrawArm(vh,b);
                else DrawBody(vh,b);
            }
            if(layer==layers.Count(l=>l.gameObject.activeSelf))DrawMarks(vh);
        }
        void DrawGrid(VertexHelper vh){
            float w=rectTransform.rect.width,h=rectTransform.rect.height;
            float grid=Scale*Mathf.Max(1,Mathf.Ceil(18/Scale));
            var minor=new Color(.18f,.36f,.50f,.23f);
            if(!Small&&Site!=null)Graticule(vh,w,h,minor);
            else if(!Small){
                for(float x=InsetX%grid;x<w;x+=grid)Line(vh,new Vector2(x,0),new Vector2(x,-h),.64f,minor);
                for(float y=InsetY%grid;y<h;y+=grid)Line(vh,new Vector2(0,-y),new Vector2(w,-y),.64f,minor);
            }
        }
        void DrawBelt(VertexHelper vh,BlueprintBuilding b){
            float thickness=Mathf.Clamp(Scale*.52f,1,9);
            var p=At(b.localOffset_x,b.localOffset_y);var next=b.outputObj;
            var c=BeltTone(b);
            if(b.inputObj!=null&&(Layout.Tower(b.inputObj.itemId)||b.inputObj.itemId==GameIds.Splitter||b.inputObj.itemId==GameIds.Piler||b.inputObj.itemId==GameIds.StorageTank))
                Line(vh,At(b.inputObj.localOffset_x,b.inputObj.localOffset_y),p,thickness,c);
            if(next!=null){
                while(passed!=null&&passed[next.index]&&next.outputObj!=null)next=next.outputObj;
                var end=At(next.localOffset_x,next.localOffset_y);
                Line(vh,p,end,thickness,c*.8f);
                if(!Lit&&Data.buildings.Length<4300&&Scale>=6&&!Small&&b.index%3==0){
                    var tip=(p+end)*.5f;var d=(end-p).normalized*thickness*.45f;
                    var s=new Vector2(-d.y,d.x);
                    Line(vh,tip-d+s,tip+d,1.2f,c);Line(vh,tip-d-s,tip+d,1.2f,c);
                }
            }
            if(shown.Length<5200||next==null)Block(vh,p,thickness,thickness,c);
        }
        void DrawBody(VertexHelper vh,BlueprintBuilding b){
            var p=At(b.localOffset_x,b.localOffset_y);float t=Scale;
            if(b.recipeId>0&&b.localOffset_z<1){
                float bw=b.itemId==GameIds.ParticleCollider?8:b.itemId==GameIds.Refinery||b.itemId==GameIds.ChemicalPlant||b.itemId==GameIds.QuantumChemicalPlant?5.8f:b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab?4:2.82f;
                float bh=b.itemId==GameIds.ParticleCollider?4.2f:b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab?4f:2.8f;
                Pad(vh,p,t*bw,t*bh,Mathf.Clamp(t*.11f,.7f,2.1f),Frame(b),Surface(b));
                if(bw>4)Block(vh,p+Vector2.up*t*.85f,t*1.6f,t*.16f,edge);
            }else if(b.itemId==GameIds.SmallStorage&&b.localOffset_z<1)Pad(vh,p,t*2.25f,t*2.12f,Mathf.Clamp(t*.1f,.65f,1.5f),Lit?lane:slot,Lit?baseFill:new Color(.14f,.25f,.37f));
            else if(b.itemId==GameIds.SprayCoater)Pad(vh,p,Mathf.Max(3,t*1.4f),Mathf.Max(2,t*.92f),1,new Color(1,.63f,.9f),new Color(.65f,.16f,.51f));
            else if(b.itemId==GameIds.StorageTank)Pad(vh,p,t*3.4f,t*3.4f,Mathf.Clamp(t*.1f,.65f,1.5f),Lit?lane:slot,Lit?baseFill:new Color(.14f,.25f,.37f));
            else if(b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler)Pad(vh,p,Mathf.Max(3,t*1.65f),Mathf.Max(3,t*1.65f),1.1f,
                b.itemId==GameIds.Splitter?new Color(.44f,.91f,1f):new Color(.94f,.63f,1f),new Color(.11f,.22f,.32f));
            else if(Layout.Tower(b.itemId))Pad(vh,p,t*4,t*4,Lit?2.2f:1.5f,Lit?lane:slot,baseFill);
            else if(b.itemId==GameIds.Fractionator)Pad(vh,p,t*2.82f,t*2.8f,Mathf.Clamp(t*.11f,.7f,2.1f),Frame(b),Surface(b));
            else if(PowerBody(b).width>0){
                var body=PowerBody(b);
                Pad(vh,p+body.center*t,t*body.width,t*body.height,Mathf.Clamp(t*.14f,.8f,2.1f),Frame(b),Surface(b));
            }else if(b.itemId==GameIds.AnalysisBase)Pad(vh,p,t*4.3f,t*5.65f,1.7f,edge,baseFill);
            else if(b.itemId==GameIds.Dispenser)Block(vh,p,t*1.8f,t*1.8f,new Color(.43f,.35f,.76f));
            else if(b.itemId==GameIds.SatelliteSubstation&&(Small||Scale<8))Pad(vh,p,Mathf.Max(4,t*2.6f),Mathf.Max(4,t*2.6f),1,new Color(.91f,.91f,1f),new Color(.48f,.49f,.99f));
            else if(b.itemId==GameIds.TeslaTower&&(Small||Scale<11))Block(vh,p,Mathf.Max(2,t*.57f),Mathf.Max(2,t*.57f),new Color(.88f,.92f,1f));
        }
        void DrawArm(VertexHelper vh,BlueprintBuilding b){
            var a=At(b.localOffset_x,b.localOffset_y);var z=At(b.localOffset_x2,b.localOffset_y2);
            var c=Tint(b.index,ArmColor(b.itemId));var size=Mathf.Clamp(Scale*.19f,1,3.8f);
            Line(vh,a,z,size,c);
            if(!Huge&&!Small&&Scale>=6){
                var dir=(z-a).normalized*size*1.35f;var normal=new Vector2(-dir.y,dir.x)*.78f;
                var mid=(a+z)*.5f;
                Line(vh,mid+dir,mid-dir+normal,size*.72f,c);Line(vh,mid+dir,mid-dir-normal,size*.72f,c);
            }
        }
        // Which way the goods go, at an even distance at every zoom.
        void DrawWays(VertexHelper vh){
            float size=Mathf.Clamp(Scale*.42f,3.2f,7);
            int step=Mathf.Clamp(Mathf.RoundToInt(66/Scale),4,60);
            foreach(var b in shown){
                if(b.index%step!=0||!Stock.IsBelt(b.itemId)||b.outputObj==null||vh.currentVertCount>62000)continue;
                var p=At(b.localOffset_x,b.localOffset_y);
                var d=At(b.outputObj.localOffset_x,b.outputObj.localOffset_y)-p;
                if(d.sqrMagnitude<.01f)continue;
                d=d.normalized*size;
                var side=new Vector2(-d.y,d.x)*.72f;
                // A light arrow with a dark rim also reads on a line that is
                // only one pixel wide.
                Quad(vh,p+d*1.35f,p-d*.85f+side*1.45f,p-d*.85f,p-d*.85f-side*1.45f,laneDark);
                Quad(vh,p+d*.9f,p-d*.55f+side*.85f,p-d*.55f,p-d*.55f-side*.85f,Color.white);
            }
        }
        void DrawMarks(VertexHelper vh){
            if(Lit)DrawWays(vh);
            if(ShowGrid)foreach(var b in Data.buildings.Where(b=>b.itemId==GameIds.SatelliteSubstation||b.itemId==GameIds.TeslaTower)){
                if(vh.currentVertCount>62000)break;
                Ring(vh,At(b.localOffset_x,b.localOffset_y),Scale*(b.itemId==GameIds.SatelliteSubstation?19.4f:7.35f),1.4f,new Color(.57f,.71f,1,.8f));
            }
            if(SelectedIndex>=0&&SelectedIndex<Data.buildings.Length){
                var b=Data.buildings[SelectedIndex];var p=At(b.localOffset_x,b.localOffset_y);
                if(Stock.Arms.Contains(b.itemId))p=(p+At(b.localOffset_x2,b.localOffset_y2))*.5f;
                Ring(vh,p,Mathf.Max(7,Scale*(b.recipeId>0?1.85f:.8f)),2.2f,new Color(1,.89f,.43f));
            }
        }
        void Ring(VertexHelper vh,Vector2 p,float r,float width,Color c){
            var prev=p+Vector2.right*r;
            for(int i=1;i<=40;i++){
                float a=i*Mathf.PI/20;
                var next=p+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*r;
                Line(vh,prev,next,width,c);prev=next;
            }
        }
    }
    public sealed partial class Assistant {
        // Latitude of the first and the last line, on the right edge. A sheet
        // across the equator says which side is which.
        void LatitudeMarks(RectTransform map,PlanDrawing drawing,float w,float h){
            int rows=drawing.Data.dragBoxSize_y;
            bool both=drawing.Site.Degrees(0)*drawing.Site.Degrees(rows-1)<0;
            foreach(int line in rows>6?new[]{0,rows-1}:new[]{0}){
                double degrees=drawing.Site.Degrees(line);
                float y=Mathf.Clamp(-drawing.At(0,line).y-9,0,h-18);
                Right(map,(!both?"":degrees>0?"北 ":"南 ")+Math.Abs(degrees).ToString("0")+"°",w-56,y,52,18,11,Mute);
            }
        }
        // Returns what draws the icons of one part of the map. A very large
        // sheet is only filled in close up, and only where the player looks.
        Func<Rect,RectTransform> PaintPlan(Transform host,BlueprintData bp,float x,float y,float w,float h,bool small){
            RectTransform map;
            if(!small&&(page==Page.Calc||page==Page.Goals)){
                var viewport=Box(host,"Preview",x,y,w,h);
                Fill(viewport,Color.clear,true);
                viewport.gameObject.AddComponent<RectMask2D>();
                map=Box(viewport,"Blueprint",0,0,w,h);
                viewport.gameObject.AddComponent<PreviewZoom>().Map=map;
            }else map=Box(host,"Blueprint",x,y,w,h);
            var drawing=map.gameObject.AddComponent<PlanDrawing>();
            drawing.Configure(bp,w,h,small,SpotFor(bp));
            if(!small&&drawing.Site!=null)LatitudeMarks(map,drawing,w,h);
            bool interactive=page==Page.Calc&&!small&&HasLayout&&lineUi.Displayed.Pick.Layouts.Pages.Contains(bp);
            var byRecipe=new Dictionary<int,int>();
            if(interactive){
                var pick=lineUi.Displayed.Pick;
                foreach(var p in pick.Units)if(p.Value.Count>0)byRecipe[p.Value[0].Recipe]=p.Key;
                if(CheckingSupply())drawing.SelectedIndex=supplyPort.Head;
            }
            // The shop page always points out the chosen building, so the rest
            // of the sheet stays easy to read there.
            bool chosen=MallGoals&&Target!=null&&Target.Inventory&&shopResult!=null;
            int lit=interactive?lineUi.FocusItem:chosen?Target.Item:0;
            bool vast=bp.buildings.Length>=PlanDrawing.Vast,icons=drawing.Scale>=IconScale(bp,small);
            if(!icons||!vast){
                if(icons)PlanIcons(map,drawing,w,h,small,interactive,byRecipe,null);
                LightPlan(drawing,lit,small,null,chosen?.4f:.72f);
                return null;
            }
            return view=>{
                var layer=Box(map,"Icons",0,0,w,h);
                PlanIcons(layer,drawing,w,h,small,interactive,byRecipe,view);
                return layer;
            };
        }
        // Below this many pixels a cell the icons are only a blur.
        static float IconScale(BlueprintData bp,bool small){
            return small?4.3f:bp.buildings.Length>=PlanDrawing.Vast?6:3.1f;
        }
        SheetFlow flow;
        BlueprintData flowOf;
        // The same sheet is asked for again with every material.
        SheetFlow FlowOf(BlueprintData bp){
            if(flowOf!=bp){
                var none=new int[0];
                Func<int,Func<RecipeProto,int[]>,int[]> read=(id,side)=>{var f=LDB.recipes.Select(id);return f==null?none:side(f)??none;};
                flow=new SheetFlow(bp,id=>read(id,f=>f.Results),id=>read(id,f=>f.Items));flowOf=bp;
            }
            return flow;
        }
        // The way of one material. The sheet steps back, and what carries,
        // makes or uses the material is drawn once more on top.
        RectTransform LightPlan(PlanDrawing below,int item,bool small,Rect? view,float veil=.72f){
            if(item<=0||!FlowOf(below.Data).Goods.Contains(item))return null;
            var map=below.rectTransform;
            float w=map.sizeDelta.x,h=map.sizeDelta.y;
            var layer=Box(map,"Flow",0,0,w,h);
            Fill(layer,C(0x07101b,veil));
            var lit=Box(layer,"Lit",0,0,w,h).gameObject.AddComponent<PlanDrawing>();
            lit.Flow=flow;lit.Good=item;lit.SelectedIndex=below.SelectedIndex;
            lit.Configure(below.Data,w,h,small,below.Site);
            if(lit.Scale>=IconScale(below.Data,small))PlanIcons(lit.rectTransform,lit,w,h,small,false,null,view);
            return layer;
        }
        void PlanIcons(RectTransform map,PlanDrawing drawing,float w,float h,bool small,bool interactive,Dictionary<int,int> byRecipe,Rect? view){
            var bp=drawing.Data;float scale=drawing.Scale;
            // Machines and boxes stand on top of each other. Name the height once.
            var stacks=new Dictionary<string,int>();
            Func<BlueprintBuilding,string> place=b=>b.itemId+"/"+b.localOffset_x+"/"+b.localOffset_y;
            if(!small&&scale>6)foreach(var b in bp.buildings.Where(b=>(b.recipeId>0||b.itemId==GameIds.SmallStorage)&&drawing.Shows(b))){
                int n;stacks.TryGetValue(place(b),out n);stacks[place(b)]=n+1;
            }
            var covered=new HashSet<int>(bp.buildings.Where(a=>a.itemId==GameIds.Dispenser&&a.inputObj!=null).Select(a=>a.inputObj.index));
            foreach(var b in bp.buildings){
                int item=0;float size=0;
                if(!drawing.Shows(b))continue;
                if(interactive&&b.itemId==GameIds.Fractionator){item=GameIds.Deuterium;size=scale*2.08f;}
                else if(b.recipeId>0&&b.localOffset_z<.1f){
                    var f=LDB.recipes.Select(b.recipeId);if(f==null)continue;item=f.Results[0];size=scale*2.08f;
                }else if(!small&&b.itemId==GameIds.SmallStorage&&b.localOffset_z<.1f&&!covered.Contains(b.index)){item=GameIds.SmallStorage;size=1.88f*scale;}
                else if(!small&&b.itemId==GameIds.SatelliteSubstation&&scale>=8){item=GameIds.SatelliteSubstation;size=2.85f*scale;}
                else if(!small&&b.itemId==GameIds.TeslaTower&&scale>=11){item=GameIds.TeslaTower;size=.96f*scale;}
                else if(b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler){item=b.itemId;size=scale*1.48f;}
                else if(!small&&b.itemId==GameIds.StorageTank){item=b.itemId;size=scale*2.6f;}
                else if(Layout.Tower(b.itemId)){item=b.itemId;size=scale*3.75f;}
                else if(b.itemId==GameIds.AnalysisBase){item=GameIds.AnalysisBase;size=scale*3.5f;}
                else if(!small&&b.itemId==GameIds.Dispenser){item=GameIds.Dispenser;size=2*scale;}
                else if(!small&&Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]>0){item=b.parameters[0];size=scale*1.02f;}
                else continue;
                var spot=drawing.At(b.localOffset_x,b.localOffset_y);
                float cx=spot.x,cy=-spot.y;
                if(view!=null&&!view.Value.Contains(new Vector2(cx,cy)))continue;
                if(Stock.Belts.Contains(b.itemId)){
                    float angle=b.yaw*Mathf.Deg2Rad,sign=b.outputObj==null?1f:-1f;
                    cx+=sign*Mathf.Sin(angle)*scale*1.08f;
                    cy-=sign*Mathf.Cos(angle)*scale*1.08f;
                    size=bp.icon0==GameIds.AnalysisBase&&!small?scale*.97f:Mathf.Max(size,small?6:12);
                    cx=Mathf.Clamp(cx,size/2,w-size/2);cy=Mathf.Clamp(cy,size/2,h-size/2);
                }
                if(interactive&&(b.recipeId>0||b.itemId==GameIds.Fractionator)){
                    if(byRecipe.ContainsKey(b.recipeId))item=byRecipe[b.recipeId];
                    int product=item;
                    var hit=Box(map,"Machine",cx-size/2,cy-size/2,size,size);
                    Fill(hit,C(0x000000,0),true);ActionOn(hit,()=>FocusRoute(product));
                    HintOn(hit,World.Name(b.itemId)+"    ·    "+World.Name(product)+"    ·    点击定位同类设备");
                }
                if(size>5)MapIcon(map,item,cx-size/2,cy-size/2,size);
                if(!small&&b.recipeId>0&&scale>=10){
                    float sz=scale*1.05f;
                    MapIcon(map,b.itemId,cx-scale*1.38f,cy+scale*.31f,sz);
                }
                if(!small&&(b.recipeId>0||b.itemId==GameIds.SmallStorage)&&scale>6){
                    int count=stacks[place(b)];
                    if(count>1)Center(Round(map,Mathf.Min(w-29,cx+scale*.22f),Mathf.Max(0,cy-size*.7f),28,16,Selected,4),"×"+count,0,0,28,16,11,Teal,true);
                }
            }
        }
    }
}
