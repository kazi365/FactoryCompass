using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

// What lies on every belt, read from the sheet. Small sheets made by hand show
// the rules, planned ones are compared with the forecast and with the recipes.
public static partial class ChainTests {
    static int goodsChecks;
    static void Goods(bool ok,string what){goodsChecks++;A(ok,what);}
    sealed class Bench {
        readonly List<BlueprintBuilding> parts=new List<BlueprintBuilding>();
        internal BlueprintBuilding Add(int item,int recipe=0,int filter=0,params int[] parameters){
            var b=new BlueprintBuilding{index=parts.Count,itemId=(short)item,recipeId=(short)recipe,filterId=filter,parameters=parameters};
            parts.Add(b);return b;
        }
        // A run of belts. The first one takes the label.
        internal BlueprintBuilding[] Run(int n,params int[] label){
            var run=Enumerable.Range(0,n).Select(i=>Add(GameIds.BeltI,0,0,i==0?label:new int[0])).ToArray();
            for(int i=1;i<n;i++)run[i-1].outputObj=run[i];
            return run;
        }
        internal BlueprintBuilding Arm(BlueprintBuilding from,BlueprintBuilding to,int filter=0){
            var a=Add(GameIds.SorterI,0,filter);a.inputObj=from;a.outputObj=to;return a;
        }
        internal BlueprintBuilding Tower(params int[] goods){
            var t=Add(GameIds.PLS);t.parameters=new int[2048];
            for(int i=0;i<goods.Length;i++)t.parameters[6*i]=goods[i];
            return t;
        }
        internal static void Dock(BlueprintBuilding tower,BlueprintBuilding belt,int port,int slot){
            belt.inputObj=tower;belt.inputFromSlot=port;tower.parameters[193+4*port]=slot+1;
        }
        internal SheetFlow Read(){
            // 1: 1001 -> 1101, 2: 1101 and 1104 -> 1301, 3: 1101 -> 1101 and 1201
            var made=new Dictionary<int,int[]>{{1,new[]{1101}},{2,new[]{1301}},{3,new[]{1101,1201}}};
            var used=new Dictionary<int,int[]>{{1,new[]{1001}},{2,new[]{1101,1104}},{3,new[]{1101}}};
            return new SheetFlow(new BlueprintData{buildings=parts.ToArray()},r=>made[r],r=>used[r]);
        }
    }
    static string On(SheetFlow f,BlueprintBuilding b){return string.Join("+",f.At(b.index).OrderBy(i=>i).Select(i=>i.ToString()).ToArray());}

    static void GoodsRules(){
        // Ore comes in, is smelted, and the plates go to a tower.
        var t=new Bench();
        var ore=t.Run(4,1001,60);var smelter=t.Add(GameIds.ArcSmelter,1);var plates=t.Run(3);var tower=t.Tower(1101,1104);
        var give=t.Arm(ore[2],smelter);var take=t.Arm(smelter,plates[0]);
        plates[2].outputObj=tower;plates[2].outputToSlot=0;
        var copper=t.Run(3);Bench.Dock(tower,copper[0],5,1);var idle=t.Run(2);
        var f=t.Read();
        Goods(ore.All(b=>On(f,b)=="1001")&&On(f,give)=="1001","ore belt");
        Goods(plates.All(b=>On(f,b)=="1101")&&On(f,take)=="1101","plates");
        Goods(copper.All(b=>On(f,b)=="1104"),"out of the tower by its port");
        Goods(idle.All(b=>On(f,b)==""),"nothing on a belt that nothing fills");
        Goods(f.Role(smelter,1001)==SheetFlow.Uses&&f.Role(smelter,1101)==SheetFlow.Makes&&f.Role(smelter,1104)==SheetFlow.None,"smelter");
        Goods(f.Role(tower,1101)==SheetFlow.Carries&&f.Role(tower,1001)==SheetFlow.None,"tower");
        Goods(string.Join(" ",f.Goods.Select(i=>i.ToString()).ToArray())=="1001 1104 1101"&&f.Entering.SetEquals(new[]{1001,1104})&&f.Leaving.SetEquals(new[]{1101}),"what comes in and goes out");
        Goods(f.Main(smelter)==1101&&f.Main(give)==1001&&f.Main(idle[0])==0,"what a click means");

        // Two goods on one belt. A sorter without a filter takes what fits.
        t=new Bench();
        var mix=t.Run(5,1101,60);var side=t.Run(2,1104,60);side[1].outputObj=mix[1];
        var bench=t.Add(GameIds.AssemblerI,2);var smelt=t.Add(GameIds.ArcSmelter,3);
        var both=t.Arm(mix[3],bench);var one=t.Arm(mix[3],bench,1104);var fits=t.Arm(mix[3],smelt);
        var box=t.Add(GameIds.SmallStorage);var store=t.Arm(mix[4],box);var again=t.Arm(box,t.Run(1)[0],1101);
        f=t.Read();
        Goods(On(f,mix[0])=="1101"&&On(f,mix[4])=="1101+1104","side belt joins");
        Goods(On(f,both)=="1101+1104"&&On(f,one)=="1104"&&On(f,fits)=="1101","sorters");
        Goods(On(f,store)=="1101+1104"&&On(f,box)=="1101+1104"&&On(f,again)=="1101","through a box");
        Goods(f.Leaving.SetEquals(new[]{1201,1301}),"goods a recipe also takes do not only leave");

        // Splitters: evenly, and with a filter on the first outlet.
        foreach(bool sorted in new[]{false,true}){
            t=new Bench();
            var a=t.Run(2,1101,60);var b=t.Run(2,1104,60);b[1].outputObj=a[1];
            var split=t.Add(GameIds.Splitter,0,sorted?1104:0,0,1,0,0,0,0);a[1].outputObj=split;
            var first=t.Run(3);first[0].inputObj=split;first[0].inputFromSlot=1;
            var other=t.Run(3);other[0].inputObj=split;other[0].inputFromSlot=2;
            f=t.Read();
            Goods(On(f,first[2])==(sorted?"1104":"1101+1104")&&On(f,other[2])==(sorted?"1101":"1101+1104"),"splitter "+sorted);
        }
        // A closed loop ends, and so does a recipe that feeds itself.
        t=new Bench();
        var ring=t.Run(6);ring[5].outputObj=ring[0];var mill=t.Add(GameIds.ArcSmelter,3);t.Arm(mill,ring[2],1101);t.Arm(ring[4],mill,1101);
        f=t.Read();
        Goods(ring.All(b=>On(f,b)=="1101"),"loop");
    }

