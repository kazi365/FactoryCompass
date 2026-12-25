using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FactoryCompass;

// Orders that a save with first-tier or second-tier equipment turned into long,
// mostly empty strips. The compact sheet was found every time and thrown away,
// for a few percent more power or for the phase of a supply burst.
public static partial class ChainTests {
    // The buildings of a save that researches with yellow matrices, from the
    // game's technology table (Techs, 0.10.35.0).
    static readonly HashSet<int> YellowBuildings=new HashSet<int>{
        2001,2002,2003,2011,2012,2013,2014,2020,2030,2040,2101,2102,2103,2104,2105,2106,2107,
        2201,2202,2203,2204,2205,2206,2207,2208,2209,2210,2212,2213,2301,2302,2303,2304,2306,
        2307,2308,2309,2310,2311,2313,2314,2901};
    // What such a save lacks when it owns one or two tiers of belts, sorters
    // and assemblers. Three means everything it has researched.
    static readonly int[][] HigherTiers={new[]{2002,2003,2012,2013,2014,2304},new[]{2003,2013,2014},new int[0]};

    static Stock YellowStock(Stock basic,int tiers){
        var s=basic.Fresh();
        var missing=HigherTiers[tiers-1];
        s.InGame=true;s.Limit=3600;s.LabDepth=7;s.PreferShopTech=true;s.Bag=id=>0;
        s.Unlocked=id=>!missing.Contains(id)&&(YellowBuildings.Contains(id)||id<2000&&id!=1503||
            id>=5001&&id<=5003||id>=6001&&id<=6004);
        return s;
    }

    static ChainSheets EarlySheet(Planner p,Stock s,int id,double rate,out SupplyChain chain,out Stock gear){
        var task=new AutoPlan{Recipes=p,Product=id,PerMinute=rate,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(new[]{1120,1121,1208})};
        AutoPlan.Result result=null;AutoPlan model=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete){result=r;model=m;}});
        A(result!=null&&result.Pick!=null&&result.Pick.Single&&AutoPlan.Verified(result.Pick),
            "one sheet for "+id+" at "+rate+": "+(result==null?"no result":result.Problem));
        chain=model.Chain;gear=result.Equipment;
        return result.Pick;
    }

    // The lowest share of its fair output that a sheet keeps over three hours
    // while one of its materials arrives at 60 %.
    static double ShortShare(ChainSheets q,SupplyChain chain,Stock gear,int id,double rate,List<string> bad){
        double least=1;
        foreach(var feed in q.NetInlets.Where(f=>f.Value>1e-8).OrderBy(f=>f.Key).ToArray()){
            var supply=new Dictionary<int,double>(q.NetInlets);
            supply[feed.Key]*=.6;
            var run=q.ForecastSupply(chain,gear,supply,null,LongRun,false,LongRun/2);
            double share=run.Rate[id]/(rate*.6);
            // A by-product that has nowhere to go stops the line for good.
            if(run.SideBlocked>0)bad.Add(feed.Key+" short: a by-product blocks the line");
            if(run.Starved.Count==0)bad.Add(feed.Key+" short: nothing waits for it");
            least=Math.Min(least,share);
        }
        return least;
    }

    public static void EarlySheetChecks(string file){
        Stock basic;
        var p=Vanilla(file,out basic);
        var bad=new List<string>();
        // Product, items a minute, tiers of equipment, most cells a machine.
        // The first three are one player's order. 1126 is no strip: without
        // the supply rule it gets a sheet that stops for good on too little
        // crude oil.
        var orders=new double[,]{{2103,2.25,1,50},{2103,2.25,2,50},{2103,2.25,3,50},
            {1206,45,1,50},{2309,9,1,50},{2012,180,2,50},{1126,45,2,70}};
        for(int i=0;i<orders.GetLength(0);i++){
            int id=(int)orders[i,0],tiers=(int)orders[i,2];
            double rate=orders[i,1];
            SupplyChain chain;Stock gear;
            var q=EarlySheet(p,YellowStock(basic,tiers),id,rate,out chain,out gear);
            var page=q.Layouts.Pages.Single();
            int wide=page.dragBoxSize_x,high=page.dragBoxSize_y;
            int machines=page.buildings.Count(b=>b.recipeId>0);
            double room=(double)wide*high/machines;
            var faults=new List<string>();
            if(Math.Max(wide,high)>2*Math.Min(wide,high))faults.Add("a strip");
            if(room>orders[i,3])faults.Add("too empty");
            var full=q.ForecastSupply(chain,gear,q.NetInlets,null,LongRun,false,LongRun/2);
            if(!AutoPlan.Safe(full)||full.Rate[id]<rate*.999)faults.Add("makes "+SupplyNumber(full.Rate[id]));
            double share=ShortShare(q,chain,gear,id,rate,faults);
            if(share<.95)faults.Add("keeps too little of a short material");
            string text=id+" at "+SupplyNumber(rate)+"/min, tiers "+tiers+": "+wide+"x"+high+", "+machines+" machines, "+
                room.ToString("0.0",CultureInfo.InvariantCulture)+" cells each, "+
                q.Power.ToString("0.00",CultureInfo.InvariantCulture)+" MW, short share "+
                share.ToString("0.000",CultureInfo.InvariantCulture);
            Console.WriteLine("Early sheet "+text+(faults.Count>0?"  <- "+String.Join(", ",faults.ToArray()):""));
            if(faults.Count>0)bad.Add(text+": "+String.Join(", ",faults.ToArray()));
        }
        // Whoever puts power first keeps the sheet that needs the least of it,
        // however long. The others get the smaller one.
        foreach(bool saving in new[]{true,false}){
            var s=YellowStock(basic,1);
            if(saving)s.Weights=OptimizeWeights.Economy;
            SupplyChain chain;Stock gear;
            var q=EarlySheet(p,s,2303,22.5,out chain,out gear);
            Console.WriteLine("Early sheet 2303 "+(saving?"saving power":"balanced")+": "+q.Area+" cells, "+
                q.Power.ToString("0.000",CultureInfo.InvariantCulture)+" MW");
            // 4.68 MW and 644 cells before smaller sheets with a little more
            // power were let in, 5.04 MW and 368 cells since.
            if(saving?q.Power>4.75:q.Area>450)
                bad.Add("2303 "+(saving?"saving power uses "+SupplyNumber(q.Power)+" MW":"balanced takes "+q.Area+" cells"));
        }
        A(bad.Count==0,"early sheets: "+String.Join("; ",bad.ToArray()));
    }
}
