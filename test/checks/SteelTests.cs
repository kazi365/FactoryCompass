using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using FactoryCompass;

public static partial class ChainTests {
    static Stock SteelStock(Stock vanilla,int belt,int arm,int smelter=2302){
        var s=vanilla.Fresh();
        s.Limit=150;s.ArmTier=arm;s.BeltTier=belt;s.Grid=1;s.InGame=true;s.Bag=id=>1000;
        s.MachineIds=new Dictionary<int,int>{{1101,smelter},{1103,smelter}};
        s.Unlocked=i=>i<2000||i>=2001&&i<=2000+belt||i>=2011&&i<=2010+arm||
            i==2201||i==2302||i==smelter;
        return s;
    }
    static AutoPlan.Result SteelRun(Planner p,Stock s,int rate,bool external=false){
        var plan=new AutoPlan{Recipes=p,Product=1103,PerMinute=rate,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(external?new[]{1101}:new int[0])};
        AutoPlan.Result result=null;
        new RecipeSearch(plan,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete)result=r;});
        A(result!=null,"missing steel result");
        return result;
    }
    static void SteelPage(Planner p,Stock s,int goal,string name,string folder){
        var result=SteelRun(p,s,goal);
        var q=result.Pick;
        A(q!=null&&q.Single&&AutoPlan.Verified(q),name+" single page "+result.Problem);
        var bp=RoundTrip(q.Layouts.Pages.Single());
        var units=bp.buildings;
        int pairs=(goal+19)/20;
        int arms=s.ArmTier;
        int belt=s.BeltTier;
        var ore=units.Where(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]==1001).ToArray();
        int lines=goal*3>ArmTransport.Belt(GameIds.Belt(belt))?2:1;
        A(q.NetInlets.Count==1&&q.NetInlets[1001]==3*goal&&ore.Length==lines&&
            ore.Sum(b=>b.parameters[1])==3*goal&&ore.All(b=>b.parameters[1]<=ArmTransport.Belt(b.itemId)),name+" inlet rates");
        A(q.Parts<=s.Limit&&ChainSheets.FitsPage(bp,s)&&q.Area<=Math.Max(3,3*(pairs-1)+1)*(8+lines),name+" compact bounds");
        A(units.Count(b=>b.recipeId==1)==pairs&&units.Count(b=>b.recipeId==63)==pairs,name+" paired smelters");
        A(units.All(b=>s.Unlocked(b.itemId))&&units.Where(b=>Stock.Belts.Contains(b.itemId)).All(b=>b.itemId==GameIds.Belt(belt)),name+" belt tier");
        A(units.Where(b=>Stock.Belts.Contains(b.itemId)).All(b=>b.localOffset_z==0&&b.localOffset_z2==0),name+" flat inlets and exit");
        var outlet=units.Single(b=>Stock.Belts.Contains(b.itemId)&&b.outputObj==null&&
            b.parameters.Length>=2&&b.parameters[0]==1103);
        A(outlet.parameters[1]==goal,name+" steel outlet rate");
        if(!s.Reverse){
            var poles=units.Where(b=>b.itemId==GameIds.TeslaTower);
            A(!poles.Any(b=>b.localOffset_y==outlet.localOffset_y&&b.localOffset_x>outlet.localOffset_x)&&
                ore.All(head=>!poles.Any(b=>b.localOffset_y==head.localOffset_y&&b.localOffset_x<head.localOffset_x)),
                name+" straight extensions free of towers");
        }
        if(goal==180&&belt==1&&s.SiteWidth==0){
            // A one-cell stagger uses one less yellow arm per pair. Keep
            // the former tight bound in Compact and require alignment otherwise.
            bool compact=s.Weights.Area>=.42;
            if(compact) A(q.Area<=243&&q.Parts<=105,name+" compact dual feed");
            else A(!q.Staggered&&q.Area<=250&&q.Parts<=(arms==1?110:105),name+" aligned dual feed");
            A(ore.Select(b=>b.parameters[1]).OrderBy(x=>x).SequenceEqual(new[]{240,300}),name+" whole pairs per feed");
        }
        var taps=units.Where(b=>Stock.Arms.Contains(b.itemId)).ToArray();
        A(taps.All(b=>b.itemId==GameIds.Sorter(arms)),name+" arm tier");
        foreach(var b in units.Where(b=>b.recipeId==1)){
            var into=taps.Where(a=>a.outputObj==b).ToArray();
            var transfer=taps.Where(a=>a.inputObj==b).ToArray();
            A(into.Sum(a=>ArmTransport.Rate(s,a))>=60&&transfer.Sum(a=>ArmTransport.Rate(s,a))>=60,name+" arm rate");
            var target=transfer[0].outputObj;
            bool staggered=Math.Abs(target.localOffset_x-b.localOffset_x)>.5&&Math.Abs(target.localOffset_y-b.localOffset_y)>.5;
            int span=staggered?1:2;
            A(transfer.Length==(arms==1&&span==2?2:1)&&transfer.All(a=>ArmTransport.Span(a)==span&&
                a.filterId==1101&&a.outputObj.recipeId==63),name+" direct pair reach");
        }
        A(Math.Abs(q.Trial.Rate[1103]-goal)<1e-5&&q.Trial.Starved!=null&&q.Trial.Starved.Count==0,name+" met on requested feed");
        Layout.Validate(bp);Layout.ValidatePowerClearance(bp);GridCheck(bp);TransportGraph(bp,q);
        if(goal==90&&belt==1&&arms==1&&!s.Reverse){
            var chain=Build(p,s,Basket(1103),90);
            var probe=new SupplyTrial(q,chain,s,GameIds.Steel,90);
            var port=probe.Ports.Single();
            var actual=probe.Measure(new Dictionary<SupplyTrial.Port,double>{{port,180}});
            A(!actual.Met&&actual.Waiting==2&&actual.Stage==GameIds.IronIngot&&actual.Missing==GameIds.IronOre&&
                Math.Abs(actual.Suggested-60)<1e-6&&Math.Abs(actual.Shortfall-90)<1e-6&&
                probe.Measure(new Dictionary<SupplyTrial.Port,double>{{port,270}}).Met,"shortfall message");
            SteelFlowChecks(p,s,chain,q);
            var bad=RoundTrip(bp);
            var arm=bad.buildings.First(a=>Stock.Arms.Contains(a.itemId)&&a.filterId==1101);
            arm.localOffset_x2=arm.localOffset_x;
            arm.localOffset_y2=arm.localOffset_y-1.4f;
            bool rejected=false;
            try{Layout.Validate(bad);}catch(InvalidDataException e){rejected=e.Message.Contains("过近");}
            A(rejected,"reject TooClose smelter transfer");
        }
        if(!String.IsNullOrEmpty(folder)){
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,name+".txt"),bp.ToBase64String());
        }
        Console.WriteLine(name+" "+bp.dragBoxSize_x+"x"+bp.dragBoxSize_y+" parts="+q.Parts+
            " ore="+String.Join("+",ore.Select(b=>b.parameters[1].ToString()).ToArray())+" rate="+q.Trial.Rate[1103].ToString("0.##"));
    }

    public static void SteelChecks(string fixture,string folder){
        Stock basic;
        var p=Vanilla(fixture,out basic);
        foreach(int belt in new[]{1,2,3})
        foreach(int arm in new[]{1,2,3,4})
        foreach(int goal in new[]{20,30,60,80,90,120,130,160,180,240})
            SteelPage(p,SteelStock(basic,belt,arm),goal,"steel-"+goal+"-"+belt+"-"+arm,folder);
        var turned=SteelStock(basic,1,1);
        turned.SiteWidth=9;turned.SiteHeight=13;turned.Reverse=true;
        SteelPage(p,turned,90,"steel-90-turn",folder);
        turned.SiteHeight=27;
        SteelPage(p,turned,180,"steel-180-turn",folder);
        var narrow=SteelStock(basic,1,1);
        narrow.SiteWidth=25;narrow.SiteHeight=10;
        SteelPage(p,narrow,180,"steel-180-narrow",folder);
        var tight=SteelStock(basic,1,1);
        tight.Weights=OptimizeWeights.Compact;
        SteelPage(p,tight,180,"steel-180-compact",folder);
        var area=SteelStock(basic,1,2);
        area.Weights=new OptimizeWeights(100,0,0,0);
        A(SteelRun(p,area,180).Pick.Area<=243,"choose the smaller footprint at full area weight");
        var small=SteelStock(basic,2,2);
        small.SiteWidth=2;small.SiteHeight=2;
        A(SteelRun(p,small,90).Pick==null,"respect site cap");
        var external=SteelRun(p,SteelStock(basic,1,1),90,true).Pick;
        A(external!=null&&external.NetInlets.ContainsKey(1101)&&!external.NetInlets.ContainsKey(1001),"external iron ingots");
        var manual=SteelStock(basic,1,1);
        var externalChain=Build(p,manual,Basket(1103),90,null,1101);
        var manualProbe=new SupplyTrial(external,externalChain,manual,1103,90);
        var ingots=manualProbe.Ports.Single();
        A(ingots.Item==1101&&Math.Abs(manualProbe.Measure(
            new Dictionary<SupplyTrial.Port,double>{{ingots,135}}).Suggested-45)<1e-5,
            "allow imported intermediates, not only ore");
        var automatic=SteelStock(basic,2,2);
        automatic.BeltTier=automatic.ArmTier=0;automatic.MachineIds.Clear();
        var mixed=SteelRun(p,automatic,90).Pick;
        A(mixed!=null&&mixed.Single&&mixed.Area<=117&&AutoPlan.Verified(mixed),"automatic tiers");
        Console.WriteLine("PASS 124 steel layouts, belt and arm tiers, finite inputs, rotation, site, external and auto");
    }
}
