using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // A machine that makes a building, a sorter that takes it out, and the box
    // it ends in. Whoever built it, that is a shelf.
    internal sealed class FoundShelf {
        internal int Item,Box,BoxProto,Machine,MachineProto,Recipe;
        internal Vector3 BoxAt,MachineAt;
    }
    internal static class ShopFinder {
        // ItemProto leaves foundations out of what it lists as constructable.
        const int Foundation=1131;
        static int[] Buildings(int recipe){
            var r=recipe>0?LDB.recipes.Select(recipe):null;
            if(r==null||r.Results==null)return new int[0];
            return r.Results.Where(id=>{
                var item=id==Foundation?null:LDB.items.Select(id);
                return item!=null&&item.CanBuild;
            }).ToArray();
        }
        // PlanetFactory.InsertInto leaves the blocked slots at the end alone, and
        // StorageComponent.AddItem fills a slot that has no filter or this one.
        internal static bool Takes(StorageComponent box,int item){
            if(box==null||box.grids==null)return false;
            for(int i=0;i<Math.Min(box.size-box.bans,box.grids.Length);i++)
                if(box.grids[i].filter<=0||box.grids[i].filter==item)return true;
            return false;
        }
        static bool Stands(PlanetFactory f,int id){
            return id>0&&id<Math.Min(f.entityCursor,f.entityPool.Length)&&f.entityPool[id].id==id;
        }
        static bool Holds(PlanetFactory f,StorageComponent b,int item){
            return b!=null&&!b.isPlayerInventory&&Stands(f,b.entityId)&&f.entityPool[b.entityId].storageId==b.id&&
                f.entityPool[b.entityId].battleBaseId==0&&Takes(b,item);
        }
        internal static IEnumerable<int> Scan(PlanetFactory f,List<FoundShelf> found){
            if(f==null||f.entityPool==null||f.factorySystem==null||f.factoryStorage==null)yield break;
            var s=f.factorySystem;var store=f.factoryStorage;
            if(s.inserterPool==null||s.assemblerPool==null||store.storagePool==null)yield break;
            var known=new Dictionary<int,int[]>();
            var seen=new HashSet<long>();
            for(int i=1;i<Math.Min(s.inserterCursor,s.inserterPool.Length);i++){
                if((i&63)==1)yield return 0;
                if(s.inserterPool[i].id!=i)continue;
                int from=s.inserterPool[i].pickTarget,to=s.inserterPool[i].insertTarget;
                if(!Stands(f,from)||!Stands(f,to))continue;
                int machine=f.entityPool[from].assemblerId,box=f.entityPool[to].storageId;
                if(machine<=0||box<=0||machine>=Math.Min(s.assemblerCursor,s.assemblerPool.Length)||
                    box>=Math.Min(store.storageCursor,store.storagePool.Length)||s.assemblerPool[machine].id!=machine)continue;
                int recipe=s.assemblerPool[machine].recipeId,filter=s.inserterPool[i].filter;
                int[] made;
                if(!known.TryGetValue(recipe,out made))known.Add(recipe,made=Buildings(recipe));
                foreach(int item in made){
                    if(filter>0&&filter!=item)continue;
                    // PlanetFactory.InsertInto goes on to the box above when one is full.
                    var b=store.storagePool[box];
                    for(int n=0;b!=null&&n<64;n++,b=b.nextStorage){
                        if(!Holds(f,b,item)||!seen.Add(((long)b.entityId<<32)|(uint)item))continue;
                        found.Add(new FoundShelf{Item=item,Box=b.entityId,BoxProto=f.entityPool[b.entityId].protoId,BoxAt=f.entityPool[b.entityId].pos,
                            Machine=from,MachineProto=f.entityPool[from].protoId,MachineAt=f.entityPool[from].pos,Recipe=recipe});
                    }
                }
            }
        }
    }

    // The shops of one planet: those this plugin placed, with what has been
    // added or rebuilt inside them, and the shelves nobody registered, joined
    // by distance. The register itself is never changed here.
    internal static class ShopViews {
        // Shelves of one planned shop of 45 kinds were up to 123 m from the next.
        internal const float Near=15,Reach=130;
        struct Cell : IEquatable<Cell> {
            internal int X,Y,Z;
            internal static Cell Of(Vector3 v,float size){
                return new Cell{X=(int)Math.Floor(v.x/size),Y=(int)Math.Floor(v.y/size),Z=(int)Math.Floor(v.z/size)};
            }
            public bool Equals(Cell b){return X==b.X&&Y==b.Y&&Z==b.Z;}
            public override bool Equals(object o){return o is Cell&&Equals((Cell)o);}
            public override int GetHashCode(){unchecked{return (X*397+Y)*397+Z;}}
        }
        sealed class Spots<T> {
            readonly float size;
            readonly Dictionary<Cell,List<KeyValuePair<Vector3,T>>> cells=new Dictionary<Cell,List<KeyValuePair<Vector3,T>>>();
            internal Spots(float reach){size=reach;}
            internal void Add(Vector3 at,T what){
                var c=Cell.Of(at,size);List<KeyValuePair<Vector3,T>> list;
                if(!cells.TryGetValue(c,out list))cells.Add(c,list=new List<KeyValuePair<Vector3,T>>());
                list.Add(new KeyValuePair<Vector3,T>(at,what));
            }
            internal IEnumerable<KeyValuePair<Vector3,T>> Around(Vector3 at){
                var c=Cell.Of(at,size);List<KeyValuePair<Vector3,T>> list;
                for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
                    if(cells.TryGetValue(new Cell{X=c.X+x,Y=c.Y+y,Z=c.Z+z},out list))
                        foreach(var p in list)if((p.Key-at).sqrMagnitude<=size*size)yield return p;
            }
        }
        static int Root(int[] parent,int i){
            while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}
            return i;
        }
        static void Put(ShopSite view,FoundShelf s){
            SiteMember box;
            view.Members.TryGetValue(s.Box,out box);
            if(box==null||box.Holds==null)view.Members[s.Box]=box=new SiteMember{Site=view,Entity=s.Box,Proto=s.BoxProto,Position=s.BoxAt,Holds=new int[0]};
            box.Holds=box.Holds.Concat(new[]{s.Item}).ToArray();
            if(!view.Members.ContainsKey(s.Machine))
                view.Members.Add(s.Machine,new SiteMember{Site=view,Entity=s.Machine,Proto=s.MachineProto,Position=s.MachineAt,Recipe=s.Recipe});
            if(!view.HasProduct(s.Item))view.Products=view.Products.Concat(new[]{s.Item}).ToArray();
        }
        internal static IEnumerable<int> Build(int planet,ShopSite[] registered,List<FoundShelf> shelves,List<ShopSite> result){
            var owner=new Dictionary<int,ShopSite>();
            var ground=new Spots<ShopSite>(Near);
            foreach(var site in registered){
                yield return 0;
                var view=new ShopSite{Id=site.Id,Planet=planet,Products=site.Products};
                foreach(var m in site.Members.Values){
                    view.Members[m.Entity]=m;
                    if(m.Entity>0)owner[m.Entity]=view;
                    ground.Add(m.Position,view);
                }
                result.Add(view);
            }
            var loose=new List<FoundShelf>();
            foreach(var s in shelves){
                yield return 0;
                ShopSite view;
                if(!owner.TryGetValue(s.Box,out view)&&!owner.TryGetValue(s.Machine,out view))
                    view=ground.Around(s.BoxAt).OrderBy(p=>(p.Key-s.BoxAt).sqrMagnitude).Select(p=>p.Value).FirstOrDefault();
                if(view==null)loose.Add(s);else Put(view,s);
            }
            var parent=Enumerable.Range(0,loose.Count).ToArray();
            var spots=new Spots<int>(Reach);
            for(int i=0;i<loose.Count;i++){
                yield return 0;
                foreach(var p in spots.Around(loose[i].BoxAt)){
                    int a=Root(parent,i),b=Root(parent,p.Value);
                    if(a!=b)parent[Math.Max(a,b)]=Math.Min(a,b);
                }
                spots.Add(loose[i].BoxAt,i);
            }
            // Negative, so that it never meets an id of the register.
            foreach(var group in Enumerable.Range(0,loose.Count).GroupBy(i=>Root(parent,i))){
                yield return 0;
                var view=new ShopSite{Id=-group.Min(i=>loose[i].Box),Planet=planet,Products=new int[0]};
                foreach(int i in group)Put(view,loose[i]);
                result.Add(view);
            }
        }
    }
}
