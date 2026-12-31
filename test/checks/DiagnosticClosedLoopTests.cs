using System;
using System.Linq;
using System.Runtime.Serialization;
using System.Collections.Generic;

namespace FactoryCompass {
    // Offline facades for the catalog, global transport and blueprint list.
    // Components, inventories, counters and station settings use game types.
    static class GameMain {
        public static GameData data;
        public static string gameName {get{return data==null?"":data.gameName;}}
        public static long gameTick {get{return 3600;}}
        public static PlanetData localPlanet;
        public static readonly PlayerStub mainPlayer=new PlayerStub();
        internal sealed class PlayerStub {
            public PlayerStub controller {get{return this;}}
            public PlayerStub actionBuild {get{return this;}}
            public PlayerStub blueprintPasteTool {get{return this;}}
            public EBlueprintMode blueprintMode=EBlueprintMode.Paste;
            public BlueprintData blueprint;
        }
    }
    static class World { public static bool Playing {get{return GameMain.data!=null;}} }
    static class LDB {
        public static readonly FixtureRecipes recipes=new FixtureRecipes();
        public static readonly FixtureItem items=new FixtureItem();
        internal sealed class FixtureItem {
            public FixtureItem Select(int id){return new FixtureItem{CanBuild=id>2000&&id<3000||id==1131};}
            public bool CanBuild;
            public FixtureItem prefabDesc {get{return this;}}
            public bool isStorage=true,isStation=false,isTank=false,isFractionator=false;
        }
        internal sealed class FixtureRecipes {
            public RecipeProto Select(int id){
                var r=(RecipeProto)FormatterServices.GetUninitializedObject(typeof(RecipeProto));
                r.Items=new[]{GameIds.IronIngot};r.ItemCounts=new[]{1};
                r.Results=new[]{GameIds.Gear,GameIds.Hydrogen};r.ResultCounts=new[]{1,2};
                // Above the recipes of the game: the number is the product.
                if(id>1000){r.Results=new[]{id};r.ResultCounts=new[]{1};}
                return r;
            }
        }
    }
    class ChainSheets {
        internal ChainSheets Layouts {get{return this;}}
        internal BlueprintData[] Pages;
    }
    // Exercise the actual game events, without starting a scene or player.
    public sealed partial class Assistant {
        static WeakReference SessionRef(){return new WeakReference(GameMain.data);}
        // Direct building follows the same two events for its undo.
        void TrackBuilt(PlanetFactory f,int entity,int prebuild){}
        void TrackRemoved(PlanetFactory f,int id){}
        // So does the small window that follows a plan placed by hand.
        internal BlueprintData handPlan;
        void NoteHandPart(int id){}
        static bool Here(WeakReference reference){
            if(injectSiteErrors)throw new InvalidOperationException("injected event failure");
            return reference!=null&&reference.Target==GameMain.data;
        }
        // Windows can keep a deleted file for a moment while a virus scanner has
        // it open. A leftover folder must not hide the result of the check.
        static void DropFolder(string folder){
            for(int i=0;i<20&&System.IO.Directory.Exists(folder);i++){
                try{System.IO.Directory.Delete(folder,true);return;}
                catch(System.IO.IOException){System.Threading.Thread.Sleep(100);}
                catch(UnauthorizedAccessException){System.Threading.Thread.Sleep(100);}
            }
        }
        internal void PlacementChecks(PlanetFactory f,Action<bool,string> check){
            GameMain.localPlanet=f.planet;f.planet.factory=f;
            GameMain.mainPlayer.blueprint=(BlueprintData)FormatterServices.GetUninitializedObject(typeof(BlueprintData));
            pendingShelves=new[]{GameIds.Hydrogen,GameIds.Gear};
            SiteRoot=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(SiteRoot);
            GameMain.data.gameDesc=(GameDesc)FormatterServices.GetUninitializedObject(typeof(GameDesc));
            GameMain.data.gameDesc.creationTime=new DateTime(10);GameMain.data.gameDesc.galaxySeed=11;
            testPath=ShopArchive.Slot(SiteRoot,10,11,"A",PlanSpec.Hash);
            siteOwner=this;AfterGameLoad("A",true);
            Func<FactoryPlace> result=()=>{
                var site=FactoryPlace.At(f,3,9,PlaceKind.Box,3);
                NoteSource(site);return site;
            };
            f.prebuildPool=new PrebuildData[3];f.prebuildCursor=3;
            f.prebuildPool[1]=new PrebuildData{id=1,protoId=f.entityPool[3].protoId,pos=f.entityPool[3].pos};
            try{
                WatchPlacement(pendingShelves);
                injectSiteErrors=true;
                try{f.NotifyPrebuildChange(1,1);f.OnBuildEntity(3,1);f.OnDismantleObject(3);f.OnKillObject(0,3);}
                finally{injectSiteErrors=false;}
                check(siteErrors==4,"all four game event callbacks catch and log even when logging fails");
                check(!result().Placed,"preview has no world marker");
                f.NotifyPrebuildChange(1,1);
                check(!result().Placed,"construction is still pending");
                f.OnDismantleObject(-1);f.OnBuildEntity(3,1);
                check(!result().Placed,"cancelled prebuild id may be reused");
                f.NotifyPrebuildChange(1,1);StopWatchingPaste();
                f.OnBuildEntity(3,1);
                check(result().Placed&&result().Shop,"actual construction after exiting paste mode");
                f.OnDismantleObject(3);
                check(!result().Placed,"dismantled shop");
                WatchPlacement(null);f.NotifyPrebuildChange(1,1);
                f.OnBuildEntity(3,1);
                check(result().Placed&&!result().Shop,"single line tag");
                f.OnKillObject(0,3);
                check(!result().Placed,"destroyed station");
                SiteRoundTrip(f,check);
                SaveSlotChecks(f,check);
                StopWatchingBuild();
                check(watching==null&&siteSession==null&&builtSites.Count==0&&queuedSites.Count==0,"release subscriptions and records");
            }finally{
                StopWatchingBuild();
                siteOwner=null;
                DropFolder(SiteRoot);
                GameMain.localPlanet=null;
            }
        }
    }
    public static partial class DiagnosticClosedLoopTests {
        static int checks;
        static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
        static void Check(bool pass,string label){
            if(!pass)throw new Exception(label);
            checks++;
        }
        static RecipeExecuteData Recipe(){
            var r=Empty<RecipeExecuteData>();
            typeof(RecipeExecuteData).GetField("timeSpend").SetValue(r,100);
            typeof(RecipeExecuteData).GetField("products").SetValue(r,new[]{GameIds.Gear,GameIds.Hydrogen});
            typeof(RecipeExecuteData).GetField("productCounts").SetValue(r,new[]{1,2});
            return r;
        }
        static PowerNetwork Net(int id,double ratio,long required,long served){
            var n=Empty<PowerNetwork>();n.id=id;n.consumerRatio=ratio;n.energyRequired=required;n.energyServed=served;
            return n;
        }
        static void Power(){
            var p=Empty<PowerSystem>();
            p.netPool=new[]{null,Net(1,.9,1000000,990000),Net(2,.98,1000000,980000),
                Net(3,.5,40000,20000),Net(4,1,100000,900000),Net(0,.1,10000000,0)};
            p.netCursor=p.netPool.Length;p.netPool[1].energyExport=100000;
            var grid=DiagnosticClosedLoop.Grid(p);
            Check(grid.Count==2&&grid.Action==Remedy.AddPower&&Math.Abs(grid.Amount-7.8)<1e-9,"MW, export, threshold, isolated networks");
            p.netPool[1].consumerRatio=p.netPool[3].consumerRatio=1;
            Check(DiagnosticClosedLoop.Grid(p)==null,"98% boundary and idle slots");
            Check(new Diagnosis(Fault.Unpowered,1,0,1).Action==Remedy.Inspect,"unconnected consumer is not a generation deficit");
            Check(DiagnosticClosedLoop.Primary(new[]{new Diagnosis(Fault.Input,1,1,30),grid})==grid,"power takes precedence");
        }
        static void Shortage(){
            int item=GameIds.IronIngot;
            var need=DiagnosticClosedLoop.Input(Fault.Input,17,item,2,10,42,80,120);
            Check(need.Action==Remedy.MakeItem&&need.Item==item&&need.Amount==32&&need.Entity==17,"net deficit route");
            Check(DiagnosticClosedLoop.Input(Fault.Input,2,item,1,10,0,30,70).Amount==30,"nominal fallback");
            Check(DiagnosticClosedLoop.Input(Fault.Input,2,item,1,10,0,0,70.25).Amount==70.25,"idle inlet fallback");
            Check(DiagnosticClosedLoop.Input(Fault.Input,2,item,1,10,0,0,0).Action==Remedy.Inspect,"no invented deficit");
            Check(DiagnosticClosedLoop.Deviation(90,120)==-.25&&DiagnosticClosedLoop.Deviation(125,100)==.25,"signed deviation");
            var block=new Diagnosis(Fault.Blocked,42,GameIds.Hydrogen,1);
            Check(DiagnosticClosedLoop.Primary(new[]{need,block})==block&&DiagnosticClosedLoop.Primary(new[]{block,need})==block,"stable upstream cause");
        }
        static StationComponent Station(){
            var s=Empty<StationComponent>();
            s.id=1;s.gid=77;s.entityId=2;s.pcId=1;s.isStellar=true;s.warperNecessary=true;
            s.storage=new[]{new StationStore{itemId=GameIds.IronIngot,localLogic=ELogisticStorage.Demand,remoteLogic=ELogisticStorage.Demand}};
            return s;
        }
        static void Logistics(){
            var s=Station();var senders=new HashSet<int>();
            var missing=DiagnosticClosedLoop.Station(s,senders,senders).ToList();
            Check(missing.Select(x=>x.Kind).SequenceEqual(new[]{Fault.Drone,Fault.Vessel,Fault.Warper}),"drone, ship, warper");
            Check(missing[2].Item==GameIds.SpaceWarper&&missing.All(x=>x.Entity==2),"tower identity");
            senders.Add(GameIds.IronIngot);s.warperCount=10;
            Check(!DiagnosticClosedLoop.Station(s,senders,senders).Any(),"supplier can dispatch");
            senders.Clear();s.workDroneCount=1;s.idleShipCount=2;
            Check(!DiagnosticClosedLoop.Station(s,senders,senders).Any(),"working and idle fleet");
            Check(DiagnosticClosedLoop.MissingMatrices(new[]{6001,6002,6003,6004},new[]{1,2,0,4},new[]{1,1,0,0})
                .SequenceEqual(new[]{6002,6004}),"research points and multiple deficits");
        }
        static void ScanAndLine(){
            var f=Empty<PlanetFactory>();var sys=Empty<FactorySystem>();f.factorySystem=sys;
            var p=Empty<PowerSystem>();f.powerSystem=p;
            p.netCursor=p.consumerCursor=2;p.netPool=new[]{null,Net(1,1,1000,1000)};
            p.consumerPool=new PowerConsumerComponent[2];p.consumerPool[1].id=p.consumerPool[1].networkId=1;
            f.entityPool=new EntityData[5];f.entityCursor=5;
            for(int i=1;i<=4;i++){f.entityPool[i].id=i;f.entityPool[i].powerConId=1;}
            f.entityPool[1].protoId=2303;f.entityPool[2].stationId=1;
            var bp=Empty<BlueprintData>();bp.buildings=new[]{new BlueprintBuilding{itemId=2303,recipeId=1}};
            var a=new Acceptance(f,new ChainSheets{Pages=new[]{bp}});
            var recipe=Recipe();
            sys.assemblerCursor=2;sys.assemblerPool=new AssemblerComponent[2];
            sys.assemblerPool[1]=new AssemblerComponent{id=1,entityId=1,pcId=1,recipeId=1,recipeExecuteData=recipe,
                recipeType=ERecipeType.Refine,served=new[]{0},produced=new[]{0,39},time=100};
            var tr=Empty<PlanetTransport>();f.transport=tr;tr.stationPool=new[]{null,Station()};tr.stationCursor=2;
            LabComponent.matrixIds=new[]{6001,6002};LabComponent.matrixPoints=new[]{1,2};
            sys.labCursor=3;sys.labPool=new LabComponent[3];
            for(int i=1;i<=2;i++)sys.labPool[i]=new LabComponent{id=i,entityId=i+2,pcId=1,researchMode=true,techId=1,matrixServed=new[]{1,0}};
            var scan=new FactoryScan();scan.Read(f,0);
            Check(!scan.Rows.Any()&&scan.Found.Count==3&&scan.Found.All(x=>x.Group==4&&x.Hits<3),"list what is a state after one sample, marked as new");
            scan.Read(f,60);
            Check(!scan.Rows.Any(),"transient samples suppressed");
            Check(scan.Found.Any(x=>x.Kind==Fault.Matrix&&x.Count==2)&&scan.Found.Any(x=>x.Kind==Fault.Blocked)&&scan.Found.All(x=>x.Hits<3),
                "waiting and blocked machines are listed as new after two samples in a row");
            var early=DiagnosticPriority.WithNew(scan.Observations,scan.ProducerCounts,false,false,id=>false);
            Check(early.Count>0&&early.All(x=>x.Fresh)&&!DiagnosticPriority.Rank(scan.Observations,scan.ProducerCounts,false,id=>false).Any(),
                "new findings are ranked only when asked for, and carry the mark");
            scan.Read(f,120);scan.Read(f,120);
            Check(scan.Rows.Count(x=>x.Group==4)==3&&scan.Samples==3,"independent tower symptoms, paused ticks");
            Check(!scan.Settled&&!scan.Rows.Any(x=>x.Kind==Fault.Matrix||x.Kind==Fault.Blocked),
                "a pause between two batches is not a fault");
            for(int t=180;t<600;t+=60)scan.Read(f,t);
            Check(!scan.Settled&&!scan.Rows.Any(x=>x.Kind==Fault.Matrix||x.Kind==Fault.Blocked),"flow signals must last ten seconds");
            scan.Read(f,600);
            Check(scan.Settled&&scan.Seconds==10&&scan.Samples==11,"ten seconds observed");
            Check(scan.Used.SetEquals(new[]{GameIds.IronIngot,6001,6002}),"recipe inputs and researched matrices are in use");
            Check(scan.Rows.Count(x=>x.Kind==Fault.Matrix&&x.Count==2&&x.Item==6002)==1,"two labs missing red matrix");
            Check(scan.Rows.Single(x=>x.Kind==Fault.Blocked).Item==GameIds.Hydrogen,"blocked co-product, not first output");
            Check(!scan.Due(f,600)&&scan.Due(f,690),"paused frames do not schedule a new diagnostic sample");
            Check(scan.Found.Count==scan.Rows.Count&&scan.Found.All(x=>x.Hits>=3),"what was new is confirmed after ten seconds");
            Background(f,sys);Cycles(f,sys);
            var next=new FactoryScan();
            sys.assemblerPool[1].speed=2;
            int work=0;
            foreach(var step in next.Sample(f,660,scan))work++;
            var trouble=DiagnosticPriority.Rank(next.Observations,next.ProducerCounts,false,id=>false);
            Check(work>2&&scan.Samples==11&&next.Samples==12&&trouble.Single(x=>x.Kind==Fault.Blocked).Lost==144,
                "time-sliced snapshot, actual speed and co-product loss");
            Check(scan.MissingWarper(GameIds.IronIngot).Entity==2&&scan.MissingWarper(GameIds.Gear)==null,"warper must match input");
            tr.stationPool[1].storage[0].count=20;
            Check(scan.MissingWarper(GameIds.IronIngot)==null,"do not blame a stocked station");
            tr.stationPool[1].storage[0].count=0;
            // Walk to the marked machine, repair one of the labs, come back.
            sys.labPool[1].matrixServed[1]=2;
            Check(scan.Recent(f,5000)&&!scan.Recent(f,599)&&!scan.Recent(Empty<PlanetFactory>(),5000),"findings belong to one factory and moment");
            scan.Read(f,5000);
            Check(scan.Samples==12&&scan.Seconds==15&&scan.Rows.Single(x=>x.Kind==Fault.Matrix).Count==1&&
                scan.Rows.Any(x=>x.Kind==Fault.Blocked),"keep what still holds, drop what was repaired, count no absence");
            sys.labPool[1].matrixServed[1]=0;
            scan.Read(f,50000);Check(scan.Samples==1&&!scan.Settled&&!scan.Rows.Any(),"do not reuse stale observations");
            Check(!scan.Exports.Any(),"a demand slot sends nothing out");
            var bins=tr.stationPool[1].storage;bins[0].localLogic=ELogisticStorage.Supply;bins[0].max=100;bins[0].count=99;
            scan.Read(f,50060);Check(scan.Exports.SetEquals(new[]{GameIds.IronIngot}),"a tower with room for more to send out");
            bins[0].count=100;scan.Read(f,50120);Check(!scan.Exports.Any(),"a full tower wants no more");
            bins[0].localLogic=ELogisticStorage.Demand;bins[0].max=bins[0].count=0;
            Check(DiagnosticClosedLoop.BlockedProduct(recipe,new[]{0,38},100,ERecipeType.Refine)==0&&
                  DiagnosticClosedLoop.BlockedProduct(recipe,new[]{0,39},99,ERecipeType.Refine)==0,"not blocked before completion or limit");
            Check(DiagnosticClosedLoop.BlockedProduct(recipe,new[]{99,99},100,ERecipeType.Smelt)==GameIds.Hydrogen,"smelting stock plus batch limit");
            Check(DiagnosticClosedLoop.BlockedProduct(recipe,new[]{19,18},100,ERecipeType.Research,20000)==0&&
                DiagnosticClosedLoop.BlockedProduct(recipe,new[]{20,18},100,ERecipeType.Research,20000)==GameIds.Gear,"lab speed adjusted output limit");
            a.Sample(0);a.Sample(120);
            Check(a.Symptoms.Single().Kind==Fault.Blocked&&a.Symptoms.Single().Item==GameIds.Hydrogen,"line blockage");
            sys.assemblerPool[1].produced[1]=0;sys.assemblerPool[1].time=0;
            a.Sample(180);a.Sample(240);
            Check(a.Symptoms.Single().Kind==Fault.Input&&a.Symptoms.Single().Item==GameIds.IronIngot,"line input shortage");
            p.netPool[1].consumerRatio=.93;p.netPool[1].energyServed=930;
            a.Sample(300);a.Sample(360);
            Check(a.Symptoms.Single().Kind==Fault.Unpowered&&FactoryScan.HasDeficit(f,1),"affected grid only");
            p.netPool[1].consumerRatio=1;sys.assemblerPool[1].replicating=true;
            a.Reset();a.Sample(1000);sys.assemblerPool[1].cycleCount=2;a.Sample(1120);
            sys.assemblerPool[1].cycleCount=60;sys.assemblerPool[1].extraCycleCount=1;a.Sample(4660);
            Check(a.Seconds==60&&a.Rates[GameIds.Gear]==60,"rolling minute across uneven intervals, including bonus");
            a.Sample(9000);Check(a.Seconds==0&&!a.Rates.Any(),"stale window discarded");
            Check(sys.assemblerPool[1].cycleCount==60&&sys.labPool[1].matrixServed[1]==0&&tr.stationPool[1].storage[0].count==0,"read-only sampling");
        }
        // With the panel closed the planet is read less often. A machine that
        // happens to pause at every one of a few samples is not a fault.
        static void Background(PlanetFactory f,FactorySystem sys){
            var store=typeof(FactoryScan).GetField("history",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            var key=store.FieldType.GetGenericArguments()[0];
            Check(key.IsValueType&&typeof(IEquatable<>).MakeGenericType(key).IsAssignableFrom(key),
                "polling a factory must not allocate a tuple or box a key for each symptom");
            var quiet=new FactoryScan();
            // Polled every frame, as the plugin does.
            for(int t=0;t<=660;t++)if(quiet.Due(f,t,false))quiet.Read(f,t);
            quiet.Read(f,720);
            Check(quiet.Settled&&quiet.Rows.Any(x=>x.Kind==Fault.Blocked),"ten seconds on the planet are enough before the page opens");
            Check(!quiet.Due(f,869,false)&&quiet.Due(f,1020,false)&&quiet.Due(f,820),"every three to five seconds in the background, about every second on the page");
            sys.assemblerPool[1].replicating=true;quiet.Read(f,960);
            Check(!quiet.Rows.Any(x=>x.Kind==Fault.Blocked),"a machine that runs again drops out");
            sys.assemblerPool[1].replicating=false;
            int first=1200,seen=0;
            for(int t=first;t<first+240*7;t+=240){quiet.Read(f,t);seen++;}
            Check(seen==7&&!quiet.Rows.Any(x=>x.Kind==Fault.Blocked),"seven sparse samples do not confirm a wait");
            Check(quiet.Settled&&quiet.Found.Any(x=>x.Kind==Fault.Blocked&&x.Hits<3),"but the page already lists it as new");
            quiet.Read(f,first+240*7);
            Check(quiet.Rows.Any(x=>x.Kind==Fault.Blocked)&&quiet.Settled,"eight do");
            // The machine stops while the first ten seconds are still running.
            for(int stop=60;stop<=840;stop+=20){
            var late=new FactoryScan();sys.assemblerPool[1].replicating=true;
            bool shown=false;int settled=0;
            for(int t=0;t<2100;t++){
                if(t==stop)sys.assemblerPool[1].replicating=false;
                if(!late.Due(f,t))continue;
                late.Read(f,t);
                bool listed=late.Found.Any(x=>x.Kind==Fault.Blocked);
                Check(listed||!shown,"a stopped machine does not vanish from the list while it is being confirmed");
                shown|=listed;if(late.Settled)settled++;
            }
            Check(shown&&settled>1&&late.Rows.Any(x=>x.Kind==Fault.Blocked),"and is confirmed in the end");
            }
            // Reading a very large planet takes long, so samples are sparse.
            var slow=new FactoryScan();
            for(int t=0;t<840;t+=120)slow.Read(f,t);
            Check(!slow.Settled&&slow.Found.Any(x=>x.Kind==Fault.Blocked),"too few samples are no all-clear");
            slow.Read(f,840);
            Check(slow.Settled&&slow.Rows.Any(x=>x.Kind==Fault.Blocked),"settled and confirmed at the same time");
            // Missing power is a state. It is new after one sample at any time.
            var idle=new FactoryScan();
            for(int t=0;t<=900;t+=60)idle.Read(f,t);
            var net=f.powerSystem.netPool[1];net.consumerRatio=.5;idle.Read(f,960);
            Check(idle.Settled&&idle.Found.Any(x=>x.Kind==Fault.Unpowered&&x.Hits<3)&&!idle.Rows.Any(x=>x.Kind==Fault.Unpowered),"a power failure is listed at once");
            net.consumerRatio=1;
        }
        // Machines that pause once per cycle for three tenths of it. Reading at
        // a fixed interval meets some of them at the same point every time.
        static void Cycles(PlanetFactory f,FactorySystem sys){
            var old=sys.assemblerPool;int count=sys.assemblerCursor;var entities=f.entityPool;int cursor=f.entityCursor;
            int[] cycles={40,60,74,80,81,90,120,150,180,240,300,360,480};
            int n=cycles.Length*10+1;
            sys.assemblerPool=new AssemblerComponent[n];sys.assemblerCursor=n;
            f.entityPool=new EntityData[n+4];f.entityCursor=n+4;
            for(int i=1;i<n+4;i++){f.entityPool[i]=entities[Math.Min(i,4)];f.entityPool[i].id=i;}
            for(int i=1;i<n;i++){sys.assemblerPool[i]=old[1];sys.assemblerPool[i].id=i;sys.assemblerPool[i].entityId=i;}
            foreach(bool viewed in new[]{false,true}){
                var scan=new FactoryScan();int samples=0;
                for(int t=0;t<18000;t++){
                    if(!scan.Due(f,t,viewed))continue;
                    for(int i=1;i<n;i++){
                        int cycle=cycles[(i-1)/10],phase=(t+(i-1)%10*cycle/10)%cycle;
                        sys.assemblerPool[i].replicating=phase*10>=cycle*3;
                    }
                    scan.Read(f,t);samples++;
                    Check(!scan.Rows.Any(x=>x.Kind==Fault.Blocked),"a pause in every cycle is not a fault, tick "+t+(viewed?" on the page":" in the background"));
                }
                Check(samples>50,"enough samples");
            }
            sys.assemblerPool=old;sys.assemblerCursor=count;f.entityPool=entities;f.entityCursor=cursor;
        }
        static void Priority(){
            var generator=new PowerGeneratorComponent{fuelMask=1};
            int[][] needs={null,new[]{12},new[]{15,16}};
            Check(FactoryScan.FuelTarget(generator,needs)==12,"locate the sole compatible fuel even after the last rod is gone");
            generator.fuelMask=2;
            Check(FactoryScan.FuelTarget(generator,needs)==0,"ambiguous fuel has no invented target");
            generator.curFuelId=16;
            Check(FactoryScan.FuelTarget(generator,needs)==16,"prefer observed fuel");
            var rows=new[]{
                new Observation{Kind=Fault.GeneratorFuel,Hits=3,Entity=2,Item=1,Product=21},
                new Observation{Kind=Fault.GeneratorFuel,Hits=4,Entity=3,Item=1,Product=21},
                new Observation{Kind=Fault.Matrix,Hits=3,Entity=4,Item=8},
                new Observation{Kind=Fault.Input,Hits=3,Entity=5,Product=8,Item=9},
                new Observation{Kind=Fault.Input,Hits=3,Entity=6,Product=8,Item=9},
                new Observation{Kind=Fault.Blocked,Hits=8,Entity=7,Product=10,Item=10},
                new Observation{Kind=Fault.Unpowered,Hits=2,Entity=8},
                new Observation{Kind=Fault.Other,Hits=8,Entity=9},
                new Observation{Kind=Fault.Drone,Hits=3,Entity=11,Item=11}};
            var producers=new Dictionary<int,int>{{8,2}};
            var cards=DiagnosticPriority.Rank(rows,producers,false,id=>false);
            Check(cards.Count==3&&cards[0].Entities.SequenceEqual(new[]{2,3}),"group fuel and suppress normal storage or transient signals");
            Check(cards[1].Kind==Fault.Drone&&cards[2].Item==9&&cards[2].Downstream==8,"actionable upstream shortage");
            producers[8]=3;
            Check(DiagnosticPriority.Rank(rows,producers,false,id=>false).Count==4,"do not infer a shared cause from partial production");
            rows[4].Item=8;rows[4].Product=9;producers[8]=producers[9]=1;
            Check(DiagnosticPriority.Rank(rows,producers,true,id=>true).Count==6,"cycles neither hang nor hide alerts");
            rows[6].Hits=3;
            var grid=DiagnosticPriority.Rank(rows,producers,true,id=>true);
            Check(grid.Single(i=>i.Kind==Fault.Grid).Entities.SequenceEqual(new[]{8})&&!grid.Any(i=>i.Kind==Fault.Unpowered),"one card per grid issue");
        }
        // Eight of ten machines run. The last two on the belt wait for item 2.
        // What is new must neither complete a confirmed card nor replace it.
        static void News(){
            Func<int,Fault,int,int,int,Observation> see=(id,kind,item,product,seen)=>new Observation{
                Entity=id,Kind=kind,Group=2,Item=item,Product=product,Seen=seen,Hits=seen>=8?3:2,Shown=true};
            var makers=new Dictionary<int,int>{{5,2},{7,3},{8,3}};
            Func<Observation[],List<FocusIssue>> rank=rows=>DiagnosticPriority.WithNew(rows,makers,false,false,id=>false);
            var one=rank(new[]{see(1,Fault.Blocked,5,5,20),see(2,Fault.Blocked,5,5,4)});
            Check(one.Count==1&&one[0].Fresh,"the last producer to stop has just stopped, so the block is new");
            Check(!rank(new[]{see(1,Fault.Blocked,5,5,20),see(2,Fault.Blocked,5,5,9)}).Single().Fresh,"both for long enough");
            // Three machines wait for item 7. All makers of 7 now wait for 6.
            var chain=new List<Observation>();
            for(int id=1;id<=3;id++){chain.Add(see(id,Fault.Input,7,8,20));chain.Add(see(id+3,Fault.Input,6,7,4));}
            var both=rank(chain.ToArray());
            Check(both.Count==2&&!both[0].Fresh&&both[0].Item==7&&both[1].Fresh&&both[1].Item==6,"a confirmed card stays, the new lead comes after it");
            foreach(var row in chain){row.Seen=20;row.Hits=3;}
            var root=rank(chain.ToArray()).Single();
            Check(root.Item==6&&!root.Fresh&&root.Downstream==7,"once confirmed the lead takes over");
            var count=rank(new[]{see(1,Fault.Input,7,8,20),see(2,Fault.Input,7,8,4)}).Single();
            Check(count.Entities.Count==1&&!count.Fresh,"a confirmed card counts confirmed machines only");
            // Item 8 is used here, nobody waits for it and one maker still runs.
            var extra=DiagnosticPriority.WithNew(new[]{see(1,Fault.Input,7,8,4)},makers,false,false,id=>false,new HashSet<int>{8}).Single();
            Check(extra.Fresh&&extra.Spare,"a surplus machine is known as surplus from the start");
            var grid=DiagnosticPriority.WithNew(new Observation[0],makers,false,true,id=>false).Single();
            Check(grid.Kind==Fault.Grid&&grid.Fresh,"a grid that has just run short");
        }
        static void Surplus(){
            var rows=new List<Observation>{
                new Observation{Kind=Fault.Input,Group=2,Hits=3,Entity=9,Product=5,Item=2,Lost=60,Outputs=new[]{5,6}},
                new Observation{Kind=Fault.Input,Group=2,Hits=3,Entity=10,Product=5,Item=2,Lost=60,Outputs=new[]{5,6}},
                new Observation{Kind=Fault.Warper,Group=4,Hits=3,Entity=20,Product=30,Item=31}};
            var made=new Dictionary<int,int>{{5,10},{6,10}};
            var used=new HashSet<int>{5};var exports=new HashSet<int>{7};
            Func<List<FocusIssue>> rank=()=>DiagnosticPriority.Rank(rows,made,false,id=>false,used,exports);
            Func<FocusIssue> iron=()=>rank().Single(i=>i.Item==2);
            Check(iron().Spare&&iron().Total==10&&iron().Entities.Count==2&&iron().Lost==0&&rank().Last().Item==2,
                "surplus machines claim no lost output and rank last");
            used.Remove(5);
            Check(!iron().Spare&&iron().Total==10&&iron().Lost==120,"rockets and sails have no visible consumer, so do not call them surplus");
            used.Add(6);
            Check(iron().Spare,"a co-product can be the one in use");
            used.Add(5);
            foreach(int wanted in new[]{5,6}){
                rows.Add(new Observation{Kind=Fault.Input,Group=2,Hits=2,Entity=40,Product=50,Item=wanted});
                Check(!iron().Spare&&iron().Lost==120&&rank()[0].Item==2,"a waiting consumer of either product makes it a bottleneck");
                rows[3].Hits=1;
                Check(iron().Spare,"a consumer pausing in one sample does not");
                rows.RemoveAt(3);
                exports.Add(wanted);
                Check(!iron().Spare&&iron().Lost==120,"a tower with room for more to send out does");
                exports.Remove(wanted);
            }
            for(int id=1;id<=8;id++)rows.Add(new Observation{Kind=Fault.Input,Group=2,Hits=1,Entity=id,Product=5,Item=2});
            Check(iron().Spare,"running machines that pause in one sample still run");
            foreach(var row in rows)row.Hits=Math.Max(row.Hits,2);
            Check(!iron().Spare,"machines that stop are counted before they are confirmed");
            rows.RemoveRange(3,8);
            rows.Add(new Observation{Kind=Fault.Other,Group=4,Hits=1,Entity=41,Product=5,Item=5});
            Check(!iron().Spare,"an empty delivery box also needs the product");
            rows[3]=new Observation{Kind=Fault.GeneratorFuel,Group=1,Hits=1,Entity=42,Product=60,Item=5};
            Check(!iron().Spare,"so does a generator without fuel");
            rows.RemoveAt(3);
            for(int id=1;id<=8;id++)rows.Add(new Observation{Kind=Fault.Unpowered,Group=1,Hits=1,Entity=id,Product=5,Item=5});
            Check(!iron().Spare,"machines without power are not running");
            rows.RemoveRange(3,8);
            for(int id=1;id<=8;id++)rows.Add(new Observation{Kind=Fault.Input,Group=2,Hits=3,Entity=id,Product=5,Item=2,Lost=60});
            Check(!iron().Spare&&iron().Total==10&&iron().Entities.Count==10&&iron().Lost==600,"a stopped line is never surplus");
        }
        static void Flights(){
            var target=Station();var source=Station();
            source.entityId=91;source.storage[0].localLogic=ELogisticStorage.Supply;
            source.storage[0].count=800;target.storage[0].max=300;
            var flights=new LocalFlights();flights.Include(source);
            target.droneDock=new UnityEngine.Vector3(0,200,0);
            source.droneDock=new UnityEngine.Vector3(200,0,0);
            target.tripRangeDrones=.5;target.idleDroneCount=2;
            int a,r,s;
            Check(flights.OutOfRange(target,target.storage[0],out a,out r,out s)&&a==90&&r==60&&s==91,"degrees from cosine");
            source.workDroneCount=1;source.tripRangeDrones=-1;
            Check(!flights.OutOfRange(target,target.storage[0],out a,out r,out s),"supplier can dispatch instead");
            source.workDroneCount=0;target.storage[0].localOrder=2;
            Check(!flights.OutOfRange(target,target.storage[0],out a,out r,out s),"ignore in-flight supplies");
            target.storage[0].localOrder=0;
            var close=Station();close.storage=source.storage;close.droneDock=new UnityEngine.Vector3(40,190,0);
            flights.Include(close);
            Check(!flights.OutOfRange(target,target.storage[0],out a,out r,out s),"second reachable source");
        }
        static void Locations(){
            var f=Empty<PlanetFactory>();var planet=Empty<PlanetData>();planet.id=17;planet.name="Local";
            typeof(PlanetFactory).GetProperty("planet").SetValue(f,planet,null);
            GameMain.data=Empty<GameData>();GameMain.data.factories=new[]{f};GameMain.data.factoryCount=1;
            f.entityPool=new EntityData[6];f.entityCursor=6;
            for(int i=1;i<=5;i++){f.entityPool[i].id=i;f.entityPool[i].protoId=12;f.entityPool[i].pos=new UnityEngine.Vector3(i,200,1);}
            var s=f.factorySystem=Empty<FactorySystem>();
            s.assemblerCursor=2;s.assemblerPool=new AssemblerComponent[2];
            s.assemblerPool[1]=new AssemblerComponent{id=1,entityId=1,recipeId=1};
            s.labCursor=2;s.labPool=new LabComponent[2];
            s.labPool[1]=new LabComponent{id=1,entityId=2,recipeId=1,researchMode=true};
            var fs=f.factoryStorage=Empty<FactoryStorage>();
            var b=Empty<StorageComponent>();b.id=1;b.entityId=3;b.size=3;b.grids=new StorageComponent.GRID[3];
            int item=GameIds.Hydrogen;
            b.grids[0].itemId=b.grids[1].itemId=item;b.grids[0].count=1;b.grids[1].count=5;
            b.grids[2].filter=item;
            f.entityPool[3].storageId=1;fs.storageCursor=2;fs.storagePool=new[]{null,b};
            var tower=Station();tower.entityId=4;tower.storage[0].itemId=item;tower.storage[0].count=200;
            var tr=f.transport=Empty<PlanetTransport>();tr.stationCursor=2;tr.stationPool=new[]{null,tower};
            f.entityPool[1].assemblerId=1;f.entityPool[4].stationId=1;
            var hits=new List<FactoryPlace>();foreach(var step in FactoryLocations.Scan(f,item,hits)){}
            Check(FactoryLocations.Current(hits[0])&&hits[0].Tick==3600,"direct lookup uses the component identity");
            Check(hits.Count==3&&hits.Single(h=>!h.Stock).Entity==1,"co-product production and no research labs");
            var box=hits.Single(h=>h.Kind==PlaceKind.Box);
            Check(box.Amount==6&&FactoryLocations.Current(box),"sum real grids only");
            var remote=FactoryPlace.At(f,5,item,PlaceKind.Box,400);remote.Planet=18;remote.Shop=true;remote.Placed=true;
            var sorted=FactoryPlace.Ranked(hits.Where(h=>h.Stock).Concat(new[]{remote}),17,new UnityEngine.Vector3(),true).ToArray();
            Check(sorted[0]==box&&sorted[2].Kind==PlaceKind.Demand&&sorted[1]==remote,"prefer a local box, separate demand stock");
            b.grids[0].count=b.grids[1].count=0;
            box.Shop=true;
            Check(!FactoryLocations.Current(box),"empty storage must not remain a pickup point");
            f.entityPool[1].pos=new UnityEngine.Vector3(2,190,1);
            Check(!FactoryLocations.Current(hits[0]),"do not mark recycled entity id");
            s.assemblerPool=new AssemblerComponent[4097];s.assemblerCursor=4097;
            s.assemblerPool[4096]=new AssemblerComponent{id=4096,entityId=1,recipeId=1};
            var sparse=new List<FactoryPlace>();
            var scan=FactoryLocations.Scan(f,item,sparse).GetEnumerator();
            Check(scan.MoveNext()&&scan.MoveNext()&&sparse.Count==0,"single sparse planet yields within an empty pool");
            while(!ScanBudget.Step(ref scan,ScanBudget.Deadline())){}
            Check(sparse.Single(x=>x.Kind==PlaceKind.Producer).Component==4096,"resume single planet to final slot");
            new Assistant().PlacementChecks(f,Check);
            GameMain.data=null;
            Check(!FactoryLocations.Current(hits[0]),"clear locations across sessions");
        }
        static UnityEngine.Vector3 OnPlanet(double degrees,double turn,double height){
            double a=degrees*Math.PI/180,b=turn*Math.PI/180;
            return new UnityEngine.Vector3((float)(Math.Sin(a)*Math.Cos(b)*height),(float)(Math.Cos(a)*height),(float)(Math.Sin(a)*Math.Sin(b)*height));
        }
        // A machine that the planet hides must not be outlined on empty ground.
        static void MarkerPlacement(){
            // A wide deck above a narrow shaft. The deck must be inside the
            // silhouette from every azimuth without widening the base.
            var tower=MarkerView.TowerOutline(new[]{
                new UnityEngine.Vector3(4,-1,0),new UnityEngine.Vector3(3,18,0),
                new UnityEngine.Vector3(2,27,0),new UnityEngine.Vector3(0,27,14),
                new UnityEngine.Vector3(0,30,14),new UnityEngine.Vector3(2,34,0)});
            Check(tower!=null&&tower.Length<120&&tower.All(v=>v.y>=0&&v.y!=18),"keep only the exposed tower profile");
            for(int i=0;i<360;i++){
                double angle=i*Math.PI/180;
                Func<UnityEngine.Vector3,double> reach=v=>v.x*Math.Cos(angle)+v.z*Math.Sin(angle);
                double deck=tower.Max(reach),foot=tower.Where(v=>v.y==0).Max(reach);
                Check(deck>=13.999&&deck<14.3&&foot>=3.999&&foot<4.1,"tower deck and foot fit from every side");
            }
            Check(MarkerView.TowerOutline(new UnityEngine.Vector3[0])==null,"empty mesh needs fallback bounds");
            var ship=new UnityEngine.Bounds(new UnityEngine.Vector3(0,1,2),new UnityEngine.Vector3(4,2,6));
            var corners=MarkerView.BoxCorners(ship);
            Check(corners.Length==8&&corners.Distinct().Count()==8&&corners.Contains(ship.min)&&corners.Contains(ship.max),
                "docked hull includes the offset from its pivot");
            Check(MarkerView.BoxCorners(new UnityEngine.Bounds())==null,"missing model falls back to selection bounds");
            const float ground=199.5f;
            var random=new System.Random(41);int hidden=0;
            for(int i=0;i<600;i++){
                var eye=OnPlanet(random.NextDouble()*180,random.NextDouble()*360,201+random.NextDouble()*90);
                var at=OnPlanet(random.NextDouble()*180,random.NextDouble()*360,200+random.NextDouble()*35);
                // Walk the line of sight instead of trusting the same formula.
                double lowest=double.MaxValue;
                for(int k=0;k<=4000;k++)lowest=Math.Min(lowest,(eye+(at-eye)*(k/4000f)).magnitude);
                if(Math.Abs(lowest-ground)<.05)continue;
                UnityEngine.Vector3 edge;bool beyond=MarkerView.Beyond(eye,at,ground,out edge);
                Check(beyond==lowest<ground,"horizon test disagrees with the line of sight");
                if(!beyond){Check(edge==at,"a target in sight keeps its own place");continue;}
                hidden++;
                Check(Math.Abs(edge.magnitude-ground)<.01&&Math.Abs(UnityEngine.Vector3.Dot((edge-eye).normalized,edge.normalized))<.002,"point where the view touches the ground");
                Check(Math.Abs(UnityEngine.Vector3.Dot(UnityEngine.Vector3.Cross(eye,at).normalized,edge))<.05&&
                    UnityEngine.Vector3.Angle(edge,at)<UnityEngine.Vector3.Angle(eye,at),"horizon point lies on the way to the target");
            }
            Check(hidden>200&&hidden<560,"both cases were covered");
            UnityEngine.Vector3 far;
            Check(MarkerView.Beyond(OnPlanet(0,0,214),OnPlanet(180,0,202),ground,out far)&&Math.Abs(far.magnitude-ground)<.01,"exactly on the far side");
            Check(!MarkerView.Beyond(OnPlanet(0,0,199),OnPlanet(20,0,202),ground,out far),"a camera below ground level hides nothing");
            // Reported in game: 111 m is past the horizon and 43 m is not.
            Check(MarkerView.Beyond(OnPlanet(-9,0,214.2),OnPlanet(32.2,0,202.5),ground,out far)&&
                !MarkerView.Beyond(OnPlanet(-9,0,214.2),OnPlanet(12.3,0,202.5),ground,out far),"distances from the test report");
            var screen=new UnityEngine.Vector2(1920,1080);
            var small=MarkerView.Outline(new UnityEngine.Vector2(958,300),new UnityEngine.Vector2(962,304),6,48,screen);
            Check(small.width==48&&small.height==48&&small.center==new UnityEngine.Vector2(960,302),"distant machine keeps a visible outline");
            var large=MarkerView.Outline(new UnityEngine.Vector2(-500,-900),new UnityEngine.Vector2(2600,1900),6,48,screen);
            Check(large.xMin==6&&large.yMin==6&&large.xMax==1914&&large.yMax==1074,"corners of a near tower stay on screen");
            for(int y=0;y<1080;y+=7)for(int size=48;size<1100;size+=60)for(int lift=0;lift<240;lift+=40){
                var frame=MarkerView.Outline(new UnityEngine.Vector2(900,y),new UnityEngine.Vector2(1000,y+size),6,48,screen);
                float top=MarkerView.LabelTop(frame,frame.yMin-lift,62,22,screen.y);
                Check(top>=0&&top+62<=screen.y,"label stays on screen");
                bool room=frame.yMin>=95||screen.y-frame.yMax>=106;
                Check(!room||top+62<=frame.yMin||top>=frame.yMax,"label leaves the machine free when there is room");
            }
            Check(MarkerView.LabelTop(new UnityEngine.Rect(900,500,60,60),400,38,22,1080)==362,"label sits on the lifted anchor");
            // The edge arrow used to disappear under the label at either side.
            for(int i=0;i<360;i+=3)foreach(float width in new[]{180f,290f,430f}){
                double a=i*Math.PI/180;var aim=new UnityEngine.Vector2((float)Math.Cos(a),(float)Math.Sin(a));
                aim*=Math.Min(770/Math.Max(.01f,Math.Abs(aim.x)),430/Math.Max(.01f,Math.Abs(aim.y)));
                var way=(-aim).normalized;var center=aim+way*MarkerView.Clearance(way,width,62,28);
                Check(Math.Abs(center.x-aim.x)>=width/2+27.9f||Math.Abs(center.y-aim.y)>=31+27.9f,"label covers the edge arrow");
                Check(Math.Abs(center.x)+width/2<960&&Math.Abs(center.y)+31<540,"label next to the arrow stays on screen");
            }
        }
        public static void Run(){
            checks=0;Power();Shortage();Logistics();ScanAndLine();
            Priority();News();Surplus();Flights();Locations();Shops();Clustering();Impact();MarkerPlacement();
            Console.WriteLine("Diagnostic closed loop OK, {0} assertions",checks);
        }
    }
}
