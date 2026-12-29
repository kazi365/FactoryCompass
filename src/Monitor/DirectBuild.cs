using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    // "建造" finds free ground near the player and starts the construction
    // there. SiteSearch proposes sites, the game's paste tool has the last
    // word on each of them. The call order is the one NativePreflight has
    // proven in the game.
    public sealed partial class Assistant {
        sealed class BuildRun {
            internal string Name;
            internal readonly List<BlueprintData> Plans=new List<BlueprintData>();
            internal readonly List<int> Numbers=new List<int>();
            internal int[] Shelves;
            internal Job Owner;
            internal PlanetData Planet;
            internal WeakReference Session;
            internal SiteOrder Order;
            // The ground is read in steps, then the map belongs to the query.
            internal SiteGround Ground;
            internal IEnumerator<int> Reading;
            internal SiteSearch Map;
            internal SiteQuery Query;
            // What this run has built since the ground was read.
            internal List<SiteBody> Added=new List<SiteBody>();
            // The place for the first sheet, when the player chose one. The
            // others look for the nearest ground from there.
            internal SiteOption? Chosen;
            internal Vector3 From {get{return Chosen.HasValue?Chosen.Value.Center:GameMain.mainPlayer.position;}}
            internal List<SiteOption> Options;
            internal int Next,Option,WaitUntil,OpenedAt;
            internal bool Open,Wet,Fill,Far,NeedsGround;
            // Fields that wait for foundations until the others stand, and what
            // those take. The player is asked once for all of them.
            internal readonly List<int> Later=new List<int>();
            internal int Blocks,Sand;
            internal bool Laying;
            // Parts the game did not accept, with the way they face.
            internal readonly List<KeyValuePair<Vector3,Vector3>> Refused=new List<KeyValuePair<Vector3,Vector3>>();
            // A field the game turned down is planned once more round those.
            internal MineTask Replan;
            internal int Replans,Left;
            // Foundations are laid for the field at hand. Escape was pressed.
            internal bool Laid,Quit;
            // The fields that stand, also from the run before.
            internal readonly List<MineTask> Stand=new List<MineTask>();
            // Degrees from the equator, when the player chose where to build.
            internal double[] Area;
            internal BuiltPlan Result;
            internal bool Repeats {get{return Owner!=null&&Owner.Copies>1;}}
        }
        sealed class BuiltPlan {
            internal string Name;
            internal PlanetFactory Factory;
            internal WeakReference Session;
            internal Vector3 Center;
            internal int Pages,Lacking;
            internal bool Mine;
            internal float PowerGap;
            // Mining fields that came without poles.
            internal int Dark;
            internal Job Owner;
            internal readonly List<int> Numbers=new List<int>();
            // Negative while it is a construction site, then the entity.
            internal readonly HashSet<int> Parts=new HashSet<int>();
            // Only for several fields: the grid before the first, then the
            // nodes of each one that was built.
            internal List<KeyValuePair<Vector3,float>> Grid;
            internal readonly List<List<KeyValuePair<Vector3,float>>> Fields=new List<List<KeyValuePair<Vector3,float>>>();
        }
        // Measuring a sheet of tens of thousands of parts takes a third of a
        // second, and a whole planet still longer. The game keeps drawing.
        sealed class SiteQuery {
            readonly SiteGround ground;
            readonly List<SiteBody> added;
            readonly Footprint size;
            readonly BlueprintData plan;
            readonly double[] area;
            readonly SiteOption? chosen;
            readonly bool dry;
            readonly int limit;
            SiteSearch map;
            List<SiteOption> found;
            Exception failure;
            volatile bool ready;
            internal bool Ready {get{return ready;}}
            internal SiteSearch Map {get{return map;}}
            internal SiteQuery(SiteSearch map,SiteGround ground,List<SiteBody> added,double[] area,SiteOption? chosen,Footprint size,BlueprintData plan,bool dry,int limit){
                this.map=map;this.ground=ground;this.added=added;this.area=area;this.chosen=chosen;
                this.size=size;this.plan=plan;this.dry=dry;this.limit=limit;
            }
            internal void Run(object state){
                try{
                    if(map==null)map=ground.Map(()=>false);
                    foreach(var body in added)body.Put(map);
                    map.Low=area==null?0:area[0];map.High=area==null?90:area[1];
                    if(!chosen.HasValue)found=map.Find(size,1,dry,limit,plan);
                    else found=new List<SiteOption>{chosen.Value};
                }catch(Exception ex){failure=ex;}
                ready=true;
            }
            internal List<SiteOption> Take(){
                if(failure!=null)throw new InvalidOperationException("Site search failed",failure);
                return found;
            }
        }
        BuildRun building;
        // Read by the search for other plans, which waits while one is placed.
        volatile bool placing;
        BuiltPlan built,undoing;
        int undone;
        const int DrySites=24,WetSites=6;
        // The game takes seconds to check a sheet of tens of thousands of parts.
        static int SiteTries(BlueprintData plan,bool wet){
            int parts=Math.Max(1,plan.buildings.Length);
            return wet?Math.Max(2,Math.Min(WetSites,30000/parts)):Math.Max(3,Math.Min(DrySites,120000/parts));
        }
        static bool Vast(BlueprintData plan){return Math.Max(plan.dragBoxSize_x,plan.dragBoxSize_y)>240;}
        const string OnlyInGame="进入存档后可以直接建造或自己选位置";
        const string HandTip="用游戏自带的蓝图模式，自己找位置、转方向";

        void BuildHere(string name,IEnumerable<BlueprintData> pages,int[] shelves=null,Job owner=null,IEnumerable<int> numbers=null){
            var plans=pages.ToList();
            if(plans.Count==0)return;
            string reason=PasteBlock(new Entry{Count=plans.Max(p=>p.buildings.Length)});
            if(reason!=""){Alert(reason);return;}
            var order=OrderOf(name,plans,shelves,owner,numbers,true);
            if(order!=null)StartRun(order);
        }
        static bool Unlocked(IEnumerable<BlueprintData> plans){
            return !plans.Any(p=>p.buildings.Any(z=>!World.Item(z.itemId)||z.recipeId>0&&!World.Known(z.recipeId)));
        }
        SiteOrder OrderOf(string name,List<BlueprintData> plans,int[] shelves,Job owner,IEnumerable<int> numbers,bool planned){
            // A blueprint from the library was not drawn for the chosen range,
            // and the game itself says what is locked in it.
            if(planned&&!Unlocked(plans)){Alert("科技有变化，请返回并重新选型。");return null;}
            var order=new SiteOrder{Name=name,Shelves=shelves,Owner=owner,Session=SessionRef(),Area=planned?SiteArea():null,Planned=planned};
            order.Plans.AddRange(planned?plans.Select(CheckCopy):plans);
            if(numbers!=null)order.Numbers.AddRange(numbers);
            return order;
        }
        void StartRun(SiteOrder order,SiteOption? chosen=null){
            if(building!=null||undoing!=null){Alert("上一次建造还没有结束，请稍等。");return;}
            var run=new BuildRun{Name=order.Name,Shelves=order.Shelves,Owner=order.Owner,Order=order,Planet=GameMain.localPlanet,Session=SessionRef(),
                WaitUntil=Time.frameCount+2,Area=order.Area};
            run.Plans.AddRange(order.Plans);run.Numbers.AddRange(order.Numbers);
            if(order.Tasks.Count>0)run.Refused.AddRange(mineRefused);
            if(chosen.HasValue){
                run.Chosen=chosen;run.Wet=chosen.Value.Wet>0;
                // The place counts for more than the latitudes set before.
                if(run.Area!=null)run.Area=new double[]{0,90};
            }
            run.Result=new BuiltPlan{Name=run.Name,Owner=run.Owner,Mine=order.Fields.Count>0,Factory=run.Planet.factory,Session=run.Session,PowerGap=float.MaxValue};
            CloseBar();Hide();
            var large=run.Plans.OrderByDescending(p=>p.buildings.Length).First();
            if(large.buildings.Length>LayoutLimits.PageParts)
                ShowBar(chosen.HasValue?"正在检查这个位置":"正在找空地","图纸有 "+large.buildings.Length+" 件，游戏检查时会卡几秒");
            building=run;
        }
        // Every page that is not marked as built yet.
        void BuildJob(bool choose=false){
            if(!hasJob)return;
            var pages=job.Pages.Layouts.Pages;
            // A finished set can be built again, on new ground. Looking for a
            // place builds nothing yet, so the marks stay until it begins.
            int total=pages.Count*job.Copies;
            bool again=marked.Count>=total;
            if(again&&!choose){marked.Clear();SetPage(0);}
            var left=Enumerable.Range(0,total).Where(i=>again||!marked.Contains(i)).ToArray();
            if(choose)PickSite(JobName(),left.Select(i=>pages[i%pages.Count]),ShelvesOf(job.Pages),job,left);
            else BuildHere(JobName(),left.Select(i=>pages[i%pages.Count]),ShelvesOf(job.Pages),job,left);
        }
        void BuildOnePage(){
            if(hasJob)BuildHere(JobName(),new[]{job.Pages.Layouts.Pages[stagePage]},ShelvesOf(job.Pages),job,new[]{NextNumber(stagePage)});
        }
        // A plan of several latitude bands, or one with its own foundations,
        // was drawn for one place. Leave that place to the player.
        void BuildEntry(Entry e,bool choose=false){
            string reason=choose?SiteBlock(e.Count):PasteBlock(e);
            if(reason!=""){Alert(reason);return;}
            var data=e.Load();
            if(data.areas==null||data.areas.Length!=1||data.reformData!=null&&data.reformData.reformCount>0||data.buildings.Length==0){
                if(choose)Alert("这张图跨了几段纬度，或者自带地基，要用「自己选位置」来放。");
                else Preview(e);
                return;
            }
            var order=OrderOf(e.Title,new List<BlueprintData>{data},SavedShelves(e),null,null,false);
            if(choose)OpenSite(order);else StartRun(order);
        }
        string JobName(){return JobName(job);}
        static string JobName(Job plan){
            if(plan.Pages.IntegratedMall)return "建筑超市";
            var goods=PlanSpec.Parse(plan.Spec).Orders.Keys.ToArray();
            return World.Name(goods.Length==0?plan.Pages.Layouts.Pages[0].icon0:goods[0])+(goods.Length>1?"等":"")+"产线";
        }
        int[] ShelvesOf(ChainSheets set){
            if(set==null||!set.IntegratedMall)return null;
            // Restored page sets carry the original order, but do not
            // recreate the planner's temporary shelf capacity table.
            var shelves=set.Shelf.Keys.ToArray();
            return shelves.Length==0&&hasJob&&job.Pages==set?PlanSpec.Parse(job.Spec).Orders.Keys.ToArray():shelves;
        }

        void BuildTick(){
            FollowTick();TagTick();
            placing=building!=null||undoing!=null;
            if(undoing!=null)StepUndo();
            var run=building;
            if(run==null)return;
            // The paste mode is closed between two fields and misses the key.
            // Bit 14 is the build menu, all others are windows that Escape closes.
            if(run.Order.Tasks.Count>0&&!visible&&!VFInput.inputing&&!GameMain.isPaused&&!GameMain.isFullscreenPaused&&
                (GameWindows()&~(1<<14))==0&&Input.GetKeyDown(KeyCode.Escape)){VFInput.UseEscape();run.Quit=true;}
            // The tools stand still while the game is paused.
            if(!run.Quit&&run.Order.Tasks.Count>0&&(GameMain.isPaused||GameMain.isFullscreenPaused)){run.OpenedAt++;return;}
            if(!run.Quit&&Time.frameCount<run.WaitUntil)return;
            try{
                if(!World.Playing||!Here(run.Session)||GameMain.localPlanet!=run.Planet||run.Planet.factory==null){
                    // What was built before leaving can still be taken down there.
                    building=null;
                    if(run.Replan!=null){DropReplan(run);CloseBar();}
                    if(run.Order.Batch&&run.Result.Pages>0&&Here(run.Session))built=run.Result;
                    return;
                }
                if(run.Quit)QuitFields(run);else StepBuild(run);
            }catch(Exception ex){
                Logger.LogWarning("Direct build: "+ex);
                if(run.Replan!=null){DropReplan(run);CloseBar();}
                // One field that goes wrong is no reason to give up the others.
                if(run.Order.Batch&&building==run&&run.Next<run.Plans.Count)SkipField(run,GameMain.mainPlayer.controller.actionBuild,"自动选位没有成功");
                else HandOver(run,"自动选位没有成功");
            }
        }
        void StepBuild(BuildRun run){
            var build=GameMain.mainPlayer.controller.actionBuild;
            var tool=build.blueprintPasteTool;
            var plan=run.Plans[run.Next];
            // Machines on a field have no other place to go.
            bool fixedPlace=run.Order.Places.Count>0;
            if(run.Replan!=null){StepReplan(run);return;}
            if(fixedPlace&&run.Options==null){
                run.Options=new List<SiteOption>{run.Order.Places[run.Next]};
                run.NeedsGround=false;
                // The player agreed to the foundations of the first plan only.
                if(run.Order.Batch){run.Option=0;run.Fill=run.Laying&&run.Replans==0;}
            }
            if(run.Map==null&&!fixedPlace){
                if(run.Ground==null){
                    run.Ground=GroundOf(run.Planet,run.From,run.Plans.Max(p=>Math.Max(p.dragBoxSize_x,p.dragBoxSize_y)),run.Far);
                    run.Added=new List<SiteBody>();
                    run.Reading=ReadGround(run.Ground,run.Planet).GetEnumerator();
                }
                if(!ScanBudget.Step(ref run.Reading,ScanBudget.Deadline()))return;
            }
            if(run.Options==null){
                if(run.Query==null){
                    run.Query=new SiteQuery(run.Map,run.Ground,run.Added,run.Area,run.Next==0?run.Chosen:null,Footprint.Of(plan,b=>ItemBody(b.itemId)),plan,!run.Wet,SiteTries(plan,run.Wet));
                    run.Added=new List<SiteBody>();
                    ThreadPool.QueueUserWorkItem(run.Query.Run);
                }
                if(!run.Query.Ready)return;
                run.Options=run.Query.Take();run.Map=run.Query.Map;run.Query=null;
                run.Option=0;
            }
            if(run.Option>=run.Options.Count){
                if(fixedPlace&&!(run.NeedsGround&&run.Order.Foundations)&&PlanAgain(run,build))return;
                if(run.Laid){Unplaced(run,build);return;}
                if(run.Order.Batch){SkipField(run,build,run.NeedsGround?"要先铺地基":verdictText!=""?verdictText:"有东西挡着，或者离得太近");return;}
                if(run.Next==0&&run.Chosen.HasValue){HandOver(run,fixedPlace&&run.NeedsGround?"要先铺地基":fixedPlace&&verdictText!=""?verdictText:"这一处放不下");return;}
                // The next copy of a sheet may stand anywhere it fits.
                if(run.Repeats&&run.Next>0&&run.Area==null)run.Area=new double[]{0,90};
                // Nothing close by. Look over the rest of the planet once.
                if(run.Area!=null&&!run.Far){run.Far=true;run.Map=null;run.Ground=null;run.Options=null;return;}
                if(!run.Wet){run.Wet=true;run.Options=null;return;}
                HandOver(run,run.Area!=null?NoRoomIn(run.Area):NoRoom(plan));return;
            }
            if(!run.Open){
                if(build.blueprintMode!=EBlueprintMode.None){
                    building=null;
                    if(run.Order.Batch){FailRest(run,"请先退出已有蓝图模式");ReportFields(run);return;}
                    WarnBar("还不能建造","请先退出已有蓝图模式");return;}
                GameMain.mainPlayer.controller.OpenBlueprintPasteMode(plan,"",true);
                WatchPlacement(run.Shelves);
                run.Open=true;run.OpenedAt=Time.frameCount;run.WaitUntil=Time.frameCount+1;
                return;
            }
            // Escape or the right button leaves the mode: the player said no.
            // Several fields take a while, and the right button also walks.
            if(build.blueprintMode!=EBlueprintMode.Paste){
                if(run.Order.Batch&&run.Left++<20){run.Open=false;run.Option=0;run.WaitUntil=Time.frameCount+2;return;}
                QuitFields(run);
                return;
            }
            if(!tool.active){
                if(Time.frameCount-run.OpenedAt>90)throw new InvalidOperationException("Paste mode did not start");
                return;
            }
            float started=Time.realtimeSinceStartup;
            while(run.Option<run.Options.Count){
                var site=run.Options[run.Option++];
                var verdict=TrySite(run.Planet,build,tool,site,fixedPlace?run.Refused:null,run.Order.Foundations);
                run.NeedsGround=verdict==Verdict.NeedsGround;
                if(verdict==Verdict.Fits){Construct(run,build,tool,site,false);return;}
                if((run.Wet||run.Order.Foundations)&&verdict==Verdict.NeedsGround){
                    if(run.Fill){Construct(run,build,tool,site,true);return;}
                    if(run.Order.Batch){LeaveField(run,build,tool);return;}
                    AskFoundation(run,build,tool,site);return;
                }
                // A large plan takes a while to check. Keep the game moving.
                if(Time.realtimeSinceStartup-started>.05f)return;
            }
        }
        void QuitFields(BuildRun run){
            building=null;DropReplan(run);
            var build=GameMain.mainPlayer.controller.actionBuild;
            if(run.Open&&build.blueprintMode==EBlueprintMode.Paste)build.Close();
            CloseBar();
            if(run.Order.Batch&&run.Result.Pages>0){FailRest(run,"建到一半退出了");ReportFields(run);}
        }
        // The foundations are paid for and may have lifted the ore: a new plan
        // starts from the ground as it is now.
        void Unplaced(BuildRun run,PlayerAction_Build build){
            if(run.Order.Batch){SkipField(run,build,"地基铺好了，机器没放下，要重新排");return;}
            if(build.blueprintMode==EBlueprintMode.Paste)build.Close();
            building=null;
            WarnBar("地基铺好了，机器没放下","地面和矿点变了，回去会按现在的样子重新排","回矿区规划",()=>ReopenMine(run.Order,new List<KeyValuePair<Vector3,Vector3>>()));
        }
        static void DropReplan(BuildRun run){
            if(run.Replan==null)return;
            run.Replan.Stop=true;run.Replan=null;run.Reading=null;
        }
        const int MostReplans=3;
        // Looks at the ground as it is now, on the main thread in steps.
        bool PlanAgain(BuildRun run,PlayerAction_Build build){
            if(run.Next>=run.Order.Tasks.Count||run.Replans>=MostReplans)return false;
            run.Replans++;
            if(build.blueprintMode==EBlueprintMode.Paste)build.Close();
            run.Open=run.Fill=false;
            var old=run.Order.Tasks[run.Next];
            var ground=new MineGround(run.Planet.aux.mainGrid.segment,run.Planet.realRadius,old.Row.At);
            // As for the first plan, but the fields still to come may yet fail.
            foreach(var t in run.Stand)ground.Reserve(t.Plan,t.Machine,t.Pole,t.Far);
            foreach(var t in run.Later.Select(i=>run.Order.Tasks[i]).Concat(run.Order.Tasks.Skip(run.Next+1)))ground.Reserve(t.Plan,t.Machine,t.Pole,t.Far,false);
            run.Replan=old.On(ground);
            run.Reading=ReadGround(ground,run.Planet,run.Refused).GetEnumerator();
            ShowBar("正在重新排"+(run.Order.Batch?"第 "+(run.Next+1)+" 片矿":"这片矿"),"游戏没有接受原来的位置，按 Esc 停下");
            return true;
        }
        void StepReplan(BuildRun run){
            var task=run.Replan;
            if(run.Reading!=null){
                if(!ScanBudget.Step(ref run.Reading,ScanBudget.Deadline()))return;
                ThreadPool.QueueUserWorkItem(task.Run);
            }
            if(!task.Ready)return;
            run.Replan=null;CloseBar();
            if(task.Failure!=null)Logger.LogWarning("Mining field: "+task.Failure);
            bool fits=task.Plan!=null&&(World.Limit<=0||World.Fits(task.Plan.Sheet.buildings.Length));
            if(!fits){run.Replans=MostReplans;return;}
            int n=run.Next;
            run.Order.Tasks[n]=task;run.Order.Plans[n]=run.Plans[n]=task.Plan.Sheet;run.Order.Places[n]=PlaceOf(task.Plan);
            run.Options=null;run.Option=0;
            int group=run.Order.Fields[n];
            if(!task.Plan.Powered&&task.Plan.Poles.Count==0)run.Order.Dark.Add(group);else run.Order.Dark.Remove(group);
        }
        // What the game had against the last place, in its own words.
        static string verdictText="";
        enum Verdict {No,Fits,NeedsGround}
        static Verdict TrySite(PlanetData planet,PlayerAction_Build build,BuildTool_BlueprintPaste tool,SiteOption site,List<KeyValuePair<Vector3,Vector3>> refused=null,bool foundations=false){
            var pos=planet.aux.Snap(site.Pos.normalized*planet.realRadius,true);
            tool.ClearErrorMessage(true);verdictText="";
            tool.cursorValid=tool.castGround=tool.castTerrain=true;
            tool.cursorTarget=tool.castGroundPos=tool.castGroundPosSnapped=pos;
            tool.startGroundPosSnapped=tool.lastGroundPosSnapped=tool.dotsSnapped[0]=pos;
            tool.dotsCursor=1;tool.yaw=site.Yaw;tool.anchorType=0;tool.isDragging=false;
            tool.GenerateBlueprintGratBoxes();
            if(!tool.CheckBuildConditionsPrestage())return Verdict.No;
            tool.DeterminePreviewsPrestage(true,true);
            tool.ActiveColliders(build.model);
            try{
                Physics.SyncTransforms();
                if(tool.CheckBuildConditions())return tool.bpCursor>0?Verdict.Fits:Verdict.No;
                var wrong=new List<EBuildCondition>();
                if(refused!=null)for(int i=0;i<tool.bpCursor;i++){
                    var p=tool.bpPool[i];
                    // Most parts joined to a refused one only say so.
                    if(p!=null&&p.condition!=EBuildCondition.Ok&&p.condition!=EBuildCondition.NotEnoughItem&&
                        p.condition!=EBuildCondition.NeedConn&&p.condition!=EBuildCondition.ConnWithErrorBuilding&&
                        // Foundations help here, another place is not needed.
                        (!foundations||p.condition!=EBuildCondition.NeedGround))
                        {refused.Add(new KeyValuePair<Vector3,Vector3>(p.lpos,p.lrot*Vector3.forward));wrong.Add(p.condition);}
                }
                if(wrong.Count>0)verdictText=BuildPreview.GetConditionText(wrong.GroupBy(c=>c).OrderByDescending(g=>g.Count()).First().Key);
                return OnlyGround(tool)?Verdict.NeedsGround:Verdict.No;
            }finally{
                tool.DeactiveColliders(build.model);
                // The game lists the errors on screen from a table that only
                // its own buttons fill in. Leave it nothing to list.
                tool.ClearErrorMessage(true);
            }
        }
        // Nothing but missing ground: foundations would solve it.
        static bool OnlyGround(BuildTool_BlueprintPaste tool){
            bool ground=false;
            for(int i=0;i<tool.bpCursor;i++){
                var p=tool.bpPool[i];
                if(p==null||p.condition==EBuildCondition.Ok||p.condition==EBuildCondition.NotEnoughItem||
                    p.condition==EBuildCondition.NeedConn||p.condition==EBuildCondition.ConnWithErrorBuilding)continue;
                if(p.condition!=EBuildCondition.NeedGround)return false;
                ground=true;
            }
            return ground;
        }
        void Construct(BuildRun run,PlayerAction_Build build,BuildTool_BlueprintPaste tool,SiteOption site,bool fill){
            var f=run.Planet.factory;
            var parts=new List<int>();
            Action<int,int> note=(id,change)=>{if(change==1&&id>0)parts.Add(id);};
            // The switch of the foundation tool counts here too, and would bury
            // the ore that these machines are for.
            var reform=build.reformTool;bool bury=reform.buryVeins;
            if(run.Order.Foundations)reform.buryVeins=false;
            bool laid=false;
            f.onPrebuildChange+=note;
            try{
                if(fill){
                    // The game's own confirm button: it lays the foundations,
                    // checks again and then builds.
                    build.controller.cmd.stage=1;
                    tool.RefreshPasteSettings();
                    tool.MoveToNextStage();
                    laid=((int)tool.result&3)==0;
                    if(parts.Count==0&&laid)tool.MoveToNextStage();
                }else{
                    tool.CreatePrebuilds();
                    tool.ResetStates();
                }
            }finally{f.onPrebuildChange-=note;reform.buryVeins=bury;}
            if(parts.Count==0){
                run.Laid|=fill&&laid;
                if((!fill||laid)&&run.Order.Tasks.Count>0&&PlanAgain(run,build))return;
                if(run.Order.Foundations&&run.Laid&&(!fill||laid)){Unplaced(run,build);return;}
                if(run.Order.Batch){SkipField(run,build,fill?"地基或沙土不够":"游戏没有接受这个位置");return;}
                build.Close();building=null;
                WarnBar("没有建成",fill?"地基或沙土不够，补齐后再试":"游戏没有接受这个位置");
                return;
            }
            var result=run.Result;
            var nodes=new List<KeyValuePair<Vector3,float>>();
            foreach(int id in parts){
                var p=f.prebuildPool[id];
                if(p.id!=id)continue;
                result.Parts.Add(-id);
                if(p.itemRequired>0)result.Lacking++;
                var d=BodyModel(p.modelIndex);
                if(d!=null&&d.isPowerNode)nodes.Add(new KeyValuePair<Vector3,float>(PowerSpot.Base(p.pos,f.planet.realRadius),d.powerConnectDistance));
                if(run.Next+1<run.Plans.Count)run.Added.Add(SiteGround.Body(p.pos,p.rot,ModelBody(p.modelIndex)));
            }
            if(run.Next<run.Order.Tasks.Count)run.Stand.Add(run.Order.Tasks[run.Next]);
            run.Replans=run.Left=0;run.Laid=false;
            result.PowerGap=Math.Min(result.PowerGap,PowerGap(f,nodes));
            if(run.Order.Batch){
                if(result.Grid==null)result.Grid=GridNodes(f).ToList();
                result.Fields.Add(nodes);
            }
            if(result.Pages++==0)result.Center=site.Center;
            // What stands needs its tick no more. All others keep theirs.
            if(run.Order.Fields.Count>0)mineTicks.Remove(run.Order.Fields[run.Next]);
            if(run.Owner!=null&&run.Owner==job&&run.Next<run.Numbers.Count){
                int number=run.Numbers[run.Next];
                if(run.Order.Again){run.Order.Again=false;marked.Clear();}
                result.Numbers.Add(number);marked.Add(number);SetPage(number%job.Pages.Layouts.Pages.Count);
            }
            build.Close();
            FollowSheet(run.Name,run.Owner!=null?(object)run.Owner:result,run.Owner,f,parts,run.Owner!=null&&run.Next<run.Numbers.Count?run.Numbers[run.Next]:-1,run.Plans[run.Next],result.PowerGap);
            run.Open=run.Wet=run.Fill=false;run.Options=null;
            run.WaitUntil=Time.frameCount+2;
            if(++run.Next<run.Plans.Count)return;
            if(run.Order.Batch){FinishFields(run);return;}
            building=null;built=result;result.Dark=run.Order.Dark.Count;
            ReportBuild(result,run.Stand.Sum(t=>t.Plan.ShortMiners));
        }
        void ReportBuild(BuiltPlan r,int shortMiners){
            MarkPoint(r.Center,r.Name,0,true);
            var notes=new List<string>{Whereabouts(r.Center)};
            // The small window in the corner names the missing parts and the way
            // to the grid, and keeps both up to date.
            if(r.Lacking>0&&follow==null)notes.Add("背包还缺 "+r.Lacking+" 件，补上就接着建");
            if(r.PowerGap<float.MaxValue&&r.PowerGap>0&&follow==null)notes.Add(r.PowerGap>999?"还没接上电网":"离电网还差 "+Math.Ceiling(r.PowerGap)+" 米");
            if(shortMiners>0)notes.Add(shortMiners+" 台不足 4 点");
            if(r.Dark>0)notes.Add("没带电塔，记得接上电");
            string leftover=r.Owner==null?null:r.Owner.Pages.Constraints.FirstOrDefault(x=>x.Contains("取走"));
            if(leftover!=null)notes.Add(leftover);
            string title="已开工  "+r.Name+(r.Pages>1?"，共 "+r.Pages+" 张":""),note=string.Join("  ·  ",notes.ToArray());
            if(r.Owner!=null&&r.Owner==job)ShowBar(title,note,"怎么接料",OpenFeeds,"撤销",UndoBuild);
            else ShowBar(title,note,"撤销",UndoBuild);
        }
        void OpenFeeds(){
            if(!hasJob||visible)return;
            StartHome();Show();ResumeJob();
            if(page==Page.Stages){Top("ports");Go(Page.Ports);}
        }
        static string Whereabouts(Vector3 at){
            var here=GameMain.mainPlayer.position;
            float distance=Vector3.Angle(here,at)*Mathf.Deg2Rad*GameMain.localPlanet.realRadius;
            if(distance<8)return "就在你脚下";
            return GlobeFrame.Compass(here,at)+"边 "+Math.Round(distance)+" 米";
        }
        // Zero once any new node links to an existing one. The game links two
        // nodes within the longer of their two reaches.
        static float PowerGap(PlanetFactory f,List<KeyValuePair<Vector3,float>> nodes){
            if(nodes.Count==0||f.powerSystem==null)return float.MaxValue;
            float best=1000;
            foreach(var pole in GridNodes(f)){
                foreach(var n in nodes){
                    float gap=(pole.Key-n.Key).magnitude-Math.Max(pole.Value,n.Value);
                    if(gap<best)best=gap;
                }
                if(best<=0)return 0;
            }
            return best;
        }

        static IEnumerable<KeyValuePair<Vector3,float>> GridNodes(PlanetFactory f){
            var pool=f.powerSystem.nodePool;
            for(int i=1;i<f.powerSystem.nodeCursor;i++){
                int id=pool[i].entityId;
                if(pool[i].id!=i||id<=0||id>=f.entityPool.Length||f.entityPool[id].id!=id)continue;
                var pos=PowerSpot.Base(f.entityPool[id].pos,f.planet.realRadius);
                yield return new KeyValuePair<Vector3,float>(pos,pool[i].connectDistance);
            }
        }

        // The last resort is the game's normal paste mode.
        void HandOver(BuildRun run,string reason){
            building=null;
            var plan=run.Plans[run.Next];
            var build=GameMain.mainPlayer.controller.actionBuild;
            if(run.Open&&build.blueprintMode==EBlueprintMode.Paste)build.Close();
            var shelves=run.Shelves;var owner=run.Owner;int number=run.Next<run.Numbers.Count?run.Numbers[run.Next]:-1;
            if(run.Order.Batch){FailRest(run,reason);ReportFields(run);return;}
            string size="图纸 "+plan.dragBoxSize_x+" × "+plan.dragBoxSize_y+" 格"+(Vast(plan)?"，要连成一片的空地。可以换颗空星球，或在规划页改成分张":"");
            if(run.Order.Places.Count>0){
                WarnBar(reason,run.NeedsGround?"采矿机或电塔脚下有水":run.Refused.Count==0?"规划以后那里可能有变化，回去会重新看一遍":"回去会避开游戏不接受的位置，重新排一遍","回矿区规划",()=>ReopenMine(run.Order,run.Refused),"自己选位置",()=>PasteByHand(plan,shelves,owner,number,run.Order));return;
            }
            if(run.Next==0&&run.Chosen.HasValue){
                WarnBar(reason,"所选位置未通过游戏检查，请另选一处","换一处",()=>PickAgain(run),"自己选位置",()=>PasteByHand(plan,shelves,owner,number,run.Order));return;
            }
            if(run.Next==0){WarnBar(reason,size,"自己选位置",()=>PasteByHand(plan,shelves,owner,number,run.Order));return;}
            built=run.Result;MarkPoint(built.Center,built.Name,0,true);
            if(run.Repeats){
                // The count is kept for the whole save, see ProgressPath.
                WarnBar("已开工 "+run.Next+" 张，还差 "+(run.Plans.Count-run.Next)+" 张",reason+"。到别的星球打开同一份规划，再点「建造」会接着建",
                    "自己选位置",()=>PasteByHand(plan,shelves,owner,number,run.Order),"撤销",UndoBuild);return;
            }
            WarnBar(reason,size+"，前面 "+run.Next+" 张已开工","自己选位置",()=>PasteByHand(plan,shelves,owner,number,run.Order),"撤销前面的",UndoBuild);
        }
        // The next field of several, whatever became of this one.
        void NextField(BuildRun run,PlayerAction_Build build){
            if(build.blueprintMode==EBlueprintMode.Paste)build.Close();
            run.Open=run.Wet=run.Fill=false;run.Options=null;run.Replans=run.Left=0;run.Laid=false;run.WaitUntil=Time.frameCount+2;
            if(++run.Next>=run.Plans.Count)FinishFields(run);
        }
        void SkipField(BuildRun run,PlayerAction_Build build,string reason){
            Logger.LogInfo("Mining field "+run.Order.Fields[run.Next]+" left out: "+reason+", "+run.Refused.Count+" parts refused, planned again "+run.Replans+" times");
            run.Order.Failed.Add(new KeyValuePair<int,string>(run.Order.Fields[run.Next],reason));
            NextField(run,build);
        }
        void LeaveField(BuildRun run,PlayerAction_Build build,BuildTool_BlueprintPaste tool){
            build.controller.cmd.stage=1;
            tool.RefreshPasteSettings();
            run.Blocks+=tool.estReformCount;run.Sand+=tool.estNeedSandCount;
            run.Later.Add(run.Next);
            NextField(run,build);
        }
        static void FailRest(BuildRun run,string reason){
            for(int i=run.Next;i<run.Plans.Count;i++)run.Order.Failed.Add(new KeyValuePair<int,string>(run.Order.Fields[i],reason));
            FailLater(run);
        }
        static void FailLater(BuildRun run){
            foreach(int i in run.Later)run.Order.Failed.Add(new KeyValuePair<int,string>(run.Order.Fields[i],"要先铺地基"));
            run.Later.Clear();
        }
        void FinishFields(BuildRun run){
            building=null;
            if(run.Result.Pages>0)built=run.Result;
            if(run.Later.Count==0){ReportFields(run);return;}
            int done=run.Result.Pages;
            string cost="地基 "+run.Blocks+" 块"+(run.Sand>0?"，沙土 "+run.Sand:"");
            WarnBar(done>0?"已开工 "+done+" 片，另外 "+run.Later.Count+" 片要铺地基":"这 "+run.Later.Count+" 片矿要铺地基",cost,"铺好并建造",()=>LayFields(run),
                "不铺了",()=>{FailLater(run);ReportFields(run);});
            // Closing the question is a no. What stands can still be taken down.
            barLeft=()=>{FailLater(run);ReportFields(run);};
        }
        // What was left for later, now with foundations. It joins the same
        // record, so one press takes everything down again.
        void LayFields(BuildRun run){
            if(!World.Playing||!Here(run.Session)||GameMain.localPlanet!=run.Planet||building!=null||undoing!=null){WarnBar("还不能建造","星球已变化，或者上一次还没有结束");return;}
            var first=run.Order;
            var order=new SiteOrder{Name=first.Name,Session=first.Session,Planet=first.Planet,Batch=true,Foundations=true};
            foreach(int i in run.Later){order.Plans.Add(first.Plans[i]);order.Fields.Add(first.Fields[i]);order.Places.Add(first.Places[i]);order.Tasks.Add(first.Tasks[i]);}
            order.Failed.AddRange(first.Failed);order.Dark.UnionWith(first.Dark);
            foreach(var pair in first.FieldNames)order.FieldNames[pair.Key]=pair.Value;
            var next=new BuildRun{Name=run.Name,Order=order,Planet=run.Planet,Session=run.Session,WaitUntil=Time.frameCount+2,
                Chosen=order.Places[0],Laying=true,Result=run.Result};
            next.Plans.AddRange(order.Plans);next.Refused.AddRange(run.Refused);next.Stand.AddRange(run.Stand);
            CloseBar();building=next;
        }
        static string FailedFields(SiteOrder order){
            if(order.Failed.Count==0)return "";
            var rows=order.Failed.Take(2).Select(p=>order.FieldNames[p.Key]+"（"+p.Value+"）");
            return string.Join("、",rows.ToArray())+(order.Failed.Count>2?"  ·  返回查看其余 "+(order.Failed.Count-2)+" 片":"");
        }
        void ReportFields(BuildRun run){
            var failed=run.Order.Failed;var r=run.Result;
            Action again=()=>ReopenMine(run.Order,run.Refused);
            string why=FailedFields(run.Order);
            if(Here(run.Session)&&run.Planet.id==LocalId)KeepTicks(LocalId,failed.Select(p=>p.Key));
            if(r.Pages==0){WarnBar(failed.Count==1?"这片矿没有建成":"这 "+failed.Count+" 片矿都没有建成",why,"回矿区规划",again);return;}
            built=r;MarkPoint(r.Center,r.Name,0,true);
            string title="已开工 "+r.Pages+" 片矿"+(failed.Count>0?"，"+failed.Count+" 片没建":"");
            int shortMiners=run.Stand.Sum(t=>t.Plan.ShortMiners);
            if(shortMiners>0)title+=" · "+shortMiners+" 台不足 4 点";
            // A field may have counted on the poles of one that is not there.
            int apart=DarkFields(run);
            if(apart>0)why=apart+" 片还没连到电网"+(why==""?"":"  ·  "+why);
            int dark=run.Order.Dark.Count(g=>failed.All(p=>p.Key!=g));
            if(dark>0)why=dark+" 片没带电塔，记得接上电"+(why==""?"":"  ·  "+why);
            if(failed.Count>0)WarnBar(title,why,"回矿区规划",again,"撤销",UndoBuild);
            else if(apart>0)WarnBar(title,why+(r.Lacking>0?"  ·  背包还缺 "+r.Lacking+" 件":""),"撤销",UndoBuild);
            else if(dark>0)ShowBar(title,why+(r.Lacking>0?"  ·  背包还缺 "+r.Lacking+" 件":""),"撤销",UndoBuild);
            else ShowBar(title,r.Lacking>0?"背包还缺 "+r.Lacking+" 件，补上就接着建":"建好以后，把矿石接到要用的地方","撤销",UndoBuild);
        }
        // Fields that were to have power and have none, or not everywhere.
        static int DarkFields(BuildRun run){
            var f=run.Planet.factory;var fields=run.Result.Fields;
            var apart=MinePower.Apart(run.Result.Grid,fields);
            if(f==null||f.powerSystem==null)return apart.Count;
            var nodes=new List<MineNode>();var power=f.powerSystem;
            for(int i=1;i<power.netCursor;i++){
                var net=power.netPool[i];
                if(net==null||net.id!=i)continue;
                foreach(var n in net.nodes)nodes.Add(new MineNode{At=new Vector3(n.x,n.y,n.z),Cover=Mathf.Sqrt(n.coverRadius2)});
            }
            foreach(var t in run.Stand.Where(t=>t.Pole!=null)){
                nodes.AddRange(t.Plan.Poles.Select(p=>new MineNode{At=p.At,Cover=t.Pole.Cover}));
                if(t.Far!=null)nodes.AddRange(t.Plan.Towers.Select(p=>new MineNode{At=p.At,Cover=t.Far.Cover}));
            }
            return Enumerable.Range(0,fields.Count).Count(i=>apart.Contains(fields[i])||
                i<run.Stand.Count&&run.Stand[i].Pole!=null&&run.Stand[i].Plan.Powered&&MinePower.Bare(run.Stand[i].Plan,nodes));
        }
        static string NoRoomIn(double[] area){
            return area[1]>=90?"整颗星球都没有合适的空地":"南北纬 "+area[0]+"–"+area[1]+"° 内没有合适的空地";
        }
        string NoRoom(BlueprintData plan){
            int segments=GridSegments();
            double here=PlayerLatitude()/360*segments*5;
            var bands=Latitude.Bands(segments);
            // The closest rows that take the plan, in any of its four directions.
            LatitudeSpot spot=null;double away=double.MaxValue;
            foreach(bool side in new[]{false,true}){
                var other=new LatitudeFit(plan,side,segments).Nearest(bands,here);
                if(other==null)continue;
                double far=Math.Abs(other.Row+(other.Rows-1)*.5-here);
                if(far<away){away=far;spot=other;}
            }
            if(spot==null)return "这张图在哪个纬度都放不下，请拆小";
            if(away*Latitude.Row<=SiteSearch.Reach)return Vast(plan)?"放不下这么大的图":"附近 "+SiteSearch.Reach+" 米内没有合适的空地";
            double middle=spot.Row+(spot.Rows-1)*.5;
            return "这个纬度放不下，往"+(middle>here?"北":"南")+"走约 "+Math.Round(away*Latitude.Row/10)*10+" 米再建（"+
                (middle<0?"南":"北")+"纬 "+Math.Round(Math.Abs(spot.Band.Degrees(middle)))+"°）";
        }
        void AskFoundation(BuildRun run,PlayerAction_Build build,BuildTool_BlueprintPaste tool,SiteOption site){
            build.controller.cmd.stage=1;
            tool.RefreshPasteSettings();
            int blocks=tool.estReformCount,sand=tool.estNeedSandCount;
            build.Close();building=null;
            run.Open=false;run.Option--;
            bool chosen=run.Next==0&&run.Chosen.HasValue,field=run.Order.Foundations;
            WarnBar(chosen?"这里要铺地基":"附近没有干地，要铺地基",Whereabouts(site.Center)+"  ·  地基 "+blocks+" 块"+(sand>0?"，沙土 "+sand:""),"铺好并建造",()=>{
                run.Fill=true;run.WaitUntil=Time.frameCount+2;building=run;
            },field?"回矿区规划":chosen?"换一处":"自己选位置",()=>{
                if(field)ReopenMine(run.Order,run.Refused);
                else if(chosen)PickAgain(run);
                else PasteByHand(run.Plans[run.Next],run.Shelves,run.Owner,run.Next<run.Numbers.Count?run.Numbers[run.Next]:-1,run.Order);
            });
        }
        void PasteByHand(BlueprintData plan,int[] shelves,Job owner,int number,SiteOrder order){
            string reason=PasteBlock(new Entry{Count=plan.buildings.Length});
            if(reason!=""){WarnBar("还不能建造",reason);return;}
            handOrder=order;pendingShelves=shelves;pendingOwner=owner;pendingNumber=number;pendingLayout=plan;pendingFrame=Time.frameCount+2;Hide();
        }

        // Undo follows parts that drones have finished in the meantime, and
        // forgets removed ones: the game gives their numbers to other objects.
        void TrackBuilt(PlanetFactory f,int entity,int prebuild){
            if(DropBuilt(built,f,-prebuild))built.Parts.Add(entity);
            if(DropBuilt(undoing,f,-prebuild))undoing.Parts.Add(entity);
            if(building!=null&&DropBuilt(building.Result,f,-prebuild))building.Result.Parts.Add(entity);
            if(follow!=null&&follow.Watch.Factory==f)follow.Watch.Built(entity,prebuild);
        }
        void TrackRemoved(PlanetFactory f,int id){
            DropBuilt(built,f,id);DropBuilt(undoing,f,id);
            if(building!=null)DropBuilt(building.Result,f,id);
            if(follow!=null&&follow.Watch.Factory==f)follow.Watch.Removed(id);
        }
        static bool DropBuilt(BuiltPlan plan,PlanetFactory f,int id){
            return plan!=null&&plan.Factory==f&&plan.Parts.Remove(id);
        }
        void UndoBuild(){
            var r=built;built=null;
            if(r==null)return;
            if(!OnGround(LocalId)||!Here(r.Session)||GameMain.localPlanet.factory!=r.Factory){
                WarnBar("撤销不了","星球或存档已变化");return;
            }
            undoing=r;undone=0;pinPlanet=null;CloseMarker();
            // Sheets that were built earlier stay, and so does their list.
            if(follow!=null&&(follow.Key==r||follow.Numbers.IsSubsetOf(r.Numbers)))EndFollow();
            else if(follow!=null&&follow.Key==r.Owner){follow.Numbers.ExceptWith(r.Numbers);CountSheets(follow);}
            if(r.Owner!=null&&r.Owner==job&&r.Numbers.Count>0){
                marked.ExceptWith(r.Numbers);SetPage(r.Numbers[0]%job.Pages.Layouts.Pages.Count);
            }
            ShowBar("正在撤销  "+r.Name,"");
        }
        // Taking down a whole factory in one frame would freeze the game.
        void StepUndo(){
            var r=undoing;
            // PlayerAction_Build.SetFactoryReferences can lose the factory
            // between frames, even before the old planet reference changes.
            if(!OnGround(LocalId)||!Here(r.Session)||GameMain.localPlanet.factory!=r.Factory){undoing=null;CloseBar();return;}
            var build=GameMain.mainPlayer.controller.actionBuild;
            float started=Time.realtimeSinceStartup;
            while(r.Parts.Count>0&&Time.realtimeSinceStartup-started<.012f){
                int id=r.Parts.First();
                r.Parts.Remove(id);
                if(build.DoDismantleObject(id))undone++;
            }
            if(r.Parts.Count>0)return;
            undoing=null;
            ShowBar("已撤销  "+r.Name,"拆掉 "+undone+" 件，材料放回背包");
        }

        // Obstacles and ground, read once per build.
        static readonly Dictionary<int,Vector2> bodySizes=new Dictionary<int,Vector2>();
        static PrefabDesc BodyModel(int model){
            var m=LDB.models.Select(model);
            return m==null?null:m.prefabDesc;
        }
        static Vector2 Body(PrefabDesc d){
            if(d==null)return new Vector2(1,1);
            if(d.isBelt||d.isInserter)return new Vector2(.3f,.3f);
            var shapes=d.buildColliders!=null&&d.buildColliders.Length>0?d.buildColliders:new[]{d.buildCollider};
            float x=.5f,z=.5f;
            foreach(var c in shapes){
                x=Math.Max(x,Math.Abs(c.pos.x)+Math.Abs(c.ext.x));
                z=Math.Max(z,Math.Abs(c.pos.z)+Math.Abs(c.ext.z));
            }
            return new Vector2(x,z);
        }
        // The build boxes of a building as the game has them now, seen from
        // above. A box that stands at an angle counts with the room it takes.
        static double[][] BuildBoxes(int id){
            var item=LDB.items.Select(id);var d=item==null?null:item.prefabDesc;
            if(d==null)return null;
            var all=d.buildColliders!=null&&d.buildColliders.Length>0?d.buildColliders:new[]{d.buildCollider};
            return all.Select(c=>{
                Vector3 x=c.q*new Vector3(c.ext.x,0,0),y=c.q*new Vector3(0,c.ext.y,0),z=c.q*new Vector3(0,0,c.ext.z);
                float wide=Math.Abs(x.x)+Math.Abs(y.x)+Math.Abs(z.x),tall=Math.Abs(x.y)+Math.Abs(y.y)+Math.Abs(z.y),deep=Math.Abs(x.z)+Math.Abs(y.z)+Math.Abs(z.z);
                return new double[]{c.pos.x,c.pos.z,wide,deep,c.pos.y-tall,c.pos.y+tall};
            }).Where(b=>b[2]>.05&&b[3]>.05).ToArray();
        }
        static Vector2 ModelBody(int model){
            Vector2 size;
            if(!bodySizes.TryGetValue(model,out size))bodySizes[model]=size=Body(BodyModel(model));
            return size;
        }
        static Vector2 ItemBody(int item){
            var proto=LDB.items.Select(item);
            return proto==null?new Vector2(1,1):ModelBody(proto.ModelIndex);
        }
        // The way round the planet for a sheet that is as long.
        static SiteGround GroundOf(PlanetData planet,Vector3 around,int cells,bool everywhere){
            return new SiteGround(planet.aux.mainGrid.segment,planet.realRadius,around,SiteSearch.RangeFor(cells,planet.realRadius),everywhere);
        }
        static IEnumerable<int> ReadGround(SiteGround ground,PlanetData planet){
            foreach(var step in ground.Read(planet.factory,ModelBody,BodyModel))yield return step;
            var data=planet.data;
            if(data==null)yield break;
            ground.Terrain(data,DryAbove(planet));
        }
        static float DryAbove(PlanetData planet){
            float dry=planet.realRadius-.3f;
            return planet.waterItemId==0?dry:Math.Max(dry,planet.realRadius+planet.waterHeight-.2f);
        }
    }
}
