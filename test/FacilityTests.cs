using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using FactoryCompass;

public static partial class ChainTests {
    static BlueprintBuilding FacilityPart(int id,params int[] settings){
        return new BlueprintBuilding{itemId=(short)id,parameters=settings};
    }
    static void FacilityRatings(){
        var amounts=new Dictionary<int,double>{{2011,.02},{2012,.04},{2013,.08},{2014,.16},
            {2313,.09},{2040,.12},{2107,.27},{2103,5},{2104,40}};
        var profile=new FacilityProfile(ratings:amounts);
        amounts[2011]=100;
        var line=new ChainSheets(profile){Power=21};
        var station=FacilityPart(GameIds.ILS,new int[329]);station.parameters[320]=1000000;
        line.Layouts.Pages.Add(new BlueprintData{buildings=new[]{
            FacilityPart(2011),FacilityPart(2012),FacilityPart(2013),FacilityPart(2014),
            FacilityPart(2313),FacilityPart(2040),FacilityPart(2107,0,2,150000),
            FacilityPart(2103),station,FacilityPart(2302),FacilityPart(2003)}});
        Eq(.30,line.Facilities.SorterMW);Eq(.09,line.Facilities.CoaterMW);Eq(.12,line.Facilities.PilerMW);
        Eq(9,line.Facilities.DispenserMW);Eq(65,line.Facilities.TowerMW);
        Eq(74.51,line.AuxiliaryMW);Eq(95.51,line.TotalMW);Eq(21,line.Power);Eq(21,line.Metrics.Power);
        // Edits rebuild Bill. A previously displayed estimate must not survive.
        line.Layouts.Pages[0].buildings[0].itemId=2014;
        line.Layouts.Bill=new Dictionary<int,int>();
        Eq(74.65,line.AuxiliaryMW);
        line.Layouts.Bill=new Dictionary<int,int>();
        line.CourierMW=.5;line.Power+=line.CourierMW;
        Eq(8.5,line.Facilities.DispenserMW);Eq(95.65,line.TotalMW);Eq(21.5,line.Metrics.Power);
    }
    static void FacilityPorts(){
        var t=FacilityPart(GameIds.ILS,new int[329]);var a=t.parameters;
        a[0]=1001;a[1]=a[2]=2;a[6]=1101;a[7]=a[8]=1;
        a[193]=1;a[197]=2;a[328]=2;
        var input=FacilityPart(2001,1101,325);input.outputObj=t;input.outputToSlot=1;
        var output=FacilityPart(2001,1001,648);output.inputObj=t;output.inputFromSlot=0;
        var page=new BlueprintData{buildings=new[]{t,input,output}};
        Func<FacilityProfile,TowerEstimate> read=p=>{
            var line=new ChainSheets(p);line.Layouts.Pages.Add(page);
            return line.Facilities.Towers.Single();
        };
        var warp=new FacilityProfile(warpDrive:true);
        var both=read(warp);
        Eq(973,both.Local);Eq(973,both.Remote);Eq(9.73,both.WarperRate);
        A(both.Drones==54&&both.Ships5==9&&both.Ships10==14&&both.OverBays,"full-load round trips");
        A(both.MissingWarper&&both.Busy.SequenceEqual(new[]{"入2"}),"90% is permitted, above 90% alerts");
        var locked=read(FacilityProfile.Preview);
        A(locked.NoWarp&&locked.Ships5==0&&locked.Ships10==0&&locked.WarperRate==0,"warp unavailable");
        a[24]=GameIds.SpaceWarper;a[25]=2;
        a[1]=0;a[8]=0;input.parameters[1]=324;output.parameters[1]=649;
        var split=read(warp);
        Eq(324,split.Local);Eq(649,split.Remote);
        A(!split.MissingWarper&&split.Busy.SequenceEqual(new[]{"出1"}),"supply and demand slot modes");
        var fast=read(new FacilityProfile(16,50,800,800000,400,true));
        A(!fast.OverBays&&fast.Drones<split.Drones&&fast.Ships5<split.Ships5&&fast.Ships10<split.Ships10,
            "save-specific speeds and capacity");
        Eq(split.WarperRate/2,fast.WarperRate);
        a[2]=0;a[1]=2;a[24]=0;
        var local=read(warp);
        A(local.Drones>0&&!local.MissingWarper&&!local.NoWarp&&local.Ships10==0,"local-only ILS");
    }
    public static void FacilityChecks(string fixture,string folder){
        FacilityRatings();FacilityPorts();
        Stock stock;var p=Vanilla(fixture,out stock);
        stock.Dock=2;stock.DockWarper=true;stock.Facilities=new FacilityProfile(warpDrive:true);
        var line=GetOne(p,stock,1101,360).Pick;
        string before=line.Layouts.Pages.Single().ToBase64String();
        A(line.Facilities.Towers.Count==2&&line.Facilities.Towers.All(t=>
            t.Page==1&&t.Drones>0&&t.Ships5>0&&!t.MissingWarper),"single ILS plan");
        A(before==line.Layouts.Pages.Single().ToBase64String(),"estimate modified blueprint");
        if(!string.IsNullOrEmpty(folder)){
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"ils-1101-360.txt"),before);
        }
        foreach(var t in line.Facilities.Towers)
            Console.WriteLine("ILS 1101 x360 tower {0} drones={1} ships={2}/{3} warp/min={4} MW={5}+{6}",
                t.Number,t.Drones,t.Ships5,t.Ships10,t.WarperRate,line.Power,line.AuxiliaryMW);
        var mod=stock.Fresh();mod.Limit=200;mod.Dock=1;
        var modules=GetOne(p,mod,1203,120).Pick;
        var towers=modules.Facilities.Towers;
        A(modules.Modular&&towers.Count==modules.Docks&&towers.All(t=>t.Drones>0&&t.Remote==0)&&
            towers.Select(t=>t.Page).Distinct().Count()==modules.Layouts.Pages.Count,"all module towers");
        Eq(modules.Docks*6,modules.Facilities.TowerMW);
        Eq(modules.Power+modules.AuxiliaryMW,modules.TotalMW);
        var sample=Warper();var s=Inventory(sample);
        s.Factory=s.Single=true;s.Mode=1;s.Tier=3;s.Dock=1;s.BeltTier=3;s.Routing=3;s.StationStack=4;
        var merged=GetOne(sample,s,1101,5760).Pick;
        A(merged.Pilers==6&&merged.Facilities.Towers.All(t=>t.Busy.Count==0),
            "four-stack merge and tower output at 80% are not overloaded");
        Console.WriteLine("PASS facility MW, PLS/ILS quotas, warp, belt loads and {0} module towers",towers.Count);
    }
}
