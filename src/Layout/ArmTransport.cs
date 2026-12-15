using System;
using System.Linq;
namespace FactoryCompass {
    // All public rates use items per minute. Stack input counts grabs, stack
    // output counts items per belt slot. These are independent research fields.
    internal static class ArmTransport {
        // A whole column shares the ground lab's ports and buffers. Reserve
        // the regular ports before spending spare ones on parallel sorters.
        internal static int LabHeight(Stock stock,Need stage,Machine machine){
            if(stage.Kind!=2||stock.LabDepth<=1||!Stock.Pools[2].Contains(machine.Id))return 1;
            var recipe=stage.Recipe;
            int arm=stock.Fresh().Take(Stock.Arms);
            int[] inputs=recipe.Qty.OrderByDescending(q=>q).ToArray();
            bool six=inputs.Length==6;
            int output=recipe.Amount(stage.Id);
            double cycles=machine.Speed*3600*stage.Speed/recipe.Ticks;
            for(int height=Math.Min(LayoutLimits.LabLevels,stock.LabDepth);height>1;height--){
                double made=height*cycles*stage.Gain*output;
                if(made>60*Math.Max(10,4*output)+1e-6)continue;
                // Six inputs occupy both faces and leave one lateral outlet.
                int north=3,south=3;
                int arms=(int)Math.Ceiling((made-1e-6)/Rate(stock,arm,1,true));
                if(six&&arms>1)continue;
                if(!six)south-=arms+recipe.Out.Length-1;
                bool fits=true;
                for(int j=0;j<inputs.Length;j++){
                    double demand=height*cycles*inputs[j];
                    int span=j<3?j+1:j-(six?2:1);
                    int required=(int)Math.Ceiling((demand-1e-6)/Rate(stock,arm,span));
                    if(j<3)north-=required;else south-=required;
                    if(north<0||south<0||demand>60*Math.Max(8,4*inputs[j])+1e-6){fits=false;break;}
                }
                if(fits)return height;
            }
            return 1;
        }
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
