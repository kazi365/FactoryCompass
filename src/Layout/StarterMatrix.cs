using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // This pack uses the vanilla blue-matrix graph only. Never change the
        // player's copper boundary, equipment, stacking cap or requested rate.
        internal static bool CanPackBlue(SupplyChain plan,Stock stock){
            if(stock.Spray!=0||stock.Dock!=0||stock.IntegratedMall||stock.Outlet!=0||
                stock.Routing>1||stock.RowPolicy==1||stock.RowPolicy==2||stock.AirBridge)return false;
            Need labs;
            if(!plan.Nodes.TryGetValue(GameIds.BlueMatrix,out labs)||!labs.IsFinal||labs.Machines.Count==0)return false;
            int lab=labs.Machines[0].FixedMachine;
            if(!Stock.Pools[2].Contains(lab)||labs.Machines.Any(m=>m.FixedMachine!=lab))return false;
            // Bound the two smelting banks and require the exact vanilla
            // intermediate products. The stations use the same LDB footprint
            // across assembler and smelter tiers.
            Need copper;
            if(!plan.Nodes.TryGetValue(Copper,out copper)||!plan.Nodes.ContainsKey(IronOre)||
                !BlueStage(plan,GameIds.BlueMatrix,9,Coil,Board)||!BlueStage(plan,Coil,6,Magnet,Copper)||
                !BlueStage(plan,Board,50,Iron,Copper)||!BlueStage(plan,Iron,1,IronOre)||
                !BlueStage(plan,Magnet,2,IronOre))return false;
            if(copper.Recipe!=null&&(!plan.Nodes.ContainsKey(CopperOre)||!BlueStage(plan,Copper,3,CopperOre)))return false;
            if(plan.Steps.Count()!=(copper.Recipe==null?5:6))return false;
            if(plan.Nodes[Board].Machines.Count!=1||plan.Nodes[Coil].Machines.Count!=1||
                plan.Nodes[Iron].Machines.Count>2||copper.Machines.Count>2||
                plan.Nodes[Magnet].Machines.Count>(labs.Rate<=60?2:3))return false;
            if(labs.Rate<=90&&lab==GameIds.MatrixLab)return true;

            // A single column also fits between two full smelting banks with
            // faster sorters. Leave smaller banks to the planar layout.
            if(labs.Rate<=60||copper.Machines.Count!=2||plan.Nodes[Iron].Machines.Count!=2)return false;
            var gear=stock.Fresh();
            int arm=gear.Take(Stock.Arms);
            double belt=ArmTransport.Belt(gear.Take(Stock.Belts));
            // One board output, two longer coil outputs, one iron ore lane.
            return plan.Nodes[IronOre].Import<=belt+1e-7&&
                labs.Rate<=ArmTransport.Rate(stock,arm,1,true)+1e-7&&
                labs.Rate<=2*ArmTransport.Rate(stock,arm,2,true)+1e-7&&
                labs.Machines.Count<=BlueDepth(plan,stock,labs);
        }

        static int BlueDepth(SupplyChain plan,Stock stock,Need labs){
            var machine=plan.Data.Machines[labs.Recipe.Type].Single(m=>m.Id==labs.Machines[0].FixedMachine);
            return ArmTransport.LabHeight(stock,labs,machine);
        }

        static bool BlueStage(SupplyChain plan,int product,int recipe,params int[] inputs){
            Need stage;
            if(!plan.Nodes.TryGetValue(product,out stage)||stage.Recipe==null||stage.Machines.Count==0)return false;
            var f=stage.Recipe;
            return f.Id==recipe&&f.In.SequenceEqual(inputs)&&f.Out.Length==1&&f.Out[0]==product;
        }

        // Each connection has its own belt cell. X is the grid column of the
        // tap, whereas the sorter pivot follows the original fractional slot.
        Dictionary<int,BlueprintBuilding> BlueRun(int y,int first,int last,int item=0,double rate=0){
            var cells=new Dictionary<int,BlueprintBuilding>();
            BlueprintBuilding link=null;
            int dir=first<=last?1:-1;
            for(int x=first;;x+=dir){
                link=FeedCell(link,x,y);
                cells.Add(x,link);
                if(x==first&&item!=0)link.parameters=new[]{item,(int)Math.Ceiling(rate-1e-7)};
                if(x==last)return cells;
            }
        }
        void BlueTap(Dictionary<int,BlueprintBuilding> cells,BlueprintBuilding b,int side,int shift,int item,bool output=false){
            var port=new End(b,side,shift);
            var belt=new End(cells[(int)Math.Round(port.X)],port.X);
            if(output)Arm(port,belt,item);
            else Arm(belt,port,item);
        }
        // For up to 60/min, two magnetic smelters can load the same coil
        // assembler directly. Above that a short shared lane serves each row.
        void BlueSmelting(Need n,BlueprintBuilding workshop,int start,
            Dictionary<int,BlueprintBuilding> ore,bool direct){
            var furnaces=n.Machines;
            var lane=direct?null:BlueRun(-2,start,(int)workshop.localOffset_x+1);
            for(int i=0;i<furnaces.Count;i++){
                int x=direct?(int)workshop.localOffset_x+(furnaces.Count==1?0:i==0?-2:2):start+3*i;
                var smelt=Machine(furnaces[i],x,0);
                BlueTap(ore,smelt,0,0,IronOre);
                if(direct){
                    int shift=Math.Sign(x-workshop.localOffset_x);
                    Arm(new End(smelt,2,shift),new End(workshop,0,shift),n.Id);
                    // Two cells of travel leave a yellow sorter at exactly
                    // 45/min. Reserve a second port before the first saturates.
                    if(n.Id==Iron&&n.Rate>=.9*ArmTransport.Rate(s,parts[parts.Count-1])){
                        Arm(new End(smelt,2,-1),new End(workshop,0,1),n.Id);
                        one.Linked++;
                    }
                    one.Linked++;
                }else BlueTap(lane,smelt,2,0,n.Id,true);
            }
            if(!direct){
                BlueTap(lane,workshop,0,-1,n.Id);
                BlueTap(lane,workshop,0,1,n.Id);
            }
        }

        // Only retry an over-budget belt line. Two direct banks each need
        // their own ore inlets and output, but share one footprint and grid.
        internal static bool TryBluePair(SupplyChain plan,Stock stock,AutoPlan.Result result,Func<bool> stop){
            Need board,coil;
            if(!ChainSheets.MayRepeat(stock)||stock.Inlets!=null||stock.Routing!=0||
                stock.RowPolicy!=0||stock.Spray!=0||stock.Outlet!=0||stock.AirBridge||
                !plan.Nodes.TryGetValue(Board,out board)||board.Machines.Count!=2||
                !plan.Nodes.TryGetValue(Coil,out coil)||coil.Machines.Count!=2||
                plan.Nodes[GameIds.BlueMatrix].Rate/2>60||
                plan.Steps.Any(n=>n.Machines.Any(m=>m.FixedMachine!=n.Machines[0].FixedMachine)))return false;
            try{
                if(stop())throw new OperationCanceledException();
                result.Tested++;
                var page=ChainSheets.AssembleOne(plan,stock.Fresh(),true);
                if(page.TransportBound<.999999||!ChainSheets.FitsPage(page.Layouts.Pages[0],stock))return false;
                result.Forecasts++;
                page.Trial=page.Forecast(plan,stock,stop);
                if(!AutoPlan.Verified(page))return false;
                result.Forecasts++;
                if(!page.PassSupply(plan,stock,page.NetInlets,stop,GameIds.BlueMatrix,plan.Nodes[GameIds.BlueMatrix].Rate))return false;
                page.Raw=RawValuation.Total(plan.Data,page.NetInlets);
                result.Pick=page;result.Equipment=stock.Fresh();result.Problem="";result.Complete=true;
                return true;
            }catch(InvalidOperationException){return false;}
             catch(System.IO.InvalidDataException){return false;}
        }

        internal Draft BlueLine(SupplyChain plan,ChainSheets set){
            one=set;
            var full=plan.Nodes[GameIds.BlueMatrix];
            var bank=plan;
            int copies=plan.Nodes[Board].Machines.Count;
            if(copies>1){
                var local=s.Fresh();
                local.Rates=new Dictionary<int,double>();
                local.RecipeIds=plan.Steps.ToDictionary(n=>n.Id,n=>n.Recipe.Id);
                local.MachineIds=plan.Steps.ToDictionary(n=>n.Id,n=>n.Machines[0].FixedMachine);
                var raw=new HashSet<int>(plan.Active.Where(n=>n.Recipe==null).Select(n=>n.Id));
                bank=new SupplyChain(plan.Data,local,k=>plan.Steps.First(n=>n.Recipe.Type==k).Kind,
                    new Dictionary<int,int>{{full.Id,1}},full.Rate/copies,raw,new PlantBalance(),false);
                if(!CanPackBlue(bank,local))throw new InvalidOperationException("每组无法用紧凑排布");
            }
            var feeds=new List<Circuit>();
            var jobs=new List<Request>();
            for(int i=0;i<copies;i++){
                int start=parts.Count;
                BlueBank(bank,feeds);
                jobs.AddRange(bank.Nodes[full.Id].Machines);
                if(i==0)continue;
                // Leave a free row between the output and the next ore belt.
                float dy=parts.Take(start).Min(b=>b.localOffset_y)-parts.Skip(start).Max(b=>b.localOffset_y)-2;
                foreach(var b in parts.Skip(start)){b.localOffset_y+=dy;b.localOffset_y2+=dy;}
            }
            StretchLines();
            shortShop=true;
            GridPower();
            return FinishLine(jobs,full,feeds);
        }

        void BlueBank(SupplyChain plan,List<Circuit> feeds){
            var lab=plan.Nodes[GameIds.BlueMatrix];
            var cu=plan.Nodes[Copper];
            bool direct=lab.Rate<=60;
            int depth=BlueDepth(plan,s,lab);
            int groups=(lab.Machines.Count+depth-1)/depth;
            int workY=direct?-4:-5;
            // The two production rows are aligned for direct hand-off at
            // low rates. A wider span leaves three smelter pitches for magnets.
            int left=direct?0:5,right=direct?6:15;
            int copperY=direct?workY-2:workY+2;
            int west=cu.Machines.Count==0?-2:-2-3*cu.Machines.Count;
            var iron=plan.Nodes[IronOre];
            var supply=cu.Recipe==null?cu:plan.Nodes[CopperOre];
            var ore=BlueRun(2,west,direct?(plan.Nodes[Magnet].Machines.Count==1?6:8):13,IronOre,iron.Import);
            var board=Machine(plan.Nodes[Board].Machines.Single(),left,workY);
            var coil=Machine(plan.Nodes[Coil].Machines.Single(),right,workY);
            BlueSmelting(plan.Nodes[Iron],board,0,ore,direct);
            BlueSmelting(plan.Nodes[Magnet],coil,7,ore,direct);

            int cuFirst=cu.Recipe==null?west:west+2;
            var plates=BlueRun(copperY,cuFirst,right+(direct?1:0),cu.Recipe==null?Copper:0,cu.Import);
            if(cu.Recipe!=null){
                var raw=BlueRun(copperY+4,west,-3,CopperOre,supply.Import);
                for(int i=0;i<cu.Machines.Count;i++){
                    var smelt=Machine(cu.Machines[i],cuFirst+i*3,copperY+2);
                    BlueTap(raw,smelt,0,0,CopperOre);
                    BlueTap(plates,smelt,2,0,Copper,true);
                }
            }
            BlueTap(plates,board,direct?2:0,direct?-1:0,Copper);
            BlueTap(plates,coil,direct?2:0,direct?-1:0,Copper);

            // A Mk.I arm can deliver 90/min over one grid cell, 45 over
            // two, 30 over three. Use two taps on the more distant lane.
            int farY=workY-(direct?3:2),nearY=farY-1;
            bool center=groups==1&&direct;
            int baseX=center?3:right+3;
            int last=baseX+6*(groups-1);
            int labY=nearY-3;
            var boards=BlueRun(farY,left-1,last);
            var coils=BlueRun(nearY,center?right:right-1,last+1);
            BlueTap(boards,board,2,0,Board,true);
            if(direct)BlueTap(boards,board,2,1,Board,true);
            BlueTap(coils,coil,2,0,Coil,true);
            BlueTap(coils,coil,2,1,Coil,true);
            int tail=Math.Max(last+2,right+1);
            var output=BlueRun(labY-3,baseX,tail);
            BlueprintBuilding below=null;
            for(int i=0;i<lab.Machines.Count;i++){
                int x=baseX+6*(i/depth);
                var unit=Machine(lab.Machines[i],x,labY);
                if(i%depth!=0)OnTop(unit,below,3);
                else{
                    BlueTap(boards,unit,0,-1,Board);
                    BlueTap(boards,unit,0,0,Board);
                    BlueTap(coils,unit,0,1,Coil);
                    BlueTap(output,unit,2,0,lab.Id,true);
                }
                below=unit;
            }
            one.RawOutlets++;
            SendOut(output[tail],lab.Id,lab.Rate);
            feeds.Add(new Circuit{Id=IronOre,Rate=iron.Import});
            feeds.Add(new Circuit{Id=supply.Id,Rate=supply.Import});
        }
    }
}
