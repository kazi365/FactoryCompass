using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        void ResetFactory(){
            lineUi.LineSpec=new PlanSpec();
            lineUi.FactoryMode=false;lineUi.LineBelt=lineUi.LineArm=lineUi.LineOutlet=lineUi.LineRouting=lineUi.LineGrid=lineUi.LineSpray=lineUi.LabCap=lineUi.PlanVariant=0;lineUi.LineGrade=3;lineUi.ExpandedTarget=0;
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
                s.Narrow=lineUi.LineSpec.Narrow;s.SelfSpray=lineUi.LineSpec.SelfSpray;
                s.Dock=lineUi.LineSpec.Dock;s.DockSide=lineUi.LineSpec.DockSide;s.StationStack=Math.Min(MaxStationStack(),Math.Max(1,lineUi.LineSpec.DockStack));s.DockWarper=lineUi.LineSpec.DockWarper;s.Fractionate=lineUi.LineSpec.Fractionate;s.LoopRecipe=lineUi.LineSpec.LoopRecipe;s.Trade=lineUi.LineSpec.Trade;s.Cluster=lineUi.LineSpec.Cluster;s.Reverse=lineUi.LineSpec.Reverse;
                s.RowSpan=lineUi.LineSpec.RowSpan;s.SiteWidth=lineUi.LineSpec.SiteWidth;s.SiteHeight=lineUi.LineSpec.SiteHeight;
            }
            s.LabDepth=lineUi.LabCap>0?Math.Min(lineUi.LabCap,LabDepth()):LabDepth();s.BoxDepth=StorageDepth();
            s.Variant=lineUi.PlanVariant;s.Pattern=PatternRank;
            if(!s.Single&&s.Variant>=10)s.LabDepth=1;
            int point=LDB.items.Select(GameIds.Proliferator(lineUi.LineGrade)).Ability;
            s.Bonus=Cargo.incTableMilli[point];s.Acc=Cargo.accTableMilli[point];s.Power=Cargo.powerTableRatio[point];
        }
        void FactorySettings(){
            int id=mallUi.Basket.Keys.First();
            double make=local==null?0:PlantBalance.At(local.Make,id);
            var row=Round(body,32,222,840,81,Panel,10);
            Label(row,canBorrow?"本星已有产能  "+Num(make)+" / 分":"进入存档后可按现有设备补缺",15,2,391,39,16,Blue);
            Label(row,lineUi.LineSpray==0?"设备随科技与库存选型，手选机型优先":World.Name(GameIds.Proliferator(lineUi.LineGrade))+" · "+sprayNames[lineUi.LineSpray]+"，按图中药带或物流塔供药",15,37,490,38,15,lineUi.LineSpray==0?Mute:Gold);
            bool labs=chain!=null&&chain.Steps.Any(n=>n.Kind==2);
            if(labs)ButtonAt(row,lineUi.LabCap==1?"研究站平铺":"研究站最多 "+LabDepth()+" 层",504,17,158,47,delegate{lineUi.LabCap=lineUi.LabCap==1?0:1;ComputePlan();},1,15);
            if(canBorrow&&!mallUi.Refill)ButtonAt(row,lineUi.ExpandedTarget>0?"恢复原目标":"只补缺口",677,17,145,47,delegate{
                if(lineUi.ExpandedTarget>0){mallUi.RateTargets[id]=lineUi.ExpandedTarget;lineUi.ExpandedTarget=0;ComputePlan(true);return;}
                var balance=ReadPlanet();
                double existing=PlantBalance.At(balance.Make,id);
                double target=TargetFor(id,false),delta=target-existing;
                if(delta<=0){Alert("现有设备名义产能已够，建议先检查供料、电网和堵塞。");return;}
                if(existing<=0){Alert("本星还没有同产物的设备。");return;}
                lineUi.ExpandedTarget=target;mallUi.RateTargets[id]=delta;borrowLocal=false;ComputePlan(true);
                Alert("已扣除本星满速产能 "+Num(existing)+" / 分。新增目标 "+delta+" / 分。");
            },1,16);
            if(sheets!=null){
                int steps=chain!=null?chain.Steps.Count():1;
                Label(body,steps+" 道工序    ·    "+FacilityPower(sheets),37,323,813,38,15,Blue);
                Label(body,"修改目标后会自动重新计算。",37,366,813,35,14,Mute);
            }
        }
        void ApplyGrade(int grade){
            lineUi.CalcGrade=grade;int p=LDB.items.Select(GameIds.Proliferator(grade)).Ability;
            planner.Bonus=Cargo.incTableMilli[p];planner.Acc=Cargo.accTableMilli[p];planner.Power=Cargo.powerTableRatio[p];Dirty();
        }
    }
}
