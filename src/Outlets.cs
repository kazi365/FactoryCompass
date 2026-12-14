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
            public BlueprintBuilding Tail;public int Item;public double Rate;
            public int X{get{return (int)Tail.localOffset_x;}}
            public int Y{get{return (int)Tail.localOffset_y;}}
        }
        readonly List<ExitLane> products=new List<ExitLane>();
        const int Splitter=GameIds.Splitter,Piler=GameIds.Piler;
        static bool Junction(int id){return id==Splitter||id==Piler;}
        static readonly int[] AxisX={0,1,0,-1},AxisY={1,0,-1,0};
        // Normal flat splitter (N,E,S,W). Piler faces east, with its low input to the west.
        // The belt owns the connection. Its short port segment is distinct from the first grid cell.
        BlueprintBuilding Port(BlueprintBuilding node,int direction,BlueprintBuilding last=null){
            int dx=AxisX[direction],dy=AxisY[direction];
            int x=(int)node.localOffset_x,y=(int)node.localOffset_y;
            int slot=node.itemId==Piler?(last==null?0:1):direction;
            float yaw=((direction+(last==null?0:2))%4)*90;
            var stub=Piece(s.Take(Stock.Belts),x+dx*.199f,y+dy*.199f,yaw);
            stub.inputToSlot=1;
            if(last!=null){
                if(last.outputObj!=null||last.localOffset_x!=x+dx||last.localOffset_y!=y+dy)throw new InvalidDataException("进带端口不匹配");
                last.yaw=last.yaw2=yaw;last.outputObj=stub;last.outputToSlot=1;last.tempOutputObjIdx=stub.index;
                stub.outputObj=node;stub.outputToSlot=slot;stub.tempOutputObjIdx=node.index;
                return stub;
            }
            stub.inputObj=node;stub.inputFromSlot=slot;stub.tempInputObjIdx=node.index;
            var first=FeedCell(null,x+dx,y+dy);
            first.yaw=first.yaw2=yaw;stub.outputObj=first;stub.outputToSlot=1;stub.tempOutputObjIdx=first.index;
            return first;
        }
        BlueprintBuilding JunctionAt(int id,int x,int y){
            var unit=Piece(s.Take(new[]{id}),x,y,id==Piler?90:0);
            if(id==Splitter){unit.modelIndex=38;unit.parameters=new int[6];one.Splitters++;}
            else one.Pilers++;
            return unit;
        }
        void SendOut(BlueprintBuilding last,int id,double rate){
            last.parameters=new[]{id,(int)Math.Ceiling(rate-1e-7)};
            one.Discharge.Add(last.index,id);
        }
        void Divide(ExitLane lane){
            int x=lane.X+2,y=lane.Y;
            var unit=JunctionAt(Splitter,x,y);
            Port(unit,3,FeedCell(lane.Tail,x-1,y));
            var straight=Port(unit,1);
            var side=FeedCell(Port(unit,0),x,y+2);
            for(int k=1;k<=3;k++){
                if(k>1)straight=FeedCell(straight,x+k,y);
                side=FeedCell(side,x+k,y+2);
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
        void Combine(ExitLane hi,ExitLane lo){
            if(hi.Item!=lo.Item||hi.X!=lo.X||hi.Y-lo.Y<4)throw new InvalidOperationException("相邻出带间距不足，请改用直出");
            int x=hi.X+6,y=lo.Y+(hi.Y-lo.Y)/2;
            var merge=JunctionAt(Splitter,x,y);
            foreach(var lane in new[]{hi,lo}){
                var tail=StackLane(lane);
                for(int k=lane.X+5;k<=x;k++)tail=FeedCell(tail,k,lane.Y);
                int step=lane==hi?-1:1;
                for(int j=lane.Y+step;j!=y;j+=step)tail=FeedCell(tail,x,j);
                Port(merge,step<0?0:2,tail);
            }
            var end=FeedCell(Port(merge,1),x+2,y);
            SendOut(FeedCell(end,x+3,y),hi.Item,hi.Rate+lo.Rate);
        }
        void Outlets(){
            one.RawOutlets=products.Count;
            foreach(var group in products.GroupBy(p=>p.Item)){
                var lanes=group.OrderByDescending(p=>p.Y).ToArray();
                for(int i=0;i<lanes.Length;i++){
                    var lane=lanes[i];
                    if(s.Outlet==1){Divide(lane);continue;}
                    bool pair=i+1<lanes.Length;
                    bool auto=s.Outlet==3&&pair&&lane.Rate>=bandwidth-.001&&lanes[i+1].Rate>=bandwidth-.001&&
                        s.Unlocked(Piler)&&s.Unlocked(Splitter)&&(!s.InGame||s.Left(Piler)>=2&&s.Left(Splitter)>=1);
                    if((s.Outlet==2||auto)&&pair){Combine(lane,lanes[++i]);continue;}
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
                int rotation=((int)Math.Round(m.yaw/90)+4)%4;
                int dir=(rotation+(m.itemId==Splitter?slot:input?2:0))%4;
                if(!Stock.Belts.Contains(b.itemId)||slot<0||slot>3||!ports[m.index].Add(slot)||
                    Math.Abs(b.localOffset_x-m.localOffset_x-.199f*AxisX[dir])>.04f||
                    Math.Abs(b.localOffset_y-m.localOffset_y-.199f*AxisY[dir])>.04f||
                    m.itemId==Piler&&slot!=(input?1:0))throw new InvalidDataException("集装机或分流器端口冲突");
                if(input)ins.Add(m.index);else outs.Add(m.index);
            }
            foreach(var m in machines.Values)
                if(ports[m.index].Count!=(m.itemId==Piler?2:3)||!ins.Contains(m.index)||!outs.Contains(m.index))
                    throw new InvalidDataException("集装机或分流器缺少进出带");
        }
    }
}
