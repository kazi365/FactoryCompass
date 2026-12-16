using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
namespace FactoryCompass {
    public sealed class MapPick:MonoBehaviour,IPointerClickHandler {
        internal PlanDrawing Drawing;
        internal Action<int> Click;
        internal Action<int> Hover;
        int previous=-2;
        float due;
        int At(Vector2 point,Camera cam){
            Vector2 p;
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(Drawing.rectTransform,point,cam,out p))return -1;
            float x=(p.x-Drawing.InsetX)/Drawing.Scale,y=(p.y+Drawing.InsetY)/Drawing.Scale;
            int index=-1;float best=2.2f;
            foreach(var b in Drawing.Data.buildings){
                if(b.recipeId>0&&b.localOffset_z>.1f)continue;
                float u=b.localOffset_x,v=b.localOffset_y;
                bool arm=Stock.Arms.Contains(b.itemId);
                if(arm){u=(u+b.localOffset_x2)*.5f;v=(v+b.localOffset_y2)*.5f;}
                float d=(x-u)*(x-u)+(y-v)*(y-v);
                if(d<best){best=d;index=b.index;}
            }
            return index;
        }
        public void OnPointerClick(PointerEventData e){
            if(!e.dragging&&(e.position-e.pressPosition).sqrMagnitude<36)Click(At(e.position,e.pressEventCamera));
        }
        void Update(){
            if(Drawing==null||Hover==null||Time.unscaledTime<due)return;
            due=Time.unscaledTime+.09f;
            int i=RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform,Input.mousePosition,null)?At(Input.mousePosition,null):-1;
            if(i==previous)return;previous=i;Hover(i);
        }
    }
    public sealed partial class Assistant {

        bool CanEdit{get{return HasLayout&&lineUi.Displayed.Complete&&!lineUi.Displayed.Pick.IsFractionator&&lineUi.Displayed.Pick.LoopRecipe==0&&lineUi.Displayed.Pick.Layouts.Pages[0]==lineUi.Enlarged;}}
        void OpenLarge(BlueprintData bp){
            ClearSupplyTrial();
            lineUi.Enlarged=bp;lineUi.ZoomIndex=0;lineUi.EditorPan=null;lineUi.SavedPan=Vector2.one*.5f;
            if(lineUi.Editing!=bp){
                lineUi.UndoLine.Clear();lineUi.RedoLine.Clear();lineUi.PickedIndex=-1;lineUi.MaterialTrace=0;
                lineUi.Editing=CanEdit?bp:null;lineUi.HeatMap=lineUi.GridMap=false;lineUi.WholeTrack=true;
            }
            if(CanEdit)planCache.Detach(lineUi.Displayed.Pick);
            if(CanEdit&&lineUi.Displayed.Pick.Trial.Load.Count==0)lineUi.Displayed.Pick.Inspect(lineUi.PreviewModel.Chain,lineUi.Displayed.Equipment);
            Go(Page.Enlarge);
        }
        void RefreshEditor(){
            if(lineUi.EditorPan!=null)lineUi.SavedPan=lineUi.EditorPan.normalizedPosition;
            Dirty();
        }
        void ApplyChange(Dictionary<int,int> next,Stack<Dictionary<int,int>> back,Stack<Dictionary<int,int>> from=null){
            try{
                if(!Here(lineUi.CalcSession)||lineUi.CalcLocation!=Location()){Back();Schedule();return;}
                var previous=next.Keys.ToDictionary(i=>i,i=>(int)lineUi.Enlarged.buildings[i].itemId);
                if(next.Any(k=>!World.Item(k.Value)))throw new InvalidOperationException("设备尚未解锁");
                lineUi.Displayed.Pick.Replace(next,lineUi.PreviewModel.Chain,lineUi.Displayed.Equipment);
                if(from!=null)from.Pop();else lineUi.RedoLine.Clear();
                back.Push(previous);RefreshEditor();
            }catch(Exception e){Alert(e.Message);}
        }
        string PartStatus(int index){
            if(index<0)return "悬停看负载，点击设备或带路可改等级。拖动平移图纸。";
            var b=lineUi.Enlarged.buildings[index];LoadInfo info;
            string name=World.Name(b.itemId);
            if(!lineUi.Displayed.Pick.Trial.Load.TryGetValue(index,out info))return name+"    格点 "+Math.Round(b.localOffset_x)+" × "+Math.Round(b.localOffset_y);
            return name+"    "+(info.Material>0?World.Name(info.Material):"")+"    "+Num(Math.Round(info.Rate,1))+" / "+Num(Math.Round(info.Limit,1))+" 每分    "+(info.Limit<=0?"":Math.Round(info.Rate*100/info.Limit)+"%")+(Stock.Belts.Contains(b.itemId)?"  整段估算":"");
        }
        void EditBar(){
            var q=lineUi.Displayed.Pick;
            Label(body,"预计 "+Num(Math.Round(q.Trial.Rate[lineUi.Product],2))+" / "+lineUi.PreviewModel.PerMinute+" 每分    "+Num(Math.Round(q.Power,2))+" MW",110,10,270,39,13,q.Trial.Fulfilment<.99999?Gold:Teal);
            ButtonAt(body,"满载",389,14,58,32,delegate{lineUi.HeatMap=!lineUi.HeatMap;lineUi.MaterialTrace=0;RefreshEditor();},lineUi.HeatMap?1:0,13);
            ButtonAt(body,"供电",454,14,58,32,delegate{lineUi.GridMap=!lineUi.GridMap;RefreshEditor();},lineUi.GridMap?1:0,13);
            ButtonAt(body,"撤销",519,14,67,32,lineUi.UndoLine.Count>0?(Action)(()=>ApplyChange(lineUi.UndoLine.Peek(),lineUi.RedoLine,lineUi.UndoLine)):null,lineUi.UndoLine.Count>0?0:4,13);
            ButtonAt(body,"重做",592,14,67,32,lineUi.RedoLine.Count>0?(Action)(()=>ApplyChange(lineUi.RedoLine.Peek(),lineUi.UndoLine,lineUi.RedoLine)):null,lineUi.RedoLine.Count>0?0:4,13);
            Tile(body,19,530,1072,1,LineC);
            Right(body,lineUi.GridMap?"蓝圈为保守供电范围":lineUi.HeatMap?"红色为接近满载":"点击亮起的物料可追踪带路",770,535,319,31,12,Blue);
            if(lineUi.PickedIndex<0){
                int x=22;
                foreach(var id in q.Layouts.Strips[0].Feeds.Take(15)){
                    int item=id;
                    var box=Round(body,x,577,38,35,item==lineUi.MaterialTrace?Selected:Strip,5);
                    Icon(box,item,7,5,25);HintOn(box,World.Name(item));
                    ActionOn(box,delegate{lineUi.MaterialTrace=lineUi.MaterialTrace==item?0:item;RefreshEditor();});x+=43;
                }
                Label(body,"局部编辑随蓝图保存，全局重排会重置。",686,578,278,34,12,Mute);
            }else{
                var b=lineUi.Enlarged.buildings[lineUi.PickedIndex];
                bool belt=Stock.Belts.Contains(b.itemId);
                var pool=belt?Stock.Belts:Stock.Arms.Contains(b.itemId)?Stock.Arms:Stock.Pools.FirstOrDefault(t=>t.Contains(b.itemId));
                Icon(body,b.itemId,23,579,30);
                Label(body,World.Name(b.itemId),64,575,172,39,13,Ice);
                if(pool!=null&&pool.Length>1){
                    Options(body,234,577,218,35,StepNames.Skip(1).Take(pool.Length).ToArray(),Array.IndexOf(pool,(int)b.itemId),k=>{
                        var next=new Dictionary<int,int>();LoadInfo d;
                        if(belt&&lineUi.WholeTrack&&q.Trial.Load.TryGetValue(b.index,out d)&&d.Line>=0){
                            foreach(var item in q.Trial.Load.Where(t=>t.Value.Line==d.Line))next[item.Key]=pool[k];
                        }else next[b.index]=pool[k];
                        if(pool[k]!=b.itemId||next.Count>1)ApplyChange(next,lineUi.UndoLine);
                    },13);
                }
                if(belt)ButtonAt(body,lineUi.WholeTrack?"改整段":"改单格",464,577,92,35,delegate{lineUi.WholeTrack=!lineUi.WholeTrack;RefreshEditor();},1,12);
                LoadInfo info;
                if(q.Trial.Load.TryGetValue(b.index,out info)&&info.Material>0){
                    int id=info.Material;
                    ButtonAt(body,lineUi.MaterialTrace==id?"取消追踪":"追踪 "+World.Name(id),563,577,157,35,delegate{lineUi.MaterialTrace=lineUi.MaterialTrace==id?0:id;RefreshEditor();},lineUi.MaterialTrace==id?1:0,12);
                    if(id!=lineUi.Product&&id>GameIds.LastRawResource&&planner.Get(id)!=null&&id!=q.Drug){
                        bool outside=lineUi.PreviewModel.Outside.Contains(id);
                        ButtonAt(body,outside?"改为自制并重排":"改为外接并重排",726,577,147,35,delegate{
                            Back();ToggleFeed(id,outside);
                        },0,12);
                    }
                }
                ButtonAt(body,"清选",881,577,73,35,delegate{lineUi.PickedIndex=-1;lineUi.MaterialTrace=0;RefreshEditor();},0,12);
            }
            ButtonAt(body,"保存蓝图",968,577,123,35,SaveLive,2,13);
        }
        void LargeView(){
            var bp=lineUi.Enlarged;if(bp==null){Back();return;}
            bool edit=CanEdit;
            ButtonAt(body,"‹  返回",21,14,79,33,Back,0,14);
            if(edit)EditBar();
            else{
                Title(body,bp.shortDesc,115,10,365,40,17);
                Label(body,"按住图纸拖动",510,12,145,39,13,Mute);
            }
            Options(body,681,14,294,33,new[]{"整图","2 倍","4 倍","8 倍"},lineUi.ZoomIndex,k=>{lineUi.ZoomIndex=k;RefreshEditor();},13);
            int height=edit?461:557;
            var viewport=Round(body,18,61,1076,height,Ink,9);
            viewport.GetComponent<Image>().raycastTarget=true;
            viewport.gameObject.AddComponent<RectMask2D>();
            float grid=Mathf.Min(1068f/(bp.dragBoxSize_x+3f),(height-5f)/(bp.dragBoxSize_y+3.5f));
            float size=Mathf.Min(24,grid*(1<<lineUi.ZoomIndex));
            float w=Mathf.Max(1076,(bp.dragBoxSize_x+3f)*size+8);
            float h=Mathf.Max(height,(bp.dragBoxSize_y+3.5f)*size+5);
            var sheet=Box(viewport,"Pan",-(w-1076)*Mathf.Clamp01(lineUi.SavedPan.x),-(h-height)*(1-Mathf.Clamp01(lineUi.SavedPan.y)),w,h);
            PaintPlan(sheet,bp,0,0,w,h,false);
            var pan=lineUi.EditorPan=viewport.gameObject.AddComponent<ScrollRect>();
            pan.viewport=viewport;pan.content=sheet;pan.inertia=false;pan.movementType=ScrollRect.MovementType.Clamped;
            pan.horizontal=w>1076;pan.vertical=h>height;
            if(edit){
                var text=Label(body,PartStatus(lineUi.PickedIndex),22,535,750,32,13,Ice);
                var picker=viewport.gameObject.AddComponent<MapPick>();
                var d=picker.Drawing=sheet.GetComponentInChildren<PlanDrawing>();
                d.ShowGrid=lineUi.GridMap;d.Heat=lineUi.HeatMap;d.SelectedIndex=lineUi.PickedIndex;d.Trace=lineUi.MaterialTrace;d.Rates=lineUi.Displayed.Pick.Trial.Load;
                d.SetVerticesDirty();
                picker.Click=i=>{lineUi.PickedIndex=i;RefreshEditor();};
                picker.Hover=i=>{if(text!=null&&CanEdit)text.text=PartStatus(i>=0?i:lineUi.PickedIndex);};
            }
        }
    }
}
