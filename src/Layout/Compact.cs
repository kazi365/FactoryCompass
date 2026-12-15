using System;
using System.Linq;
using System.Collections.Generic;
namespace FactoryCompass {
    internal sealed partial class Layout {
        // The glass furnace feeds the lab directly at the west end. A second
        // furnace at the east end feeds prisms and then plasma exciters.
        // A tower that is itself ordered has a separate output for storage.
        SupplyChain shopPlan;
        bool nearCoils;
        internal Draft StarterShop(SupplyChain plan,bool coilPriority){
            nearCoils=coilPriority;
            var jobs=plan.Steps.Where(n=>n.IsFinal).SelectMany(n=>n.Machines).ToList();
            if(jobs.Count==0||jobs.Count>15||jobs.Any(q=>q.Kind!=0))return null;
            var wireless=jobs.Where(q=>q.Product==GameIds.WirelessTower).ToList();
            var labs=jobs.Where(q=>q.Input.Contains(GameIds.Glass)).ToList();
            if(wireless.Count+labs.Count==0||wireless.Count>1||labs.Count>1)return null;
            var allowed=new HashSet<int>{Iron,Brick(s),Board,Coil,Gear,GameIds.Glass};
            if(jobs.Except(wireless).Any(q=>!q.Input.Contains(Iron)||q.Input.Any(id=>!allowed.Contains(id))))return null;
            if(labs.Any(q=>q.Product!=GameIds.MatrixLab||q.Recipe!=10))return null;
            if(!ShopRecipe(plan,GameIds.Glass,57,Stone))return null;
            if(wireless.Count>0&&(!ShopRecipe(plan,GameIds.WirelessTower,13,GameIds.TeslaTower,GameIds.PlasmaExciter)||
                !ShopRecipe(plan,GameIds.TeslaTower,8,Iron,Coil)||!ShopRecipe(plan,GameIds.PlasmaExciter,12,Coil,GameIds.Prism)||
                !ShopRecipe(plan,GameIds.Prism,11,GameIds.Glass)))return null;
            if(plan.Active.Any(n=>n.Import>1e-7&&n.Id!=Stone&&n.Id!=IronOre&&n.Id!=CopperOre))return null;
            foreach(int key in new[]{1,2,3,4,5,6,50}){
                if(plan.Steps.Any(n=>n.Recipe.Id==key)&&!s.Prep.ContainsKey(key))return null;
            }
            shopPlan=plan;
            var record=new StripInfo{Form=1,Ore=true,Orders=jobs};
            var bp=Strip(jobs,record);
            if(bp==null)return null;
            var draft=new Draft{Bill=s.Used,Short=s.Miss};
            draft.Pages.Add(bp);draft.Delivery.Add(false);draft.Strips.Add(record);
            return draft;
        }
        static bool ShopRecipe(SupplyChain plan,int id,int recipe,params int[] inputs){
            Need n;
            return plan.Nodes.TryGetValue(id,out n)&&n.Recipe!=null&&n.Recipe.Id==recipe&&
                n.Recipe.In.SequenceEqual(inputs)&&n.Machines.Count>0;
        }
        BlueprintBuilding ShopMachine(int id,int x,int y){
            return Machine(shopPlan.Nodes[id].Machines[0],x,y);
        }
        void WirelessEnd(Request order,int x,Track iron,Track coils){
            var post=ShopMachine(GameIds.TeslaTower,x,0);
            iron.Load(post,0);coils.Load(post,0,1);
            var exciter=ShopMachine(GameIds.PlasmaExciter,x+4,0);
            coils.Load(exciter,0,1);
            var prism=ShopMachine(GameIds.Prism,x+8,0);
            var glass=ShopMachine(GameIds.Glass,x+12,0);
            var entry=FeedCell(null,x+15,0);
            entry.parameters=new[]{Stone,0};
            var last=FeedCell(entry,x+14,0);
            Arm(new End(last,x+14),new End(glass,1,0),Stone);
            Arm(new End(glass,3,0),new End(prism,1,0),GameIds.Glass);
            Arm(new End(prism,3,0),new End(exciter,1,0),GameIds.Prism);
            var tower=Machine(order,x+4,-4);
            Arm(new End(exciter,2,0),new End(tower,0,0),GameIds.PlasmaExciter);
            var posts=new Track(GameIds.TeslaTower,-2);
            posts.Supply(post,2);posts.Load(tower,0,-1);Wire(posts,x,x+3);
            Output(tower,order,2,4);
        }
        // Share the middle channel between two independent runs: boards enter
        // from the left, gears from the right. The joint machine uses both slots.
        internal static List<Request> Bridge(List<Request> orders,Stock s) {
            int brick=Brick(s);
            if(orders.Count<6 || orders.Count>8 || !orders.All(o=>o.Input.Contains(Iron)))return null;
            var used=orders.SelectMany(q=>q.Input).Distinct().ToArray();
            if(!new[]{brick,Gear,Board,Coil}.All(used.Contains))return null;
            var jobs=orders.OrderByDescending(q=>q.Input.Contains(brick)).ThenBy(q=>q.Input.Contains(brick)?q.Input.Length:0).ThenByDescending(q=>q.Input.Contains(Board))
                .ThenByDescending(q=>q.Input.Contains(Coil)).ThenByDescending(q=>q.Input.Contains(Gear)).ThenBy(q=>q.Product).ToList();
            var mid=jobs.FirstOrDefault(q=>q.Input.Contains(Board)&&q.Input.Contains(Gear)&&!q.Input.Contains(Coil));
            if(mid==null)return null;
            jobs.Remove(mid);
            var begin=jobs.Where(q=>!q.Input.Contains(Gear)).Take(3).ToList();
            if(begin.Count<3)return null;
            foreach(var p in begin)jobs.Remove(p);
            if(jobs.Any(q=>q.Input.Contains(Board)))return null;
            begin.Add(mid);begin.AddRange(jobs);return begin;
        }
        void BridgeRow(List<Request> jobs,StripInfo info) {
            info.Orders=jobs;
            info.Feeds=new[]{CopperOre,IronOre,Stone};
            var copper=new Track(CopperOre,9);var ore=new Track(IronOre,8);
            var stone=new Track(Stone,2);
            var iron=new Track(Iron,4);var boards=new Track(Board,3);var gears=new Track(Gear,3);
            var coils=new Track(Coil,2);var bricks=new Track(Brick(s),-2);
            var kiln=Machine(s.Prep[4],-4,0);
            stone.Load(kiln,0);
            for(int i=0;i<jobs.Count;i++) {
                int x=i*4;
                var job=jobs[i];var m=Machine(job,x,0);
                iron.Load(m,0);
                if(job.Input.Contains(Board))boards.Load(m,0,i==3?-1:1);
                if(job.Input.Contains(Gear))gears.Load(m,0,1);
                if(job.Input.Contains(Coil))coils.Load(m,0,-1);
                if(job.Input.Contains(bricks.Item)) {
                    if(i==0)Arm(new End(kiln,1,0),new End(m,3,0),bricks.Item);
                    else bricks.Load(m,2,1);
                }
                Output(m,job,2,4);
            }
            if(bricks.To.Count>0){bricks.Supply(kiln,2);Wire(bricks,-4,bricks.To.Max(t=>t.X));}
            var a=Machine(s.Prep[1],-5,6);var b=Machine(s.Prep[1],-2,6);
            var pcb=Machine(s.Prep[50],2,6);var cu=Machine(s.Prep[3],6,6);
            var coil=Machine(s.Prep[6],10,6);var magnet=Machine(s.Prep[2],14,6);
            var c=Machine(s.Prep[1],17,6);var d=Machine(s.Prep[1],20,6);
            var wheel=Machine(s.Prep[5],23,6);var supply=Machine(s.Prep[1],27,6);
            if(!info.Delivery)ore.Load(a,0);
            foreach(var unit in new[]{b,c,d,magnet,supply})ore.Load(unit,0);
            copper.Load(cu,0);
            Arm(new End(supply,3,0),new End(wheel,1,0),Iron);
            Arm(new End(cu,3,0),new End(pcb,1,0),Copper);
            Arm(new End(cu,1,0),new End(coil,3,0),Copper);
            Arm(new End(magnet,3,0),new End(coil,1,0),Magnet);
            iron.Load(pcb,2);
            var left=new Track(Iron,4);var mid=new Track(Iron,4);var right=new Track(Iron,4);
            left.To=iron.To.Where(p=>p.X<=8).ToList();
            mid.To=iron.To.Where(p=>p.X==12 || p.X==16).ToList();
            right.To=iron.To.Where(p=>p.X>=20).ToList();
            left.Supply(a,2);left.Supply(b,2);
            Wire(left,-5,8);
            mid.Supply(c,2);Wire(mid,17,12);
            right.Supply(d,2,1);Wire(right,19,right.To.Max(t=>t.X));
            Branch(boards,pcb);Branch(gears,wheel);Branch(coils,coil);
            Intake(ore,info.Delivery?-9:-5,info.Delivery,6);
            if(info.Delivery)Arm(new End(ore.From[0].Port.B,1,0),new End(a,3,0),IronOre);
            Intake(copper,info.Delivery?-13:-5,info.Delivery,6);
            Intake(stone,info.Delivery?-8:-5,info.Delivery,0);
        }

