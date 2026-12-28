using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEngine;

namespace FactoryCompass {
    // A planet built piece by piece from the game's own components. Recipe 2001
    // makes belts, 2011 sorters and so on; recipe 1 makes gears.
    internal sealed class Yard {
        internal readonly PlanetFactory F=Empty<PlanetFactory>();
        static T Empty<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
        internal Yard(int planet,int room=200){
            var p=Empty<PlanetData>();p.id=planet;p.name="Yard"+planet;
            typeof(PlanetFactory).GetProperty("planet").SetValue(F,p,null);p.factory=F;
            F.entityPool=new EntityData[room];F.entityCursor=1;
            F.prebuildPool=new PrebuildData[room];F.prebuildCursor=1;
            var s=F.factorySystem=Empty<FactorySystem>();
            s.assemblerPool=new AssemblerComponent[room];s.assemblerCursor=1;
            s.inserterPool=new InserterComponent[room];s.inserterCursor=1;
            F.factoryStorage=Empty<FactoryStorage>();F.factoryStorage.storagePool=new StorageComponent[room];F.factoryStorage.storageCursor=1;
        }
        internal static Vector3 At(float x,float z=0){return new Vector3(x,200,z);}
        internal int Entity(int proto,Vector3 at){
            int id=F.entityCursor++;
            F.entityPool[id].id=id;F.entityPool[id].protoId=(short)proto;F.entityPool[id].pos=at;return id;
        }
        internal int Machine(int recipe,Vector3 at){
            int e=Entity(2303,at),i=F.factorySystem.assemblerCursor++;
            F.factorySystem.assemblerPool[i]=new AssemblerComponent{id=i,entityId=e,recipeId=recipe};
            F.entityPool[e].assemblerId=i;return e;
        }
        internal int Box(Vector3 at,int item=0,int count=0,int filter=0){
            int e=Entity(2101,at),i=F.factoryStorage.storageCursor++;
            var b=Empty<StorageComponent>();b.id=i;b.entityId=e;b.size=2;b.grids=new StorageComponent.GRID[2];
            b.grids[0].itemId=count>0?item:0;b.grids[0].count=count;b.grids[0].filter=b.grids[1].filter=filter;
            F.factoryStorage.storagePool[i]=b;F.entityPool[e].storageId=i;return e;
        }
        internal StorageComponent Store(int box){return F.factoryStorage.storagePool[F.entityPool[box].storageId];}
        internal int Arm(int from,int to,int filter=0){
            int e=Entity(2011,(F.entityPool[from].pos+F.entityPool[to].pos)/2),i=F.factorySystem.inserterCursor++;
            F.factorySystem.inserterPool[i]=new InserterComponent{id=i,entityId=e,pickTarget=from,insertTarget=to,filter=filter};
            F.entityPool[e].inserterId=i;return e;
        }
        // Machine, sorter, box. Returns the box.
        internal int Shelf(int item,float x,int count=0,float z=0){
            int box=Box(At(x+4,z),item,count);Arm(Machine(item,At(x,z)),box);return box;
        }
        internal void Remove(int e){
            var at=F.entityPool[e];
            if(at.assemblerId>0)F.factorySystem.assemblerPool[at.assemblerId]=default(AssemblerComponent);
            if(at.storageId>0)F.factoryStorage.storagePool[at.storageId]=null;
            for(int i=1;i<F.factorySystem.inserterCursor;i++){
                if(F.factorySystem.inserterPool[i].pickTarget==e)F.factorySystem.inserterPool[i].pickTarget=0;
                if(F.factorySystem.inserterPool[i].insertTarget==e)F.factorySystem.inserterPool[i].insertTarget=0;
            }
            F.entityPool[e]=default(EntityData);
        }
    }

