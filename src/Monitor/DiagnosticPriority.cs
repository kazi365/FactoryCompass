using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // The game compares the cosine of the arc against the range of the
    // dispatching station. Either end may send a drone. An inbound order or
    // another reachable supplier is reason enough to withhold the warning.
    internal sealed class LocalFlights {
        readonly Dictionary<int,List<StationComponent>> sources=new Dictionary<int,List<StationComponent>>();
        internal void Include(StationComponent s){
            foreach(var bin in s.storage){
                if(bin.itemId<=0||bin.localLogic!=ELogisticStorage.Supply||
                    bin.count+Math.Min(0,bin.localOrder)+Math.Min(0,bin.remoteOrder)<=0)continue;
                List<StationComponent> list;
                if(!sources.TryGetValue(bin.itemId,out list))sources[bin.itemId]=list=new List<StationComponent>();
                list.Add(s);
            }
        }
        static double Limit(StationComponent s){
            return s.idleDroneCount+s.workDroneCount>0?Math.Max(-1,Math.Min(1,s.tripRangeDrones)):2;
        }
        static double Degrees(double cosine){return Math.Acos(Math.Max(-1,Math.Min(1,cosine)))*180/Math.PI;}
        internal bool OutOfRange(StationComponent to,StationStore bin,out int angle,out int range,out int supplier){
            angle=range=supplier=0;
            List<StationComponent> list;
            if(bin.localLogic!=ELogisticStorage.Demand||bin.itemId<=0||bin.count>0||bin.max<=0||
                bin.localOrder>0||bin.remoteOrder>0||!sources.TryGetValue(bin.itemId,out list))return false;
            var d=to.droneDock;
            double nearest=-2;
            foreach(var from in list){
                if(from==to)continue;
                var v=from.droneDock;
                double scale=Math.Sqrt(((double)v.x*v.x+(double)v.y*v.y+(double)v.z*v.z)*
                    ((double)d.x*d.x+(double)d.y*d.y+(double)d.z*d.z));
                if(scale<.01)return false;
                double dot=((double)v.x*d.x+(double)v.y*d.y+(double)v.z*d.z)/scale;
                double limit=Math.Min(Limit(from),Limit(to));
                if(dot>=limit-1e-6)return false;
                if(limit>1||dot<=nearest)continue;
                nearest=dot;supplier=from.entityId;
                angle=(int)Math.Ceiling(Degrees(dot)-1e-6);range=(int)Math.Round(Degrees(limit));
            }
            return supplier>0;
        }
    }

    internal sealed class FocusIssue {
        internal Fault Kind;
        internal int Item,Priority,Product,Downstream;
        internal string Tip;
        internal readonly List<int> Entities=new List<int>();
        internal int Supplier;
        readonly Dictionary<int,double> losses=new Dictionary<int,double>();
        internal int Affected {get{return losses.Count;}}
        internal double Lost {get;private set;}
        internal void Include(int id,double rate){
            double prior;losses.TryGetValue(id,out prior);
            losses[id]=Math.Max(prior,rate);Lost+=losses[id]-prior;
        }
        internal void Include(FocusIssue issue){
            foreach(var entry in issue.losses)Include(entry.Key,entry.Value);
        }
        // A significant production loss can move an issue up two urgency
        // levels. Preserve the safety of the power-first ordering.
        internal double Urgency {
            get{return Priority<3?Priority:Math.Max(2.5,Priority-Math.Min(2,Math.Log10(1+Lost/30.0+Affected/10.0)));}
        }
        internal bool Same(FocusIssue other){
            return other!=null&&other.Kind==Kind&&other.Item==Item&&other.Product==Product;
        }
    }

    internal static class DiagnosticPriority {
        static int Priority(Fault kind){
            switch(kind){
                case Fault.GeneratorFuel:return 0;
                case Fault.Grid:return 1;
                case Fault.Unpowered:return 2;
                case Fault.Range:return 3;
                case Fault.Drone:case Fault.Vessel:case Fault.Delivery:return 4;
                case Fault.Matrix:return 5;
                case Fault.Input:return 6;
                case Fault.Blocked:return 7;
                case Fault.Warper:return 8;
                default:return 8;
            }
        }

        // Only group an upstream symptom when ALL local producers of the
        // missing material have one common, sustained missing ingredient.
        // This is a lead to check, not proof of belt connectivity.
        internal static List<FocusIssue> Rank(IEnumerable<Observation> samples,
            IDictionary<int,int> producers,bool grid,Func<int,bool> inGrid){
            var all=samples.ToList();
            var waiting=new HashSet<int>(all.Where(o=>o.Kind==Fault.Input||o.Kind==Fault.Matrix).Select(o=>o.Item));
            var blocked=new HashSet<int>();
            foreach(var g in all.Where(o=>o.Kind==Fault.Blocked&&o.Hits>=3).GroupBy(o=>o.Item)){
                int count;
                if(!waiting.Contains(g.Key)&&producers.TryGetValue(g.Key,out count)&&count>0&&
                    g.Select(o=>o.Entity).Distinct().Count()==count)blocked.Add(g.Key);
            }
            var rows=all.Where(o=>o.Hits>=3&&o.Kind!=Fault.Other&&(o.Kind!=Fault.Blocked||blocked.Contains(o.Item)))
                .OrderBy(o=>o.Entity).ThenBy(o=>o.Item).ToList();
            var upstream=new Dictionary<int,int>();
            foreach(var set in rows.Where(o=>o.Kind==Fault.Input).GroupBy(o=>o.Product)){
                int n;
                if(!producers.TryGetValue(set.Key,out n)||n<=0)continue;
                var common=set.GroupBy(o=>o.Item).Where(g=>g.Select(o=>o.Entity).Distinct().Count()==n).ToList();
                if(common.Count==1)upstream[set.Key]=common[0].Key;
            }
            var issues=new List<FocusIssue>();
            if(grid)issues.Add(new FocusIssue{Kind=Fault.Grid,Priority=Priority(Fault.Grid)});
            foreach(var group in rows.GroupBy(o=>new{Kind=grid&&o.Kind==Fault.Unpowered&&inGrid(o.Entity)?Fault.Grid:o.Kind,
                Item=o.Kind==Fault.Unpowered?0:o.Item,Product=o.Kind==Fault.GeneratorFuel?o.Product:0})){
                var first=group.First();
                var issue=group.Key.Kind==Fault.Grid?issues[0]:new FocusIssue{
                    Kind=group.Key.Kind,Item=group.Key.Item,Product=group.Key.Product,
                    Priority=Priority(group.Key.Kind),Tip=first.Tip,Supplier=first.Related};
                issue.Entities.AddRange(group.Select(o=>o.Entity).Distinct());
                foreach(var signal in group)issue.Include(signal.Entity,signal.Lost);
                if(issue.Kind!=Fault.Grid)issues.Add(issue);
            }
            var roots=issues.Where(i=>i.Kind==Fault.Input).ToDictionary(i=>i.Item);
            var hidden=new HashSet<FocusIssue>();
            foreach(var issue in issues.Where(i=>i.Kind==Fault.Matrix||i.Kind==Fault.Input)){
                int root=issue.Item,next;
                var visited=new HashSet<int>();
                while(visited.Add(root)&&upstream.TryGetValue(root,out next))root=next;
                if(root==issue.Item||upstream.ContainsKey(root))continue;
                FocusIssue lead;
                if(!roots.TryGetValue(root,out lead))continue;
                lead.Downstream=issue.Kind==Fault.Matrix||lead.Downstream==0?issue.Item:lead.Downstream;
                lead.Priority=Math.Min(lead.Priority,issue.Priority);
                lead.Include(issue);hidden.Add(issue);
            }
            // A tower and machines waiting for the same item share one card.
            foreach(var issue in issues.Where(i=>i.Kind==Fault.Range||i.Kind==Fault.Drone||i.Kind==Fault.Vessel||i.Kind==Fault.Delivery)){
                FocusIssue wait;
                if(!roots.TryGetValue(issue.Item,out wait))continue;
                issue.Downstream=wait.Downstream;issue.Include(wait);hidden.Add(wait);
            }
            return issues.Where(i=>!hidden.Contains(i)).OrderBy(i=>i.Urgency)
                .ThenByDescending(i=>i.Lost).ThenByDescending(i=>i.Affected).ThenBy(i=>i.Item).ThenBy(i=>i.Product).ToList();
        }
    }
}
