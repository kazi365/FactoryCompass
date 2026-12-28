using System;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    // One line at the top of the screen while the panel is closed: where the
    // new building site is, what it lacks, and the next step or an undo.
    public sealed partial class Assistant {
        RectTransform bar;
        Canvas barCanvas;
        float barEnd;
        // Runs when the player closes the bar or lets it time out.
        Action barLeft;
        const float BarStay=9,BarChoice=45;

        void WarnBar(string title,string note,string first=null,Action act=null,string second=null,Action other=null){
            ShowBar(title,note,first,act,second,other,true);
        }
        void ShowBar(string title,string note,string first=null,Action act=null,string second=null,Action other=null,bool warn=false){
            CloseBar();
            if(font==null)return;
            bar=Box(transform,"Factory Compass Bar",0,0,10,10);
            barCanvas=bar.gameObject.AddComponent<Canvas>();
            barCanvas.renderMode=RenderMode.ScreenSpaceOverlay;barCanvas.sortingOrder=29400;
            bar.gameObject.AddComponent<GraphicRaycaster>();
            FitBar();
            bool pair=second!=null;
            float text=Mathf.Max(BarText(title,17,true),BarText(note,14,false))+8;
            float buttons=(first==null?0:BarText(first,15,true)+40)+(pair?BarText(second,15,false)+48:0);
            float w=20+text+(buttons>0?18+buttons:0)+44,h=note==""?48:66;
            var card=Box(bar,"Card",0,0,w,h);
            card.anchorMin=card.anchorMax=card.pivot=new Vector2(.5f,1);card.anchoredPosition=new Vector2(0,-104);
            Round(card,-6,3,w+12,h+9,C(0x010712,.5f),14);
            Round(card,-1,-1,w+2,h+2,C(0x35597a,.9f),11);
            Round(card,0,0,w,h,Side,10,true);
            Round(card,0,10,4,h-20,warn?Gold:Teal,2);
            BarLabel(card,title,20,note==""?0:9,text,note==""?h:26,17,Ice,true);
            if(note!="")BarLabel(card,note,20,35,text,22,14,Mute,false);
            float x=20+text+18;
            if(pair){
                float n=BarText(second,15,false)+40;
                BarButton(card,second,x,(h-36)/2,n,Strip,Ice,other,false);x+=n+8;
            }
            if(first!=null){
                float n=BarText(first,15,true)+40;
                // Undo is a way back, not the step the player came for.
                bool main=act!=null&&act!=(Action)UndoBuild;
                BarButton(card,first,x,(h-36)/2,n,main?Teal:Strip,main?Ink:Ice,act,main);
            }
            BarButton(card,"×",w-38,(h-30)/2,30,C(0x203650,.35f),Mute,null,false,30);
            barEnd=Time.unscaledTime+(first==null?BarStay:BarChoice);
        }
        void FitBar(){
            if(barCanvas!=null)barCanvas.scaleFactor=Mathf.Clamp(Mathf.Min(Screen.width/1920f,Screen.height/1080f),.7f,2.4f);
        }
        float BarText(string s,int size,bool bold){
            if(string.IsNullOrEmpty(s))return 0;
            font.RequestCharactersInTexture(s,size,bold?FontStyle.Bold:FontStyle.Normal);
            float width=0;
            foreach(char c in s){
                CharacterInfo info;
                width+=font.GetCharacterInfo(c,out info,size,bold?FontStyle.Bold:FontStyle.Normal)?info.advance:c<128?size*.6f:size;
            }
            return width;
        }
        Text BarLabel(Transform host,string s,float x,float y,float w,float h,int size,Color c,bool bold,TextAnchor align=TextAnchor.MiddleLeft){
            var t=Box(host,"Text",x,y,w,h).gameObject.AddComponent<Text>();
            t.font=font;t.text=s;t.fontSize=size;t.color=c;t.alignment=align;t.raycastTarget=false;t.supportRichText=false;
            t.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            t.horizontalOverflow=HorizontalWrapMode.Overflow;t.verticalOverflow=VerticalWrapMode.Overflow;
            return t;
        }
        // The panel's own buttons only answer while the panel is open.
        void BarButton(Transform host,string s,float x,float y,float w,Color fill,Color ink,Action fn,bool bold,float h=36){
            var t=Round(host,x,y,w,h,fill,6,true);
            var b=t.gameObject.AddComponent<Button>();b.targetGraphic=t.GetComponent<Image>();
            var nav=b.navigation;nav.mode=Navigation.Mode.None;b.navigation=nav;
            b.onClick.AddListener(delegate{
                var left=barLeft;CloseBar();
                try{if(fn!=null)fn();else if(left!=null)left();}
                catch(Exception ex){Logger.LogWarning(ex);WarnBar("这一步没有完成",ex.Message);}
            });
            BarLabel(t,s,0,0,w,h-1,15,ink,bold,TextAnchor.MiddleCenter);
        }
        void BarTick(){
            if(bar==null)return;
            if(!World.Playing||Time.unscaledTime>barEnd){
                var left=World.Playing?barLeft:null;CloseBar();
                if(left!=null)left();
                return;
            }
            FitBar();
            bool show=!visible&&!VFInput.inFullscreenGUI;
            if(barCanvas.enabled!=show)barCanvas.enabled=show;
        }
        void CloseBar(){
            if(bar!=null)Destroy(bar.gameObject);
            bar=null;barCanvas=null;barLeft=null;
        }
    }
}
