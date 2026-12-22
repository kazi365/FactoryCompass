using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        bool locatingShops;
        int[] locatorShelves=new int[0];
        int selectedShop,shopVersion,shopIndex,selectedShelf,boxIndex;
        ShopSite[] shopList=new ShopSite[0];
        ShopCard shopCard,buildingCard;
        IEnumerator<int> shopRead;
        float stockDue;

        void LocateShelves(int[] items){
            OpenLocator("");focusLocationSearch=false;locatingShops=true;
            locatorShelves=items;selectedShop=0;shopVersion=-1;shopList=new ShopSite[0];
            ChooseShop(0);
        }
        void ChooseShop(int index){
            if(shopRead!=null)shopRead.Dispose();
            shopRead=null;shopCard=buildingCard=null;stockDue=0;shopIndex=index;
            selectedShop=shopList.Length>0?shopList[index].Id:0;
            selectedShelf=boxIndex=0;locationCamera.Entity=0;Top("site-stock");Dirty();
        }
        void ShopLocationTick(long deadline){
            if(validatingSites!=null)return;
            if(shopVersion!=siteRevision){
                shopVersion=siteRevision;
                shopList=shops.Values.Where(s=>s.Members.Values.Any(m=>m.Entity>0))
                    .OrderByDescending(s=>s.Products.Intersect(locatorShelves).Count())
                    .ThenBy(s=>s.Planet!=LocalId).ThenByDescending(s=>s.Id).ToArray();
                int prior=Array.FindIndex(shopList,s=>s.Id==selectedShop);
                if(prior<0)ChooseShop(0);
                else{
                    shopIndex=prior;
                    if(shopRead!=null)shopRead.Dispose();
                    shopRead=null;stockDue=0;
                }
            }
            if(shopList.Length==0)return;
            var site=shopList[shopIndex];
            if(shopRead==null){
                if(Time.unscaledTime<stockDue)return;
                buildingCard=new ShopCard();
                shopRead=buildingCard.Read(site,FactoryLocations.Planet(site.Planet)).GetEnumerator();
            }
            if(!ScanBudget.Step(ref shopRead,deadline))return;
            shopCard=buildingCard;buildingCard=null;stockDue=Time.unscaledTime+2;
            // Unloaded components are unknown. Prune only positively stale
            // identities, even if the rest of the site is still operational.
            foreach(var m in shopCard.Missing){
                long key=SiteKey(site.Planet,m.Entity);
                SiteMember current;
                if(builtSites.TryGetValue(key,out current)&&m==current)DropSiteMember(builtSites,key);
            }
            if(shopCard.Center==null)shopCard=null;
            Dirty();
        }
        void SelectShelf(int item){selectedShelf=item;boxIndex=0;locationCamera.Entity=0;Dirty();}
        void ShopLocationView(){
            Section("定位超市");
            if(shopCard==null){
                bool scanning=validatingSites!=null||shopList.Length>0||shopVersion!=siteRevision;
                Center(body,scanning?"正在核对站点…":"尚无已建成的超市",24,193,856,54,20,Ice,true);
                if(!scanning){
                    Center(body,"通过插件建造超市后自动记录。旧蓝图和手动建造的设施可用物品查找。",24,255,856,39,14,Mute);
                    if(locatorShelves.Length>0)ButtonAt(body,"查找 "+World.Name(locatorShelves[0]),327,320,250,44,
                        ()=>FindItem(locatorShelves[0],0),1,15);
                }
                return;
            }
            var card=shopCard;
            var center=card.Center;
            bool local=center.Planet==LocalId;
            int kinds=card.Shelves.Count,empty=card.Shelves.Count(s=>s.Amount==0);
            var row=Border(body,22,72,413,100,Ink,LineC,7);
            Title(row,"超市 #"+selectedShop,13,6,222,34,17);
            Pager(row,shopIndex,shopList.Length,236,6,165,ChooseShop);
            Label(row,center.WorldName+"   ·   "+DistanceLabel(center),13,39,389,26,14,Mute);
            Label(row,kinds==0?"还没有成品箱":empty==0?kinds+" 种成品都有货":kinds+" 种成品，"+(empty==kinds?"全部缺货":empty+" 种缺货"),
                13,65,240,28,14,empty>0||kinds==0?Gold:Teal);
            // The diagnosis only reads the planet the player stands on.
            if(empty>0&&local)ButtonAt(row,"查缺货原因",270,62,131,31,OpenScan,0,14);
            Label(body,"点物品，看它的成品箱在哪",24,178,409,28,13,Mute);
            Rows(body,"site-stock",22,210,413,352,card.Shelves.Count,43,(host,i)=>{
                var stock=card.Shelves[i];float width=host.sizeDelta.x;
                var bar=Round(host,0,0,width,39,selectedShelf==stock.Item?Selected:RowTone(i),4);
                Icon(bar,stock.Item,7,5,29);Label(bar,World.Name(stock.Item),45,0,width-185,39,14,Ice);
                Right(bar,stock.Amount==0?"缺货   ›":stock.Amount.ToString("N0")+" 件   ›",
                    width-136,0,124,39,14,stock.Amount==0?Gold:Teal);
                ActionOn(bar,()=>SelectShelf(stock.Item));
            });
            var panel=Border(body,454,72,428,490,Ink,LineC,8);
            var shelf=card.Shelves.FirstOrDefault(s=>s.Item==selectedShelf);
            bool detail=shelf!=null;
            Title(panel,detail?World.Name(shelf.Item):"超市中心",14,7,220,36,17);
            if(detail&&shelf.Boxes.Count==0){
                Center(panel,"成品箱尚未建成或已拆除",10,178,408,46,16,Mute);
                ButtonAt(panel,"到其他地方找货",86,255,256,41,()=>FindItem(shelf.Item,0),1,14);
                return;
            }
            if(detail&&boxIndex>=shelf.Boxes.Count)boxIndex=0;
            if(detail&&shelf.Boxes.Count>1)Pager(panel,boxIndex,shelf.Boxes.Count,240,8,174,i=>{boxIndex=i;Dirty();});
            var target=detail?shelf.Boxes[boxIndex]:center;
            Center(panel,detail?"成品箱 #"+target.Entity+"   ·   "+target.Amount.ToString("N0")+" 件":"橙色中心   ·   青色设施   ·   白色机甲",
                10,45,408,28,detail?14:12,detail?Ice:Mute);
            Globe(panel,428,79,269,target,detail?shelf.Boxes:card.Facilities,locationCamera);
            Center(panel,Coordinates(target.Position),9,352,410,26,14,Blue);
            if(detail){
                ButtonAt(panel,"回超市中心",20,382,189,32,()=>SelectShelf(0),0,13);
                ButtonAt(panel,"查找其他库存",219,382,189,32,()=>FindItem(shelf.Item,0),0,13);
            }
            ButtonAt(panel,detail?local?"标记成品箱":"跨星导航至成品箱":local?"标记超市中心":"跨星导航至超市",
                20,423,388,47,()=>NavigateTo(target),2,16);
        }
    }
}
