using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        InputField locationQuery;
        Dictionary<long,OutputHistory> counters=new Dictionary<long,OutputHistory>();
        LocationGroup[][] groups={new LocationGroup[0],new LocationGroup[0]};
        int locatorItem,locatorTab,locatorIndex,memberIndex,homeFactory;
        bool focusLocationSearch,expanded,pickedLocation;
        WeakReference searchSession,travelSession;
        FactoryPlace travelTarget;
        IEnumerator<int> locating;
        long lastSearch;

        static int LocalId {get{return World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.id:0;}}
        void StopTravel(){
            if(travelTarget!=null&&Here(travelSession)&&GameMain.mainPlayer.navigation!=null&&
                GameMain.mainPlayer.navigation.indicatorAstroId==travelTarget.Planet)
                GameMain.mainPlayer.navigation.indicatorAstroId=0;
            travelTarget=null;travelSession=null;
        }
        void ClearLocation(){StopTravel();pinPlanet=null;CloseMarker();Dirty();}
        void MarkLocation(FactoryPlace site){
            if(site.Kind==PlaceKind.Center)MarkPoint(site.Position,site.Caption);
            else MarkPoint(site.Position,World.Name(site.Proto)+" #"+site.Entity,site.Entity);
        }
        void NavigateTo(FactoryPlace site){
            if(!World.Playing||page==Page.Locate&&!Here(searchSession)||!FactoryLocations.Current(site)){
                if(page!=Page.Locate)OpenScan();
                else if(locatingShops){shopVersion=-1;stockDue=0;}
                else SearchLocations(locatorItem,locatorTab);
                Alert("目标已变化，正在重新检查。");return;
            }
            if(LocalId==site.Planet){MarkLocation(site);HideForMarker();return;}
            var nav=GameMain.mainPlayer.navigation;
            if(nav==null){Alert("暂时不能使用星际导航。");return;}
            ClearLocation();
            nav.indicatorAstroId=site.Planet;travelSession=SessionRef();travelTarget=site;
            Hide();
        }
        void LocationTick(){
            long deadline=ScanBudget.Deadline();
            SiteTick(deadline);
            SupplyTick(deadline);
            MarkerTick();
            if(travelTarget!=null){
                var destination=travelTarget;
                if(!Here(travelSession))StopTravel();
                else if(LocalId==destination.Planet&&GameMain.localPlanet.factory!=null){
                    StopTravel();
                    if(FactoryLocations.Current(destination))MarkLocation(destination);
                    else if(visible)Alert("目的地已变化，请重新查找。");
                }else if(GameMain.mainPlayer.navigation==null||
                    GameMain.mainPlayer.navigation.indicatorAstroId!=destination.Planet)StopTravel();
            }
            DiagnosticTick(deadline);
            if(!visible||page!=Page.Locate){
                if(locating!=null){locating.Dispose();locating=null;lastSearch=-120;}
                if(shopRead!=null){shopRead.Dispose();shopRead=null;}
                if(locationCamera.Planet!=0)locationCamera.Reset();
                if(searchSession!=null&&!Here(searchSession)){
                    searchSession=null;counters.Clear();shopList=new ShopSite[0];shopCard=buildingCard=null;
                    groups[0]=groups[1]=new LocationGroup[0];
                }
                if(visible&&page==Page.Home&&Input.GetKeyDown(KeyCode.Slash)&&!quickFind.isFocused)OpenLocator("");
                return;
            }
            if(!Here(searchSession)||homeFactory!=LocalId){
                if(locatingShops)LocateShelves(locatorShelves);else SearchLocations(locatorItem,locatorTab);
            }
            if(!World.Playing||locationCamera.Dragging||validatingSites!=null)return;
            if(locatingShops)ShopLocationTick(deadline);
            else if(locatorItem>0){
                if(locating==null&&(GameMain.gameTick<lastSearch||GameMain.gameTick-lastSearch>=120))
                    locating=CollectLocations(locatorItem).GetEnumerator();
                ScanBudget.Step(ref locating,deadline);
            }
            if(locationCamera.Tick(deadline))Dirty();
        }
        void OpenLocator(string query){
            locatingShops=false;locatorShelves=new int[0];locationQuery.text=query;
            if(shopRead!=null){shopRead.Dispose();shopRead=null;}
            Top("location-items");SearchLocations(0,-1);
            Go(Page.Locate);focusLocationSearch=query.Length==0;
        }
        void SwitchLocator(int index){
            if((index==1)==locatingShops)return;
            if(index==1)LocateShelves(mallUi.Basket.Keys.ToArray());
            else OpenLocator("");
        }
        void FindItem(int item,int tab=-1){
            OpenLocator("");focusLocationSearch=false;SearchLocations(item,tab);
        }
        bool CloseLocationDetail(){
            if(locatingShops&&selectedShelf!=0){SelectShelf(0);return true;}
            if(!expanded)return false;
            expanded=false;Dirty();return true;
        }
        void SearchLocations(int item,int tab){
            if(locating!=null){locating.Dispose();locating=null;}
            if(locatorItem!=item||!Here(searchSession))counters.Clear();
            locatorItem=item;locatorTab=tab;locatorIndex=memberIndex=0;expanded=pickedLocation=false;
            groups[0]=groups[1]=new LocationGroup[0];
            homeFactory=LocalId;searchSession=SessionRef();locationCamera.Reset();locationCamera.Zoom=1;
            if(World.Playing&&item>0)locating=CollectLocations(item).GetEnumerator();
            Dirty();
        }
        LocationGroup SelectedLocation(){
            return locatorTab<0||locatorIndex>=groups[locatorTab].Length?null:groups[locatorTab][locatorIndex];
        }
        IEnumerable<int> CollectLocations(int item){
            var data=GameMain.data;
            var hits=new List<FactoryPlace>();
            int max=data.factories==null?0:Math.Min(data.factoryCount,data.factories.Length);
            for(int i=0;i<max;i++){
                yield return 0;
                foreach(var step in FactoryLocations.Scan(data.factories[i],item,hits))yield return step;
            }
            var next=new Dictionary<long,OutputHistory>();
            for(int i=0;i<hits.Count;i++){
                if((i&31)==0)yield return 0;
                var p=hits[i];NoteSource(p);
                if(!p.Counter)continue;
                long key=SiteKey(p.Planet,p.Entity);
                OutputHistory history;
                if(!counters.TryGetValue(key,out history))history=new OutputHistory();
                history.Sample(p);next[key]=history;
            }
            var result=new List<LocationGroup>();
            foreach(var step in LocationGroups.Build(hits,result))yield return step;
            var player=GameMain.mainPlayer.position;
            var stock=LocationGroup.Ordered(result,LocalId,player,true).ToArray();
            yield return 0;
            var lines=LocationGroup.Ordered(result,LocalId,player,false).ToArray();
            var prior=SelectedLocation();
            var selected=prior==null||!pickedLocation?null:expanded?prior.Units[memberIndex]:prior.Head;
            groups[0]=stock;groups[1]=lines;
            if(locatorTab<0)locatorTab=stock.Length>0?0:1;
            locatorIndex=memberIndex=0;expanded=expanded&&selected!=null;
            if(selected!=null){
                int found=Array.FindIndex(groups[locatorTab],g=>g.Units.Any(selected.Matches));
                if(found<0)expanded=pickedLocation=false;
                else{
                    locatorIndex=found;
                    memberIndex=SelectedLocation().Units.FindIndex(selected.Matches);
                }
            }
            counters=next;lastSearch=GameMain.gameTick;Dirty();
        }
        static string PlaceLabel(FactoryPlace p){
            string tag=p.Shop?"超市 · ":p.Placed?"本次产线 · ":"";
            if(p.Kind==PlaceKind.Producer)return tag+World.Name(p.Proto);
            string label=p.Kind==PlaceKind.Box?World.Name(p.Proto):p.Kind==PlaceKind.Tank?"储液罐":
                p.Kind==PlaceKind.Demand?"需求槽 · 慎取":p.Kind==PlaceKind.Supply?"供应塔":"塔内存储";
            return tag+label+"   "+p.Amount.ToString("N0")+" 件";
        }
        static string DistanceLabel(FactoryPlace p){
            if(p.Planet==LocalId)return Vector3.Distance(p.Position,GameMain.mainPlayer.position).ToString("0")+" 米";
            var galaxy=GameMain.data.galaxy;
            var planet=galaxy==null?null:galaxy.PlanetById(p.Planet);
            if(planet==null)return "跨星";
            double distance=(planet.uPosition-GameMain.mainPlayer.uPosition).magnitude;
            return distance<GalaxyData.LY?(distance/GalaxyData.AU).ToString("0.00")+" AU":
                (distance/GalaxyData.LY).ToString("0.00")+" 光年";
        }
        static string ActualRate(bool measured,double seconds,double rate){
            if(!measured)return "无周期计数";
            return seconds>=60?"近 1 分钟 "+rate.ToString("N1")+" 件":"采样 "+(int)seconds+" / 60 秒";
        }
        static string GroupTitle(LocationGroup g){
            if(!g.Head.Stock)return g.Units.Count+" 台 · 运行 "+g.Running+"   "+ActualRate(g.Measured,g.Seconds,g.Rate);
            if(g.Head.Kind==PlaceKind.Box||g.Head.Kind==PlaceKind.Tank)
                return g.Units.Count+(g.Head.Kind==PlaceKind.Box?" 个箱子":" 个储液罐")+"  ·  "+g.Amount.ToString("N0")+" 件";
            return PlaceLabel(g.Head);
        }
        void PickLocation(int index){
            pickedLocation=true;
            if(expanded)memberIndex=index;else locatorIndex=index;
            Dirty();
        }
        void LocationRows(){
            Icon(body,locatorItem,24,121,32);
            Title(body,World.Name(locatorItem),63,121,219,33,17);
            ButtonAt(body,expanded?"收起明细":"更换物品",315,121,120,33,()=>{
                if(expanded)CloseLocationDetail();else OpenLocator("");
            },0,13);
            TabStrip(body,22,164,413,39,new[]{"去哪取货  "+groups[0].Length,"在哪生产  "+groups[1].Length},Math.Max(0,locatorTab),
                i=>{locatorTab=i;locatorIndex=memberIndex=0;expanded=pickedLocation=false;Dirty();});
            var list=groups[Math.Max(0,locatorTab)];var group=SelectedLocation();
            if(group==null){
                Center(body,locating!=null?"正在查找…":!World.Playing?"请先进入存档":locatorTab==0?
                    "没有找到有货的箱、罐或物流塔":"没有找到已建成的生产设备",22,278,413,64,14,Mute);
                return;
            }
            int current=expanded?memberIndex:locatorIndex,count=expanded?group.Units.Count:list.Length;
            const int rows=5;
            int offset=current/rows*rows;
            for(int i=offset;i<Math.Min(offset+rows,count);i++){
                int index=i;var g=expanded?group:list[i];var p=expanded?g.Units[i]:g.Head;
                var bar=Round(body,22,212+(i-offset)*57,413,54,index==current?Selected:RowTone(i),5);
                var row=Box(bar,"Location",0,0,332,54);
                Fill(row,Color.clear);
                Icon(row,p.Proto,6,11,30);
                string title=expanded?PlaceLabel(p):GroupTitle(g);
                Title(row,title,44,1,286,26,14);
                string detail=expanded?"#"+p.Entity+(p.Stock?"":(p.Running?" 运行  ":" 停机  ")+ActualRate(p.Counter,p.Seconds,p.Rate)):
                    DistanceLabel(g.Center);
                Label(row,p.WorldName+" · "+detail,44,26,286,24,12,p.Kind==PlaceKind.Demand?Gold:Mute);
                ActionOn(row,()=>PickLocation(index));
                if(!expanded&&g.Units.Count>1)ButtonAt(bar,"展开",337,10,67,34,()=>{
                    PickLocation(index);memberIndex=0;expanded=true;
                },0,13);
                else ButtonAt(bar,"定位",337,10,67,34,()=>NavigateTo(p),0,13);
            }
            Pager(body,offset/rows,(count+rows-1)/rows,116,503,221,i=>PickLocation(i*rows));
            Label(body,locatorTab==0?"按箱群、罐群和单塔汇总。需求槽排在最后，请慎取。":"相邻 50 米内按配方合并，停留 1 分钟可看实产。",24,542,412,30,12,Mute);
        }
        void LocationView(){
            if(locatingShops){ShopLocationView();return;}
            Section("查找物品",!World.Playing?"进入存档后可定位":locating==null?"":"正在查找…");
            CompactSearch(locationQuery,359,72,76,35);
            string q=locationQuery.text.Trim();
            bool listing=q.Length>0||locatorItem==0;
            if(listing){
                int[] shortlist=RecentProducts().Concat(new[]{lineUi.Product}).Concat(QuickProducts).Distinct().Take(12).ToArray();
                int[] items=q.Length==0?shortlist:LDB.items.dataArray.Where(x=>x!=null&&x.ID>0).Select(x=>x.ID)
                    .Where(i=>World.Match(World.Name(i)+" "+World.Alias(i)+" "+i,q))
                    .OrderByDescending(i=>World.Name(i)==q||i.ToString()==q).ThenBy(i=>i).ToArray();
                int height=408;
                Label(body,q.Length>0?"匹配物品  ·  "+items.Length:"最近使用与常用物品",24,115,396,27,13,Mute);
                Rows(body,"location-items",22,147,413,height,items.Length,41,(host,i)=>{
                    int item=items[i];
                    float width=host.sizeDelta.x;
                    var bar=Round(host,0,0,width,38,item==locatorItem?Selected:RowTone(i),4);
                    Icon(bar,item,7,5,28);Label(bar,World.Name(item),44,0,width-144,38,14,Ice);
                    Right(bar,"#"+item+"   ›",width-98,0,83,38,12,item==locatorItem?Teal:Mute);
                    ActionOn(bar,()=>{
                        locationQuery.text="";SearchLocations(item,-1);
                    });
                });
                if(items.Length==0)Center(body,"未找到匹配物品",22,191,413,56,15,Mute);
            }
            else LocationRows();
            var panel=Border(body,454,72,428,490,Ink,LineC,8);
            if(locatorItem==0){
                Icon(panel,GameIds.SmallStorage,188,162,52);
                Center(panel,"选择物品，查看产线与库存",8,224,412,44,19,Ice,true);
                return;
            }
            if(planner.Recipes.ContainsKey(locatorItem))ButtonAt(panel,"规划产线",14,11,106,32,()=>ToProduct(locatorItem),0,13);
            ButtonAt(panel,"刷新",333,11,81,32,()=>SearchLocations(locatorItem,locatorTab),1,13);
            var group=SelectedLocation();
            if(group==null){
                Center(panel,"选中位置后显示星球坐标",12,176,404,67,16,Mute);
                Center(panel,"库存只统计实际存量，生产按配方查找",12,249,404,32,13,Mute);
                return;
            }
            var hit=expanded?group.Units[memberIndex]:group.Units.Count==1?group.Head:group.Center;
            Center(panel,hit.WorldName+"  ·  "+(expanded?PlaceLabel(hit):GroupTitle(group)),12,47,404,29,14,Ice,true);
            Globe(panel,428,79,269,hit,expanded?group.Units:groups[locatorTab].Select(g=>g.Center),locationCamera);
            Center(panel,Coordinates(hit.Position),9,352,410,26,14,Blue);
            Center(panel,"橙色目标   ·   青色同类   ·   白色机甲   ·   拖动旋转",10,380,408,26,12,Mute);
            ButtonAt(panel,(hit.Planet==LocalId?"标记":"跨星导航至")+(hit.Caption??"该设施"),20,423,388,47,()=>NavigateTo(hit),2,16);
        }
    }
}
