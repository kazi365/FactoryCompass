using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
namespace FactoryCompass {
    public sealed class BlueprintScroll : ScrollRect {
        internal Action<int,Vector2> Zoom;
        public override void OnScroll(PointerEventData e){
            if(Zoom==null||e.scrollDelta.y==0){base.OnScroll(e);return;}
            Vector2 at;
            if(RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport,e.position,e.enterEventCamera,out at))
                Zoom(e.scrollDelta.y>0?1:-1,new Vector2(at.x,-at.y));
            e.Use();
        }
    }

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

        // Joined sheets are checked stage by stage, so parts of them cannot be
        // changed by hand.
        bool CanEdit{get{return HasLayout&&lineUi.Displayed.Complete&&!lineUi.Displayed.Pick.Modular&&!lineUi.Displayed.Pick.IsFractionator&&lineUi.Displayed.Pick.LoopRecipe==0&&lineUi.Displayed.Pick.Layouts.Pages[0]==lineUi.Enlarged;}}
        void OpenLarge(BlueprintData bp){
            ClearSupplyTrial();
            lineUi.Enlarged=bp;lineUi.LargeZoom=1;lineUi.EditorPan=null;lineUi.SavedPan=Vector2.one*.5f;
            if(lineUi.Editing!=bp){
                lineUi.UndoLine.Clear();lineUi.RedoLine.Clear();lineUi.PickedIndex=-1;lineUi.MaterialTrace=0;
                lineUi.Editing=CanEdit?bp:null;lineUi.HeatMap=lineUi.GridMap=false;lineUi.WholeTrack=true;
            }
            if(CanEdit)planCache.Detach(lineUi.Displayed.Pick);
            if(CanEdit&&lineUi.Displayed.Pick.Trial.Load.Count==0)lineUi.Displayed.Pick.Inspect(lineUi.PreviewModel.Chain,lineUi.Displayed.Equipment);
            Go(Page.Enlarge);
        }
        // Says why the tools for editing are grey.
        string EditBlock(){
            var pick=HasLayout?lineUi.Displayed.Pick:null;
            if(pick==null||!pick.Layouts.Pages.Contains(lineUi.Enlarged))
                return MallGoals||sheets!=null&&sheets.IntegratedMall?"超市的设备是一起算好的，要换等级请在规划页左侧选":"只能改「规划产线」里刚画好的图";
            if(pick.Modular)return "大图分段做，每段都和别的段配好了，不能单独改设备。要换等级请在规划页左侧选";
            if(pick.IsFractionator||pick.LoopRecipe!=0)return "分馏和循环产线的设备数要互相配套，不能单独改";
            return "只有整套图的第一张可以改";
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
                var pick=lineUi.Displayed.Pick;
                // The sheet being built is this very one. Draw another to edit.
                if(hasJob&&job.Pages.Layouts==pick.Layouts||sheets!=null&&sheets.Layouts==pick.Layouts){
                    Back();PlanAfresh();Alert("这张图已经拿去建造。正在另画一张，画好后再改。");return;
                }
                planShelf.Forget(pick);
                pick.Replace(next,lineUi.PreviewModel.Chain,lineUi.Displayed.Equipment);
                if(from!=null)from.Pop();else lineUi.RedoLine.Clear();
                back.Push(previous);RefreshEditor();
            }catch(Exception e){Alert(e.Message);}
        }
        string PartStatus(int index){
            bool edit=CanEdit;
            if(index<0){
                if(FlowOf(lineUi.Enlarged).Goods.Contains(lineUi.MaterialTrace))return GoodText(lineUi.MaterialTrace);
                if(!edit)return "点材料或图上的设备，看它从哪来、到哪去。按住能拖动图纸。";
                if(lineUi.HeatMap||lineUi.GridMap)
                    return (lineUi.HeatMap?"越红越接近满载。":"")+(lineUi.GridMap?"蓝圈是供电范围，按保守值画。":"");
                return lineUi.UndoLine.Count>0?"改动会存进蓝图，重新规划会清掉。":"鼠标放上去看负载，点设备或传送带可以换等级，按住能拖动图纸。";
            }
            if(!edit)return PartText(index);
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
            Right(body,"预计每分钟 "+Num(Math.Round(q.Trial.Rate[lineUi.Product],2))+(slow?"，目标 "+lineUi.PreviewModel.PerMinute:"")+"    "+Num(Math.Round(q.Power,2))+" MW",WorkWidth-312,577,290,31,13,slow?Gold:Teal);
            if(lineUi.PickedIndex>=0){
                var b=lineUi.Enlarged.buildings[lineUi.PickedIndex];
                bool belt=Stock.Belts.Contains(b.itemId);
                var pool=belt?Stock.Belts:Stock.Arms.Contains(b.itemId)?Stock.Arms:Stock.Pools.FirstOrDefault(t=>t.Contains(b.itemId));
                Icon(body,b.itemId,23,623,30);
                Label(body,World.Name(b.itemId),62,619,160,39,14,Ice);
                if(pool!=null&&pool.Length>1){
                    Options(body,226,621,196,35,StepNames.Skip(1).Take(pool.Length).ToArray(),Array.IndexOf(pool,(int)b.itemId),k=>{
                        var next=new Dictionary<int,int>();LoadInfo d;
                        if(belt&&lineUi.WholeTrack&&q.Trial.Load.TryGetValue(b.index,out d)&&d.Line>=0){
                            foreach(var item in q.Trial.Load.Where(t=>t.Value.Line==d.Line))next[item.Key]=pool[k];
                        }else next[b.index]=pool[k];
                        if(pool[k]!=b.itemId||next.Count>1)ApplyChange(next,lineUi.UndoLine);
                    },13);
                }
                if(belt)Options(body,432,621,126,35,new[]{"整条","单格"},lineUi.WholeTrack?0:1,k=>{lineUi.WholeTrack=k==0;RefreshEditor();},13);
                LoadInfo info;
                if(q.Trial.Load.TryGetValue(b.index,out info)&&info.Material>0){
                    int id=info.Material;
                    ButtonAt(body,lineUi.MaterialTrace==id?"取消追踪":"追踪 "+World.Name(id),568,621,142,35,delegate{lineUi.MaterialTrace=lineUi.MaterialTrace==id?0:id;RefreshEditor();},lineUi.MaterialTrace==id?1:0,13);
                    if(id!=lineUi.Product&&!planner.SelectedSource(id).IsMining&&planner.Get(id)!=null&&id!=q.Drug){
                        bool outside=q.NetInlets.ContainsKey(id);
                        HintOn(ButtonAt(body,outside?"改自制":"改外供",716,621,80,35,delegate{
                            Back();ToggleFeed(id,outside);
                        },0,13),"会回到规划页重新排布，这里的改动会清掉");
                    }
                }
                ButtonAt(body,"取消选择",WorkWidth-266,621,92,35,delegate{lineUi.PickedIndex=-1;lineUi.MaterialTrace=0;RefreshEditor();},5,13);
            }
            var keep=ButtonAt(body,"保存蓝图",WorkWidth-162,616,142,42,rateStale?null:(Action)SaveLive,rateStale?4:2,15);
            if(rateStale)HintOn(keep,"产量还没填完，填好后图纸会重画");
        }
        // What a part of a sheet that is only looked at has to do with goods.
        string PartText(int index){
            var b=lineUi.Enlarged.buildings[index];
            string name=World.Name(b.itemId);
            var f=b.recipeId>0?LDB.recipes.Select(b.recipeId):null;
            Func<IEnumerable<int>,string> list=ids=>string.Join("、",ids.Select(World.Name).ToArray());
            if(f!=null)return name+"    "+list(f.Items)+" → "+list(f.Results);
            var goods=FlowOf(lineUi.Enlarged).At(index);
            return goods.Count==0?name:name+"    "+list(goods);
        }
        // How much of a material there is, and who makes and uses it here.
        string GoodText(int item){
            var flow=FlowOf(lineUi.Enlarged);
            int makes=0,uses=0;
            foreach(var b in lineUi.Enlarged.buildings){
                int role=flow.Role(b,item);
                if(role==SheetFlow.Makes)makes++;else if(role==SheetFlow.Uses)uses++;
            }
            double rate=GoodRate(item);
            string where=flow.Entering.Contains(item)?"从图外送来":makes>0?"绿框 "+makes+" 台在做":"";
            string used=uses>0?"蓝框 "+uses+" 台在用":flow.Leaving.Contains(item)?"送出图外":"";
            return World.Name(item)+(rate>0?"    每分钟 "+Num(Math.Round(rate,1))+" 件":"")+
                "    "+string.Join("，",new[]{where,used}.Where(t=>t!="").ToArray());
        }
        // Only a plan on a single sheet moves all of the material on it.
        double GoodRate(int item){
            if(!HasLayout||!lineUi.Displayed.Complete||lineUi.PreviewModel.Chain==null)return 0;
            var pick=lineUi.Displayed.Pick;double rate;
            if(pick.Layouts.Pages.Count!=1||pick.Layouts.Pages[0]!=lineUi.Enlarged)return 0;
            var need=lineUi.PreviewModel.Chain.Active.FirstOrDefault(n=>n.Id==item);
            return need!=null?need.Rate:pick.NetInlets!=null&&pick.NetInlets.TryGetValue(item,out rate)?rate:0;
        }
        // Every material of the sheet, from what comes in to what goes out.
        // Pointing at one lights its way, a click keeps it lit.
        Dictionary<int,Image> GoodsBar(SheetFlow flow,float x,float y,float width,Action<int> touch,Action<int> pick){
            var cells=new Dictionary<int,Image>();
            var goods=flow.Goods;
            const float parting=9;
            Func<int,int> group=item=>flow.Entering.Contains(item)?0:flow.Leaving.Contains(item)?2:1;
            float room=width-parting*2,pitch=Mathf.Min(43,Mathf.Floor(room/Mathf.Max(1,goods.Count)));
            int rows=1;
            if(pitch<29){rows=2;pitch=Mathf.Min(29,Mathf.Floor(room/Mathf.Ceil(goods.Count/2f+.5f)));}
            float high=rows==1?Mathf.Min(35,pitch-3):21,at=x;
            int row=0;
            for(int i=0;i<goods.Count;i++){
                int item=goods[i];
                if(i>0&&group(goods[i-1])!=group(item)&&at>x){
                    Tile(body,at+parting*.5f-3,y+4,1,high-8,LineC);at+=parting;
                }
                if(at+pitch-3>x+width+.5f&&row+1<rows){row++;y+=high+3;at=x;}
                var box=Round(body,at,y,pitch-3,high,item==lineUi.MaterialTrace?Selected:Strip,5);
                float icon=Mathf.Min(25,high-4,pitch-6);
                Icon(box,item,(pitch-3-icon)*.5f,(high-icon)*.5f,icon);
                box.gameObject.AddComponent<ItemHover>().Touch=on=>touch(on?item:0);
                ActionOn(box,()=>pick(item));
                cells[item]=box.GetComponent<Image>();
                at+=pitch;
            }
            return cells;
        }
        void LargeView(){
            var bp=lineUi.Enlarged;if(bp==null){Back();return;}
            bool edit=CanEdit;
            BackKey();
            if(edit)EditBar();
            else{
                Title(body,"放大查看",114,8,120,42,23);
                Label(body,bp.shortDesc,240,10,280,40,14,Mute);
                string why=EditBlock();
                HintOn(ButtonAt(body,"看负载",532,13,68,33,null,4,13),why);
                HintOn(ButtonAt(body,"改设备",606,13,68,33,null,4,13),why);
            }
            var flow=FlowOf(bp);
            int height=flow.Goods.Count>0?505:601,view=WorkWidth-36;
            var viewport=Round(body,18,61,view,height,Ink,9);
            viewport.GetComponent<Image>().raycastTarget=true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var site=SpotFor(bp);
            float wide=site==null?1:(float)Math.Max(site.Ratio(0),site.Ratio(bp.dragBoxSize_y-1));
            float across=(bp.dragBoxSize_x-1)*Mathf.Max(1,wide)+4f;
            float grid=Mathf.Min((view-8f)/across,(height-5f)/(bp.dragBoxSize_y+3.5f));
            float size=Mathf.Min(24,grid*lineUi.LargeZoom);
            float w=Mathf.Max(view,across*size+8);
            float h=Mathf.Max(height,(bp.dragBoxSize_y+3.5f)*size+5);
            var sheet=Box(viewport,"Pan",-(w-view)*Mathf.Clamp01(lineUi.SavedPan.x),-(h-height)*(1-Mathf.Clamp01(lineUi.SavedPan.y)),w,h);
            var icons=PaintPlan(sheet,bp,0,0,w,h,false);
            var pan=viewport.gameObject.AddComponent<BlueprintScroll>();
            lineUi.EditorPan=pan;
            // The sheet stops growing at 24 pixels a cell.
            float most=Mathf.Clamp(24/grid,1,8);
            Action<float,Vector2> scale=(to,at)=>{
                float next=Mathf.Clamp(to,1,most);
                if(Mathf.Abs(next-lineUi.LargeZoom)<.001f)return;
                // What is under the pointer stays there.
                var part=new Vector2((at.x-sheet.anchoredPosition.x)/w,(at.y+sheet.anchoredPosition.y)/h);
                float grown=Mathf.Min(24,grid*next);
                float wider=Mathf.Max(view,across*grown+8),taller=Mathf.Max(height,(bp.dragBoxSize_y+3.5f)*grown+5);
                lineUi.LargeZoom=next;lineUi.EditorPan=null;
                lineUi.SavedPan=new Vector2(wider>view?Mathf.Clamp01((part.x*wider-at.x)/(wider-view)):.5f,
                    taller>height?1-Mathf.Clamp01((part.y*taller-at.y)/(taller-height)):.5f);
                Dirty();
            };
            var centre=new Vector2(view*.5f,height*.5f);
            pan.Zoom=(delta,at)=>scale(lineUi.LargeZoom*(delta>0?1.25f:.8f),at);
            bool small=lineUi.LargeZoom<=1.001f,full=lineUi.LargeZoom>=most-.001f;
            ButtonAt(body,"−",692,13,34,33,small?null:(Action)(()=>scale(lineUi.LargeZoom*.8f,centre)),small?4:0,15);
            Center(body,small?"整图":Num(Math.Round(lineUi.LargeZoom,1))+" 倍",728,13,60,33,13,Ice);
            ButtonAt(body,"+",790,13,34,33,full?null:(Action)(()=>scale(lineUi.LargeZoom*1.25f,centre)),full?4:0,15);
            ButtonAt(body,"看整图",830,13,68,33,small?null:(Action)(()=>scale(1,centre)),small?4:0,13);
            pan.viewport=viewport;pan.content=sheet;pan.inertia=false;pan.movementType=ScrollRect.MovementType.Clamped;
            pan.horizontal=w>view;pan.vertical=h>height;
            // Icons and the lit material cover the part on screen and a little
            // around it. They move along once the player has dragged that far.
            var map=sheet.GetComponentInChildren<PlanDrawing>();
            RectTransform shown=null,light=null;var area=new Rect();int lit=0;
            Action<int> show=item=>{
                if(light!=null)Destroy(light.gameObject);
                lit=item;light=LightPlan(map,item,false,area);
            };
            Action follow=()=>{
                float left=Mathf.Max(0,-sheet.anchoredPosition.x),top=Mathf.Max(0,sheet.anchoredPosition.y);
                if(area.width>0&&left>=area.xMin&&top>=area.yMin&&Mathf.Min(w,left+view)<=area.xMax&&Mathf.Min(h,top+height)<=area.yMax)return;
                area=new Rect(left-300,top-150,view+600,height+300);
                if(icons!=null){if(shown!=null)Destroy(shown.gameObject);shown=icons(area);}
                show(lit);
            };
            // Zoomed in, the lit part may lie elsewhere. Go to the nearest one.
            Action seek=()=>{
                if(lit<=0||w<=view&&h<=height)return;
                var middle=new Vector2(-sheet.anchoredPosition.x+view*.5f,-sheet.anchoredPosition.y-height*.5f);
                var best=Vector2.zero;float near=float.MaxValue;
                foreach(var b in bp.buildings){
                    if(flow.Role(b,lit)==SheetFlow.None)continue;
                    var spot=map.At(b.localOffset_x,b.localOffset_y);
                    if(Mathf.Abs(spot.x-middle.x)<view*.5f-38&&Mathf.Abs(spot.y-middle.y)<height*.5f-30)return;
                    if((spot-middle).sqrMagnitude<near){near=(spot-middle).sqrMagnitude;best=spot;}
                }
                if(near==float.MaxValue)return;
                sheet.anchoredPosition=new Vector2(Mathf.Clamp(view*.5f-best.x,view-w,0),Mathf.Clamp(-best.y-height*.5f,0,h-height));
                follow();
            };
            map.SelectedIndex=lineUi.PickedIndex;
            if(edit){map.ShowGrid=lineUi.GridMap;map.Heat=lineUi.HeatMap;map.Rates=lineUi.Displayed.Pick.Trial.Load;}
            map.SetVerticesDirty();
            lit=lineUi.MaterialTrace;
            follow();seek();pan.onValueChanged.AddListener(delegate{follow();});
            if(flow.Goods.Count==0)return;
            var text=Label(body,PartStatus(lineUi.PickedIndex),22,579,edit?WorkWidth-342:WorkWidth-44,32,13,Ice);
            Dictionary<int,Image> cells=null;
            Action<int> pick=item=>{
                lineUi.MaterialTrace=item==lineUi.MaterialTrace?0:item;
                if(lineUi.HeatMap){lineUi.HeatMap=false;RefreshEditor();return;}
                if(cells!=null)foreach(var cell in cells)cell.Value.color=cell.Key==lineUi.MaterialTrace?Selected:Strip;
                show(lineUi.MaterialTrace);seek();text.text=PartStatus(lineUi.PickedIndex);
            };
            if(lineUi.PickedIndex<0){
                Label(body,"追踪材料",22,621,72,35,13,Mute);
                cells=GoodsBar(flow,100,621,edit?WorkWidth-280:WorkWidth-120,item=>{
                    if(!text)return;
                    show(item>0?item:lineUi.MaterialTrace);
                    text.text=item>0?GoodText(item):PartStatus(lineUi.PickedIndex);
                },pick);
            }
            var picker=viewport.gameObject.AddComponent<MapPick>();
            picker.Drawing=map;
            picker.Click=i=>{
                if(edit){lineUi.PickedIndex=i;RefreshEditor();return;}
                int item=i<0?0:flow.Main(bp.buildings[i]);
                if(item!=0||lineUi.MaterialTrace!=0)pick(item!=0?item:lineUi.MaterialTrace);
            };
            picker.Hover=i=>{if(text!=null)text.text=PartStatus(i>=0?i:lineUi.PickedIndex);};
        }
    }
}
