using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Finished shops, found again by what the player asked for. See PlanShelf:
    // the bag and the planet's production are not part of the question.
    // Only the main thread comes here.
    internal sealed class ShopShelf {
        const int Room=8;
        sealed class Entry {
            internal PlanKey Key;
            internal ShopPlan Plan;
            // Parts left out of the shop because this planet makes enough.
            internal Dictionary<int,double> Borrowed;
        }
        readonly List<Entry> rows=new List<Entry>();
        internal int Count {get{return rows.Count;}}
        internal void Clear(){rows.Clear();}
        internal void Drop(PlanKey key){rows.RemoveAll(r=>r.Key.Equals(key));}
        static bool Covers(Dictionary<int,LocalFeed> local,int id,double need){
            LocalFeed f;
            return local!=null&&local.TryGetValue(id,out f)&&f.Covers(need);
        }
        internal void Keep(PlanKey key,ShopPlan plan,Dictionary<int,LocalFeed> local){
            Drop(key);
            var borrowed=plan.Arranged==null?new Dictionary<int,double>():
                Bought(plan).Where(n=>Covers(local,n.Id,n.Import)).ToDictionary(n=>n.Id,n=>n.Import);
            rows.Insert(0,new Entry{Key=key,Plan=plan,Borrowed=borrowed});
            if(rows.Count>Room)rows.RemoveAt(Room);
        }
        // Parts from outside that the player did not ask for.
        static IEnumerable<Need> Bought(ShopPlan plan){
            return plan.Chain.Active.Where(n=>n.Import>1e-7&&!ShopPlanner.Raw(n.Id)&&!plan.Arranged.Contains(n.Id));
        }
        internal ShopPlan Find(PlanKey key,Stock now,Dictionary<int,LocalFeed> local){
            int at=rows.FindIndex(r=>r.Key.Equals(key));
            if(at<0)return null;
            var e=rows[at];rows.RemoveAt(at);
            if(!e.Borrowed.All(b=>Covers(local,b.Key,b.Value)))return null;
            rows.Insert(0,e);
            var p=e.Plan;
            var shown=new ShopPlan{Chain=p.Chain,Layout=p.Layout,Stock=PlanShelf.Carrying(p.Stock,now),External=p.External,
                OrePreviewParts=p.OrePreviewParts,Hastened=p.Hastened,Service=p.Service,Arranged=p.Arranged};
            if(p.Arranged!=null)shown.Required=Bought(p).Count(n=>!Covers(local,n.Id,n.Import));
            shown.Layout.CountMissing(now);
            return shown;
        }
    }
}
