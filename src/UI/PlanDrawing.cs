using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
namespace FactoryCompass {
    // One batched UI mesh per displayed sheet. Local coordinates are the actual blueprint offsets.
    public sealed class PlanDrawing:MaskableGraphic {
        internal BlueprintData Data;
        internal float Scale;
        internal float InsetX,InsetY;
        internal bool Small,ShowGrid,Heat;
        internal int Trace,SelectedIndex=-1,FocusRecipe,ShelfItem;
        internal bool FocusFraction;
        bool Focused(BlueprintBuilding b){
            if(ShelfItem>0&&b.itemId==GameIds.SmallStorage&&b.parameters!=null&&b.parameters.Length>10&&b.parameters[10]==ShelfItem)return true;
            return FocusRecipe!=0&&b.recipeId==FocusRecipe||FocusFraction&&b.itemId==GameIds.Fractionator;
        }
        Color Frame(BlueprintBuilding b){
            if(Trace==0)return Tint(b.index,edge);
            return Focused(b)?new Color(1,.9f,.36f):new Color(.24f,.33f,.42f);
        }
        Color Surface(BlueprintBuilding b){
            if(Trace==0)return baseFill;
            return Focused(b)?new Color(.09f,.54f,.45f):new Color(.06f,.12f,.18f);
        }
        internal Dictionary<int,LoadInfo> Rates;
        Color Tint(int index,Color original){
            LoadInfo l;
            if(Rates==null||!Rates.TryGetValue(index,out l))return original;
            if(Trace>0)return l.Material==Trace?new Color(.38f,1,.72f):new Color(.2f,.28f,.38f,.4f);
            if(Heat&&l.Busy)return new Color(1f,.36f,.28f);
            return original;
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
        Vector2 At(float x,float y){return new Vector2(InsetX+Scale*x,-InsetY+Scale*y);}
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
        internal void Configure(BlueprintData bp,float width,float height,bool small){
            Data=bp;Small=small;raycastTarget=false;
            Scale=Mathf.Min((width-8)/(bp.dragBoxSize_x+3f),(height-5)/(bp.dragBoxSize_y+3.5f));
            Scale=Mathf.Max(.08f,Mathf.Min(small?9f:24f,Scale));
            InsetX=(width-(bp.dragBoxSize_x-1)*Scale)*.5f;
            InsetY=(height+(bp.dragBoxSize_y-1)*Scale)*.5f;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh){
            vh.Clear();if(Data==null)return;
            float w=rectTransform.rect.width,h=rectTransform.rect.height;
            float grid=Scale*Mathf.Max(1,Mathf.Ceil(18/Scale));
            var minor=new Color(.18f,.36f,.50f,.23f);
            if(!Small){
                for(float x=InsetX%grid;x<w;x+=grid)Line(vh,new Vector2(x,0),new Vector2(x,-h),.64f,minor);
                for(float y=InsetY%grid;y<h;y+=grid)Line(vh,new Vector2(0,-y),new Vector2(w,-y),.64f,minor);
            }
            float thickness=Mathf.Clamp(Scale*.52f,1,9);
            var medication=new HashSet<int>();var marked=Data.buildings.Where(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]>=GameIds.ProliferatorI&&b.parameters[0]<=GameIds.ProliferatorIII&&b.outputObj!=null);
            foreach(var start in marked)for(var p=start;p!=null&&medication.Add(p.index);p=p.outputObj){}
            foreach(var b in Data.buildings){
                if(vh.currentVertCount>57000)return;
                if(!Stock.Belts.Contains(b.itemId))continue;
                var p=At(b.localOffset_x,b.localOffset_y);var next=b.outputObj;
                var c=Tint(b.index,medication.Contains(b.index)?new Color(.97f,.54f,.86f):BeltColor(b.itemId));
                if(b.inputObj!=null&&(Layout.Tower(b.inputObj.itemId)||b.inputObj.itemId==GameIds.Splitter||b.inputObj.itemId==GameIds.Piler))
                    Line(vh,At(b.inputObj.localOffset_x,b.inputObj.localOffset_y),p,thickness,c);
                if(next!=null){
                    var end=At(next.localOffset_x,next.localOffset_y);
                    Line(vh,p,end,thickness,c*.8f);
                    if(Data.buildings.Length<4300&&Scale>=6&&!Small&&b.index%3==0){
                        var tip=(p+end)*.5f;var d=(end-p).normalized*thickness*.45f;
                        var s=new Vector2(-d.y,d.x);
                        Line(vh,tip-d+s,tip+d,1.2f,c);Line(vh,tip-d-s,tip+d,1.2f,c);
                    }
                }
                if(Data.buildings.Length<5200||next==null)Block(vh,p,thickness,thickness,c);
            }
            foreach(var b in Data.buildings){
                if(vh.currentVertCount>57000)return;
                if(Stock.Arms.Contains(b.itemId)||Stock.Belts.Contains(b.itemId))continue;
                var p=At(b.localOffset_x,b.localOffset_y);float t=Scale;
                if(b.recipeId>0&&b.localOffset_z<1){
                    float bw=b.itemId==GameIds.ParticleCollider?8:b.itemId==GameIds.Refinery||b.itemId==GameIds.ChemicalPlant||b.itemId==GameIds.QuantumChemicalPlant?5.8f:b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab?4:2.82f;
                    float bh=b.itemId==GameIds.ParticleCollider?4.2f:b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab?4f:2.8f;
                    Pad(vh,p,t*bw,t*bh,Mathf.Clamp(t*.11f,.7f,2.1f),Frame(b),Surface(b));
                    if(bw>4)Block(vh,p+Vector2.up*t*.85f,t*1.6f,t*.16f,edge);
                }else if(b.itemId==GameIds.SmallStorage&&b.localOffset_z<1)Pad(vh,p,t*2.25f,t*2.12f,Mathf.Clamp(t*.1f,.65f,1.5f),slot,new Color(.14f,.25f,.37f));
                else if(b.itemId==GameIds.SprayCoater)Pad(vh,p,Mathf.Max(3,t*1.4f),Mathf.Max(2,t*.92f),1,new Color(1,.63f,.9f),new Color(.65f,.16f,.51f));
                else if(b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler)Pad(vh,p,Mathf.Max(3,t*1.65f),Mathf.Max(3,t*1.65f),1.1f,
                    b.itemId==GameIds.Splitter?new Color(.44f,.91f,1f):new Color(.94f,.63f,1f),new Color(.11f,.22f,.32f));
                else if(Layout.Tower(b.itemId))Pad(vh,p,t*4,t*4,1.5f,slot,baseFill);
                else if(b.itemId==GameIds.Fractionator)Pad(vh,p,t*2.82f,t*2.8f,Mathf.Clamp(t*.11f,.7f,2.1f),Frame(b),Surface(b));
                else if(b.itemId==GameIds.AnalysisBase)Pad(vh,p,t*4.3f,t*5.65f,1.7f,edge,baseFill);
                else if(b.itemId==GameIds.Dispenser)Block(vh,p,t*1.8f,t*1.8f,new Color(.43f,.35f,.76f));
                else if(b.itemId==GameIds.SatelliteSubstation&&(Small||Scale<8))Pad(vh,p,Mathf.Max(4,t*2.6f),Mathf.Max(4,t*2.6f),1,new Color(.91f,.91f,1f),new Color(.48f,.49f,.99f));
                else if(b.itemId==GameIds.TeslaTower&&(Small||Scale<11))Block(vh,p,Mathf.Max(2,t*.57f),Mathf.Max(2,t*.57f),new Color(.88f,.92f,1f));
            }
            foreach(var b in Data.buildings){
                if(vh.currentVertCount>57000)return;
                if(!Stock.Arms.Contains(b.itemId))continue;
                var a=At(b.localOffset_x,b.localOffset_y);var z=At(b.localOffset_x2,b.localOffset_y2);
                var c=Tint(b.index,ArmColor(b.itemId));var size=Mathf.Clamp(Scale*.19f,1,3.8f);
                Line(vh,a,z,size,c);
                if(Data.buildings.Length<6000&&!Small&&Scale>=6){
                    var dir=(z-a).normalized*size*1.35f;var normal=new Vector2(-dir.y,dir.x)*.78f;
                    var mid=(a+z)*.5f;
                    Line(vh,mid+dir,mid-dir+normal,size*.72f,c);Line(vh,mid+dir,mid-dir-normal,size*.72f,c);
                }
            }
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
        void PaintPlan(Transform host,BlueprintData bp,float x,float y,float w,float h,bool small){
            var map=Box(host,"Blueprint",x,y,w,h);
            var drawing=map.gameObject.AddComponent<PlanDrawing>();
            drawing.Configure(bp,w,h,small);
            if(MallGoals&&Target!=null&&Target.Inventory&&shopResult!=null&&chain!=null){
                var node=chain.Steps.FirstOrDefault(n=>n.IsFinal&&n.Id==Target.Item);
                drawing.Trace=drawing.ShelfItem=Target.Item;
                if(node!=null&&node.Recipe!=null)drawing.FocusRecipe=node.Recipe.Id;
            }
            bool interactive=page==Page.Calc&&!small&&HasLayout&&bp==lineUi.Displayed.Pick.Layouts.Pages[0];
            var byRecipe=new Dictionary<int,int>();
            if(interactive){
                var pick=lineUi.Displayed.Pick;
                foreach(var p in pick.Units)if(p.Value.Count>0)byRecipe[p.Value[0].Recipe]=p.Key;
                if(CheckingSupply())drawing.SelectedIndex=supplyPort.Head;
                drawing.Trace=lineUi.FocusItem;
                drawing.Rates=RouteLoads(pick);
                drawing.FocusFraction=pick.IsFractionator&&drawing.Trace==GameIds.Deuterium;
                if(drawing.Trace>0&&pick.Units.ContainsKey(drawing.Trace)&&pick.Units[drawing.Trace].Count>0)
                    drawing.FocusRecipe=pick.Units[drawing.Trace][0].Recipe;
            }
            float scale=drawing.Scale;
            if(scale<(small?4.3f:3.1f))return;
            var covered=new HashSet<int>(bp.buildings.Where(a=>a.itemId==GameIds.Dispenser&&a.inputObj!=null).Select(a=>a.inputObj.index));
            foreach(var b in bp.buildings){
                int item=0;float size=0;
                if(interactive&&b.itemId==GameIds.Fractionator){item=GameIds.Deuterium;size=scale*2.08f;}
                else if(b.recipeId>0&&b.localOffset_z<.1f){
                    var f=LDB.recipes.Select(b.recipeId);if(f==null)continue;item=f.Results[0];size=scale*2.08f;
                }else if(!small&&b.itemId==GameIds.SmallStorage&&b.localOffset_z<.1f&&!covered.Contains(b.index)){item=GameIds.SmallStorage;size=1.88f*scale;}
                else if(!small&&b.itemId==GameIds.SatelliteSubstation&&scale>=8){item=GameIds.SatelliteSubstation;size=2.85f*scale;}
                else if(!small&&b.itemId==GameIds.TeslaTower&&scale>=11){item=GameIds.TeslaTower;size=.96f*scale;}
                else if(b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler){item=b.itemId;size=scale*1.48f;}
                else if(Layout.Tower(b.itemId)){item=b.itemId;size=scale*3.75f;}
                else if(b.itemId==GameIds.AnalysisBase){item=GameIds.AnalysisBase;size=scale*3.5f;}
                else if(!small&&b.itemId==GameIds.Dispenser){item=GameIds.Dispenser;size=2*scale;}
                else if(!small&&Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]>0){item=b.parameters[0];size=scale*1.02f;}
                else continue;
                float cx=drawing.InsetX+b.localOffset_x*scale,cy=drawing.InsetY-b.localOffset_y*scale;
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
                    int count=bp.buildings.Count(n=>n.itemId==b.itemId&&n.localOffset_x==b.localOffset_x&&n.localOffset_y==b.localOffset_y);
                    if(count>1)Center(Round(map,Mathf.Min(w-29,cx+scale*.22f),Mathf.Max(0,cy-size*.7f),28,16,Selected,4),"×"+count,0,0,28,16,11,Teal,true);
                }
            }
        }
    }
}
