using System;
using FactoryCompass;
using System.Collections.Generic;
using System.Linq;
class Check {
    static int cases;
    static void Test(bool pass,string text) {
        if(!pass) throw new Exception("Failed: "+text);
        Console.WriteLine("OK: "+text); cases++;
    }
    static void Main() {
        double d;
        Test(Expression.Try("(30+15)*2",out d)&&d==90,"rate expression");
        Test(Expression.Try("（1.5＋0.5）×60÷2",out d)&&d==60,"localized expression");
        Test(!Expression.Try("2/0",out d) && !Expression.Try("1(2)",out d) && !Expression.Try("()",out d),"invalid inputs");
        Test(Expression.Try("-(-2)+3*4",out d)&&d==14,"operator precedence");
        Planner c=new Planner();
        c.Machines[1]=new System.Collections.Generic.List<Machine> { new Machine(2901,1,.48),new Machine(2902,3,1.44) };
        c.Add(new Formula{Id=27,Type=1,Ticks=480,In=new[]{1112,1118},Qty=new[]{1,1},Out=new[]{6003},Yield=new[]{1},Productive=true});
        Test(c.FinalCapacity(6003,27,2901,12)==90 && c.FinalCapacity(6003,27,2901,9)==67.5,"blueprint final step capacity");
        Test(c.FinalCapacity(6003,27,2902,12)==270 && c.FinalCapacity(6003,27,2303,20)==0,"blueprint machine type and speed");
        c.Chain=false;
        var p=c.Calculate(6003,90);
        Test(p.Machines==12 && Math.Abs(p.MW-5.76)<1e-8,"90/min, 8 seconds -> 12 units at x1");
        Test(p.Supply[1112]==90 && p.Supply[1118]==90,"direct supply");
        c.Spray=1; p=c.Calculate(6003,90); Test(p.Machines==10 && p.Supply[1112]==72 && Math.Abs(p.MW-12)<1e-8,"25% productive spray and rounded power");
        c.Spray=2; p=c.Calculate(6003,90); Test(p.Machines==6 && p.Supply[1118]==90,"100% speed spray");
        c.Tier=1; c.Spray=0; p=c.Calculate(6003,90); Test(p.Machines==4,"equipment speed");
        c.Tier=0; c.Chain=true;
        c.ByType[1]=2902;
        Test(c.Calculate(6003,90).Machines==4,"independent machine family");
        c.ByProduct[6003]=2901;
        Test(c.Calculate(6003,90).Machines==12,"product override beats family");
        c.ByProduct.Clear(); c.ByType.Clear();
        foreach(int k in new[]{1112,1118}) c.Add(new Formula{Id=k,Type=1,Ticks=60,In=new[]{7},Qty=new[]{1},Out=new[]{k},Yield=new[]{1}});
        c.Add(new Formula{Id=7,Type=1,Ticks=60,In=new[]{9},Qty=new[]{4},Out=new[]{7,8},Yield=new[]{2,1}});
        p=c.Calculate(6003,48); Test(Math.Abs(p.Steps[7].Equivalent-.8)<.00001 && p.Steps[7].Count==1,"merge shared upstream before rounding");
        Test(p.Supply[9]==192 && p.Extra[8]==48,"co-product and batch size");
        c.ByProduct[1118]=2902; var mix=c.Calculate(6003,48);
        Test(mix.Steps[1118].Machine.Id==2902 && mix.Steps[1112].Machine.Id==2901 && mix.Supply[9]==192,"mixed tiers preserve materials");
        c.ByProduct.Clear();
        c.External.Add(7); p=c.Calculate(6003,48); Test(p.Supply[7]==96 && p.Steps.Count==3,"supply boundary");
        c.External.Clear(); c.Add(new Formula{Id=9,Type=1,Ticks=60,In=new[]{7},Qty=new[]{1},Out=new[]{9},Yield=new[]{1}});
        p=c.Calculate(6003,48); Test(p.Loop && p.Supply[7]==192,"cycle detection");
        c.Add(new Formula{Id=10,Type=1,Ticks=60,In=new[]{10},Qty=new[]{1},Out=new[]{10},Yield=new[]{2}});
        Test(!c.Recipes.ContainsKey(10),"ignore self-feeding formulas");
        Planner tree=new Planner();
        tree.Machines[1]=c.Machines[1];
        tree.Add(new Formula{Id=100,Type=1,Ticks=60,In=new[]{1301,1302},Qty=new[]{2,2},Out=new[]{1303},Yield=new[]{1}});
        tree.Add(new Formula{Id=101,Type=1,Ticks=60,In=new[]{1101,1104},Qty=new[]{2,1},Out=new[]{1301},Yield=new[]{2}});
        tree.Add(new Formula{Id=102,Type=1,Ticks=60,In=new[]{1105,1104},Qty=new[]{2,1},Out=new[]{1302},Yield=new[]{1}});
        foreach(int id in new[]{1101,1104,1105})tree.Add(new Formula{Id=id,Type=1,Ticks=60,In=new[]{id==1101?1001:id==1104?1002:1003},Qty=new[]{1},Out=new[]{id},Yield=new[]{1}});
        var chip=tree.Calculate(1303,90);
        var route=tree.Route(chip,1303);
        Test(route.Select(q=>q.Item).SequenceEqual(new[]{1301,1101,1001,1104,1002,1302,1105,1003,1104,1002}),"processor route follows both branches");
        Test(route[0].Depth==0&&route[1].Depth==1&&route[2].Depth==2&&route[0].Quantity==2&&route[2].Toggle==false,"recipe depth, quantity and raw leaf");
        Test(route.Last().Parent==1104&&route.Where(q=>q.Item==1002).Select(q=>q.PerMinute).SequenceEqual(new[]{90d,180d}),"each consumer gets its share of copper ore");
        Test(route[0].Amount(0)==2&&route[0].Amount(1)==180&&route[0].Amount(2)==3,"route batch, minute and second");
        Test(route.Where(q=>q.Item==1104).Select(q=>q.PerMinute).SequenceEqual(new[]{90d,180d})&&chip.Required(1104)==270&&chip.Required(1002)==270,"shared branch intake vs aggregate");
        Test(chip.Required(9999)==0,"no demand for unrelated item");
        tree.Get(1303).Productive=true;tree.Get(1301).Productive=true;tree.Spray=1;
        var sprayed=tree.Calculate(1303,90);
        Test(Math.Abs(tree.Route(sprayed,1303)[0].PerMinute-144)<1e-7&&Math.Abs(sprayed.Required(1101)-115.2)<1e-7,"spray bonus compounds across stages");
        tree.Spray=0;
        var hidden=tree.Route(chip,1303,new HashSet<int>{1301});
        Test(hidden.Count==6&&!hidden.Any(q=>q.Item==1101)&&hidden.Any(q=>q.Item==1002)&&chip.Steps.ContainsKey(1301),"collapse changes display only");
        tree.External.Add(1301);
        route=tree.Route(tree.Calculate(1303,90),1303);
        Test(route[0].External&&!route.Any(q=>q.Item==1001)&&route.Any(q=>q.Item==1002),"supply stops only selected branch");
        tree.External.Remove(1301);
        Test(tree.Route(tree.Calculate(1303,90),1303).Count==10,"restore internal production");
        var dag=new CraftPlan(tree,chip,1303);
        Test(dag.Materials.Count()==6&&dag.Items[1104].TotalRate==270&&dag.Items[1104].MachineCount==chip.Steps[1104].Count,"one consolidated copper stage");
        Test(dag.Items[1104].Consumers.SetEquals(new[]{1301,1302})&&dag.Highlight(1301,1104)&&dag.Highlight(1302,1104)&&!dag.Highlight(1303,1104),"consumer highlights");
        var inside=new HashSet<int>();
        var level=dag.CraftLevel(1303);
        tree.SetImport(1302,true,inside);
        var cut=new CraftPlan(tree,tree.Calculate(1303,90),1303);
        Test(cut.CraftLevel(1303)==level&&cut.CraftLevel(1302)==dag.CraftLevel(1302)&&!cut.Items.ContainsKey(1105)&&cut.Items[1104].TotalRate==90,"supply cut keeps levels, removes unreachable line");
        tree.SetImport(1302,false,inside);
        Test(new CraftPlan(tree,tree.Calculate(1303,90),1303).Items.Count==dag.Items.Count,"restore material DAG");
        Test(dag.Items.Keys.All(id=>tree.UsualLevel(id)==dag.CraftLevel(id)),"product groups follow the route levels");
        var shelf=new Planner();
        foreach(var r in new[]{new[]{1,1001,1101},new[]{2,1101,1201},new[]{3,1001,1201},new[]{4,1302,1301},new[]{5,1301,1302}})
            shelf.Add(new Formula{Id=r[0],Type=1,Ticks=60,In=new[]{r[1]},Qty=new[]{1},Out=new[]{r[2]},Yield=new[]{1}});
        shelf.SelectSource(1201,3);
        Test(new CraftPlan(shelf,new Plan(),1201).CraftLevel(1201)==2&&shelf.UsualLevel(1201)==3&&shelf.UsualLevel(1101)==2&&shelf.UsualLevel(1001)==1,"recipe choices do not regroup products");
        Test(shelf.UsualLevel(1301)>=2&&shelf.UsualLevel(1302)>=2,"recipe loops still get a group");
        foreach(int id in new[]{1003,1116,1117,1121}){
            int feed=id==1121?1120:1005;
            int recipe=id==1003?34:3000+id;
            tree.Add(new Formula{Id=recipe,Type=1,Ticks=60,In=new[]{feed},Qty=new[]{2},Out=new[]{id},Yield=new[]{1}});
            Test(tree.Sources(id).Count()==(id==1121?3:2)&&tree.Sources(id).Any(x=>x.IsMining&&x.Inputs.Length==0),"dual source "+id);
            tree.SelectSource(id,recipe);tree.SetImport(id,true,inside);
            Test(tree.External.Contains(id)&&new CraftPlan(tree,new Plan(),1303).CraftLevel(id)==2,"external retains selected level "+id);
            tree.SelectSource(id,Planner.Gather);
            Test(!tree.External.Contains(id)&&new CraftPlan(tree,new Plan(),1303).CraftLevel(id)==1,"gather clears import "+id);
        }
        Test(tree.SelectSource(1121,115)&&tree.InputBoundary(1303).Contains(1121)&&
            tree.SelectedSource(1121).Inputs.Single()==1120&&new CraftPlan(tree,chip,1303).CraftLevel(1121)==2,"deuterium fractionation feeder");
        Test(tree.SelectSource(1121,4121)&&!tree.InputBoundary(1303).Contains(1121),"switch from fraction feeder to inline");
        Test(tree.InputBoundary(1303).IsSupersetOf(new[]{1116,1117,1120,1208}),"direct source boundary");
        Test(!tree.UsesStationItems(1303)&&tree.UsesStationItems(2103),"restrict stations only for belt infrastructure");
        tree.Add(new Formula{Id=1304,Type=1,Ticks=60,In=new[]{2104},Qty=new[]{1},Out=new[]{1304},Yield=new[]{1}});
        Test(tree.UsesStationItems(1304),"station ingredient remains producible");
        Test(!tree.SetImport(1003,true,inside)&&!tree.External.Contains(1003),"cannot import a direct source");
        var previousSource=new CraftPlan(tree,chip,1303,new Dictionary<int,Formula>{{1003,tree.Get(1003)}});
        Test(previousSource.CraftLevel(1003)==1&&previousSource.ReachableRecipes().Distinct().Count()==5,"no stale hidden choice or duplicate import");
        Test(new CraftPlan(c,p,6003).CraftLevel(6003)>1,"cycle guard");
        Test(new[]{1,150,151,300,301,900,901,3600,3601,12500}.Select(BlueprintTech.Level)
            .SequenceEqual(new[]{1,1,2,2,3,3,4,4,5,5}),"actual page batch construction levels");
        Console.WriteLine(cases+" passed.");
    }
}
