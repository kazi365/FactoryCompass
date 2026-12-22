using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
namespace FactoryCompass {
    // Implement just enter/exit so ScrollRect still receives wheel and drag events.
    public sealed class ItemHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        internal Action<bool> Display;
        Coroutine wait;
        System.Collections.IEnumerator Reveal(){
            yield return new WaitForSecondsRealtime(.2f);
            wait=null;
            if(isActiveAndEnabled&&Display!=null)Display(true);
        }
        public void OnPointerEnter(PointerEventData e){
            if(wait==null&&isActiveAndEnabled)wait=StartCoroutine(Reveal());
        }
        void Clear(){
            if(wait!=null){StopCoroutine(wait);wait=null;}
            if(Display!=null)Display(false);
        }
        public void OnPointerExit(PointerEventData e){Clear();}
        void OnDisable(){Clear();}
    }
    public sealed partial class Assistant {
        // Body text, captions and headings have fixed roles at every screen scale.
        static int TypeSize(int size){
            return size<=12?size:size<18?13:size<22?14:17;
        }
        static Color RowTone(int index){return index%2==0?Panel:C(0x102036);}
        bool MallGoals {get{return page==Page.Goals&&!lineUi.FactoryMode;}}
        bool Broad {get{return MallGoals||page==Page.Calc||page==Page.Enlarge;}}
        readonly Dictionary<string,float> offsets=new Dictionary<string,float>();
        void Top(string key){offsets.Remove(key);}
        void Header(string title,string detail=""){
            int width=MallGoals?WorkWidth:Broad?BenchW:W;
            var back=Round(body,20,13,78,33,Strip,6);
            ActionOn(back,Back);
            Arrow(back,17,16,Mute,true);
            Center(back,trail.Count>0&&trail.Peek()==Page.Home?"首页":"返回",26,0,46,33,13,Ice);
            if(page==Page.Monitor){
                Title(body,"工厂监测",114,5,208,25,19);
                Label(body,detail,114,29,211,23,12,Mute);
                TabStrip(body,331,8,445,47,new[]{"工厂诊断","星球供需","施工验收","科技建议"},(int)diagnosticsUi.Tab,SwitchMonitor);
                return;
            }
            if(page==Page.Locate){
                Title(body,"查找",114,detail==""?16:5,208,25,19);
                Label(body,detail,114,29,211,23,12,Mute);
                TabStrip(body,331,8,223,47,new[]{"查找物品","定位超市"},locatingShops?1:0,SwitchLocator);
                return;
            }
            Title(body,MallGoals?"生产规划":title,115,8,MallGoals?220:412,42,23);
            if(detail!="")Right(body,detail,width-442,9,315,40,13,Mute);
            Tile(body,20,57,width-40,1,LineC);
        }
        void CompactSearch(InputField field,int x,int y,int w,int h){
            bool has=field.text.Length>0;
            ButtonAt(body,has?"清除":"搜索",x,y,w,h,delegate{
                if(has)field.text="";
                field.Select();field.ActivateInputField();
            },has?0:1,13);
        }
        // Only rows in or directly beside the viewport own GameObjects. Keep
        // independent pixel offsets so opening a detail and returning is cheap.
        void Rows(Transform parent,string key,int x,int y,int w,int h,int count,int pitch,
            Action<RectTransform,int> draw,bool keyboard=true){
            int length=count*pitch;
            if(length<=h){
                Top(key);
                for(int i=0;i<count;i++)draw(Box(parent,"Row",x,y+i*pitch,w,pitch),i);
                return;
            }
            var area=Box(parent,"List",x,y,w,h);
            var viewport=Box(area,"Viewport",0,0,w-9,h);
            Fill(viewport,C(0x000000,0f),true);
            viewport.gameObject.AddComponent<RectMask2D>();
            float start;offsets.TryGetValue(key,out start);
            start=Mathf.Clamp(start,0,length-h);
            var content=Box(viewport,"Rows",0,-start,w-9,length);
            var scroll=area.gameObject.AddComponent<ScrollRect>();
            scroll.content=content;scroll.viewport=viewport;scroll.inertia=false;
            scroll.horizontal=false;scroll.vertical=true;scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=pitch*2.8f;
            var rail=Round(area,w-6,2,5,h-4,C(0x13263b,.65f),2,true);
            var knob=Round(rail,0,0,5,h-4,C(0x4b86b4,.78f),2,true);
            knob.pivot=new Vector2(.5f,.5f);knob.sizeDelta=Vector2.zero;knob.anchoredPosition=Vector2.zero;
            var bar=rail.gameObject.AddComponent<Scrollbar>();
            bar.targetGraphic=knob.GetComponent<Image>();bar.handleRect=knob;
            bar.direction=Scrollbar.Direction.BottomToTop;
            var nav=bar.navigation;nav.mode=Navigation.Mode.None;bar.navigation=nav;
            bar.size=(float)h/length;bar.value=1-start/(length-h);
            scroll.verticalScrollbar=bar;
            int last=-100;
            var live=new Dictionary<int,RectTransform>();
            Action sync=delegate{
                float value=Mathf.Clamp(content.anchoredPosition.y,0,length-h);
                offsets[key]=value;
                int first=Math.Max(0,(int)(value/pitch)-1);
                if(first==last)return;
                last=first;
                int end=Math.Min(count,first+(h+pitch-1)/pitch+3);
                foreach(int row in live.Keys.Where(n=>n<first||n>=end).ToArray()){
                    var old=live[row];live.Remove(row);old.gameObject.SetActive(false);Destroy(old.gameObject);
                }
                for(int row=first;row<end;row++){
                    if(live.ContainsKey(row))continue;
                    var item=Box(content,"Row",0,row*pitch,w-9,pitch);
                    live.Add(row,item);draw(item,row);
                }
            };
            sync();
            scroll.onValueChanged.AddListener(delegate(Vector2 p){
                if(!area||!area.gameObject.activeInHierarchy)return;
                try{sync();}catch(Exception ex){Logger.LogWarning("List "+key+" "+ex.Message);}
            });
            if(keyboard)flip=delegate(int direction){
                if(!content)return;
                float top=Mathf.Clamp(content.anchoredPosition.y+direction*Math.Max(1,h/pitch)*pitch,0,length-h);
                content.anchoredPosition=new Vector2(0,top);sync();
            };
        }
        void Grid(Transform parent,string key,int x,int y,int width,int height,int count,int columns,int pitch,
            Action<RectTransform,int,int> draw,bool keyboard=true){
            Rows(parent,key,x,y,width,height,(count+columns-1)/columns,pitch,(row,i)=>{
                int w=(int)row.sizeDelta.x;
                for(int j=0;j<columns;j++){
                    int n=i*columns+j;if(n>=count)break;
                    int left=j*(w+5)/columns,span=(j+1)*(w+5)/columns-left-5;
                    draw(Box(row,"Cell",left,0,span,pitch-2),n,span);
                }
            },keyboard);
        }
    }
}
