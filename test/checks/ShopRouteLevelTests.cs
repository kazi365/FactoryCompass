using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

public static class ShopRouteLevelTests {
    const int ShelfA=20001,ShelfB=20002,Part=20003,Plate=20004,Coil=20005;
    static void Check(bool ok,string message){
        if(!ok)throw new Exception(message);
    }
    static void Add(Planner data,int recipe,int product,params int[] inputs){
        data.Add(new Formula{Id=recipe,Ticks=60,In=inputs,Qty=inputs.Select(id=>1).ToArray(),
            Out=new[]{product},Yield=new[]{1}});
    }
    static SupplyChain Shop(Planner data,int[] orders,int[] buy,Dictionary<int,int> pins){
        var stock=new Stock{IntegratedMall=true,RecipeIds=pins,Unlocked=id=>true,Name=id=>id.ToString()};
        return new SupplyChain(data,stock,k=>0,orders.ToDictionary(id=>id,id=>1),1,
            new HashSet<int>(buy),new PlantBalance(),false,true);
    }
    static ShopRouteLevels Read(SupplyChain shop,Dictionary<int,int> pins){
        return new ShopRouteLevels(shop,pins,(id,f)=>true);
    }
    public static void Run(){
        var data=new Planner();
        Add(data,1,ShelfA,Part);
        Add(data,2,ShelfB,Coil,Part);
        Add(data,3,Part,Plate);
        Add(data,4,Plate,GameIds.IronOre);
        Add(data,5,Coil,GameIds.CopperOre);
        Add(data,6,Part,Coil,GameIds.SiliconOre);
        Add(data,7,GameIds.SiliconOre,GameIds.Stone);
        var pins=new Dictionary<int,int>();
        var pair=new[]{ShelfA,ShelfB};
        var made=Shop(data,pair,new int[0],pins);
        var shop=Shop(data,pair,new[]{Part},pins);
        var inside=Read(made,pins);
        var outside=Read(shop,pins);
        Check(!shop.Nodes.ContainsKey(Plate)&&outside.Level(Plate)==2,"import did not hide plate");
        Check(outside.Level(GameIds.IronOre)==1&&outside.Level(Part)==3,"import lost recipe depth");
        Check(pair.All(id=>inside.Level(id)==4&&outside.Level(id)==4),"consumer changed level");
        Check(outside.Eligible().SequenceEqual(new[]{Part,Plate,Coil}),"missing or repeated preset member");
        Check(inside.Eligible().SequenceEqual(outside.Eligible()),"purchasing changed preset scope");
        Check(!outside.Editable(ShelfA)&&!outside.Editable(ShelfB)&&!outside.Editable(GameIds.IronOre),
            "shelf or raw material became editable");
        var withOwnOrder=Read(Shop(data,new[]{ShelfA,Plate},new[]{Part},pins),pins);
        Check(withOwnOrder.Eligible().SequenceEqual(new[]{Part}),"hidden dependency is also an order");
        Console.WriteLine("PASS levels across imports, shared branches, hidden ingredients and multiple shelves");

        pins[Part]=6;
        Check(Read(shop,pins).Level(GameIds.SiliconOre)==1,"unpinned collection must stay at level one");
        pins[GameIds.SiliconOre]=7;
        var selected=Read(shop,pins);
        Check(selected.Level(GameIds.SiliconOre)==2&&!selected.Editable(GameIds.SiliconOre),"pinned raw source");
        Check(selected.Eligible().SequenceEqual(new[]{Part,Coil}),"shop pin did not replace hidden branch");
        Check(Read(made,pins).Editable(Plate),"live recipe must win over pending pin");
        Check(pins.Count==2&&data.Choices.Count==0&&shop.Nodes[Part].Recipe==null&&!shop.Nodes.ContainsKey(Plate),
            "read changed planning inputs");
        Console.WriteLine("PASS recipe pins, direct collection, live recipe priority and read-only projection");

        pins.Clear();
        var blocked=new ShopRouteLevels(shop,pins,(id,f)=>id!=Part);
        Check(blocked.Level(Part)==3&&blocked.Level(ShelfA)==4,"locked ingredient lost its level");
        Check(blocked.Eligible().SequenceEqual(new[]{Coil}),"unavailable branch entered the preset");
        data.Known=id=>id!=3&&id!=6;
        Check(!Read(shop,pins).Editable(Part),"locked research was ignored");
        data.Known=null;
        var reused=shop.Nodes[Part];
        reused.Reused=reused.Input;
        Check(!Read(shop,pins).Editable(Part),"byproduct with zero net imports was editable");
        Console.WriteLine("PASS unsupported recipes, research locks and byproduct reuse");

        var loop=new Planner();
        Add(loop,1,ShelfA,Part,Coil);
        Add(loop,2,Part,Plate);
        Add(loop,3,Plate,Part);
        Add(loop,4,Coil,GameIds.CopperOre);
        var cycle=Read(Shop(loop,new[]{ShelfA},new[]{Part},pins),pins);
        Check(cycle.Level(Part)>1&&cycle.Eligible().SequenceEqual(new[]{Coil}),"cycle blocked unrelated edits");
        Console.WriteLine("PASS cyclic hidden recipe guarded, independent branch still editable");
    }
}
