using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // An interstellar tower keeps the warpers of its ships apart from its five
    // slots, and a belt may fill that store (StationComponent.UpdateInputSlots,
    // needs[5], 0.10.35). So one tower of a bank can fetch warpers for its
    // neighbours, and they have all five slots for goods.
    public sealed partial class ChainSheets {
        bool pipedWarpers;
        // A tower is worth the belt that takes the warpers past it.
        int WarperBelt(ChainSheets next){
            return next.pipedWarpers&&!pipedWarpers?Math.Max(0,Docks-next.Docks)*40:0;
        }

        // The goods of a tower less go to the others. Fine as long as the ships
        // of the busiest one have no more to carry than before.
        bool NoBusier(FacilityReport next){
            var towers=Facilities.Towers;
            return next.Towers.Max(t=>t.Ships10)<=Math.Max(facilityProfile.ShipBays,towers.Max(t=>t.Ships10))&&
                next.Towers.Max(t=>t.Drones)<=Math.Max(facilityProfile.StellarBays,towers.Max(t=>t.Drones))&&
                next.Towers.Sum(t=>t.Busy.Count)<=towers.Sum(t=>t.Busy.Count)&&!next.Towers.Any(t=>t.MissingWarper);
        }

        // The finished line once more, with fewer towers. A bank with other
        // slots also routes otherwise, sometimes worse, so the search itself
        // never counts on it.
        internal ChainSheets ShareWarpers(AutoPlan model,Stock equipment,Func<bool> stop,ref int forecasts){
            if(!replay||pipedWarpers||!west||!Single||Modular||SpecialLine||Planar||IntegratedMall||Docks<3||
                equipment.Dock!=2||!equipment.DockWarper||!AutoPlan.Verified(this))return this;
            var choices=new List<ChainSheets>();
            foreach(int shelf in new[]{shelfMode,1,2,3,6,8}.Distinct()){
                if(stop())throw new OperationCanceledException();
                var stock=ReplayStock(equipment);
                stock.SharedWarpers=true;stock.Shelves=shelf;
                try{
                    var next=AssembleOne(model.Chain,stock,false,compactGrid,null,denseGrid,null,routePass,Area,Parts+40*Docks);
                    if(next.Docks<Docks&&FitsPage(next.Layouts.Pages[0],equipment)&&DominantLayout(next)&&next.Coaters==Coaters&&
                        NoBusier(next.Facilities))choices.Add(next);
                }
                catch(InvalidOperationException){}
                catch(InvalidDataException){}
            }
            int budget=2;
            return TryPolish(choices,model.Chain,equipment,stop,false,model,ref forecasts,ref budget);
        }
    }

    internal sealed partial class Layout {
        const int WarperSlot=4;
        // What a port says that fills the store of warpers.
        internal const int WarperStore=6;
        // The tower that passes warpers on to each one of the bank, null when
        // every tower fetches its own.
        int[] warperHubs;

        internal static bool WarperPort(BlueprintBuilding b){
            var t=b.outputObj;
            return t!=null&&t.itemId==GameIds.ILS&&Stock.IsBelt(b.itemId)&&b.outputToSlot>=0&&b.outputToSlot<12&&
                t.parameters!=null&&t.parameters.Length>193+4*b.outputToSlot&&t.parameters[193+4*b.outputToSlot]==WarperStore;
        }
        // Behind a tower are three free ports as long as its lanes leave on
        // the other sides. One serves the neighbour above, one that below.
        const int OpenLanes=9;

        // Fewer towers than `most`, or null. The lanes keep their order.
        List<List<TowerLane>> ShareWarpers(TowerLane[] lanes,int most){
            warperHubs=null;
            if(!s.SharedWarpers||!s.WestBank||s.IntegratedMall||s.Dock!=2||!s.DockWarper||most<3||lanes.Any(l=>l.Material==GameIds.SpaceWarper))return null;
            for(int n=2;n<most;n++)foreach(var hubs in Hubs(n)){
                var packs=new List<List<TowerLane>>();
                int next=0;
                for(int i=0;i<n&&next<lanes.Length;i++){
                    int slots=hubs[i]==i?WarperSlot:WarperSlot+1;
                    var pack=new List<TowerLane>();
                    var goods=new Dictionary<int,bool>();
                    for(;next<lanes.Length&&pack.Count<OpenLanes;next++){
                        bool output;var lane=lanes[next];
                        if(goods.TryGetValue(lane.Material,out output)?output!=lane.Return:goods.Count==slots)break;
                        goods[lane.Material]=lane.Return;pack.Add(lane);
                    }
                    packs.Add(pack);
                }
                if(next<lanes.Length||packs.Count<n)continue;
                warperHubs=hubs;
                return packs;
            }
            return null;
        }
        // Rows of two or three towers around the one with the warpers.
        static IEnumerable<int[]> Hubs(int count){
            foreach(var way in Rows(count,0))yield return way.ToArray();
        }
        static IEnumerable<IEnumerable<int>> Rows(int left,int from){
            if(left==0){yield return new int[0];yield break;}
            for(int size=Math.Min(3,left);size>0;size--)
                foreach(int hub in size==2?new[]{0,1}:new[]{size/2})
                    foreach(var rest in Rows(left-size,from+size))
                        yield return Enumerable.Repeat(from+hub,size).Concat(rest);
        }

        void LinkWarpers(BlueprintBuilding[] towers){
            if(warperHubs==null||warperHubs.Length!=towers.Length)return;
            for(int i=0;i<towers.Length;i++){
                if(warperHubs[i]==i)continue;
                BlueprintBuilding hub=towers[warperHubs[i]],to=towers[i];
                int x=(int)Math.Round(hub.localOffset_x),from=(int)Math.Round(hub.localOffset_y),end=(int)Math.Round(to.localOffset_y);
                int way=Math.Sign(end-from),port=way>0?3:5;
                double dx,dy;
                ExpectedPortOffset(port,out dx,out dy);
                var tip=Piece(s.Take(Stock.Belts),x+(float)dx,from+(float)dy,270);
                tip.inputToSlot=1;tip.inputObj=hub;tip.tempInputObjIdx=hub.index;tip.inputFromSlot=port;
                tip.parameters=new[]{GameIds.SpaceWarper,0};
                hub.parameters[192+4*port]=1;hub.parameters[193+4*port]=WarperSlot+1;
                // The port lies between two cells.
                var turn=FeedCell(null,x-3,from+way);
                Wire(tip,turn);tip=turn;
                for(int y=from+way;y!=end+way;y+=way)tip=FeedCell(tip,x-4,y);
                tip=FeedCell(tip,x-3,end);
                ExpectedPortOffset(4,out dx,out dy);
                var last=Piece(s.Take(Stock.Belts),x+(float)dx,end+(float)dy,90);
                last.inputToSlot=1;last.parameters=new[]{GameIds.SpaceWarper,0};
                Wire(tip,last);Wire(last,to,4);
                to.parameters[192+4*4]=2;to.parameters[193+4*4]=WarperStore;
            }
        }
    }
}
