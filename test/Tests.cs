using System;
using FactoryCompass;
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
        Console.WriteLine(cases+" passed.");
    }
}
