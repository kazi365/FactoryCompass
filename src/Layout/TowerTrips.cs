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
        const double Away=250;
        // The game's slider moves in steps of 3 MW. A planetary tower takes
        // 6 to 60 MW, an interstellar one is set to 60 MW and takes 300.
        const int Step=50000,Low=100000,High=1000000;

        // Both ways, and 8 s to notice the demand and to load.
        internal static int Room(FacilityProfile drones,double rate,double metres,bool supply){
            double away=rate*(2*metres/Math.Max(1,drones.DroneSpeed)+8)/60;
            // A drone may bring more than there is room for, so what is under
            // way plus one load is enough. The exporting station must be able
            // to serve two consumers before the first drone returns. A small
            // flow never fills a drone: a store for full loads would only keep
            // scarce goods from the other consumers while the line starts.
            double load=Math.Min(away,Math.Max(1,drones.DroneCarry));
            return 100*Math.Min(50,Math.Max(1,(int)Math.Ceiling((away+(supply?2:1)*load)/100)));
        }

        sealed class Tower {
            internal BlueprintBuilding Part;
            internal readonly double[] Rate=new double[5];
        }
        // Reads the belts at the ports, so it can be repeated at any time,
        // and once more when modules have found their place on a joined sheet.
        internal static void Fit(IEnumerable<BlueprintBuilding> parts,FacilityProfile drones){
            var towers=new Dictionary<BlueprintBuilding,Tower>();
            foreach(var b in parts)if(Layout.Tower(b.itemId)&&b.parameters!=null&&b.parameters.Length>328)
                towers.Add(b,new Tower{Part=b});
            if(towers.Count==0)return;
            foreach(var b in parts){
                if(!Stock.IsBelt(b.itemId)||b.parameters==null||b.parameters.Length<2)continue;
                bool leaving=b.inputObj!=null&&Layout.Tower(b.inputObj.itemId);
                Tower t;var end=leaving?b.inputObj:b.outputObj;
                if(end==null||!towers.TryGetValue(end,out t))continue;
                int port=leaving?b.inputFromSlot:b.outputToSlot;
                int slot=port<0||port>11?-1:t.Part.parameters[193+4*port]-1;
                if(slot>=0&&slot<5)t.Rate[slot]+=b.parameters[1];
            }
            // Item and direction, with every tower that trades it.
            var ends=towers.Values.SelectMany(t=>Enumerable.Range(0,5).Where(i=>t.Part.parameters[6*i]>0)
                .Select(i=>new{Key=Tuple.Create(t.Part.parameters[6*i],t.Part.parameters[6*i+1]),t.Part})).ToLookup(x=>x.Key,x=>x.Part);
            foreach(var t in towers.Values){
                var a=t.Part.parameters;
                double fetch=0,send=0;
                bool slow=false;
                for(int i=0;i<5;i++){
                    int way=a[6*i+1];
                    if(a[6*i]<=0||way!=1&&way!=2||t.Rate[i]<=0)continue;
                    var others=ends[Tuple.Create(a[6*i],3-way)].ToList();
                    double metres=others.Count==0?Away:others.Average(o=>Metres(t.Part,o));
                    a[6*i+3]=Math.Max(a[6*i+3],Room(drones,t.Rate[i],metres,way==1));
                    double joule=t.Rate[i]/Math.Max(1,drones.DroneCarry)*(TripJoule+MetreJoule*metres);
                    if(way==2)fetch+=joule;else send+=joule;
                    slow|=way==1&&t.Rate[i]<.1*drones.DroneCarry;
                }
                // Drones leave with a tenth of a load, so that a young line
                // does not wait for a full one. Under way they still fill up.
                // Goods that need more than a minute for a tenth go at once,
                // with 1 %, the lowest setting: they would wait at every tower.
                a[326]=slow?1:10;
                // Most trips are paid by the tower that wants the goods: it
                // sends an empty drone as soon as the other side has some.
                bool local=t.Part.itemId==GameIds.PLS;
                int most=local?High:5*High,least=local?Low:High;
                if(local&&a[320]>=High)continue;
                double need=(1.25*fetch+.25*send)/3600;
                a[320]=Math.Max(least,(int)Math.Min(most,Step*Math.Ceiling(need/Step-1e-9)));
            }
        }
        static double Metres(BlueprintBuilding a,BlueprintBuilding b){
            double x=a.localOffset_x-b.localOffset_x,y=a.localOffset_y-b.localOffset_y;
            return Latitude.Row*Math.Sqrt(x*x+y*y);
        }
    }
}
