using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    // The tabs along the top, and which page each of them opens. Pages under a
    // tab still go back one by one, the tabs themselves never do.
    public sealed partial class Assistant {
        enum Area { Line, Shop, Power, Watch, Books, Mine }
        static readonly string[] AreaNames={"规划产线","建筑超市","发电与黑雾","监测与查找","蓝图库","矿区规划"};
        const int NavH=46;
        Area area;
        // Which of its pages an area showed last.
        bool shopsListed,salvaging,searchingGoods;
        int lastLine,lastShelf;
        // Where the panel was put away.
        string hiddenAt;
        WeakReference hiddenSession;

        string Query {get{return quickFind==null?"":quickFind.text.Trim();}}
        // Page.Home holds the results of the search on top. Without a search it
        // stands for the first page of the area, which opens before it is drawn.
        bool Searching {get{return page==Page.Home&&Query!="";}}
        void PushPage(){if(page!=Page.Home||Query!="")trail.Push(page);}
        bool RootPage(){
            switch(page){
                case Page.Calc:return desk.Return==null;
                case Page.Goals:return MallGoals&&!mallUi.Transient;
                case Page.Power:case Page.Salvage:case Page.Monitor:case Page.Locate:case Page.Library:case Page.Mine:return true;
            }
            return false;
        }
        bool CanGoBack(){return trail.Count>0||!RootPage()&&page!=Page.Home;}
        void NoteArea(){
            switch(page){
                case Page.Calc:if(desk.Return==null)area=Area.Line;break;
                case Page.Goals:if(MallGoals&&!mallUi.Transient){area=Area.Shop;shopsListed=false;}break;
                case Page.Choose:area=Area.Shop;break;
                case Page.Power:area=Area.Power;salvaging=false;break;
                case Page.Salvage:area=Area.Power;salvaging=true;break;
                case Page.Monitor:area=Area.Watch;searchingGoods=false;break;
                case Page.Locate:
                    if(locatingShops){area=Area.Shop;shopsListed=true;}else{area=Area.Watch;searchingGoods=true;}
                    break;
                case Page.Library:case Page.Details:case Page.Upgrade:area=Area.Books;break;
                case Page.Mine:area=Area.Mine;break;
            }
        }
        void OpenArea(Area next){
            if(area==next&&RootPage()&&trail.Count==0&&page!=Page.Home)return;
            bool planning=page==Page.Calc;
            StartHome();if(planning)DropPreview();
            area=next;OpenRoot();
        }
        void OpenRoot(){
            switch(area){
                case Area.Line:OpenLines();break;
                case Area.Shop:if(shopsListed)LocateShelves(new int[0]);else OpenShop();break;
                case Area.Power:if(salvaging)Go(Page.Salvage);else OpenPower(200);break;
                case Area.Watch:if(searchingGoods)OpenLocator("");else SwitchMonitor((int)diagnosticsUi.Tab);break;
                case Area.Books:OpenTask(Page.Library);break;
                case Area.Mine:OpenMine();break;
            }
            trail.Clear();parentTargets.Clear();
        }
        // Another page of the same area takes the place of this one.
        void Swap(Action open){
            CloseFlyout();
            if(AtWorkspace)RememberTarget();
            if(page==Page.Calc)DropPreview();
            if(Query!="")quickFind.text="";
            page=Page.Home;open();
        }
        // Typing leads to the results from any page, clearing the box back to it.
        void SearchAll(){
            Top("home-products");Top("home-books");
            if(Query!=""){if(page!=Page.Home)Go(Page.Home);else Dirty();}
            else if(page==Page.Home)LeaveSearch();
        }
        void LeaveSearch(){
            if(trail.Count>0){
                page=trail.Pop();
                RestoreIfLeavingWorkshop();ReturnToTarget(Page.Home);SeatJob();
                if(page==Page.Calc&&desk.Return!=null&&!HasLayout)Schedule();
                if(page==Page.Site&&board==null)StartHome();
            }
            Dirty();
        }
        // The build pages show the sheet of the job. Another product may have
        // been looked at in between.
        void SeatJob(){
            bool under=(page==Page.Ports||page==Page.SuiteBill)&&trail.Count>0&&trail.Peek()==Page.Stages;
            if(page!=Page.Stages&&!under)return;
            if(!hasJob){StartHome();return;}
            if(sheets!=job.Pages){sheets=job.Pages;stagePage=job.Page;}
        }
        // The hotkey brings back the page that was put away, unless the save or
        // the planet is another one by now.
        void OpenPanel(){
            bool same=hiddenAt==Location()&&Here(hiddenSession);
            if(!ScanKept()||!ViewingMonitor(MonitorTab.Diagnostics)){
                if(!same||page==Page.Site)StartHome();
                SeatJob();
                if(page==Page.Home){if(Query=="")OpenRoot();}
                else if(page==Page.Monitor)SwitchMonitor((int)diagnosticsUi.Tab);
                else if(page==Page.Calc&&(Target!=null||desk.Return!=null)&&!HasLayout)Schedule();
                else if(MallGoals&&AtWorkspace&&Target!=null&&shopSearch==null&&(shopResult==null||shopResult.Layout!=sheets))ComputePlan();
            }
            Show();
            if(SiteWaits)ContinueSite();
        }

        void NavBar(float w){
            const float y=-NavH;
            for(int i=0;i<3;i++)Round(frame,20+i*7,y+24-i*4,4,9+i*4,i==0?Blue:Teal,2);
            for(int i=0;i<AreaNames.Length;i++){
                var next=(Area)i;bool on=next==area&&page!=Page.Home;
                var tab=Box(frame,"Area",50+98*i,y+4,96,NavH-5);
                Fill(tab,Color.clear);ActionOn(tab,()=>OpenArea(next));
                Center(tab,AreaNames[i],0,0,96,NavH-6,15,on?Teal:Mute,on);
                if(on)Round(tab,14,NavH-9,68,3,Teal,1);
            }
            Tile(frame,1,-1,w-2,1,LineC);
            ButtonAt(frame,"关闭   "+toggle.Value,w-98,y+8,84,30,Hide,5,13);
            RenderUpdateBadge(w-264,y+8,158);
            float x=w-508-8;
            if(hasJob){
                x-=128;
                string left=job.Pages.IntegratedMall?"超市":(job.Copies>1?job.Done.Count+" / "+job.Total:(job.Page+1)+" / "+job.Pages.Layouts.Pages.Count);
                HintOn(ButtonAt(frame,"继续建造  "+left,x,y+8,122,30,ResumeJob,1,13),"回到正在建造的图纸");
            }
            if(pinPlanet!=null||travelTarget!=null)ButtonAt(frame,"清除地图标记",x-108,y+8,102,30,ClearLocation,0,12);
        }
        // Pages of one area, side by side. The names stand where other pages
        // have their title.
        bool SubTabs(){
            string[] names;int now;Action<int> go;
            if(page==Page.Monitor||page==Page.Locate&&!locatingShops){
                names=new[]{"工厂诊断","星球供需","施工验收","科技建议","查找物品"};
                now=page==Page.Locate?4:(int)diagnosticsUi.Tab;
                go=k=>Swap(()=>{if(k==4)OpenLocator("");else SwitchMonitor(k);});
            }else if(page==Page.Locate||MallGoals&&!mallUi.Transient){
                names=new[]{"规划超市","我的超市"};
                now=page==Page.Locate?1:0;
                go=k=>Swap(()=>{if(k==0)OpenShop();else LocateShelves(mallUi.Basket.Keys.OrderBy(i=>i).ToArray());});
            }else if(page==Page.Power||page==Page.Salvage){
                names=new[]{"发电阵列","黑雾回收"};
                now=page==Page.Salvage?1:0;
                go=k=>Swap(()=>{if(k==0)OpenPower(200);else Go(Page.Salvage);});
            }else return false;
            TabStrip(frame,CanGoBack()?108:20,8,104*names.Length,49,names,now,go);
            return true;
        }
    }
}
