using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // What the drones ask of a logistics tower: room for the goods that are
    // on their way, and enough charge to pay for the trips.
    internal static class TowerTrips {
        // StationComponent.InternalTickLocal (0.10.35): a trip costs 0.8 MJ
        // plus 20 kJ for every metre, there and back.
        const double TripJoule=800000,MetreJoule=40000;
        // To a tower that is not on the same sheet.
        internal const double Away=250;
        // The game's slider moves in steps of 3 MW. A planetary tower takes
        // 6 to 60 MW, an interstellar one is set to 60 MW and takes 300.
        const int Step=50000,Low=100000,High=1000000;
        // Of what the largest customer on the sheet takes.
        const double SmallShare=.25;

        // Goods under way at any time. Both ways, and 8 s to notice the demand
        // and to load.
        internal static double Airborne(FacilityProfile drones,double rate,double metres){
            return rate*(2*metres/Math.Max(1,drones.DroneSpeed)+8)/60;
        }
        // Drones that keep so many full loads under way. Not all of them leave
        // full, so half as many again, and two to begin with. Simulated with
        // the game's own code (0.10.35), every order of the test flow makes as
        // much with these as with full towers.
        internal static int Crew(double loads){return (int)Math.Min(1000000,Math.Ceiling(1.5*loads+2-1e-9));}

        internal static int Room(FacilityProfile drones,double rate,double metres,bool supply){
            double away=Airborne(drones,rate,metres);
            // A drone may bring more than there is room for, so what is under
            // way plus one load is enough. The exporting station must be able
            // to serve two consumers before the first drone returns. A small
            // flow never fills a drone: a store for full loads would only keep
            // scarce goods from the other consumers while the line starts.
            double load=Math.Min(away,Math.Max(1,drones.DroneCarry));
            return 100*Math.Min(50,Math.Max(1,(int)Math.Ceiling((away+(supply?2:1)*load)/100)));
        }

        // Goods made on the same sheet. The game looks for a supplier tower by
        // tower, so the one with the lowest number takes all there is until its
        // slot is full: at 20 a minute a store of a hundred kept the others
        // waiting for five minutes, and again after every pause. A minute's
        // use and what is on its way is enough. Simulated with the game's own
        // code (0.10.35), towers built in either order.
        internal static int Hold(FacilityProfile drones,double rate,double metres){
            return Math.Max(20,10*(int)Math.Ceiling((Airborne(drones,rate,metres)+rate)/10-1e-9));
        }

        // Ships. Ten light years, as the panel sizes the fleet, or four times
        // the distance to the sun without the warp drive.
        const double Stars=10,Planets=4;
        static double Voyage(FacilityProfile ships){
            return ships.WarpDrive?TowerEstimate.RoundTrip(ships,Stars):2*(Planets*GalaxyData.AU/Math.Max(1,ships.ShipSpeed)+2);
        }
        // The slot of an interstellar tower without research, which adds more.
        const int Largest=10000;
        // What is used up while a ship is away, and its load on top. The other
        // side needs a load more, so that a ship never waits for the next.
        internal static int StarRoom(FacilityProfile ships,double rate,bool supply){
            double load=Math.Max(1,ships.ShipCarry);
            return (int)Math.Min(Largest,100*Math.Ceiling(Math.Max(1000,rate/60*Voyage(ships)+(supply?2:1)*load)/100-1e-9));
        }
        // StationComponent.CalcTripEnergyCost (0.10.35), there and back.
        static double VoyageJoule(FacilityProfile ships){
            double metres=ships.WarpDrive?Stars*GalaxyData.LY:Planets*GalaxyData.AU;
            return 6e6+30*metres+2e5*Math.Min(3000,Math.Min(ships.ShipSpeed,.03*metres+100))+(ships.WarpDrive?1e8:0);
        }

        sealed class Tower {
            internal BlueprintBuilding Part;
            internal readonly double[] Rate=new double[5];
        }
        // The towers of a sheet with the goods at their ports. `rate` replaces
        // the labels of belts, which count pieces in a shop.
        static List<Tower> Read(IEnumerable<BlueprintBuilding> parts,Func<BlueprintBuilding,double> rate){
            var towers=new Dictionary<BlueprintBuilding,Tower>();
            foreach(var b in parts)if(Layout.Tower(b.itemId)&&b.parameters!=null&&b.parameters.Length>328)
                towers.Add(b,new Tower{Part=b});
            if(towers.Count>0)foreach(var b in parts){
                if(!Stock.IsBelt(b.itemId)||b.parameters==null||b.parameters.Length<2)continue;
                bool leaving=b.inputObj!=null&&Layout.Tower(b.inputObj.itemId);
                Tower t;var end=leaving?b.inputObj:b.outputObj;
                if(end==null||!towers.TryGetValue(end,out t))continue;
                int port=leaving?b.inputFromSlot:b.outputToSlot;
                int slot=port<0||port>11?-1:t.Part.parameters[193+4*port]-1;
                if(slot>=0&&slot<5)t.Rate[slot]+=rate==null?b.parameters[1]:rate(b);
            }
            return towers.Values.ToList();
        }
        // Item and direction, with every tower that trades it.
        static ILookup<Tuple<int,int>,BlueprintBuilding> Ends(List<Tower> towers){
            return towers.SelectMany(t=>Enumerable.Range(0,5).Where(i=>t.Part.parameters[6*i]>0)
                .Select(i=>new{Key=Tuple.Create(t.Part.parameters[6*i],t.Part.parameters[6*i+1]),t.Part})).ToLookup(x=>x.Key,x=>x.Part);
        }
        static double Way(Tower t,int slot,ILookup<Tuple<int,int>,BlueprintBuilding> ends){
            var a=t.Part.parameters;
            var others=ends[Tuple.Create(a[6*slot],3-a[6*slot+1])].ToList();
            return others.Count==0?Away:others.Average(o=>Metres(t.Part,o));
        }
        // Drones for every tower of a sheet, the same count that the follow-up
        // of a building site asks for.
        internal static Dictionary<BlueprintBuilding,int> Crews(IEnumerable<BlueprintBuilding> parts,FacilityProfile drones,Func<BlueprintBuilding,double> rate=null){
            var towers=Read(parts,rate);var ends=Ends(towers);
            return towers.ToDictionary(t=>t.Part,t=>{
                double loads=0;bool flies=false;
                for(int i=0;i<5;i++){
                    int way=t.Part.parameters[6*i+1];
                    if(t.Part.parameters[6*i]<=0||way!=1&&way!=2)continue;
                    flies=true;
                    if(t.Rate[i]>0)loads+=Airborne(drones,t.Rate[i],Way(t,i,ends))/Math.Max(1,drones.DroneCarry);
                }
                return flies?Crew(loads):0;
            });
        }
        // Reads the belts at the ports, so it can be repeated at any time,
        // and once more when modules have found their place on a joined sheet.
        internal static void Fit(IEnumerable<BlueprintBuilding> parts,FacilityProfile drones){
            var towers=Read(parts,null);
            if(towers.Count==0)return;
            var ends=Ends(towers);
            var wanted=towers.SelectMany(t=>Enumerable.Range(0,5).Where(i=>t.Part.parameters[6*i]>0&&t.Part.parameters[6*i+1]==2&&t.Rate[i]>0)
                .Select(i=>new{Id=t.Part.parameters[6*i],Rate=t.Rate[i]})).ToLookup(x=>x.Id,x=>x.Rate);
            foreach(var t in towers){
                var a=t.Part.parameters;
                double fetch=0,send=0,least=1,most=0;
                for(int i=0;i<5;i++){
                    int way=a[6*i+1],star=t.Part.itemId==GameIds.ILS?a[6*i+2]:0;
                    if(a[6*i]<=0||t.Rate[i]<=0)continue;
                    if(star==1||star==2){
                        a[6*i+3]=StarRoom(drones,t.Rate[i],star==1);
                        double fuel=t.Rate[i]/Math.Max(1,drones.ShipCarry)*VoyageJoule(drones);
                        if(star==2)fetch+=fuel;else send+=fuel;
                    }
                    if(way!=1&&way!=2)continue;
                    double metres=Way(t,i,ends);
                    a[6*i+3]=Math.Max(a[6*i+3],Room(drones,t.Rate[i],metres,way==1));
                    if(way==2&&ends[Tuple.Create(a[6*i],1)].Any())
                        a[6*i+3]=Math.Min(a[6*i+3],Hold(drones,t.Rate[i],metres));
                    if(way==2&&ends[Tuple.Create(a[6*i],1)].Any()&&wanted[a[6*i]].Count()>1){
                        double share=t.Rate[i]/wanted[a[6*i]].Max();
                        least=Math.Min(least,share);most=Math.Max(most,share);
                    }
                    double joule=t.Rate[i]/Math.Max(1,drones.DroneCarry)*(TripJoule+MetreJoule*metres);
                    if(way==2)fetch+=joule;else send+=joule;
                }
                // Drones leave as soon as there is something to carry, with 1 %,
                // the lowest setting. A tenth of a load is more than a minute of
                // a small flow, and it would wait at every tower. A drone on its
                // way books a full load, so the largest customer of scarce goods
                // never let a small one near them. So the drones of a large
                // customer wait for a tenth of a load, unless the tower is
                // itself a small customer of something else.
                a[326]=least<SmallShare?1:Math.Max(1,(int)Math.Round(10*most));
                // Most trips are paid by the tower that wants the goods: it
                // sends an empty drone as soon as the other side has some.
                bool local=t.Part.itemId==GameIds.PLS;
                int high=local?High:5*High,low=local?Low:High;
                if(local&&a[320]>=High)continue;
                double need=(1.25*fetch+.25*send)/3600;
                a[320]=Math.Max(low,(int)Math.Min(high,Step*Math.Ceiling(need/Step-1e-9)));
            }
        }
        static double Metres(BlueprintBuilding a,BlueprintBuilding b){
            double x=a.localOffset_x-b.localOffset_x,y=a.localOffset_y-b.localOffset_y;
            return Latitude.Row*Math.Sqrt(x*x+y*y);
        }
    }
}
