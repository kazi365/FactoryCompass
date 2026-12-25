using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;

namespace FactoryCompass {
    internal sealed partial class Layout {
        readonly Stock s;
        static readonly int[] NoParameters=new int[0];
        readonly List<BlueprintBuilding> parts=new List<BlueprintBuilding>();
        readonly List<string> tips=new List<string>();
        public Layout(Stock stock){s=stock;}
        BlueprintBuilding Piece(int id,float x,float y,float yaw=0,float z=0) {
            int model=s.Model(id);
            if(model<=0) throw new InvalidOperationException("缺少模型 "+s.Name(id));
            var b=new BlueprintBuilding {index=parts.Count,areaIndex=0,localOffset_x=x,localOffset_x2=x,
                localOffset_y=y,localOffset_y2=y,localOffset_z=z,localOffset_z2=z,yaw=yaw,yaw2=yaw,
                itemId=(short)id,modelIndex=(short)model,tempInputObjIdx=-1,tempOutputObjIdx=-1,
                parameters=NoParameters,content=""};
            parts.Add(b);return b;
        }
        BlueprintBuilding Store(float x,float y,int product,bool receive,bool auto) {
            var box=Piece(s.Take(new[]{GameIds.SmallStorage}),x,y);
            bool internalItem=s.Intermediate!=null && s.Intermediate.Contains(product);
            int slots=internalItem?1:receive?5:2;
            box.parameters=new int[110];
            box.parameters[0]=30-slots;box.parameters[1]=9;
            for(int j=0;j<slots;++j) box.parameters[10+j]=product;
            if(auto) {
                var depot=Piece(s.Take(new[]{GameIds.Dispenser}),x,y,0,1.875f);
                depot.inputObj=box;depot.tempInputObjIdx=box.index;depot.inputFromSlot=13;
                depot.parameters=new int[128];depot.parameters[0]=internalItem?0:2;depot.parameters[1]=receive?2:1;
                depot.parameters[2]=150000;depot.parameters[3]=1;depot.filterId=product;
            }
            return box;
        }
        struct End {
            public BlueprintBuilding B; public float X,Y;public int Slot;
            public End(BlueprintBuilding b,int side,int shift) {
                B=b; bool lab=b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab;
                Slot=lab?(12-side*3+1-shift)%12:side*3+1+shift;
                float dx=side==1?1:side==3?-1:0,dy=side==0?1:side==2?-1:0;
                float depth=lab?1.83f : b.itemId==GameIds.SmallStorage ? .796f :
                    (b.itemId==GameIds.ArcSmelter || b.itemId==GameIds.PlaneSmelter || b.itemId==GameIds.NegentropySmelter) ? .80f : .875f;
                X=b.localOffset_x+depth*dx+.8f*shift*dy;
                Y=b.localOffset_y+depth*dy-.8f*shift*dx;
            }
            public End(BlueprintBuilding belt,float x) { B=belt; Slot=-1; X=x; Y=belt.localOffset_y; }
        }
        void Arm(End from,End to,int filter) {
            float x=to.X-from.X,y=to.Y-from.Y;
            double span=Math.Sqrt(x*x+y*y);
            if(span<.9 || span>3.48) throw new InvalidDataException("分拣器超出可用距离");
            float angle=Math.Abs(x)>Math.Abs(y)?(x>0?90:270):(y>0?0:180);
            var b=Piece(s.Take(Stock.Arms),from.X,from.Y,angle);
            b.localOffset_x2=to.X; b.localOffset_y2=to.Y;
            b.inputObj=from.B; b.tempInputObjIdx=from.B.index; b.inputFromSlot=from.Slot; b.inputToSlot=1;
            b.outputObj=to.B; b.tempOutputObjIdx=to.B.index; b.outputToSlot=to.Slot;
            b.filterId=filter;
            // DSP CheckBuildConditions discounts 0.3 cells before rounding
            // a building-to-building trip. In particular the staggered arc
            // furnace sockets are ~1.52 cells apart but take a one-cell trip.
            if(from.B.itemId==GameIds.ArcSmelter&&to.B.itemId==GameIds.ArcSmelter)span-=.3;
            b.parameters=new[]{Math.Min(3,Math.Max(1,(int)Math.Round(span)))};
        }
        BlueprintBuilding Machine(Request q,int x,int y) {
            int fixedId=q.FixedMachine,manual;
            if(s.MachineIds.TryGetValue(q.Product,out manual)&&Stock.Pools[q.Kind].Contains(manual))fixedId=manual;
            int id=fixedId>0 && s.Tier==0 ? s.Take(new[]{fixedId}) : s.Take(Stock.Pools[q.Kind],1,true);
            var b=Piece(id,x,y);
            b.recipeId=q.Recipe; b.parameters=q.Kind==2 ? new[]{1,s.Spray==2?1:0} : new[]{s.Spray==2?1:0};
            return b;
        }
        void DepotRow(Run row,int y) {
            int radius=row.Lab?5:4, x=radius+1;
            foreach(Request q in row.Items) {
                var m=Machine(q,x,y);
                int[] ports=new int[4];
                ports[2]=1; // one south-facing output
                int[] order={0,3,1,0,2,3};
                for(int j=0;j<q.Input.Length;j++) ++ports[order[j]];
                int[] used=new int[4];
                for(int j=-1;j<q.Input.Length;++j) {
                    int side=j<0?2:order[j];
                    int shift=ports[side]==1 ? 0 : (used[side]++==0 ? -1 : 1);
                    int dx=side==1?1:side==3?-1:0,dy=side==0?1:side==2?-1:0;
                    int id=j<0?q.Product:q.Input[j];
                    float step=s.Intermediate!=null?2f:1.5f;
                    var box=Store(x+dx*radius+dy*shift*step,y+dy*radius-dx*shift*step,id,j>=0,
                        s.Intermediate==null || j>=0 || s.SupplyOutputs);
                    var outer=new End(box,(side+2)%4,shift);
                    var inner=new End(m,side,shift);
                    if(j<0) Arm(inner,outer,id); else Arm(outer,inner,id);
                }
                int t=row.Lab?3:2;
                Piece(s.Take(new[]{GameIds.TeslaTower}),x+t,y-t);
                if(row.Lab) Piece(s.Take(new[]{GameIds.TeslaTower}),x-t,y+t);
                x+=row.Pitch;
            }
        }
        public void Place(Run row,int offset) {
            int pad=row.Lab?1:0;
            if(row.Bots) { DepotRow(row,offset+row.Height/2); return; }
            int y=offset+(row.Wide?5:4)+pad;
            int x0=3+pad;
            var lanes=row.Lanes.OrderByDescending(id=>row.Items.Sum(z=>{
                int n=Array.IndexOf(z.Input,id);return n<0?0:z.Qty[n];
            })).ToList();
            var tracks=new Dictionary<int,BlueprintBuilding[]>();
            var ends=new Dictionary<int,int[]>();
            int length=(row.Items.Count-1)*row.Pitch+3;
            int[] spaces={0,-1,1};
            for(int j=0;j<lanes.Count;j++) {
                int material=lanes[j],side=row.Wide && j%2==1?2:0,rank=row.Wide?j/2:j;
                int by=y+(side==0?1:-1)*(2+pad+rank);
                ends[material]=new[]{side,spaces[rank]};
                var line=new BlueprintBuilding[length]; tracks[material]=line;
                for(int n=0;n<length;++n) {
                    var belt=Piece(s.Take(Stock.Belts),x0-1+n,by,90);
                    belt.inputToSlot=belt.outputToSlot=1;
                    if(n==0) belt.parameters=new[]{material,0};
                    else {line[n-1].outputObj=belt;line[n-1].tempOutputObjIdx=belt.index;}
                    line[n]=belt;
                }
            }
            for(int j=0;j<row.Items.Count;j++) {
                var q=row.Items[j];int x=x0+j*row.Pitch;
                var m=Machine(q,x,y);
                foreach(int id in q.Input) {
                    int side=ends[id][0],shift=ends[id][1];
                    var port=new End(m,side,shift);
                    var belt=tracks[id][j*row.Pitch+1+(side==0?shift:-shift)];
                    Arm(new End(belt,port.X),port,id);
                }
                int direction=row.Wide?1:2;
                var box=Store(x+(row.Wide?4+pad:0),y-(row.Wide?0:4+pad),q.Product,false,false);
                Arm(new End(m,direction,0),new End(box,(direction+2)%4,0),q.Product);
                // Halfway to the box of a wide row. On the other side the
                // pole would touch the box of the machine before.
                Piece(s.Take(new[]{GameIds.TeslaTower}),x+2+pad,y-1);
            }
            tips.Add(string.Join("、",tracks.OrderByDescending(t=>t.Value[0].localOffset_y).Select(t=>s.Name(t.Key)).ToArray()));
        }
        public BlueprintData Finish(List<Request> requests,bool depot) {
            return FinishIds(requests.Select(q=>q.Product).Distinct().ToArray(),depot,requests.Count);
        }
        BlueprintData FinishIds(int[] ids,bool depot,int count){
            if(parts.Count==0)throw new InvalidOperationException("空白图纸");
            float lowX=float.PositiveInfinity,lowY=float.PositiveInfinity,highX=0,highY=0;
            foreach(var z in parts){
                lowX=Math.Min(lowX,z.localOffset_x);lowY=Math.Min(lowY,z.localOffset_y);
            }
            int minX=(int)Math.Floor(lowX),minY=(int)Math.Floor(lowY);
            foreach(var z in parts) {
                z.localOffset_x-=minX;z.localOffset_x2-=minX;z.localOffset_y-=minY;z.localOffset_y2-=minY;
                highX=Math.Max(highX,z.localOffset_x);highY=Math.Max(highY,z.localOffset_y);
            }
            int w=(int)Math.Ceiling(highX)+1,h=(int)Math.Ceiling(highY)+1;
            string title=(ids.Length>1?"建筑超市":"定制产线")+" "+s.Name(ids[0])+(ids.Length>1?"等"+ids.Length+"种":" ×"+count);
            var description=(depot?"原料箱设为需求，成品箱设为供应。请在外部设置对应供货，补充配送运输机。":"从左侧按带首图标进料。各排从下往上，排内从上往下  "+string.Join(" / ",tips.ToArray()))+
                "\n"+string.Join("、",ids.Select(s.Name).ToArray())+"。成品箱限两格，接通电网再启动。";
            if(description.Length>190) description=description.Substring(0,188)+"…";
            var data=new BlueprintData {time=DateTime.Now,gameVersion=s.Version,shortDesc=title,author="",externalFields="",customVersion="",desc=description,
                layout=(EIconLayout)(ids.Length>1?20:10),icon0=ids[0],icon1=ids.Length>1?ids[1]:0,cursorOffset_x=w/2,cursorOffset_y=h/2,
                dragBoxSize_x=w,dragBoxSize_y=h,cursorTargetArea=0,primaryAreaIdx=0,
                areas=new[]{new BlueprintArea {index=0,parentIndex=-1,tropicAnchor=0,areaSegments=200,width=w,height=h}},
                buildings=parts.ToArray()};
            Validate(data); return data;
        }
        static bool IsLab(BlueprintBuilding b) {
            return b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab;
        }
        static void CheckLab(BlueprintData data,BlueprintBuilding lab) {
            var below=lab.inputObj;
            if(lab.localOffset_z==0) {
                if(below!=null)throw new InvalidDataException("底层研究站堆叠连接无效");
                return;
            }
            if(below==null||below.index<0||below.index>=data.buildings.Length||data.buildings[below.index]!=below||
               below.itemId!=lab.itemId||below.recipeId!=lab.recipeId||lab.localOffset_z>3*(LayoutLimits.LabLevels-1)||
               lab.localOffset_z!=below.localOffset_z+3||lab.localOffset_x!=below.localOffset_x||lab.localOffset_y!=below.localOffset_y||
               lab.inputFromSlot!=15||lab.inputToSlot!=14)
                throw new InvalidDataException("研究站堆叠层高、配方或接口无效");
        }
        public static void Validate(BlueprintData data) {
            if(!data.isValid || data.buildings.Length==0 || data.areas[0].width<=0) throw new InvalidDataException("空白图纸");
            ValidateExits(data);
            ValidateTowers(data);
            var occupied=new HashSet<string>();var slots=new HashSet<long>();
            var tapsIn=new HashSet<int>();var tapsOut=new HashSet<int>();
            var pickups=new Dictionary<long,bool>();
            var space=new BeltSpace(data.buildings.Length);
            foreach(var b in data.buildings) {
                if(b.index<0||b.index>=data.buildings.Length||data.buildings[b.index]!=b || b.localOffset_x<0||b.localOffset_y<0 ||
                    !(b.localOffset_x<data.dragBoxSize_x && b.localOffset_y<data.dragBoxSize_y && b.localOffset_z>=0) ||
                    float.IsInfinity(b.localOffset_z)) throw new InvalidDataException("建筑越界");
                if(Stock.IsBelt(b.itemId)) {
                    space.Check(b);
                } else if(Stock.IsArm((int)b.itemId)) {
                    if(b.inputObj==null || b.outputObj==null || b.inputObj==b.outputObj) throw new InvalidDataException("分拣器连接不完整");
                    if(IsLab(b.inputObj)&&b.inputObj.localOffset_z>0||IsLab(b.outputObj)&&b.outputObj.localOffset_z>0)
                        throw new InvalidDataException("分拣器只能连接底层研究站");
                    CheckSorter(b);
                    CheckPickupPath(b,pickups);
                    if(Stock.IsBelt(b.inputObj.itemId)) tapsIn.Add(b.inputObj.index);
                    if(Stock.IsBelt(b.outputObj.itemId)) tapsOut.Add(b.outputObj.index);
                    if((b.inputFromSlot>=0 && !slots.Add(((long)b.inputObj.index<<32)|(uint)b.inputFromSlot)) ||
                        (b.outputToSlot>=0 && !slots.Add(((long)b.outputObj.index<<32)|(uint)b.outputToSlot))) throw new InvalidDataException("分拣端口冲突");
                } else if(!occupied.Add(b.localOffset_x+"/"+b.localOffset_y+"/"+b.localOffset_z)) {
                    throw new InvalidDataException("建筑位置冲突 "+b.itemId+" @"+b.localOffset_x+","+b.localOffset_y);
                } else if(b.itemId==GameIds.SprayCoater) {
                    if(!data.buildings.Any(z=>z.localOffset_x==b.localOffset_x&&z.localOffset_y==b.localOffset_y&&z.localOffset_z==b.localOffset_z&&Stock.IsBelt(z.itemId)))
                        throw new InvalidDataException("喷涂机下方缺少传送带");
                } else {
                    space.Body(b);
                    if(IsLab(b))CheckLab(data,b);
                    else if(b.itemId==GameIds.Dispenser) {
                        if(b.inputObj==null||b.inputObj.itemId!=GameIds.SmallStorage||b.inputObj.parameters==null||
                            b.inputObj.parameters.Length<=10||b.inputObj.parameters[10]!=b.filterId||
                            b.localOffset_x!=b.inputObj.localOffset_x||b.localOffset_y!=b.inputObj.localOffset_y)
                            throw new InvalidDataException("配送器货物或安装位置不符");
                    } else if(b.localOffset_z>.1f&&(b.inputObj==null||b.itemId!=b.inputObj.itemId||
                        b.inputObj.localOffset_z>=b.localOffset_z||b.localOffset_x!=b.inputObj.localOffset_x||
                        b.localOffset_y!=b.inputObj.localOffset_y))throw new InvalidDataException("堆叠缺少下层");
                }
            }
            if(tapsIn.Overlaps(tapsOut)) throw new InvalidDataException("相向分拣器共用同一带格");
        }
    }
}
