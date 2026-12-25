using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // Only one internal supply/demand pair on the same page. Neither the
    // relative position of separate pastes nor competition from the player's
    // existing delivery network can be inferred from a recipe.
    internal sealed class CourierRoute {
        internal int Leg,Fleet;
        internal double MW;
        internal static CourierRoute Size(Stock s,double cells,double rate){
            if(!s.CanDeliver||!s.Unlocked(GameIds.Dispenser)||!s.Unlocked(GameIds.SmallStorage)||
                !s.Unlocked(GameIds.LogisticsBot)||!(s.CourierSpeed>0)||s.Carry<1||
                !(cells>=20&&rate>0&&rate<=24))return null;
            // 0.36 degrees per cell at the equator. Use a larger arc to
            // allow for latitude, elevation and the centre of the depot.
            const double metresPerCell=1.5;
            double metres=cells*metresPerCell;
            if(!(metres/200*180/Math.PI<=s.CourierMaxAngle))return null;
            int leg=(int)Math.Ceiling(metres/s.CourierSpeed)+1;
            // Never require a full load for the low-flow guarantee. Reserve
            // 25% extra round trips even if each flight carries just one item.
            int fleet=(int)Math.Ceiling(1.25*rate*2*leg/60);
            if(fleet<1||fleet>10)return null;
            double energy=DispenserComponent.courierEnergyTakeOff+
                2*metres*DispenserComponent.courierEnergyPerMeter;
            return new CourierRoute{Leg=leg,Fleet=fleet,MW=energy*rate/60/1e6};
        }
    }

    internal sealed partial class Layout {
        void TryCourier(){
            if(s.Dock!=0||s.IntegratedMall||s.Cluster||ink||!s.CanDeliver)return;
            // Dedicated single-machine faces. A shared ingredient, return,
            // packed lane or coater must remain on its original belt.
            var links=paths.Where(p=>!p.Trunk&&!p.Stacked&&!p.Byproduct&&!p.Finish&&!p.External&&
                p.Sources.Count==1&&p.Sinks.Count==1&&p.Sinks[0].Twin==null&&!p.Sinks[0].Spray)
                .OrderByDescending(p=>Math.Abs(p.Sources[0].Row.Y-p.Sinks[0].Row.Y)).ToArray();
            foreach(var link in links){
                var a=link.Sources[0].Row;var b=link.Sinks[0].Row;
                if(a.N.Kind>1||b.N.Kind>1||a.Units.Count!=1||b.Units.Count!=1||
                    a.N.Recipe.Out.Length!=1||b.N.Recipe.Out.Length!=1||
                    paths.Count(p=>p.Id==link.Id)!=1||Math.Abs(link.Rate-a.N.Rate)>1e-6)continue;
                var trip=CourierRoute.Size(s,Math.Abs(a.Y-b.Y),link.Rate);
                if(trip==null)continue;
                var source=Store(3,a.Y,link.Id,false,true);
                var target=Store(3,b.Y,link.Id,true,true);
                foreach(var depot in parts.Where(d=>d.itemId==GameIds.Dispenser)){
                    // Disable player delivery and automatic replenishment.
                    // The number of couriers belongs in the bill, not slot 3.
                    depot.parameters[0]=depot.parameters[3]=0;
                }
                Arm(new End(a.Units[0],1,0),new End(source,3,0),link.Id);
                Arm(new End(target,3,0),new End(b.Units[0],1,0),link.Id);
                if(parts.Skip(parts.Count-2).Any(arm=>ArmTransport.Rate(s,arm)<link.Rate))
                    throw new InvalidOperationException("配送箱分拣器运力不足");
                s.Take(new[]{GameIds.LogisticsBot},trip.Fleet);
                one.Dispatch.Add(link.Id);
                one.Couriers=trip.Fleet;
                one.CourierMW=trip.MW;
                one.Power+=trip.MW;
                one.Flights.Add(s.Name(link.Id)+"供货箱放 "+trip.Fleet+" 架运输机，避免同料串线。");
                a.Positions.Remove(link.Sources[0]);b.Positions.Remove(link.Sinks[0]);
                paths.Remove(link);
                return;
            }
        }
    }

    public sealed partial class ChainSheets {
        internal double CourierMW;

        sealed class CourierTrip {
            readonly Buffer from,to;
            readonly int leg,carry;
            readonly int[] arrival,cargo;
            int reserved;
            internal CourierTrip(Buffer source,Buffer target,int count,int seconds,int max){
                from=source;to=target;leg=seconds;carry=max;
                arrival=new int[count];cargo=new int[count];
            }
            // The demand chest reserves space for loads in flight. Couriers
            // cannot take another consignment before their return journey.
            internal void Tick(int second){
                for(int i=0;i<cargo.Length;i++){
                    if(cargo[i]>0&&second>=arrival[i]){
                        to.Qty+=cargo[i];reserved-=cargo[i];cargo[i]=0;
                    }
                    if(arrival[i]>0&&second<arrival[i]+leg)continue;
                    int n=(int)Math.Floor(Math.Min(carry,Math.Min(from.Qty,to.Room-to.Qty-reserved))+1e-8);
                    if(n<=0)continue;
                    from.Qty=Math.Max(0,from.Qty-n);reserved+=n;
                    cargo[i]=n;arrival[i]=second+leg;
                }
            }
        }

        CourierTrip PrepareCourier(BlueprintBuilding[] parts,Dictionary<int,Buffer> lines,Stock s,SupplyChain plan,
            int available=int.MaxValue){
            var depots=parts.Where(d=>d.itemId==GameIds.Dispenser).ToArray();
            if(depots.Length!=2||depots.Any(d=>d.parameters==null||d.parameters.Length<4||
                d.parameters[0]!=0||d.parameters[3]!=0||d.inputObj==null||d.inputObj.itemId!=GameIds.SmallStorage||
                d.inputObj.parameters[10]!=d.filterId||!lines.ContainsKey(d.inputObj.index)))
                throw new InvalidDataException("配送器与储箱配置不完整");
            var from=depots.FirstOrDefault(d=>d.parameters[1]==1);
            var to=depots.FirstOrDefault(d=>d.parameters[1]==2);
            if(from==null||to==null||from.filterId!=to.filterId||!Dispatch.Contains(from.filterId))
                throw new InvalidDataException("配送器供需未配对");
            int id=from.filterId;
            double dx=from.localOffset_x-to.localOffset_x,dy=from.localOffset_y-to.localOffset_y;
            var trip=CourierRoute.Size(s,Math.Sqrt(dx*dx+dy*dy),plan.Nodes[id].Rate);
            if(trip==null||Couriers<trip.Fleet||BillCount(GameIds.LogisticsBot)<Couriers||
                Couriers>10||from.parameters[2]*60.0<trip.MW*1e6)
                throw new InvalidOperationException("配送器航程、运力或充电功率不足");
            foreach(var d in depots){
                if(!parts.Any(p=>{
                    if(p.itemId!=GameIds.TeslaTower&&p.itemId!=GameIds.SatelliteSubstation)return false;
                    double x=p.localOffset_x-d.localOffset_x,y=p.localOffset_y-d.localOffset_y;
                    double r=p.itemId==GameIds.TeslaTower?Layout.PoleReach:Layout.SatelliteReach;
                    return x*x+y*y<=r*r;
                }))throw new InvalidDataException("配送器缺少电网覆盖");
            }
            // Validate the planned installation before applying a temporary shortage.
            return new CourierTrip(lines[from.inputObj.index],lines[to.inputObj.index],Math.Min(Couriers,available),trip.Leg,s.Carry);
        }
    }
}
