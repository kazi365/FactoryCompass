// Local test tool: an empty planet, one blueprint built on it by the game's own code, and the game's own production steps.
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Reflection;using UnityEngine;
public partial class World {
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
    public PlanetFactory F;public GameData D;public GameLogic G;public long T;public BuildPreview[] Bp;public int Count;public int[] Entity;
    public long[] Made=new long[12000],Used=new long[12000];
    public static void Put(object o,string f,object v){
        for(var t=o as Type??o.GetType();t!=null;t=t.BaseType){var x=t.GetField(f,All);if(x!=null){x.SetValue(o is Type?null:o,v);return;}var p=t.GetProperty(f,All);if(p!=null&&p.SetMethod!=null){p.SetValue(o is Type?null:o,v);return;}}
        throw new Exception("no field "+f);
    }
    static T New<T>() where T:class=>Load.Raw<T>();
    readonly Cosmos sky;
    /// <summary>To build on a real planet of a whole new game.</summary>
    public World(Cosmos c,PlanetFactory f){sky=c;D=c.D;G=c.G;F=f;}
    public World(int carry,float scale,int stack){
        DeepProfiler.watchEnabled=false;Put(typeof(GameMain),"instance",New<GameMain>());GameMain.instance._running=true;
        if(Load.Files==null){var cfg=New<Configs>();cfg.m_freeMode=new ModeConfig();Host.Register(cfg.m_freeMode);Put(typeof(Configs),"instance",cfg);} // the real settings are there when the game files are
        D=GameMain.data=new GameData();D.gameDesc=New<GameDesc>();D.gameDesc.galaxySeed=1;D.gameDesc.resourceMultiplier=1;
        var h=D.history=New<GameHistoryData>();h.gameData=D;h.recipeUnlocked=new HashSet<int>(LDB.recipes.dataArray.Select(r=>r.ID));h.enemyDropItemUnlocked=new();h.featureKeys=new();h.featureValues=new();h.techStates=new();h.tutorialUnlocked=new();h.pinnedPlanets=new();
        h.labLevel=15;h.storageLevel=8;h.stationPilerLevel=stack;h.inserterStackInput=stack;h.inserterStackOutput=stack;h.inserterStackCountObsolete=8;h.inserterBidirectional=true;h.beltVerticalConstruction=true;h.blueprintLimit=1048576;
        h.logisticDroneSpeed=8;h.logisticDroneSpeedScale=scale;h.logisticDroneCarries=carry;h.logisticShipSailSpeed=400;h.logisticShipSpeedScale=1.5f;h.logisticShipCarries=400;h.logisticShipWarpSpeed=250000;h.logisticShipWarpDrive=true;
        h.logisticCourierSpeed=6;h.logisticCourierSpeedScale=1;h.logisticCourierCarries=4;h.dispenserDeliveryMaxAngle=180;h.miningSpeedScale=1;h.miningCostRate=1;h.techSpeed=1;h.localStationExtraStorage=0;
        var g=D.galaxy=New<GalaxyData>();g.astrosData=new AstroData[1000];g.starCount=1;var star=New<StarData>();star.id=1;star.name="S";star.galaxy=g;g.stars=new[]{star};star.dysonRadius=1;
        var p=new PlanetData{id=103,name="P",radius=200,scale=1,precision=200,segment=5,type=EPlanetType.Desert,star=star,galaxy=g,windStrength=1,luminosity=1,runtimeRotation=Quaternion.identity,runtimeLocalSunDirection=Vector3.forward,gasItems=new int[0],loaded=true,levelized=true,ionHeight=60};
        star.planets=new[]{p};star.planetCount=1;p.aux=new PlanetAuxData(p);p.data=new PlanetRawData(200);p.data.veinPool=new VeinData[16];p.data.veinCursor=1;p.data.vegePool=new VegeData[16];p.data.vegeCursor=1;p.data.modData=p.modData=new byte[p.data.dataLength/2+1];p.veinGroups=new VeinGroup[1];
        for(int i=0;i<p.data.heightData.Length;i++)p.data.heightData[i]=20020;
        D.factories=new PlanetFactory[6];D.dysonSpheres=new DysonSphere[1];
        D.spaceSector=New<SpaceSector>();D.spaceSector.gameData=D;D.spaceSector.skillSystem=New<SkillSystem>();
        var gt=D.galacticTransport=New<GalacticTransport>();gt.gameData=D;gt.SetStationCapacity(16);gt.stationCursor=1;gt.station2stationRoutes=new();gt.astro2astroRoutes=new();gt.astro2astroBans=new();
        var me=New<Player>();Put(D,"mainPlayer",me);var body=new GameObject("Player");Put(me,"gameObject",body);try{Put(me,"transform",body.transform);}catch{}me.position=new Vector3(0,0,-200.2f);me.package=New<StorageComponent>();me.package.grids=new StorageComponent.GRID[1];me.package.size=1;me.deliveryPackage=new DeliveryPackage();
        D.statistics=new GameStatData();D.statistics.gameData=D;D.statistics.production=new ProductionStatistics();D.statistics.production.Init(D);D.statistics.traffic=New<TrafficStatistics>();D.statistics.traffic.gameData=D;D.statistics.traffic.factoryTrafficPool=new AstroTrafficStat[6];D.statistics.traffic.starTrafficPool=new AstroTrafficStat[2];
        D.preferences=new GamePrefsData();D.warningSystem=New<WarningSystem>();D.warningSystem.gameData=D;D.warningSystem.SetWarningCapacity(32);D.warningSystem.warningCursor=1;F=new PlanetFactory();Setup(p);D.factories[0]=F;p.factory=F;p.factoryIndex=0;D.factoryCount=1;D.statistics.production.CreateFactoryStat(0);
        G=New<GameLogic>();G.data=D;G.factories=D.factories;G.factoryCount=1;GameMain.logic=G;
    }
    // PlanetFactory.Init without enemies and weapons
    void Setup(PlanetData p){
        F.index=0;F.gameData=D;F.planet=p;p.factory=F;F.sector=D.spaceSector;F.skillSystem=D.spaceSector.skillSystem;F.landed=true;
        F.SetEntityCapacity(1024);F.SetCraftCapacity(128);F.SetPrebuildCapacity(256);F.SetEnemyCapacity(32);F.hashSystemDynamic=new HashSystem();F.hashSystemStatic=new HashSystem();
        F.cargoContainer=new CargoContainer();F.cargoTraffic=new CargoTraffic(p);F.blockContainer=new MiniBlockContainer();F.factoryStorage=new FactoryStorage(p);F.powerSystem=new PowerSystem(p);F.constructionSystem=new ConstructionSystem(p);
        F.SetVeinCapacity(16);F.veinCursor=1;F.SetVegeCapacity(16);F.vegeCursor=1;F.veinGroups=new VeinGroup[1];F.SetRuinCapacity(32);
        F.factorySystem=new FactorySystem(p);F.enemySystem=New<EnemyDFGroundSystem>();F.enemySystem.bases=new ObjectPool<DFGBaseComponent>();F.combatGroundSystem=New<CombatGroundSystem>();F.defenseSystem=New<DefenseSystem>();F.planetATField=New<PlanetATField>();
        var tr=F.transport=New<PlanetTransport>();tr.gameData=D;tr.planet=p;tr.factory=F;tr.powerSystem=F.powerSystem;tr.player=D.mainPlayer;tr.droneRenderer=New<LogisticDroneRenderer>();tr.courierRenderer=New<LogisticCourierRenderer>();tr.stationCursor=1;tr.dispenserCursor=1;tr.SetStationCapacity(16);tr.SetDispenserCapacity(8);F.platformSystem=New<PlatformSystem>();F.digitalSystem=new DigitalSystem(p);
    }
    // one sheet with its lower left cell on the given grid row and column
    // belts the plan marks as inlet or outlet: item, rate, belt
    public List<(int item,int rate,int belt)> In=new(),Out=new();
    public int Width,Height;
    // A half turn anchors at the last column and row of the occupied rectangle.
    public string Preview(BlueprintData b,int row,int column,bool flip){
        Width=b.dragBoxSize_x;Height=b.dragBoxSize_y;Bp=null;Count=BlueprintUtils.InitBuildPreviewByBPData(b,ref Bp,1);
        if(Count!=b.buildings.Length||Count==0)return "preview count mismatch";
        float yaw=flip?180f:0f;
        if(flip){row+=Height-1;column+=Width-1;}
        float lat=row*BlueprintUtils.GetLatitudeRadPerGrid(200),lng=column*BlueprintUtils.GetLongitudeRadPerGrid(lat,200);
        var dots=new[]{BlueprintUtils.GetDir(lng,lat)*200.2f};var cond=new IntVector4[64];var box=new BPGratBox[64];
        BlueprintUtils.GenerateAreaGratBoxByBPData(b,box,cond,dots,1,yaw,200);
        byte[] reform=null;BlueprintUtils.RefreshBuildPreview(F.planet,b,Bp,ref reform,false,dots,1,cond,yaw,false,200);
        for(int i=0;i<Count;i++)if(Bp[i].condition!=EBuildCondition.Ok)return "part "+i+" "+Bp[i].condition;
        return null;
    }
    public int[] Place(BlueprintData b,int row,int column,bool flip){
        string why=Preview(b,row,column,flip);
        if(why!=null)throw new InvalidDataException(why);
        for(int i=0;i<Count;i++){
            var q=Bp[i];
            if(q.isConnNode)q.lrot=Maths.SphericalRotation(q.lpos,0f);
            var c=default(PrebuildData);c.protoId=(short)q.item.ID;c.modelIndex=(short)q.desc.modelIndex;c.pos=q.lpos;c.pos2=q.lpos2;c.rot=q.lrot;c.rot2=q.lrot2;c.tilt=q.tilt;c.pickOffset=(short)q.inputOffset;c.insertOffset=(short)q.outputOffset;c.recipeId=q.recipeId;c.filterId=q.filterId;
            c.InitParametersArray(q.paramCount);for(int j=0;j<q.paramCount;j++)c.parameters[j]=q.parameters[j];c.content=q.content;q.objId=-F.AddPrebuildDataWithComponents(c);
        }
        for(int i=0;i<Count;i++){var q=Bp[i];
            if(q.output!=null)F.WriteObjectConn(q.objId,q.outputFromSlot,true,q.output.objId,q.outputToSlot);
            if(q.input!=null)F.WriteObjectConn(q.objId,q.inputToSlot,false,q.input.objId,q.inputFromSlot);
        }
        Entity=new int[Count]; // the game's instant build works from the last part to the first; building drones take what is near
        if(Environment.GetEnvironmentVariable("SIM_ORDER")=="up")for(int i=0;i<Count;i++)Entity[i]=Finish(-Bp[i].objId);else for(int i=Count-1;i>=0;i--)Entity[i]=Finish(-Bp[i].objId);
        var fedBy=new HashSet<BuildPreview>();for(int i=0;i<Count;i++)if(Bp[i].output!=null&&Bp[i].desc.isBelt)fedBy.Add(Bp[i].output);
        var fromArm=new HashSet<BuildPreview>();for(int i=0;i<Count;i++)if(!Bp[i].desc.isBelt&&Bp[i].output!=null)fromArm.Add(Bp[i].output);
        for(int i=0;i<Count;i++){var q=Bp[i];if(!q.desc.isBelt||q.paramCount<1||q.parameters[0]<=0||q.parameters[0]>=12000)continue;int belt=F.entityPool[Entity[i]].beltId;
            var m=(q.parameters[0],q.paramCount>1?q.parameters[1]:0,belt);if(q.output==null)Out.Add(m);else if(!fedBy.Contains(q)&&q.input==null&&!fromArm.Contains(q))In.Add(m);}
        return Entity;
    }
    // PlanetFactory.BuildFinally without the player, the terrain and the story
    public int Finish(int prebuild){
        var c=F.prebuildPool[prebuild];var e=default(EntityData);e.protoId=c.protoId;e.modelIndex=c.modelIndex;e.pos=c.pos;e.rot=c.rot;e.alt=e.pos.magnitude;e.tilt=c.tilt;
        int id=F.AddEntityDataWithComponents(e,prebuild);F.hashSystemStatic.RemoveObjectFromBucket(F.prebuildPool[prebuild].hashAddress);F.prebuildPool[prebuild].SetNull();F.ClearObjectConn(-prebuild);Array.Clear(F.prebuildConnPool,prebuild*16,16);F.prebuildRecycle[F.prebuildRecycleCursor++]=prebuild;if(F.prebuildCount==0){F.prebuildCursor=1;F.prebuildRecycleCursor=0;}
        if(F.entityPool[id].beltId>0)F.OnBeltBuilt(id);if(F.entityPool[id].inserterId>0)F.OnInserterBuilt(id);if(LDB.items.Select(e.protoId).prefabDesc.addonType!=0)F.OnAddonBuilt(id);
        return id;
    }
    // outside power: one wind turbine per network with as much power as is asked for
    public int Power(){
        var w=LDB.items.Select(2203);w.prefabDesc.genEnergyPerTick=2000000000L;int n=0;var ps=F.powerSystem;int top=ps.nodeCursor;var done=new HashSet<int>();
        for(int i=1;i<top;i++){var node=ps.nodePool[i];if(node.id!=i||!done.Add(node.networkId))continue;
            var c=default(PrebuildData);var up=node.powerPoint.normalized;c.protoId=2203;c.modelIndex=(short)w.ModelIndex;c.pos=(up+Vector3.Cross(up,Vector3.up).normalized*.02f).normalized*200.2f;c.rot=c.rot2=Maths.SphericalRotation(c.pos,0f);c.pos2=c.pos;c.InitParametersArray(0);
            Finish(F.AddPrebuildDataWithComponents(c));n++;}
        return n;
    }
    public void Step(){
        if(sky!=null){sky.Step();T=sky.T;return;}
        G.timei=T;GameMain.instance.timei=T;var st=D.statistics.production.factoryStatPool[0];
        if(G.factoryCount>1)D.galacticTransport.GameTick(T); // sends the ships off
        G.FactoryPowerSystemGameTick();G.FactoryStationInput();G.FactorySystemFacilityGameTick();G.FactoryTransportGameTick();G.FactorySystemLabOutputToNext();G.FactorySystemInserterGameTick();
        G.FactoryStorageGameTick();G.FactoryTankGameTick();G.FactoryCargoPathGameTick();G.FactorySplitterGameTick();G.FactoryCargoTrafficMiscGameTick();G.FactoryTransportOutput();
        for(int i=0;i<LDB.items.dataArray.Length;i++){int k=LDB.items.dataArray[i].ID;int a=st.productRegister[k],b=st.consumeRegister[k];if(a!=0){Made[k]+=a;st.productRegister[k]=0;}if(b!=0){Used[k]+=b;st.consumeRegister[k]=0;}}
        T++;
    }
}
