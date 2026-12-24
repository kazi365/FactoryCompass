// A whole new game from its seed number, without screen and player: real planets, ground, veins, ships and dark fog, moved on by the game's own steps.
using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using System.Reflection;using UnityEngine;
public sealed class Cosmos {
    public readonly GameData D;public readonly GameLogic G;public long T;public static List<string> Odd=new();
    static void Try(string n,Action a){try{a();}catch(Exception e){while(e.InnerException!=null)e=e.InnerException;Odd.Add(n+": "+e.GetType().Name+" "+e.Message+"\n"+string.Join("\n",(e.StackTrace??"").Split('\n').Take(5)));}}
    static T New<T>() where T:class=>Load.Raw<T>();
    // the order of GameData.NewGame
    public Cosmos(GameDesc desc){
        DeepProfiler.watchEnabled=false;var main=New<GameMain>();World.Put(typeof(GameMain),"instance",main);main._running=true;World.Put(main,"_gpuiManager",New<GPUInstancingManager>());
        D=GameMain.data=new GameData();D.patch=23;D.account=AccountData.NULL;D.gameName="";D.gameDesc=desc;
        D.galaxy=UniverseGen.CreateGalaxy(desc);Try("plants",D.galaxy.SetVegetationCollectionActive);
        D.preferences=new GamePrefsData();Try("preferences",()=>D.preferences.Init(D));D.history=new GameHistoryData();Try("history",()=>D.history.Init(D));
        D.spaceSector=new SpaceSector();Try("space",()=>D.spaceSector.Init(D));Try("space drawing",Blank);D.galacticTransport=new GalacticTransport();Try("ships",()=>D.galacticTransport.Init(D));
        D.galacticDigital=new GalacticDigitalSystem();Try("digital",()=>D.galacticDigital.Init(D));
        D.dysonSpheres=new DysonSphere[D.galaxy.starCount];D.factories=new PlanetFactory[desc.starCount*6];D.factoryCount=0;
        Try("player",()=>{var me=New<Player>();World.Put(D,"mainPlayer",me);var body=new GameObject("Player");World.Put(me,"gameObject",body);World.Put(me,"transform",body.transform);me.position=new Vector3(0,0,-200.2f);
            me.package=New<StorageComponent>();me.package.grids=new StorageComponent.GRID[1];me.package.size=1;me.deliveryPackage=new DeliveryPackage();me.deliveryPackage.Init();me.isAlive=true;me.uRotation=Quaternion.identity;});
        Try("mecha",()=>{var me=D.mainPlayer;me.mecha=new Mecha();me.mecha.Init(D,me);});
        D.statistics=new GameStatData();Try("statistics",()=>D.statistics.Init(D));D.warningSystem=New<WarningSystem>();D.warningSystem.gameData=D;D.warningSystem.SetWarningCapacity(32);D.warningSystem.warningCursor=1;D.trashSystem=New<TrashSystem>();Try("litter",()=>D.trashSystem=new TrashSystem(D));
        G=new GameLogic();G.data=D;G.main=main;GameMain.logic=G;G.factories=D.factories;G.history=D.history;G.preferences=D.preferences;G.statistics=D.statistics;G.galaxy=D.galaxy;G.sector=D.spaceSector;
        Try("preferences 2",D.preferences.SetForNewGame);Try("history 2",D.history.SetForNewGame);Try("space 2",D.spaceSector.SetForNewGame);Try("ships 2",D.galacticTransport.SetForNewGame);Try("digital 2",D.galacticDigital.SetForNewGame);Try("statistics 2",D.statistics.SetForNewGame);
    }
    // One tick in the game's own order: GameLogic.OnGameLogicFrame on one thread. Left out: account 301, touch 501, player 601, sound 3900, warnings 4100, story 4301, settings 4401.
    static readonly int[] Order={701,751,801,1001,1100,1201,1250,1301,1321,1350,1400,1601,1651,1700,1751,1800,2000,2101,2121,2200,2259,2300,2401,2501,2601,2701,2801,3001,3100,3151,3201,3301,3320,3321,3351,3401,3501,3601,3701,3801,4001,4201};
    readonly HashSet<string> broken=new();
    // a step that fails is named once and left out from then on, so that a result never hides it
    public readonly Dictionary<string,long> Cost=new();static readonly bool trace=Environment.GetEnvironmentVariable("SIM_TRACE")=="1";
    void Do(string n,Action a){if(broken.Contains(n))return;long at=trace?Stopwatch.GetTimestamp():0;try{a();}catch(Exception e){broken.Add(n);while(e.InnerException!=null)e=e.InnerException;Odd.Add($"tick {T} step {n}: {e.GetType().Name} {e.Message}\n"+string.Join("\n",(e.StackTrace??"").Split('\n').Take(6)));}if(trace){Cost.TryGetValue(n,out var x);Cost[n]=x+Stopwatch.GetTimestamp()-at;}}
    public void Step(){
        G.timei=T;G.timef=T/60.0;G.timei_once=T;G.timef_once=T/60.0;G.main.timei=T;G.deltaTime=1f/60f;G.deltaTime_lf=1.0/60.0;G.isPrologue=T==0;EnemyUnitComponent.gameTick=T;G.factoryCount=D.factoryCount;
        Do("combat settings",G.CollectCombatSettings);Do("planets",()=>D.galaxy.UpdatePoses(T/60.0));
        Do("statistics",()=>D.statistics.PrepareTick(T));Do("history",D.history.PrepareTick);Do("space",G.SpaceSectorPrepare);Do("digital",G.DigitalSystemPrepare);
        foreach(int k in Order)Do(k.ToString(),()=>G.OnGameLogicFrame(k,-1,1));T++;
    }
    // enemies and fleets write their place on the screen into these; nobody looks
    void Blank(){
        var m=New<SectorModel>();var g=New<SSGPUInstancingManager>();g.objectRenderers=new SpaceObjectRenderer[ModelProto.maxModelIndex+64];
        for(int i=0;i<g.objectRenderers.Length;i++){var r=New<SpaceDynamicRenderer>();r.instPool=new SPACEOBJECT[4];r.extraPool=new Vector4[4];g.objectRenderers[i]=r;}
        World.Put(m,"gpuiManager",g);World.Put(m,"starmapgpuiManager",New<StarmapGPUInstancingManager>());D.spaceSector.model=m;D.spaceSector.physics=New<SectorPhysics>();
    }
    /// <summary>All made or used so far on one planet.</summary>
    public long Total(PlanetFactory f,int item,bool used=false){var s=D.statistics.production.factoryStatPool[f.index];int i=s.productIndices[item];return i<=0?0:s.productPool[i].total[used?13:6];}
    /// <summary>The factory of a planet, its ground made first.</summary>
    public PlanetFactory Factory(PlanetData p){
        if(p.factory!=null)return p.factory;if(p.data==null)Ground.Make(p);p.loaded=true;PlanetFactory f=null;Try("factory "+p.id,()=>f=D.GetOrCreateFactory(p)); // runs like a planet the player is away from
        G.factoryCount=D.factoryCount;return f;
    }
}
public static partial class Scene {
    // a whole new game left to itself, with dark fog when minutes are given
    public static void Cosmos(string seed,string stars,string fog){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));var t=Stopwatch.StartNew();int min=fog.Length>0?int.Parse(fog):0;var d=Ground.Desc(int.Parse(seed),int.Parse(stars),1);d.isPeaceMode=min==0;Host.Quiet=true;
        var c=new Cosmos(d);var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);var f=c.Factory(p);Console.WriteLine($"new game in {t.ElapsedMilliseconds} ms: {c.D.galaxy.starCount} stars, {c.D.galaxy.stars.Sum(s=>s.planetCount)} planets, veins on the start planet {f.veinCursor-1}");
        t.Restart();for(int i=1;i<=Math.Max(1,min)*3600;i++){c.Step();if(min>0&&(i%36000==0||i==min*3600)){
            var hives=c.D.spaceSector.dfHivesByAstro.Where(h=>h!=null&&h.isAlive).ToArray();var bases=c.D.factories.Where(x=>x!=null).Select(x=>x.enemySystem).ToArray();
            var relays=hives.SelectMany(h=>Enumerable.Range(1,h.relays.cursor-1).Select(k=>h.relays.buffer[k])).Where(r=>r!=null&&r.id>0).ToArray();
            Console.WriteLine($"  {i/3600} min: {hives.Length} hives with {hives.Sum(h=>h.builders.count)} parts and {hives.Sum(h=>h.units.count)} ships, {relays.Length} relays: {relays.Count(r=>r.stage==-2)} docked, {relays.Count(r=>r.stage==2)} landed; {bases.Sum(x=>x.bases.count)} bases on {bases.Count(x=>x.bases.count>0)} planets with {bases.Sum(x=>x.builders.count)} parts and {bases.Sum(x=>x.units.count)} units, {f.enemySystem.bases.count} on the start planet");}}
        Console.WriteLine($"{Math.Max(1,min)} minutes of game in {t.ElapsedMilliseconds} ms");foreach(var o in global::Cosmos.Odd)Console.WriteLine("odd "+o);foreach(var x in c.Cost.OrderByDescending(x=>x.Value).Take(8))Console.WriteLine($"  step {x.Key}: {x.Value*1000/Stopwatch.Frequency} ms");Missing();
    }
}
