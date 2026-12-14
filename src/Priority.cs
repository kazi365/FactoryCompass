using System;
using System.Linq;
using System.Collections.Generic;
namespace FactoryCompass {
    internal sealed partial class Layout {
        // Early two-item shop. Feed ore on the two outer edges and plates
        // along the middle. Adjacent workshops pass intermediates directly.
        internal void StarterRow(List<Request> orders,StripInfo info){
            var belt=orders.First(o=>o.Product==GameIds.BeltI);
            var sorter=orders.First(o=>o.Product==GameIds.SorterI);
            info.Orders=new List<Request>{belt,sorter};info.Feeds=new[]{IronOre,CopperOre};
            var one=Machine(s.Prep[1],0,6);var two=Machine(s.Prep[1],3,6);
            var gear=Machine(s.Prep[5],6,6);var a=Machine(belt,10,6);
            var cu=Machine(s.Prep[3],0,2);var board=Machine(s.Prep[50],4,2);var b=Machine(sorter,9,2);
            Arm(new End(cu,1,0),new End(board,3,0),Copper);
            Arm(new End(board,1,0),new End(b,3,0),Board);
            Arm(new End(gear,1,0),new End(a,3,0),Gear);
            var iron=new Track(Iron,4);
            iron.Supply(one,2);iron.Supply(two,2);iron.Load(gear,2);iron.Load(board,0);iron.Load(a,2,1);iron.Load(b,0,1);
            Wire(iron,0,10);
            var upper=new Track(IronOre,8);upper.Load(one,0,1);upper.Load(two,0);
            var lower=new Track(CopperOre,0);lower.Load(cu,2,-1);
            Intake(upper,0,false);Intake(lower,0,false);
            Output(a,belt,1,4);Output(b,sorter,1,4);
        }
        // Reserve one iron run for the two gear wheels, another for the boards
        // and final assembly, and a short independent run for the belt workshop.
        // All three start on the same two ore inputs. No game tick overrides.
        internal void PriorityRow(List<Request> orders, StripInfo info) {
            var maker=orders.Single(o=>o.Product==GameIds.AssemblerI);
            var sorter=orders.Single(o=>o.Product==GameIds.SorterI);
            var belt=orders.Single(o=>o.Product==GameIds.BeltI);
            info.Orders=new List<Request>{maker,sorter,belt};
            info.Feeds=new[]{CopperOre,IronOre};
            var ore=new Track(IronOre,8);var copper=new Track(CopperOre,9);
            var gears=new Track(Gear,-2);var boards=new Track(Board,3);
            var first=new Track(Iron,4);var main=new Track(Iron,4);var right=new Track(Iron,4);
            var a=Machine(maker,8,0);var b=Machine(sorter,12,0);var c=Machine(belt,16,0);
            Output(a,maker,2,4);Output(b,sorter,2,4);Output(c,belt,2,4);
            var wheel1=Machine(s.Prep[5],0,0);var wheel2=Machine(s.Prep[5],4,0);
            var wheel3=Machine(s.Prep[5],20,0);
            var f1=Machine(s.Prep[1],-1,6);var f2=Machine(s.Prep[1],2,6);
            var f3=Machine(s.Prep[1],6,6);var f4=Machine(s.Prep[1],9,6);
            var pcb=Machine(s.Prep[50],13,6);var cu=Machine(s.Prep[3],17,6);
            var f5=Machine(s.Prep[1],20,6);
            first.Supply(f1,2);first.Supply(f2,2);first.Load(wheel1,0);first.Load(wheel1,0,1);first.Load(wheel2,0);first.Load(wheel2,0,-1);
            Wire(first,-1,4);
            main.Supply(f3,2);main.Supply(f4,2);main.Load(a,0);main.Load(b,0);main.Load(pcb,2,1);
            Wire(main,6,14);
            right.Supply(f5,2,-1);right.Load(wheel3,0);right.Load(c,0);Wire(right,21,16);
            gears.Supply(wheel1,2);gears.Supply(wheel2,2);gears.Load(a,2,-1);Wire(gears,0,9);
            var side=new Track(Gear,-2);
            side.Supply(wheel3,2);side.Load(c,2,1);Wire(side,20,15);
            boards.Supply(pcb,2);boards.Supply(pcb,2,-1);boards.Load(b,0,-1);boards.Load(a,0,-1);Wire(boards,14,7);
            Arm(new End(cu,3,0),new End(pcb,1,0),Copper);
            copper.Load(cu,0);
            if(!info.Delivery)ore.Load(f1,0);
            foreach(var unit in new[]{f2,f3,f4,f5})ore.Load(unit,0);
            Intake(ore,info.Delivery?-5:-3,info.Delivery,6);
            if(info.Delivery)Arm(new End(ore.From[0].Port.B,1,0),new End(f1,3,0),IronOre);
            Intake(copper,info.Delivery?-9:-3,info.Delivery,6);
        }
    }
}
