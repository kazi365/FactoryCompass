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
            Section("定位超市","当前存档  ·  仅统计本站成品箱");
            ButtonAt(body,"查找物品",22,72,112,36,()=>OpenLocator(""),0,14);
            if(shopList.Length>1)Pager(body,shopIndex,shopList.Length,176,72,259,ChooseShop);
            else Right(body,shopList.Length+" 座超市",163,72,270,36,14,Mute);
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
            var row=Border(body,22,121,413,124,Ink,LineC,7);
            Title(row,center.WorldName+"  ·  超市 #"+selectedShop,13,6,294,32,16);
            Right(row,DistanceLabel(center),308,6,91,32,14,Teal);
            Label(row,card.Facilities.Count+" 处设施    "+card.Shelves.Count+" 种成品    半径 "+card.Radius.ToString("0")+" 米",13,39,389,26,14,Mute);
            ButtonAt(row,"查看中心",12,76,121,36,()=>SelectShelf(0),0,14);
            ButtonAt(row,center.Planet==LocalId?"标记超市中心":"跨星导航至超市",143,76,258,36,()=>NavigateTo(center),1,14);
            Label(body,"成品库存  ·  选择物品定位到箱",24,250,409,31,13,Mute);
            Rows(body,"site-stock",22,284,413,278,card.Shelves.Count,43,(host,i)=>{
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
            Center(panel,detail?"成品箱 #"+target.Entity+"   ·   "+target.Amount.ToString("N0")+" 件":center.WorldName,10,45,408,28,14,Ice);
            Globe(panel,428,79,269,target,detail?shelf.Boxes:card.Facilities,locationCamera);
            Center(panel,Coordinates(target.Position),9,352,410,26,14,Blue);
            if(detail)ButtonAt(panel,"查找其他库存",135,382,158,30,()=>FindItem(shelf.Item,0),0,13);
            else Center(panel,"橙色中心   ·   青色设施   ·   白色机甲",10,380,408,26,12,Mute);
            string label=detail?"成品箱":"超市中心";
            ButtonAt(panel,(target.Planet==LocalId?"标记":"导航至")+label,20,423,388,47,()=>NavigateTo(target),2,16);
        }
    }
}
