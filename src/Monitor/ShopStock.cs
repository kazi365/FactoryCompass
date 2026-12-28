using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed class ShelfStock {
        internal int Item;
        internal long Amount;
        internal readonly List<FactoryPlace> Boxes=new List<FactoryPlace>();
    }
    internal sealed class ShopCard {
        internal readonly List<FactoryPlace> Facilities=new List<FactoryPlace>();
        internal readonly List<ShelfStock> Shelves=new List<ShelfStock>();
        internal FactoryPlace Center;
        internal float Radius;
        internal readonly List<SiteMember> Missing=new List<SiteMember>();
        internal static int ShelfItem(StorageComponent box,int recorded){
            if(box.grids==null||box.isPlayerInventory)return 0;
            int item=recorded;
            for(int i=0;i<Math.Min(box.size,box.grids.Length);i++){
                int filter=box.grids[i].filter;
                if(filter<=0)continue;
                if(item!=0&&item!=filter)return 0;
                item=filter;
            }
            return item;
        }
        // Resolve only members of this paste. A nearby public warehouse is
        // never a substitute for a missing or empty finished-goods shelf.
        internal IEnumerable<int> Read(ShopSite site,PlanetFactory f){
            var byItem=new Dictionary<int,ShelfStock>();
            foreach(int item in site.Products){
                var shelf=new ShelfStock{Item=item};
                Shelves.Add(shelf);byItem.Add(item,shelf);
            }
            foreach(var m in site.Members.Values.ToArray()){
                yield return 0;
                if(m.Entity<=0||!m.Ready(f))continue;
                if(!m.Matches(f)){Missing.Add(m);continue;}
                var point=FactoryPlace.At(f,m.Entity,0,PlaceKind.Fault);
                if(point==null)continue;
                Facilities.Add(point);
                int id=f.entityPool[m.Entity].storageId;
                var fs=f.factoryStorage;
                if(id<=0||fs==null||fs.storagePool==null||id>=Math.Min(fs.storageCursor,fs.storagePool.Length))continue;
                var b=fs.storagePool[id];
                if(b==null||b.id!=id||b.entityId!=m.Entity||b.isPlayerInventory)continue;
                foreach(int item in m.Holds??new[]{ShelfItem(b,m.Shelf)}){
                    ShelfStock shelf;
                    if(!byItem.TryGetValue(item,out shelf)||m.Holds!=null&&!ShopFinder.Takes(b,item))continue;
                    int count=FactoryLocations.StockIn(b,item);
                    var box=FactoryPlace.At(f,m.Entity,item,PlaceKind.Box,count);
                    box.Component=id;box.Shop=box.AllowEmpty=true;box.Fed=m.Holds!=null;
                    shelf.Amount+=count;shelf.Boxes.Add(box);
                }
            }
            if(Facilities.Count==0)yield break;
            Center=FactoryPlace.CenterOf(Facilities.ToArray(),"超市中心");
            foreach(var p in Facilities)Radius=Math.Max(Radius,(p.Position-Center.Position).magnitude);
            foreach(var shelf in Shelves)
                shelf.Boxes.Sort((a,b)=>a.Amount!=b.Amount?b.Amount.CompareTo(a.Amount):a.Entity.CompareTo(b.Entity));
        }
    }
}
