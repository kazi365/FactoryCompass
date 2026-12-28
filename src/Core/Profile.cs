using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        static int MaxStationStack(){return World.Playing?Math.Max(1,Math.Min(4,GameMain.history.stationPilerLevel)):4;}
        void ConfigureLine(Stock s){
            s.SelfSpray=lineUi.CoatFeed&&planner.Spray!=0;
            s.Dock=lineUi.StationMode;s.DockSide=lineUi.StationMode==0?0:lineUi.DockSide;s.Trade=new Dictionary<int,int>(lineUi.Trades);
            // Without towers the plan stays on belts anyway.
            s.Closed=lineUi.ClosedLine&&(s.Unlocked(GameIds.PLS)||s.Unlocked(GameIds.ILS));
            // An automatic plan may use towers as well. They send out the
            // stacks that the research allows.
            s.AutoStationStack=true;s.StationStack=World.Playing?MaxStationStack():1;
            // Ships between stars burn warpers. Outside a save the plan is one
            // for late research.
            s.DockWarper=lineUi.StationMode==2&&(!World.Playing||GameMain.history.logisticShipWarpDrive&&World.Item(GameIds.SpaceWarper));
            // A previous winning recipe must not become the next search constraint.
            s.Fractionate=false;s.LoopRecipe=0;
        }
    }
}
