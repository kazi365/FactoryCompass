using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // A line with its rate per minute, or the buildings of one shop.
    internal sealed class StarterGoal {
        internal int Item,Rate;
        internal int[] Shelves=new int[0];
        // Technologies still missing before a sheet of it can be laid.
        internal int[] Needs=new int[0];
        internal bool Open {get{return Needs.Length==0;}}
    }
    // What to build first in each part of the game, cut to what a save has unlocked.
    internal sealed class StarterSet {
        // Every matrix at one a second keeps the research even. Planned with the
        // technology of its own phase, each fits on one sheet below the blueprint
        // limit that phase has: 150 parts, then 300, 900 and 3600.
        const int Matrix=60,Universe=1000,Rockets=60;
        // The full starter shop makes everything from ore and takes 192 parts.
        const int FullShopLimit=300;
        static readonly int[] FirstShop={GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI},
            FullShop={GameIds.BeltI,GameIds.SorterI,GameIds.SmallStorage,GameIds.TeslaTower,GameIds.WindTurbine,GameIds.AssemblerI,GameIds.ArcSmelter},
            TowerShop={GameIds.BeltIII,GameIds.SorterIII,GameIds.AssemblerII,GameIds.PLS,GameIds.ILS};
        internal readonly string Name;
        // The part of the game the save is in.
        internal bool Now;
        internal readonly List<StarterGoal> Goals=new List<StarterGoal>();
        StarterSet(string name){Name=name;}
        internal bool Open {get{return Goals.Any(g=>g.Open);}}
        // For a phase that cannot start yet: what its nearest goal waits for.
        internal int[] Needs {get{return Goals.OrderBy(g=>g.Needs.Length).First().Needs;}}
        // Leave out what is still locked. A set that is locked as a whole can be
        // tried out, except for its shop, which needs the recipes.
        internal IEnumerable<StarterGoal> Taken {get{return Goals.Where(g=>Open?g.Open:g.Item>0);}}

        StarterSet Line(int item,int rate,Func<int,int[]> needs){
            Goals.Add(new StarterGoal{Item=item,Rate=rate,Needs=needs(item)});
            return this;
        }
        StarterSet Shop(int[] buildings,Func<int,int[]> needs){
            var ready=buildings.Where(id=>needs(id).Length==0).ToArray();
            Goals.Add(new StarterGoal{Shelves=ready.Length>0?ready:buildings,Needs=buildings.Select(needs).OrderBy(n=>n.Length).First()});
            return this;
        }
        // The stage is that of World.Stage: 1 to 3 before yellow, 4 and 5 up to
        // purple. `needs`: the technologies missing for an item, see StarterNeeds.
        internal static List<StarterSet> For(int stage,int limit,Func<int,int[]> needs){
            var early=new StarterSet("开局").Line(GameIds.BlueMatrix,Matrix,needs).Line(GameIds.RedMatrix,Matrix,needs)
                .Shop(limit<FullShopLimit?FirstShop:FullShop,needs);
            var middle=new StarterSet("中期").Line(GameIds.YellowMatrix,Matrix,needs).Line(GameIds.PurpleMatrix,Matrix,needs)
                .Shop(TowerShop,needs);
            var late=new StarterSet("后期");
            // Green is a step on the way. A white line makes its own.
            if(needs(GameIds.GreenMatrix).Length==0&&needs(GameIds.WhiteMatrix).Length>0)late.Line(GameIds.GreenMatrix,Matrix,needs);
            late.Line(GameIds.WhiteMatrix,Universe,needs).Line(GameIds.SmallRocket,Rockets,needs);
            (stage<=3?early:stage<=5?middle:late).Now=true;
            return new List<StarterSet>{early,middle,late};
        }
    }
}
