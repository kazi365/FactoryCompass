using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // Every page has this size. It depends on the screen only, so no tab
        // and no button ever moves the window edge.
        const int CalcW=1512,CalcH=684;
        // What the window has over the size that lists and forms were drawn for.
        const int Taller=CalcH-H;
        int Wider {get{return WorkWidth-W;}}
        int WorkWidth {get{return Screen.width<1460?1404:CalcW;}}

        // Keep only the user's paging choice for this order. Every recompute
        // gets its own verified pair of layouts, never a previous blueprint.
        int compactPageProduct;
        double compactPageRate;
        // Keep the finite-feed result separate from the full-load trial used
        // for ranking. A warm-cache hit and a page switch also need a new
        // measurement. No recipe solve or long simulation runs on the UI thread.
        sealed class PlannedDelivery {
            internal ChainSheets Pick;
            internal bool Reported;
            internal volatile bool Canceled,Ready;
            internal SupplyTrial.Estimate Answer;
            internal string Error;
        }
        PlannedDelivery deliveryPreview;
        void ClearPlannedDelivery(){
            if(deliveryPreview!=null)deliveryPreview.Canceled=true;
            deliveryPreview=null;
        }
        void MeasurePlannedDelivery(){
            ClearPlannedDelivery();
            if(!SupplyPreview()||lineUi.Displayed.Pick.SpecialLine)return;
            var run=deliveryPreview=new PlannedDelivery{Pick=lineUi.Displayed.Pick};
            var model=lineUi.PreviewModel;
            var stock=lineUi.Displayed.Equipment;
            ThreadPool.QueueUserWorkItem(delegate(object ignored){
                try{
                    if(run.Canceled)return;
                    var test=new SupplyTrial(run.Pick,model.Chain,stock,model.Product,model.PerMinute);
                    run.Answer=test.MeasurePlan(()=>run.Canceled);
                }catch(OperationCanceledException){run.Canceled=true;}
                catch(Exception e){run.Error=e.Message;}
                finally{run.Ready=true;}
            });
        }
        SupplyTrial.Estimate DisplayedDelivery(ChainSheets pick){
            var check=deliveryPreview;
            return check!=null&&check.Pick==pick&&check.Ready&&!check.Canceled?check.Answer:null;
        }
        bool PreferCompactPages(int product,double rate){
            return compactPageProduct==product&&Math.Abs(compactPageRate-rate)<1e-8;
        }
        void RememberPages(int product,double rate,ChainSheets set){
            compactPageProduct=set.ReducedPages?0:product;
            compactPageRate=rate;
        }
        static bool CanSelectPages(ChainSheets set,Stock stock){
            return stock!=null&&AutoPlan.Verified(set)&&set.FitsSite(stock);
        }
        void ApplyPagePreference(AutoPlan model,AutoPlan.Result result,string savedChoice=null){
            var other=result.AlternativePages;
            if(other==null||other.ReducedPages||!result.Complete)return;
            if(savedChoice!=null?other.Key!=savedChoice:!PreferCompactPages(model.Product,model.PerMinute))return;
            if(!CanSelectPages(other,result.Equipment))return;
            result.SwitchPages();
            if(savedChoice!=null)RememberPages(model.Product,model.PerMinute,other);
        }
        void SwitchPreviewPages(){
            if(!HasLayout||!lineUi.Displayed.Complete)return;
            var result=lineUi.Displayed;
            if(!CanSelectPages(result.AlternativePages,result.Equipment))return;
            ClearSupplyTrial();modulePage=0;
            result.SwitchPages();
            RememberPages(lineUi.Product,lineUi.PreviewModel.PerMinute,result.Pick);
            MeasurePlannedDelivery();
            Dirty();
        }
        // The sheet on screen still belongs to the rate before the last key.
        // It may be looked at, but not saved or built.
        bool rateStale;
        void RateEdge(){
            double value;
            bool wrong=rateField.text!=""&&!Goal(out value);
            rateField.transform.parent.GetComponent<UnityEngine.UI.Image>().color=wrong?Gold:C(0x3a5873);
        }
        void Schedule(bool typing=false){
            bool keep=typing&&HasLayout,again=keep&&rateStale;
            SyncLineSettings();
            lineTicket=AtWorkspace?workspace.Begin():null;
            ClearPlannedDelivery();
            if(compactPageProduct!=lineUi.Product)compactPageProduct=0;
            modulePage=0;
            ClearSupplyTrial();lineUi.FocusItem=0;
            Interlocked.Increment(ref lineUi.CurrentDesign);
            lock(lineUi.PendingLock){lineUi.PendingResult=null;lineUi.PendingModel=null;}
            rateStale=keep;
            if(!keep)ForgetPreview();
            lineUi.RunAfter=Time.unscaledTime+(typing?.35f:0);
            lineUi.Awaiting=true;RateEdge();
            if(!again)Dirty();
        }
        void ForgetPreview(){
            rateStale=false;
            lineUi.Displayed=null;lineUi.PreviewModel=null;lineUi.Invalid="";
            lineUi.Fractionate=false;lineUi.LoopRecipe=0;
        }
        void DropPreview(){
            ClearPlannedDelivery();
            ClearSupplyTrial();lineUi.FocusItem=0;
            Interlocked.Increment(ref lineUi.CurrentDesign);
            lineUi.Awaiting=false;rateStale=false;lineUi.PreviewModel=null;lineUi.Displayed=null;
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
                Choices=planner.Choices.Where(p=>p.Value>=0).ToDictionary(p=>p.Key,p=>p.Value)};
            foreach(var loop in planner.Loops)copy.Loops.Add(loop.Key,loop.Value);
            return copy;
        }
        AutoPlan Capture(double rate){
            var s=Snapshot(1,0);s.Factory=true;s.Single=true;s.Grade=lineUi.CalcGrade;s.Doses=LDB.items.Select(GameIds.Proliferator(lineUi.CalcGrade)).HpMax;s.ExternalSender=false;
            s.Grid=lineUi.CalcGrid;s.Outlet=lineUi.CalcOutlet;s.BeltTier=lineUi.CalcBelt;s.ArmTier=lineUi.CalcArm;s.Spray=planner.Spray;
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
                if(id!=lineUi.Product&&!planner.External.Contains(id)&&planner.SourceChoice(id)>0&&
                    (id==GameIds.Hydrogen||id==GameIds.Deuterium||id==GameIds.Photon))s.RecipeIds[id]=f.Id;
                if(planner.ByType.ContainsKey(f.Type)||planner.ByProduct.ContainsKey(id)){
                    var machine=planner.GetMachine(f.Type,id);
                    if(machine!=null)s.MachineIds[id]=machine.Id;
                }
            }
            var copy=FreezePlanner(s);
            var outside=planner.InputBoundary(lineUi.Product);
            ConfigureLine(s);PlaceStock(s);
            if(AtWorkspace&&workspace.Feed==SupplyPreset.Box)BoxPreset(s,rate);
            else if(lineUi.Ports.Count>0){
                s.Inlets=new InletPolicy(lineUi.Ports,lineUi.DeliveryMetres);
                s.ExternalSender=lineUi.SenderDispatch;
            }
            if(s.Inlets==null&&lineUi.BeltOnly&&!planner.UsesStationItems(lineUi.Product)){
                var available=s.Unlocked;
                s.Unlocked=item=>item!=GameIds.PLS&&item!=GameIds.ILS&&available(item);
                s.Closed=true;
            }
            if(manualLoop==115&&lineUi.Product==GameIds.Deuterium)s.Fractionate=true;
            else if(manualLoop>0&&planner.Loops.ContainsKey(manualLoop)&&planner.Loops[manualLoop].Out.Contains(lineUi.Product))
                s.LoopRecipe=manualLoop;
            return new AutoPlan{Product=lineUi.Product,PerMinute=rate,Outside=outside,
                Family=ProductionKind,Stock=s,Recipes=copy,ItemIds=allItems,Technology=technology};
        }
        void LiveTick(){
            if(page!=Page.Calc||AtWorkspace&&Target==null)return;
            if(waitLine!=null)waitLine.text=WaitText();
            var check=deliveryPreview;
            // Redrawing the preview dismisses an open menu. Publish the
            // background measurement after the player has made a choice.
            if(check!=null&&check.Ready&&!check.Canceled&&!check.Reported&&flyout==null){
                check.Reported=true;
                if(check.Error!=null)Logger.LogWarning("Planned feed check: "+check.Error);
                if(!CheckingSupply()&&lineUi.Tab==PlanTab.Preview)Dirty();
            }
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
                if(!AtWorkspace&&lineUi.StationMode!=0&&!World.Item(lineUi.StationMode==1?GameIds.PLS:GameIds.ILS)){lineUi.StationMode=0;lineUi.Detail=LogisticsDetail.None;changed=true;Alert("物流站尚未解锁，已恢复纯带接入");}
                if(changed||tech!=lineUi.LastPowerTech){
                    lineUi.LastPowerTech=tech;lineUi.CalcLocation=Location();lineUi.CalcSession=SessionRef();
                    Schedule();
                }
            }
            if(lineUi.Awaiting&&Time.unscaledTime>=lineUi.RunAfter){
                if(!SupplyReady())return;
                lineUi.Awaiting=false;
                var ticket=lineTicket;
                if(ticket!=null&&!workspace.Accepts(ticket))return;
                double requested;
                // Half a number is no reason to take the sheet away.
                if(rateStale&&!Goal(out requested)){Dirty();return;}
                if(rateStale){ForgetPreview();Dirty();}
                lineUi.Invalid=WorkspaceIssue();
                if(lineUi.Invalid!=""){Dirty();return;}
                if(!Goal(out requested)){
                    lineUi.Invalid=requested>10000?"图纸目标最多 10,000 件 / 分，可拆成多条线":"输入大于零的产量或算式";Dirty();return;
                }
                if(!PreferCompactPages(lineUi.Product,requested))compactPageProduct=0;
                try{
                    int id=lineUi.CurrentDesign;
                    AcceptLineSupply();
                    var model=Capture(requested);
                    var inputs=LineInputs(requested);
                    lineUi.PreviewModel=model;
                    shelfKey=PlanKey.Request(model,inputs);
                    if(planShelf.Find(shelfKey,model.Stock,desk.Local,ShowCandidate,planCache.Detach))return;
                    var search=new RecipeSearch(model,desk.Local,inputs,planCache);
                    if(search.TryCached(ShowFinished))return;
                    ThreadPool.QueueUserWorkItem(delegate(object state){
                        search.Run(()=>{
                            while(placing)Thread.Sleep(5);
                            return Thread.VolatileRead(ref lineUi.CurrentDesign)!=id;
                        },(chosen,result)=>{
                            if(!result.Complete)return;
                            lock(lineUi.PendingLock){
                                if(id!=lineUi.CurrentDesign)return;
                                pendingTicket=ticket;
                                lineUi.PendingDesign=id;lineUi.PendingModel=chosen;lineUi.PendingResult=result;
                            }
                        });
                    });
                }catch(Exception ex){lineUi.Invalid=ex.Message;Dirty();}
            }
            lock(lineUi.PendingLock){
                if(lineUi.PendingResult!=null&&lineUi.PendingDesign==lineUi.CurrentDesign){
                    if(pendingTicket==null||workspace.Accepts(pendingTicket))ShowFinished(lineUi.PendingModel,lineUi.PendingResult);
                    lineUi.PendingModel=null;lineUi.PendingResult=null;
                }
            }
        }
        void ShowFinished(AutoPlan model,AutoPlan.Result result){
            var shot=result.Copy();
            ShowCandidate(model,result);
            if(HasLayout&&lineUi.Displayed==result&&result.Complete)planShelf.Keep(shelfKey,model,shot,result);
        }
        // The same order again, chosen by what the bag and the planet hold now.
        void PlanAfresh(){
            if(shelfKey!=null)planShelf.Drop(shelfKey);
            Schedule();
        }
        void ShowCandidate(AutoPlan model,AutoPlan.Result result){
            ClearPlannedDelivery();
            ApplyPagePreference(model,result);
            // Auto keeps the original candidate and page switch untouched.
            // An explicit belt request must never silently export a tower bank.
            if(result.Pick!=null&&model.Stock.Inlets!=null){
                try{
                    result.Pick.CheckInlets(model.Stock);
                    if(AtWorkspace&&workspace.Feed==SupplyPreset.Box&&
                        result.Pick.NetInlets.Keys.Any(item=>!lineUi.Ports.ContainsKey(item)&&
                        model.Stock.Inlets.Get(item)!=InletKind.Box))
                        throw new InvalidOperationException("此路线有新入口未使用配送箱，请逐项指定或更换供料预设。");
                }
                catch(Exception ex){
                    if(!(ex is InvalidOperationException || ex is System.IO.InvalidDataException))throw;
                    lineUi.PreviewModel=model;lineUi.Displayed=null;lineUi.Invalid=ex.Message;Dirty();return;
                }
            }
            if(result.Pick!=null&&model.Stock.Inlets==null&&lineUi.BeltOnly&&result.Pick.TowerIn){
                lineUi.PreviewModel=model;lineUi.Displayed=null;
                lineUi.Invalid="当前方案需要物流塔。请切回自动接入、外供中间品或降低产量。";
                Dirty();return;
            }
            if(result.Pick!=null&&model.Stock.Inlets==null&&lineUi.StationMode>0&&lineUi.DockSide!=2&&!result.Pick.TowerIn){
                lineUi.PreviewModel=model;lineUi.Displayed=null;
                lineUi.Invalid="该方案无法用所选物流塔进料，请改用自动接入或传送带。";
                Dirty();return;
            }
            lineUi.PreviewModel=model;lineUi.Displayed=result;lineUi.Invalid=result.Problem;
            var chosen=result.Pick;
            lineUi.LoopRecipe=chosen==null?0:chosen.LoopRecipe;
            lineUi.Fractionate=chosen!=null&&chosen.IsFractionator;
            MeasurePlannedDelivery();
            Dirty();
        }
        bool HasLayout {get{return lineUi.Displayed!=null&&AutoPlan.Verified(lineUi.Displayed.Pick)&&lineUi.PreviewModel!=null&&lineUi.Invalid=="";}}
        // Preserve auto selection. For a locked tier, serialize the equipment
        // actually exported, including a matrix selected on another probe.
        static int MatrixTier(ChainSheets page,int[] grades,int selection){
            if(selection==0)return 0;
            var used=grades.Where(id=>page.BillCount(id)>0).ToList();
            return used.Count==1?Array.IndexOf(grades,used[0])+1:0;
        }
        PlanSpec PreviewSpec(){
            var model=lineUi.PreviewModel;var s=lineUi.Displayed.Equipment;var chosen=lineUi.Displayed.Pick;
            return new PlanSpec{Factory=true,Matrix=chosen.IsMatrix,
                Ports=s.Inlets==null?new Dictionary<int,int>():s.Inlets.Choices.Where(x=>chosen.NetInlets.ContainsKey(x.Key)).ToDictionary(x=>x.Key,x=>x.Value),
                DeliveryMetres=s.Inlets==null?30:s.Inlets.Distance,SenderDispatch=s.ExternalSender,Orders=new Dictionary<int,int>{{lineUi.Product,1}},
                Rates=new Dictionary<int,double>{{lineUi.Product,model.PerMinute}},
                AirBridge=s.AirBridge,SprayRecipes=s.SprayRecipes,KeepOrder=s.KeepOrder,KeepLanes=s.KeepLanes,MixedBelts=s.MixedBelts,Limits=new Dictionary<int,int>{{lineUi.Product,StackFor(lineUi.Product)}},
                SelfSpray=s.SelfSpray,Narrow=s.Narrow,Dock=s.Dock,DockSide=s.DockSide,DockStack=chosen.Docks>0?s.StationStack:0,DockWarper=s.DockWarper,Fractionate=s.Fractionate,LoopRecipe=s.LoopRecipe,Trade=s.Trade,Cluster=s.Cluster,Reverse=s.Reverse,RowSpan=s.RowSpan,SiteWidth=s.SiteWidth,SiteHeight=OwnHeight(s),Zone=ZoneIndex(s),
                // A short line has no tower, but would get one when it is opened
                // without this mark. Where only belts are allowed, it cannot.
                Closed=s.Closed&&(chosen.Modular||chosen.Docks>0||lineUi.ClosedLine&&!lineUi.BeltOnly),
                Choice=chosen.Key,Mode=s.Mode,Feed=s.Feed,Variant=chosen.Variant,Height=s.LabDepth==1&&LabDepth()>1?1:0,
                Machines=s.MachineIds,Recipes=s.RecipeIds,Buy=model.Outside,
                BeltTier=chosen.IsMatrix?MatrixTier(chosen,Stock.Belts,s.BeltTier):s.BeltTier,
                ArmTier=chosen.IsMatrix?MatrixTier(chosen,Stock.Arms,s.ArmTier):s.ArmTier,Outlet=s.Outlet,Routing=chosen.Routing,Grid=s.Grid,Spray=s.Spray,Grade=lineUi.CalcGrade};
        }
        void SaveLive(){
            if(!HasLayout||!lineUi.Displayed.Complete||rateStale)return;
            var old=job;
            try{
                var set=lineUi.Displayed.Pick;var spec=PreviewSpec().Encode();
                planCache.Detach(set);
                job=new Job{Spec=spec,Pages=set,Key=Revision(set,spec)};
                SaveSeries();
            }finally{job=old;}
        }
        void UseLive(bool build,bool byHand=false,bool choose=false){
            if(!HasLayout||!lineUi.Displayed.Complete||rateStale)return;
            var spec=PreviewSpec();var model=lineUi.PreviewModel;
            CancelGoalSearch();
            // The preview is gone once the player has moved on to building.
            var best=lineUi.Displayed.Pick;takenPlan=lineUi.Displayed;
            planCache.Detach(best);
            StartTemporary();CheckPlace();lineUi.LineSpec=spec;lineUi.FactoryMode=true;mallUi.Refill=false;
            mallUi.Basket[lineUi.Product]=1;mallUi.RateTargets[lineUi.Product]=model.PerMinute;
            lineUi.LockedUnits=spec.Machines;lineUi.LockedRecipes=spec.Recipes;
            buy.UnionWith(spec.Buy);
            lineUi.LineRouting=spec.Routing;lineUi.LineGrid=spec.Grid;lineUi.LineOutlet=spec.Outlet;lineUi.LineBelt=spec.BeltTier;lineUi.LineArm=spec.ArmTier;lineUi.LineSpray=spec.Spray;lineUi.LineGrade=spec.Grade;
            mallUi.MallMode=spec.Mode;mallUi.MallFeed=spec.Feed;lineUi.PlanVariant=spec.Variant;lineUi.LabCap=spec.Height;
            planIssue=savedRevision="";local=workspaceBalance??new PlantBalance();Top("goals");
            lineUi.ActiveStock=lineUi.Displayed.Equipment;chain=model.Chain;sheets=best;
            if(!TryBeginJob()||!build||!World.Playing)return;
            // A plan with a caveat stops at the building page to show it.
            // A by-product is named in the bar once the work has begun.
            if(byHand)PreviewPage(sheets.Layouts.Pages[stagePage]);
            else if(sheets.CanStart)BuildJob(choose);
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
