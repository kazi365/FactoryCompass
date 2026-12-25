using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Match two single-input stages by throughput, never by product ID.
        // Each pair must independently cover its consumer at peak speed.
        bool CanPairStages(SupplyChain plan)
        {
            if(s.IntegratedMall||s.Spray!=0||s.Dock!=0||s.Outlet!=0||s.RowPolicy==1||
                s.Cluster||s.Routing>1||s.KeepLanes||s.KeepOrder||s.PreferHistory||
                s.Variant>1||s.AirBridge||plan.Steps.Count()!=2)return false;
            var stages=plan.Steps.ToArray();
            if(stages.Any(n=>n.Kind!=1 || n.Machines.Count<1 || n.Recipe.In.Length!=1 ||
                n.Recipe.Out.Length!=1 || n.Recipe.Out[0]!=n.Id || n.Machines.Any(m=>m.FixedMachine!=n.Machines[0].FixedMachine)))return false;
            if(stages.Count(n=>n.IsFinal)!=1)return false;
            var from=stages.First(n=>!n.IsFinal);
            var to=stages.First(n=>n.IsFinal);
            Need raw;
            if(from.Machines.Count!=to.Machines.Count || to.Recipe.In[0]!=from.Id ||
                !plan.Nodes.TryGetValue(from.Recipe.In[0],out raw) || raw.Recipe!=null ||
                Math.Abs(from.Capacity-to.Capacity*to.Recipe.Qty[0]/to.Recipe.Yield[0])>1e-6 ||
                Math.Abs(raw.Import-from.Rate*from.Recipe.Qty[0]/from.Recipe.Yield[0])>1e-6)return false;
            int count=from.Machines.Count;
            double load=from.Capacity*from.Recipe.Qty[0]/from.Recipe.Yield[0];
            if(count>2*(int)Math.Floor(bandwidth*count/load+1e-7) || to.Capacity>bandwidth+1e-7)return false;
            if(StaggerPairs&&(count<4||!s.Unlocked(GameIds.TeslaTower)||s.Grid==3||
                stages.Any(n=>n.Machines[0].FixedMachine!=GameIds.ArcSmelter)))return false;
            int width=Math.Max(3,PairColumns(count,load>bandwidth+1e-7).Last()+(StaggerPairs?2:1));
            return s.RowSpan==0||width<=s.RowSpan;
        }
        // Try both an aligned row and one shifted by a cell. The latter
        // uses facing side sockets (6 -> 0) rather than forcing a sorter
        // between centres that are too close. End towers cover up to five
        // pairs; on a longer row leave a service gap every four pairs.
        bool StaggerPairs {get{return s.Variant==1;}}
        int[] PairColumns(int count,bool dual){
            var columns=new int[count];
            int groups=count<=5?1:(count+3)/4;
            int mid=(count+1)/2;
            for(int i=1;i<count;i++){
                // A bend between the two ore feeds leaves room for a pole.
                // Distribute the other poles from the two ends inwards.
                bool gap=dual&&count<=12?
                    (i<=mid-3&&i%4==3 || i>mid&&(count-i)%4==3):
                    i*groups/count!=(i-1)*groups/count;
                columns[i]=columns[i-1]+3+(StaggerPairs&&gap?1:0);
            }
            return columns;
        }
        Draft MatchedPairs(SupplyChain plan){
            var upstream=plan.Steps.First(n=>!n.IsFinal);
            var downstream=plan.Steps.First(n=>n.IsFinal);
            var material=plan.Nodes[upstream.Recipe.In[0]];
            one.Staggered=StaggerPairs;
            int count=upstream.Machines.Count;
            double input=upstream.Capacity*upstream.Recipe.Qty[0]/upstream.Recipe.Yield[0];
            int lanes=input>bandwidth+1e-7?2:1;
            var columns=PairColumns(count,lanes>1);
            int shift=StaggerPairs?1:0,row=shift-4;
            int start=count==1?-1:1,exit=count==1?1:columns.Last()+shift-1;
            double full=upstream.Capacity/count;
            int first=(count+lanes-1)/lanes;
            var feeds=new List<Circuit>();
            var ore=new List<Dictionary<int,BlueprintBuilding>>();
            for(int j=0;j<lanes;j++){
                int pairs=j==0?first:count-first;
                // Feed whole pairs first. Round only the last partial lane's
                // display marker, never the total or the simulation input.
                double demand=lanes==1?material.Import:j==0?first*input/count:material.Import-first*input/count;
                // Stop at the last occupied side port. Bring lane two
                // alongside the furnaces once the first lane has ended.
                int tail=count==1?0:columns[j==0?pairs-1:count-1]-1;
                int bend=j==0?-1:columns[first];
                ore.Add(PairBelt(2+j,start,tail,material.Id,demand,bend));
                feeds.Add(new Circuit{Id=material.Id,Rate=demand});
            }
            var output=PairBelt(row-2,count==1?0:1+shift,exit,0,0,-1);
            for(int i=0;i<count;i++){
                int x=columns[i];
                var a=Machine(upstream.Machines[i],x,0);
                var b=Machine(downstream.Machines[i],x+shift,row);
                int lane=i<first?0:1;
                double pick=0,deliver=0;
                foreach(int dx in new[]{0,i==count-1?-1:1,i==count-1?1:-1}){
                    if(pick+1e-7<input/count&&ore[lane].ContainsKey(x+dx)){
                        var port=new End(a,0,dx);
                        Arm(new End(ore[lane][x+dx],port.X),port,material.Id);
                        pick+=ArmTransport.Rate(s,parts.Last());
                    }
                    if(deliver+1e-7<full){
                        if(StaggerPairs&&deliver>0)break;
                        if(StaggerPairs)Arm(new End(a,2,-1),new End(b,0,-1),upstream.Id);
                        else Arm(new End(a,2,-dx),new End(b,0,dx),upstream.Id);
                        deliver+=ArmTransport.Rate(s,parts.Last());
                        one.Linked++;
                    }
                }
                if(pick+1e-7<input/count||deliver+1e-7<full)throw new InvalidOperationException("原料或中间品直连的分拣运力不足");
                int offset=count==1?0:i==0?1:i==count-1?-1:0;
                var portOut=new End(b,2,-offset);
                Arm(portOut,new End(output[x+shift+offset],portOut.X),downstream.Id);
                if(ArmTransport.Rate(s,parts.Last())+1e-7<downstream.Capacity/count)
                    throw new InvalidOperationException("成品出料分拣运力不足");
            }
            one.RawOutlets=1;one.Routing=s.Routing;
            SendOut(output[exit],downstream.Id,downstream.Rate);
            StretchLines();
            shortShop=true;
            GridPower(compactEnds:true);
            var draft=FinishLine(downstream.Machines,downstream,feeds);
            string split=lanes>1?"（"+String.Join(" + ",feeds.Select(c=>c.Rate.ToString("0.##")).ToArray())+"）":"";
            draft.Pages[0].desc+=" "+s.Name(material.Id)+"达标需 "+material.Import.ToString("0.##")+"/分"+split+"，"+
                count+" 组满转需 "+input.ToString("0.##")+"/分。";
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
