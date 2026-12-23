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
                if(scanning){Center(body,"正在核对超市…",24,250,856,54,18,Teal);return;}
                MapIcon(Round(body,416,150,72,72,Panel,12),GameIds.SmallStorage,16,16,40);
                Center(body,"还没有建成的超市",24,238,856,42,21,Ice,true);
                Center(body,"用本插件建造的超市会自动记录在这里。手动建造的箱子和旧蓝图，请用「查找物品」",24,280,856,34,13,Mute);
                if(locatorShelves.Length>0)ButtonAt(body,"查找"+World.Name(locatorShelves[0]),342,336,220,42,
                    ()=>FindItem(locatorShelves[0],0),2,14);
                else ButtonAt(body,"规划超市",372,336,160,42,OpenShelfPicker,2,14);
                return;
            }
            var card=shopCard;
            var center=card.Center;
            bool local=center.Planet==LocalId;
            int kinds=card.Shelves.Count,empty=card.Shelves.Count(s=>s.Amount==0);
            // The map panel names the planet and the distance.
            Title(body,local?"本星的超市":"其他星球的超市",24,70,230,32,18);
            if(shopList.Length>1)Pager(body,shopIndex,shopList.Length,266,70,170,ChooseShop);
            Label(body,kinds==0?"还没有成品箱":empty==0?kinds+" 种成品都有货":kinds+" 种成品，"+(empty==kinds?"全部缺货":empty+" 种缺货"),
                24,106,280,32,13,empty>0||kinds==0?Gold:Teal);
            // The diagnosis only reads the planet the player stands on.
            if(empty>0&&local)ButtonAt(body,"查缺货原因",320,108,116,32,OpenScan,0,13);
            Rows(body,"site-stock",24,148,412,418,card.Shelves.Count,45,(host,i)=>{
                var stock=card.Shelves[i];float width=host.sizeDelta.x;
                var bar=Round(host,0,0,width,41,selectedShelf==stock.Item?Selected:Panel,7);
                Icon(bar,stock.Item,9,6,29);Label(bar,World.Name(stock.Item),48,0,width-188,41,14,Ice);
                Right(bar,stock.Amount==0?"缺货   ›":stock.Amount.ToString("N0")+" 件   ›",
                    width-138,0,126,41,13,stock.Amount==0?Gold:Mute);
                ActionOn(bar,()=>SelectShelf(stock.Item));
            });
            var panel=Round(body,452,72,428,494,Ink,9);
            var shelf=card.Shelves.FirstOrDefault(s=>s.Item==selectedShelf);
            bool detail=shelf!=null;
            Title(panel,detail?World.Name(shelf.Item):center.WorldName,18,11,220,30,16);
            if(detail&&shelf.Boxes.Count==0){
                Center(panel,"这个成品箱还没建成，或者已经拆除",10,178,408,46,14,Mute);
                ButtonAt(panel,"到其他地方找货",114,240,200,40,()=>FindItem(shelf.Item,0),2,14);
                return;
            }
            if(detail&&boxIndex>=shelf.Boxes.Count)boxIndex=0;
            var target=detail?shelf.Boxes[boxIndex]:center;
            if(detail&&shelf.Boxes.Count>1)Pager(panel,boxIndex,shelf.Boxes.Count,240,10,174,i=>{boxIndex=i;Dirty();});
            else Right(panel,DistanceLabel(target),300,11,110,30,14,Teal,true);
            Globe(panel,428,46,detail?272:304,target,detail?shelf.Boxes:card.Facilities,locationCamera);
            if(detail){
                Center(panel,"箱内 "+target.Amount.ToString("N0")+" 件  ·  "+Coordinates(target.Position),9,324,410,26,13,Blue);
                Legend(panel,350,428,"成品箱","同类","你");
                ButtonAt(panel,"返回整个超市",16,384,193,34,()=>SelectShelf(0),0,13);
                ButtonAt(panel,"查找其他库存",219,384,193,34,()=>FindItem(shelf.Item,0),0,13);
            }else{
                Center(panel,Coordinates(target.Position),9,356,410,26,13,Blue);
                Legend(panel,384,428,"超市中心","设施","你");
            }
            ButtonAt(panel,detail?local?"定位成品箱":"跨星导航至成品箱":local?"定位超市中心":"跨星导航至超市",
                16,428,396,48,()=>NavigateTo(target),2,16);
        }
    }
}
