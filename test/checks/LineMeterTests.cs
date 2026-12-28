using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace FactoryCompass {
    // The sampler and all factory components come from production code and
    // the game's managed assemblies. Only the catalog and page list are fake.
    static class GameMain { public static GameData data {get{return null;}} }
    static class LDB {
        public static readonly FixtureRecipes recipes=new FixtureRecipes();
        internal sealed class FixtureRecipes {
            public RecipeProto Select(int id){
                var r=(RecipeProto)FormatterServices.GetUninitializedObject(typeof(RecipeProto));
                switch(id) {
                    case 5:
                        r.Items=new[]{GameIds.IronIngot};
                        r.ItemCounts=new[]{1};
                        r.Results=new[]{GameIds.Gear};
                        break;
                    case 97:
                        r.Items=new[]{GameIds.IronIngot,GameIds.Gear,GameIds.MagneticCoil};
                        r.ItemCounts=new[]{2,1,1};
                        r.Results=new[]{GameIds.Motor};
                        break;
                    case 98:
                        r.Items=new[]{GameIds.Motor,GameIds.MagneticCoil};
                        r.ItemCounts=new[]{2,2};
                        r.Results=new[]{GameIds.Turbine};
                        break;
                    default: throw new ArgumentException("Unexpected recipe "+id);
                }
                r.ResultCounts=new[]{1};
                return r;
            }
        }
    }
    class ChainSheets {
        internal ChainSheets Layouts {get{return this;}}
        internal BlueprintData[] Pages;
    }

    // Feed known counters to the production sampler. No simulation of belt
    // traffic or inference about the underlying cause of low production.
    public static class LineMeterTests {
        static int checks;
        static T Blank<T>() {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
        static void Check(bool ok,string desc) {
            if(!ok)throw new Exception(desc);checks++;
        }
        static bool Equal(double a,double b){return Math.Abs(a-b)<1e-8;}
        static void RunCycles(FactorySystem sys,int gears,int motors,int turbines) {
            for(int i=1;i<=15;i++){
                int group=i<=4?gears:i<=11?motors:turbines;
                int number=i<=4?4:i<=11?7:4;
                int slot=i<=4?i-1:i<=11?i-5:i-12;
                sys.assemblerPool[i].cycleCount=group/number+(slot<group%number?1:0);
            }
        }
        public static void Run(){
            checks=0;
            const int gi=GameIds.Gear,mi=GameIds.Motor,ti=GameIds.Turbine,iron=GameIds.IronIngot,coil=GameIds.MagneticCoil;
            var f=Blank<PlanetFactory>();var sys=Blank<FactorySystem>();f.factorySystem=sys;
            var p=Blank<PowerSystem>();f.powerSystem=p;
            p.netCursor=p.consumerCursor=2;var net=Blank<PowerNetwork>();net.id=1;net.consumerRatio=1;
            p.netPool=new[]{null,net};p.consumerPool=new PowerConsumerComponent[2];p.consumerPool[1].id=p.consumerPool[1].networkId=1;
            var bp=Blank<BlueprintData>();
            bp.buildings=Enumerable.Range(1,15).Select(i=>new BlueprintBuilding{itemId=2304,recipeId=i<=4?5:i<=11?97:98}).ToArray();
            var a=new Acceptance(f,new ChainSheets{Pages=new[]{bp}});
            f.entityPool=new EntityData[17];f.entityCursor=17;
            sys.assemblerCursor=16;sys.assemblerPool=new AssemblerComponent[17];
            for(int i=1;i<=16;i++){
                f.entityPool[i].id=i;f.entityPool[i].powerConId=1;f.entityPool[i].protoId=2304;
                sys.assemblerPool[i]=new AssemblerComponent{id=i,entityId=i,pcId=1,recipeId=i<=4?5:i<=11?97:98,
                   recipeType=ERecipeType.Assemble,served=new[]{8,8,8},produced=new[]{0},replicating=true};
            }
            // A slot reused during a load no longer owns the old component.
            for(int i=1;i<15;i++)f.entityPool[i].assemblerId=i;
            var own=new Acceptance(f,new ChainSheets{Pages=new[]{bp}},new HashSet<int>(Enumerable.Range(1,15)));
            own.Sample(0);Check(!own.Complete&&own.Count==14,"do not read components without a reverse entity link");
            f.entityPool[15].assemblerId=15;
            own.Sample(60);Check(own.Complete,"component linked after load");
            // A regular turbine consumes two motors and two coils. Count each
            // shared input at the machines that used it, once per ordinary cycle.
            a.Sample(0);
            Check(a.Complete&&a.Count==15,"all fifteen machines matched");
            RunCycles(sys,96,96,48);a.Sample(3600);
            Check(Equal(a.Rates[ti],48)&&Equal(a.Rates[gi],96)&&Equal(a.Rates[mi],96),"48 observed with 96 gears and motors");
            Check(Equal(a.Consumed[iron],288)&&Equal(a.Consumed[coil],192),"48 observed cycle example, shared totals");
            Check(a.Observed==0&&a.Symptoms.Count==0,"sparse points cannot prove continuous stalls");
            RunCycles(sys,296,296,148);sys.assemblerPool[15].extraCycleCount=7;a.Sample(7200);
            Check(Equal(a.Rates[ti],107)&&Equal(a.Consumed[iron],600)&&Equal(a.Consumed[coil],400),"extra cycles use no materials");
            // Adjacent observations must agree on both the item and the fault.
            for(int i=5;i<=11;i++){
                sys.assemblerPool[i].replicating=false;
                sys.assemblerPool[i].served[2]=0;
            }
            a.Sample(7260);a.Sample(7320);a.Sample(7380);a.Sample(7380);
            Check(Equal(a.Starved,14)&&a.Symptoms.Single().Count==7&&Equal(a.WaitingFor[coil],14),"two intervals, seven coil waiters");
            sys.assemblerPool[5].served[0]=0;a.Sample(7440);a.Sample(7500);
            Check(Equal(a.Starved,27)&&Equal(a.WaitingFor[coil],26)&&Equal(a.WaitingFor[iron],1),"no cross-material attribution");
            net.consumerRatio=.4;a.Sample(7560);a.Sample(7620);
            Check(Equal(a.Unpowered,15)&&Equal(a.Starved,27),"grid outage separate");
            net.consumerRatio=1;
            var blocked=Blank<RecipeExecuteData>();
            typeof(RecipeExecuteData).GetField("timeSpend").SetValue(blocked,100);
            typeof(RecipeExecuteData).GetField("products").SetValue(blocked,new[]{ti});
            typeof(RecipeExecuteData).GetField("productCounts").SetValue(blocked,new[]{1});
            for(int i=5;i<=11;i++)sys.assemblerPool[i].replicating=true;
            sys.assemblerPool[12].replicating=false;sys.assemblerPool[12].time=100;
            sys.assemblerPool[12].recipeExecuteData=blocked;sys.assemblerPool[12].produced[0]=10;
            a.Sample(7680);a.Sample(7740);
            Check(Equal(a.Blocked,1)&&a.Symptoms.Single().Item==ti,"one blocked assembler second");
            sys.assemblerPool[12].replicating=true;sys.assemblerPool[12].produced[0]=0;
            for(int i=1;i<=60;i++)a.Sample(7740+60*i);
            Check(Equal(a.Blocked,0)&&Equal(a.Starved,0)&&Equal(a.Unpowered,0)&&Equal(a.Observed,60),"expire initial symptoms");
            // A partial or changed cohort must discard the old rolling window.
            sys.assemblerPool[4].recipeId=0;a.Sample(11400);
            Check(!a.Complete&&a.Count==14&&a.Rates.Count==0&&a.Consumed.Count==0&&a.Observed==0,"partial upstream clears totals");
            sys.assemblerPool[4].recipeId=5;a.Sample(11460);
            Check(a.Complete&&a.Seconds==0,"new minute after repair");
            RunCycles(sys,416,416,208);a.Sample(15060);
            Check(Equal(a.Consumed[iron],360)&&Equal(a.Consumed[coil],240),"post-repair 60 per minute");
            sys.assemblerCursor=17;a.Sample(15120);
            Check(!a.Complete&&a.Seconds==0&&a.Consumed.Count==0,"surplus matching assembler invalidates tracking");
            sys.assemblerCursor=16;a.Sample(15180);
            sys.assemblerPool[5].cycleCount=0;a.Sample(15240);
            Check(a.Seconds==0&&!a.Consumed.Any(),"counter rollback");
            a.Reset();a.Sample(15300);
            sys.assemblerPool[5].cycleCount=2;a.Sample(15420);sys.assemblerPool[5].cycleCount=61;a.Sample(18960);
            Check(Equal(a.Consumed[coil],60)&&Equal(a.Consumed[iron],120),"uneven boundary, shared interpolation");
            Check(a.Observed==1,"partial interval clipped at left boundary");
            // The same sheet twice is one line of thirty machines.
            f.entityPool=new EntityData[31];f.entityCursor=31;
            sys.assemblerPool=new AssemblerComponent[31];
            for(int i=1;i<=30;i++){
                int k=(i-1)%15+1;
                f.entityPool[i].id=i;f.entityPool[i].powerConId=1;f.entityPool[i].protoId=2304;
                sys.assemblerPool[i]=new AssemblerComponent{id=i,entityId=i,pcId=1,recipeId=k<=4?5:k<=11?97:98,
                   recipeType=ERecipeType.Assemble,served=new[]{8,8,8},produced=new[]{0},replicating=true};
            }
            sys.assemblerCursor=1;
            var twice=new Acceptance(f,new ChainSheets{Pages=new[]{bp}});twice.Repeat(1,2);
            sys.assemblerCursor=16;twice.Sample(0);Check(twice.Complete&&twice.Times==1&&twice.Total==15,"one copy stands");
            sys.assemblerCursor=20;twice.Sample(60);Check(!twice.Complete&&twice.Times==2,"the second copy is under way");
            sys.assemblerCursor=31;twice.Sample(120);Check(twice.Complete&&twice.Count==30&&twice.Total==30,"both copies stand");
            for(int i=12;i<=15;i++)sys.assemblerPool[i].cycleCount=sys.assemblerPool[i+15].cycleCount=12;
            twice.Sample(3720);Check(Equal(twice.Rates[ti],96),"both copies count");
            Console.WriteLine("Line meter OK, "+checks+" offline checks. Synthetic counters only.");
        }
    }
}