    // A planned sheet: every sorter knows its load, every machine gets and
    // gives all its recipe names, and the forecast agrees on every belt.
    static void GoodsPlan(string fixture,int product,double rate,int spray){
        Stock basic;var recipes=Vanilla(fixture,out basic);var s=basic.Fresh();
        s.Spray=spray;recipes.Spray=spray;
        var task=new AutoPlan{Recipes=recipes,Product=product,PerMinute=rate,Stock=s,Family=i=>i,Outside=new HashSet<int>(new[]{1120,1121})};
        AutoPlan model=null;AutoPlan.Result best=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(()=>false,(m,x)=>{if(x.Complete){best=x;model=m;}});
        A(best!=null&&best.Pick!=null,"no plan for "+product);
        var known=new Dictionary<int,Formula>();
        foreach(var n in model.Chain.Active)if(n.Recipe!=null)known[n.Recipe.Id]=n.Recipe;
        var pick=best.Pick;int belts=0,arms=0,told=0;
        var load=pick.Modular?null:pick.ForecastLine(model.Chain,best.Equipment,null,true).Load;
        foreach(var page in pick.Layouts.Pages){
            var f=new SheetFlow(page,r=>known[r].Out,r=>known[r].In);
            var into=page.buildings.Where(b=>Stock.IsArm(b.itemId)).ToLookup(b=>b.outputObj);
            var from=page.buildings.Where(b=>Stock.IsArm(b.itemId)).ToLookup(b=>b.inputObj);
            foreach(var b in page.buildings){
                bool belt=Stock.IsBelt(b.itemId),arm=Stock.IsArm(b.itemId);
                if(arm){
                    arms++;Goods(f.At(b.index).Count>0,product+" sorter "+b.index+" is empty");
                    foreach(int item in f.At(b.index))if(Stock.IsBelt(b.inputObj.itemId))
                        Goods(f.At(b.inputObj.index).Contains(item),product+" sorter "+b.index+" takes "+item+" from a belt without it");
                }
                if(belt)belts++;
                LoadInfo l;
                if(load!=null&&(belt||arm)&&load.TryGetValue(b.index,out l)&&l.Material>0&&l.Rate>0){
                    told++;Goods(f.At(b.index).Contains(l.Material),product+" part "+b.index+" carries "+l.Material+", read "+On(f,b));
                }
                // Labs stand on the one that the sorters serve.
                if(b.recipeId==0||b.localOffset_z>.5f)continue;
                foreach(int item in known[b.recipeId].In)Goods(into[b].Any(a=>f.At(a.index).Contains(item)),product+" machine "+b.index+" gets no "+item);
                foreach(int item in known[b.recipeId].Out)Goods(from[b].Any(a=>f.At(a.index).Contains(item)),product+" machine "+b.index+" keeps "+item);
            }
            Goods(f.Goods.Distinct().Count()==f.Goods.Count&&f.Goods.Contains(product)==page.buildings.Any(b=>b.recipeId>0&&known[b.recipeId].Out.Contains(product)),product+" list");
            if(spray>0)Goods(page.buildings.Where(b=>b.itemId==GameIds.SprayCoater).All(b=>f.Role(b,f.Main(b))==SheetFlow.Uses&&f.Main(b)>=GameIds.ProliferatorI),product+" coaters");
        }
        Goods(pick.Modular||told>belts/2,"compared with the forecast "+told+" of "+belts);
        Console.WriteLine("Goods on "+product+" at "+rate+(spray>0?" with proliferator":"")+": "+pick.Layouts.Pages.Count+" sheets, "+belts+" belts, "+arms+" sorters, "+told+" compared with the forecast");
    }
    public static void SheetFlows(string fixture){
        GoodsRules();
        GoodsPlan(fixture,GameIds.Processor,90,0);
        GoodsPlan(fixture,GameIds.Processor,60,2);
        GoodsPlan(fixture,GameIds.YellowMatrix,120,0);
        Console.WriteLine("Sheet flow: "+goodsChecks+" checks passed.");
    }
}
