using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        void ResetFactory(){
            lineUi.LineSpec=new PlanSpec();
            lineUi.FactoryMode=false;lineUi.LineBelt=lineUi.LineArm=lineUi.LineOutlet=lineUi.LineRouting=lineUi.LineGrid=lineUi.ExpandedTarget=lineUi.LineSpray=lineUi.LabCap=lineUi.PlanVariant=0;lineUi.LineGrade=3;
            lineUi.LockedUnits=new Dictionary<int,int>();lineUi.LockedRecipes=new Dictionary<int,int>();
        }
        static int StorageDepth(){return World.Playing?Math.Max(1,GameMain.history.storageLevel):2;}
        static int LabDepth(){return World.Playing?Math.Max(1,GameMain.history.labLevel):3;}
        void ConfigureFactory(Stock s){
            s.BeltTier=lineUi.LineBelt;s.ArmTier=lineUi.LineArm;s.Grid=Stock.AvailableGrid(lineUi.LineGrid,s.Unlocked(GameIds.TeslaTower),s.Unlocked(GameIds.SatelliteSubstation));s.Routing=lineUi.LineRouting;s.Outlet=lineUi.LineOutlet;
            s.Factory=lineUi.FactoryMode;s.Single=lineUi.FactoryMode&&!mallUi.Refill;s.Grade=lineUi.LineGrade;s.Doses=LDB.items.Select(GameIds.Proliferator(lineUi.LineGrade)).HpMax;s.Spray=lineUi.LineSpray;s.RecipeIds=lineUi.LockedRecipes;s.MachineIds=lineUi.LockedUnits;
            if(s.Single){
                s.Narrow=lineUi.LineSpec.Narrow;s.SelfSpray=lineUi.LineSpec.SelfSpray;
                s.Dock=lineUi.LineSpec.Dock;s.DockSide=lineUi.LineSpec.DockSide;s.StationStack=Math.Min(MaxStationStack(),Math.Max(1,lineUi.LineSpec.DockStack));s.DockWarper=lineUi.LineSpec.DockWarper;s.Fractionate=lineUi.LineSpec.Fractionate;s.LoopRecipe=lineUi.LineSpec.LoopRecipe;s.Trade=lineUi.LineSpec.Trade;s.Cluster=lineUi.LineSpec.Cluster;s.Reverse=lineUi.LineSpec.Reverse;
                s.RowSpan=lineUi.LineSpec.RowSpan;s.SiteWidth=lineUi.LineSpec.SiteWidth;s.SiteHeight=lineUi.LineSpec.SiteHeight;
            }
            s.LabDepth=lineUi.LabCap>0?Math.Min(lineUi.LabCap,LabDepth()):LabDepth();s.BoxDepth=StorageDepth();
            s.Variant=lineUi.PlanVariant;s.Pattern=PatternRank;
            if(s.Variant>=10)s.LabDepth=1;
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
            if(labs)ButtonAt(row,lineUi.LabCap==1?"研究站平铺":"研究站叠 "+LabDepth()+" 层",504,17,158,47,delegate{lineUi.LabCap=lineUi.LabCap==1?0:1;ComputePlan();},1,15);
            if(canBorrow&&!mallUi.Refill)ButtonAt(row,lineUi.ExpandedTarget>0?"恢复原目标":"只补缺口",677,17,145,47,delegate{
                if(lineUi.ExpandedTarget>0){mallUi.RateTargets[id]=lineUi.ExpandedTarget;lineUi.ExpandedTarget=0;ComputePlan(true);return;}
                var balance=ReadPlanet();
                double existing=PlantBalance.At(balance.Make,id);
                int target=TargetFor(id,false),delta=(int)Math.Ceiling(target-existing);
                if(delta<=0){Alert("现有设备名义产能已够，建议先检查供料、电网和堵塞。");return;}
                if(existing<=0){Alert("本星还没有同产物的设备。");return;}
                lineUi.ExpandedTarget=target;mallUi.RateTargets[id]=delta;borrowLocal=false;ComputePlan(true);
                Alert("已扣除本星满速产能 "+Num(existing)+" / 分。新增目标 "+delta+" / 分。");
            },1,16);
            if(sheets!=null){
                string reason=sheets.Constraints.FirstOrDefault();
                if(sheets.Trial!=null&&!mallUi.Refill&&sheets.Trial.Fulfilment<.99999)reason="试运行预计 "+Num(Math.Round(sheets.Trial.Rate[id],1))+" / 分。可用「比较方案 → 深度优选」找出货更快的排布。";
                bool special=sheets.IsFractionator||sheets.LoopRecipe>0||chain==null;
                Label(body,reason??(special?"分馏/自循环产线已锁定核心闭环，可直接查看施工图。":"在「工序与检查」中把已有零件改成外接。"),37,322,813,40,15,reason==null?Mute:Gold);
                int stepCount=chain!=null?chain.Steps.Count():1;
                int importCount=chain!=null?chain.Active.Count(x=>x.Import>0):sheets.Layouts.Strips[0].Feeds.Length;
                Label(body,stepCount+" 道工序    ·    "+sheets.Units.Values.Sum(x=>x.Count)+" 台    ·    "+Num(sheets.Power)+" MW    ·    "+importCount+" 种外接料",37,370,810,39,16,Ice);
            }
        }
        void ApplyGrade(int grade){
            lineUi.CalcGrade=grade;int p=LDB.items.Select(GameIds.Proliferator(grade)).Ability;
            planner.Bonus=Cargo.incTableMilli[p];planner.Acc=Cargo.accTableMilli[p];planner.Power=Cargo.powerTableRatio[p];Dirty();
        }
        void SprayPanel(RectTransform host){
            double v;if(!Expression.Try(rateField.text,out v)||v<=0)return;
            int original=planner.Spray;double rate=v*(lineUi.Seconds?60:1);
            Options(host,16,63,287,32,new[]{"I 级","II 级","III 级"},lineUi.CalcGrade-1,k=>{ApplyGrade(k+1);Schedule();},13);
            var proto=LDB.items.Select(GameIds.Proliferator(lineUi.CalcGrade));
            Right(host,(World.Item(proto.ID)?"":"未解锁  ·  ")+"每瓶 "+proto.HpMax+" 次    "+Num(rate)+" 件 / 分",310,63,406,32,13,World.Item(proto.ID)?Mute:Gold);
            var data=new Plan[3];var usage=new double[3];
            int netDoses=lineUi.CoatFeed?Math.Max(1,proto.HpMax+(int)(proto.HpMax*Cargo.incTableMilli[proto.Ability]+.1)-1):Math.Max(1,proto.HpMax);
            try{for(int i=0;i<3;i++){
                planner.Spray=i;var a=SpecialTheoretical(rate);data[i]=a;
                usage[i]=a.SprayDoses(i)/netDoses;
            }}finally{planner.Spray=original;}
            double baseRaw=data[0].Supply.Values.Sum();
            bool fraction=lineUi.Fractionate&&lineUi.Product==GameIds.Deuterium;
            var counts=fraction&&HasLayout?lineUi.Displayed.FractionatorCounts:null;
            Formula lf;
            bool speedOnly=lineUi.LoopRecipe>0&&planner.Loops.TryGetValue(lineUi.LoopRecipe,out lf)&&!lf.Productive;
            Func<int,bool> valid=i=>(i==0||World.Item(proto.ID))&&!(speedOnly&&i==1)&&
                (!fraction||counts!=null&&counts[i>0?1:0]>0);
            var best=Enumerable.Range(0,3).Where(valid).OrderBy(i=>data[i].Supply.Values.Sum()/Math.Max(1,baseRaw)*.50+data[i].Machines/Math.Max(1,data[0].Machines)*.30+data[i].MW/Math.Max(.01,data[0].MW)*.2+usage[i]/Math.Max(1,baseRaw)).DefaultIfEmpty(-1).First();
            for(int i=0;i<3;i++){
                int mode=i;var a=data[i];
                var row=Round(host,16,111+i*68,704,61,i==original?Selected:Panel,8);
                Title(row,sprayNames[i]+(best==i?"   ·   推荐":""),14,0,140,61,15);
                if(!valid(i)){
                    string why=speedOnly&&i==1?"该配方不支持额外产出":i>0&&!World.Item(proto.ID)?"该等级增产剂未解锁":
                        counts==null&&lineUi.Invalid==""?"正在计算分馏方案…":"当前科技或场地无法排布此方案";
                    Label(row,why,162,3,420,48,13,Mute);
                    continue;
                }
                Label(row,Num(a.Machines)+" 台      "+Num(a.MW)+" MW      增产剂 "+Num(usage[i])+" 瓶 / 分",162,3,420,29,13,Ice);
                double delta=baseRaw-a.Supply.Values.Sum();
                Label(row,delta>0?"每分钟少用 "+Num(delta)+" 件外接料":"外接原料 "+Num(a.Supply.Values.Sum())+" 件 / 分",162,31,420,27,13,Blue);
                ButtonAt(row,mode==original?"已选":"应用",593,14,96,33,delegate{planner.Spray=mode;Schedule();},mode==original?1:0,13);
            }
            Label(host,fraction?"分馏的两种喷涂效果相同。塔数按各自布局计算，耗药按目标补氢量估算。":lineUi.LoopRecipe>0?"按目标净产量计算耗药，包含回流料。整图满载用量见预览。":"推荐优先节省外接原料，再比较设备、用电和药剂消耗。按每件输入喷一次估算。",19,324,695,32,13,Mute);
            Label(host,lineUi.CoatFeed?"图内有喷涂机和内置自喷环，药剂用量已按自喷节省估算。未计制药及喷涂机电耗。":"图内有喷涂机和药带，需外接增产剂。未计制药、喷涂机电耗及自喷。",19,365,536,43,12,Gold);
            if(best>=0)ButtonAt(host,"使用推荐",570,369,150,35,delegate{planner.Spray=best;Schedule();},1,13);
        }
    }
}
