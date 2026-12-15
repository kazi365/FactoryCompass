using System;
using System.Linq;
using System.Runtime.Serialization;
using System.Collections.Generic;

namespace FactoryCompass {
    // Offline facades for the catalog, global transport and blueprint list.
    // Components, inventories, counters and station settings use game types.
    static class GameMain { public static GameData data {get{return null;}} }
    static class LDB {
        public static readonly FixtureRecipes recipes=new FixtureRecipes();
        internal sealed class FixtureRecipes {
            public RecipeProto Select(int id){
                var r=(RecipeProto)FormatterServices.GetUninitializedObject(typeof(RecipeProto));
                r.Items=new[]{GameIds.IronIngot};r.ItemCounts=new[]{1};
                r.Results=new[]{GameIds.Gear,GameIds.Hydrogen};r.ResultCounts=new[]{1,2};
                return r;
            }
        }
    }
    class ChainSheets {
        internal ChainSheets Layouts {get{return this;}}
        internal BlueprintData[] Pages;
    }
    public static class DiagnosticClosedLoopTests {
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
            var scan=new FactoryScan();scan.Read(f,0);scan.Read(f,60);
            Check(!scan.Rows.Any(),"transient samples suppressed");
            scan.Read(f,120);scan.Read(f,120);
            Check(scan.Rows.Count(x=>x.Kind==Fault.Matrix&&x.Count==2&&x.Item==6002)==1,"two labs missing red matrix");
            Check(scan.Rows.Count(x=>x.Group==4)==3&&scan.Samples==3,"independent tower symptoms, paused ticks");
            Check(scan.Rows.Single(x=>x.Kind==Fault.Blocked).Item==GameIds.Hydrogen,"blocked co-product, not first output");
            Check(scan.MissingWarper(GameIds.IronIngot).Entity==2&&scan.MissingWarper(GameIds.Gear)==null,"warper must match input");
            tr.stationPool[1].storage[0].count=20;
            Check(scan.MissingWarper(GameIds.IronIngot)==null,"do not blame a stocked station");
            tr.stationPool[1].storage[0].count=0;
            scan.Read(f,5000);Check(scan.Samples==1&&!scan.Rows.Any(),"do not reuse stale observations");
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
        public static void Run(){
            checks=0;Power();Shortage();Logistics();ScanAndLine();
            Console.WriteLine("Diagnostic closed loop OK, {0} assertions",checks);
        }
    }
}
