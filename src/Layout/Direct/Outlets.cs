using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        public int Splitters,Pilers,RawOutlets;
        public string OutfeedName {
            get {return Pilers>0?(Discharge.Count<RawOutlets?"集装合流":"单带集装"):Splitters>0?"双路分流":"直出";}
        }
    }
    internal sealed partial class Layout {
        sealed class ExitLane {
            public BlueprintBuilding Tail;public int Item;public double Rate,Peak;
            public double Load {get{return Math.Max(Rate,Peak);}}
            public int X{get{return (int)Tail.localOffset_x;}}
            public int Y{get{return (int)Tail.localOffset_y;}}
        }
        readonly List<ExitLane> products=new List<ExitLane>();
        const int Splitter=GameIds.Splitter,Piler=GameIds.Piler,Tank=GameIds.StorageTank;
        static bool Junction(int id){return id==Splitter||id==Piler||id==Tank;}
        // Where a belt ends at the device, and its first cell outside, in cells
        // from the middle. The ports of a tank are 1.4 m out, on a body of 4.5 m.
        static float PortReach(int id){return id==Tank?1.114f:.199f;}
        static int PortCell(int id){return id==Tank?2:1;}
        static readonly int[] AxisX={0,1,0,-1},AxisY={1,0,-1,0};
        // Normal flat splitter (N,E,S,W). Piler faces east, with its low input to the west.
        // The belt owns the connection. Its short port segment is distinct from the first grid cell.
        BlueprintBuilding Port(BlueprintBuilding node,int direction,BlueprintBuilding last=null,int level=0){
            int dx=AxisX[direction],dy=AxisY[direction];
            int x=(int)node.localOffset_x,y=(int)node.localOffset_y,cell=PortCell(node.itemId);
            float reach=PortReach(node.itemId);
            int slot=node.itemId==Piler?(last==null?0:1):node.itemId==Tank?direction:0;
            if(node.itemId==Splitter){
                while(slot<4&&(PortFace(node,slot)!=direction||PortLevel(node,slot)!=level))slot++;
                if(slot==4)throw new InvalidDataException("分流器没有对应方向或高度的端口");
            }
            float yaw=((direction+(last==null?0:2))%4)*90;
            var stub=Piece(s.Take(Stock.Belts),x+dx*reach,y+dy*reach,yaw,level);
            stub.inputToSlot=1;
            if(last!=null){
                if(last.outputObj!=null||last.localOffset_x!=x+dx*cell||last.localOffset_y!=y+dy*cell||last.localOffset_z!=level)throw new InvalidDataException("进带端口不匹配");
                last.yaw=last.yaw2=yaw;last.outputObj=stub;last.outputToSlot=1;last.tempOutputObjIdx=stub.index;
                stub.outputObj=node;stub.outputToSlot=slot;stub.tempOutputObjIdx=node.index;
                return stub;
            }
            stub.inputObj=node;stub.inputFromSlot=slot;stub.tempInputObjIdx=node.index;
            var first=FeedCell(null,x+dx*cell,y+dy*cell,level);
            first.yaw=first.yaw2=yaw;stub.outputObj=first;stub.outputToSlot=1;stub.tempOutputObjIdx=first.index;
            return first;
        }
        BlueprintBuilding JunctionAt(int id,int x,int y){
            var unit=Piece(s.Take(new[]{id}),x,y,id==Piler?90:0);
            if(id==Splitter){unit.modelIndex=FlatSplit;unit.parameters=new int[6];one.Splitters++;}
            else if(id==Piler)one.Pilers++;
            return unit;
        }
        void SendOut(BlueprintBuilding last,int id,double rate){
            last.parameters=new[]{id,(int)Math.Ceiling(rate-1e-7)};
            one.Discharge.Add(last.index,id);
        }
        void Divide(ExitLane lane){
            int x=lane.X+2,y=lane.Y;
            var unit=JunctionAt(Splitter,x,y);
            // Two free eastbound exits can share the same footprint. A tower
            // still needs two different ground approaches.
            bool vertical=ElevatedPorts&&s.Dock==0;
            if(vertical){
                unit.modelIndex=ParallelSplit;
                unit.yaw=unit.yaw2=90;
            }
            Port(unit,3,FeedCell(lane.Tail,x-1,y));
            var straight=Port(unit,1);
            var side=vertical?Port(unit,1,null,1):FeedCell(Port(unit,0),x,y+2);
            for(int k=1;k<=3;k++){
                if(k>1)straight=FeedCell(straight,x+k,y);
                if(!vertical||k>1)side=FeedCell(side,x+k,vertical?y:y+2,vertical?1:0);
            }
            SendOut(straight,lane.Item,lane.Rate/2);SendOut(side,lane.Item,lane.Rate/2);
        }
        BlueprintBuilding StackLane(ExitLane lane){
            int x=lane.X+2,y=lane.Y;
            var unit=JunctionAt(Piler,x,y);
            Port(unit,3,FeedCell(lane.Tail,x-1,y));
            var link=Port(unit,1);
            return FeedCell(link,x+2,y);
        }
        ExitLane Merge(ExitLane hi,ExitLane lo,bool dock){
            if(hi.Item!=lo.Item||hi.X!=lo.X||hi.Y-lo.Y<4)throw new InvalidOperationException("相邻出带间距不足，请改用直出");
            int x=hi.X+(dock?4:6),y=lo.Y+(hi.Y-lo.Y)/2;
            var merge=JunctionAt(Splitter,x,y);
            foreach(var lane in new[]{hi,lo}){
                var tail=StackLane(lane);
                for(int k=lane.X+5;k<=x;k++)tail=FeedCell(tail,k,lane.Y);
                int step=lane==hi?-1:1;
                for(int j=lane.Y+step;j!=y;j+=step)tail=FeedCell(tail,x,j);
                Port(merge,step<0?0:2,tail);
            }
            var end=Port(merge,1);
            if(!dock)end=FeedCell(FeedCell(end,x+2,y),x+3,y);
            return new ExitLane{Tail=end,Item=hi.Item,Rate=hi.Rate+lo.Rate};
        }
        // The last belt feeds a dedicated store. Registering a second free
        // exit in Discharge would let trial flow bypass the storage arm.
        void MallStores(){
            foreach(var lane in products){
                var box=Store(lane.X+2,lane.Y,lane.Item,false,false);
                Arm(new End(lane.Tail,lane.X),new End(box,3,0),lane.Item);
                if(ArmTransport.Rate(s,parts.Last())+.001<lane.Rate)
                    one.Constraints.Add(s.Name(lane.Item)+" 的入箱分拣速度不足");
            }
        }
        void Outlets(){
            one.RawOutlets=products.Count;
            foreach(var group in products.GroupBy(p=>p.Item)){
                var lanes=group.OrderByDescending(p=>p.Y).ToArray();
                for(int i=0;i<lanes.Length;i++){
                    var lane=lanes[i];
                    if(s.Outlet==1){Divide(lane);continue;}
                    // Check each two-way merge before forming a four-stack.
                    // Rejecting a saturated pair preserves both outlet belts.
                    bool pair=i+1<lanes.Length&&lane.Load+lanes[i+1].Load<=1.8*bandwidth+1e-7;
                    bool auto=s.Outlet==3&&pair&&lane.Rate>bandwidth*.5&&lanes[i+1].Rate>bandwidth*.5&&
                        s.Unlocked(Piler)&&s.Unlocked(Splitter)&&(!s.InGame||s.Left(Piler)>=2&&s.Left(Splitter)>=1);
                    if((s.Outlet==2||auto)&&pair){
                        bool dock=s.Dock!=0&&s.DockSide!=1;
                        bool four=dock&&i+3<lanes.Length&&s.Unlocked(Piler)&&s.Unlocked(Splitter)&&
                            lanes[i+2].Load+lanes[i+3].Load<=1.8*bandwidth+1e-7&&
                            lanes.Skip(i).Take(4).All(t=>t.Rate>bandwidth*.5)&&
                            (!s.InGame||s.Left(Piler)>=6&&s.Left(Splitter)>=3);
                        var merged=Merge(lane,lanes[++i],dock);
                        if(four){
                            var other=Merge(lanes[i+1],lanes[i+2],true);i+=2;
                            merged=Merge(merged,other,true);
                        }
                        SendOut(merged.Tail,lane.Item,merged.Rate);
                        continue;
                    }
                    if(s.Outlet==2&&lanes.Length==1){SendOut(StackLane(lane),lane.Item,lane.Rate);continue;}
                    SendOut(lane.Tail,lane.Item,lane.Rate);
                }
            }
        }
        static void ValidateExits(BlueprintData data){
            var machines=data.buildings.Where(x=>Junction(x.itemId)).ToDictionary(x=>x.index);
            if(machines.Count==0)return;
            var ports=machines.ToDictionary(x=>x.Key,x=>new HashSet<int>());
            var ins=new HashSet<int>();var outs=new HashSet<int>();
            foreach(var b in data.buildings){
                bool input=b.outputObj!=null&&Junction(b.outputObj.itemId);
                var m=input?b.outputObj:b.inputObj;
                if(m==null||!Junction(m.itemId))continue;
                int slot=input?b.outputToSlot:b.inputFromSlot;
                int dir=PortFace(m,slot);
                if(!Stock.Belts.Contains(b.itemId)||slot<0||slot>3||!ports[m.index].Add(slot)||
                    Math.Abs(b.localOffset_z-m.localOffset_z-PortLevel(m,slot))>.001f||
                    Math.Abs(b.localOffset_x-m.localOffset_x-PortReach(m.itemId)*AxisX[dir])>.04f||
                    Math.Abs(b.localOffset_y-m.localOffset_y-PortReach(m.itemId)*AxisY[dir])>.04f||
                    m.itemId==Piler&&slot!=(input?1:0))throw new InvalidDataException("集装机或分流器端口冲突");
                if(input)ins.Add(m.index);else outs.Add(m.index);
            }
            // A port owns the adjacent cell at its own elevation even if
            // unused. A through belt one half-level away still clips it.
            var clearance=new Dictionary<int,int>();
            foreach(var m in machines.Values){
                if(ports[m.index].Count!=(m.itemId==Splitter?3:2)||!ins.Contains(m.index)||!outs.Contains(m.index))
                    throw new InvalidDataException("集装机或分流器缺少进出带");
                if(m.itemId!=Splitter)continue;
                for(int slot=0;slot<4;slot++){
                    if(ports[m.index].Contains(slot))continue;
                    int dir=PortFace(m,slot),mask;
                    int key=GridKey((int)m.localOffset_x+AxisX[dir],(int)m.localOffset_y+AxisY[dir]);
                    clearance.TryGetValue(key,out mask);
                    clearance[key]=mask|(7<<(2*PortLevel(m,slot)));
                }
            }
            if(clearance.Count>0)foreach(var b in data.buildings){
                if(b.localOffset_z>1.501f||!Stock.Belts.Contains(b.itemId))continue;
                var n=b.outputObj;
                int steps=n!=null&&Stock.Belts.Contains(n.itemId)&&
                    Math.Max(Math.Abs(b.localOffset_x-n.localOffset_x),Math.Abs(b.localOffset_y-n.localOffset_y))>1.001f?3:1;
                for(int i=0;i<steps;i++){
                    float x=i==0?b.localOffset_x:b.localOffset_x+(n.localOffset_x-b.localOffset_x)*i/steps;
                    float y=i==0?b.localOffset_y:b.localOffset_y+(n.localOffset_y-b.localOffset_y)*i/steps;
                    int mask;
                    if(x!=(int)x||y!=(int)y||!clearance.TryGetValue(GridKey((int)x,(int)y),out mask))continue;
                    if((mask&(2<<(int)Math.Round(2*b.localOffset_z)))!=0)
                    throw new InvalidDataException("传送带占用分流器空口");
                }
            }
        }
    }
}
