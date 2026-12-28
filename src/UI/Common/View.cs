using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace FactoryCompass {
    // Block input across the whole canvas, but shade only the visible margins.
    public sealed class PanelShade : MaskableGraphic {
        internal RectTransform Window;
        void Strip(VertexHelper mesh,float left,float bottom,float right,float top) {
            if(left>=right||bottom>=top)return;
            int i=mesh.currentVertCount;
            mesh.AddVert(new Vector2(left,bottom),color,Vector2.zero);
            mesh.AddVert(new Vector2(left,top),color,Vector2.zero);
            mesh.AddVert(new Vector2(right,top),color,Vector2.zero);
            mesh.AddVert(new Vector2(right,bottom),color,Vector2.zero);
            mesh.AddTriangle(i,i+1,i+2);mesh.AddTriangle(i+2,i+3,i);
        }
        protected override void OnPopulateMesh(VertexHelper mesh) {
            mesh.Clear();
            if(Window==null)return;
            var r=rectTransform.rect;
            // Leave the rounded corners backed even at fractional canvas scales.
            float x=Mathf.Clamp(Window.rect.width*.5f-13,0,r.width*.5f);
            float y=Mathf.Clamp(Window.rect.height*.5f-13,0,r.height*.5f);
            float left=r.center.x-x,right=r.center.x+x,top=r.center.y+y,bottom=r.center.y-y;
            Strip(mesh,r.xMin,r.yMin,r.xMax,bottom);
            Strip(mesh,r.xMin,top,r.xMax,r.yMax);
            Strip(mesh,r.xMin,bottom,left,top);
            Strip(mesh,right,bottom,r.xMax,top);
        }
    }
    public sealed partial class Assistant {
        // The column of a page with little on it, see Slim.
        const int W=904,H=588,ToastW=720;
        static Color C(int hex,float a=1f) { return new Color(((hex>>16)&255)/255f,((hex>>8)&255)/255f,(hex&255)/255f,a); }
        static readonly Color NoEdge=C(0,0);
        // Depth comes from tone: a well, the window, a card, then a control.
        // Teal marks the current choice and the main action, amber a problem.
        static readonly Color Ink=C(0x08121e),Side=C(0x0e1b2b,.98f),Panel=C(0x15273b,.98f),Strip=C(0x203650),LineC=C(0x2b4865,.6f),
            Teal=C(0x4cd4e8),Ice=C(0xedf6ff),Mute=C(0xa2b8ce),Ghost=C(0x738ba3),Gold=C(0xf5b95e),Selected=C(0x17475d),Blue=C(0x9acbf0),
            AmberBg=C(0x3b2c17),AmberLine=C(0xb88438,.6f),CyanLine=C(0x3f8fb0,.7f),Track=C(0x0a1522,.9f);
        // Pages draw on the body. It is the frame itself, or a column in the
        // middle of it for pages with little on them.
        RectTransform root,window,frame,body,fields,toast;
        Canvas canvas;
        PanelShade shade;
        Font font;
        bool createdFont;
        int resX,resY;
        InputField worldFilter,quickFind,bookSearch,productSearch,rateField,mallSearch,goalField;
        bool focusGoal;
        Text foot;
        Action<int> flip;
        enum Page { Home, Choose, LayoutMap, Equipment, Bill, Feed, SuiteBill, Goals, EditTarget, Ports, Stages, Monitor, Enlarge, Salvage,
            Calc, Products, Library, Details, Facilities, Power, Upgrade, Locate, Structure, Site, Mine }
        enum MonitorTab { Diagnostics, Supply, Acceptance, Tech }
        enum PlanTab { Preview, Logistics }
        enum LogisticsDetail { None, Ports }
        Page page;
        readonly Stack<Page> trail=new Stack<Page>();
        void OpenTask(Page target) {
            if(target==Page.Library){Top("book-folders");SelectGroup(catalog.DefaultGroup);}
            if(target==Page.Choose) {
                mallSearch.text="";mallUi.MallGroup=4;Top("choose");
            }
            Go(target);
        }
        void Go(Page next) {
            CloseFlyout();
            bool child=AtWorkspace&&page!=next;
            if(child){RememberTarget();parentTargets[trail.Count]=Target;}
            if(page==Page.Calc&&next!=Page.Calc&&!Overlay(next))DropPreview();
            if(next==Page.Calc)Schedule();
            if(page!=next) {
                if(!child&&next!=Page.Home&&trail.Contains(next)) {
                    do { page=trail.Pop(); } while(page!=next);
                    RestoreIfLeavingWorkshop();
                } else { PushPage();page=next; }
            }
            notice="";Dirty();
        }
        void Back() {
            if(CloseFlyout())return;
            if(page==Page.Home) {
                if(quickFind.text!="")quickFind.text="";else Hide();
                return;
            }
            if(page==Page.Locate&&CloseLocationDetail()||CloseStructure())return;
            if(page==Page.Calc && lineUi.Tab==PlanTab.Logistics && lineUi.Detail!=LogisticsDetail.None) {
                lineUi.Detail=LogisticsDetail.None; Dirty(); return;
            }
            if(page==Page.Calc&&desk.Return!=null){desk.Return(false);return;}
            if(!CanGoBack()){Hide();return;}
            if(AtWorkspace)RememberTarget();
            var prior=page;if(page==Page.Calc)DropPreview();
            do page=trail.Count>0?trail.Pop():Page.Home;
            while(page==Page.Home&&Query==""&&trail.Count>0);
            if(page==Page.Home)compactPageProduct=0;
            if(prior==Page.Equipment && page==Page.Goals)ComputePlan(true);
            RestoreIfLeavingWorkshop();
            ReturnToTarget(prior);SeatJob();
            if(page==Page.Calc&&desk.Return!=null&&(!Overlay(prior)||!HasLayout))Schedule();
            notice="";Dirty();
        }
        void RestoreIfLeavingWorkshop(){
            if(mallUi.Transient && (page==Page.Calc||!IsWorkshop(page)&&!System.Linq.Enumerable.Any(trail,IsWorkshop))) RestoreBasket();
        }
        static bool IsWorkshop(Page p) {return p>=Page.Choose && p<=Page.Stages||p==Page.Facilities;}
        void StartHome() {
            RememberTarget();parentTargets.Clear();choosingShelves=false;
            compactPageProduct=0;
            if(desk.Return!=null)desk.Return(false);
            if(mallUi.Transient) RestoreBasket();
            ResetPlanTabs();page=Page.Home; trail.Clear();if(quickFind!=null)quickFind.text="";
        }
        // Tabs replace the current panel without pushing another page on the Back stack.
        void ResetPlanTabs() {
            lineUi.Tab=PlanTab.Preview;
            lineUi.Detail=LogisticsDetail.None;
        }
        void TabStrip(Transform host,float x,float y,float width,float height,string[] captions,int selected,Action<int> change) {
            float cell=width/captions.Length;
            Tile(host,x,y+height-1,width,1,LineC);
            for(int i=0;i<captions.Length;i++){
                int index=i;
                bool current=index==selected;
                var tab=Round(host,x+i*cell+1,y,cell-2,height-2,current?Color.clear:C(0x203650,.16f),6);
                Center(tab,captions[i],0,0,cell-2,height-3,14,current?Teal:Mute,current);
                if(current)Round(host,x+i*cell+cell*.2f,y+height-3,cell*.6f,3,Teal,1);
                else ActionOn(tab,()=>change(index));
            }
        }
        bool ViewingMonitor(MonitorTab tab){return page==Page.Monitor && diagnosticsUi.Tab==tab;}
        void ShowMonitor(MonitorTab tab){
            diagnosticsUi.Tab=tab;
            RankScan();
            Go(Page.Monitor);
        }
        void SwitchMonitor(int index){
            switch((MonitorTab)index){
                case MonitorTab.Diagnostics:
                    if(diagnosticsUi.Scan==null)OpenScan();
                    else {ReadScan();ShowMonitor(MonitorTab.Diagnostics);}
                    break;
                case MonitorTab.Supply: ReadWorlds();ShowMonitor(MonitorTab.Supply);break;
                case MonitorTab.Acceptance: OpenMonitor();break;
                case MonitorTab.Tech: ShowMonitor(MonitorTab.Tech);break;
            }
        }
        void MonitorCenter(){
            switch(diagnosticsUi.Tab){
                case MonitorTab.Diagnostics: ScanView();break;
                case MonitorTab.Supply: GalaxyPage();break;
                case MonitorTab.Acceptance: MonitorPage();break;
                case MonitorTab.Tech: TechPage();break;
            }
        }
        static RectTransform Box(Transform host,string name,float x,float y,float w,float h) {
            var go=new GameObject(name,typeof(RectTransform));
            var t=(RectTransform)go.transform;
            if(host!=null) t.SetParent(host,false);
            t.anchorMin=t.anchorMax=t.pivot=new Vector2(0,1);
            t.sizeDelta=new Vector2(w,h); t.anchoredPosition=new Vector2(x,-y); return t;
        }
        static Image Fill(RectTransform t,Color c,bool hit=false) {
            var i=t.gameObject.AddComponent<Image>(); i.color=c; i.raycastTarget=hit; return i;
        }
        static RectTransform Tile(Transform host,float x,float y,float w,float h,Color c) {
            var t=Box(host,"Surface",x,y,w,h); Fill(t,c); return t;
        }
        Text Label(Transform host,string s,float x,float y,float w,float h,int size,Color c,
            TextAnchor align=TextAnchor.MiddleLeft,bool bold=false,bool wrap=false) {
            var t=Box(host,"Text",x,y,w,h).gameObject.AddComponent<Text>();
            size=TypeSize(size);
            if(page==Page.Calc&&size>=12&&canvas.scaleFactor>=.97f)size--;
            t.font=font; t.text=s??""; t.fontSize=size; t.color=c; t.alignment=align; t.raycastTarget=false;
            t.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal; t.supportRichText=false;
            t.horizontalOverflow=HorizontalWrapMode.Wrap; t.verticalOverflow=VerticalWrapMode.Truncate;
            t.resizeTextForBestFit=!wrap; t.resizeTextMinSize=Math.Min(size,11); t.resizeTextMaxSize=size;
            t.lineSpacing=1.02f;
            return t;
        }
        void Center(Transform host,string s,float x,float y,float w,float h,int size,Color c,bool bold=false) {
            Label(host,s,x,y,w,h,size,c,TextAnchor.MiddleCenter,bold);
        }
        void Right(Transform host,string s,float x,float y,float w,float h,int size,Color c,bool bold=false) {
            Label(host,s,x,y,w,h,size,c,TextAnchor.MiddleRight,bold);
        }
        Button ActionOn(RectTransform t,Action fn) {
            var img=t.GetComponent<Image>(); img.raycastTarget=true;
            var b=t.gameObject.AddComponent<Button>(); b.targetGraphic=img;
            var nav=b.navigation; nav.mode=Navigation.Mode.None; b.navigation=nav;
            var palette=b.colors; palette.highlightedColor=new Color(1.38f,1.39f,1.42f);
            palette.pressedColor=new Color(.76f,.79f,.84f); palette.fadeDuration=.07f; b.colors=palette;
            b.onClick.AddListener(delegate {
                try { if(visible && fn!=null) fn(); }
                catch(Exception e) { Alert("这一步没有完成  "+e.Message); Logger.LogWarning(e); }
            });
            return b;
        }
        RectTransform ButtonAt(Transform host,string s,float x,float y,float w,float h,Action fn,int kind=0,int size=15) {
            // 0 action, 1 current choice or leading action, 2 the one main
            // action of a page, 3 plain, 4 unavailable, 5 minor, 6 amber.
            Color bg=kind==1 ? Selected : kind==2 ? Teal : kind==3 ? C(0x203650,.45f) : kind==4 ? C(0x1a2c41,.45f) :
                kind==5 ? C(0x203650,.5f) : kind==6 ? AmberBg : Strip;
            var t=Round(host,x,y,w,h,bg,h<26?4:6);
            if(fn!=null) ActionOn(t,fn);
            Center(t,s,4,0,w-8,h-1,size,kind==2 ? Ink : kind==1 ? Teal : kind==6 ? Gold : kind==4 ? Ghost : kind==5 ? Blue : kind==3 ? Mute : Ice,kind==1||kind==2||kind==6);
            return t;
        }
        void Icon(Transform host,int id,float x,float y,float size) {
            float fit=Math.Min(size,page==Page.Calc?(size>=38?24:20):size>55?32:26);
            MapIcon(host,id,x+(size-fit)/2,y+(size-fit)/2,fit);
        }
        void MapIcon(Transform host,int id,float x,float y,float size) {
            var item=id>0 ? LDB.items.Select(id) : null;
            if(item==null || item.iconSprite==null) { Center(host,"·",x,y,size,size,21,Mute); return; }
            var img=Box(host,"Item",x,y,size,size).gameObject.AddComponent<Image>();
            img.sprite=item.iconSprite; img.preserveAspect=true; img.raycastTarget=false;
        }
        InputField InputBox(float x,float y,float w,float h,string prompt,string initial,int length,Action<string> changed,Transform host=null) {
            var t=Border(host??fields,x-1,y-1,w+2,h+2,Ink,C(0x3a5873),7);
            var im=t.GetComponent<Image>(); im.raycastTarget=true;

            var a=Label(t,"",10,0,w-20,h,14,Ice);
            var hint=Label(t,prompt,10,0,w-20,h,13,Ghost);
            a.resizeTextForBestFit=false; a.horizontalOverflow=HorizontalWrapMode.Overflow;
            var f=t.gameObject.AddComponent<InputField>();
            var palette=f.colors;palette.selectedColor=palette.highlightedColor=new Color(1.75f,1.9f,1.95f);f.colors=palette;f.targetGraphic=im; f.textComponent=a; f.placeholder=hint; f.text=initial; f.characterLimit=length;
            f.customCaretColor=true; f.caretColor=Teal; f.selectionColor=C(0x4ea9b0,.48f);
            f.lineType=InputField.LineType.SingleLine;
            var nav=f.navigation; nav.mode=Navigation.Mode.None; f.navigation=nav;
            f.onValueChanged.AddListener(delegate(string v) { changed(v); });
            return f;
        }
        // Lists filter while typing, so a search box needs no button beside it.
        InputField SearchBox(float x,float y,float w,float h,string prompt,Action<string> changed,Transform host=null) {
            var f=InputBox(x,y,w,h,prompt,"",60,changed,host);
            var frame=(RectTransform)f.transform;
            Round(frame,12,h/2-7,12,12,Mute,5);Round(frame,13.5f,h/2-5.5f,9,9,Ink,4);
            Stroke(frame,25,h/2+6,6,1.7f,-45,Mute);
            foreach(var line in new[]{f.textComponent,(Text)f.placeholder}){
                line.rectTransform.anchoredPosition=new Vector2(36,0);
                line.rectTransform.sizeDelta=new Vector2(w-42-h,h);
            }
            var clear=ButtonAt(frame,"×",w-h+3,4,h-8,h-8,delegate{
                f.text="";f.Select();f.ActivateInputField();
            },5,18);
            clear.gameObject.SetActive(false);
            f.onValueChanged.AddListener(delegate(string v) { clear.gameObject.SetActive(v!=""); });
            return f;
        }
        void Pager(Transform host,int index,int count,float x,float y,float width,Action<int> change) {
            if(count<=1)return;
            flip=delegate(int direction) {int next=index+direction;if(next>=0 && next<count)change(next);};
            ButtonAt(host,"‹",x,y,42,36,index==0?(Action)null:delegate{change(index-1);},index==0?4:0,24);
            Center(host,(index+1)+"  /  "+count,x+42,y,width-84,36,15,Mute);
            ButtonAt(host,"›",x+width-42,y,42,36,index+1==count?(Action)null:delegate{change(index+1);},index+1==count?4:0,24);
        }
        void Options(Transform host,float x,float y,float width,float height,string[] names,int current,Action<int> set,int size=16) {
            // One track with a filled segment reads as a choice. Separate
            // buttons side by side read as separate actions.
            Round(host,x,y,width,height,Track,6);
            float step=(width-4)/names.Length;
            for(int i=0;i<names.Length;i++) {
                int k=i;bool on=current==k;
                var cell=Round(host,x+2+step*k+1,y+2,step-2,height-4,on?Selected:C(0x203650,.3f),5);
                ActionOn(cell,delegate{set(k);});
                Center(cell,names[k],3,0,step-8,height-5,size,on?Teal:Mute,on);
            }
        }
        void Build() {
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},18);
            createdFont=font!=null;
            if(font==null) font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            root=Box(transform,"Factory Compass",0,0,W,H); root.gameObject.SetActive(false);
            canvas=root.gameObject.AddComponent<Canvas>(); canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=29500;
            root.gameObject.AddComponent<GraphicRaycaster>();
            var mask=Box(root,"Backdrop",0,0,0,0);
            mask.anchorMin=Vector2.zero; mask.anchorMax=Vector2.one; mask.offsetMin=mask.offsetMax=Vector2.zero;
            shade=mask.gameObject.AddComponent<PanelShade>();
            shade.color=C(0x020a19,.65f);shade.raycastTarget=true;
            window=Box(root,"Industrial Assistant",0,0,W,H);
            shade.Window=window;
            window.anchorMin=window.anchorMax=window.pivot=new Vector2(.5f,.5f);
            fields=Box(window,"Fields",0,NavH,W,H);
            worldFilter=SearchBox(24,72,412,36,"搜物品或星球",delegate(string text){Top("worlds");Dirty();});
            quickFind=SearchBox(24,8,236,30,"搜产品、建筑或蓝图",delegate(string text){SearchAll();},window);
            locationQuery=SearchBox(24,72,412,36,"搜物品名称、简称或编号",delegate(string value){Top("location-items");Dirty();});
            bookSearch=SearchBox(196,72,452,36,"搜全部蓝图，例如「黄糖」或「大塔」",delegate(string t){Top("books");pick=null;Dirty();});
            productSearch=SearchBox(24,72,340,36,"搜产品名称、简称或编号",delegate(string t){Top("products");Dirty();});
            mallSearch=SearchBox(24,72,340,36,"搜建筑名称、简称或编号",delegate(string t){Top("choose");Dirty();});
            plantTarget=InputBox(110,126,166,36,"200 或算式","200",60,t=>ResetPower());
            plantLatitude=InputBox(110,266,84,34,"纬度","0",10,t=>ResetPower());
            goalField=InputBox(236,240,432,60,"输入数量或算式","",28,delegate(string t){});
            goalField.onEndEdit.AddListener(delegate(string t){
                if(page==Page.EditTarget&&(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)))ApplyTarget();
            });
            rateField=InputBox(36,170,151,39,"如 60 × 3","90",60,delegate(string t){if(bindingTarget)return;ResetLists();if(page==Page.Calc)Schedule(true);else Dirty();});
            rateField.textComponent.fontSize=14;rateField.textComponent.fontStyle=FontStyle.Bold;
            toast=Border(window,0,NavH+4,ToastW,46,C(0x122b40),C(0x597185));
            foot=Label(toast,"",16,0,ToastW-32,44,16,Gold,TextAnchor.MiddleCenter);
            Resize();
        }
        void Resize() {
            resX=Screen.width;resY=Screen.height;
            float fit=Mathf.Min(resX/(WorkWidth+36f),resY/(CalcH+NavH+30f));
            if(window!=null&&window.sizeDelta.x!=WorkWidth)Dirty();
            float target=Mathf.Max(1,Mathf.Min(resX/1410f,resY/910f));
            canvas.scaleFactor=Mathf.Clamp(Mathf.Min(fit,target),.40f,2.7f);
        }
        void Footer() {
            if(foot==null)return;
            foot.text=notice;toast.parent.gameObject.SetActive(notice!="");
            if(notice=="")return;
            // As wide as its text, so that it hides as little as possible.
            float w=Mathf.Clamp(Mathf.Ceil(foot.preferredWidth)+44,180,ToastW);
            var edge=(RectTransform)toast.parent;
            edge.sizeDelta=new Vector2(w,edge.sizeDelta.y);
            edge.anchoredPosition=new Vector2((window.sizeDelta.x-w)*.5f,-NavH-4);
            toast.sizeDelta=new Vector2(w-2,toast.sizeDelta.y);
            foot.rectTransform.sizeDelta=new Vector2(w-34,foot.rectTransform.sizeDelta.y);
        }
        // A slip on a button that throws work away should cost nothing.
        string armed="";
        float armedUntil;
        void ButtonTwice(Transform host,string text,float x,float y,float w,float h,Action act){
            bool on=armed==text;
            ButtonAt(host,on?"再点一次":text,x,y,w,h,delegate{
                if(armed==text){armed="";act();return;}
                armed=text;armedUntil=Time.unscaledTime+4;Dirty();
            },on?1:0,13);
        }
        void Field(InputField f,bool on) {
            var frame=f.transform.parent;
            if(frame.gameObject.activeSelf!=on)frame.gameObject.SetActive(on);
            if(on)frame.SetAsLastSibling();
        }
        Page drawnPage;
        // Fresh background results wait until the open menu is closed.
        // Rebuilding the page under it would take the choice away.
        bool MenuHolds {get{return flyout&&!flyoutStays&&page==drawnPage;}}
        void Redraw() {
            bool keep=flyout&&flyoutStays&&page==drawnPage;
            if(!keep)CloseFlyout();
            ClearHint();drawnPage=page;
            dirty=false;flip=null;
            if(frame!=null) { frame.gameObject.SetActive(false);Destroy(frame.gameObject); }
            int w=WorkWidth,h=CalcH;
            if(window.sizeDelta.x!=w||window.sizeDelta.y!=h+NavH) {
                window.sizeDelta=new Vector2(w,h+NavH);
                shade.SetVerticesDirty();
            }
            Resize();
            NoteArea();
            frame=body=Box(window,"Panel",0,NavH,w,h);
            Round(body,-8,4-NavH,w+16,h+NavH+12,C(0x010712,.5f),16).GetComponent<Image>().fillCenter=false;
            Round(body,-1,-1-NavH,w+2,h+NavH+2,C(0x35597a,.9f),13).GetComponent<Image>().fillCenter=false;
            Round(body,0,-NavH,w,h+NavH,C(0x0f1c2c),12,true);
            NavBar(w);
            float column=Slim?(w-W)/2:0;
            if(Slim)body=Box(frame,"Column",column,0,W,h);
            if(page==Page.Home) SearchResults();
            else if(page==Page.Enlarge)LargeView();
            else if(page==Page.Structure)StructurePage();
            else if(page==Page.Site)SiteView();
            else if(page==Page.Mine)MineView();
            else if(page==Page.Salvage)SalvageView();
            else if(page==Page.Monitor)MonitorCenter();
            else if(page==Page.Locate)LocationView();
            else if(page==Page.Ports)PortsPage();
            else if(page==Page.Facilities){
                Section("功耗与配船");
                FacilityPanel(Border(body,24,72,856,492,Panel,NoEdge,8),490,sheets,null);
            }
            else if(IsWorkshop(page)) Mall();
            else if(page==Page.Power) PowerPanel();
            else if(page==Page.Upgrade) UpgradePanel();
            else if(page>=Page.Library) Book();
            else Calculator();
            fields.anchoredPosition=new Vector2(column,-NavH);fields.SetAsLastSibling();
            ((RectTransform)quickFind.transform.parent).anchoredPosition=new Vector2(w-509,-7);
            Field(worldFilter,ViewingMonitor(MonitorTab.Supply));
            Field(quickFind,true);
            Field(locationQuery,page==Page.Locate&&!locatingShops);
            if(page==Page.Locate&&!locatingShops&&focusLocationSearch){
                focusLocationSearch=false;locationQuery.Select();locationQuery.ActivateInputField();
            }
            Field(mallSearch,page==Page.Choose);
            Field(bookSearch,page==Page.Library);
            Field(productSearch,page==Page.Products);
            Field(plantTarget,page==Page.Power);
            Field(plantLatitude,page==Page.Power&&plantKind==3);
            ((RectTransform)rateField.transform.parent).anchoredPosition=new Vector2(35,desk.Return!=null?-169:-256);
            Field(rateField,page==Page.Calc&&(desk.Return!=null||Target!=null));
            Field(goalField,page==Page.EditTarget);
            if(page==Page.EditTarget&&focusGoal){focusGoal=false;goalField.Select();goalField.ActivateInputField();}
            if(keep)flyout.SetAsLastSibling();
            toast.parent.SetAsLastSibling();
            RateEdge();Footer();
        }
    }
}
