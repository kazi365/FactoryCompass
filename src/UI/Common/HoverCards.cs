using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        RectTransform flyout, hintLayer, hintOwner;
        // Set by a small panel that shows its effect on the page behind it.
        bool flyoutStays;
        sealed class MenuEntry {
            internal string Label,Note;
            internal Action Select;
            internal int Icon;
            internal bool Chosen;
            internal MenuEntry(string label,Action select,bool chosen=false,int icon=0,string note=""){
                Label=label;Select=select;Chosen=chosen;Icon=icon;Note=note;
            }
        }
        bool CloseFlyout(){
            flyoutStays=false;
            if(!flyout)return false;
            flyout.gameObject.SetActive(false);Destroy(flyout.gameObject);flyout=null;return true;
        }
        void ClearHint(){
            if(hintLayer){hintLayer.gameObject.SetActive(false);Destroy(hintLayer.gameObject);}
            hintLayer=null;hintOwner=null;
        }
        // The window pivots at its centre. Convert local coordinates to the
        // top-left origin used by child overlays before clamping them.
        void PlaceNear(RectTransform anchor,RectTransform overlay,bool sidebar){
            var lo=window.InverseTransformPoint(anchor.TransformPoint(new Vector3(anchor.rect.xMin,anchor.rect.yMin,0)));
            var hi=window.InverseTransformPoint(anchor.TransformPoint(new Vector3(anchor.rect.xMax,anchor.rect.yMax,0)));
            var origin=new Vector3(window.rect.xMin,window.rect.yMax,0);
            lo-=origin;hi-=origin;
            float w=overlay.rect.width,h=overlay.rect.height;
            float left=sidebar?1108+(276-w)/2:Mathf.Clamp((lo.x+hi.x-w)/2,9,window.rect.width-w-9);
            float top=-lo.y+7;
            if(top+h>window.rect.height-8)top=-hi.y-h-7;
            overlay.anchoredPosition=new Vector2(left,-Mathf.Clamp(top,8,window.rect.height-h-8));
        }
        RectTransform FloatCard(RectTransform layer,float w,float h){
            Round(layer,-3,3,w+6,h+5,C(0x020812,.6f),11);
            return Border(layer,0,0,w,h,C(0x13253a,.99f),C(0x3f6484,.9f),9);
        }
        void OpenFlyout(RectTransform anchor,List<MenuEntry> items,float width){
            if(!anchor||items.Count==0)return;
            CloseFlyout();ClearHint();
            flyout=Box(window,"Dismiss",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,delegate{CloseFlyout();});
            float height=12+37*items.Count;
            var layer=Box(flyout,"Actions",0,0,width,height);
            PlaceNear(anchor,layer,false);
            var host=FloatCard(layer,width,height);
            for(int i=0;i<items.Count;i++){
                var choice=items[i];
                var row=Round(host,5,5+37*i,width-12,35,choice.Chosen?Selected:C(0x203650,choice.Select==null?0f:.45f),6);
                if(choice.Icon>0)Icon(row,choice.Icon,7,8,19);
                float x=choice.Icon>0?33:11;
                float right=choice.Note!=""?59:choice.Chosen?33:16;
                Label(row,choice.Label,x,0,width-12-x-right,35,14,choice.Select==null?Ghost:choice.Chosen?Teal:Ice);
                if(choice.Note!="")Right(row,choice.Note,width-72,0,50,35,12,Mute);
                else if(choice.Chosen)Tick(row,width-31,17,Teal);
                if(choice.Select!=null)ActionOn(row,delegate{
                    CloseFlyout();choice.Select();
                });
            }
        }
        RectTransform Selector(Transform host,float x,float y,float w,float h,string label,
                Func<List<MenuEntry>> entries,int icon=0,float menuWidth=208){
            var box=Round(host,x,y,w,h,C(0x1b3048),6);
            if(icon>0)Icon(box,icon,8,(h-22)/2,20);
            int start=icon>0?34:10;
            Label(box,label,start,0,w-start-26,h-1,14,Ice);
            Stroke(box,w-19,h/2,7,1.5f,-42,Mute);Stroke(box,w-14,h/2,7,1.5f,42,Mute);
            ActionOn(box,()=>OpenFlyout(box,entries(),Math.Max(w,menuWidth)));
            return box;
        }
        void ChoiceList(Transform host,float x,float y,float w,float h,string[] labels,int selected,Action<int> set,string prefix=""){
            Selector(host,x,y,w,h,prefix+labels[selected],delegate{
                var list=new List<MenuEntry>();
                for(int i=0;i<labels.Length;i++){
                    int index=i;
                    list.Add(new MenuEntry(labels[index],()=>{if(index!=selected)set(index);},index==selected));
                }
                return list;
            },0,Math.Max(154,w));
        }

        // Only the hovered cell owns its card. Decorative images and text
        // do not receive pointer events or block the underlying scroll view.
        void BindHint(RectTransform cell,Func<RectTransform,Vector2> build,bool sidebar){
            // Plain text and tiles ignore the pointer unless told otherwise.
            var face=cell.GetComponent<Graphic>();
            if(face!=null)face.raycastTarget=true;
            cell.gameObject.AddComponent<ItemHover>().Display=show=>{
                if(!show){if(hintOwner==cell)ClearHint();return;}
                if(!cell||!cell.gameObject.activeInHierarchy||flyout||!window)return;
                ClearHint();hintOwner=cell;
                hintLayer=Box(window,"HoverCard",0,0,1,1);
                hintLayer.sizeDelta=build(hintLayer);
                PlaceNear(cell,hintLayer,sidebar);
            };
        }
        void HintOn(RectTransform cell,string message){
            if(String.IsNullOrWhiteSpace(message))return;
            BindHint(cell,layer=>{
                string content=String.Join("\n",message.Split(new[]{"    ·    "},StringSplitOptions.RemoveEmptyEntries));
                var text=Label(layer,content,13,8,262,32,14,Ice,TextAnchor.MiddleLeft,false,true);
                float w=Mathf.Clamp(Mathf.Ceil(text.preferredWidth)+6,54,262);
                text.rectTransform.sizeDelta=new Vector2(w,32);
                float h=Mathf.Clamp(Mathf.Ceil(text.preferredHeight)+4,20,window.rect.height-38);
                text.rectTransform.sizeDelta=new Vector2(w,h);
                FloatCard(layer,w+26,h+16);text.transform.SetAsLastSibling();
                return new Vector2(w+26,h+16);
            },false);
        }
        sealed class HintInfo {
            internal int Item;
            internal string Title,Status="",Action="";
            internal readonly List<KeyValuePair<string,string>> Lines=new List<KeyValuePair<string,string>>();
            internal void Add(string label,string value){
                Lines.Add(new KeyValuePair<string,string>(label,value));
            }
        }
        void DataHint(RectTransform cell,Func<HintInfo> read,bool sidebar=true){
            BindHint(cell,layer=>{
                var info=read();
                const int w=254;
                int h=51+23*info.Lines.Count+(info.Action==""?0:32);
                var panel=FloatCard(layer,w,h);
                if(info.Item>0)Icon(panel,info.Item,11,9,22);
                int start=info.Item==0?13:40;
                Title(panel,info.Title,start,4,190-start,32,18);
                Right(panel,info.Status,190,4,50,32,13,Teal,true);
                Tile(panel,12,39,228,1,LineC);
                int y=44;
                foreach(var pair in info.Lines){
                    Label(panel,pair.Key,13,y,104,23,13,Mute);
                    Right(panel,pair.Value,117,y,122,23,13,Ice);
                    y+=23;
                }
                if(info.Action!=""){
                    Tile(panel,12,y+4,228,1,LineC);
                    Label(panel,info.Action,13,y+6,226,29,13,Teal);
                }
                return new Vector2(w,h);
            },sidebar);
        }
        string RouteRate(double perMinute){
            return lineUi.RouteScale==2?Num(perMinute/60)+" / 秒":Num(perMinute)+" / 分";
        }
        void RouteCard(RectTransform cell,Plan plan,CraftRow row,RecipeEdge edge,string state,bool choices){
            int id=row.Item;
            DataHint(cell,delegate{
                var info=new HintInfo{Title=World.Name(id),Item=id,Status=state};
                if(edge!=null){
                    info.Add(edge.Return?"内部回流":"用于"+World.Name(edge.Parent),
                        lineUi.RouteScale==0?Num(edge.Quantity)+" / 轮":RouteRate(edge.PerMinute));
                    if(lineUi.RouteScale==0)info.Add("本支用量",RouteRate(edge.PerMinute));
                    if(!edge.Return&&Math.Abs(plan.Required(id)-edge.PerMinute)>.00001)
                        info.Add("全线合计",RouteRate(plan.Required(id)));
                }else{
                    info.Add(row.Final?"目标产量":row.IsInput?"净入口":"全线合计",RouteRate(row.IsInput?row.InletRate:row.TotalRate));
                    if(row.Consumers.Count>0)
                        info.Add("用于",string.Join("、",row.Consumers.OrderBy(n=>n).Select(World.Name).ToArray()));
                }
                Line stage;
                if((edge==null||!edge.Return)&&plan.Steps.TryGetValue(id,out stage)){
                    string recipe=World.RecipeName(stage.Formula.Id);
                    if(choices)
                        info.Add(planner.Choices.ContainsKey(id)?"指定配方":"自动配方",recipe);
                    else if(recipe!=info.Title)info.Add("配方",recipe);
                    info.Add(plan.FromLayout?"图内设备":"理论设备",World.Name(stage.Machine.Id)+" × "+Num(stage.Count));
                    info.Add(plan.FromLayout?"设备功率":"理论功率",Num(Math.Round(stage.MW,2))+" MW");
                    if(HasLayout&&lineUi.Displayed.Pick.Units.ContainsKey(id)){
                        var units=lineUi.Displayed.Pick.Units[id];
                        if(units.Count!=stage.Count||units.Any(a=>a.FixedMachine!=stage.Machine.Id))
                            info.Add("图内设备",units.Count+" 台");
                    }
                }
                if(plan.Supply.ContainsKey(id)&&desk.Online)
                    info.Add("本星可接",RouteRate(Local(id).Available));
                if(plan.Seed.ContainsKey(id))info.Add("单台启动",Num(plan.Seed[id])+" 件");
                info.Action=edge!=null&&edge.Toggle?"点图标定位，右侧切换自制或外供":"点击定位材料及消耗方";
                if(choices)info.Action="名称旁的按钮可换配方或来源";
                return info;
            });
        }
    }
}
