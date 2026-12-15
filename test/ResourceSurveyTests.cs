using System;
using System.Collections.Generic;
using FactoryCompass;

public static class ResourceSurveyTests {
    static int checks;
    static void Check(bool pass,string name){
        if(!pass)throw new Exception("Resource survey: "+name);
        checks++;
    }
    static bool Near(double actual,double expected){return Math.Abs(actual-expected)<1e-4;}

    // Synthetic time and power settings; production reads installed miner
    // components and prototype periods. No factory or save is loaded here.
    static MinerComponent Sample(EMinerType type,params int[] veins){
        return new MinerComponent{id=1,entityId=3,pcId=1,type=type,period=1200000,speed=10000,
            speedDamper=1,veinCount=veins.Length,veins=veins};
    }
    static void Minerals(){
        var planet=new ResourceSurvey(1,"rocky");
        var pool=new VeinData[8];
        for(int i=1;i<=3;i++)pool[i]=new VeinData{id=i,type=EVeinType.Iron,amount=1800000000,productId=1001};
        pool[4]=new VeinData{id=4,type=EVeinType.Mag,amount=200,productId=1016};
        pool[5]=new VeinData{id=5,type=EVeinType.Oil,amount=50000,productId=1007};
        pool[6]=new VeinData{id=6,type=EVeinType.Oil,amount=25000,productId=1007};
        pool[7]=new VeinData{id=0,type=EVeinType.Iron,amount=300,productId=1001};
        var covered=new HashSet<int>();
        var miner=Sample(EMinerType.Vein,1,2,7,8);
        var pcs=new PowerConsumerComponent[2];
        pcs[1]=new PowerConsumerComponent{id=1,entityId=3,networkId=1};
        var serves=new[]{0f,.5f};
        double power=ResourceSurveyLive.Power(miner,pcs,serves);
        Check(power==.5,"half supply");
        pcs[1].entityId=4;
        Check(ResourceSurveyLive.Power(miner,pcs,serves)==0,"recycled power consumer");
        ResourceSurveyLive.Miner(planet,miner,false,power,2,0,pool,pool.Length,covered);
        var large=Sample(EMinerType.Vein,1);
        large.speed=20000;large.speedDamper=.75f;
        ResourceSurveyLive.Miner(planet,large,true,1,2,0,pool,pool.Length,covered);
        ResourceSurveyLive.Miner(planet,Sample(EMinerType.Oil,5),false,1,2,0,pool,pool.Length,covered);
        ResourceSurveyLive.Deposits(planet,pool,pool.Length,covered,false,60,60);
        var iron=planet.Get(1001);
        Check(iron.Ore==5400000000L&&iron.UncoveredOre==1800000000,"64-bit mineral reserves");
        Check(iron.Miners==1&&iron.Advanced==1&&iron.Covered==2&&iron.FreeNodes==1,"shared coverage");
        Check(Near(iron.Rate,150)&&Near(iron.Potential,60),"load, mining tech, damper and expansion");
        Check(Near(iron.Balance(180),-30)&&Near(iron.Balance(120),30),"raw demand shortfall and surplus");
        Check(planet.Get(1016).Potential==60&&planet.Get(1016).Ore==200,"uncovered rare resource");
        var oil=planet.Get(1007);
        Check(oil.Wells==1&&oil.Ore==0&&Near(oil.OilFlow,180),"natural oil flow, not inventory");
        Check(Near(oil.Rate,120)&&Near(oil.Potential,60)&&oil.FreeNodes==1,"oil wells and free seeps");
        Check(pool[5].amount==50000&&miner.veins[2]==7&&serves[1]==.5f,"read-only inputs");
    }
    static void SteelSupply(){
        double baseRate=ResourceSurvey.PerMinute(1200000,10000,1);
        Check(OreSource.Points(270,baseRate)==9&&OreSource.Points(300,baseRate)==10,
            "steel 90/min vs five fully loaded smelter pairs");
        Check(OreSource.Points(270,baseRate*1.2)==8&&OreSource.Points(270,0)==0,"mining speed and unavailable data");
        Check(OreSource.Points(390,baseRate*1.3f)==10,"float boundary at mining tech 1.3");
        Check(OreSource.AdjustedTarget(90,270,180)==60&&OreSource.AdjustedTarget(90,270,300)==90&&
              OreSource.AdjustedTarget(90,270,0)==0,"bounded manual replanning");
        Check(Near(OreSource.AdjustedTarget(90,270,90)/60,.5),"per-second goal");
        Check(OreSource.OutletRate(1,CargoPath.kCargoLength,1800)==360&&
              OreSource.OutletRate(2,CargoPath.kCargoLength,1800)==720&&
              OreSource.OutletRate(5,CargoPath.kCargoLength,1800)==1800,"three outlet belt grades");
        Check(OreSource.OutletRate(1,CargoPath.kCargoLength,1801)==720&&
              OreSource.OutletRate(1,CargoPath.kCargoLength,9000)==1440,"miner's automatic outgoing stack");
        var entities=new EntityData[3];
        var belts=new BeltComponent[2];
        entities[2]=new EntityData{id=2,beltId=1};belts[1]=new BeltComponent{id=1,entityId=2,speed=1};
        Check(ResourceSurveyLive.OutletSpeed(2,entities,belts)==1,"directly attached belt");
        belts[1].entityId=1;
        Check(ResourceSurveyLive.OutletSpeed(2,entities,belts)==0&&
              ResourceSurveyLive.OutletSpeed(0,entities,belts)==0,"recycled and missing belt");
        var pool=new VeinData[9];
        for(int i=1;i<=6;i++)pool[i]=new VeinData{id=i,productId=1001,type=EVeinType.Iron,amount=50};
        pool[7]=new VeinData{id=7,productId=1001,type=EVeinType.Iron,amount=0};
        var ore=new OreSource();
        var miner=Sample(EMinerType.Vein,1,2,3,4,5,6,7,8,9);
        ResourceSurveyLive.CountOre(ore,1001,miner,false,1,1,1,pool,pool.Length);
        Check(ore.Taps==6&&ore.Miners==1&&Near(ore.DirectRate,180),"six active taps yield only 180/min");
        var second=Sample(EMinerType.Vein,4,5,6);
        ResourceSurveyLive.CountOre(ore,1001,second,false,1,1,1,pool,pool.Length);
        Check(ore.Taps==9&&ore.Direct==2&&Near(ore.DirectRate,270),"overlapping coverage counted per miner");
        var fast=Sample(EMinerType.Vein,1,2,3,4,5,6);
        var yellow=new OreSource();
        ResourceSurveyLive.CountOre(yellow,1001,fast,false,1,3,1,pool,pool.Length);
        Check(yellow.Limited==1&&Near(yellow.Extraction,540)&&Near(yellow.DirectRate,360),"yellow belt clamped");
        var green=new OreSource();
        ResourceSurveyLive.CountOre(green,1001,fast,false,1,3,2,pool,pool.Length);
        Check(green.Limited==0&&Near(green.DirectRate,540),"green belt sufficient");
        ResourceSurveyLive.CountOre(green,1001,fast,true,.5,1,2,pool,pool.Length);
        ResourceSurveyLive.CountOre(green,1001,fast,false,1,1,0,pool,pool.Length);
        Check(green.Advanced==1&&green.Direct==1&&Near(green.Extraction,810)&&Near(green.DirectRate,540),
              "no assumed outlet for towers or unattached miners");
        fast.workstate=EWorkState.Full;
        ResourceSurveyLive.CountOre(green,1001,fast,false,1,1,2,pool,pool.Length);
        Check(Near(green.Extraction,810)&&Near(green.DirectRate,540),"stalled mine contributes no instantaneous rate");
    }
    static void Liquids(){
        foreach(int id in new[]{1000,1116}){
            var ocean=new ResourceSurvey(id,"ocean");
            ResourceSurveyLive.Sources(ocean,id,null,null);
            var pump=Sample(EMinerType.Water);
            ResourceSurveyLive.Miner(ocean,pump,false,.5,1.5,id,null,0,null);
            ResourceSurveyLive.Miner(ocean,pump,false,.09,1.5,id,null,0,null);
            pump.workstate=EWorkState.Full;
            ResourceSurveyLive.Miner(ocean,pump,false,1,1.5,id,null,0,null);
            var amount=ocean.Get(id);
            Check(amount.Pumps==3&&amount.Oceans==1&&Near(amount.Rate,22.5),"liquid source "+id);
        }
    }
    static void GasAndSystem(){
        var moon=new ResourceSurvey(1,"moon");
        var groups=new[]{new VeinGroup{type=EVeinType.Fireice,amount=1234,count=5},
                         new VeinGroup{type=EVeinType.Oil,amount=75000,count=2},
                         new VeinGroup{type=EVeinType.Copper,amount=300,count=0}};
        var products=new Dictionary<EVeinType,int>{{EVeinType.Fireice,1011},{EVeinType.Oil,1007},{EVeinType.Copper,1002}};
        ResourceSurveyLive.Groups(moon,groups,products,true,30,60);
        Check(!moon.Items.ContainsKey(1002)&&Near(moon.Get(1007).Potential,180)&&!moon.Get(1007).Infinite,
            "unloaded planet groups, depleted veins and oil yield");
        var giant=new ResourceSurvey(2,"giant");
        var ids=new[]{1120,1121,1011};
        ResourceSurveyLive.Sources(giant,0,ids,new[]{.5f,.25f,.125f});
        var station=new StationComponent{isCollector=true,collectionIds=ids,collectionPerTick=new[]{.05f,.01f,.02f},
            storage=new[]{new StationStore{itemId=1120,max=100},new StationStore{itemId=1121,max=100,count=100},
                          new StationStore{itemId=1011,max=100}}};
        double factor=ResourceSurvey.OrbitalFactor(100,20,2);
        Check(Near(factor,2.25)&&ResourceSurvey.OrbitalFactor(20,20,2)==1,"collector self-use");
        ResourceSurveyLive.Collector(giant,station,factor);
        Check(Near(giant.Get(1120).Rate,405)&&Near(giant.Get(1120).GasFlow,30),"hydrogen collection");
        Check(giant.Get(1121).Collectors==1&&giant.Get(1121).Rate==0&&station.storage[1].count==100,"full deuterium tank");
        var total=new ResourceSurvey(0,"total");
        total.Add(moon);total.Add(giant);
        var ice=total.Get(1011);
        Check(ice.Infinite&&ice.Ore==1234&&ice.GasGiants==1&&ice.FreeNodes==5,"grouped deposits and gas merge");
        Check(ice.Potential==150&&Near(ice.Rate,162)&&moon.Get(1011).Rate==0,"independent planetary rates");
    }
    public static void Run(){
        checks=0;
        Check(ResourceSurveyLive.Visible(true,true,true,0)&&ResourceSurveyLive.Visible(true,false,true,1),"local planet");
        Check(ResourceSurveyLive.Visible(true,true,false,0),"new game with local factory before star map scan");
        Check(!ResourceSurveyLive.Visible(false,false,false,4)&&!ResourceSurveyLive.Visible(false,true,false,4),"unscanned planet hidden");
        Check(!ResourceSurveyLive.Visible(false,false,true,1)&&ResourceSurveyLive.Visible(false,false,true,2),"survey scope");
        Check(!ResourceSurveyLive.Visible(false,true,true,0)&&ResourceSurveyLive.Visible(false,true,true,1),"factory scope");
        Minerals();SteelSupply();Liquids();GasAndSystem();
        Console.WriteLine("ResourceSurvey {0}/{0} passed",checks);
    }
}