        sealed class Split {
            public List<Request> Lower,Upper;
            public int[] Common,South,North;
        }
        static int Pop(int mask){int c=0;while(mask!=0){mask&=mask-1;c++;}return c;}
        // Partition materials, rather than enumerating all possible machine orders.
        // Each ingredient belongs to exactly one belt. Any recipe that needs both
        // outer runs makes that partition infeasible; no duplicate input is made.
        static Split Pair(List<Request> jobs) {
            if(jobs.Count<2)return null;
            var mats=Materials(jobs);int n=mats.Length;
            if(n>5)return null;
            int full=(1<<n)-1;
            var masks=jobs.Select(q=>q.Input.Sum(x=>1<<Array.IndexOf(mats,x))).ToArray();
            Split best=null;int score=int.MaxValue;
            for(int common=1;common<=full;common++){
                if(Pop(common)>3)continue;
                int rest=full^common;
                for(int a=rest;;a=(a-1)&rest){
                    int b=rest^a;
                    if(a<b)break;
                    if(Pop(a)<=2 && Pop(b)<=2){
                        int sa=0,sb=0,free=0;
                        for(int i=0;i<masks.Length;i++){
                            int q=masks[i];if((q&a)!=0&&(q&b)!=0){free=-1;break;}
                            if((q&a)!=0)sa++;else if((q&b)!=0)sb++;else free++;
                        }
                        if(free>=0 && sa<jobs.Count && sb<jobs.Count){
                            int max=Math.Max(Math.Max(sa,sb),(jobs.Count+1)/2);
                            int covered=0, demand=0;
                            for(int i=0;i<n;i++)if((common&(1<<i))!=0){
                                covered+=n-i;
                                for(int j=0;j<masks.Length;j++)if((masks[j]&(1<<i))!=0)demand++;
                            }
                            int height=Pop(common)+4+Math.Max(4,3+Pop(a))+Math.Max(4,3+Pop(b));
                            int value=(max*4-2)*height*1000-100*demand-covered;
                            if(value<score){
                                var lo=new List<Request>();var hi=new List<Request>();var flexible=new List<Request>();
                                for(int i=0;i<jobs.Count;i++)
                                    ((masks[i]&a)!=0?lo:(masks[i]&b)!=0?hi:flexible).Add(jobs[i]);
                                foreach(var q in flexible.OrderByDescending(u=>u.Input.Length).ThenBy(u=>u.Product))
                                    (lo.Count<=hi.Count?lo:hi).Add(q);
                                if(hi.Count!=0 && lo.Count!=0){
                                    best=new Split{Lower=lo,Upper=hi,Common=mats.Where((v,i)=>(common&(1<<i))!=0).ToArray(),
                                        South=mats.Where((v,i)=>(a&(1<<i))!=0).ToArray(),North=mats.Where((v,i)=>(b&(1<<i))!=0).ToArray()};
                                    score=value;
                                }
                            }
                        }
                    }
                    if(a==0)break;
                }
            }
            return best;
        }
        void TwoSides(Split split,StripInfo info) {
            var bus=new List<Track>();
            int h=split.Common.Length+3;
            if(s.Intermediate!=null && split.Common.Length>1) {
                Func<List<Request>,int,int> peak=(group,id)=>group.Max(q=>{
                    int pos=Array.IndexOf(q.Input,id);return pos<0?0:q.Qty[pos];
                });
                split.Common=split.Common.OrderByDescending(id=>peak(split.Lower,id)-peak(split.Upper,id)).ToArray();
            }
            for(int i=0;i<split.Common.Length;i++)bus.Add(new Track(split.Common[i],2+i));
            for(int i=0;i<split.South.Length;i++)bus.Add(new Track(split.South[i],-2-i));
            for(int i=0;i<split.North.Length;i++)bus.Add(new Track(split.North[i],h+2+i));
            info.Orders=new List<Request>();
            foreach(bool upper in new[]{false,true}){
                var group=upper?split.Upper:split.Lower;
                var sorted=OrderComponents(group,Materials(group),4);
                int outer=upper?split.North.Length:split.South.Length;
                int x=upper?2:0;
                foreach(var q in sorted) {
                    var m=Machine(q,x,upper?h:0);
                    foreach(var t in bus)if(q.Input.Contains(t.Item)){
                        bool middle=t.Y>0&&t.Y<h;
                        int shift=middle?(t.Y==2?0:t.Y==3?-1:1):(t.Y==-2 || t.Y==h+2?-1:1);
                        int side=t.Y>m.localOffset_y?0:2;
                        t.Load(m,side,side==0?shift:-shift);
                    }
                    Output(m,q,upper?0:2,Math.Max(4,3+outer),outer==0);
                    x+=4;
                }
                info.Orders.AddRange(sorted);
            }
            var positions=new Dictionary<int,int>();
            foreach(var t in bus){
                int cy=t.Y<0?-5:t.Y>h?h+5:t.Y<=h/2?0:h;
                int count;positions.TryGetValue(cy,out count);positions[cy]=count+1;
                Intake(t,info.Delivery?-4-4*count:-1,info.Delivery,cy);
            }
            info.Feeds=bus.OrderByDescending(b=>b.Y).Select(b=>b.Item).ToArray();
        }
        // Fixed pitch and a shared end tile let two modules overlap by one column.
        void Through(List<Request> jobs, StripInfo info){
            var fixedLanes=new[]{Board,Gear,Iron,Coil,GameIds.StoneBrick};
            if(jobs.Any(q=>q.Input.Any(i=>!fixedLanes.Contains(i))))throw new InvalidOperationException("续接只支持铁块、石材、齿轮、电路板和磁线圈。请换「优选」。");
            int[] y={4,3,2,-2,-3};int[] shift={1,-1,0,1,-1};
            var lanes=fixedLanes.Select((v,i)=>new Track(v,y[i])).ToArray();
            for(int i=0;i<jobs.Count;i++){
                var q=jobs[i];var m=Machine(q,4*i,0);
                for(int j=0;j<5;j++)if(q.Input.Contains(fixedLanes[j]))lanes[j].Load(m,y[j]>0?0:2,shift[j]);
                Output(m,q,2,5);
            }
            foreach(var t in lanes)Wire(t,-2,4*jobs.Count-2,true);
            info.Feeds=fixedLanes;info.Orders=new List<Request>(jobs);
        }
    }
}
