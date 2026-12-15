using System;
using System.Collections.Generic;

namespace FactoryCompass {
    // Numerical snapshots only. A resource (e.g. fire ice) can have both
    // finite deposits and orbital sources within a single system.
    internal sealed class ResourceAmount {
        internal readonly int Item;
        internal long Ore, UncoveredOre;
        internal int Nodes, Covered, Miners, Advanced, Wells, Pumps, Collectors, Oceans, GasGiants;
        internal double Rate, Potential, OilFlow, GasFlow;
        internal bool Oil, Infinite;
        internal int FreeNodes { get { return Nodes-Covered; } }
        internal ResourceAmount(int item){Item=item;}
        internal double Balance(double need){return Rate-Math.Max(0,need);}

        internal void Add(ResourceAmount other){
            Ore+=other.Ore;UncoveredOre+=other.UncoveredOre;
            Nodes+=other.Nodes;Covered+=other.Covered;
            Miners+=other.Miners;Advanced+=other.Advanced;Wells+=other.Wells;
            Pumps+=other.Pumps;Collectors+=other.Collectors;
            Oceans+=other.Oceans;GasGiants+=other.GasGiants;
            Rate+=other.Rate;Potential+=other.Potential;
            OilFlow+=other.OilFlow;GasFlow+=other.GasFlow;
            Infinite|=other.Infinite;Oil|=other.Oil;
        }
    }

    internal sealed class ResourceSurvey {
        internal readonly int Planet;
        internal readonly string Name;
        internal readonly SortedDictionary<int,ResourceAmount> Items=new SortedDictionary<int,ResourceAmount>();
        internal ResourceSurvey(int planet,string name){Planet=planet;Name=name;}
        internal ResourceAmount Get(int id){
            ResourceAmount amount;
            if(!Items.TryGetValue(id,out amount))Items.Add(id,amount=new ResourceAmount(id));
            return amount;
        }
        internal void Add(ResourceSurvey planet){
            foreach(var item in planet.Items.Values)Get(item.Item).Add(item);
        }

        // FactorySystem.NewMinerComponent initializes speed to 10000. The
        // actual miner period comes from its prototype or installed component.
        internal static double PerMinute(int period,double speed,double tech){
            return period>0&&speed>0&&tech>0?3600.0*speed*tech/period:0;
        }
        internal static double OrbitalFactor(double heat,double workCost,double tech){
            // PlanetTransport.GameTick applies mining speed before paying for
            // the collector's own fuel. collectionPerTick already includes net yield.
            return heat>workCost?Math.Max(0,(heat*tech-workCost)/(heat-workCost)):1;
        }
        internal void Deposit(int item,long reserve,int nodes,bool covered,bool oil,bool infinite,
                              double oilMultiplier,double basicRate){
            if(item<=0||reserve<=0||nodes<=0)return;
            var a=Get(item);
            a.Nodes+=nodes;a.Oil|=oil;
            // Oil "amount" is a flow coefficient, not a barrel count.
            double intensity=oil?reserve*oilMultiplier:nodes;
            if(oil)a.OilFlow+=intensity*60;
            else {a.Ore+=reserve;a.Infinite|=infinite;}
            if(covered){a.Covered+=nodes;return;}
            if(!oil)a.UncoveredOre+=reserve;
            // Expansion scenario: one ordinary miner coverage per free point,
            // or one oil extractor per free seep, at full power.
            a.Potential+=intensity*basicRate;
        }
    }
}
