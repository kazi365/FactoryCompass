using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static void CheckCoproductFeeds(){
        var p=Make();
        p.Add(new Formula{Id=811,Type=0,Ticks=600,In=new[]{1001},Qty=new[]{1},Out=new[]{6811,6812},Yield=new[]{1,1}});
        Recipe(p,0,812,6812,600,1,1002,1);
        Recipe(p,0,810,6810,600,1,6811,1,6812,1);
        foreach(var test in new[]{"reuse","topup","unverified","pinned","manual","inside"}){
            var s=Inventory(p);s.Single=s.Factory=true;s.Mode=1;s.Tier=2;
            var feeds=new Dictionary<int,LocalFeed>();var keep=new HashSet<int>();
            if(test=="topup"||test=="unverified"){
                p.Get(6810).Qty[1]=2;
                feeds[6812]=new LocalFeed{Stock=100,Made=6,Measured=test=="topup"};
            }else p.Get(6810).Qty[1]=1;
            if(test=="pinned")s.RecipeIds[6812]=812;
            if(test=="manual")s.MachineIds[6812]=2304;
            if(test=="inside")keep.Add(6812);
            var task=new AutoPlan{Stock=s,Recipes=p,Product=6810,PerMinute=6,Family=k=>k,Outside=new HashSet<int>()};
            AutoPlan.Result r=null;
            new RecipeSearch(task,feeds,keep).Run(()=>false,(m,z)=>r=z);
            A(r!=null&&r.Pick!=null,"balance candidate "+test+": "+(r==null?"null":r.Problem));
            var q=r.Pick;
            A(AutoPlan.Safe(q.Trial),"safe "+test);
            A(q.Units.ContainsKey(6812)==(test!="reuse"&&test!="topup"),"manual or unverified substitution "+test);
            if(test=="reuse"||test=="topup")Eq(6,PlantBalance.At(q.Reuse,6812));
            if(test=="topup")A(r.AutomaticFeeds.Contains(6812)&&Math.Abs(q.NetInlets[6812]-6)<1e-6,"top-up");
        }
    }

    public static void CourierTests(){
        CheckCoproductFeeds();
        var p=Make();
        const int end=6810;
        for(int i=1;i<=5;i++)Recipe(p,0,800+i,6800+i,600,1,1000+i,1);
        Recipe(p,0,810,end,600,1,6801,1,6802,1,6803,1,6804,1,6805,1);
        var s=Inventory(p);
        s.Single=s.Factory=s.CanDeliver=s.KeepOrder=true;
        s.Tier=2;s.Mode=1;s.CourierMaxAngle=60;s.CourierSpeed=6;
        var plan=Build(p,s,Basket(end),6);
        var plain=ChainSheets.One(plan,s);
        A(plain.Couriers==0,"courier requires opt-in");
        s.AirBridge=true;
        var set=ChainSheets.One(plan,s);
        var page=RoundTrip(set.Layouts.Pages.Single());
        Layout.Validate(page);Layout.ValidatePowerClearance(page);GridCheck(page);TransportGraph(page,set);
        A(set.Couriers>0&&set.Couriers<=10&&set.BillCount(GameIds.LogisticsBot)==set.Couriers,"reserved courier fleet");
        A(set.CourierMW>0&&set.Power>plain.Power&&set.Parts<plain.Parts,"flight energy and saved conveyors");
        A(page.buildings.Count(b=>b.itemId==GameIds.Dispenser)==2&&
            page.buildings.Count(b=>b.itemId==GameIds.SmallStorage)==2,"paired depots");
        set.Layouts.Pages[0]=page;
        var flight=set.Forecast(plan,s);
        A(AutoPlan.Safe(flight)&&flight.Rate[end]>=6-1e-6,"courier steady flow");
        var shortage=new DeliveryScenario{Seconds=3600,Couriers=0};
        Eq(0,set.AuditDeliveries(plan,s,shortage).Output.Sum());
        shortage.Couriers=set.Couriers;
        A(set.AuditDeliveries(plan,s,shortage).Rate(1801,3600)>=6-1e-6,"courier timed deliveries");
        s.CourierMaxAngle=2;
        A(ChainSheets.One(plan,s).Couriers==0,"courier range fallback");
        bool rejected=false;
        try{set.Forecast(plan,s);}catch(InvalidOperationException){rejected=true;}
        A(rejected,"range invalidated in simulation");
        s.CourierMaxAngle=60;
        s.Unlocked=id=>id!=GameIds.LogisticsBot;
        A(ChainSheets.One(plan,s).Couriers==0,"locked fleet fallback");
        Console.WriteLine("Courier: {0} aircraft, {1} fewer parts, {2:F3} MW, {3:F3}/min",set.Couriers,plain.Parts-set.Parts,set.CourierMW,flight.Rate[end]);
    }
}
