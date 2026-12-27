using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Finished plans, found again by what the player asked for. The numbers of
    // a running factory, its stocks and rates and what the player carries, move
    // all the time. They are not part of the question, so they never cost a
    // plan its place. Only the main thread comes here.
    internal sealed class PlanShelf {
        const int Room=16;
        sealed class Entry {
            internal PlanKey Key;
            internal AutoPlan Model;
            // As it was published, before the player switched its pages.
            internal AutoPlan.Result Shot;
            // The search goes on to fill in the comparison of this one.
            internal AutoPlan.Result Source;
            internal bool Comparing;
        }
        readonly List<Entry> rows=new List<Entry>();
        internal int Count {get{return rows.Count;}}
        internal void Clear(){rows.Clear();}
        internal void Drop(PlanKey key){rows.RemoveAll(r=>r.Key.Equals(key));}
        // A sheet edited by hand no longer answers the question.
        internal void Forget(ChainSheets pick){
            // Rankings of one drawing share its pages.
            rows.RemoveAll(r=>new[]{r.Shot.Pick,r.Shot.AlternativePages}.Any(q=>q!=null&&q.Layouts==pick.Layouts));
        }
        internal void Keep(PlanKey key,AutoPlan model,AutoPlan.Result shot,AutoPlan.Result source){
            Drop(key);
            rows.Insert(0,new Entry{Key=key,Model=model,Shot=shot,Source=source,Comparing=shot.Preparing});
            if(rows.Count>Room)rows.RemoveAt(Room);
        }
        // Goods the planner itself took from this planet have to be there
        // still. Whatever else the planet does cannot spoil the sheet.
        static bool Supplied(Entry e,Dictionary<int,LocalFeed> local){
            if(e.Shot.AutomaticFeeds.Count==0)return true;
            if(e.Model.Chain==null)return false;
            var need=e.Model.Chain.Active.Where(n=>n.Import>1e-7).ToDictionary(n=>n.Id,n=>n.Import);
            return e.Shot.AutomaticFeeds.All(id=>{
                double rate;LocalFeed f;
                return !need.TryGetValue(id,out rate)||local.TryGetValue(id,out f)&&f.Covers(rate);
            });
        }
        // The older pool ranks by the shortfall as well. It must let go of a
        // sheet that is counted again for another bag.
        internal bool Find(PlanKey key,Stock now,Dictionary<int,LocalFeed> local,Action<AutoPlan,AutoPlan.Result> publish,Action<ChainSheets> recounted=null){
            int at=rows.FindIndex(r=>r.Key.Equals(key));
            if(at<0)return false;
            var e=rows[at];rows.RemoveAt(at);
            // The editor measures a sheet again, over a shorter time than the
            // planner may have allowed it. Such a sheet can no longer be shown.
            if(!AutoPlan.Verified(e.Shot.Pick)||!Supplied(e,local))return false;
            rows.Insert(0,e);
            var m=e.Model;
            var model=new AutoPlan{Stock=Carrying(m.Stock,now),Product=m.Product,PerMinute=m.PerMinute,Chain=m.Chain,
                Family=m.Family,Recipes=m.Recipes,Outside=new HashSet<int>(m.Outside),ItemIds=m.ItemIds,Technology=m.Technology};
            var shown=e.Shot.Copy();
            shown.Equipment=Carrying(shown.Equipment,now);
            shown.AlternativeEquipment=Carrying(shown.AlternativeEquipment,now);
            shown.Alternatives=e.Source.Alternatives;
            // The player left before the comparison was done, which ended it.
            shown.Preparing=false;
            shown.Unfinished=e.Comparing&&shown.Alternatives==null;
            foreach(var q in new[]{shown.Pick,shown.AlternativePages})if(q!=null&&q.CountMissing(now)&&recounted!=null)recounted(q);
            publish(model,shown);
            return true;
        }
        internal static Stock Carrying(Stock old,Stock now){
            if(old==null)return null;
            var s=RecipeSearch.Front.Preview(old,old.Weights);
            s.Bag=now.Bag;
            return s;
        }
    }
    public sealed partial class ChainSheets {
        internal bool CountMissing(Stock now){
            int old=Missing,notes=Constraints.Count;
            Missing=Layouts.Short=now.InGame?Layouts.Bill.Sum(p=>Math.Max(0,p.Value-now.Bag(p.Key))):0;
            // The note about towers was written for the bag of that moment.
            if(!Layouts.Bill.Any(p=>Layout.Tower(p.Key)&&p.Value>now.Bag(p.Key)))
                towerStockNotes-=Constraints.RemoveAll(x=>x.Contains("背包里不够"));
            return Missing!=old||Constraints.Count!=notes;
        }
    }
}
