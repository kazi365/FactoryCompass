// Mining, oil, water and ships on the real planets of a new game.
using System;using System.Collections.Generic;using System.Diagnostics;using System.Linq;using UnityEngine;
public partial class World {
    // one building straight on the ground, the way the game finishes a blueprint part
    public int Build(PlanetFactory f,int item,Vector3 at,int[] settings=null,float yaw=0,int filter=0){
        var p=LDB.items.Select(item);var c=default(PrebuildData);c.protoId=(short)item;c.modelIndex=(short)p.ModelIndex;c.pos=c.pos2=at.normalized*200.2f;c.rot=c.rot2=Maths.SphericalRotation(c.pos,yaw);c.filterId=filter;
        c.InitParametersArray(settings==null?0:settings.Length);for(int i=0;settings!=null&&i<settings.Length;i++)c.parameters[i]=settings[i];
        var old=F;F=f;try{return Finish(f.AddPrebuildDataWithComponents(c));}finally{F=old;}
    }
    /// <summary>The spot and turn from which a miner reaches the most veins of one kind, by the game's own rule.</summary>
    public (Vector3 at,float yaw,int[] veins) Best(int item,EVeinType type){
        var d=LDB.items.Select(item).prefabDesc;var all=Enumerable.Range(1,F.veinCursor-1).Where(i=>F.veinPool[i].id==i&&F.veinPool[i].type==type).ToArray();(Vector3 at,float yaw,int[] veins) best=(default,0,new int[0]);
        foreach(var g in all.GroupBy(i=>F.veinPool[i].groupIndex))foreach(int i in g)for(int turn=0;turn<8;turn++){
            var at=F.veinPool[i].pos.normalized*200.2f;float yaw=turn*45;var rot=Maths.SphericalRotation(at,yaw);at=(at+rot*Vector3.forward*(d.isVeinCollector?10f:3.2f)).normalized*200.2f;var pose=new Pose(at,Maths.SphericalRotation(at,yaw));
            var got=g.Where(v=>MinerComponent.IsTargetVeinInRange(F.veinPool[v].pos,pose,d)).ToArray();if(got.Length>best.veins.Length)best=(at,yaw,got);}
        return best;
    }
}
public static partial class Scene {
    static string Stock(StationComponent s)=>string.Join(" ",s.storage.Where(x=>x.itemId>0).Select(x=>x.itemId+":"+x.count+"/"+x.max+" "+x.remoteLogic+" order "+x.remoteOrder));
    static string Rate(double x)=>x.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture);
    // one of each machine that takes something out of the ground, ten minutes
    public static void Mining(string seed,string stars,string minutes){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;var c=new Cosmos(Ground.Desc(int.Parse(seed),int.Parse(stars),1));var p=c.D.galaxy.PlanetById(c.D.galaxy.birthPlanetId);var f=c.Factory(p);var w=new World(c,f);var fs=f.factorySystem;
        int min=minutes.Length>0?int.Parse(minutes):10;var on=new List<(string name,int item,int miner,double rule)>();var box=new Dictionary<int,int>();var own=new Dictionary<int,StationComponent>();
        void Machine(string name,int item,int product,EVeinType type,int[] head=null){
            Vector3 at;float yaw=0;int[] veins;if(type==EVeinType.None){at=Enumerable.Range(0,p.data.dataLength).Where(i=>Math.Abs(p.data.heightData[i]*.01-p.realRadius)<.1).Select(i=>p.data.vertices[i]*200.2f).First();veins=new int[0];}
            else if(type==EVeinType.Oil){int v=Enumerable.Range(1,f.veinCursor-1).Where(i=>f.veinPool[i].type==type).OrderByDescending(i=>f.veinPool[i].amount).First();veins=new[]{v};at=f.veinPool[v].pos;}
            else (at,yaw,veins)=w.Best(item,type);
            var settings=new int[(head==null?0:2048)+veins.Length];head?.CopyTo(settings,0);veins.CopyTo(settings,settings.Length-veins.Length);
            int e=w.Build(f,item,at,settings,yaw,head==null?0:product),m=f.entityPool[e].minerId;if(head!=null)own[m]=f.transport.stationPool[f.entityPool[e].stationId];var side=(at+Vector3.Cross(at.normalized,Vector3.up).normalized*6f).normalized*200.2f;int b=w.Build(f,2102,side);w.Build(f,2201,(at+side).normalized*200.2f);
            if(head==null)fs.SetMinerInsertTarget(m,b);ref var d=ref fs.minerPool[m];
            double per=type==EVeinType.Oil?f.veinPool[veins[0]].amount*VeinData.oilSpeedMultiplier:Math.Max(1,d.veinCount);on.Add((name+(type==EVeinType.None||type==EVeinType.Oil?"":$" ({d.veinCount} veins)"),product,m,3600.0*d.speed*per/d.period));box[m]=b;
        }
        Machine("采矿机",2301,1001,EVeinType.Iron);Machine("大型采矿机",2316,1001,EVeinType.Iron,new int[2048]);Machine("抽水站",2306,1000,EVeinType.None);Machine("原油萃取站",2307,1007,EVeinType.Oil);
        Console.WriteLine("power networks fed: "+w.Power());long before=f.veinGroups.Where(g=>g.type==EVeinType.Iron).Sum(g=>g.amount);var t=Stopwatch.StartNew();var got=on.ToDictionary(x=>x.miner,x=>0);
        for(int i=0;i<3600*min;i++){w.Step();if(i%600==599)foreach(var x in on){if(own.TryGetValue(x.miner,out var tower)){got[x.miner]+=tower.storage[0].count;tower.storage[0].count=0;continue;}int item=x.item;var s=f.factoryStorage.storagePool[f.entityPool[box[x.miner]].storageId];int n=99999,inc;s.TakeTailItems(ref item,ref n,out inc);got[x.miner]+=n;}}
        foreach(var x in on)Console.WriteLine($"RESULT {x.name}: {Rate(got[x.miner]/(double)min)} a minute, by the rule {Rate(x.rule)}");
        Console.WriteLine($"iron taken out of the ground {before-f.veinGroups.Where(g=>g.type==EVeinType.Iron).Sum(g=>g.amount)}, {min} minutes in {t.ElapsedMilliseconds} ms");foreach(var o in global::Cosmos.Odd)Console.WriteLine("odd "+o);
    }
    // a tower on the start planet, one on another planet of the same star and one at the nearest other star; ships carry goods to both
    public static void Ships(string seed,string stars,string minutes){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Host.Quiet=true;var c=new Cosmos(Ground.Desc(int.Parse(seed),int.Parse(stars),1));int min=minutes.Length>0?int.Parse(minutes):60;var g=c.D.galaxy;
        var home=g.PlanetById(g.birthPlanetId);bool Solid(PlanetData p)=>p.type!=EPlanetType.Gas;c.D.history.logisticShipWarpDrive=true;
        var near=home.star.planets.First(p=>p!=home&&Solid(p));var star=g.stars.Where(s=>s!=home.star&&s.planets.Any(Solid)).OrderBy(s=>(s.uPosition-home.star.uPosition).magnitude).First();var far=star.planets.First(Solid);
        var all=new[]{(p:home,item:0),(p:near,item:1101),(p:far,item:1104)};var tower=new StationComponent[3];World w=null;
        for(int i=0;i<3;i++){var f=c.Factory(all[i].p);w=new World(c,f);var at=Ground.At(5,10);int e=w.Build(f,2104,at);w.Build(f,2201,Ground.At(5,12));w.Power();var s=tower[i]=f.transport.stationPool[f.entityPool[e].stationId];s.idleShipCount=s.workShipDatas.Length;s.warperCount=s.warperMaxCount;s.energy=s.energyMax;}
        void Slot(int i,int slot,int item,ELogisticStorage way)=>c.Factory(all[i].p).transport.SetStationStorage(tower[i].id,slot,item,10000,ELogisticStorage.None,way,c.D.mainPlayer);
        Slot(0,0,1101,ELogisticStorage.Supply);Slot(0,1,1104,ELogisticStorage.Supply);Slot(1,0,1101,ELogisticStorage.Demand);Slot(2,0,1104,ELogisticStorage.Demand);c.D.galacticTransport.RefreshTraffic();
        var per=new[]{new List<long>(),new List<long>()};var mark=new long[2];var got=new long[2];int warps=0;var clock=Stopwatch.StartNew();
        for(int t=0;t<3600*min;t++){
            for(int k=0;k<2;k++){ref var a=ref tower[0].storage[k];if(a.count<a.max/2)a.count=a.max;ref var d=ref tower[k+1].storage[0];if(d.count>d.max/2){got[k]+=d.count;d.count=0;}}
            for(int i=0;i<3;i++){warps+=tower[i].warperMaxCount-tower[i].warperCount;tower[i].warperCount=tower[i].warperMaxCount;}w.Step();
            if(w.T%36000==0)for(int k=0;k<2;k++){long sum=got[k]+tower[k+1].storage[0].count;per[k].Add((sum-mark[k])/10);mark[k]=sum;}}
        var h=c.D.history;Console.WriteLine($"ships {tower[0].workShipDatas.Length} a tower, {h.logisticShipCarries} a ship, {h.logisticShipSailSpeedModified:0} m/s, warp {h.logisticShipWarpSpeedModified/2400000.0:0.00} light years/s, {min} minutes in {clock.ElapsedMilliseconds} ms");
        double apart=(near.uPosition-home.uPosition).magnitude;Console.WriteLine($"RESULT same star: {near.displayName}, now {apart/1000:0} km away, a minute {string.Join(" ",per[0])}");
        Console.WriteLine($"RESULT other star: {far.displayName}, {(far.uPosition-home.uPosition).magnitude/2400000:0.0} light years away, a minute {string.Join(" ",per[1])}, warpers used {warps}");foreach(var o in global::Cosmos.Odd)Console.WriteLine("odd "+o);
    }
}