    public sealed partial class Assistant {
        ShopEntry[] Look(){
            var job=ReadShops().GetEnumerator();
            while(job.MoveNext()){}
            return shopIndex;
        }
        static string Kinds(ShopEntry e){return string.Join(",",e.Stocked.OrderBy(s=>s.Item).Select(s=>s.Item+"x"+s.Amount).ToArray());}
        internal void ShopChecks(Action<bool,string> check){
            SiteRoot=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            var prior=GameMain.data;
            try{
                var y=new Yard(5);var far=new Yard(9);
                GameMain.data=(GameData)FormatterServices.GetUninitializedObject(typeof(GameData));
                GameMain.data.gameDesc=(GameDesc)FormatterServices.GetUninitializedObject(typeof(GameDesc));
                GameMain.data.gameDesc.creationTime=new DateTime(77);GameMain.data.gameDesc.galaxySeed=3;
                GameMain.data.factories=new[]{y.F,far.F};GameMain.data.factoryCount=2;
                EnsureSiteSession();
                Ordinary(y,check);
                ByHand(y,far,check);
                Boxes(check);
                Registered(check);
                Named(check);
                Fetching(check);
            }finally{
                StopWatchingBuild();ForgetShops();GameMain.data=prior;
                DropFolder(SiteRoot);
            }
        }
        void Planet(params Yard[] yards){
            GameMain.data.factories=yards.Select(y=>y.F).ToArray();GameMain.data.factoryCount=yards.Length;
        }
        // Warehouses, buffers and production lines are not shops.
        void Ordinary(Yard y,Action<bool,string> check){
            int belt=y.Entity(2001,Yard.At(1));
            y.Arm(belt,y.Box(Yard.At(3),2001,500));
            y.Arm(y.Machine(1,Yard.At(8)),y.Box(Yard.At(12),GameIds.Gear,90));
            y.Arm(y.Machine(1131,Yard.At(16)),y.Box(Yard.At(20)));
            y.Arm(y.Machine(2001,Yard.At(24)),y.Entity(2001,Yard.At(26)));
            y.Arm(y.Box(Yard.At(30),2001,5),y.Machine(2002,Yard.At(34)));
            y.Arm(y.Machine(0,Yard.At(38)),y.Box(Yard.At(42)));
            y.Arm(y.Machine(2001,Yard.At(46)),y.Box(Yard.At(50)),GameIds.Gear);
            y.Machine(2001,Yard.At(54));y.Box(Yard.At(56),2001,50);
            int post=y.Box(Yard.At(62));y.F.entityPool[post].battleBaseId=1;y.Arm(y.Machine(2001,Yard.At(60)),post);
            check(Look().Length==0&&ShopsKnown,"ordinary boxes, buffers, lines and battle bases are not shops");
        }
        void ByHand(Yard y,Yard far,Action<bool,string> check){
            int one=y.Shelf(2001,-10,120);y.Shelf(2011,-20);y.Shelf(2303,-60,3);int arm=y.F.factorySystem.inserterCursor-1;
            y.Shelf(2001,0,40,150);far.Shelf(2011,0,7);
            var all=Look();
            check(all.Length==3&&Kinds(all[0])=="2001x120,2011x0,2303x3"&&Kinds(all[1])=="2001x40"&&Kinds(all[2])=="2011x7"&&
                all[2].Site.Planet==9&&all.All(e=>e.Site.Id<0),"built by hand, joined in a chain, apart at 150 m, other planets too");
            check(all[0].Name!=all[1].Name&&all[2].Name=="Yard9超市","several on one planet are told apart");
            check(ShopsWith(2001,5).First()==all[0]&&ShopsWith(2011,9).First()==all[2]&&ShopStock(2001,5)==160&&ShopStock(2001,9)==0,"which shop has it");
            var hit=FactoryPlace.At(y.F,one,2001,PlaceKind.Box,120);NoteSource(hit);
            check(hit.Shop&&!hit.Placed&&FactoryLocations.Current(all[0].Shelf(2001).Boxes[0]),"the item search knows the box as well");
            // Half torn down: one box gone, one sorter gone.
            y.Remove(one);
            var left=Look();
            check(left.Length==3&&Kinds(left[0])=="2011x0,2303x3","a shelf without its box is not listed, the others stay");
            y.F.factorySystem.inserterPool[arm].insertTarget=0;
            check(Kinds(Look()[0])=="2011x0","a box that nothing fills is an ordinary box");
        }
        // Two machines on one box, stacked boxes, filters.
        void Boxes(Action<bool,string> check){
            var y=new Yard(6);Planet(y);
            int box=y.Box(Yard.At(4),2001,60);
            y.Arm(y.Machine(2001,Yard.At(0)),box);y.Arm(y.Machine(2002,Yard.At(8)),box);
            var store=y.Store(box);store.grids[1].itemId=2002;store.grids[1].count=9;
            var e=Look().Single();
            check(Kinds(e)=="2001x60,2002x9"&&e.Stocked.All(s=>FactoryLocations.Current(s.Boxes[0])),"two goods in one box");
            store.grids[0].filter=2001;store.grids[1].filter=2002;
            check(Kinds(Look().Single())=="2001x60,2002x9"&&FactoryLocations.Current(shopIndex[0].Shelf(2002).Boxes[0]),"also with a filter for each");
            store.grids[1].filter=2001;
            check(Kinds(Look().Single())=="2001x60"&&!FactoryLocations.Current(e.Shelf(2002).Boxes[0]),"a box that refuses the goods is not their shelf");
            int upper=y.Box(new Vector3(4,205,0),2001,30);store.nextStorage=y.Store(upper);
            check(Look().Single().Shelf(2001).Amount==90&&shopIndex[0].Shelf(2001).Boxes.Count==2,"goods go on into the box on top");
            store.bans=2;
            check(Look().Single().Shelf(2001).Amount==30,"a box with every slot blocked takes nothing");
            store.bans=0;store.nextStorage=store;
            check(Look().Single().Shelf(2001).Amount==60,"a ring of boxes does not hang the search");
        }
        void Registered(Action<bool,string> check){
            var y=new Yard(7);Planet(y);
            int box=y.Shelf(2001,0,50);y.Shelf(2011,14,5);
            var site=new ShopSite{Id=41,Planet=7,Products=new[]{2001,2011,2303}};
            foreach(int id in new[]{1,2,4,5}){
                var at=y.F.entityPool[id];
                var m=new SiteMember{Entity=id,Proto=at.protoId,Position=at.pos,Site=site,Shelf=id==1?2001:id==4?2011:0,Recipe=id==2?2001:id==5?2011:0};
                site.Members.Add(id,m);builtSites.Add(SiteKey(7,id),m);
            }
            shops.Add(41,site);
            var e=Look().Single();
            check(e.Site.Id==41&&Kinds(e)=="2001x50,2011x5"&&e.Card.Shelves.Count==3&&site.Products.Length==3&&site.Members.Values.All(m=>m.Holds==null),
                "a registered shop appears once and its record is left alone");
            // Replaced by a larger box, which gets a new id.
            RemoveMember(y.F,box);y.Remove(box);
            int next=y.Box(Yard.At(4),2001,70);y.Arm(2,next);
            e=Look().Single();
            check(e.Site.Id==41&&Kinds(e)=="2001x70,2011x5"&&!site.Members.ContainsKey(next),"a box built again belongs to the same shop");
            y.Shelf(2303,24,8);
            check(Kinds(Look().Single())=="2001x70,2011x5,2303x8","a shelf added beside it as well");
            y.Shelf(2303,190,8);
            check(Look().Length==2&&shopIndex[1].Site.Id<0,"one further away is another shop");
            var second=new ShopSite{Id=42,Planet=7,Products=new[]{2001}};
            int own=y.Shelf(2001,-14,1);
            second.Members.Add(own,new SiteMember{Entity=own,Proto=2101,Position=y.F.entityPool[own].pos,Site=second,Shelf=2001});
            shops.Add(42,second);
            check(Look().Length==3&&Kinds(shopIndex.Single(s=>s.Site.Id==42))=="2001x1","two registered shops side by side stay two");
            shops.Clear();builtSites.Clear();
            check(Look().Length==2&&shopIndex.All(s=>s.Site.Id<0),"without the record they are still found");
        }
        void Named(Action<bool,string> check){
            var y=new Yard(8);Planet(y);y.Shelf(2001,0,1);y.Shelf(2011,160,1);
            var all=Look();
            shopNames.Rename(all[1]," 主|城\n补给站 ",all);
            check(Look()[1].Name=="主|城补给站"&&shopIndex[0].Name=="Yard8超市 1","a name stays with its shop");
            shopNames=null;y.Remove(4);y.Arm(5,y.Box(Yard.At(164)));
            check(Look()[1].Name=="主|城补给站","also after a restart and with a new box");
            string file=Directory.GetFiles(SiteRoot,"*.names").Single();
            File.AppendAllText(file,"broken\n8|x|1|2|bad\n");shopNames=null;
            check(Look()[1].Name=="主|城补给站","unreadable lines are skipped");
            shopNames.Rename(shopIndex[1],"",shopIndex);
            check(Look()[1].Name=="Yard8超市 2"&&File.ReadAllText(file)=="","an empty name brings the old one back");
            // The planet is read again while the name is being typed.
            shopNames.Rename(shopIndex[1],"旧名",shopIndex);
            var typed=Look()[1];Look();
            shopNames.Rename(typed,"",shopIndex);
            check(File.ReadAllText(file)==""&&shopIndex[1].Name=="Yard8超市 2"&&Look()[1].Name=="Yard8超市 2","a name can be taken back after a rescan");
            check(ShopNames.Clean(new string('长',40)).Length==ShopNames.Longest,"names have a limit");
        }
        static void Fetching(Action<bool,string> check){
            Func<int,PlaceKind,int,bool,float,FactoryPlace> at=(id,kind,n,shop,x)=>new FactoryPlace{Entity=id,Kind=kind,Amount=n,Shop=shop,Position=Yard.At(x)};
            var hits=new List<FactoryPlace>{at(1,PlaceKind.Demand,900,false,1),at(2,PlaceKind.Box,500,false,2),at(3,PlaceKind.Box,4,true,20),at(4,PlaceKind.Box,40,true,90)};
            check(BestStock(hits,30,Yard.At(0)).Entity==4&&BestStock(hits,3,Yard.At(0)).Entity==3,"a shelf that has enough, then the nearest");
            hits.RemoveRange(2,2);
            check(BestStock(hits,3,Yard.At(0)).Entity==2,"an ordinary box when no shop has it");
            hits.RemoveAt(1);
            check(BestStock(hits,3,Yard.At(0))==null,"goods another line asked for are left alone");
        }
    }
    public static partial class DiagnosticClosedLoopTests {
        static void Shops(){
            var yard=new Yard(3,5000);yard.F.factorySystem.inserterCursor=5000;
            var job=ShopFinder.Scan(yard.F,new List<FoundShelf>()).GetEnumerator();int steps=0;
            while(job.MoveNext())steps++;
            Check(steps>70,"empty slots yield too");
            new Assistant().ShopChecks(Check);
            var shop=new FactoryPlace{Kind=PlaceKind.Box,Planet=1,Entity=1,Item=5,Shop=true,Position=new Vector3(0,200,40),Amount=1};
            var box=new FactoryPlace{Kind=PlaceKind.Box,Planet=1,Entity=2,Item=5,Position=new Vector3(0,200,1),Amount=9};
            var order=LocationGroup.Ordered(Group(new List<FactoryPlace>{box,shop}),1,Vector3.zero,true).ToArray();
            Check(order.Length==2&&order[0].Head==shop,"shelves are their own group and come first");
        }
    }
}
