using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static void DeliveryBreak(Planner p,Stock basic,bool belts) {
        var s=basic.Fresh();
        s.Tier=1;s.BeltTier=s.ArmTier=3;
        if(belts)s.Unlocked=id=>id!=GameIds.PLS && id!=GameIds.ILS && basic.Unlocked(id);
        else { s.Dock=1;s.StationStack=4; }
        int product=belts ? 1103 : 1203;
        var chain=Build(p,s,Basket(product),120);
        Stock chosen;
        var q=ChainSheets.Modules(chain,s,()=>false,out chosen);
        var selected=q.Trial;
        var before=q.Layouts.Pages.Select(bp=>bp.ToBase64String()).ToArray();
        var test=new DeliveryScenario{Item=GameIds.IronOre,Cut=3601,Resume=10801,LocalMetres=80,
            SampleSeconds=3600};
        var report=q.AuditDeliveries(chain,chosen,test);
        A(report.ConstrainedSlots==0 && report.First>0 && report.First<3600,"delivery startup");
        Eq(120,report.Rate(3001,3600));
        Eq(0,report.Rate(10201,10800));
        Eq(120,report.Rate(18001,21600));
        A(report.Output.Sum()<=(test.Seconds-test.Resume+test.Cut)*2+1e-7,"outage conservation");
        A(report.FatalBlocked==0 && report.SideBlocked==0,"delivery recovery blockage");
        var repeat=q.AuditDeliveries(chain,chosen,test);
        A(repeat.Output.SequenceEqual(report.Output),"timed delivery determinism");
        // Restarting at t=10801 leaves transit and empty belts in the
        // three-hour window. Keep that shortfall distinct from steady state.
        test.SampleSeconds=10800;
        var startup=q.AuditDeliveries(chain,chosen,test);
        A(startup.Rate(10801,21600)<120 && startup.SideBlocked==0 &&
            startup.Output.SequenceEqual(report.Output),"recovery window must include empty pipes");
        test.SampleSeconds=3600;
        test.Cut=test.Resume=1;
        test.Feed.Add(test.Item,chain.Nodes[test.Item].Import/2);
        Eq(60,q.AuditDeliveries(chain,chosen,test).Rate(18001,21600));
        test.Feed.Clear();
        test.Drones=0;
        Eq(belts ? 120 : 0,q.AuditDeliveries(chain,chosen,test).Rate(18001,21600));
        if(!belts) {
            test.Drones=1;
            var slow=q.AuditDeliveries(chain,chosen,test);
            A(slow.ConstrainedSlots>0 && slow.Rate(18001,21600)>0 && slow.Rate(18001,21600)<120,
                "limited drones must reduce actual output");
            test.Drones=50;test.LocalMetres=160;
            var far=q.AuditDeliveries(chain,chosen,test);
            A(far.First>report.First,"longer round trips must delay startup");
        }
        int callbacks=0;
        bool canceled=false;
        try{q.AuditDeliveries(chain,chosen,test,()=>++callbacks>5);}catch(OperationCanceledException){canceled=true;}
        A(canceled && selected==q.Trial && before.SequenceEqual(q.Layouts.Pages.Select(bp=>bp.ToBase64String())),
            "cancellation and read-only replay");
        Console.WriteLine("PASS timed {0} pages={1} first={2}s, full/cut/restart 120/0/120, half 60",
            belts?"copies":"PLS",q.Layouts.Pages.Count,report.First);
    }

    static void DeliveryRemote(Planner p,Stock basic) {
        var s=basic.Fresh();
        s.Tier=1;s.BeltTier=s.ArmTier=3;s.Dock=2;s.DockWarper=true;
        s.Trade=new Dictionary<int,int>{{GameIds.IronOre,2}};
        s.Facilities=new FacilityProfile(warpDrive:true);
        var chain=Build(p,s,Basket(GameIds.IronIngot),60);
        var q=ChainSheets.One(chain,s);
        var test=new DeliveryScenario{Seconds=86400,Cut=1,Resume=3601};
        var day=q.AuditDeliveries(chain,s,test);
        A(day.First>3600+TowerEstimate.RoundTrip(s.Facilities,test.RemoteLY),"warp leg lost at start");
        Eq(60,day.Rate(75601,86400));
        test.Seconds=7200;test.Cut=test.Resume=1;
        test.WarpersPerMinute=.3; // 200 cargo, 2 warpers per round trip
        var half=q.AuditDeliveries(chain,s,test);
        Eq(30,half.Rate(3601,7200));
        A(half.ConstrainedSlots==1,"warper shortage must identify one constrained import");
        test.Ships=0;
        Eq(0,q.AuditDeliveries(chain,s,test).Output.Sum());
        foreach(var bad in new[]{new DeliveryScenario{Cut=5,Resume=4},new DeliveryScenario{Ships=-1},
            new DeliveryScenario{RemoteLY=double.NaN},new DeliveryScenario{Seconds=86401},
            new DeliveryScenario{Item=GameIds.IronIngot},new DeliveryScenario{Feed={{GameIds.IronOre,-1}}}}) {
            bool rejected=false;
            try{q.AuditDeliveries(chain,s,bad);}catch(ArgumentException){rejected=true;}
            A(rejected,"invalid delivery schedule");
        }
        var tower=q.Layouts.Pages.Single().buildings.First(b=>b.itemId==GameIds.ILS && b.parameters[0]==GameIds.IronOre);
        int layers=tower.parameters[328];bool invalid=false;
        try{tower.parameters[328]=5;q.AuditDeliveries(chain,s,test);}
        catch(InvalidDataException){invalid=true;}
        finally{tower.parameters[328]=layers;}
        A(invalid,"invalid output stack accepted");
        Console.WriteLine("PASS ILS 24h first={0}s, full/warper-limited/no ships 60/30/0",day.First);
    }

    public static void DeliveryChecks(string fixture) {
        Stock basic;
        var p=Vanilla(fixture,out basic);
        DeliveryBreak(p,basic,true);
        DeliveryBreak(p,basic,false);
        DeliveryRemote(p,basic);
        var s=basic.Fresh();
        s.Tier=1;s.BeltTier=s.ArmTier=3;s.Dock=1;s.StationStack=4;
        s.RecipeIds=new Dictionary<int,int>{{1123,32}};
        var chain=Build(p,s,Basket(1126),120,null,1120,1118);
        Stock chosen;
        var q=ChainSheets.Modules(chain,s,()=>false,out chosen);
        var test=new DeliveryScenario{LocalMetres=40,Feed={{GameIds.Hydrogen,0}}};
        var side=q.AuditDeliveries(chain,chosen,test);
        Eq(10,side.Rate(18001,21600));
        A(side.SideBlocked==0 && side.Output.Sum()<=test.Seconds*10.0/60+1e-6,"recovery budget");
        Console.WriteLine("PASS timed coproduct: only recycled H, 10/min");
    }
}
