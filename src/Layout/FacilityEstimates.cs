using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        readonly FacilityProfile facilityProfile;
        public ChainSheets():this(FacilityProfile.Preview){}
        internal ChainSheets(FacilityProfile profile){facilityProfile=profile??FacilityProfile.Preview;}
        FacilityReport facilities;
        // Inspect rebuilds Bill after each editor replacement (including undo).
        // Defer scanning to display time so discarded candidates pay no cost.
        internal FacilityReport Facilities {
            get{
                if(facilities==null||facilities.Bill!=Layouts.Bill||facilities.Pages!=Layouts.Pages.Count)
                    facilities=new FacilityReport(Layouts,facilityProfile,CourierMW);
                return facilities;
            }
        }
        public double AuxiliaryMW {get{return Facilities.AuxiliaryMW;}}
        public double TotalMW {get{return Power+AuxiliaryMW;}}
    }
    // Frozen by Snapshot on the game thread. Standalone fixtures have no LDB.
    internal sealed class FacilityProfile {
        internal static readonly FacilityProfile Preview=new FacilityProfile();
        internal readonly double DroneSpeed,ShipSpeed,WarpSpeed;
        internal readonly int DroneCarry,ShipCarry;
        internal readonly int LocalBays,StellarBays,ShipBays;
        internal readonly bool WarpDrive;
        readonly Dictionary<int,double> power;

        // ModeConfig starting speeds (m/s) and loads. Offline power defaults
        // are estimates in MW. In game the actual prefabs override them.
        internal FacilityProfile(double droneSpeed=8,int droneCarry=25,double shipSpeed=400,
            double warpSpeed=400000,int shipCarry=200,bool warpDrive=false,
            IDictionary<int,double> ratings=null,int localBays=50,int stellarBays=100,int shipBays=10){
            DroneSpeed=droneSpeed;DroneCarry=droneCarry;ShipSpeed=shipSpeed;
            WarpSpeed=warpSpeed;ShipCarry=shipCarry;WarpDrive=warpDrive;
            LocalBays=localBays;StellarBays=stellarBays;ShipBays=shipBays;
            power=new Dictionary<int,double>{
                {GameIds.SorterI,.018},{GameIds.SorterII,.036},{GameIds.SorterIII,.072},
                {GameIds.PileSorter,.144},{GameIds.SprayCoater,.09},{GameIds.Piler,.144},
                {GameIds.Dispenser,.27},{GameIds.PLS,6},{GameIds.ILS,60}
            };
            if(ratings!=null)foreach(var r in ratings)
                if(power.ContainsKey(r.Key)&&r.Value>=0&&r.Value<double.PositiveInfinity)power[r.Key]=r.Value;
        }
        internal void WriteKey(BinaryWriter writer){
            writer.Write(DroneSpeed);writer.Write(DroneCarry);writer.Write(ShipSpeed);
            writer.Write(WarpSpeed);writer.Write(ShipCarry);writer.Write(WarpDrive);
            writer.Write(LocalBays);writer.Write(StellarBays);writer.Write(ShipBays);
            writer.Write(power.Count);
            foreach(var p in power.OrderBy(t=>t.Key)){writer.Write(p.Key);writer.Write(p.Value);}
        }
        internal double Draw(BlueprintBuilding b){
            double value;
            if(!power.TryGetValue(b.itemId,out value))return 0;
            // BuildingParameters applies this J/tick limit instead of the
            // prefab rating. Count charging at its ceiling once, not twice.
            int offset=Layout.Tower(b.itemId)?320:b.itemId==GameIds.Dispenser?2:-1;
            return offset>=0&&b.parameters!=null&&b.parameters.Length>offset&&b.parameters[offset]>0
                ?b.parameters[offset]*60.0/1000000:value;
        }
    }

    internal sealed class TowerEstimate {
        internal readonly int Page,Number,Item;
        internal readonly List<string> Busy=new List<string>();
        internal double Local,Remote,WarperRate;
        // Drones: for a flight around a quarter of the planet, whatever the
        // shape of the plan. The choice between plans keeps to that. Crew is
        // what the player is told, by the distances of this very sheet.
        internal int Drones,Ships5,Ships10,Crew;
        internal bool MissingWarper,NoWarp,NoDrone,OverBays;
        internal bool Warning { get{return Busy.Count>0||MissingWarper||NoWarp||NoDrone||OverBays;} }
        internal TowerEstimate(int page,int number,BlueprintBuilding t){
            Page=page;Number=number;Item=t.itemId;
            var a=t.parameters;
            if(a==null||a.Length<30)return;
            bool remote=false,reserved=false;
            for(int i=0;i<(Item==GameIds.ILS?5:4);i++){
                int j=i*6;
                if(a[j]<=0)continue;
                if(a[j+2]!=0&&Item==GameIds.ILS)remote=true;
                if(a[j]==GameIds.SpaceWarper)reserved=true;
            }
            // Or a belt brings them from the next tower.
            for(int port=0;port<12&&193+4*port<a.Length;port++)
                if(a[192+4*port]==2&&a[193+4*port]==Layout.WarperStore)reserved=true;
            MissingWarper=remote&&!reserved;
        }
        internal void Port(BlueprintBuilding t,BlueprintBuilding b,bool leaving,double rate,int layers){
            int port=leaving?b.inputFromSlot:b.outputToSlot;
            var a=t.parameters;
            if(port<0||port>11||a==null||a.Length<=193+4*port)return;
            int slot=a[193+4*port]-1;
            if(slot<0||slot>=(Item==GameIds.ILS?5:4))return;
            // Both settings enabled means two alternative full-load budgets.
            if(a[6*slot+1]!=0)Local+=rate;
            if(Item==GameIds.ILS&&a[6*slot+2]!=0)Remote+=rate;
            double limit=ArmTransport.Belt(b.itemId)*layers;
            if(rate>.9*limit)Busy.Add((leaving?"出":"入")+(port+1));
        }
        static int Fleet(double rate,double seconds,int load){
            return (int)Math.Min(int.MaxValue,Math.Ceiling(rate/60*seconds/load));
        }
        // 90 degrees over a 200 m planet. Allow 2 s at each end for docking.
        // For ships reserve 0.1 AU at each end of each leg for sublight flight.
        internal static double RoundTrip(FacilityProfile p,double ly){
            double sail=.2*GalaxyData.AU;
            return 2*(sail/p.ShipSpeed+(ly*GalaxyData.LY-sail)/p.WarpSpeed+2);
        }
        internal void Size(FacilityProfile p){
            if(Local>0){
                NoDrone=!(p.DroneSpeed>0&&p.DroneCarry>0);
                if(!NoDrone)Drones=Fleet(Local,2*(100*Math.PI/p.DroneSpeed+2),p.DroneCarry);
                OverBays=Drones>(Item==GameIds.PLS?p.LocalBays:p.StellarBays);
            }
            if(Remote<=0)return;
            NoWarp=!p.WarpDrive||!(p.ShipSpeed>0&&p.WarpSpeed>0&&p.ShipCarry>0);
            if(NoWarp)return;
            Ships5=Fleet(Remote,RoundTrip(p,5),p.ShipCarry);
            Ships10=Fleet(Remote,RoundTrip(p,10),p.ShipCarry);
            WarperRate=2*Remote/p.ShipCarry;
            OverBays|=Ships10>p.ShipBays;
        }
    }

    internal sealed class FacilityReport {
        internal readonly Dictionary<int,int> Bill;
        internal readonly int Pages;
        internal readonly FacilityProfile Profile;
        internal readonly List<TowerEstimate> Towers=new List<TowerEstimate>();
        internal readonly int Warnings;
        readonly Draft drawn;
        bool staffed;
        internal double SorterMW,CoaterMW,PilerMW,DispenserMW,TowerMW;
        internal double AuxiliaryMW {get{return SorterMW+CoaterMW+PilerMW+DispenserMW+TowerMW;}}
        internal FacilityReport(Draft layout,FacilityProfile profile,double includedCourierMW=0){
            Bill=layout.Bill;Pages=layout.Pages.Count;Profile=profile;drawn=layout;
            for(int i=0;i<Pages;i++)
                Page(layout.Pages[i].buildings,i+1,i<layout.Strips.Count?layout.Strips[i]:null);
            // The legacy Power metric already pays for flight energy on
            // a courier shortcut. Count only the remaining charging headroom.
            DispenserMW=Math.Max(0,DispenserMW-includedCourierMW);
            Warnings=Towers.Count(t=>t.Warning);
        }
        // Only for the plan that is shown, not for every candidate.
        internal List<TowerEstimate> Staffed(){
            if(staffed)return Towers;
            for(int i=0,n=0;i<Pages&&n<Towers.Count;i++){
                var parts=drawn.Pages[i].buildings;var row=i<drawn.Strips.Count?drawn.Strips[i]:null;
                var crews=TowerTrips.Crews(parts,Profile,row!=null&&row.Form==8?(Func<BlueprintBuilding,double>)(b=>PlantBalance.At(row.InputRates,b.parameters[0])):null);
                foreach(var b in parts){
                    if(!Layout.Tower(b.itemId))continue;
                    var t=Towers[n++];
                    crews.TryGetValue(b,out t.Crew);
                }
            }
            staffed=true;return Towers;
        }
        internal bool Crowded(TowerEstimate t){
            return t.Crew>(t.Item==GameIds.PLS?Profile.LocalBays:Profile.StellarBays)||t.Ships10>Profile.ShipBays;
        }
        internal bool Alert(TowerEstimate t){return t.Busy.Count>0||t.MissingWarper||t.NoWarp||t.NoDrone||Crowded(t);}
        void Page(BlueprintBuilding[] parts,int page,StripInfo row){
            var stations=new Dictionary<BlueprintBuilding,TowerEstimate>();
            bool piled=false;
            foreach(var b in parts){
                double mw=Profile.Draw(b);
                if(Layout.Tower(b.itemId)){
                    TowerMW+=mw;
                    var tower=new TowerEstimate(page,stations.Count+1,b);
                    stations.Add(b,tower);Towers.Add(tower);
                }
                else if(b.itemId==GameIds.SprayCoater)CoaterMW+=mw;
                else if(b.itemId==GameIds.Piler){PilerMW+=mw;piled=true;}
                else if(b.itemId==GameIds.Dispenser)DispenserMW+=mw;
                else SorterMW+=mw;
            }
            if(stations.Count==0)return;
            var upstream=piled?parts.Where(b=>b.outputObj!=null&&Stock.Belts.Contains(b.itemId))
                .ToLookup(b=>b.outputObj):null;
            foreach(var b in parts){
                if(!Stock.Belts.Contains(b.itemId)||b.parameters==null||b.parameters.Length<2)continue;
                bool leaving=b.inputObj!=null&&Layout.Tower(b.inputObj.itemId);
                var t=leaving?b.inputObj:b.outputObj;
                TowerEstimate tower;
                if(t==null||!stations.TryGetValue(t,out tower))continue;
                // Station stubs carry a rounded-up per-port rate. Batch shop
                // labels are quantities, so use their nominal import rates.
                double rate=row!=null&&row.Form==8?PlantBalance.At(row.InputRates,b.parameters[0]):b.parameters[1];
                int layers=1;
                if(leaving&&t.parameters!=null&&t.parameters.Length>328)
                    layers=Math.Max(1,Math.Min(4,t.parameters[328]));
                if(!leaving&&piled&&rate>.9*ArmTransport.Belt(b.itemId))layers=InboundLayers(b,upstream);
                tower.Port(t,b,leaving,rate,layers);
            }
            foreach(var tower in stations.Values)tower.Size(Profile);
        }
        // Outlets.Merge feeds a splitter from two pilers, optionally twice.
        // Trace the actual upstream links, never the tower's output stack setting.
        static int InboundLayers(BlueprintBuilding stub,ILookup<BlueprintBuilding,BlueprintBuilding> upstream){
            var seen=new HashSet<BlueprintBuilding>();
            int layers=1;
            // The generated merge trees are symmetric. Either input path
            // has the same number of pilers in series.
            for(var b=stub;b!=null&&seen.Add(b);){
                if(b.itemId==GameIds.Piler){layers*=2;if(layers==4)return layers;}
                if(b.inputObj!=null&&(b.inputObj.itemId==GameIds.Piler||b.inputObj.itemId==GameIds.Splitter))
                    b=b.inputObj;
                else b=upstream[b].FirstOrDefault();
            }
            return layers;
        }
    }
}
