using System;
using System.Linq;
namespace FactoryCompass {
    // All public rates use items per minute. Stack input counts grabs, stack
    // output counts items per belt slot. These are independent research fields.
    internal static class ArmTransport {
        internal static int Span(BlueprintBuilding arm){
            int span=arm.parameters!=null&&arm.parameters.Length>0?arm.parameters[0]:1;
            return Math.Min(3,Math.Max(1,span));
        }
        internal static double Belt(int id){return id==GameIds.BeltI?360:id==GameIds.BeltII?720:1800;}
        internal static int Layers(Stock stock,int arm){
            return arm==GameIds.PileSorter?Math.Min(4,Math.Max(1,stock.StackOutput)):1;
        }
        internal static double Rate(Stock stock,BlueprintBuilding arm){
            return Rate(stock,arm.itemId,Span(arm),arm.outputObj!=null&&Stock.Belts.Contains(arm.outputObj.itemId));
        }
        internal static double Rate(Stock stock,int id,int span,bool ontoBelt=false){
            // Half-trip times read from the four LDB prefabs at 100% power.
            int travel;
            switch(id){
                case GameIds.SorterI:travel=20;break;
                case GameIds.SorterII:travel=10;break;
                case GameIds.SorterIII:travel=5;break;
                case GameIds.PileSorter:travel=3;break;
                default:throw new ArgumentException("不是分拣器");
            }
            // The native bidirectional update transfers up to two items per
            // tick from ordinary inventory. Actual belt slots are limited below.
            if(id==GameIds.PileSorter&&stock.Bidirectional)return 2*3600;
            int grabs=id==GameIds.PileSorter?Math.Max(1,Math.Min(4,stock.StackInput)):
                id==GameIds.SorterIII?Math.Max(1,Math.Min(8,stock.LegacyStack)):1;
            int drops=ontoBelt?(grabs+Layers(stock,id)-1)/Layers(stock,id):grabs;
            // First pickup/drop is part of the trip. Additional pickup and
            // insertion operations each cost a game tick at sustained load.
            int ticks=2*travel*Math.Max(1,Math.Min(3,span))+(grabs-1)+(drops-1);
            return 3600.0*grabs/ticks;
        }
    }
}
