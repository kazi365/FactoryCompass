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
        // The same without the short wait, for a change on the spot.
        internal Action<bool> Touch;
        Coroutine wait;
        System.Collections.IEnumerator Reveal(){
            yield return new WaitForSecondsRealtime(.2f);
            wait=null;
            if(isActiveAndEnabled&&Display!=null)Display(true);
        }
        public void OnPointerEnter(PointerEventData e){
            if(!isActiveAndEnabled)return;
            if(Touch!=null)Touch(true);
            if(wait==null)wait=StartCoroutine(Reveal());
        }
        void Clear(){
            if(Touch!=null)Touch(false);
            if(wait!=null){StopCoroutine(wait);wait=null;}
            if(Display!=null)Display(false);
        }
        public void OnPointerExit(PointerEventData e){Clear();}
        void OnDisable(){Clear();}
    }
    public sealed partial class Assistant {
        // Captions, body text, card titles, section titles and page titles
        // have fixed roles at every screen scale.
        static int TypeSize(int size){
            return size<=12?size:size<16?13:size<18?14:size<21?15:18;
        }
        // Rows are separate cards already. A light step keeps long lists readable.
        static Color RowTone(int index){return index%2==0?Panel:C(0x132337,.98f);}
        bool MallGoals {get{return page==Page.Goals&&!lineUi.FactoryMode;}}
        // The planner's own size, and the wide panel around it.
        bool Roomy {get{return MallGoals||page==Page.Calc||page==Page.Structure||page==Page.Mine;}}
        bool Broad {get{return Roomy||page==Page.Enlarge;}}
        readonly Dictionary<string,float> offsets=new Dictionary<string,float>();
        void Top(string key){offsets.Remove(key);}
        // Every page goes back from the same place.
        void BackKey(){
            var back=Round(body,20,13,78,33,C(0x203650,.5f),6);
            ActionOn(back,Back);
            Arrow(back,17,16,Mute,true);
            Center(back,trail.Count>0&&trail.Peek()==Page.Home?"首页":"返回",26,0,46,33,13,Ice);
        }
        void Header(string title,string detail=""){
            int width=Roomy?WorkWidth:Broad?BenchW:W;
            BackKey();
            Tile(body,24,56,width-48,1,LineC);
            if(page==Page.Monitor||page==Page.Locate){
                // Pages with tabs keep the title short and the tabs in one place.
                bool find=page==Page.Locate;
                Title(body,find?"查找":"工厂监测",114,8,170,42,23);
                if(find)TabStrip(body,331,8,223,49,new[]{"查找物品","我的超市"},locatingShops?1:0,SwitchLocator);
                else TabStrip(body,331,8,445,49,new[]{"工厂诊断","星球供需","施工验收","科技建议"},(int)diagnosticsUi.Tab,SwitchMonitor);
                return;
            }
            Title(body,MallGoals?"生产规划":title,114,8,MallGoals?137:412,42,23);
            if(detail!="")Right(body,detail,width-442,9,315,40,13,Mute);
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
        internal sealed class ItemGroup {
            internal readonly string Name;
            internal readonly int[] Items;
            internal ItemGroup(string name,int[] items){Name=name;Items=items;}
        }
        // Cells in named groups. The names have a column of their own on the
        // left, so they cost no rows. One group alone is an ordinary grid.
        void Grid(Transform parent,string key,int x,int y,int width,int height,List<ItemGroup> groups,int columns,int pitch,
            Action<RectTransform,int,int> draw){
            int side=groups.Count<2?0:44;
            var lines=new List<KeyValuePair<ItemGroup,int>>();
            foreach(var g in groups)for(int i=0;i<g.Items.Length;i+=columns)lines.Add(new KeyValuePair<ItemGroup,int>(g,i));
            Rows(parent,key,x,y,width,height,lines.Count,pitch,(row,k)=>{
                var g=lines[k].Key;
                int from=lines[k].Value,w=(int)row.sizeDelta.x-side;
                if(side>0){
                    if(from==0)Label(row,g.Name,0,0,side-10,pitch-4,13,Ice,TextAnchor.MiddleLeft,true);
                    Tile(row,side-9,0,2,from+columns<g.Items.Length?pitch:pitch-3,LineC);
                }
                for(int j=0;j<columns&&from+j<g.Items.Length;j++){
                    int left=j*(w+5)/columns,span=(j+1)*(w+5)/columns-left-5;
                    draw(Box(row,"Cell",side+left,0,span,pitch-2),g.Items[from+j],span);
                }
            });
        }
    }
}
