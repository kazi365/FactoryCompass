using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        ProductionWorkspace workspace=new ProductionWorkspace();
        readonly Dictionary<int,Action> lineRoutes=new Dictionary<int,Action>();
        readonly Dictionary<int,ProductionTarget> parentTargets=new Dictionary<int,ProductionTarget>();
        WeakReference workspaceSession;
        string workspacePlace;
        int workspaceTech,supplyRevision;
        bool bindingTarget,choosingShelves,showWeights,openedWorkspace;
        WorkspaceTicket lineTicket,pendingTicket,shopTicket;
        ProductionTarget Target {get{return workspace.Selected;}}
        bool AtWorkspace {get{return !mallUi.Transient&&desk.Return==null&&(page==Page.Calc||MallGoals);}}
        static string WorkspacePath {get{return Path.Combine(Paths.ConfigPath,"FactoryCompass","Production.fcw");}}

        string ShelfRestriction(int id){
            if(!IsBuilding(id))return "超市暂不支持此成品";
            return Available(id)?"":"本档未解锁成品或配方";
        }
        string WorkspaceIssue(){
            if(!AtWorkspace||Target==null)return "";
            var feed=workspace.Feed;
            string issue=ProductionWorkspace.Unsupported(feed,Target.Inventory);
            if(issue!="")return issue;
            if(feed==SupplyPreset.Box&&!CanUseBoxes()||
                feed==SupplyPreset.Planet&&!World.Item(GameIds.PLS)||
                feed==SupplyPreset.Interstellar&&!World.Item(GameIds.ILS))
                return "当前存档尚未解锁所选供料方式，请更换预设";
            if(Target.Inventory)foreach(var row in workspace.Shelves){
                issue=ShelfRestriction(row.Item);
                if(issue!="")return World.Name(row.Item)+" · "+issue;
                if(row.Shelf>StackFor(row.Item)*30*StorageDepth())return World.Name(row.Item)+" 超过本档箱容量，请调整上限";
            }
            if(Target.Inventory&&workspace.ShopGrid!=0&&!World.Item(workspace.ShopGrid==1?GameIds.TeslaTower:GameIds.SatelliteSubstation))
                return "当前存档尚未解锁所选供电设备，请更换供电方式";
            int locked=workspace.Machines.Values.FirstOrDefault(id=>!World.Item(id));
            if(workspace.Arm>0&&!World.Item(Stock.Arms[workspace.Arm-1]))locked=Stock.Arms[workspace.Arm-1];
            if(workspace.Belt>0&&!World.Item(Stock.Belts[workspace.Belt-1]))locked=Stock.Belts[workspace.Belt-1];
            return locked>0?World.Name(locked)+" 尚未解锁，请更换设备等级":"";
        }
        // The identity of the live game data is checked separately from its seed.
        // Inspect technology flags only. Component pools are sampled in LocationTick.
        int WorkspaceTechnology(){
            if(!World.Playing)return 0;
            unchecked{
                var h=GameMain.history;
                int stamp=(h.recipeUnlocked.Count*31+World.Limit)*31+StorageDepth();
                stamp=((stamp*31+LabDepth())*31+MaxStationStack())*31+(h.dispenserUnlocked?1:0);
                stamp=((stamp*31+h.inserterStackInput)*31+h.inserterStackOutput);
                stamp=(stamp*31+h.logisticCourierCarries)*31+h.logisticCourierSpeedModified.GetHashCode();
                stamp=stamp*31+h.dispenserDeliveryMaxAngle.GetHashCode();
                foreach(int id in WorkspaceDevices)stamp=stamp*31+(World.Item(id)?1:0);
                // A plan that follows the player changes with the latitude zone.
                return workspace.Site==0?stamp*31+ZoneHere().Index:stamp;
            }
        }
        static readonly int[] WorkspaceDevices=Stock.Pools.SelectMany(p=>p).Concat(Stock.Arms).Concat(Stock.Belts)
            .Concat(new[]{GameIds.Dispenser,GameIds.LogisticsBot,GameIds.SmallStorage,GameIds.PLS,GameIds.ILS,
                GameIds.TeslaTower,GameIds.SatelliteSubstation,GameIds.ProliferatorI,GameIds.ProliferatorII,GameIds.ProliferatorIII}).ToArray();
        bool RefreshWorkspaceContext(){
            int stamp=WorkspaceTechnology();string place=Location();
            bool changedSave=!Here(workspaceSession);
            bool moved=changedSave||workspacePlace!=place;
            if(!moved&&stamp==workspaceTech)return false;
            workspaceSession=SessionRef();workspacePlace=place;workspaceTech=stamp;
            workspace.ChangeContext();InvalidateWorkspaceSupply();
            if(moved){
                // Supply confirmations and undo history refer to this planet.
                // Recipe pins (including ingredients) and port design do not.
                supplyRevision++;
                int routeTab=lineUi.RouteTab;
                ClearSupplyContext();lineUi.RouteTab=routeTab;
                desk.Inside.Clear();planner.External.Clear();lineUi.LastSources.Clear();
                shopUndo=null;
                mallUi.Confirmed.Clear();borrowLocal=false;
                if(changedSave){
                    lineRoutes.Clear();
                    foreach(var row in workspace.Targets){row.MachinePins.Clear();row.ClearPorts();row.Closed=true;}
                    buy.Clear();ResetShopRoute();ResetLineChoices();ResetPlanTabs();
                    lineUi.RouteTab=0;ApplySharedSettings();
                }
            }
            return true;
        }
        void WorkspaceTick(){
            if(!AtWorkspace||Target==null)return;
            if(RefreshWorkspaceContext()){
                CheckPlace();
                lineUi.CalcLocation=workspacePlace;lineUi.CalcSession=workspaceSession;
                RecomputeTarget();
            }
        }
        void RecomputeTarget(){
            if(Target==null){Dirty();return;}
            if(Target.Inventory)ComputePlan();else Schedule();
        }
        bool PrepareShop(){
            foreach(var row in workspace.Shelves){
                int amount;
                if(mallUi.ShelfTargets.TryGetValue(row.Item,out amount))row.SetShelf(amount,StackFor(row.Item));
            }
            shopTicket=workspace.Begin();
            planIssue=WorkspaceIssue();
            if(planIssue==""){
                if(SupplyReady()){local=workspaceBalance;return true;}
                pendingShop=true;planIssue="正在读取本星产能…";
            }
            Dirty();return false;
        }
        void SyncLineSettings(){
            if(bindingTarget||!AtWorkspace||Target==null||Target.Inventory||lineUi.Product!=Target.Item)return;
            Target.Rate=rateField.text;Target.Seconds=lineUi.Seconds;
            Target.Ports=new Dictionary<int,int>(lineUi.Ports);Target.Closed=lineUi.ClosedLine;
            Target.Metres=lineUi.DeliveryMetres;Target.Sender=lineUi.SenderDispatch;
            bool changed=workspace.Arm!=lineUi.CalcArm||workspace.Belt!=lineUi.CalcBelt||
                workspace.Spray!=planner.Spray||workspace.Grade!=lineUi.CalcGrade||workspace.Coat!=lineUi.CoatFeed;
            if(workspace.Arm!=lineUi.CalcArm)workspace.OnlyPile=false;
            workspace.Arm=lineUi.CalcArm;workspace.Belt=lineUi.CalcBelt;
            workspace.Spray=planner.Spray;workspace.Grade=lineUi.CalcGrade;workspace.Coat=lineUi.CoatFeed;
            for(int k=0;k<WorkTypes.Length;k++){
                int current,stored;
                planner.ByType.TryGetValue(WorkTypes[k],out current);
                workspace.Machines.TryGetValue(k,out stored);
                if(current==stored)continue;
                if(current==0)workspace.Machines.Remove(k);else workspace.Machines[k]=current;
                changed=true;
            }
            if(changed)workspace.ChangeSettings();
        }
        void ApplySharedSettings(){
            lineUi.CalcBelt=workspace.Belt;lineUi.CalcArm=workspace.Arm;
            planner.ByType.Clear();planner.Tier=4;
            shopGear=new ShopGear{Belt=workspace.Belt,Arm=workspace.Arm,Grid=workspace.ShopGrid,OnlyPile=workspace.OnlyPile};
            foreach(var pair in workspace.Machines){
                planner.ByType[WorkTypes[pair.Key]]=pair.Value;shopGear.Machines[pair.Key]=pair.Value;
            }
            ApplyGrade(workspace.Grade);planner.Spray=workspace.Spray;lineUi.CoatFeed=workspace.Coat;
            wideShopTowers=workspace.Wide;
            if(workspace.Feed!=SupplyPreset.Belt)shopMode=(int)workspace.Feed;
            lineUi.StationMode=workspace.Feed==SupplyPreset.Planet?1:workspace.Feed==SupplyPreset.Interstellar?2:0;
            lineUi.BeltOnly=workspace.Feed==SupplyPreset.Belt;
        }
        void SettingsChanged(){
            workspace.ChangeSettings();shopUndo=null;ApplySharedSettings();RecomputeTarget();
        }

        void ResetLineChoices(){
            ResetInlets();manualLoop=0;planner.Preference=RoutePreference.Standard;
            planner.Choices.Clear();planner.External.Clear();planner.ByProduct.Clear();
            desk.Inside.Clear();lineUi.LastSources.Clear();lineUi.Folded.Clear();
            lineUi.CalcGrid=lineUi.CalcRouting=lineUi.CalcOutlet=0;
            lineUi.SiteW=lineUi.SiteH=lineUi.FormMode=lineUi.DockSide=lineUi.DockStack=0;
            lineUi.LikeHistory=lineUi.ReverseLine=lineUi.WideRoute=false;lineUi.ClosedLine=true;
            lineUi.Trades.Clear();
        }
        Action SnapshotLayout(){
            int grid=lineUi.CalcGrid,routing=lineUi.CalcRouting,outlet=lineUi.CalcOutlet;
            int width=lineUi.SiteW,height=lineUi.SiteH,form=lineUi.FormMode,stack=lineUi.DockStack;
            bool history=lineUi.LikeHistory,reverse=lineUi.ReverseLine,wide=lineUi.WideRoute,closed=lineUi.ClosedLine;
            var trades=new Dictionary<int,int>(lineUi.Trades);
            return delegate{
                lineUi.CalcGrid=grid;lineUi.CalcRouting=routing;lineUi.CalcOutlet=outlet;
                lineUi.SiteW=width;lineUi.SiteH=height;lineUi.FormMode=form;lineUi.DockStack=stack;
                lineUi.LikeHistory=history;lineUi.ReverseLine=reverse;lineUi.WideRoute=wide;lineUi.ClosedLine=closed;
                foreach(var p in trades)lineUi.Trades[p.Key]=p.Value;
            };
        }
        // Recipe, inlet and fold choices belong to a single line. Never carry
        // explicit imports over to another product or to the shop.
        void RememberTarget(){
            if(!AtWorkspace||Target==null||Target.Inventory)return;
            SyncLineSettings();
            var recipes=new Dictionary<int,int>(planner.Choices);
            var imports=planner.External.ToArray();var inside=desk.Inside.ToArray();
            var row=Target;
            row.MachinePins=new Dictionary<int,int>(planner.ByProduct);
            var sources=lineUi.LastSources.ToArray();var folds=lineUi.Folded.ToArray();
            var ports=SnapshotInlets();var layout=SnapshotLayout();
            var previous=desk.Before;int loop=manualLoop,localRevision=supplyRevision;
            var preference=planner.Preference;var feed=workspace.Feed;
            var tab=lineUi.Tab;int route=lineUi.RouteTab;
            lineRoutes[Target.Key]=delegate{
                planner.Choices=new Dictionary<int,int>(recipes);planner.ByProduct=new Dictionary<int,int>(row.MachinePins);
                planner.Preference=preference;manualLoop=loop;
                layout();
                if(localRevision==supplyRevision){
                    planner.External.UnionWith(imports);desk.Inside.UnionWith(inside);desk.Before=previous;
                    foreach(var p in sources)lineUi.LastSources[p.Key]=p.Value;
                }
                lineUi.Folded.UnionWith(folds);
                if(workspace.Feed==feed)ports();
                lineUi.Tab=tab;lineUi.RouteTab=route;
            };
        }
        void SyncShelves(){
            mallUi.Basket.Clear();mallUi.ShelfTargets.Clear();
            foreach(var row in workspace.Shelves){
                mallUi.Basket.Add(row.Item,1);mallUi.ShelfTargets.Add(row.Item,row.Shelf);
            }
        }
        void StartWorkspace(){
            CloseFlyout();
            if(desk.Return!=null)desk.Return(false);
            if(mallUi.Transient)RestoreBasket();
            RefreshWorkspaceContext();
            while(page==Page.Products||page==Page.Choose||page==Page.Structure){
                page=trail.Count>0?trail.Pop():Page.Home;
                parentTargets.Remove(trail.Count);
            }
            if(AtWorkspace)RememberTarget();
            else trail.Push(page);
        }
        void ShowTarget(bool reveal=true){
            openedWorkspace=true;
            CloseFlyout();CancelGoalSearch();DropPreview();
            showWeights=editingWeights=false;weightDrawing=null;
            CheckPlace();ResetFactory();SyncShelves();shopUndo=null;
            shopResult=null;chain=null;sheets=null;mallUi.Choices.Clear();
            ResetPlanTabs();savedRevision="";notice="";
            var row=Target;
            if(row==null){page=Page.Calc;Dirty();return;}
            EnsureVisible(row,reveal);
            page=row.Inventory?Page.Goals:Page.Calc;
            bindingTarget=true;
            try{
                if(row.Inventory){
                    mallUi.Refill=true;mallUi.MallMode=1;mallUi.MallShape=mallUi.MallFeed=0;
                    mallUi.ExternalSender=false;borrowLocal=false;mallUi.Confirmed.Clear();
                    buy.ExceptWith(mallUi.Basket.Keys);shopSelf.ExceptWith(mallUi.Basket.Keys);
                    foreach(int product in mallUi.Basket.Keys){shopRecipes.Remove(product);shopPorts.Remove(product);}
                    shopFocus=0;
                }else{
                    ClearSupplyContext();ResetLineChoices();
                    lineUi.Product=row.Item;planner.Chain=true;
                    Action restore;
                    if(lineRoutes.TryGetValue(row.Key,out restore))restore();
                    else{
                        lineUi.Ports=new Dictionary<int,int>(row.Ports);lineUi.ClosedLine=row.Closed;
                        lineUi.DeliveryMetres=row.Metres;lineUi.SenderDispatch=row.Sender;
                    }
                    lineUi.CalcLocation=Location();lineUi.CalcSession=SessionRef();
                    lineUi.Seconds=row.Seconds;rateField.text=row.Rate;RememberProduct(row.Item);
                    Top("entries");Top("route");Top("materials");Top("intakes");ResetLists();
                }
                ApplySharedSettings();
            }finally{bindingTarget=false;}
            RecomputeTarget();
        }
        void EnsureVisible(ProductionTarget row,bool reveal){
            int pitch=TargetPitch,top=workspace.Targets.IndexOf(row)*pitch;
            float offset;
            if(reveal||!offsets.TryGetValue("production-targets",out offset)||top<offset||top+pitch>offset+TargetViewportHeight)
                offsets["production-targets"]=Math.Max(0,top-pitch);
        }
        void ChooseTarget(ProductionTarget row){
            if(row==Target)return;
            if(MallGoals&&row.Inventory&&shopResult!=null&&shopResult.Layout==sheets&&shopSearch==null){
                workspace.Select(row);EnsureVisible(row,false);shopFocus=0;Dirty();return;
            }
            RememberTarget();workspace.Select(row);ShowTarget(false);
        }
        void JoinShop(ProductionTarget row){
            if(row==null||row.Inventory||!workspace.Targets.Contains(row))return;
            string reason=ShelfRestriction(row.Item);
            if(reason!=""){Alert(reason);return;}
            RememberTarget();
            var shelf=workspace.Find(row.Item,true);
            if(shelf==null){
                shelf=workspace.Add(row.Item,StackFor(row.Item),true);
                shelf.Shelf=row.Shelf;
                workspace.Targets.Remove(shelf);
                workspace.Targets.Insert(workspace.Targets.IndexOf(row)+1,shelf);
            }else workspace.Select(shelf);
            ShowTarget();
            Alert(World.Name(row.Item)+" 将建两套设施，产线与超市独立生产。");
        }
        void ChangeKind(ProductionTarget row,bool inventory){
            RememberTarget();
            if(!workspace.SetKind(row,inventory,!inventory||ShelfRestriction(row.Item)==""))return;
            ShowTarget(false);
        }
        void RemoveTarget(ProductionTarget row){
            RememberTarget();lineRoutes.Remove(row.Key);workspace.Remove(row);ShowTarget();
        }
        void OpenShelfPicker(){
            RememberTarget();SyncShelves();choosingShelves=true;OpenTask(Page.Choose);
        }
        void ConfirmShelfPicker(){
            if(!choosingShelves){OpenPlanning();return;}
            int[] selected=mallUi.Basket.Keys.OrderBy(i=>i).ToArray();
            choosingShelves=false;StartWorkspace();
            workspace.ReplaceShelves(selected,StackFor);
            foreach(int key in lineRoutes.Keys.Where(k=>!workspace.Targets.Any(t=>t.Key==k)).ToArray())lineRoutes.Remove(key);
            ShowTarget();
            if(selected.Any(i=>workspace.Targets.Any(t=>t.Item==i&&!t.Inventory)))
                Alert("同名目标将建两套设施，产线与超市独立生产。");
        }
        void SaveWorkspace(){
            try{SyncLineSettings();workspace.Save(WorkspacePath);Alert("已保存目标清单和公共设置。");}
            catch(Exception e){Alert("清单保存失败 · "+e.Message);}
        }
        void ReadWorkspace(){
            try{
                var state=ProductionWorkspace.Load(WorkspacePath,id=>planner.Recipes.ContainsKey(id)&&planner.Recipes[id].Count>0?StackFor(id):0);
                if(state.Machines.Any(p=>!Stock.Pools[p.Key].Contains(p.Value)))throw new InvalidDataException("设备等级不可用");
                InstallWorkspace(state);ShowTarget();
                if(state.MissingRecipes.Count>0){
                    string ids=string.Join("、",state.MissingRecipes.OrderBy(i=>i).Take(3).Select(i=>i.ToString()).ToArray());
                    Alert("已跳过 "+state.MissingRecipes.Count+" 种缺少配方的物品（"+ids+(state.MissingRecipes.Count>3?" 等":"")+"），请检查模组。");
                }
            }catch(Exception e){Alert("无法恢复清单 · "+e.Message);}
        }
        void InstallWorkspace(ProductionWorkspace state){
            workspace=state;lineRoutes.Clear();parentTargets.Clear();
            buy.Clear();ResetShopRoute();ResetInlets();
        }
        bool ImportWorkspace(PlanSpec spec){
            var state=ProductionWorkspace.Import(spec,StackFor,targets[spec.Goal]);
            if(state==null)return false;
            StartWorkspace();InstallWorkspace(state);
            if(!spec.Factory){
                var gear=ShopGear.Restore(spec);
                state.Arm=gear.Arm;state.Belt=gear.Belt;
                foreach(var p in gear.Machines)state.Machines.Add(p.Key,p.Value);
                buy.UnionWith(spec.Buy);shopSelf.UnionWith(spec.Recipes.Keys.Except(buy));
                foreach(var p in spec.Ports)shopPorts[p.Key]=p.Value;
                foreach(var p in spec.ShopRecipes)if(ShopPlanner.CanSelectRecipe(p.Key)&&planner.HasIngredientChoices(p.Key)&&
                    planner.Recipes[p.Key].Any(f=>f.Id==p.Value&&IngredientRestriction(p.Key,f,true)==""))shopRecipes.Add(p.Key,p.Value);
            }else{
                var imported=Target;
                int localRevision=supplyRevision;
                imported.MachinePins=new Dictionary<int,int>(spec.Machines);
                lineRoutes[imported.Key]=delegate{
                    lineUi.CalcRouting=spec.Routing;lineUi.CalcGrid=spec.Grid;lineUi.CalcOutlet=spec.Outlet;
                    lineUi.FormMode=spec.Matrix?5:spec.Narrow?4:spec.RowSpan>0?3:spec.Cluster?2:0;
                    lineUi.ReverseLine=spec.Reverse;lineUi.SiteW=spec.SiteWidth;lineUi.SiteH=spec.SiteHeight;
                    foreach(var p in spec.Trade)lineUi.Trades[p.Key]=p.Value;
                    lineUi.DockSide=spec.DockSide;lineUi.DockStack=spec.DockStack;
                    lineUi.Ports=new Dictionary<int,int>(spec.Ports);lineUi.DeliveryMetres=spec.DeliveryMetres;
                    lineUi.SenderDispatch=spec.SenderDispatch;lineUi.ClosedLine=spec.Closed;manualLoop=spec.Fractionate?115:spec.LoopRecipe;
                    foreach(var p in spec.Recipes)planner.ChooseRecipe(p.Key,p.Value);
                    if(localRevision==supplyRevision)planner.External.UnionWith(spec.Buy);
                    planner.ByProduct=new Dictionary<int,int>(imported.MachinePins);
                };
            }
            ShowTarget();return true;
        }
    }
}
