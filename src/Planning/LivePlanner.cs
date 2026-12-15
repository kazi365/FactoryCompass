using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        const int BenchW=1112,BenchH=640,CalcW=1404,CalcH=684;
        int WorkWidth {get{return MallGoals?1232:page==Page.Calc&&!lineUi.HideRoute?CalcW:BenchW;}}

        void Schedule(bool typing=false){
            modulePage=0;
            InvalidateLoads();lineUi.FocusItem=0;
            Interlocked.Increment(ref lineUi.CurrentDesign);
            lock(lineUi.PendingLock){lineUi.PendingResult=null;lineUi.PendingModel=null;}
            lineUi.Displayed=null;lineUi.PreviewModel=null;lineUi.Invalid="";
            lineUi.Fractionate=false;lineUi.LoopRecipe=0;
            lineUi.RunAfter=Time.unscaledTime+(typing?.16f:0);
            lineUi.Awaiting=true;Dirty();
        }
        void DropPreview(){
            InvalidateLoads();lineUi.FocusItem=0;
            Interlocked.Increment(ref lineUi.CurrentDesign);
            lineUi.Awaiting=false;lineUi.PreviewModel=null;lineUi.Displayed=null;
            lock(lineUi.PendingLock){lineUi.PendingResult=null;lineUi.PendingModel=null;}
        }
        bool Goal(out double value){
            return RateInput.Try(rateField.text,lineUi.Seconds,out value);
        }
        // Freeze game objects into plain numeric values before dispatching the search.
        static int[] FreezeStock(Stock s){
            var ids=new HashSet<int>();var names=new Dictionary<int,string>();var models=new Dictionary<int,int>();
            var stacks=new Dictionary<int,int>();var counts=new Dictionary<int,int>();
            foreach(var item in LDB.items.dataArray){
                if(item==null||item.ID<=0)continue;
                int id=item.ID;
                if(World.Item(id))ids.Add(id);
                names[id]=item.name;models[id]=item.ModelIndex;stacks[id]=Math.Max(1,item.StackSize);
            }
            // The complete inventory participates in invalidation, even if
            // a previously unused tier or external feed changes in the hand.
            int[] all=names.Keys.OrderBy(i=>i).ToArray();
            foreach(int id in all)counts[id]=World.Have(id);
            s.Unlocked=ids.Contains;
            s.Name=i=>names.ContainsKey(i)?names[i]:"#"+i;
            s.Model=i=>models.ContainsKey(i)?models[i]:0;
            s.Stack=i=>stacks.ContainsKey(i)?stacks[i]:1;
            s.Bag=i=>counts.ContainsKey(i)?counts[i]:0;
            return all;
        }
        Planner FreezePlanner(Stock s){
            var known=planner.KnownRecipes(World.Known);
            if(World.Known(115))known.Add(115);
            var copy=new Planner{Recipes=planner.Recipes,Machines=planner.Machines,Known=known.Contains,
                Tier=planner.Tier,Preference=planner.Preference,CanBuild=s.Unlocked,
                ByType=new Dictionary<int,int>(planner.ByType),ByProduct=new Dictionary<int,int>(planner.ByProduct),
                Choices=new Dictionary<int,int>(planner.Choices)};
            foreach(var loop in planner.Loops)copy.Loops.Add(loop.Key,loop.Value);
            return copy;
        }
        AutoPlan Capture(double rate){
            var s=Snapshot(1,0);s.Factory=true;s.Single=true;s.Grade=lineUi.CalcGrade;s.Doses=LDB.items.Select(GameIds.Proliferator(lineUi.CalcGrade)).HpMax;s.ExternalSender=false;
            s.Grid=lineUi.CalcGrid;s.Routing=lineUi.CalcRouting;s.Outlet=lineUi.CalcOutlet;s.BeltTier=lineUi.CalcBelt;s.ArmTier=lineUi.CalcArm;s.Spray=planner.Spray;
            s.Feed=0;s.LabDepth=LabDepth();s.BoxDepth=StorageDepth();
            s.Acc=planner.Acc;s.Bonus=planner.Bonus;s.Power=planner.Power;
            s.Weights=CurrentWeights;
            s.AirBridge=allowCouriers.Value&&s.CanDeliver;
            s.CourierMaxAngle=World.Playing?GameMain.history.dispenserDeliveryMaxAngle:0;
            s.AutoSpray=autoSpray.Value&&s.Spray==1;
            var allItems=FreezeStock(s);
            string technology=World.Playing?string.Join(",",GameMain.history.techStates.OrderBy(t=>t.Key)
                .Select(t=>t.Key+"="+t.Value.curLevel+(t.Value.unlocked?"+":"-")).ToArray()):"";
            if(s.Spray>0&&!s.Unlocked(GameIds.Proliferator(lineUi.CalcGrade)))throw new InvalidOperationException("该等级增产剂尚未解锁，请切换等级");
            foreach(int id in planner.Recipes.Keys){
                var f=planner.Get(id);if(f==null)continue;
                if(id!=lineUi.Product&&desk.Inside.Contains(id)&&
                    (id==GameIds.Hydrogen||id==GameIds.Deuterium||id==GameIds.Photon))s.RecipeIds[id]=f.Id;
                if(planner.ByType.ContainsKey(f.Type)||planner.ByProduct.ContainsKey(id)){
                    var machine=planner.GetMachine(f.Type,id);
                    if(machine!=null)s.MachineIds[id]=machine.Id;
                }
            }
            var copy=FreezePlanner(s);
            var outside=new HashSet<int>(planner.External.Where(i=>i>GameIds.LastRawResource&&i!=lineUi.Product));
            ConfigureLine(s);
            if(manualLoop==115&&lineUi.Product==GameIds.Deuterium)s.Fractionate=true;
            else if(manualLoop>0&&planner.Loops.ContainsKey(manualLoop)&&planner.Loops[manualLoop].Out.Contains(lineUi.Product))
                s.LoopRecipe=manualLoop;
            return new AutoPlan{Product=lineUi.Product,PerMinute=rate,Outside=outside,
                Family=ProductionKind,Stock=s,Recipes=copy,ItemIds=allItems,Technology=technology};
        }
        void LiveTick(){
            if(page!=Page.Calc)return;
            bool changed=lineUi.CalcLocation!=Location()||!Here(lineUi.CalcSession);
            if(changed){
                if(desk.Return!=null)desk.Return(false);
                ClearFeedOverrides();ClearSupplyContext();
            }
            if(changed||Time.unscaledTime>=lineUi.NextPowerCheck){
                lineUi.NextPowerCheck=Time.unscaledTime+1;
                bool towers=World.Item(GameIds.TeslaTower),satellites=World.Item(GameIds.SatelliteSubstation);
                int tech=(towers?1:0)+(satellites?2:0)+4*LabDepth();
                int available=Stock.AvailableGrid(lineUi.CalcGrid,towers,satellites);
                if(available!=lineUi.CalcGrid){
                    string name=World.Name(lineUi.CalcGrid==1?GameIds.TeslaTower:GameIds.SatelliteSubstation);
                    lineUi.CalcGrid=available;changed=true;
                    Alert(name+"尚未解锁，已切回自动供电");
                }
                if(lineUi.StationMode!=0&&!World.Item(lineUi.StationMode==1?GameIds.PLS:GameIds.ILS)){lineUi.StationMode=0;lineUi.Detail=LogisticsDetail.None;changed=true;Alert("物流站尚未解锁，已恢复纯带接入");}
                int maxStack=MaxStationStack();
                if(lineUi.DockStack>maxStack){lineUi.DockStack=0;changed=true;Alert("当前档集装上限 "+maxStack+" 层，已切回自动");}
                if(changed||tech!=lineUi.LastPowerTech){
                    lineUi.LastPowerTech=tech;lineUi.CalcLocation=Location();lineUi.CalcSession=SessionRef();
                    Schedule();
                }
            }
            if(lineUi.Awaiting&&Time.unscaledTime>=lineUi.RunAfter){
                lineUi.Awaiting=false;
                double requested;
                if(!Goal(out requested)){
                    lineUi.Invalid=requested>10000?"图纸目标最多 10,000 件 / 分，可拆成多条线":"输入大于零的产量或算式";Dirty();return;
                }
                try{
                    int id=lineUi.CurrentDesign;
                    ReadSupply();
                    var model=Capture(requested);
                    var search=new RecipeSearch(model,desk.Local,desk.Inside,planCache);
                    lineUi.PreviewModel=model;
                    if(search.TryCached(ShowCandidate))return;
                    ThreadPool.QueueUserWorkItem(delegate(object state){
                        search.Run(()=>Thread.VolatileRead(ref lineUi.CurrentDesign)!=id,(chosen,result)=>{
                            if(!result.Complete)return;
                            lock(lineUi.PendingLock){
                                if(id!=lineUi.CurrentDesign)return;
                                lineUi.PendingDesign=id;lineUi.PendingModel=chosen;lineUi.PendingResult=result;
                            }
                        });
                    });
                }catch(Exception ex){lineUi.Invalid=ex.Message;Dirty();}
            }
            lock(lineUi.PendingLock){
                if(lineUi.PendingResult!=null&&lineUi.PendingDesign==lineUi.CurrentDesign){
                    ShowCandidate(lineUi.PendingModel,lineUi.PendingResult);
                    lineUi.PendingModel=null;lineUi.PendingResult=null;
                }
            }
        }
        void ShowCandidate(AutoPlan model,AutoPlan.Result result){
            lineUi.PreviewModel=model;lineUi.Displayed=result;lineUi.Invalid=result.Problem;
            var chosen=result.Pick;
            lineUi.LoopRecipe=chosen==null?0:chosen.LoopRecipe;
            lineUi.Fractionate=chosen!=null&&chosen.IsFractionator;
            Dirty();
        }
        bool HasLayout {get{return lineUi.Displayed!=null&&AutoPlan.Verified(lineUi.Displayed.Pick)&&lineUi.PreviewModel!=null&&lineUi.Invalid=="";}}
        PlanSpec PreviewSpec(){
            var model=lineUi.PreviewModel;var s=lineUi.Displayed.Equipment;var chosen=lineUi.Displayed.Pick;
            return new PlanSpec{Factory=true,Orders=new Dictionary<int,int>{{lineUi.Product,1}},
                Rates=new Dictionary<int,double>{{lineUi.Product,model.PerMinute}},
                AirBridge=s.AirBridge,SprayRecipes=s.SprayRecipes,KeepOrder=s.KeepOrder,KeepLanes=s.KeepLanes,MixedBelts=s.MixedBelts,Limits=new Dictionary<int,int>{{lineUi.Product,StackFor(lineUi.Product)}},
                SelfSpray=s.SelfSpray,Narrow=s.Narrow,Dock=s.Dock,DockSide=s.DockSide,DockStack=s.StationStack,DockWarper=s.DockWarper,Fractionate=s.Fractionate,LoopRecipe=s.LoopRecipe,Trade=s.Trade,Cluster=s.Cluster,Reverse=s.Reverse,RowSpan=s.RowSpan,SiteWidth=s.SiteWidth,SiteHeight=s.SiteHeight,
                Choice=chosen.Key,Mode=s.Mode,Feed=s.Feed,Variant=chosen.Variant,Height=s.LabDepth==1&&LabDepth()>1?1:0,
                Machines=s.MachineIds,Recipes=s.RecipeIds,Buy=model.Outside,
                BeltTier=s.BeltTier,ArmTier=s.ArmTier,Outlet=s.Outlet,Routing=chosen.Routing,Grid=s.Grid,Spray=s.Spray,Grade=lineUi.CalcGrade};
        }
        void SaveLive(){
            if(!HasLayout||!lineUi.Displayed.Complete)return;
            var old=job;
            try{
                var set=lineUi.Displayed.Pick;var spec=PreviewSpec().Encode();
                planCache.Detach(set);
                job=new Job{Spec=spec,Pages=set,Key=Revision(set,spec)};
                SaveSeries();
            }finally{job=old;}
        }
        void UseLive(bool plan,bool build=false){
            if(!HasLayout||!lineUi.Displayed.Complete)return;
            var spec=PreviewSpec();var model=lineUi.PreviewModel;
            CancelGoalSearch();
            var best=lineUi.Displayed.Pick;
            planCache.Detach(best);
            StartTemporary();CheckPlace();lineUi.LineSpec=spec;lineUi.FactoryMode=true;mallUi.Refill=false;
            mallUi.Basket[lineUi.Product]=1;mallUi.RateTargets[lineUi.Product]=model.PerMinute;
            lineUi.LockedUnits=spec.Machines;lineUi.LockedRecipes=spec.Recipes;
            buy.UnionWith(spec.Buy);
            lineUi.LineRouting=spec.Routing;lineUi.LineGrid=spec.Grid;lineUi.LineOutlet=spec.Outlet;lineUi.LineBelt=spec.BeltTier;lineUi.LineArm=spec.ArmTier;lineUi.LineSpray=spec.Spray;lineUi.LineGrade=spec.Grade;
            mallUi.MallMode=spec.Mode;mallUi.MallFeed=spec.Feed;lineUi.PlanVariant=spec.Variant;lineUi.LabCap=spec.Height;
            planIssue=savedRevision="";local=ReadPlanet();Top("goals");
            lineUi.ActiveStock=lineUi.Displayed.Equipment;chain=model.Chain;sheets=best;
            if(plan)Go(Page.Goals);
            else{
                if(!TryBeginJob())return;
                // Reuse the native paste flow, including all tech, site and
                // blueprint checks. The player chooses the position in game.
                if(build&&World.Playing&&sheets.Single&&sheets.Constraints.Count==0)
                    PreviewPage(sheets.Layouts.Pages[stagePage]);
            }
        }
        void SetFamily(int type,int index){
            int kind=ProductionKind(type);
            int id=index>0?Stock.Pools[kind][index-1]:0;
            if(id>0&&!World.Item(id)){Alert(World.Name(id)+" 还未解锁");return;}
            foreach(int entry in planner.ByProduct.Keys.Where(p=>planner.Get(p)!=null&&planner.Get(p).Type==type).ToArray())
                planner.ByProduct.Remove(entry);
            if(id==0)planner.ByType.Remove(type);else planner.ByType[type]=id;
            Schedule();
        }
    }
}
