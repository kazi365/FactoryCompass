using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        internal Draft[] ShelfAlternatives;
        // A topologically valid shelf graph may still starve the last
        // customer on a shared lane. Reuse the in-game refill simulation,
        // with real grade assignments and all finite bins enabled.
        static ChainSheets RefillCandidate(Draft draft,SupplyChain plan,Stock stock){
            var set=new ChainSheets(stock.Facilities){Joined=true,IntegratedMall=true};
            set.Append(draft,0);
            set.ReadUnits(plan);
            set.EquipShop(plan,stock);
            // Work on a separate page wrapper so adding stacked boxes at
            // larger targets cannot append them twice to the chosen draft.
            set.Layouts.Pages[0]=new BlueprintData{buildings=draft.Pages[0].buildings};
            set.ConfigureStores(plan,stock);
            return set;
        }

        // Nominal draw of the actual first-stage machines, including extra
        // copies. The belt marker is a batch quantity, not this flow rate.
        internal double ShopDraw(SupplyChain plan,int raw){
            double total=0;
            foreach(var step in plan.Steps){
                int i=Array.IndexOf(step.Recipe.In,raw);
                if(i>=0)total+=Capacity[step.Id]*step.Recipe.Qty[i]/(step.Gain*step.Recipe.Amount(step.Id));
            }
            return total;
        }
        internal FlowResult LimitedRefill(SupplyChain plan,Stock stock,int raw,double perMinute,Func<bool> stop=null){
            if(!IntegratedMall||Shelf.Count<2||!ShopPlanner.Raw(raw)||!(perMinute>0)||Double.IsInfinity(perMinute)||
                !Layouts.Strips.Single().Feeds.Contains(raw))throw new ArgumentException("请指定多货架超市的原矿入口和供料速度");
            var feed=new Dictionary<int,double>{{raw,perMinute}};
            return SimulateFlow(plan,stock,stop,false,0,false,feed,false,0,null,true);
        }
        internal static FlowResult RefillCandidate(Draft draft,SupplyChain plan,Stock stock,Func<bool> stop,int reduced=0){
            var set=RefillCandidate(draft,plan,stock);
            if(reduced==0)return set.Forecast(plan,stock,stop);
            double rate=ShopLaneRate(draft.Pages[0].buildings,reduced);
            return set.LimitedRefill(plan,stock,reduced,rate/2,stop);
        }
        internal static FlowResult RefillBy(Draft draft,SupplyChain plan,Stock stock,Func<bool> stop,int last){
            var set=RefillCandidate(draft,plan,stock);
            return set.SimulateFlow(plan,stock,stop,false,0,false,null,firstDeadline:last);
        }
    }
    internal sealed partial class Layout {
        // Each finite shelf contributes whole recipe cycles. Roll shared
        // demand up once, then use a common completion horizon for sizing.
        sealed class ShelfNetwork {
            internal ShopDemand Batch;
            internal List<Need> Shelves;
            internal Need Common,Single,Kiln,OtherKiln,Left,Right,Bridge,End;
            internal int Furnaces,Workshops;
            internal double Minutes;
            internal static double Rate(Need n){return n.Capacity/n.Machines.Count;}
            internal double Load(Need n,Need input){
                if(input==null)return 0;
                int port=Array.IndexOf(n.Recipe.In,input.Id);
                return port<0?0:Batch.Cycles[n.Id]*n.Recipe.Qty[port];
            }
            internal int BranchOrder(Need n){
                bool left=Load(n,Left)>0,right=Load(n,Right)>0;
                if(left&&right)return 2;
                if(left)return 0;
                return right?1:3;
            }
            internal bool CanAddFeeder(Stock stock){
                if(End==null||Shelves.Count(f=>Load(f,Right)>0)<2)return false;
                double draw=Rate(Common)*Common.Recipe.Qty[0]/Common.Recipe.Amount(Common.Id);
                double branch=Rate(End)*End.Recipe.Qty[0]/End.Recipe.Amount(End.Id);
                return Furnaces*draw+2*branch<=ArmTransport.Belt(stock.Fresh().Take(Stock.Belts))+1e-6;
            }
            internal void Size(Stock s){
                int arm=s.Fresh().Take(Stock.Arms);
                double belt=ArmTransport.Belt(s.Fresh().Take(Stock.Belts));
                Minutes=Batch.Incoming.Values.Max()/belt;
                foreach(var n in Shelves)
                    Minutes=Math.Max(Minutes,Batch.Goals[n.Id]/Math.Min(Rate(n),ArmTransport.Rate(s,arm,2)));
                // Nodes shared by both binary recipes get their own side
                // sorters. The common feed, in contrast, fans out into
                // independent ends of one aisle. Allow for other ore users.
                double shared=End==null?0:Rate(End)*End.Recipe.Qty[0]/End.Recipe.Amount(End.Id);
                double draw=Rate(Common)*Common.Recipe.Qty[0]/Common.Recipe.Amount(Common.Id);
                int ports=Left==null?4:5;
                int max=Math.Min(ports,(int)Math.Floor((belt-shared+1e-6)/draw));
                if(max<1)return;
                // This is a finite batch. Each dedicated cell is either
                // supplied by its own lateral sorter or has a private tap.
                foreach(var n in new[]{Kiln,OtherKiln,Left,Right,Bridge,End})
                    if(n!=null)Minutes=Math.Max(Minutes,Batch.Total[n.Id]/Rate(n));
                Minutes=Math.Max(Minutes,Batch.Total[Common.Id]/(Rate(Common)*max));
                int parallel=(int)Math.Ceiling(Batch.Total[Common.Id]/(Rate(Common)*Minutes)-1e-7);
                int reserve=Left!=null?1:0;
                Furnaces=Math.Min(max,Math.Max(Math.Max(Common.Machines.Count,parallel),
                    reserve+Math.Min(4,Math.Max(2,(Shelves.Count+(Single==null?1:2))/2))));
                if(Furnaces<Common.Machines.Count||Furnaces<=reserve)Furnaces=0;
                if(Single!=null){
                    int count=(int)Math.Ceiling(Batch.Total[Single.Id]/(Rate(Single)*Minutes)-1e-7);
                    Workshops=Math.Max(Single.Machines.Count,Math.Min(count,3));
                }
            }
        }

        // Recognise the dependency graph, never the selected buildings.
        // A common smelted ingredient runs through the middle. Single-input
        // branches sit next to the bins. Two-input intermediates can share
        // their common smelter by inserting directly from opposite faces.
        ShelfNetwork ShelfGraph(SupplyChain plan){
            if(s.Mode==2||s.Dock!=0||s.Spray!=0||s.Limits.Count==0||!ShopPlanner.IsOre(plan))return null;
            var finals=plan.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id).ToList();
            if(finals.Count<2||finals.Count>10||finals.Any(n=>n.Machines.Count!=1||n.Input>0||n.Kind!=0))return null;
            var net=new ShelfNetwork{Batch=new ShopDemand(plan,s.Limits),Shelves=finals};
            var sources=plan.Steps.Where(n=>!n.IsFinal).ToList();
            var feed=sources.Where(n=>n.Kind==1&&n.Recipe.In.Length==1&&plan.Nodes[n.Recipe.In[0]].Recipe==null).ToList();
            foreach(var n in sources){
                Request q;
                if(!s.Prep.TryGetValue(n.Recipe.Id,out q)){
                    // Prep is the legacy ingredient palette. Glass is
                    // supplied by the verified recipe graph of the order.
                    if(n.Id==GameIds.Glass)continue;
                    return null;
                }
                if(q.Product!=n.Id||q.Kind!=n.Kind||q.Recipe!=n.Recipe.Id||
                    !q.Input.SequenceEqual(n.Recipe.In)||!q.Qty.SequenceEqual(n.Recipe.Qty))return null;
            }
            net.Common=feed.Where(n=>finals.All(f=>f.Recipe.In.Contains(n.Id)))
                .OrderByDescending(n=>net.Batch.Total[n.Id]).ThenBy(n=>n.Id).FirstOrDefault();
            if(net.Common==null)return null;
            foreach(var n in sources.Except(feed)){
                var input=n.Recipe.In;
                if(n.Kind!=0||input.Any(id=>!feed.Contains(plan.Nodes[id])))return null;
                if(input.Length==1&&input[0]==net.Common.Id&&net.Single==null)net.Single=n;
                else if(input.Length==2){
                    if(input.Contains(net.Common.Id)&&net.Left==null)net.Left=n;
                    else if(!input.Contains(net.Common.Id)&&net.Right==null)net.Right=n;
                    else return null;
                }else return null;
            }
            if(net.Left!=null)net.Bridge=plan.Nodes[net.Left.Recipe.In.First(id=>id!=net.Common.Id)];
            if(net.Right!=null){
                var source=net.Right.Recipe.In.Select(id=>plan.Nodes[id]).ToList();
                net.End=source.FirstOrDefault(n=>n.Recipe.In[0]==net.Common.Recipe.In[0]);
                if(net.End==null)return null;
                var bridge=source.Single(n=>n!=net.End);
                if(net.Bridge!=null&&bridge!=net.Bridge)return null;
                net.Bridge=bridge;
            }
            if(net.Bridge!=null&&net.Bridge.Recipe.In[0]==net.Common.Recipe.In[0])return null;
            foreach(var n in feed.Where(n=>n!=net.Common&&n!=net.Bridge&&n!=net.End)){
                if(n.Recipe.In[0]==net.Common.Recipe.In[0]||
                    net.Bridge!=null&&n.Recipe.In[0]==net.Bridge.Recipe.In[0])return null;
                if(net.Kiln==null){net.Kiln=n;continue;}
                if(net.OtherKiln!=null||n.Recipe.In[0]!=net.Kiln.Recipe.In[0])return null;
                // Place the singleton on the end socket. The second kiln
                // serves the contiguous remaining bins via the rear aisle.
                if(finals.Count(f=>f.Recipe.In.Contains(n.Id))==1){
                    net.OtherKiln=net.Kiln;net.Kiln=n;
                }else net.OtherKiln=n;
                if(finals.Count(f=>f.Recipe.In.Contains(net.Kiln.Id))!=1)return null;
            }
            // Two singleton kilns may be discovered in either order.
            // Keep the first bin free of the extra workshop between
            // neighbours so the direct kiln transfer stays reachable.
            if(net.OtherKiln!=null&&finals.Count(n=>net.Load(n,net.OtherKiln)>0)==1&&
                finals.Any(n=>net.Load(n,net.Kiln)>0&&net.Load(n,net.Single)>0)&&
                !finals.Any(n=>net.Load(n,net.OtherKiln)>0&&net.Load(n,net.Single)>0)){
                var swap=net.Kiln;net.Kiln=net.OtherKiln;net.OtherKiln=swap;
            }
            if(sources.Any(n=>n!=net.Single&&n!=net.Common&&n.Machines.Count!=1))return null;
            var allowed=new[]{net.Common,net.Single,net.Kiln,net.OtherKiln,net.Left,net.Right};
            if(finals.Any(n=>n.Recipe.In.Any(id=>!allowed.Contains(plan.Nodes[id]))))return null;
            net.Size(s);
            return net.Furnaces==0?null:net;
        }
        // A legal socket assignment is not necessarily short. A shift
        // of one port can eliminate a belt at either end, or expose an
        // uninterrupted three-cell run. Optimise the real part count
        // without changing the connected machines or the order of pickups.
        static int TightCost(Lane lane, Link[] links, int locked)
        {
            var taps = lane.T.From.Concat(lane.T.To).Select(t => t.X).OrderBy(x => x).ToArray();
            int first = taps[0], last = taps[taps.Length - 1];
            if (lane.External && first == last) first--;
            if (!lane.External && !lane.T.From.Any(t => t.X == (lane.Dir > 0 ? first : last)))
                return int.MaxValue;
            for (int i = locked; i < links.Length; i++)
            {
                var other = links[i].Lane;
                if (other != lane && lane.T.Y == other.T.Y && other.Min <= last && other.Max >= first)
                    return int.MaxValue;
            }
            int cost = last - first + 1;
            for (int i = 1; i < taps.Length; i++)
                cost -= (taps[i] - taps[i - 1]) / 3;
            return cost;
        }

        static void TrimTrackEnds(Link[] links, int locked)
        {
            for (int pass = 0; pass < 2; pass++)
            for (int i = locked; i < links.Length; i++)
            {
                var current = links[i];
                var lane = current.Lane;
                int cost = TightCost(lane, links, locked);
                for (int shift = -1; shift <= 1; shift++)
                {
                    var port = new End(current.Start.B, current.Start.Slot / 3, shift);
                    if (port.Slot == current.Tap.Port.Slot) continue;
                    bool blocked = false;
                    foreach (var prior in links)
                        if (prior != current && current.High + .70f > prior.Low &&
                            prior.High + .70f > current.Low && Math.Abs(prior.Tap.Port.X - port.X) < .71f)
                        {
                            blocked = true;
                            break;
                        }
                    if (blocked) continue;
                    int x = current.Tap.X;
                    current.Tap.X = (int)Math.Round(port.X);
                    int fewer = TightCost(lane, links, locked);
                    if (fewer >= cost)
                    {
                        current.Tap.X = x;
                        continue;
                    }
                    cost = fewer;
                    current.Tap.Port = port;
                }
                lane.Min = lane.T.From.Concat(lane.T.To).Min(t => t.X);
                lane.Max = lane.T.From.Concat(lane.T.To).Max(t => t.X);
                if (lane.External && lane.Min == lane.Max) lane.Min--;
            }
        }

        void SideTransfer(BlueprintBuilding a,BlueprintBuilding b,int item,int taps=1){
            int side=a.localOffset_x<b.localOffset_x?1:3;
            for(int i=0;i<taps;i++)Arm(new End(a,side,i),new End(b,4-side,-i),item);
        }
        // Feed the nearest customer directly and run only as far as
        // the last additional customer. Opposite directions use two taps.
        void ShelfBranch(Need item,BlueprintBuilding source,List<BlueprintBuilding> users,int y){
            int start=(int)source.localOffset_x;
            foreach(int sign in new[]{-1,1}){
                var group=users.Where(b=>(b.localOffset_x-start)*sign>0).OrderBy(b=>b.localOffset_x*sign).ToList();
                if(group.Count==0)continue;
                if(source.localOffset_y==0&&Math.Abs(group[0].localOffset_x-start)==4){
                    SideTransfer(source,group[0],item.Id);group.RemoveAt(0);
                }
                if(group.Count==0)continue;
                var lane=new Track(item.Id,y);
                if(source.localOffset_y<0)lane.Supply(source,0,sign);
                else lane.Supply(source,2,-sign);
                foreach(var b in group)
                    lane.Load(b,y>0?0:2,y>0?-sign:sign);
                Wire(lane,start,(int)group.Last().localOffset_x);
            }
        }
        BlueprintBuilding ShelfMachine(Need n,int x,int y,int copy=0){
            return Machine(n.Machines[Math.Min(copy,n.Machines.Count-1)],x,y);
        }
        enum WorkshopFeed { Bus, Individual, Pairs, SingleFirst }
        sealed class ShelfFeed {
            internal WorkshopFeed Route;
            internal bool Extra,Reverse,Exchange,SingleTap,Mirror,SingleBridgeTap,FoldKilns;
            internal int WorkshopAt=-1;
            internal int Cap;
        }
        Draft DrawShelves(ShelfNetwork net,int anchor,int count,int split,bool borrowFeed,ShelfFeed feed=null){
            var shelves=net.Shelves;
            var orders=shelves.Select(n=>n.Machines[0]).ToList();
            var row=new StripInfo{Form=8,Orders=orders,Ore=true};
            int top=4+(net.Left!=null?1:0)+(net.Right!=null?1:0);
            int commonY=top-2,oreY=top+2;
            var ore=new Track(net.Common.Recipe.In[0],oreY){FromRight=feed!=null&&feed.Reverse};
            bool exchange=feed!=null&&feed.Exchange;
            bool mirror=feed!=null&&feed.Mirror;
            if(mirror&&(borrowFeed||net.Left==null||net.Right==null))return null;
            int direction=mirror?-1:1;
            var inputs=new List<Track>{ore};
            var consumers=new List<BlueprintBuilding>();
            var users=new Dictionary<Need,BlueprintBuilding>();
            var makers=new List<BlueprintBuilding>();
            int first=net.Single==null?shelves.Count:shelves.FindIndex(n=>net.Load(n,net.Single)>0);
            int workshopAt=feed!=null&&feed.WorkshopAt>=0?feed.WorkshopAt:
                Math.Max(first,shelves.FindLastIndex(n=>net.Load(n,net.Single)>0));
            var route=feed==null?WorkshopFeed.Bus:feed.Route;
            int served=0;
            int column=0;
            for(int i=0;i<=shelves.Count;i++){
                // A workshop may sit between consumers and use both sides.
                // With duplicates, one workshop serves each end of the group.
                int copies=count==1&&i==workshopAt?1:
                    count>1&&i==first?count-1:count>1&&i==shelves.Count?1:0;
                if(route!=WorkshopFeed.Bus){
                    bool needs=i>0&&net.Load(shelves[i-1],net.Single)>0;
                    bool startPair=route==WorkshopFeed.SingleFirst?served==0||served%2==1:served%2==0;
                    copies=needs&&(route==WorkshopFeed.Individual||startPair)?1:0;
                    if(needs)served++;
                }
                for(int j=0;j<copies;j++){
                    var unit=ShelfMachine(net.Single,4*column++,0,makers.Count);
                    makers.Add(unit);consumers.Add(unit);
                }
                if(i==shelves.Count)break;
                var machine=ShelfMachine(shelves[i],4*column++,0);
                users[shelves[i]]=machine;
                consumers.Add(machine);
                Output(machine,orders[i],2,4);
            }
            Func<Need,List<BlueprintBuilding>> customers=n=>shelves.Where(x=>net.Load(x,n)>0)
                .Select(x=>users[x]).ToList();
            if(net.Kiln!=null){
                var kiln=ShelfMachine(net.Kiln,-4,0);
                // Two kilns can face one another across the same inlet.
                // Keep the two intake taps west of the first product tap.
                bool fold=net.OtherKiln!=null&&feed!=null&&feed.FoldKilns;
                var stone=new Track(net.Kiln.Recipe.In[0],fold?-2:2);
                stone.Load(kiln,fold?2:0,fold?1:0);
                if(net.OtherKiln!=null){
                    var next=ShelfMachine(net.OtherKiln,fold?-4:-7,fold?-4:0);
                    stone.Load(next,0);
                    ShelfBranch(net.OtherKiln,next,customers(net.OtherKiln),-2);
                }
                inputs.Add(stone);
                ShelfBranch(net.Kiln,kiln,customers(net.Kiln),-2);
            }
            if(net.Single!=null){
                var clients=customers(net.Single);
                if(route!=WorkshopFeed.Bus){
                    // Each workshop supplies one or both adjacent machines.
                    // Do not stretch a direct sorter across an unrelated bin.
                    for(int i=0;i<clients.Count;i++){
                        int index=route==WorkshopFeed.Individual?i:(i+(route==WorkshopFeed.SingleFirst?1:0))/2;
                        var maker=makers[index];
                        if(Math.Abs(maker.localOffset_x-clients[i].localOffset_x)!=4)return null;
                        SideTransfer(maker,clients[i],net.Single.Id);
                    }
                }else if(count==1)ShelfBranch(net.Single,makers.Single(),clients,-2);
                else{
                    var last=clients.Last();
                    ShelfBranch(net.Single,makers.Last(),new List<BlueprintBuilding>{last},-2);
                    if(clients.Count>1)clients.Remove(last);
                    var near=makers[count-2];
                    if(count==2)ShelfBranch(net.Single,near,clients,-2);
                    else{
                        var lane=new Track(net.Single.Id,-2);
                        lane.Supply(makers[0],2,-1);lane.Supply(near,2,-1);
                        foreach(var b in clients)lane.Load(b,2,1);
                        Wire(lane,(int)makers[0].localOffset_x,(int)clients.Last().localOffset_x);
                    }
                }
            }
            // The two binary recipes face the same intermediate. Keep
            // all short side transfers horizontal; align their customers
            // underneath in order of shared ingredients.
            int lo=anchor,hi=anchor;
            int dedicated=net.Left==null||borrowFeed?0:1;
            BlueprintBuilding shared=null;
            if(net.Bridge!=null){
                var mid=ShelfMachine(net.Bridge,anchor,top);
                var raw=new Track(net.Bridge.Recipe.In[0],oreY+1);
                raw.Load(mid,0);
                if((feed==null||!feed.SingleBridgeTap)&&(!borrowFeed||
                    net.Batch.Total[net.Bridge.Id]>net.Minutes*ArmTransport.Rate(s,s.Fresh().Take(Stock.Arms),2)))
                    raw.Load(mid,0,-1);
                inputs.Insert(0,raw);
                if(net.Left!=null){
                    var left=ShelfMachine(net.Left,anchor-4*direction,top);
                    if(borrowFeed){
                        lo=anchor-5;shared=left;
                    }else{
                        lo=anchor-8;
                        var feeder=ShelfMachine(net.Common,anchor-8*direction,top);
                        ore.Load(feeder,0);
                        SideTransfer(feeder,left,net.Common.Id,2);
                    }
                    SideTransfer(mid,left,net.Bridge.Id);
                    ShelfBranch(net.Left,left,customers(net.Left),exchange?2:commonY-1);
                }
                if(net.Right!=null){
                    var right=ShelfMachine(net.Right,anchor+4*direction,top);
                    hi=anchor+8;
                    var end=ShelfMachine(net.End,anchor+8*direction,top);
                    ore.Load(end,0);
                    SideTransfer(end,right,net.End.Id);
                    SideTransfer(mid,right,net.Bridge.Id);
                    if(feed!=null&&feed.Extra){
                        // Feed the other face of the intermediate directly.
                        // Both furnaces draw from the same finite ore belt.
                        var extra=ShelfMachine(net.End,anchor+4*direction,top+4);
                        ore.Load(extra,2,1);
                        Arm(new End(extra,2,0),new End(right,0,0),net.End.Id);
                    }
                    ShelfBranch(net.Right,right,customers(net.Right),exchange?commonY-1:2);
                }
            }
            // When workshops serve opposite ends independently, reserve
            // the second pickup for the busier one. A second upstream claw
            // can otherwise keep the next assembler empty at startup.
            BlueprintBuilding light=null;
            if(feed!=null&&count==2){
                var clients=shelves.Where(n=>net.Load(n,net.Single)>0).ToArray();
                if(clients.Length>1){
                    double last=net.Load(clients.Last(),net.Single);
                    light=last*2<clients.Sum(n=>net.Load(n,net.Single))?makers.Last():makers.First();
                }
            }
            int spare=net.Furnaces-dedicated;
            int leftCount=spare==1?1:Math.Max(1,Math.Min(spare-1,(int)Math.Round(spare*split/(double)consumers.Count)));
            int rightCount=spare-leftCount;
            int cut=rightCount==0?consumers.Count:split;
            for(int side=0;side<2;side++){
                int sign=side==0?1:-1;
                int number=side==0?leftCount:rightCount;
                if(number==0)continue;
                var lane=new Track(net.Common.Id,commonY);
                var sinks=side==0?consumers.Take(cut).ToList():consumers.Skip(cut).Reverse().ToList();
                int far=(int)sinks.Last().localOffset_x;
                int upstream=(int)sinks[0].localOffset_x+(3*(number-1)-1)*sign;
                int start=side==0?Math.Min(Math.Min(lo-3,far-2),upstream):Math.Max(Math.Max(hi+3,far+2),upstream);
                for(int i=0;i<number;i++){
                    int idx=dedicated+(side==0?i:leftCount+i);
                    var furnace=ShelfMachine(net.Common,start-3*i*sign,top,idx);
                    ore.Load(furnace,0,i==number-1?sign:0);
                    lane.Supply(furnace,2,i==number-1?-sign:0);
                }
                foreach(var machine in sinks){
                    lane.Load(machine,0,machine==sinks.Last()?-sign:machine==sinks[0]?sign:0);
                    if(machine!=light&&makers.Contains(machine)&&commonY>3&&(feed==null||!feed.SingleTap))lane.Load(machine,0,sign);
                }
                if(shared!=null&&side==0){
                    lane.Load(shared,2,1);
                    far=Math.Max(far,(int)shared.localOffset_x);
                }
                Wire(lane,start,far);
            }
            foreach(var input in inputs){
                int head=input.To.Min(t=>t.X);
                Intake(input,input.To.Count>1?head:head-1,false);
            }
            shortShop=shortLinks=true;
            if(!Connect(false,true))return null;
            if(feed!=null&&feed.Cap>0&&parts.Count>=feed.Cap)return null;
            row.Feeds=inputs.Select(l=>l.Item).ToArray();
            foreach(int id in row.Feeds){
                var belt=parts.Single(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]==id);
                double qty=net.Batch.Incoming[id];
                row.InletQuantities.Add(qty);belt.parameters[1]=(int)Math.Ceiling(qty-1e-7);
            }
            GridPower();
            var bp=Finish(orders,false);
            ValidatePowerClearance(bp);
            var draft=new Draft{Bill=s.Used,Short=s.Miss};
            draft.Pages.Add(bp);draft.Strips.Add(row);draft.Delivery.Add(false);
            return draft;
        }
        // Distinct customers must receive a first item. Finite stock
        // means a fast consumer eventually stops, so compare both its
        // cold start and the last bin's actual completion time.
        sealed class ShelfChoice {
            internal Draft Sheet;
            internal int Parts,Area,Last,Fill;
            internal int Reduced=-1;
            internal bool Repeated;
            internal int LastOnHalfBelt(SupplyChain plan,Stock stock,Func<bool> stop,int raw){
                if(Reduced<0){
                    var sample=ChainSheets.RefillCandidate(Sheet,plan,stock,stop,raw);
                    Reduced=sample.First.Count==Sheet.Strips.Single().Orders.Count?sample.First.Values.Max():sample.Seconds;
                }
                return Reduced;
            }
            internal bool BetterThan(ShelfChoice old,int limit){
                if(old==null)return true;
                if(limit>0&&(Parts<=limit)!=(old.Parts<=limit))return Parts<=limit;
                if(limit>0&&Parts>limit&&Parts!=old.Parts)return Parts<old.Parts;
                if((Sheet.Short==0)!=(old.Sheet.Short==0))return Sheet.Short==0;
                if((Last<=90)!=(old.Last<=90))return Last<=90;
                // Penalise late first deliveries more than a few seconds
                // after all products are already available.
                return 8*Parts+Area/4+8*Last+3*Fill < 8*old.Parts+old.Area/4+8*old.Last+3*old.Fill;
            }
        }
        static void MeasureShelves(Draft page,SupplyChain plan,Stock s,int limit,Func<bool> stop,ref ShelfChoice best,int raw=0){
            if(page==null)return;
            if(stop!=null&&stop())throw new OperationCanceledException();
            var bp=page.Pages.Single();
            if(best!=null&&limit>0&&best.Parts<=limit&&bp.buildings.Length>limit)return;
            var result=ChainSheets.RefillCandidate(page,plan,s,stop);
            if(result.First.Count!=page.Strips.Single().Orders.Count||result.Fulfilment<.999999)return;
            var next=new ShelfChoice{Sheet=page,Parts=bp.buildings.Length,Area=bp.dragBoxSize_x*bp.dragBoxSize_y,
                Last=result.First.Values.Max(),Fill=result.Seconds,
                Repeated=result.FirstTwoMinutes.All(p=>p.Value+1e-6>=Math.Min(2,s.Limits[p.Key]))};
            bool better=next.BetterThan(best,limit);
            if(raw!=0&&best!=null&&(limit<=0||next.Parts<=limit&&best.Parts<=limit)&&
                (next.Sheet.Short==0)==(best.Sheet.Short==0)){
                // Protect a complete half-hour refill before trading a
                // faster start for a slower final bin.
                if((next.Fill<=1800)!=(best.Fill<=1800))better=next.Fill<=1800;
                else if(next.Last<=90&&best.Last<=90&&Math.Abs(next.Fill-best.Fill)>60)
                    better=next.Fill<best.Fill;
                else if((next.Last<=60)!=(best.Last<=60))better=next.Last<=60;
                else if(next.Last<=90&&best.Last<=90){
                    if(next.Repeated!=best.Repeated)better=next.Repeated;
                    else if(Math.Abs(next.Last-best.Last)<=10&&Math.Abs(next.Fill-best.Fill)<=60){
                        // Compare near ties on a shared, half-fed ore belt.
                        // Never replace actual pickup order with fair shares.
                        int a=next.LastOnHalfBelt(plan,s,stop,raw);
                        int b=best.LastOnHalfBelt(plan,s,stop,raw);
                        if(Math.Abs(a-b)>30)better=a<b;
                    }
                }
            }
            if(better)best=next;
        }
        // A finite bin can eventually fill even if upstream pickups take
        // every part for minutes. Split shared consumers across the two
        // ends and change physical pickup priority, never the simulator.
        void BalanceStart(SupplyChain plan,ShelfNetwork net,List<Need> shelves,List<Need> compact,
            int target,int minimum,int limit,Func<bool> stop,ref ShelfChoice best){
            var lead=shelves.OrderByDescending(n=>net.Load(n,net.Kiln)>0);
            var spread=lead.ThenByDescending(n=>net.Load(n,net.Left)>0)
                .ThenByDescending(n=>net.Load(n,net.Single)>0)
                .ThenBy(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id).ToList();
            int least=net.Single==null?0:net.Single.Machines.Count;
            int clients=shelves.Count(n=>net.Load(n,net.Single)>0);
            int paired=Math.Max(least,Math.Min(2,clients));
            int budget=48;
            foreach(var order in spread.SequenceEqual(compact)?new[]{spread}:new[]{spread,compact}){
                net.Shelves=order;
                net.Furnaces=target;
                if(best.Last>90&&net.End!=null&&!net.CanAddFeeder(s)&&target>minimum&&
                    shelves.Count(n=>net.Load(n,net.Right)>0)>1)net.Furnaces--;
                foreach(int number in new[]{paired,least}.Distinct())
                    SampleFeeds(net,plan,number,WorkshopFeed.Bus,limit,stop,ref budget,ref best);
            }
            if(best.Last<=90)return;
            // Long queues can also come from a single-input intermediate.
            // Give adjacent consumers a dedicated workshop or a shared pair.
            // Sample a bounded set of demand orders, not all permutations.
            var heavy=lead.ThenByDescending(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id).ToList();
            var tail=lead.ThenBy(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id).ToList();
            var grouped=lead.ThenByDescending(n=>net.Load(n,net.Single)>0)
                .ThenBy(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id).ToList();
            budget=144;
            var seen=new HashSet<string>();
            foreach(var order in new[]{spread,heavy,tail,grouped,compact}){
                if(!seen.Add(String.Join(",",order.Select(n=>n.Id.ToString()).ToArray())))continue;
                net.Shelves=order;
                foreach(int count in new[]{target,minimum}.Distinct()){
                    net.Furnaces=count;
                    if(clients>=3&&(clients+1)/2>=least)
                        SampleFeeds(net,plan,(clients+1)/2,WorkshopFeed.Pairs,limit,stop,ref budget,ref best);
                    if(clients>=least&&clients<=4)
                        SampleFeeds(net,plan,clients,WorkshopFeed.Individual,limit,stop,ref budget,ref best);
                    if(best.Last<=90||budget<=0)return;
                }
            }
        }
        void SampleFeeds(ShelfNetwork net,SupplyChain plan,int number,WorkshopFeed route,
            int limit,Func<bool> stop,ref int budget,ref ShelfChoice best){
            int columns=net.Shelves.Count+number;
            int center=2*(columns-1)+(net.Right==null?4:net.Left==null?-4:0);
            bool both=net.Left!=null&&net.Right!=null;
            bool extra=net.CanAddFeeder(s);
            var cuts=new[]{Math.Max(1,columns/2-1),(columns+1)/2,columns/2};
            foreach(int split in cuts.Take(route==WorkshopFeed.Bus?2:3).Distinct())
            foreach(bool exchange in both?new[]{true,false}:new[]{false})
            foreach(int offset in new[]{-1,1,0}){
                if((center+offset)%4==0)continue;
                foreach(bool reverse in new[]{true,false}){
                    if(budget--<=0)return;
                    if(stop!=null&&stop())throw new OperationCanceledException();
                    var feed=new ShelfFeed{Route=route,Extra=extra,Exchange=exchange,Reverse=reverse};
                    try{
                        var page=new Layout(s.Fresh()).DrawShelves(net,center+offset,number,split,false,feed);
                        MeasureShelves(page,plan,s,limit,stop,ref best,net.Common.Recipe.In[0]);
                    }catch(InvalidDataException){}
                    catch(InvalidOperationException){}
                }
            }
        }
        void TestShelfSplit(SupplyChain plan,ShelfNetwork net,ShelfChoice original,int limit,Func<bool> stop,
            int anchor,int count,int split,bool borrow,ShelfFeed feed,ref ShelfChoice best){
            if(stop!=null&&stop())throw new OperationCanceledException();
            try{
                feed.Cap=limit;
                var page=new Layout(s.Fresh()).DrawShelves(net,anchor,count,split,borrow,feed);
                // Preserve buildability, just as ShelfChoice.BetterThan does.
                // With an empty bag, Short counts every part on the page.
                if(page==null||(original.Sheet.Short==0&&page.Short!=0))return;
                var bp=page.Pages.Single();
                if(limit>0&&bp.buildings.Length>limit)return;
                var flow=ChainSheets.RefillBy(page,plan,s,stop,Math.Min(feed.FoldKilns?600:240,best.Last));
                if(flow==null||flow.Fulfilment<.999999||flow.Seconds>original.Fill||
                    flow.First.Count!=net.Shelves.Count)return;
                var pick=new ShelfChoice{Sheet=page,Parts=bp.buildings.Length,Area=bp.dragBoxSize_x*bp.dragBoxSize_y,
                    Last=flow.First.Values.Max(),Fill=flow.Seconds,
                    Repeated=flow.FirstTwoMinutes.All(p=>p.Value+1e-6>=Math.Min(2,s.Limits[p.Key]))};
                if(pick.Last<best.Last||pick.Last==best.Last&&pick.BetterThan(best,limit))best=pick;
            }catch(InvalidDataException){}
            catch(InvalidOperationException){}
        }
        // With an odd number of customers, giving the lightest one its
        // own workshop can put the heavy pair on the other iron supply.
        // Use the gap to serve a shelf that needs only the first branch.
        void SplitOddGroup(SupplyChain plan,ShelfNetwork net,List<Need> shelves,int target,int minimum,
            int limit,Func<bool> stop,ShelfChoice original,ref ShelfChoice best){
            var clients=shelves.Where(n=>net.Load(n,net.Single)>0)
                .OrderBy(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id).ToList();
            int count=(clients.Count+1)/2;
            if(clients.Count<3||clients.Count%2==0||count<net.Single.Machines.Count)return;
            var ends=shelves.Where(n=>net.Load(n,net.Kiln)>0).ToList();
            if(ends.Any(clients.Contains))return;
            var rest=shelves.Except(ends).Except(clients).ToList();
            var gap=rest.Where(n=>net.Load(n,net.Left)>0&&net.Load(n,net.Right)==0).ToList();
            var tail=rest.Except(gap).OrderByDescending(n=>net.Load(n,net.OtherKiln)>0)
                .ThenBy(n=>n.Recipe.In.Length).ThenBy(n=>n.Id);
            net.Shelves=ends.Concat(clients.Take(1)).Concat(gap).Concat(clients.Skip(1)).Concat(tail).ToList();
            int columns=net.Shelves.Count+count;
            int center=2*(columns-1);
            foreach(int total in new[]{Math.Max(minimum,target-1),target}.Distinct()){
                net.Furnaces=total;
                foreach(int split in new[]{columns/3,columns/2,columns-columns/3}.Distinct())
                foreach(int anchor in new[]{center-1,center+1})
                foreach(bool exchange in new[]{true,false}){
                    var feed=new ShelfFeed{Route=WorkshopFeed.SingleFirst,SingleTap=true,Extra=net.CanAddFeeder(s),Exchange=exchange};
                    TestShelfSplit(plan,net,original,limit,stop,anchor,count,split,false,feed,ref best);
                }
            }
        }
        // Keep both kiln users near the end socket. Alternate single-branch
        // consumers ahead of the ones needing both intermediates. This
        // leaves the rear aisle free for a workshop inside or just beyond
        // the group, even when another maker cannot fit on the page.
        void ShortBranches(SupplyChain plan,ShelfNetwork net,List<Need> shelves,int target,int minimum,
            int limit,Func<bool> stop,ShelfChoice original,ref ShelfChoice best){
            var head=shelves.Where(n=>net.Load(n,net.Kiln)>0||net.Load(n,net.OtherKiln)>0)
                .OrderByDescending(n=>net.Load(n,net.Kiln)>0).ThenBy(n=>n.Recipe.In.Length).ThenBy(n=>n.Id).ToList();
            var rest=shelves.Except(head).ToList();
            Func<Need,bool> left=n=>net.Load(n,net.Left)>0,right=n=>net.Load(n,net.Right)>0;
            Func<Need,bool> wheel=n=>net.Load(n,net.Single)>0;
            var ranks=new[]{
                rest.OrderBy(wheel).ThenBy(net.BranchOrder).ThenBy(n=>n.Id),
                rest.OrderByDescending(n=>right(n)&&!wheel(n)).ThenByDescending(wheel)
                    .ThenByDescending(right).ThenByDescending(left).ThenBy(n=>n.Id),
                rest.OrderByDescending(wheel).ThenBy(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id),
                rest.OrderByDescending(n=>left(n)&&right(n)).ThenByDescending(left).ThenByDescending(wheel).ThenBy(n=>n.Id),
                rest.OrderByDescending(n=>right(n)&&!left(n)).ThenByDescending(wheel).ThenByDescending(left).ThenBy(n=>n.Id),
                rest.OrderByDescending(n=>right(n)&&!wheel(n)).ThenByDescending(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id)
            };
            var seen=new HashSet<string>();
            int columns=shelves.Count+1,center=2*(columns-1);
            int near=center%4==0?2:1;
            foreach(var rank in ranks){
                var order=head.Concat(rank).ToList();
                if(!seen.Add(String.Join(",",order.Select(n=>n.Id))))continue;
                net.Shelves=order;
                int start=order.FindIndex(n=>wheel(n)),end=order.FindLastIndex(n=>wheel(n));
                foreach(int total in new[]{Math.Max(target-1,minimum),minimum}.Distinct()){
                    net.Furnaces=total;
                    bool small=total==minimum;
                    foreach(int at in new[]{end+1,end,start,start+1}.Distinct()){
                        var feed=new ShelfFeed{WorkshopAt=at,SingleBridgeTap=true,SingleTap=small};
                        TestShelfSplit(plan,net,original,limit,stop,center-near,1,columns/3,false,feed,ref best);
                        TestShelfSplit(plan,net,original,limit,stop,center-near,1,columns/2,false,feed,ref best);
                        TestShelfSplit(plan,net,original,limit,stop,center+1,1,columns/2,false,feed,ref best);
                        feed.Exchange=true;
                        TestShelfSplit(plan,net,original,limit,stop,center+1,1,(columns+1)/2,false,feed,ref best);
                        feed.Mirror=true;
                        TestShelfSplit(plan,net,original,limit,stop,center-near,1,columns/3,false,feed,ref best);
                        TestShelfSplit(plan,net,original,limit,stop,center+5,1,columns/2,false,feed,ref best);
                        feed.Exchange=false;feed.SingleTap=false;
                        TestShelfSplit(plan,net,original,limit,stop,center+5,1,columns/2-1,false,feed,ref best);
                        feed.Mirror=false;feed.Exchange=true;
                        TestShelfSplit(plan,net,original,limit,stop,center+3,1,columns/2,false,feed,ref best);
                        if(net.OtherKiln!=null&&best.Last>90){
                            feed.FoldKilns=true;
                            foreach(bool mirror in new[]{true,false}){
                                feed.Mirror=mirror;
                                feed.Exchange=false;
                                TestShelfSplit(plan,net,original,limit,stop,center+near,1,(columns+1)/2,false,feed,ref best);
                                TestShelfSplit(plan,net,original,limit,stop,center-near,1,columns/3,false,feed,ref best);
                                feed.Exchange=true;
                                TestShelfSplit(plan,net,original,limit,stop,center+1,1,columns/2,false,feed,ref best);
                            }
                        }
                        if(best.Last<=60&&best.Repeated)return;
                    }
                }
            }
        }
        // On longer rows, several shared inputs can each reach their first
        // customer and still leave a downstream bin empty for minutes. Give
        // paired workshops one pickup each and stagger the two fan-outs
        // relative to the cut on the common lane.
        void SpreadShelves(SupplyChain plan,ShelfNetwork net,List<Need> shelves,int target,int minimum,
            int limit,Func<bool> stop,ref ShelfChoice best){
            var original=best;
            int clients=shelves.Count(n=>net.Load(n,net.Single)>0);
            int least=net.Single==null?0:net.Single.Machines.Count;
            bool both=net.Left!=null&&net.Right!=null;
            var lead=shelves.OrderByDescending(n=>net.Load(n,net.Kiln)>0);
            var light=lead.ThenByDescending(n=>net.Load(n,net.Right)>0&&net.Load(n,net.Left)==0&&net.Load(n,net.Single)==0);
            var orders=new[]{
                light.ThenByDescending(n=>net.Load(n,net.OtherKiln)>0).ThenByDescending(n=>net.Load(n,net.Single)>0)
                    .ThenByDescending(n=>net.Load(n,net.Left)>0).ThenByDescending(n=>net.Load(n,net.Right)>0).ThenBy(n=>n.Id),
                lead.ThenByDescending(n=>net.Load(n,net.OtherKiln)>0).ThenBy(n=>net.Load(n,net.Single)>0)
                    .ThenBy(n=>net.Load(n,net.Left)>0).ThenByDescending(n=>net.Load(n,net.Right)>0).ThenBy(n=>n.Id),
                lead.ThenBy(n=>net.Load(n,net.Single)>0).ThenByDescending(n=>net.Load(n,net.Right)>0)
                    .ThenByDescending(n=>net.Load(n,net.Left)>0).ThenBy(n=>n.Id),
                light.ThenBy(n=>net.Load(n,net.Single)>0).ThenByDescending(n=>net.Load(n,net.Left)>0)
                    .ThenByDescending(n=>net.Load(n,net.Right)>0).ThenBy(n=>n.Id),
                lead.ThenByDescending(n=>net.Load(n,net.OtherKiln)>0).ThenByDescending(n=>net.Load(n,net.Single)>0)
                    .ThenBy(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id)
            };
            var seen=new HashSet<string>();
            bool tight=limit>0&&limit-original.Parts<=12;
            if(tight&&both&&least==1){
                ShortBranches(plan,net,shelves,target,minimum,limit,stop,original,ref best);
                if(best.Last>120&&net.OtherKiln!=null&&shelves.Count(n=>net.Load(n,net.OtherKiln)>0)==1){
                    var firstKiln=net.Kiln;
                    net.Kiln=net.OtherKiln;net.OtherKiln=firstKiln;
                    ShortBranches(plan,net,shelves,target,minimum,limit,stop,original,ref best);
                    net.OtherKiln=net.Kiln;net.Kiln=firstKiln;
                }
                if(best.Last<=90)return;
            }
            if(both&&!tight&&clients>=3){
                SplitOddGroup(plan,net,shelves,target,minimum,limit,stop,original,ref best);
                if(best.Last<=90&&best.Repeated)return;
            }
            int budget=tight?180:340;
            foreach(var order in orders){
                if(budget<=0)break;
                net.Shelves=order.ToList();
                if(!seen.Add(String.Join(",",net.Shelves.Select(n=>n.Id))))continue;
                int first=net.Shelves.FindIndex(n=>net.Load(n,net.Single)>0);
                foreach(var route in new[]{WorkshopFeed.Pairs,WorkshopFeed.Bus}){
                    int count=route==WorkshopFeed.Pairs?(clients+1)/2:least;
                    if(count<least||route==WorkshopFeed.Pairs&&clients<2)continue;
                    int columns=shelves.Count+count;
                    int mid=2*(columns-1)+(net.Right==null?4:net.Left==null?-4:0);
                    var ways=new[]{-1};
                    if(route==WorkshopFeed.Bus&&least==1&&clients>=2)ways=new[]{-1,first,first+1,net.Shelves.Count}.Distinct().ToArray();
                    foreach(int total in new[]{Math.Max(minimum,target-1),target,minimum}.Distinct()){
                        net.Furnaces=total;
                        bool extra=net.CanAddFeeder(s)&&!tight;
                        foreach(int place in ways)
                        foreach(int split in new[]{columns/3,columns/2,columns-columns/3}.Distinct())
                        foreach(int anchor in (tight?new[]{mid-1,mid+1}:new[]{4*split+3,mid-1,mid+1}).Distinct())
                        foreach(bool exchange in both?new[]{true,false}:new[]{false}){
                            if(best.Last<=60&&best.Repeated)return;
                            if(budget--<=0)break;
                            var feed=new ShelfFeed{Route=route,Extra=extra,Exchange=exchange,
                                SingleTap=true,WorkshopAt=place,SingleBridgeTap=tight};
                            TestShelfSplit(plan,net,original,limit,stop,anchor,count,split,false,feed,ref best);
                            if(tight&&net.Left!=null&&total==minimum)
                                TestShelfSplit(plan,net,original,limit,stop,anchor,count,split,true,feed,ref best);
                        }
                    }
                }
            }
            if(best.Last<=90)return;
            // Put users of a single branch first, then alternate the two
            // shared intermediates. The highest-volume plain consumer goes
            // on the far end, out of the way of the downstream sorters.
            if(!both)return;
            var clustered=lead.ThenByDescending(n=>net.Load(n,net.OtherKiln)>0)
                .ThenBy(n=>net.Load(n,net.Kiln)>0||net.Load(n,net.OtherKiln)>0?n.Recipe.In.Length:0);
            var groups=new[]{
                clustered.ThenBy(n=>net.Load(n,net.Single)>0).ThenBy(net.BranchOrder)
                    .ThenBy(n=>n.Id),
                clustered.ThenBy(n=>net.Load(n,net.Single)>0).ThenByDescending(n=>net.Load(n,net.Left)>0).ThenBy(n=>n.Id),
                clustered.ThenBy(n=>net.Load(n,net.Single)>0).ThenByDescending(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id),
                clustered.ThenBy(n=>net.Load(n,net.Single)>0).ThenBy(n=>net.Load(n,net.Left)>0).ThenByDescending(n=>net.Load(n,net.Right)>0).ThenBy(n=>n.Id)
            };
            var tried=new HashSet<string>();
            budget=tight?320:300;
            int frozen=net.OtherKiln==null?0:1;
            int span=shelves.Count-frozen;
            int columns2=shelves.Count+least;
            int center=2*(columns2-1);
            // Try each base order once, then one swap at a time. Never
            // move the first kiln customer away from its direct sorter.
            int[] cuts={columns2/3,columns2/2,columns2-columns2/3,(columns2+1)/2};
            int delta=center%4==2?1:2;
            for(int move=0;move<span*span&&budget>0;move++){
                int a=frozen+move/span,b=frozen+move%span;
                if(move!=0&&a>=b)continue;
                foreach(var group in groups){
                    var order=group.ToList();
                    if(move!=0){var temp=order[a];order[a]=order[b];order[b]=temp;}
                    if(!tried.Add(String.Join(",",order.Select(n=>n.Id))))continue;
                    net.Shelves=order;
                    int gear=order.FindIndex(n=>net.Load(n,net.Single)>0);
                    int last=order.FindLastIndex(n=>net.Load(n,net.Single)>0);
                    int[] positions={last+1,last,gear+1,(gear+last+1)/2};
                    int count=Math.Max(minimum,target-1);
                    foreach(int total in new[]{count,target,minimum}.Distinct()){
                        net.Furnaces=total;
                        bool extra=!tight&&net.CanAddFeeder(s);
                        for(int k=0;k<(move==0?10:4);k++){
                            if(best.Last<=60&&best.Repeated||budget--<=0)return;
                            int slot=k%cuts.Length;
                            int place=least==1&&gear>=0?positions[slot]:-1;
                            int split=cuts[slot];
                            int offset=slot<2?-delta:delta;
                            if(k>=4)offset=k%2==0?1:-1;
                            var feed=new ShelfFeed{Route=WorkshopFeed.Bus,Extra=extra,Exchange=k<3||k>=6,
                                SingleTap=slot==3,WorkshopAt=place,SingleBridgeTap=tight,Mirror=slot<2};
                            TestShelfSplit(plan,net,original,limit,stop,center+offset,least,split,false,feed,ref best);
                            feed.Mirror=!feed.Mirror;
                            TestShelfSplit(plan,net,original,limit,stop,center-offset,least,split,false,feed,ref best);
                        }
                    }
                }
            }
        }
        Draft ShelfRows(SupplyChain plan,ChainSheets sheets,int limit,Func<bool> stop){
            var net=ShelfGraph(plan);
            if(net==null)return null;
            var shelves=net.Shelves;
            var orders=shelves.OrderByDescending(n=>net.Load(n,net.Kiln)>0)
                .ThenByDescending(n=>net.Load(n,net.OtherKiln)>0);
            var shortFeeds=orders.ThenBy(n=>net.Load(n,net.Single)>0)
                .ThenByDescending(n=>net.Load(n,net.Left)>0)
                .ThenBy(n=>net.Load(n,net.Right)>0)
                .ThenByDescending(n=>net.Load(n,net.Single)).ThenBy(n=>n.Id).ToList();
            var grouped=orders.ThenByDescending(n=>net.Load(n,net.Left)>0)
                .ThenByDescending(n=>net.Load(n,net.Right)>0)
                .ThenBy(n=>net.Load(n,net.Single)>0).ThenBy(n=>n.Id).ToList();
            var ordered=orders.ThenBy(n=>net.Load(n,net.Single)>0)
                .ThenByDescending(n=>net.Load(n,net.Right)>0)
                .ThenByDescending(n=>net.Load(n,net.Left)>0).ThenBy(n=>n.Id).ToList();
            var common=shelves.Count(n=>net.Load(n,net.Single)>0);
            int least=net.Single==null?0:net.Single.Machines.Count;
            var sizes=new[]{net.Workshops,least,Math.Max(least,Math.Min(2,common))}.Distinct().ToArray();
            ShelfChoice best=null;
            var alternatives=new List<Draft>();
            int target=net.Furnaces;
            int minimum=Math.Max(net.Common.Machines.Count,net.Left==null?2:3);
            for(int count=target;count>=minimum;count--){
                if(count!=target&&best!=null&&(limit<=0||best.Parts<=limit))break;
                net.Furnaces=count;
                foreach(var number in sizes){
                    if(count!=target&&number!=least)continue;
                    bool tight=limit>0&&net.Left!=null&&count==minimum&&best!=null&&best.Parts>limit;
                    foreach(bool borrow in tight?new[]{false,true}:new[]{false})
                    foreach(var order in tight?new[]{shortFeeds,grouped,ordered}:new[]{shortFeeds,grouped}){
                        if(order==grouped&&grouped.SequenceEqual(shortFeeds)||
                            order==ordered&&(ordered.SequenceEqual(shortFeeds)||ordered.SequenceEqual(grouped)))continue;
                        net.Shelves=order;
                        var drafts=new List<Draft>();
                        int columns=shelves.Count+number;
                        int pivot=2*(columns-1)+(net.Right==null?4:net.Left==null?-4:0);
                        foreach(int shift in new[]{0,-1,1,-2,2,-3,3}){
                            if((pivot+shift)%4==0)continue;
                            if(stop!=null&&stop())throw new OperationCanceledException();
                            try{
                                var page=new Layout(s.Fresh()).DrawShelves(net,pivot+shift,number,(columns+1)/2,borrow);
                                if(page!=null)drafts.Add(page);
                            }catch(InvalidDataException){}
                            catch(InvalidOperationException){}
                        }
                        alternatives.AddRange(drafts);
                        foreach(var page in drafts.OrderBy(p=>p.Short).ThenBy(p=>p.Pages[0].buildings.Length)
                            .ThenBy(p=>p.Pages[0].dragBoxSize_x).Take(2))
                            MeasureShelves(page,plan,s,limit,stop,ref best);
                    }
                }
            }
            if(best==null)return null;
            // A previous starter row may have a better independently fed
            // group. Keep it only when the measured result merits it.
            try{
                var prior=new Layout(s.Fresh()).FastStarter(plan,new ChainSheets(s.Facilities));
                MeasureShelves(prior,plan,s,limit,stop,ref best);
            }catch(InvalidDataException){}
            catch(InvalidOperationException){}
            if(best.Last>60||!best.Repeated||limit>0&&best.Parts>limit){
                var original=best;
                BalanceStart(plan,net,shelves,shortFeeds,target,minimum,limit,stop,ref best);
                if((limit<=0||original.Parts<=limit)&&(best.Last>original.Last||
                    original.Last<=90&&best.Fill>original.Fill+60))best=original;
            }
            if(shelves.Count>=5&&best.Last>90&&(limit<=0||best.Parts<=limit))
                SpreadShelves(plan,net,shelves,target,minimum,limit,stop,ref best);
            sheets.Balanced=true;
            // The two cheapest anchor placements need not be the narrowest.
            // Retain only smaller alternatives for the winning order to
            // check against its exact bill, input rates and refill times.
            var chosen=best.Sheet.Pages[0];
            sheets.ShelfAlternatives=alternatives.Where(d=>{
                var bp=d.Pages[0];
                return bp.buildings.Length<=best.Parts&&bp.dragBoxSize_x<=chosen.dragBoxSize_x&&
                    bp.dragBoxSize_y<=chosen.dragBoxSize_y&&bp.dragBoxSize_x*bp.dragBoxSize_y<best.Area&&
                    d.Bill.All(p=>best.Sheet.Bill.ContainsKey(p.Key)&&p.Value<=best.Sheet.Bill[p.Key]);
            }).OrderBy(d=>d.Pages[0].dragBoxSize_x*d.Pages[0].dragBoxSize_y)
              .ThenBy(d=>d.Pages[0].buildings.Length).Take(4).ToArray();
            return best.Sheet;
        }
    }
}
