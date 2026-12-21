using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        InputField locationQuery;
        readonly List<FactoryPlace> locationHits=new List<FactoryPlace>();
        FactoryPlace[] locationList=new FactoryPlace[0];
        int[] locatorShelves=new int[0];
        int locatorItem,locatorTab,locatorIndex,nextFactory=-1,homeFactory,stockCount;
        bool focusLocationSearch;
        WeakReference searchSession,travelSession;
        FactoryPlace travelTarget;

        static int LocalId {get{return World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.id:0;}}
        void StopTravel(){
            if(travelTarget!=null&&Here(travelSession)&&GameMain.mainPlayer.navigation!=null&&
                GameMain.mainPlayer.navigation.indicatorAstroId==travelTarget.Planet)
                GameMain.mainPlayer.navigation.indicatorAstroId=0;
            travelTarget=null;travelSession=null;
        }
        void ClearLocation(){StopTravel();pinPlanet=null;Dirty();}
        void NavigateTo(FactoryPlace site){
            if(!FactoryLocations.Current(site)){
                if(page==Page.Locate)SearchLocations(locatorItem,locatorTab);
                else OpenScan();
                Alert("目标已变化，已重新检查。");return;
            }
            if(LocalId==site.Planet){
                MarkEntity(GameMain.localPlanet.factory,site.Entity);return;
            }
            var nav=GameMain.mainPlayer.navigation;
            if(nav==null){Alert("暂时不能使用星际导航。");return;}
            ClearLocation();
            nav.indicatorAstroId=site.Planet;travelSession=SessionRef();travelTarget=site;
            Hide();
        }
        void LocationTick(){
            if(siteSession!=null&&!Here(siteSession))StopWatchingBuild();
            else if(watching!=null&&!InWatchedPaste())StopWatchingPaste();
            if(travelTarget!=null){
                var destination=travelTarget;
                if(!Here(travelSession))StopTravel();
                else if(LocalId==destination.Planet&&GameMain.localPlanet.factory!=null){
                    StopTravel();
                    if(FactoryLocations.Current(destination))
                        MarkPoint(destination.Position,World.Name(destination.Proto)+" #"+destination.Entity,destination.Entity);
                    else if(visible)Alert("目的地已变化，请重新查找。");
                }else if(GameMain.mainPlayer.navigation==null||
                    GameMain.mainPlayer.navigation.indicatorAstroId!=destination.Planet)StopTravel();
            }
            if(!visible)return;
            if(page==Page.Home&&Input.GetKeyDown(KeyCode.Slash)&&!quickFind.isFocused)OpenLocator("");
            if(page!=Page.Locate)return;
            if(!Here(searchSession)||homeFactory!=LocalId)SearchLocations(locatorItem,locatorTab);
            if(nextFactory>=0&&World.Playing&&!locationCamera.Dragging){
                // Bound work in a large galaxy. Do not rescan while dragging the globe.
                var data=GameMain.data;
                int max=data.factories==null?0:Math.Min(data.factoryCount,data.factories.Length);
                float until=Time.realtimeSinceStartup+.002f;
                int prior=locationHits.Count;
                while(nextFactory<max){
                    var f=data.factories[nextFactory++];
                    if(f!=null&&f.planet!=null&&f.planet.id!=homeFactory)FactoryLocations.Read(f,locatorItem,locationHits);
                    if(Time.realtimeSinceStartup>=until)break;
                }
                if(nextFactory>=max)nextFactory=-1;
                if(nextFactory<0||locationHits.Count>prior){
                    for(int i=prior;i<locationHits.Count;i++)NoteSource(locationHits[i]);
                    FilterLocations(true);
                }
            }
        }
        void OpenLocator(string query){
            locatorShelves=new int[0];locationQuery.text=query;
            Top("location-items");SearchLocations(0,-1);
            Go(Page.Locate);focusLocationSearch=query.Length==0;
        }
        void FindItem(int item,int tab=-1){
            OpenLocator("");focusLocationSearch=false;SearchLocations(item,tab);
        }
        void LocateShelves(int[] items){
            OpenLocator("");focusLocationSearch=false;locatorShelves=items;
            if(items.Length>0)SearchLocations(items[0],-1);
        }
        void SearchLocations(int item,int tab){
            locatorItem=item;locatorTab=tab;locatorIndex=0;locationHits.Clear();nextFactory=-1;
            homeFactory=LocalId;searchSession=SessionRef();locationCamera.Entity=0;locationCamera.Zoom=1;
            if(World.Playing&&item>0){
                if(homeFactory>0)FactoryLocations.Read(GameMain.localPlanet.factory,item,locationHits);
                foreach(var point in locationHits)NoteSource(point);
                nextFactory=0;
            }
            FilterLocations(false);
        }
        void FilterLocations(bool preserve){
            var prior=preserve&&locationList.Length>0?locationList[locatorIndex]:null;
            stockCount=locationHits.Count(p=>p.Stock);
            // Prefer a box with goods on this planet, then a local producer.
            if(locatorTab<0&&(locationHits.Count>0||nextFactory<0)){
                locatorTab=stockCount>0?0:1;
            }
            locationList=FactoryPlace.Ranked(locationHits.Where(p=>p.Stock==(locatorTab==0)),
                LocalId,World.Playing?GameMain.mainPlayer.position:Vector3.zero,locatorShelves.Length>0).ToArray();
            locatorIndex=prior==null?0:Math.Max(0,Array.IndexOf(locationList,prior));
            Dirty();
        }
        static string PlaceLabel(FactoryPlace p){
            string tag=p.Shop?"本次超市 · ":p.Placed?"本次产线 · ":"";
            if(p.Kind==PlaceKind.Producer)return tag+World.Name(p.Proto);
            string label=p.Kind==PlaceKind.Box?World.Name(p.Proto):p.Kind==PlaceKind.Tank?"储液罐":
                p.Kind==PlaceKind.Demand?"需求槽 · 慎取":p.Kind==PlaceKind.Supply?"供应塔":"塔内存储";
            return tag+label+"   "+p.Amount.ToString("N0")+" 件";
        }
        void LocationView(){
            bool shop=locatorShelves.Length>0;
            Section(shop?"定位超市":"查找物品",World.Playing?nextFactory<0?"当前存档  ·  建成设施":"正在检查其他星球…":"进入存档后可定位");
            CompactSearch(locationQuery,359,72,76,35);
            string q=locationQuery.text.Trim();
            bool listing=q.Length>0||locatorItem==0;
            int[] shortlist=shop?locatorShelves:RecentProducts().Concat(new[]{lineUi.Product}).Concat(QuickProducts).Distinct().Take(12).ToArray();
            if(listing||shop){
                int[] items=q.Length==0?shortlist:LDB.items.dataArray.Where(x=>x!=null&&x.ID>0).Select(x=>x.ID)
                    .Where(i=>World.Match(World.Name(i)+" "+World.Alias(i)+" "+i,q))
                    .OrderByDescending(i=>World.Name(i)==q||i.ToString()==q).ThenBy(i=>i).ToArray();
                int height=listing?377:128;
                Label(body,q.Length>0?"匹配物品  ·  "+items.Length:shop?"成品清单  ·  逐项找货":"最近使用与常用物品",24,115,396,27,13,Mute);
                Rows(body,"location-items",22,147,413,height,items.Length,41,(host,i)=>{
                    int item=items[i];
                    float width=host.sizeDelta.x;
                    var bar=Round(host,0,0,width,38,item==locatorItem?Selected:RowTone(i),4);
                    Icon(bar,item,7,5,28);Label(bar,World.Name(item),44,0,width-144,38,14,Ice);
                    Right(bar,"#"+item+"   ›",width-98,0,83,38,12,item==locatorItem?Teal:Mute);
                    ActionOn(bar,()=>{
                        if(!shortlist.Contains(item))locatorShelves=new int[0];
                        locationQuery.text="";SearchLocations(item,-1);
                    });
                });
                if(items.Length==0)Center(body,"未找到匹配物品",22,191,413,56,15,Mute);
            }
            if(locatorItem==0){
                var blank=Border(body,454,72,428,490,Ink,LineC,8);
                Icon(blank,GameIds.SmallStorage,188,142,52);
                Center(blank,"选择物品，查看产线与库存",8,204,412,44,19,Ice,true);
                Center(blank,"支持现有工厂和新建超市，按本星优先排列",16,252,396,34,13,Mute);
                if(mallUi.Basket.Count>0&&!mallUi.Transient)
                    ButtonAt(blank,"查超市成品",134,314,160,39,()=>LocateShelves(mallUi.Basket.Keys.OrderBy(i=>i).ToArray()),1,14);
                return;
            }
            if(!listing){
                int top=shop?285:123;
                Icon(body,locatorItem,24,top,32);
                Title(body,World.Name(locatorItem),63,top,233,33,17);
                if(!shop)ButtonAt(body,"更换物品",320,top,115,33,()=>OpenLocator(""),0,13);
                TabStrip(body,22,top+44,413,39,new[]{"去哪取货  "+stockCount,"在哪生产  "+(locationHits.Count-stockCount)},Math.Max(0,locatorTab),
                    i=>{locatorTab=i;FilterLocations(false);});
                int rows=shop?3:6;
                int offset=locatorIndex/rows*rows;
                for(int i=offset;i<Math.Min(offset+rows,locationList.Length);i++){
                    int index=i;var p=locationList[i];
                    var card=Round(body,22,top+92+(i-offset)*46,413,43,index==locatorIndex?Selected:RowTone(i),5);
                    Icon(card,p.Proto,6,7,28);Title(card,PlaceLabel(p),41,0,264,24,14);
                    Label(card,p.WorldName+"   ·   #"+p.Entity,41,21,258,21,12,Mute);
                    Right(card,p.Planet==LocalId?Vector3.Distance(p.Position,GameMain.mainPlayer.position).ToString("0")+" 米":"跨星",305,1,90,41,13,p.Planet==LocalId?Teal:Blue);
                    ActionOn(card,()=>{locatorIndex=index;Dirty();});
                }
                if(locationList.Length>rows)Pager(body,offset/rows,(locationList.Length+rows-1)/rows,116,shop?522:503,221,i=>{locatorIndex=i*rows;Dirty();});
                if(locationList.Length==0)Center(body,nextFactory>=0?"正在查找…":!World.Playing?"请先进入存档":locatorTab==0?"没有找到有货的箱、罐或物流塔":"没有找到已建成的生产设备",22,top+102,413,64,14,Mute);
            }
            var panel=Border(body,454,72,428,490,Ink,LineC,8);
            Title(panel,World.Name(locatorItem),14,8,231,36,17);
            if(planner.Recipes.ContainsKey(locatorItem))ButtonAt(panel,"规划",250,11,74,32,()=>ToProduct(locatorItem),0,13);
            ButtonAt(panel,"刷新",333,11,81,32,()=>SearchLocations(locatorItem,locatorTab),1,13);
            if(locationList.Length==0){
                Center(panel,World.Playing?"选中位置后显示星球坐标":"主菜单可规划，定位需要实际设施",12,176,404,67,16,Mute);
                Center(panel,"库存只统计实际存量，生产按设备配方查找",12,249,404,32,13,Mute);
                return;
            }
            var hit=locationList[locatorIndex];
            Center(panel,hit.WorldName+"   ·   "+PlaceLabel(hit),12,47,404,29,14,Ice,true);
            Globe(panel,428,79,269,hit,locationList,locationCamera);
            Center(panel,Coordinates(hit.Position),9,352,410,26,14,Blue);
            Center(panel,"橙色目标   ·   青色同类   ·   白色机甲   ·   拖动旋转",10,380,408,26,12,Mute);
            ButtonAt(panel,hit.Planet==LocalId?"在游戏中定位":"导航到星球，抵达后标记",20,423,388,47,()=>NavigateTo(hit),2,16);
            if(!shop&&!listing)Label(body,locatorTab==0?"存量以取货时为准，需求塔可能正在供料。":"按设备配置列出，包含待料和停机的产线。",24,542,412,30,12,Mute);
        }
    }
}
