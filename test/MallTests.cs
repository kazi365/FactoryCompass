using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;
public static class MallTests {
    static int n;
    static void Check(bool yes,string msg) { if(!yes) throw new Exception(msg);n++; }
    static Stock TestStock() {
        return new Stock { Model=i=>i==2107?371:i==2201?44:i==2101?51:i==2303?65:i==2001?35:i==2011?41:62, Version="0.10.35.29659",
          Name=i=>i.ToString(), Unlocked=i=>true, Bag=i=>2000, InGame=false,CanDeliver=true };
    }
    public static string Run() {
        n=0;
        var s=TestStock();
        var requests=new List<Request>{
            new Request(2001,84,0,new[]{1101,1201},new[]{2,1}),
            new Request(2011,85,0,new[]{1101,1301},new[]{1,1}),
            new Request(6003,27,2,new[]{1112,1118},new[]{1,1}),
            new Request(1101,1,1,new[]{1001},new[]{1})};
        for(int i=1;i<=6;i++) requests.Add(new Request(2303,10+i,0,Enumerable.Range(1001,i).ToArray(),Enumerable.Repeat(1,i).ToArray()));
        int pages=0;
        foreach(int mode in new[]{1,2}) foreach(int limit in new[]{60,150,900}) foreach(int tier in new[]{1,2,3,4}) {
            s.Mode=mode;s.Limit=limit;s.Tier=tier;
            var d=Draft.Solve(requests,s); int seen=0;
            foreach(var data in d.Pages) {
                pages++;
                Check(data.buildings.Length<=limit,"over limit");
                string raw=data.ToBase64String();
                var parsed=new BlueprintData();
                Check(parsed.FromBase64String(raw)==BlueprintDataIOError.OK && parsed.isValid && parsed.buildings.Length==data.buildings.Length,"bad blueprint serialization");
                foreach(var x in parsed.buildings) {
                    var y=data.buildings[x.index];
                    Check(x.itemId==y.itemId && x.modelIndex==y.modelIndex && x.recipeId==y.recipeId && x.parameters.SequenceEqual(y.parameters),"mismatch");
                    if(x.itemId==2107) Check(x.inputObj!=null && x.inputObj.itemId==2101 && x.inputObj.parameters[10]==x.filterId,"floating distributor");
                    if(x.itemId>=2011 && x.itemId<=2014) Check(y.inputObj.index==x.inputObj.index && y.outputObj.index==x.outputObj.index && y.inputFromSlot==x.inputFromSlot && y.outputToSlot==x.outputToSlot,"sorter");
                    if(x.recipeId!=0) seen++;
                }
            }
            Check(seen==requests.Count && d.Bill.Values.Sum()==d.Pages.Sum(x=>x.buildings.Length+x.buildings.Count(v=>v.itemId==2107&&v.parameters[1]==2)*s.Startup(false)),"lost requests");
        }
        s=TestStock();s.InGame=true; s.Limit=60; s.Unlocked=i=>i!=2318 && i!=2305;
        s.Bag=i=>i==2304?1:i==2107?0:200;
        var pair=requests.Take(2).ToList();
        var mixed=Draft.Solve(pair,s);
        Check(mixed.Short==0 && !mixed.Delivery.Any(v=>v) && mixed.Bill[2303]==1 && mixed.Bill[2304]==1,"bag priorities");
        s.Bag=i=>200;
        var depot=Draft.Solve(pair,s);
        Check(depot.Short==0 && depot.Delivery.All(z=>z) && depot.Bill[2107]==6,"drone preference");
        s.CanDeliver=false;
        Check(!Draft.Solve(pair,s).Bill.ContainsKey(2107),"locked drone tech");
        s.Tier=3;bool refused=false;
        try {Draft.Solve(pair,s);} catch(InvalidOperationException){refused=true;}
        Check(refused,"locked machine");
        return pages+" plans roundtripped, "+n+" checks passed.";
    }
}

