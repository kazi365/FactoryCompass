using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // The order is intentional. A stopped consumer can look starved even
    // when the upstream facility is stalled by a full by-product buffer.
    internal enum Fault {
        Grid, Unpowered, GeneratorFuel, Vessel, Drone, Warper, Matrix,
        Blocked, Input, Delivery, Other, Range
    }
    internal enum Remedy { Inspect, AddPower, MakeItem }

    internal sealed class Diagnosis {
        internal readonly Fault Kind;
        internal readonly int Entity,Item,Count;
        internal readonly double Amount;
        internal readonly string Basis;
        internal Diagnosis(Fault kind,int entity,int item,int count,double amount=0,string basis=""){
            Kind=kind;Entity=entity;Item=item;Count=count;Amount=amount;Basis=basis;
        }
        internal Remedy Action {
            get{
                if(!(Amount>0)||double.IsInfinity(Amount))return Remedy.Inspect;
                if(Kind==Fault.Grid)return Remedy.AddPower;
                if((Kind==Fault.Input||Kind==Fault.Matrix)&&Item>0)return Remedy.MakeItem;
                return Remedy.Inspect;
            }
        }
    }

    internal static class DiagnosticClosedLoop {
        internal const double GridThreshold=.98;
        internal const int MinuteTicks=3600;

        // PowerSystem.GameTick (0.10.35) stores required and export separately
        // and counts both in served, including discharges. Values are joules/tick.
        // Surplus from another disconnected grid cannot cancel a deficit.
        internal static double MissingJoules(PowerNetwork net){
            if(net==null||!(net.consumerRatio>=0&&net.consumerRatio<GridThreshold)||net.energyServed<0)return 0;
            return Math.Max(0,net.energyRequired+(double)net.energyExport-net.energyServed);
        }
        internal static Diagnosis Grid(PowerSystem system){
            Diagnosis result=null;
            foreach(var step in ReadGrid(system,d=>result=d)){}
            return result;
        }
        internal static IEnumerable<int> ReadGrid(PowerSystem system,System.Action<Diagnosis> publish){
            if(system==null||system.netPool==null){publish(null);yield break;}
            double missing=0,lowest=1;
            int n=0;
            for(int i=1;i<Math.Min(system.netCursor,system.netPool.Length);i++){
                if((i&31)==1)yield return 0;
                var net=system.netPool[i];
                if(net==null||net.id!=i)continue;
                double gap=MissingJoules(net);
                if(gap<=0)continue;
                lowest=Math.Min(lowest,net.consumerRatio);missing+=gap;n++;
            }
            publish(n==0?null:new Diagnosis(Fault.Grid,0,0,n,missing*60/1000000,(n>1?"最低满足率 ":"满足率 ")+lowest.ToString("P1")));
        }

        // AssemblerComponent.InternalUpdate and LabComponent.InternalUpdateAssemble
        // only block a completed batch. The mere presence of inventory is normal.
        internal static int BlockedProduct(RecipeExecuteData recipe,int[] stock,int time,ERecipeType type,int labSpeed=0){
            if(recipe==null||stock==null||recipe.products==null||recipe.productCounts==null||
               recipe.timeSpend<=0||time<recipe.timeSpend)return 0;
            int n=Math.Min(stock.Length,Math.Min(recipe.products.Length,recipe.productCounts.Length));
            for(int i=0;i<n;i++){
                int batch=recipe.productCounts[i];
                if(batch<=0)continue;
                bool full=type==ERecipeType.Research?stock[i]+batch>10*Math.Max(1,(labSpeed+9999)/10000):
                    type==ERecipeType.Smelt?stock[i]+batch>100:stock[i]>batch*(type==ERecipeType.Assemble?9:19);
                if(full)return recipe.products[i];
            }
            return 0;
        }

        // InternalUpdateResearch needs enough points for a hash, not an entire cube.
        internal static IEnumerable<int> MissingMatrices(int[] ids,int[] points,int[] served){
            if(ids==null||points==null||served==null)yield break;
            int n=Math.Min(ids.Length,Math.Min(points.Length,served.Length));
            for(int j=0;j<n;j++)
                if(ids[j]>0&&points[j]>0&&served[j]<points[j])yield return ids[j];
        }

        internal static IEnumerable<Diagnosis> Station(StationComponent s,HashSet<int> senders,HashSet<int> remote){
            if(s==null||s.isCollector||s.isVeinCollector||s.storage==null)yield break;
            bool warp=false;
            foreach(var bin in s.storage){
                if(bin.itemId<=0)continue;
                if(s.isStellar&&bin.remoteLogic!=ELogisticStorage.None)warp=true;
                if(bin.count>0)continue;
                if(bin.localLogic==ELogisticStorage.Demand&&s.idleDroneCount+s.workDroneCount==0&&!senders.Contains(bin.itemId))
                    yield return new Diagnosis(Fault.Drone,s.entityId,bin.itemId,1);
                if(s.isStellar&&bin.remoteLogic==ELogisticStorage.Demand&&s.idleShipCount+s.workShipCount==0&&!remote.Contains(bin.itemId))
                    yield return new Diagnosis(Fault.Vessel,s.entityId,bin.itemId,1);
            }
            if(warp&&s.warperNecessary&&s.warperCount<=0)
                yield return new Diagnosis(Fault.Warper,s.entityId,GameIds.SpaceWarper,1);
        }

        // Planet totals include every line. Use them as a top-up reference,
        // never as proof of a particular line's output or a broken belt.
        internal static Diagnosis Input(Fault kind,int entity,int item,int count,
            double made,double used,double nominalGap,double projectedGap){
            if(used>made)return new Diagnosis(kind,entity,item,count,used-made,"本星差");
            if(nominalGap>0)return new Diagnosis(kind,entity,item,count,nominalGap,"全开时缺");
            if(projectedGap>0)return new Diagnosis(kind,entity,item,count,projectedGap,"估计缺");
            return new Diagnosis(kind,entity,item,count);
        }
        internal static Diagnosis Primary(IEnumerable<Diagnosis> symptoms){
            return symptoms.Where(s=>s!=null&&s.Kind!=Fault.Other).OrderBy(s=>s.Kind)
                .ThenByDescending(s=>s.Count).ThenByDescending(s=>s.Amount)
                .ThenBy(s=>s.Item).ThenBy(s=>s.Entity).FirstOrDefault();
        }
        internal static double Deviation(double actual,double target){
            return target>0?(actual-target)/target:0;
        }
    }
}
