using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        void ResetFactory(){
            lineUi.LineSpec=new PlanSpec();
            lineUi.FactoryMode=false;lineUi.LineBelt=lineUi.LineArm=lineUi.LineOutlet=lineUi.LineRouting=lineUi.LineGrid=lineUi.LineSpray=lineUi.LabCap=lineUi.PlanVariant=0;lineUi.LineGrade=3;
            lineUi.LockedUnits=new Dictionary<int,int>();lineUi.LockedRecipes=new Dictionary<int,int>();
        }
        static int StorageDepth(){return World.Playing?Math.Max(1,GameMain.history.storageLevel):2;}
        static int LabDepth(){return World.Playing?Math.Min(LayoutLimits.LabLevels,Math.Max(1,GameMain.history.labLevel)):3;}
        void ConfigureFactory(Stock s){
            s.BeltTier=lineUi.LineBelt;s.ArmTier=lineUi.LineArm;s.Grid=Stock.AvailableGrid(lineUi.LineGrid,s.Unlocked(GameIds.TeslaTower),s.Unlocked(GameIds.SatelliteSubstation));s.Routing=lineUi.LineRouting;s.Outlet=lineUi.LineOutlet;
            s.Factory=lineUi.FactoryMode;s.Single=lineUi.FactoryMode&&!mallUi.Refill;s.Grade=lineUi.LineGrade;s.Doses=LDB.items.Select(GameIds.Proliferator(lineUi.LineGrade)).HpMax;s.Spray=lineUi.LineSpray;s.RecipeIds=lineUi.LockedRecipes;s.MachineIds=lineUi.LockedUnits;
            if(s.Single){
                if(lineUi.LineSpec.Matrix)s.RowPolicy=5;
                s.Weights=CurrentWeights;
                if(lineUi.LineSpec.Ports.Count!=0){
                    s.Inlets=new InletPolicy(lineUi.LineSpec.Ports,lineUi.LineSpec.DeliveryMetres);
                    s.ExternalSender=lineUi.LineSpec.SenderDispatch;
                }
                s.AirBridge=lineUi.LineSpec.AirBridge&&allowCouriers.Value&&s.CanDeliver;
                s.CourierMaxAngle=World.Playing?GameMain.history.dispenserDeliveryMaxAngle:0;
                s.SprayRecipes=lineUi.LineSpec.SprayRecipes;s.KeepOrder=lineUi.LineSpec.KeepOrder;
                s.KeepLanes=lineUi.LineSpec.KeepLanes;s.MixedBelts=lineUi.LineSpec.MixedBelts;
                s.Narrow=lineUi.LineSpec.Narrow;s.SelfSpray=lineUi.LineSpec.SelfSpray;s.Closed=lineUi.LineSpec.Closed;
                s.Dock=lineUi.LineSpec.Dock;s.DockSide=lineUi.LineSpec.DockSide;s.StationStack=Math.Min(MaxStationStack(),Math.Max(1,lineUi.LineSpec.DockStack));s.DockWarper=lineUi.LineSpec.DockWarper;s.Fractionate=lineUi.LineSpec.Fractionate;s.LoopRecipe=lineUi.LineSpec.LoopRecipe;s.Trade=lineUi.LineSpec.Trade;s.Cluster=lineUi.LineSpec.Cluster;s.Reverse=lineUi.LineSpec.Reverse;
                // A closed plan saved without a tower type is one on belts alone.
                if(s.Closed&&s.Dock==0&&s.Inlets==null&&!planner.UsesStationItems(mallUi.Basket.Keys.First())){
                    var known=s.Unlocked;
                    s.Unlocked=item=>item!=GameIds.PLS&&item!=GameIds.ILS&&known(item);
                }
                s.RowSpan=lineUi.LineSpec.RowSpan;s.SiteWidth=lineUi.LineSpec.SiteWidth;s.SiteHeight=lineUi.LineSpec.SiteHeight;
            }
            s.LabDepth=lineUi.LabCap>0?Math.Min(lineUi.LabCap,LabDepth()):LabDepth();s.BoxDepth=StorageDepth();
            s.Variant=lineUi.PlanVariant;s.Pattern=item=>item;
            if(!s.Single&&s.Variant>=10)s.LabDepth=1;
            int point=LDB.items.Select(GameIds.Proliferator(lineUi.LineGrade)).Ability;
            s.Bonus=Cargo.incTableMilli[point];s.Acc=Cargo.accTableMilli[point];s.Power=Cargo.powerTableRatio[point];
        }
        // One line per setting: name, what it does, and the control.
        void FactorySettings(int y){
            var other=mallUi.Choices.FirstOrDefault(q=>q!=sheets &&
                (q.ModulesBeforePlacement==sheets || sheets!=null&&sheets.ModulesBeforePlacement==q));
            Action<string,string,Action<RectTransform>> setting=(name,note,control)=>{
                var row=Round(body,24,y,856,56,Panel,8);
                Label(row,name,18,7,440,22,14,Ice);
                Label(row,note,18,29,560,20,12,Mute);
                control(row);y+=62;
            };
            if(sheets!=null&&other!=null){
                setting("现在是 "+sheets.Level.Count+" 张","可以"+PageSwitchHint(sheets,other),row=>
                    ButtonAt(row,(other.ReducedPages?"合成 ":"分成 ")+other.Level.Count+" 张",650,11,192,34,()=>{
                        if(!CanSelectPages(other,lineUi.ActiveStock))return;
                        int product=mallUi.Basket.Keys.First();
                        RememberPages(product,TargetFor(product,false),other);
                        if(alternativePageStock!=null){
                            var prior=lineUi.ActiveStock;
                            lineUi.ActiveStock=alternativePageStock;
                            alternativePageStock=prior;
                        }
                        sheets=other;stagePage=0;Dirty();
                    },0,14));
            }
            if(lineUi.LineSpray!=0)Label(body,"喷涂 "+World.Name(GameIds.Proliferator(lineUi.LineGrade))+"，"+sprayNames[lineUi.LineSpray]+"。按图里的药带或物流塔送增产剂。",28,y+2,848,24,12,Mute);
        }
        void ApplyGrade(int grade){
            lineUi.CalcGrade=grade;int p=LDB.items.Select(GameIds.Proliferator(grade)).Ability;
            planner.Bonus=Cargo.incTableMilli[p];planner.Acc=Cargo.accTableMilli[p];planner.Power=Cargo.powerTableRatio[p];Dirty();
        }
    }
}
