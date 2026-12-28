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
                else if(locatingShops)stockDue=indexDue=0;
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
            PickerTick(deadline);MineTick(deadline);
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
            ShopIndexTick(deadline);FetchTick(deadline);
            if(!visible||page!=Page.Locate){
                if(locating!=null){locating.Dispose();locating=null;lastSearch=-120;}
                if(shopRead!=null){shopRead.Dispose();shopRead=null;}
                if(locationCamera.Planet!=0)locationCamera.Reset();
                if(searchSession!=null&&!Here(searchSession)){
                    searchSession=null;counters.Clear();shopList=new ShopEntry[0];selectedShop=null;shopOpen=false;shopCard=buildingCard=null;
                    groups[0]=groups[1]=new LocationGroup[0];
                }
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
            if(!flyout&&!Input.GetMouseButton(0)&&locationCamera.Tick(deadline))Dirty();
        }
        void OpenLocator(string query){
            locatingShops=false;locatorShelves=new int[0];locationQuery.text=query;
            if(shopRead!=null){shopRead.Dispose();shopRead=null;}
            Top("location-items");SearchLocations(0,-1);
            Go(Page.Locate);focusLocationSearch=query.Length==0;
        }
        void FindItem(int item,int tab=-1){
            OpenLocator("");focusLocationSearch=false;SearchLocations(item,tab);
        }
        bool CloseLocationDetail(){
            if(locatingShops&&selectedShelf!=0){SelectShelf(0);return true;}
            if(locatingShops&&shopOpen&&shopList.Length>1){ChooseShop(-1);return true;}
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
            if(!ShopsKnown&&Time.unscaledTime>=indexNext)foreach(var step in ReadShops())yield return step;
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
        static string ThisPlace(FactoryPlace p){
            switch(p.Kind){
                case PlaceKind.Box:return "这个箱子";
                case PlaceKind.Tank:return "这个储液罐";
                case PlaceKind.Supply:case PlaceKind.Store:case PlaceKind.Demand:return "这座塔";
                default:return "这台设备";
            }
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
            return seconds>=60?"近 1 分钟 "+rate.ToString("N1")+" 件":"";
        }
        static string GroupTitle(LocationGroup g){
            if(!g.Head.Stock){
                string made=ActualRate(g.Measured,g.Seconds,g.Rate);
                return g.Units.Count+" 台设备  ·  "+g.Running+" 台在运行"+(made==""?"":"  ·  "+made);
            }
            if(g.Head.Kind==PlaceKind.Box||g.Head.Kind==PlaceKind.Tank)
                return (g.Head.Shop?"超市  ·  ":"")+g.Units.Count+(g.Head.Kind==PlaceKind.Box?" 个箱子":" 个储液罐")+"  ·  "+g.Amount.ToString("N0")+" 件";
            return PlaceLabel(g.Head);
        }
        void PickLocation(int index){
            pickedLocation=true;
            if(expanded)memberIndex=index;else locatorIndex=index;
            Dirty();
        }
        static string PlaceWhere(FactoryPlace p){return p.Planet==LocalId?"本星":p.WorldName;}
        // Dots in the marker colours, so the key needs no colour words.
        void Legend(RectTransform host,int y,float width,params string[] names){
            var tones=new[]{Gold,C(0x33ebf2),Ice};
            float at=(width-names.Sum(s=>28+s.Length*13))/2;
            for(int i=0;i<names.Length;i++){
                Round(host,at,y+8,8,8,tones[i],3);
                Label(host,names[i],at+14,y,names[i].Length*13+6,24,12,Mute);
                at+=28+names[i].Length*13;
            }
        }
        // The list takes the room that the globe beside it has no use for.
        int ListMore {get{return Wider-180;}}
        void LocationRows(){
            Icon(body,locatorItem,26,124,32);
            Title(body,World.Name(locatorItem),66,124,170+ListMore,32,18);
            if(expanded)ButtonAt(body,"收起明细",336+ListMore,124,100,32,()=>CloseLocationDetail(),0,13);
            else{
                ButtonAt(body,"更换",366+ListMore,124,70,32,()=>OpenLocator(""),5,13);
                if(planner.Recipes.ContainsKey(locatorItem))ButtonAt(body,"规划产线",268+ListMore,124,92,32,()=>ToProduct(locatorItem),0,13);
            }
            TabStrip(body,24,166,412+ListMore,38,new[]{"去哪取货  "+groups[0].Length,"在哪生产  "+groups[1].Length},Math.Max(0,locatorTab),
                i=>{locatorTab=i;locatorIndex=memberIndex=0;expanded=pickedLocation=false;Dirty();});
            var list=groups[Math.Max(0,locatorTab)];var group=SelectedLocation();
            if(group==null){
                Center(body,locating!=null?"正在查找…":!World.Playing?"进入存档后再查找":locatorTab==0?
                    "没有找到有货的箱子、储液罐或物流塔":"没有找到正在生产它的设备",24,278,412+ListMore,64,14,Mute);
                var shop=locating==null&&locatorTab==0?ShopsWith(locatorItem,LocalId).FirstOrDefault():null;
                if(shop!=null){
                    Center(body,shop.Name+"在做，现在缺货",24,342,412+ListMore,28,13,Gold);
                    ButtonAt(body,"看这座超市",150+ListMore/2,378,160,38,()=>LocateShelves(new[]{locatorItem}),2,14);
                }
                return;
            }
            int current=expanded?memberIndex:locatorIndex,count=expanded?group.Units.Count:list.Length;
            const int rows=6;
            int offset=current/rows*rows;
            for(int i=offset;i<Math.Min(offset+rows,count);i++){
                int index=i;var g=expanded?group:list[i];var p=expanded?g.Units[i]:g.Head;
                var bar=Round(body,24,212+(i-offset)*59,412+ListMore,55,index==current?Selected:Panel,7);
                var row=Box(bar,"Location",0,0,332+ListMore,55);
                Fill(row,Color.clear);
                Icon(row,p.Proto,8,12,30);
                Title(row,expanded?PlaceLabel(p):GroupTitle(g),48,3,282+ListMore,26,15);
                string made=ActualRate(p.Counter,p.Seconds,p.Rate);
                string detail=expanded?DistanceLabel(p)+"  ·  #"+p.Entity+(p.Stock?"":(p.Running?"  ·  运行中":"  ·  已停机")+(made==""?"":"  ·  "+made)):
                    DistanceLabel(g.Center);
                Label(row,PlaceWhere(p)+"  ·  "+detail,48,28,282+ListMore,22,12,p.Kind==PlaceKind.Demand?Gold:Mute);
                ActionOn(row,()=>PickLocation(index));
                if(!expanded&&g.Units.Count>1)ButtonAt(bar,"展开",338+ListMore,11,64,33,()=>{
                    PickLocation(index);memberIndex=0;expanded=true;
                },0,13);
                else ButtonAt(bar,"定位",338+ListMore,11,64,33,()=>NavigateTo(p),0,13);
            }
            int pages=(count+rows-1)/rows;
            Pager(body,offset/rows,pages,120+ListMore/2,508+Taller,220,i=>PickLocation(i*rows));
            if(pages<2)Label(body,locatorTab==0?"需求槽里的货是别处要用的，排在最后，请慎取。":"相近的同类设备合并显示。停留 1 分钟后给出实际产量。",24,530+Taller,412+ListMore,34,12,Ghost);
        }
        void LocationView(){
            if(locatingShops){ShopLocationView();return;}
            Section("查找物品");
            string q=locationQuery.text.Trim();
            if(q.Length>0||locatorItem==0){
                // Nothing is chosen yet, so the whole page is the choice.
                int[] items=q.Length==0?RecentProducts().Concat(new[]{lineUi.Product}).Concat(EverydayItems).Distinct().Take(32).ToArray():
                    LDB.items.dataArray.Where(x=>x!=null&&x.ID>0).Select(x=>x.ID)
                    .Where(i=>World.Match(World.Name(i)+" "+World.Alias(i)+" "+i,q))
                    .OrderByDescending(i=>World.Name(i)==q||i.ToString()==q).ThenBy(i=>i).ToArray();
                Label(body,q.Length>0?"找到 "+items.Length+" 种物品":"选一个物品，看哪里有货、哪里在生产",456,72,424+Wider,36,13,Mute);
                Grid(body,"location-items",24,126,856+Wider,440+Taller,items.Length,7,48,(host,i,width)=>{
                    int item=items[i];
                    var bar=Round(host,0,0,width,43,item==locatorItem?Selected:Panel,7);
                    Icon(bar,item,9,7,28);Label(bar,World.Name(item),47,0,width-52,43,14,item==locatorItem?Teal:Ice);
                    ActionOn(bar,()=>{
                        locationQuery.text="";SearchLocations(item,-1);
                    });
                });
                if(items.Length==0)Center(body,"没有找到「"+q+"」，换个名称或编号再试",24,250,856+Wider,56,14,Mute);
                return;
            }
            LocationRows();
            var panel=Round(body,452+ListMore,72,608,494+Taller,Ink,9);
            var group=SelectedLocation();
            if(group==null){
                Center(panel,locating!=null?"":"选中左侧的位置后，在这里显示方位",12,206,584,40,14,Mute);
                return;
            }
            var hit=expanded?group.Units[memberIndex]:group.Units.Count==1?group.Head:group.Center;
            Title(panel,hit.WorldName,18,11,440,30,16);
            Right(panel,DistanceLabel(hit),480,11,110,30,14,Teal,true);
            Globe(panel,608,46,304+Taller,hit,expanded?group.Units:groups[locatorTab].Select(g=>g.Center),locationCamera);
            Center(panel,Coordinates(hit.Position),9,356+Taller,590,26,13,Blue);
            Legend(panel,384+Taller,608,"目标","同类","你");
            ButtonAt(panel,(hit.Planet==LocalId?"定位":"跨星导航至")+(hit.Caption??ThisPlace(hit)),16,428+Taller,576,48,()=>NavigateTo(hit),2,16);
        }
        // Offered before a search. Everyday materials come first.
        static readonly int[] EverydayItems=new[]{GameIds.IronIngot,GameIds.CopperIngot,GameIds.Steel,GameIds.StoneBrick,
            GameIds.Glass,GameIds.HighPuritySilicon,GameIds.Magnet,GameIds.Graphite,GameIds.Gear,GameIds.MagneticCoil,
            GameIds.CircuitBoard,GameIds.SulfuricAcid}.Concat(QuickProducts).Concat(Enumerable.Range(GameIds.BlueMatrix,6)).ToArray();
    }
}
