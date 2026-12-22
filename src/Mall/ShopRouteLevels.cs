using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Display the depth of the recipe, including the part of the graph hidden
    // behind a purchased component. Never change the shop's actual feed graph.
    internal sealed class ShopRouteLevels {
        sealed class Entry {
            internal Formula Recipe;
            internal int Level;
            internal bool CanMake,Cycle,Reachable;
        }
        readonly Dictionary<int,Entry> entries=new Dictionary<int,Entry>();
        readonly HashSet<int> eligible=new HashSet<int>();
        readonly SupplyChain chain;
        readonly IDictionary<int,int> pins;
        readonly Func<int,Formula,bool> allowed;

        internal ShopRouteLevels(SupplyChain chain,IDictionary<int,int> pins,Func<int,Formula,bool> allowed){
            this.chain=chain;this.pins=pins;this.allowed=allowed;
            var path=new List<Entry>();
            foreach(var root in chain.Active.Where(n=>n.IsFinal))Resolve(root.Id,path);
            // A locked or unsupported recipe contributes its normal level, but
            // a preset cannot reach its hidden children through that branch.
            foreach(var root in chain.Active.Where(n=>n.IsFinal))Include(root.Id);
        }
        internal int Level(int id){
            Entry item;
            return entries.TryGetValue(id,out item)?item.Level:1;
        }
        internal bool Editable(int id){return eligible.Contains(id);}
        internal int[] Eligible(){return eligible.OrderBy(id=>id).ToArray();}

        Entry Resolve(int id,List<Entry> path){
            Entry item;
            if(entries.TryGetValue(id,out item)){
                if(item.Level==0){
                    // The live chain is acyclic. Hidden source recipes from a
                    // mod may lead back to an ancestor across an import.
                    for(int i=path.IndexOf(item);i<path.Count;i++)path[i].Cycle=true;
                }
                return item;
            }
            entries[id]=item=new Entry();
            Need node;
            chain.Nodes.TryGetValue(id,out node);
            if(node!=null&&node.Recipe!=null){
                item.Recipe=node.Recipe;
                item.CanMake=node.IsFinal||allowed(id,node.Recipe);
            }else{
                int pin=0;
                if(pins!=null)pins.TryGetValue(id,out pin);
                if(ShopPlanner.Component(id)||pin>0&&ShopPlanner.CanSelectRecipe(id)){
                    foreach(var f in chain.Data.Ranked(id,pin)){
                        if(item.Recipe==null)item.Recipe=f;
                        if(chain.Data.Known!=null&&!chain.Data.Known(f.Id)||!allowed(id,f))continue;
                        item.Recipe=f;
                        item.CanMake=node==null||node.Import>1e-7;
                        break;
                    }
                }
            }
            if(item.Recipe==null){item.Level=1;return item;}
            path.Add(item);
            int level=2;
            foreach(int child in item.Recipe.In)
                level=Math.Max(level,1+Resolve(child,path).Level);
            path.RemoveAt(path.Count-1);
            item.Level=level;
            return item;
        }
        void Include(int id){
            var item=entries[id];
            if(item.Reachable||!item.CanMake)return;
            item.Reachable=true;
            Need node;
            bool final=chain.Nodes.TryGetValue(id,out node)&&node.IsFinal;
            if(!final&&item.Cycle)return;
            if(!final&&ShopPlanner.Component(id))eligible.Add(id);
            foreach(int child in item.Recipe.In)Include(child);
        }
    }
}
