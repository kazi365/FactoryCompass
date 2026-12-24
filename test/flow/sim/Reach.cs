// Mining and ships between planets, each on its own in a small scene: do the game's own rules run here at all?
using System;using System.Collections.Generic;using System.Linq;using UnityEngine;
public partial class World {
    // one building straight on the ground, the way the game finishes a blueprint part
    public int Build(PlanetFactory f,int item,Vector3 at,int[] settings=null){
        var p=LDB.items.Select(item);var c=default(PrebuildData);c.protoId=(short)item;c.modelIndex=(short)p.ModelIndex;c.pos=c.pos2=at.normalized*200.2f;c.rot=c.rot2=Maths.SphericalRotation(c.pos,0f);
        c.InitParametersArray(settings==null?0:settings.Length);for(int i=0;settings!=null&&i<settings.Length;i++)c.parameters[i]=settings[i];
        var old=F;F=f;try{return Finish(f.AddPrebuildDataWithComponents(c));}finally{F=old;}
    }
    public static Vector3 Ground(double lat,double lng){lat*=Math.PI/180;lng*=Math.PI/180;return new Vector3((float)(Math.Cos(lat)*Math.Sin(lng)),(float)Math.Sin(lat),(float)(-Math.Cos(lat)*Math.Cos(lng)))*200.2f;}
    // a second planet in the same system, some way off
    public PlanetFactory Second(double metres){
        var near=F.planet;var star=near.star;var p=new PlanetData{id=104,name="Q",radius=200,scale=1,precision=200,segment=5,type=EPlanetType.Desert,star=star,galaxy=near.galaxy,windStrength=1,luminosity=1,runtimeRotation=Quaternion.identity,runtimeLocalSunDirection=Vector3.forward,gasItems=new int[0],loaded=true,levelized=true,ionHeight=60};
        star.planets=new[]{null,null,near,p};star.planetCount=4;p.aux=new PlanetAuxData(p);p.data=new PlanetRawData(200);p.data.veinPool=new VeinData[16];p.data.veinCursor=1;p.data.vegePool=new VegeData[16];p.data.vegeCursor=1;p.data.modData=p.modData=new byte[p.data.dataLength/2+1];p.veinGroups=new VeinGroup[1];
        for(int i=0;i<p.data.heightData.Length;i++)p.data.heightData[i]=20020;
        var home=F;F=new PlanetFactory();Setup(p);F.index=1;var f=F;F=home;D.factories[1]=f;p.factory=f;p.factoryIndex=1;D.factoryCount=2;D.statistics.production.CreateFactoryStat(1);G.factoryCount=2;
        var a=D.galaxy.astrosData;foreach(var (id,x) in new[]{(100,-60000.0),(103,0.0),(104,metres)}){a[id].id=id;a[id].uRadius=id==100?1000:200;a[id].uPos=a[id].uPosNext=new VectorLF3(x,0,0);a[id].uRot=a[id].uRotNext=Quaternion.identity;}
        return f;
    }
}
public static partial class Scene {
    // ore veins under a miner and a box beside it
    public static void Mining(string a,string b,string c){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));int veins=6;var w=new World(100,3,1);var f=w.F;var at=World.Ground(5,10);var ids=new List<int>();f.veinGroups=new VeinGroup[2];f.veinGroups[1].type=EVeinType.Iron;f.veinGroups[1].count=veins;f.veinGroups[1].amount=veins*100000L;
        for(int i=0;i<veins;i++)ids.Add(f.AddVeinData(new VeinData{type=EVeinType.Iron,groupIndex=1,amount=100000,productId=1001,pos=World.Ground(5+i*.2,10)}));
        int miner=w.Build(f,2301,at,ids.ToArray()),box=w.Build(f,2101,World.Ground(7,12));w.Build(f,2201,World.Ground(6,11));w.Power();var fs=f.factorySystem;int m=f.entityPool[miner].minerId;
        fs.SetMinerInsertTarget(m,box);ref var d=ref fs.minerPool[m];for(int t=0;t<3600*10;t++)w.Step();
        double want=600.0*60*d.speed*d.veinCount/d.period;Console.WriteLine("RESULT mining veins "+d.veinCount+", made "+w.Made[1001]+" in 10 min, rule says "+want+", vein lost "+(100000L*veins-f.veinPool.Where(v=>v.id>0).Sum(v=>(long)v.amount))+", in the box "+f.factoryStorage.storagePool[f.entityPool[box].storageId].GetItemCount(1001));
    }
    // a tower on each of two planets, ships carry the goods across
    public static void Ships(string metres,string minutes,string c){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));double far=double.Parse(metres);var w=new World(100,3,1);var q=w.Second(far);var on=new[]{w.F,q};var towers=new StationComponent[2];
        for(int i=0;i<2;i++){
            int e=w.Build(on[i],2104,World.Ground(5,10));w.Build(on[i],2201,World.Ground(5,12));var home=w.F;w.F=on[i];w.Power();w.F=home;var s=towers[i]=on[i].transport.stationPool[on[i].entityPool[e].stationId];
            s.idleShipCount=s.workShipDatas.Length;on[i].transport.SetStationStorage(s.id,0,1101,10000,ELogisticStorage.None,i==0?ELogisticStorage.Supply:ELogisticStorage.Demand,w.D.mainPlayer);
        }
        w.D.galacticTransport.RefreshTraffic();int min=int.Parse(minutes);long got=0,sent=0;var per=new List<long>();long mark=0;double most=0;
        for(int t=0;t<3600*min;t++){
            ref var a=ref towers[0].storage[0];if(a.count<a.max/2){sent+=a.max-a.count;a.count=a.max;}ref var d=ref towers[1].storage[0];if(d.count>d.max/2){got+=d.count;d.count=0;}w.Step();most=Math.Max(most,towers.Sum(s=>s.workShipCount));
            if(w.T%3600==0){long all=got+towers[1].storage[0].count;per.Add(all-mark);mark=all;}}
        Console.WriteLine("RESULT ships over "+far+" m: pairs "+w.D.galacticTransport.remotePairCount+", most ships under way "+most+", arrived each minute "+string.Join(" ",per)+", energy left "+towers[0].energy/1000000+" MJ of "+towers[0].energyMax/1000000);
    }
}
