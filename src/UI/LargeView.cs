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
            var cell=Drawing.Cell(p);float x=cell.x,y=cell.y;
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
            if(index<0)return "鼠标放上去看负载，点设备或传送带可以换等级，按住能拖动图纸。"+
                (lineUi.HeatMap?"越红越接近满载。":"")+(lineUi.GridMap?"蓝圈是供电范围，按保守值画。":"");
            var b=lineUi.Enlarged.buildings[index];LoadInfo info;
            string name=World.Name(b.itemId);
            if(!lineUi.Displayed.Pick.Trial.Load.TryGetValue(index,out info))return name+"    第 "+Math.Round(b.localOffset_x)+" 列，第 "+Math.Round(b.localOffset_y)+" 行";
            return name+"    "+(info.Material>0?World.Name(info.Material)+"每分钟 ":"每分钟 ")+Num(Math.Round(info.Rate,1))+" 件"+
                (info.Limit<=0?"":"，最多 "+Num(Math.Round(info.Limit,1))+" 件，占 "+Math.Round(info.Rate*100/info.Limit)+"%")+
                (Stock.Belts.Contains(b.itemId)?"    按整条带估算":"");
        }
        void EditBar(){
            var q=lineUi.Displayed.Pick;
            Title(body,"放大编辑",114,8,130,42,23);
            HintOn(ButtonAt(body,"看负载",372,13,68,33,delegate{lineUi.HeatMap=!lineUi.HeatMap;lineUi.MaterialTrace=0;RefreshEditor();},lineUi.HeatMap?1:0,13),"给设备和传送带上色，越红越接近满载");
            HintOn(ButtonAt(body,"看供电",446,13,68,33,delegate{lineUi.GridMap=!lineUi.GridMap;RefreshEditor();},lineUi.GridMap?1:0,13),"圈出电力设备能供电的范围");
            ButtonAt(body,"撤销",532,13,58,33,lineUi.UndoLine.Count>0?(Action)(()=>ApplyChange(lineUi.UndoLine.Peek(),lineUi.RedoLine,lineUi.UndoLine)):null,lineUi.UndoLine.Count>0?0:4,13);
            ButtonAt(body,"重做",596,13,58,33,lineUi.RedoLine.Count>0?(Action)(()=>ApplyChange(lineUi.RedoLine.Peek(),lineUi.UndoLine,lineUi.RedoLine)):null,lineUi.RedoLine.Count>0?0:4,13);
            bool slow=q.Trial.Fulfilment<.99999;
            Right(body,"预计每分钟 "+Num(Math.Round(q.Trial.Rate[lineUi.Product],2))+(slow?"，目标 "+lineUi.PreviewModel.PerMinute:"")+"    "+Num(Math.Round(q.Power,2))+" MW",800,533,290,31,13,slow?Gold:Teal);
            if(lineUi.PickedIndex<0){
                int x=100;
                HintOn(Label(body,"追踪材料",22,577,72,35,13,Mute).rectTransform,"点一种材料，图上只亮它走过的传送带");
                foreach(var id in q.Layouts.Strips[0].Feeds.Take(13)){
                    int item=id;
                    var box=Round(body,x,577,38,35,item==lineUi.MaterialTrace?Selected:Strip,5);
                    Icon(box,item,7,5,25);HintOn(box,World.Name(item));
                    ActionOn(box,delegate{lineUi.MaterialTrace=lineUi.MaterialTrace==item?0:item;RefreshEditor();});x+=43;
                }
                Right(body,"这里的改动会存进蓝图，重新规划会清掉",666,578,276,34,12,Ghost);
            }else{
                var b=lineUi.Enlarged.buildings[lineUi.PickedIndex];
                bool belt=Stock.Belts.Contains(b.itemId);
                var pool=belt?Stock.Belts:Stock.Arms.Contains(b.itemId)?Stock.Arms:Stock.Pools.FirstOrDefault(t=>t.Contains(b.itemId));
                Icon(body,b.itemId,23,579,30);
                Label(body,World.Name(b.itemId),62,575,160,39,14,Ice);
                if(pool!=null&&pool.Length>1){
                    Options(body,226,577,196,35,StepNames.Skip(1).Take(pool.Length).ToArray(),Array.IndexOf(pool,(int)b.itemId),k=>{
                        var next=new Dictionary<int,int>();LoadInfo d;
                        if(belt&&lineUi.WholeTrack&&q.Trial.Load.TryGetValue(b.index,out d)&&d.Line>=0){
                            foreach(var item in q.Trial.Load.Where(t=>t.Value.Line==d.Line))next[item.Key]=pool[k];
                        }else next[b.index]=pool[k];
                        if(pool[k]!=b.itemId||next.Count>1)ApplyChange(next,lineUi.UndoLine);
                    },13);
                }
                if(belt)Options(body,432,577,126,35,new[]{"整条","单格"},lineUi.WholeTrack?0:1,k=>{lineUi.WholeTrack=k==0;RefreshEditor();},13);
                LoadInfo info;
                if(q.Trial.Load.TryGetValue(b.index,out info)&&info.Material>0){
                    int id=info.Material;
                    ButtonAt(body,lineUi.MaterialTrace==id?"取消追踪":"追踪 "+World.Name(id),568,577,142,35,delegate{lineUi.MaterialTrace=lineUi.MaterialTrace==id?0:id;RefreshEditor();},lineUi.MaterialTrace==id?1:0,13);
                    if(id!=lineUi.Product&&!planner.SelectedSource(id).IsMining&&planner.Get(id)!=null&&id!=q.Drug){
                        bool outside=q.NetInlets.ContainsKey(id);
                        HintOn(ButtonAt(body,outside?"改自制":"改外供",716,577,80,35,delegate{
                            Back();ToggleFeed(id,outside);
                        },0,13),"会回到规划页重新排布，这里的改动会清掉");
                    }
                }
                ButtonAt(body,"取消选择",846,577,92,35,delegate{lineUi.PickedIndex=-1;lineUi.MaterialTrace=0;RefreshEditor();},5,13);
            }
            ButtonAt(body,"保存蓝图",950,572,142,42,SaveLive,2,15);
        }
        void LargeView(){
            var bp=lineUi.Enlarged;if(bp==null){Back();return;}
            bool edit=CanEdit;
            BackKey();
            if(edit)EditBar();
            else{
                Title(body,"放大查看",114,8,120,42,23);
                Label(body,bp.shortDesc,240,10,300,40,14,Mute);
                Right(body,"按住图纸能拖动",540,10,120,40,12,Ghost);
            }
            Options(body,676,13,306,33,new[]{"整图","2 倍","4 倍","8 倍"},lineUi.ZoomIndex,k=>{lineUi.ZoomIndex=k;RefreshEditor();},13);
            int height=edit?461:557;
            var viewport=Round(body,18,61,1076,height,Ink,9);
            viewport.GetComponent<Image>().raycastTarget=true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var site=SpotFor(bp);
            float wide=site==null?1:(float)Math.Max(site.Ratio(0),site.Ratio(bp.dragBoxSize_y-1));
            float across=(bp.dragBoxSize_x-1)*Mathf.Max(1,wide)+4f;
            float grid=Mathf.Min(1068f/across,(height-5f)/(bp.dragBoxSize_y+3.5f));
            float size=Mathf.Min(24,grid*(1<<lineUi.ZoomIndex));
            float w=Mathf.Max(1076,across*size+8);
            float h=Mathf.Max(height,(bp.dragBoxSize_y+3.5f)*size+5);
            var sheet=Box(viewport,"Pan",-(w-1076)*Mathf.Clamp01(lineUi.SavedPan.x),-(h-height)*(1-Mathf.Clamp01(lineUi.SavedPan.y)),w,h);
            var icons=PaintPlan(sheet,bp,0,0,w,h,false);
            var pan=lineUi.EditorPan=viewport.gameObject.AddComponent<ScrollRect>();
            pan.viewport=viewport;pan.content=sheet;pan.inertia=false;pan.movementType=ScrollRect.MovementType.Clamped;
            pan.horizontal=w>1076;pan.vertical=h>height;
            if(icons!=null){
                // Icons for the part on screen and a little around it. They
                // move along once the player has dragged the sheet that far.
                RectTransform shown=null;var area=new Rect();
                Action follow=()=>{
                    float left=Mathf.Max(0,-sheet.anchoredPosition.x),top=Mathf.Max(0,sheet.anchoredPosition.y);
                    if(shown!=null&&left>=area.xMin&&top>=area.yMin&&Mathf.Min(w,left+1076)<=area.xMax&&Mathf.Min(h,top+height)<=area.yMax)return;
                    if(shown!=null)Destroy(shown.gameObject);
                    area=new Rect(left-300,top-150,1076+600,height+300);
                    shown=icons(area);
                };
                follow();pan.onValueChanged.AddListener(delegate{follow();});
            }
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
