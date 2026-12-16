using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // Keep user-entered mine estimates separate from the cached result.
        internal string SteelSupplyHint(SupplyChain plan,Stock stock,double orePerMinute){
            Need steel,ore;
            if(plan==null||stock==null||!Single||SpecialLine||IntegratedMall||
                !plan.Nodes.TryGetValue(GameIds.Steel,out steel)||!steel.IsFinal||
                !plan.Nodes.TryGetValue(GameIds.IronOre,out ore)||ore.Recipe!=null||ore.Import<=0)
                return "请先生成铁矿进料的单页钢材线";
            if(orePerMinute<0||double.IsNaN(orePerMinute)||double.IsInfinity(orePerMinute))
                return "请输入实际到带的铁矿量";
            var flow=ForecastSupply(plan,stock,new Dictionary<int,double>{{GameIds.IronOre,orePerMinute}});
            double actual=PlantBalance.At(flow.Rate,GameIds.Steel);
            string text="钢材预计 "+actual.ToString("0.##")+"/分，目标 "+steel.Final.ToString("0.##");
            if(flow.Fulfilment>=FlowResult.Target)return text+"\n已达标，末端可间歇待料";
            int waiting=flow.Starved.Count(t=>t.Value==GameIds.IronOre);
            return text+"\n"+(waiting>0?waiting+" 座铁炉待料":"产量不足")+
                (ore.Import>orePerMinute?"\n还缺铁矿 "+(ore.Import-orePerMinute).ToString("0.##")+"/分":"\n检查带速与分拣跨距");
        }
    }

    internal sealed partial class Layout {
        // The two vanilla recipes have matching cycles in equal-tier smelters.
        // Direct pairs cannot share spare capacity, so size each connection
        // for a whole smelter, not the mean utilization of the planned row.
        bool CanPairSteel(SupplyChain plan){
            Need ore,iron,steel;
            if(s.IntegratedMall||s.Spray!=0||s.Dock!=0||s.Outlet!=0||s.RowPolicy==1||
                s.Cluster||s.Routing>1||s.KeepLanes||s.KeepOrder||s.PreferHistory||
                s.Variant>1||s.AirBridge||plan.Steps.Count()!=2||
                !plan.Nodes.TryGetValue(GameIds.Steel,out steel)||!steel.IsFinal||
                !plan.Nodes.TryGetValue(GameIds.IronIngot,out iron)||iron.IsFinal||
                !plan.Nodes.TryGetValue(GameIds.IronOre,out ore)||ore.Recipe!=null||
                !SteelRecipe(iron,GameIds.IronOre,1)||!SteelRecipe(steel,GameIds.IronIngot,3)||
                iron.Machines.Count!=steel.Machines.Count||iron.Machines.Count<1)return false;
            int id=iron.Machines[0].FixedMachine;
            if(id!=GameIds.ArcSmelter||iron.Machines.Concat(steel.Machines).Any(q=>q.FixedMachine!=id))return false;
            if(Math.Abs(iron.Capacity-3*steel.Capacity)>1e-6||Math.Abs(ore.Import-3*steel.Rate)>1e-6)return false;
            int n=iron.Machines.Count;
            if(n>2*(int)Math.Floor(bandwidth*n/iron.Capacity+1e-7))return false;
            if(StaggerSteel&&(n<4||!s.Unlocked(GameIds.TeslaTower)||s.Grid==3))return false;
            int width=Math.Max(3,SteelColumns(n,iron.Capacity>bandwidth+1e-7).Last()+(StaggerSteel?2:1));
            return s.RowSpan==0||width<=s.RowSpan;
        }
        static bool SteelRecipe(Need n,int input,int count){
            var f=n.Recipe;
            return n.Kind==1&&f!=null&&f.In.Length==1&&f.In[0]==input&&f.Qty[0]==count&&
                f.Out.Length==1&&f.Out[0]==n.Id&&f.Yield[0]==1;
        }
        // Try both an aligned row and one shifted by a cell. The latter
        // uses facing side sockets (6 -> 0) rather than forcing a sorter
        // between centres that are too close. End towers cover up to five
        // pairs; on a longer row leave a service gap every four pairs.
        bool StaggerSteel {get{return s.Variant==1;}}
        int[] SteelColumns(int count,bool dual){
            var columns=new int[count];
            int groups=count<=5?1:(count+3)/4;
            int mid=(count+1)/2;
            for(int i=1;i<count;i++){
                // A bend between the two ore feeds leaves room for a pole.
                // Distribute the other poles from the two ends inwards.
                bool gap=dual&&count<=12?
                    (i<=mid-3&&i%4==3 || i>mid&&(count-i)%4==3):
                    i*groups/count!=(i-1)*groups/count;
                columns[i]=columns[i-1]+3+(StaggerSteel&&gap?1:0);
            }
            return columns;
        }
        Draft SteelPairs(SupplyChain plan){
            var iron=plan.Nodes[GameIds.IronIngot];
            var steel=plan.Nodes[GameIds.Steel];
            int count=iron.Machines.Count;
            int lanes=iron.Capacity>bandwidth+1e-7?2:1;
            var columns=SteelColumns(count,lanes>1);
            int shift=StaggerSteel?1:0,row=shift-4;
            int start=count==1?-1:1,exit=count==1?1:columns.Last()+shift-1;
            double full=iron.Capacity/count;
            int first=(count+lanes-1)/lanes;
            var feeds=new List<Circuit>();
            var ore=new List<Dictionary<int,BlueprintBuilding>>();
            for(int j=0;j<lanes;j++){
                int pairs=j==0?first:count-first;
                // Feed whole pairs first. Round only the last partial lane's
                // display marker, never the total or the simulation input.
                double demand=lanes==1?iron.Rate:j==0?first*full:iron.Rate-first*full;
                // Stop at the last occupied side port. Bring lane two
                // alongside the furnaces once the first lane has ended.
                int tail=count==1?0:columns[j==0?pairs-1:count-1]-1;
                int bend=j==0?-1:columns[first];
                ore.Add(PairBelt(2+j,start,tail,GameIds.IronOre,demand,bend));
                feeds.Add(new Circuit{Id=GameIds.IronOre,Rate=demand});
            }
            var output=PairBelt(row-2,count==1?0:1+shift,exit,0,0,-1);
            for(int i=0;i<count;i++){
                int x=columns[i];
                var a=Machine(iron.Machines[i],x,0);
                var b=Machine(steel.Machines[i],x+shift,row);
                int lane=i<first?0:1;
                double pick=0,deliver=0;
                foreach(int dx in new[]{0,i==count-1?-1:1,i==count-1?1:-1}){
                    if(pick+1e-7<full&&ore[lane].ContainsKey(x+dx)){
                        var port=new End(a,0,dx);
                        Arm(new End(ore[lane][x+dx],port.X),port,GameIds.IronOre);
                        pick+=ArmTransport.Rate(s,parts.Last());
                    }
                    if(deliver+1e-7<full){
                        if(StaggerSteel)Arm(new End(a,2,-1),new End(b,0,-1),GameIds.IronIngot);
                        else Arm(new End(a,2,-dx),new End(b,0,dx),GameIds.IronIngot);
                        deliver+=ArmTransport.Rate(s,parts.Last());
                        one.Linked++;
                    }
                }
                if(Math.Min(pick,deliver)+1e-7<full)throw new InvalidOperationException("钢材线进矿或铁块直连的分拣运力不足");
                int offset=count==1?0:i==0?1:i==count-1?-1:0;
                var portOut=new End(b,2,-offset);
                Arm(portOut,new End(output[x+shift+offset],portOut.X),GameIds.Steel);
                if(ArmTransport.Rate(s,parts.Last())+1e-7<steel.Capacity/count)
                    throw new InvalidOperationException("钢材出料分拣运力不足");
            }
            one.RawOutlets=1;one.Routing=s.Routing;
            SendOut(output[exit],steel.Id,steel.Rate);
            StretchLines();
            shortShop=true;
            GridPower(compactEnds:true);
            var draft=FinishLine(steel.Machines,steel,feeds);
            string split=lanes>1?"（"+String.Join(" + ",feeds.Select(c=>c.Rate.ToString("0.##")).ToArray())+"）":"";
            draft.Pages[0].desc+=" 铁矿达标需 "+iron.Rate.ToString("0.##")+"/分"+split+"，"+
                count+" 组满转需 "+iron.Capacity.ToString("0.##")+"/分。";
            return draft;
        }
        Dictionary<int,BlueprintBuilding> PairBelt(int y,int start,int end,int item,double demand,int bend){
            var cells=new Dictionary<int,BlueprintBuilding>();
            BlueprintBuilding last=null;
            for(int x=start;x<=end;x++){
                last=FeedCell(last,x,y);
                if(x==start&&item!=0)last.parameters=new[]{item,(int)Math.Ceiling(demand-1e-7)};
                if(bend>=0&&x==bend){y--;last=FeedCell(last,x,y);}
                cells.Add(x,last);
            }
            return cells;
        }
    }
}
