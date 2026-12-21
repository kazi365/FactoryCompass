using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        bool ShopMixed {
            get{return sheets.ShopPorts.Values.Distinct().Skip(1).Any();}
        }
        string ShopTower(){
            int dock=sheets.ShopDock;
            if(dock==0&&shopResult!=null)dock=shopResult.Stock.Dock;
            return dock==1?"行星塔":"星际塔";
        }
        string ShopChannel(int id){
            InletKind kind;
            if(!sheets.ShopPorts.TryGetValue(id,out kind))
                kind=sheets.TowerIn?InletKind.Station:sheets.Bots?InletKind.Box:InletKind.Belt;
            return kind==InletKind.Station?ShopTower():kind==InletKind.Box?"配送箱":"传送带";
        }
        string ShopPortSummary(){
            return string.Join(" · ",sheets.ShopPorts.Values.GroupBy(k=>k).OrderBy(g=>g.Key)
                .Select(g=>PortShort(g.Key)+" "+g.Count()).ToArray());
        }
        void ShopTransport(RectTransform host,int x,int id,bool editable){
            int value;
            var kind=shopPorts.TryGetValue(id,out value)?(InletKind)value:InletKind.Auto;
            RectTransform button=null;
            button=ButtonAt(host,PortShort(kind),x,1,22,19,
                ()=>OpenFlyout(button,ShopPortMenu(id,kind,editable),268),kind==InletKind.Auto?0:3,12);
            HintOn(button,World.Name(id)+" · "+(kind==InletKind.Auto?"自动采用":"已指定")+ShopChannel(id)+" · 点击选择接入方式或自制");
        }
        List<MenuEntry> ShopPortMenu(int id,InletKind kind,bool editable){
            bool box=CanUseBoxes();
            int tower=shopMode>=4?ShopDevice(shopMode):World.Item(GameIds.PLS)?GameIds.PLS:GameIds.ILS;
            bool available=World.Item(tower);
            return new List<MenuEntry>{
                new MenuEntry(World.Name(id)+" · 当前"+ShopChannel(id),null,false,id),
                new MenuEntry("自动 · 跟随供料预设",()=>SetShopPort(id,0),kind==InletKind.Auto),
                new MenuEntry("传送带",()=>SetShopPort(id,(int)InletKind.Belt),kind==InletKind.Belt),
                new MenuEntry("配送箱 · 同星 30 米",box?(Action)(()=>SetShopPort(id,(int)InletKind.Box)):null,
                    kind==InletKind.Box,GameIds.Dispenser,box?"":"未解锁"),
                new MenuEntry(shopMode>=4?ShopLabels[shopMode]:"物流塔 · 自动选型",available?(Action)(()=>SetShopPort(id,(int)InletKind.Station)):null,
                    kind==InletKind.Station,tower,available?"":"未解锁"),
                new MenuEntry(editable?"自制":"自制 · 该原料需外接",editable?(Action)(()=>SetShopFeed(id,false)):null)
            };
        }
    }
}
