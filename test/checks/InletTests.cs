using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    // Use the same planner, cache and measured result projection as the UI.
    // Without a cache the sheet is the same, only the plans behind the sliders
    // are not prepared. The large orders do without.
    static ChainSheets CheckInletCase(Planner p, Stock s, int id, double rate,
            IDictionary<int,int> choices, string name, string dest, RecipeSearch.Cache cache,
            HashSet<int> outside=null, bool checkFleet=false){
        Func<bool> stop=()=>false;
        s.Inlets=choices==null?null:new InletPolicy(choices,30);
        var task=new AutoPlan{Recipes=p,Stock=s,Product=id,PerMinute=rate,
            Family=k=>k,Outside=outside??new HashSet<int>()};
        var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>(),cache);
        AutoPlan model=null;
        AutoPlan.Result answer=null;
        search.Run(stop,(m,r)=>{if(r.Complete){model=m;answer=r;}});
        A(answer!=null&&AutoPlan.Verified(answer.Pick),name+" "+(answer==null?"no answer":answer.Problem));
        var q=answer.Pick;
        var stock=answer.Equipment;
        var craft=new CraftPlan(p,CraftProjection.Read(model,answer),id);
        var entries=craft.Inputs.ToDictionary(x=>x.Item);
        var made=craft.Materials.Where(x=>x.Made).ToDictionary(x=>x.Item);
        A(entries.Count==q.NetInlets.Count&&entries.All(x=>q.NetInlets.ContainsKey(x.Key)&&
            Math.Abs(q.NetInlets[x.Key]-x.Value.InletRate)<1e-6),name+" net inputs");
        var units=q.Layouts.Pages.SelectMany(u=>u.buildings).Where(b=>b.recipeId>0||b.itemId==GameIds.Fractionator)
            .ToLookup(b=>b.itemId==GameIds.Fractionator?115:(int)b.recipeId);
        A(made.Count==q.Units.Count&&made.All(x=>units[x.Value.Source.Id].Count()==x.Value.MachineCount&&
            q.Units[x.Key].Count==x.Value.MachineCount),name+" installed machines");
        int index=0;
        var found=new HashSet<int>();
        foreach(var bp in q.Layouts.Pages){
            var text=bp.ToBase64String();
            var copy=new BlueprintData();
            A(copy.FromBase64String(text)==BlueprintDataIOError.OK,name+" export");
            Layout.Validate(copy);Layout.ValidatePowerClearance(copy);
            if(s.Limit>0)A(copy.buildings.Length<=s.Limit,name+" cap");
            foreach(var port in InletPolicy.Ports(copy)){
                if(choices==null || !choices.ContainsKey(port.Key)||!entries.ContainsKey(port.Key))continue;
                A(port.Value==s.Inlets.Get(port.Key),name+" wrong port "+port.Key);
                found.Add(port.Key);
            }
            if(dest!="")File.WriteAllText(Path.Combine(dest,name+"-"+(++index)+".txt"),text);
        }
        if(choices!=null)A(found.SetEquals(choices.Keys.Where(entries.ContainsKey)),name+" lost port");
        if(answer.AlternativePages!=null)answer.AlternativePages.CheckInlets(s);
        if(checkFleet){
            var audit=q.AuditDeliveries(model.Chain,stock,new DeliveryScenario{Seconds=3600});
            var grounded=q.AuditDeliveries(model.Chain,stock,new DeliveryScenario{Seconds=3600,Couriers=0});
            A(audit.Rate(1801,3600)>=rate*.99&&grounded.Rate(1801,3600)<1e-6,name+" physical demand");
        }
        Console.WriteLine("{0} pages={1} area={2} parts={3} towers={4} bots={5} net={6} rate={7:0.####}",
            name,q.Layouts.Pages.Count,q.Area,q.Parts,q.Docks,q.Couriers,entries.Count,q.Trial.Rate[id]);
        return q;
    }

    static void RejectBox(Stock s,double rate,string reason){
        try{BoxSupply.Size(s,1001,rate);}
        catch(InvalidOperationException ex){A(ex.Message.Contains(reason),ex.Message);return;}
        throw new Exception("missing guard "+reason);
    }

    // A picked entry must not take a large line back to loose modules.
    // `part` 0 pins one good to the tower it uses anyway, 1 brings one good
    // on belts and one in delivery boxes. 2 and 3 do so beyond 29 degrees,
    // where a line too tall for the band once used up the whole search.
    public static void InletSheets(string file,string dest,int part){
        if(dest!="")Directory.CreateDirectory(dest);
        Stock basic;var p=Vanilla(file,out basic);
        Func<Stock> late=()=>{
            var s=basic.Fresh();
            s.LabDepth=15;s.StationStack=4;s.StackInput=4;s.StackOutput=4;s.LegacyStack=6;
            s.AutoStationStack=true;s.Dock=1;s.Facilities=new FacilityProfile(78.4,200,warpDrive:true);
            s.CanDeliver=true;s.Carry=100;s.CourierSpeed=24;s.CourierMaxAngle=180;
            if(part>1){s.Zone=FactoryCompass.Latitude.Zones(200)[1];s.SiteHeight=s.Zone.Rows;}
            return s;
        };
        var outside=new HashSet<int>{1120,1121,1208};
        if(part%2==0){
            var plain=CheckInletCase(p,late(),6004,1000,null,"sheet-auto",dest,null,outside);
            var tower=CheckInletCase(p,late(),6004,1000,new Dictionary<int,int>{{1002,3}},"sheet-tower",dest,null,outside);
            A(plain.Grouped&&plain.Layouts.Pages.Count==1&&tower.Layouts.Pages.Count==1&&tower.Area==plain.Area&&
                tower.Parts==plain.Parts&&tower.Docks==plain.Docks,"a tower picked by hand changes the sheet");
            Console.WriteLine("Inlet sheets passed "+part);
            return;
        }
        var mixed=CheckInletCase(p,late(),6004,1000,part==3?new Dictionary<int,int>{{1000,1}}:new Dictionary<int,int>{{1000,1},{1005,2}},"sheet-mixed",dest,null,outside);
        var bp=mixed.Layouts.Pages[0];
        A(mixed.Grouped&&mixed.HasMixedPorts&&mixed.Layouts.Pages.Count==1,"mixed entries split the sheet "+mixed.Layouts.Pages.Count);
        A(Layout.AccessibleEnds(bp)&&InletPolicy.Reachable(bp),"belt head without a way out");
        if(part==1)A(mixed.Couriers>0&&mixed.Couriers==mixed.BillCount(GameIds.LogisticsBot)&&mixed.BoxSupplies.ContainsKey(1005),"bots missing from the bill");
        A(bp.desc.Contains("按物品标记接入"),"entries not described");
        // Close the way out of one head with a pole.
        var copy=BlueprintCopy.Of(bp);
        var fed=new HashSet<int>(copy.buildings.Where(b=>b.outputObj!=null).Select(b=>b.outputObj.index));
        var head=copy.buildings.First(b=>Stock.IsBelt(b.itemId)&&b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]==1000&&
            b.inputObj==null&&!fed.Contains(b.index));
        var pole=copy.buildings.First(b=>b.itemId==GameIds.TeslaTower);
        int way=((int)Math.Round(head.yaw/90)+2)&3;
        pole.localOffset_x=pole.localOffset_x2=head.localOffset_x+new[]{0,1,0,-1}[way];
        pole.localOffset_y=pole.localOffset_y2=head.localOffset_y+new[]{1,0,-1,0}[way];
        copy.dragBoxSize_x+=2;copy.dragBoxSize_y+=2;
        foreach(var b in copy.buildings){b.localOffset_x++;b.localOffset_x2++;b.localOffset_y++;b.localOffset_y2++;}
        A(!InletPolicy.Reachable(copy),"a closed head passes");
        Console.WriteLine("Inlet sheets passed "+part);
    }

    public static void InletChecks(string file,string dest){
        if(dest!="")Directory.CreateDirectory(dest);
        Stock s;var p=Vanilla(file,out s);
        s.InGame=true;s.Limit=3600;s.CanDeliver=true;s.Carry=10;
        s.CourierSpeed=6;s.CourierMaxAngle=80;
        var cache=new RecipeSearch.Cache();
        var pins=new Dictionary<int,int>{{1001,1},{1002,2},{1003,3}};
        var baseline=CheckInletCase(p,s.Fresh(),1303,6,null,"cpu-auto",dest,cache);
        var mixed=CheckInletCase(p,s.Fresh(),1303,6,pins,"cpu-mixed",dest,cache,null,true);
        A(mixed.Docks==1&&mixed.Couriers>0&&mixed.Couriers==mixed.BillCount(GameIds.LogisticsBot),"demand fleet");
        var send=s.Fresh();send.ExternalSender=true;
        var sent=CheckInletCase(p,send,1303,6,pins,"cpu-sender",dest,cache);
        A(sent.Couriers==0&&sent.BillCount(GameIds.LogisticsBot)==0,"external dispatch");
        foreach(int k in new[]{1,2,3})
            CheckInletCase(p,s.Fresh(),1303,6,pins.ToDictionary(x=>x.Key,x=>k),"cpu-"+k,dest,cache);
        var tower=s.Fresh();tower.Dock=2;
        CheckInletCase(p,tower,1303,6,pins,"cpu-ils",dest,cache);
        // Each of two goods from its own kind of tower, whatever the sheet itself would take.
        foreach(int dock in new[]{0,1,2}){
            var both=s.Fresh();both.Dock=dock;
            var pair=CheckInletCase(p,both,1303,60,new Dictionary<int,int>{{1001,4},{1002,5},{1003,1}},"cpu-both-"+dock,dest,cache);
            var stands=pair.Layouts.Pages.Single().buildings;
            foreach(var kind in new[]{new[]{1001,GameIds.PLS},new[]{1002,GameIds.ILS}})
                A(stands.Any(b=>b.inputObj!=null&&b.inputObj.itemId==kind[1]&&b.parameters[0]==kind[0])&&
                    !stands.Any(b=>b.inputObj!=null&&Layout.Tower(b.inputObj.itemId)&&b.inputObj.itemId!=kind[1]&&b.parameters!=null&&b.parameters.Length>0&&b.parameters[0]==kind[0]),"tower of "+kind[0]);
        }
        var spray=s.Fresh();spray.Spray=2;
        CheckInletCase(p,spray,1303,6,new Dictionary<int,int>(pins){{1143,2}},"cpu-spray",dest,cache);
        var back=CheckInletCase(p,s.Fresh(),1303,6,null,"cpu-reset",dest,cache);
        A(baseline.Area==back.Area&&baseline.Parts==back.Parts&&back.Docks==baseline.Docks&&
            !back.HasMixedPorts&&baseline.Layouts.Pages[0].ToBase64String().Split('"')[1]==
            back.Layouts.Pages[0].ToBase64String().Split('"')[1],"cache reset");
        var frac=s.Fresh();frac.Fractionate=true;
        CheckInletCase(p,frac,1121,6,new Dictionary<int,int>{{1120,2}},"fraction",dest,cache);
        var loop=s.Fresh();loop.LoopRecipe=58;
        CheckInletCase(p,loop,1109,6,new Dictionary<int,int>{{1114,2}},"xray",dest,cache);
        var page=s.Fresh();page.Limit=300;
        var green=CheckInletCase(p,page,6005,12,new Dictionary<int,int>{{1001,1},{1002,3},{1003,2}},"green",dest,cache);
        A(green.Modular&&green.Couriers>0&&green.Couriers==green.BillCount(GameIds.LogisticsBot),"module bill");
        var outside=new HashSet<int>{1101,1102,1104,1110,1112,1113,1114,1115,1118,1122,1124,1203,1301,1302,6001,6002,6003};
        var white=s.Fresh();white.Spray=1;white.AutoSpray=true;
        var compact=CheckInletCase(p,white.Fresh(),6006,6,null,"white-auto",dest,cache,outside);
        var bp=compact.Layouts.Pages.Single();
        A(compact.NetInlets.Count==23&&compact.Units.Sum(x=>x.Value.Count)==18&&compact.Area<2928&&
          Math.Max(bp.dragBoxSize_x,bp.dragBoxSize_y)<90&&compact.Parts<739&&compact.Docks==0&&
          bp.buildings.Count(x=>Stock.IsBelt(x.itemId))<652,"folded long line");
        CheckInletCase(p,white.Fresh(),6006,6,new Dictionary<int,int>{{1110,2},{6001,3},{6002,1}},
            "white-mixed",dest,cache,outside);
        int order=0;
        CheckInletCase(p,white.Fresh(),6006,6,outside.OrderBy(x=>x).ToDictionary(x=>x,x=>1+order++%3),
            "white-many",dest,cache,outside);
        // Two independent failure modes of the old long-line shortlist.
        // Keep the installed bill and the actual taps under the same audit.
        var longRun=CheckInletCase(p,white.Fresh(),1107,720,null,"long-coated",dest,null);
        A(longRun.Coaters>0 && longRun.NetInlets.Count==6 && longRun.Single && longRun.Docks==0 &&
          longRun.Area<5207 && longRun.Parts<1989 &&
          longRun.Layouts.Pages.Single().buildings.Count(b=>Stock.IsBelt(b.itemId))<1621,"long coated bill");
        var shared=CheckInletCase(p,white.Fresh(),1403,6,null,"long-shared",dest,null);
        A(shared.Coaters==0 && shared.NetInlets.Count==7 && shared.Single && shared.Docks==0 &&
          shared.Area<2976 && shared.Parts<888 &&
          shared.Layouts.Pages.Single().buildings.Count(b=>Stock.IsBelt(b.itemId))<797,"long shared routing");
        var limited=s.Fresh();limited.Inlets=new InletPolicy(pins,30);
        limited.CanDeliver=false;RejectBox(limited,6,"科技");
        limited.CanDeliver=true;limited.CourierMaxAngle=1;RejectBox(limited,6,"航程");
        limited.CourierMaxAngle=80;RejectBox(limited,9999,"运力");
        var spec=new PlanSpec{Factory=true,Ports=pins,SenderDispatch=true,DeliveryMetres=60};
        spec.Orders.Add(1303,1);
        string encoded=spec.Encode();
        A(encoded.StartsWith("FC11|")&&PlanSpec.Parse(encoded).Encode()==encoded,"mixed config");
        spec.Ports=new Dictionary<int,int>{{1001,4},{1002,5},{1003,3}};
        string kinds=spec.Encode();
        A(kinds.StartsWith("FC17|FC11|")&&PlanSpec.Parse(kinds).Encode()==kinds,"kinds of towers");
        foreach(string invalid in new[]{"FC17|","FC17|"+kinds,"FC17|"+encoded,kinds.Substring(5),"FC16|"+kinds,"FC14|2|"+kinds,kinds.Replace("1002=5","1002=6")}){
            bool refused=false;
            try{PlanSpec.Parse(invalid);}catch(InvalidDataException){refused=true;}
            A(refused,"FC17 accepted "+invalid.Substring(0,Math.Min(20,invalid.Length)));
        }
        spec.Closed=true;spec.Zone=2;kinds=spec.Encode();
        A(kinds.StartsWith("FC17|FC16|FC14|2|FC11|")&&PlanSpec.Parse(kinds).Encode()==kinds,"kinds of towers on a closed line");
        spec.Closed=false;spec.Zone=0;
        spec.Ports.Clear();spec.SenderDispatch=false;
        A(!spec.Encode().StartsWith("FC11|")&&PlanSpec.Parse(spec.Encode()).Ports.Count==0,"legacy config");
        Console.WriteLine("Inlet checks passed");
    }
}
