using System;
using System.Collections.Generic;
using System.Linq;
using FactoryCompass;

// The technology a save can have by the matrices it researches with: 0 before
// blue, 1 with blue, up to 5 with green. From the game's technology table (Techs,
// 0.10.35.0). Machines that need drops of the Dark Fog are left out.
public static partial class ChainTests {
    static readonly int[][] TechBuildings={
        new[]{2001,2011,2101,2201,2203,2301,2302,2303,2901},
        new[]{2012,2020,2030,2106,2202,2204,2205,2306,2307,2308,2309,2313},
        new[]{2002,2003,2013,2102,2103,2107,2206,2207,2208,2213,2304,2311,2314},
        new[]{2014,2040,2104,2105,2209,2210,2212,2310},
        new[]{2305,2312,2315,2317},
        new[]{2211,2316}};
    // Blueprint limit and height of a lab stack.
    static readonly int[] TechParts={150,300,900,3600,1048576,1048576},TechLabs={3,3,7,13,13,15};
    static bool TechItem(int level,int id){
        for(int i=0;i<TechBuildings.Length;i++)if(TechBuildings[i].Contains(id))return i<=level;
        switch(id){
            case 1141:return level>=1;
            case 1142:case 5001:case 5003:return level>=2;
            case 1143:case 5002:return level>=3;
            case 1503:return level>=4;
        }
        // Each matrix is unlocked with the one before it.
        if(id>=6001&&id<=6006)return id<=6001+level;
        return id<2000;
    }
    static Stock TechStock(Stock basic,int level){
        var s=basic.Fresh();
        s.InGame=true;s.Limit=TechParts[level];s.LabDepth=TechLabs[level];
        s.PreferShopTech=level>=2;s.Bag=i=>0;s.Unlocked=i=>TechItem(level,i);
        return s;
    }
}
