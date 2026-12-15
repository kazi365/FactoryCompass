using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;

public static partial class ChainTests {
    public static void UpgradeTests(){
        var p=Warper();
        var s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Tier=3;
        p.Add(new Formula{Id=9,Type=1,Ticks=240,In=new[]{1006},Qty=new[]{4},Out=new[]{1104,1109},Yield=new[]{1,1}});
        Recipe(p,1,917,1109,60,2,1011,1);
        Action<int> match=id=>{
            A(p.Get(1109).Id==id,"recipe order in theory");
            var graph=Build(p,s,Basket(1109),60);
            A(graph.Nodes[1109].Recipe.Id==id,"recipe order in demand graph");
        };
        match(17);
        p.Preference=RoutePreference.Rare;match(917);
        p.Known=id=>id!=917;match(17);
        p.Known=id=>true;p.Preference=RoutePreference.Economy;match(917);
        p.Choices[1109]=p.Recipes[1109].FindIndex(f=>f.Id==9);match(9);
        var root=new AutoPlan{Stock=s,Recipes=p,Product=1109,PerMinute=60,Outside=new HashSet<int>(),Family=i=>i};
        AutoPlan.Result chosen=null;AutoPlan model=null;
        new RecipeSearch(root,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,r)=>{model=m;chosen=r;});
        A(chosen!=null&&chosen.Pick!=null&&chosen.Equipment.RecipeIds[1109]==9,"pinned secondary recipe");
        var tree=RecipeSearch.Route(model,chosen);
        A(tree.Steps[1109].Formula.Id==9&&tree.Extra[1104]==60&&tree.Supply[1006]==240,"dual output preview");
        A(chosen.Pick.Layouts.Pages.Single().buildings.Any(b=>b.recipeId==9),"recipe in blueprint");
        p=Warper();s=Inventory(p);s.Factory=s.Single=true;s.Mode=1;s.Tier=3;s.Dock=1;s.StationStack=4;
        var fast=GetOne(p,s,1101,7200);
        A(fast.Forecasts>0&&fast.Forecasts<fast.Tested&&fast.Pick.Trial.Seconds>0,"shortlist requires complete forecast");
        A(fast.Pick.Discharge.Count==1&&fast.Pick.Pilers==6&&fast.Pick.FeedSplitters==0,"two levels of east stacking");
        var iron=RoundTrip(fast.Pick.Layouts.Pages.Single());
        GridCheck(iron);TransportGraph(iron,fast.Pick);
        A(iron.buildings.Count(b=>b.outputObj!=null&&Layout.Tower(b.outputObj.itemId))==1,"one tower receiver");
        var bad=RoundTrip(iron);
        var tap=bad.buildings.First(b=>b.itemId==GameIds.Splitter);
        int gap=Enumerable.Range(0,4).Single(k=>!bad.buildings.Any(b=>
            b.outputObj==tap&&b.outputToSlot==k||b.inputObj==tap&&b.inputFromSlot==k));
        var extraBelt=new BlueprintBuilding{itemId=2003,index=bad.buildings.Length,
            localOffset_x=tap.localOffset_x+new[]{0,1,0,-1}[gap],localOffset_y=tap.localOffset_y+new[]{1,0,-1,0}[gap]};
        bad.buildings=bad.buildings.Concat(new[]{extraBelt}).ToArray();
        bool collision=false;
        try{Layout.Validate(bad);}catch(InvalidDataException e){collision=e.Message=="传送带占用分流器空口";}
        A(collision,"native paste rejects ground belts at a splitter's unused port");
        var locked=s.Fresh();locked.Unlocked=id=>id!=GameIds.Piler;
        A(GetOne(p,locked,1101,7200).Pick.Pilers==0,"locked piler fallback");
        var fixedGrade=s.Fresh();fixedGrade.BeltTier=3;
        A(GetOne(p,fixedGrade,1203,120).Pick.Layouts.Pages.Single().buildings.All(b=>!Stock.Belts.Contains(b.itemId)||b.itemId==2003),"manual belt pin");
        p.Add(new Formula{Id=740,Type=4,Ticks=120,In=new[]{1208},Qty=new[]{2},Out=new[]{1122,1120},Yield=new[]{2,2}});
        var anti=GetOne(p,s,1122,30).Pick.Layouts.Pages.Single().buildings;
        var collider=anti.First(b=>b.itemId==GameIds.ParticleCollider);
        A(anti.Where(b=>Layout.Tower(b.itemId)).All(b=>Math.Abs(b.localOffset_x-collider.localOffset_x)>8),
            "collider body clears the station port stub");
        var cap=s.Fresh();cap.Limit=300;cap.Dock=0;
        var modules=GetOne(p,cap,1203,120).Pick;
        A(modules.Modular&&modules.LargestPage<=300&&modules.TowerIn&&modules.TowerOut,"automatic tower split");
        A(modules.Trial.Rate[1203]>=119.999&&modules.NetInlets.Keys.OrderBy(i=>i).SequenceEqual(new[]{1001,1002}),"intermediate rates cancel");
        foreach(var page in modules.Layouts.Pages){
            var b=RoundTrip(page);Layout.Validate(b);GridCheck(b);ChainSheets.ValidateModule(b);
            A(b.buildings.Count(x=>Layout.Tower(x.itemId))>=2,"each page independent");
        }
        cap.Limit=1;
        var tiny=new AutoPlan{Stock=cap,Recipes=p,Product=1203,PerMinute=120,Outside=new HashSet<int>(),Family=i=>i};
        AutoPlan.Result error=null;tiny.Run(()=>false,r=>error=r);
        A(error!=null&&error.Pick==null&&!String.IsNullOrEmpty(error.Problem),"impossible cap");
        cap.Unlocked=id=>id!=GameIds.PLS&&id!=GameIds.ILS;
        A(!ChainSheets.MaySplit(cap),"no undeveloped towers");
        var frac=s.Fresh();frac.Fractionate=true;frac.BeltTier=3;
        var ring=GetOne(p,frac,1121,360).Pick;
        double normal=ring.Trial.Rate[1121];
        A(normal>0&&ring.Trial.First[1121]>0,"fractionator warms up");
        var hydrogen=ring.Layouts.Pages.Single().buildings.First(b=>b.outputObj!=null&&b.outputObj.itemId==GameIds.Fractionator);
        hydrogen.itemId=2001;
        A(ring.Forecast(null,frac).Rate[1121]<normal*.5,"slower recirculation lowers actual output");
        ring.Discharge.Clear();Eq(0,ring.Forecast(null,frac).Rate[1121]);
        p.Add(new Formula{Id=58,Type=5,Ticks=240,In=new[]{1114,1120},Qty=new[]{1,2},Out=new[]{1120,1109},Yield=new[]{3,1}});
        p.Add(new Formula{Id=121,Type=5,Ticks=240,In=new[]{1114,1120,1006},Qty=new[]{2,1,1},Out=new[]{1114},Yield=new[]{3}});
        foreach(var id in new[]{58,121}){
            var loop=s.Fresh();loop.LoopRecipe=id;
            int product=id==58?1120:1114;
            var q=GetOne(p,loop,product,180).Pick;
            A(q.Trial.First[product]>0&&q.Trial.Rate[product]>=179.999,"primed net outflow");
            q.Discharge.Clear();
            Eq(0,q.Forecast(null,loop).Rate[product]);
        }
        Console.WriteLine("0.2.0 recipe parity, surplus, Top-K, locked equipment, stacking, modules, slow and blocked loops OK");
    }
}
