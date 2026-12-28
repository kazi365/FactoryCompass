using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        bool locatingShops,shopOpen,shopNews;
        int[] locatorShelves=new int[0];
        int shopVersion,shopRow,selectedShelf,boxIndex;
        ShopEntry[] shopList=new ShopEntry[0];
        ShopEntry selectedShop;
        ShopCard shopCard,buildingCard;
        IEnumerator<int> shopRead,indexing;
        float stockDue,indexDue,indexNext;
        string shopSummary="",shopLook="";

        void LocateShelves(int[] items){
            OpenLocator("");focusLocationSearch=false;locatingShops=true;
            locatorShelves=items;selectedShop=null;shopOpen=false;shopVersion=-1;shopList=new ShopEntry[0];shopRow=0;shopLook="";
            ChooseShop(-1);OrderShops();
        }
        void ChooseShop(int index){
            if(shopRead!=null)shopRead.Dispose();
            shopRead=null;buildingCard=null;stockDue=0;
            shopOpen=index>=0&&index<shopList.Length;
            if(shopOpen){shopRow=index;selectedShop=shopList[index];}
            shopCard=shopOpen?selectedShop.Card:null;
            selectedShelf=boxIndex=0;locationCamera.Entity=0;Top("site-stock");Dirty();
        }
        // The register holds what this plugin placed. The factories themselves
        // tell the rest, so they are read again while the panel is open.
        void ShopIndexTick(long deadline){
            if(indexSession!=null&&!Here(indexSession)){ForgetShops();indexNext=0;shopSummary="";}
            if(!visible||!World.Playing){
                if(indexing!=null){indexing.Dispose();indexing=null;}
                return;
            }
            // Redrawing closes an open list or a name being typed, and loses a click.
            if(shopNews&&!flyout&&!Input.GetMouseButton(0)){shopNews=false;Dirty();}
            if(validatingSites!=null||siteSession==null||locationCamera.Dragging)return;
            if(indexing==null){
                bool changed=indexedRevision!=siteRevision;
                if(Time.unscaledTime<(changed?indexNext:indexDue))return;
                indexing=ReadShops().GetEnumerator();
            }
            try{
                bool waiting=page==Page.Locate||MallGoals;
                if(!ScanBudget.Step(ref indexing,waiting?deadline:ScanBudget.Quiet(deadline)))return;
                indexNext=Time.unscaledTime+1;
                indexDue=Time.unscaledTime+(page==Page.Locate?5:15);
                if(indexSummary==shopSummary)return;
                shopSummary=indexSummary;
                if(MallGoals)shopNews=true;
            }catch(Exception ex){
                // The panel has to stay usable when a factory cannot be read.
                if(indexing!=null)indexing.Dispose();
                indexing=null;indexNext=indexDue=Time.unscaledTime+60;SiteError(ex);
            }
        }
        string ShopRowsSignature(){
            return shopRow+"|"+indexSummary+"|"+string.Join(",",shopList.Select(e=>e.Key.ToString()).ToArray());
        }
        void OrderShops(){
            if(!ShopsKnown||shopVersion==indexVersion)return;
            bool first=shopVersion<0;shopVersion=indexVersion;
            var player=GameMain.mainPlayer.position;
            shopList=shopIndex.OrderByDescending(e=>e.Stocked.Count(s=>locatorShelves.Contains(s.Item)))
                .ThenBy(e=>e.Site.Planet!=LocalId).ThenBy(e=>e.Site.Planet)
                .ThenBy(e=>e.Site.Planet==LocalId?(e.Card.Center.Position-player).sqrMagnitude:0).ThenBy(e=>e.Key).ToArray();
            if(first){
                // Asked for certain goods, or only one to choose from.
                bool direct=shopList.Length==1||shopList.Length>0&&shopList[0].Stocked.Any(s=>locatorShelves.Contains(s.Item));
                ChooseShop(direct?0:-1);
                // The initial list is already on screen at the next index pass.
                shopLook=ShopRowsSignature();
                return;
            }
            if(selectedShop!=null){
                var old=selectedShop;
                int found=ShopEntry.Find(shopList,old);
                if(found<0){selectedShop=null;shopRow=0;if(shopOpen)ChooseShop(-1);}
                else{selectedShop=shopList[found];shopRow=found;}
            }
            shopRow=Math.Max(0,Math.Min(shopRow,shopList.Length-1));
            string look=ShopRowsSignature();
            if(look==shopLook)return;
            shopLook=look;Dirty();
        }
        static bool SameStock(ShopCard a,ShopCard b){
            if(a==null||b==null||a.Facilities.Count!=b.Facilities.Count||a.Shelves.Count!=b.Shelves.Count)return false;
            for(int i=0;i<a.Facilities.Count;i++){
                var p=a.Facilities[i];var q=b.Facilities[i];
                if(p.Entity!=q.Entity||p.Position!=q.Position||p.Proto!=q.Proto)return false;
            }
            for(int i=0;i<a.Shelves.Count;i++){
                var x=a.Shelves[i];var y=b.Shelves[i];
                if(x.Item!=y.Item||x.Amount!=y.Amount||x.Boxes.Count!=y.Boxes.Count)return false;
                for(int n=0;n<x.Boxes.Count;n++)
                    if(x.Boxes[n].Entity!=y.Boxes[n].Entity||x.Boxes[n].Amount!=y.Boxes[n].Amount)return false;
            }
            return true;
        }
        void ShopLocationTick(long deadline){
            if(flyout||Input.GetMouseButton(0))return;
            OrderShops();
            if(!shopOpen||selectedShop==null)return;
            var site=selectedShop.Site;
            if(shopRead==null){
                if(Time.unscaledTime<stockDue)return;
                buildingCard=new ShopCard();
                shopRead=buildingCard.Read(site,FactoryLocations.Planet(site.Planet)).GetEnumerator();
            }
            if(!ScanBudget.Step(ref shopRead,deadline))return;
            bool same=SameStock(shopCard,buildingCard);
            shopCard=buildingCard;buildingCard=null;stockDue=Time.unscaledTime+2;
            // Unloaded components are unknown. Prune only positively stale
            // identities, even if the rest of the site is still operational.
            foreach(var m in shopCard.Missing){
                long key=SiteKey(site.Planet,m.Entity);
                SiteMember current;
                if(m.Entity>0&&builtSites.TryGetValue(key,out current)&&!current.Matches(FactoryLocations.Planet(site.Planet)))DropSiteMember(builtSites,key);
            }
            if(shopCard.Center==null)shopCard=null;
            else selectedShop.Card=shopCard;
            if(!same)Dirty();
        }
        void SelectShelf(int item){selectedShelf=item;boxIndex=0;locationCamera.Entity=0;Dirty();}
        // Short enough to stay in one row with a planet and a distance.
        static string ShopBrief(ShopEntry e){
            int kinds=e.Stocked.Count(),empty=e.Stocked.Count(s=>s.Amount==0);
            return kinds==0?"没有成品箱":kinds+" 种"+(empty==0?"都有货":empty==kinds?"全缺货":"，缺 "+empty+" 种");
        }
        static string ShopState(ShopEntry e){
            int kinds=e.Stocked.Count(),empty=e.Stocked.Count(s=>s.Amount==0);
            return kinds==0?"还没有成品箱":empty==0?kinds+" 种成品都有货":kinds+" 种成品，"+(empty==kinds?"全部缺货":empty+" 种缺货");
        }
        void RenameShop(RectTransform anchor){
            var shop=selectedShop;
            if(shop==null)return;
            if(shopNames==null){Alert("名字文件读不出来，请看 BepInEx 日志");return;}
            CloseFlyout();ClearHint();
            flyout=Box(window,"Shop name",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,()=>CloseFlyout());
            var layer=Box(flyout,"Edit",0,0,305,104);
            PlaceNear(anchor,layer,false);
            var panel=FloatCard(layer,305,104);
            Label(panel,"给这座超市起个名字",14,6,276,26,13,Ice,TextAnchor.MiddleLeft,true);
            var field=InputBox(14,36,181,33,"留空就用原来的名字",shop.Name,ShopNames.Longest,delegate{},panel);
            Label(panel,"最多 "+ShopNames.Longest+" 个字，回车确认",13,72,277,23,12,Mute);
            Action apply=delegate{
                string name=field.text;
                CloseFlyout();
                try{
                    if(ShopNames.Clean(name)!=shop.Name)shopNames.Rename(shop,name,shopIndex);
                    indexDue=0;Dirty();
                }catch(Exception ex){SiteError(ex);Alert("名字没有存下来："+ex.Message);}
            };
            ButtonAt(panel,"应用",204,35,85,35,apply,2,14);
            field.onEndEdit.AddListener(delegate(string text){
                if(flyout&&field&&field.gameObject.activeInHierarchy&&
                    (Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)))apply();
            });
            field.Select();field.ActivateInputField();
        }
        void ShopRowsView(){
            Title(body,"共 "+shopList.Length+" 座超市",24,70,300,32,18);
            Rows(body,"my-shops",24,110,412+ListMore,456+Taller,shopList.Length,60,(host,i)=>{
                var e=shopList[i];float width=host.sizeDelta.x;
                var bar=Round(host,0,0,width,55,i==shopRow?Selected:Panel,7);
                var row=Box(bar,"Location",0,0,width-80,55);
                Fill(row,Color.clear);
                Icon(row,e.Stocked.Select(s=>s.Item).DefaultIfEmpty(GameIds.SmallStorage).First(),8,12,30);
                Title(row,e.Name,48,3,width-134,26,15);
                bool low=e.Stocked.Any(s=>s.Amount==0);
                Label(row,ShopBrief(e)+"  ·  "+DistanceLabel(e.Card.Center)+"  ·  "+PlaceWhere(e.Card.Center),48,28,width-134,22,12,low?Gold:Mute);
                ActionOn(row,()=>ChooseShop(i));
                ButtonAt(bar,"定位",width-74,11,64,33,()=>NavigateTo(e.Card.Center),0,13);
            });
            var panel=Round(body,452+ListMore,72,608,494+Taller,Ink,9);
            var shown=shopList[shopRow];var center=shown.Card.Center;
            Title(panel,shown.Name,18,11,440,30,16);
            Right(panel,DistanceLabel(center),480,11,110,30,14,Teal,true);
            Globe(panel,608,46,304+Taller,center,shopList.Select(e=>e.Card.Center),locationCamera);
            Center(panel,Coordinates(center.Position),9,356+Taller,590,26,13,Blue);
            Legend(panel,384+Taller,608,"这座超市","其他超市","你");
            ButtonAt(panel,"看有什么货",16,428+Taller,576,48,()=>ChooseShop(shopRow),2,16);
        }
        void ShopLocationView(){
            Section("我的超市");
            if(!shopOpen&&shopList.Length>0){ShopRowsView();return;}
            if(shopCard==null||selectedShop==null){
                bool scanning=World.Playing&&(!ShopsKnown||shopVersion!=indexVersion||shopOpen);
                if(scanning){Center(body,"正在找超市…",24,250,856+Wider,54,18,Teal);return;}
                MapIcon(Round(body,416+Wider/2,150,72,72,Panel,12),GameIds.SmallStorage,16,16,40);
                Center(body,World.Playing?"还没有建成的超市":"进入存档后可以看超市",24,238,856+Wider,42,21,Ice,true);
                Center(body,"做建筑的机器经分拣器直接送进箱子，就会列在这里，手动建的也算",24,280,856+Wider,34,13,Mute);
                if(locatorShelves.Length>0)ButtonAt(body,"查找"+World.Name(locatorShelves[0]),342+Wider/2,336,220,42,
                    ()=>FindItem(locatorShelves[0],0),2,14);
                else ButtonAt(body,"规划超市",372+Wider/2,336,160,42,OpenShelfPicker,2,14);
                return;
            }
            var card=shopCard;
            var center=card.Center;
            bool local=center.Planet==LocalId;
            Title(body,selectedShop.Name,24,70,(shopList.Length>1?238:322)+ListMore,32,18);
            RectTransform rename=null;
            rename=ButtonAt(body,"改名",(shopList.Length>1?270:376)+ListMore,71,60,31,()=>RenameShop(rename),5,13);
            if(shopList.Length>1)ButtonAt(body,"全部 "+shopList.Length+" 座",336+ListMore,71,100,31,()=>ChooseShop(-1),0,13);
            bool low=!selectedShop.Stocked.Any()||selectedShop.Stocked.Any(s=>s.Amount==0);
            Label(body,ShopState(selectedShop),24,106,280,32,13,low?Gold:Teal);
            // The diagnosis only reads the planet the player stands on.
            if(low&&local)ButtonAt(body,"查缺货原因",320+ListMore,108,116,32,OpenScan,0,13);
            Rows(body,"site-stock",24,148,412+ListMore,418+Taller,card.Shelves.Count,45,(host,i)=>{
                var stock=card.Shelves[i];float width=host.sizeDelta.x;
                var bar=Round(host,0,0,width,41,selectedShelf==stock.Item?Selected:Panel,7);
                Icon(bar,stock.Item,9,6,29);Label(bar,World.Name(stock.Item),48,0,width-188,41,14,Ice);
                Right(bar,stock.Boxes.Count==0?"没有箱子   ›":stock.Amount==0?"缺货   ›":stock.Amount.ToString("N0")+" 件   ›",
                    width-138,0,126,41,13,stock.Boxes.Count==0?Ghost:stock.Amount==0?Gold:Mute);
                ActionOn(bar,()=>SelectShelf(stock.Item));
            });
            var panel=Round(body,452+ListMore,72,608,494+Taller,Ink,9);
            var shelf=card.Shelves.FirstOrDefault(s=>s.Item==selectedShelf);
            bool detail=shelf!=null;
            Title(panel,detail?World.Name(shelf.Item):center.WorldName,18,11,220+180,30,16);
            if(detail&&shelf.Boxes.Count==0){
                Center(panel,"这个成品箱还没建成，或者已经拆除",10,178,588,46,14,Mute);
                ButtonAt(panel,"到其他地方找货",204,240,200,40,()=>FindItem(shelf.Item,0),2,14);
                return;
            }
            if(detail&&boxIndex>=shelf.Boxes.Count)boxIndex=0;
            var target=detail?shelf.Boxes[boxIndex]:center;
            if(detail&&shelf.Boxes.Count>1)Pager(panel,boxIndex,shelf.Boxes.Count,420,10,174,i=>{boxIndex=i;Dirty();});
            else Right(panel,DistanceLabel(target),480,11,110,30,14,Teal,true);
            Globe(panel,608,46,(detail?272:304)+Taller,target,detail?shelf.Boxes:card.Facilities,locationCamera);
            if(detail){
                Center(panel,"箱内 "+target.Amount.ToString("N0")+" 件  ·  "+Coordinates(target.Position),9,324+Taller,590,26,13,Blue);
                Legend(panel,350+Taller,608,"成品箱","同类","你");
                ButtonAt(panel,"返回整个超市",16,384+Taller,283,34,()=>SelectShelf(0),0,13);
                ButtonAt(panel,"查找其他库存",309,384+Taller,283,34,()=>FindItem(shelf.Item,0),0,13);
            }else{
                Center(panel,Coordinates(target.Position),9,356+Taller,590,26,13,Blue);
                Legend(panel,384+Taller,608,"超市中心","设施","你");
            }
            ButtonAt(panel,detail?local?"定位成品箱":"跨星导航至成品箱":local?"定位超市中心":"跨星导航至超市",
                16,428+Taller,576,48,()=>NavigateTo(target),2,16);
        }
        // Before a second shop is drawn: what is already on the shelves.
        bool ShopNotice(RectTransform host,float x,float y,float w){
            var wanted=mallUi.Basket.Keys.Where(id=>ShopsWith(id,LocalId).Any()).OrderBy(i=>i).ToArray();
            if(wanted.Length==0)return false;
            var here=wanted.Where(id=>ShopsWith(id,LocalId).First().Site.Planet==LocalId).ToArray();
            bool local=here.Length>0;
            var items=local?here:wanted;
            string what=items.Length==1?World.Name(items[0]):"其中 "+items.Length+" 种";
            string text=(local?"本星超市已经在做":"别的星球的超市已经在做")+what;
            if(local){
                long total=here.Sum(id=>ShopStock(id,LocalId));int empty=here.Count(id=>ShopStock(id,LocalId)==0);
                text+=total==0?"，现在缺货":"，现有 "+total.ToString("N0")+" 件"+(empty>0?"，"+empty+" 种缺货":"");
            }
            var bar=Round(host,x,y,w,32,AmberBg,6);
            Label(bar,text,12,0,w-104,32,13,Gold);
            HintOn(ButtonAt(bar,"看超市",w-86,3,80,26,()=>LocateShelves(items),0,12),"看这座超市在哪里，每种还有多少件");
            return true;
        }
        IEnumerator<int> fetching;
        WeakReference fetchSession;
        // From the small window, with the panel closed: mark the box itself.
        void FetchPart(int item,int need){
            if(GameMain.localPlanet==null){WarnBar("现在找不了","先落到星球上再点缺件");return;}
            if(fetching!=null)fetching.Dispose();
            fetchSession=SessionRef();fetching=FetchBox(item,need).GetEnumerator();
        }
        void FetchTick(long deadline){
            if(fetching==null)return;
            if(visible||!World.Playing||!Here(fetchSession)||GameMain.localPlanet==null){fetching.Dispose();fetching=null;return;}
            if(validatingSites!=null)return;
            try{ScanBudget.Step(ref fetching,deadline);}
            catch(Exception ex){
                if(fetching!=null)fetching.Dispose();
                fetching=null;SiteError(ex);WarnBar("没有找成",ex.Message);
            }
        }
        IEnumerable<int> FetchBox(int item,int need){
            foreach(var step in ReadShops())yield return step;
            var hits=new List<FactoryPlace>();
            foreach(var step in FactoryLocations.Scan(GameMain.localPlanet.factory,item,hits,true))yield return step;
            foreach(var p in hits)NoteSource(p);
            var best=BestStock(hits,need,GameMain.mainPlayer.position);
            if(best!=null)MarkPoint(best.Position,(best.Shop?"超市的箱子":best.Kind==PlaceKind.Box?"箱子":World.Name(best.Proto))+"  "+World.Name(item)+" "+best.Amount.ToString("N0")+" 件",best.Entity);
            else{StartHome();Show();FindItem(item,0);}
        }
    }
}
