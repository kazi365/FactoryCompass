using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
namespace FactoryCompass {
    internal sealed partial class Layout {
        internal static bool Tower(int id){return id==GameIds.PLS||id==GameIds.ILS;}
        internal const string EquatorAdvice="多塔紧凑排布建议赤道带铺设";
        static int TowerPitch(bool interstellar,bool wide){
            return interstellar?(wide?28:24):(wide?18:12);
        }
        internal static bool CompactTowers(BlueprintData bp){
            var towers=bp.buildings.Where(b=>Tower(b.itemId)).ToArray();
            for(int i=0;i<towers.Length;i++)
                for(int j=0;j<i;j++){
                    var t=towers[i];var other=towers[j];
                    int gap=TowerPitch(t.itemId==GameIds.ILS||other.itemId==GameIds.ILS,true);
                    double dx=t.localOffset_x-other.localOffset_x,dy=t.localOffset_y-other.localOffset_y;
                    if(dx*dx+dy*dy<gap*gap-.01)return true;
                }
            return false;
        }
        internal static string TowerHint(BlueprintData bp){
            return CompactTowers(bp)?EquatorAdvice+"。":"";
        }
        sealed class TowerLane {
            public BlueprintBuilding End,Station;
            public int Material,Order,Origin,Slot,Target,Face;
        }
        static void Wire(BlueprintBuilding a,BlueprintBuilding b,int slot=1){
            if(a.outputObj!=null)throw new InvalidDataException("物流接口已使用");
            a.outputObj=b;a.tempOutputObjIdx=b.index;a.outputToSlot=slot;
            if(!Tower(b.itemId)){
                float dx=b.localOffset_x-a.localOffset_x,dy=b.localOffset_y-a.localOffset_y;
                a.yaw=a.yaw2=Math.Abs(dx)>=Math.Abs(dy)?(dx>=0?90:270):(dy>=0?0:180);
            }
        }
        static void ExpectedPortOffset(int port,out double ex,out double ey){
            if(port>=0&&port<=2){ex=(1-port)*.999;ey=2.147;}
            else if(port>=3&&port<=5){ex=-2.148;ey=(4-port)*.999;}
            else if(port>=6&&port<=8){ex=(port-7)*.999;ey=-2.147;}
            else {ex=2.148;ey=(port-10)*.999;}
        }
        BlueprintBuilding TowerAt(int x,int y){
            int id=s.Dock==1?GameIds.PLS:GameIds.ILS;
            var t=Piece(s.Take(new[]{id}),x,y);
            var a=t.parameters=new int[2048];
            a[320]=id==GameIds.PLS?100000:1000000;a[321]=-100000000;a[322]=240000000;
            a[323]=1;a[324]=480000;a[325]=1;a[326]=50;a[327]=50;
            a[328]=Math.Max(1,Math.Min(4,s.StationStack));
            one.Docks++;return t;
        }
        // Check local station coordinates, including after reversing the line
        // or rotating it to fit within one latitude band.
        static void ValidateTowers(BlueprintData data){
            var towers=data.buildings.Where(b=>Tower(b.itemId)).ToList();
            foreach(var tower in towers){
                int slots=tower.itemId==GameIds.PLS?4:5;
                var settings=tower.parameters;
                if(settings==null||settings.Length<329)throw new InvalidDataException("物流塔参数不全");
                var ports=new HashSet<int>();
                var used=new HashSet<int>();
                int turns=((int)Math.Round(tower.yaw/90)+4)%4;
                foreach(var b in data.buildings){
                    if(b==tower)continue;
                    double dx=b.localOffset_x-tower.localOffset_x,dy=b.localOffset_y-tower.localOffset_y;
                    bool feed=b.inputObj==tower;
                    if(!feed&&b.outputObj!=tower){
                        int gap=TowerPitch(tower.itemId==GameIds.ILS||b.itemId==GameIds.ILS,false);
                        if(Tower(b.itemId)&&dx*dx+dy*dy<gap*gap-.01||
                           !Stock.Arms.Contains(b.itemId)&&Math.Abs(dx)<1.99&&Math.Abs(dy)<1.99)
                            throw new InvalidDataException("物流塔间距不足或塔身与建筑相撞");
                        continue;
                    }
                    int port=feed?b.inputFromSlot:b.outputToSlot;
                    if(!Stock.Belts.Contains(b.itemId)||port<0||port>11||!ports.Add(port))
                        throw new InvalidDataException("物流塔带口冲突");
                    int slot=settings[193+4*port]-1,mode=feed?2:1;
                    if(slot<0||slot>=slots||settings[192+4*port]!=(feed?1:2)||
                       b.parameters==null||b.parameters.Length<1||b.parameters[0]!=settings[slot*6]||
                       settings[slot*6+1]!=mode&&settings[slot*6+2]!=mode)
                        throw new InvalidDataException("物流塔货槽、物料或供需方向不符");
                    used.Add(slot);
                    for(int i=0;i<turns;i++){double old=dx;dx=-dy;dy=old;}
                    double ex,ey;
                    ExpectedPortOffset(port,out ex,out ey);
                    if(Math.Abs(dx-ex)>.025||Math.Abs(dy-ey)>.025||b.localOffset_z>.01)
                        throw new InvalidDataException("物流塔带口未对齐");
                }
                if(ports.Count==0||ports.Count>12)throw new InvalidDataException("物流塔缺少可用接口");
                for(int i=0;i<5;i++){
                    bool reservedWarper=tower.itemId==GameIds.ILS&&i==4&&settings[6*i]==GameIds.SpaceWarper&&settings[6*i+1]==2&&settings[6*i+2]==0;
                    if((settings[6*i]>0)!=used.Contains(i)&&!reservedWarper)
                        throw new InvalidDataException("物流塔存在未接带的货槽");
                }
            }
        }
        List<List<TowerLane>> PackTowers(TowerLane[] lanes){
            const int maxPorts=6;
            int baseSlots=s.Dock==1?4:(s.DockWarper?4:5);
            var packs=new List<List<TowerLane>>();
            var current=new List<TowerLane>();
            var distinct=new HashSet<int>();
            foreach(var lane in lanes){
                bool addsNew=!distinct.Contains(lane.Material);
                int slotCap=s.Dock==2&&s.DockWarper&&(distinct.Contains(GameIds.SpaceWarper)||lane.Material==GameIds.SpaceWarper)?5:baseSlots;
                if(current.Count>0&&(current.Count>=maxPorts||addsNew&&distinct.Count>=slotCap)){
                    packs.Add(current);
                    current=new List<TowerLane>();
                    distinct.Clear();
                }
                current.Add(lane);
                distinct.Add(lane.Material);
            }
            if(current.Count>0)packs.Add(current);
            return packs;
        }
        void Docks(){
            if(s.Dock==0)return;
            var demand=parts.Where(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!one.Discharge.ContainsKey(b.index)&&!one.SideOutlets.ContainsKey(b.index)).ToArray();
            var inputs=demand.Select(b=>new TowerLane{End=b,Material=b.parameters[0],Target=(int)b.localOffset_y}).OrderBy(l=>l.Target).ToArray();
            var outputs=one.Discharge.Concat(one.SideOutlets).Select(k=>new TowerLane{End=parts[k.Key],Material=k.Value,Target=(int)parts[k.Key].localOffset_y}).OrderBy(l=>l.Target).ToArray();
            if(inputs.Length==0||outputs.Length==0)throw new InvalidOperationException("物流塔缺少进出料口");
            int west=(int)Math.Floor(parts.Min(b=>b.localOffset_x)),east=(int)Math.Ceiling(parts.Max(b=>b.localOffset_x));
            int tower=s.Dock==1?GameIds.PLS:GameIds.ILS;
            if(!s.Unlocked(tower))throw new InvalidOperationException(s.Name(tower)+" 未解锁，请选择纯带模式");
            var inPacks=s.DockSide==2?new List<List<TowerLane>>():PackTowers(inputs);
            var outPacks=s.DockSide==1?new List<List<TowerLane>>():PackTowers(outputs);
            if(s.InGame){
                int need=inPacks.Count+outPacks.Count;
                if(s.Left(tower)<need)one.Constraints.Insert(0,s.Name(tower)+" 需 "+need+" 座，库存不足，可改用纯带");
            }
            // Small module pages can turn just beyond the two-cell port stub.
            // Keep the full approach for the collider's extended body.
            shortDock=s.ShortDock&&!parts.Any(p=>p.itemId==GameIds.ParticleCollider);
            if(s.DockSide==0){
                int w=DockMargin(inputs.Length),e=DockMargin(outputs.Length);
                east=Math.Max(east,west+TowerPitch(s.Dock==2,true)-w-e);
            }
            if(s.DockSide!=2)Mount(inputs,inPacks,west,-1);
            if(s.DockSide!=1)Mount(outputs,outPacks,east,1);
        }
        bool shortDock;
        int DockMargin(int lanes){
            if(shortDock)return lanes+3;
            // The collider's outer body reaches the port stub even at a
            // seven-cell centre distance. Keep the full routing corridor.
            bool straight=lanes==1&&!s.IntegratedMall&&s.StationStack>1&&!one.SpecialLine&&
                !parts.Any(p=>p.itemId==GameIds.ParticleCollider);
            return straight?4:lanes+7;
        }
        void Mount(TowerLane[] lanes,List<List<TowerLane>> packs,int edge,int side){
            // West bank feeds the plant. East bank exports. Up to 3 facing ports
            // plus up to 3 north/south wrap ports per tower keep strictly monotonic Y.
            bool wide=s.Narrow||s.SiteWidth>0||s.SiteHeight>0;
            int pitch=TowerPitch(s.Dock==2,wide),last=-999;
            bool feed=side<0;
            // One straight connection needs no wrapping corridor. The
            // station still owns its fractional port stub and one full cell.
            int x=edge+side*DockMargin(lanes.Length);
            bool shop=feed&&s.IntegratedMall;
            // Preserve the original spare cell for two-shop banks.
            if(shop&&!wide&&packs.Count==2)pitch++;
            int bank=0;
            int orderIndex=0;
            foreach(var pack in packs){
                int y=Math.Max(last+pitch,pack[pack.Count/2].Target);
                bool centered=shop&&packs.Count>1;
                if(centered)y=(int)Math.Floor((shopTop-pitch*(packs.Count-1))*.5)+bank*pitch;
                last=y;
                var t=TowerAt(x,y);int[] a=t.parameters;
                var goods=pack.Select(p=>p.Material).Distinct().ToList();
                int southCount=pack.Count>=5?1:0;
                if(centered&&bank==0)southCount=0;
                if(centered&&bank==packs.Count-1)southCount=Math.Max(0,pack.Count-3);
                bank++;
                bool hasRemote=false;
                for(int j=0;j<pack.Count;j++){
                    var p=pack[j];int ix=goods.IndexOf(p.Material);
                    if(pack.Count<=3){
                        int delta=j-pack.Count/2;
                        p.Face=0;p.Slot=feed?10+delta:4-delta;p.Origin=y+delta;
                    }else if(j<southCount){
                        int extra=southCount-1-j;
                        p.Face=-1;p.Slot=feed?8-extra:6;p.Origin=y-3-extra;
                    }else if(j<southCount+3){
                        int delta=(j-southCount)-1;
                        p.Face=0;p.Slot=feed?10+delta:4-delta;p.Origin=y+delta;
                    }else{
                        int nk=j-(southCount+3);
                        p.Face=1;p.Slot=feed?nk:2-nk;p.Origin=y+3+nk;
                    }
                    p.Station=t;p.Order=orderIndex++;
                    int mode;s.Trade.TryGetValue(p.Material,out mode);
                    int flow=feed?2:1;
                    a[6*ix]=p.Material;
                    a[6*ix+1]=s.Dock==2&&mode==2?0:flow;
                    a[6*ix+2]=s.Dock==1||mode==1?0:flow;
                    if(a[6*ix+2]!=0)hasRemote=true;
                    a[6*ix+3]=s.Dock==1?1000:5000;
                    a[192+4*p.Slot]=feed?1:2;a[193+4*p.Slot]=ix+1;
                }
                if(s.Dock==2&&s.DockWarper&&hasRemote&&!goods.Contains(GameIds.SpaceWarper)){
                    const int warperSlot=4;
                    a[6*warperSlot]=GameIds.SpaceWarper;
                    a[6*warperSlot+1]=2;
                    a[6*warperSlot+2]=0;
                    a[6*warperSlot+3]=100;
                }
            }
            int[] turns=null;
            if(shop){
                turns=ShopTurns(lanes.Select(l=>l.Origin).ToArray(),lanes.Select(l=>l.Target).ToArray());
                // Two tiles for the station port and a straight exit.
                x=edge-3-turns.Max();
                foreach(var t in lanes.Select(l=>l.Station).Distinct())t.localOffset_x=t.localOffset_x2=x;
            }
            foreach(var l in lanes){
                int originY=l.Origin;
                int bend=shop?x+2+turns[l.Order]:x-side*((shortDock?3:5)+(l.Target>originY?lanes.Length-1-l.Order:l.Order));
                var t=l.Station;
                int ty=(int)Math.Round(t.localOffset_y);
                double ex,ey;
                ExpectedPortOffset(l.Slot,out ex,out ey);
                float stubYaw=l.Face==0?90:l.Face>0?(feed?0:180):(feed?180:0);
                var stub=Piece(s.Take(Stock.Belts),x+(float)ex,ty+(float)ey,stubYaw);
                stub.inputToSlot=1;
                BlueprintBuilding tip=feed?stub:l.End;
                if(feed){
                    stub.inputObj=t;stub.tempInputObjIdx=t.index;stub.inputFromSlot=l.Slot;
                    if(l.Face!=0){
                        int dirY=l.Face;
                        int portX=x+(int)Math.Round(ex);
                        var step=Piece(s.Take(Stock.Belts),portX,ty+3*dirY,dirY>0?0:180);
                        step.inputToSlot=1;
                        Wire(stub,step);
                        tip=step;
                        if(originY!=ty+3*dirY)tip=FeedCell(tip,portX,originY);
                        for(int px=portX+1;px<=x+2;px++)tip=FeedCell(tip,px,originY);
                    }
                }
                int row=feed?originY:l.Target,dest=feed?l.Target:originY;
                if(shop){
                    int finish=(int)l.End.localOffset_x;
                    if(x+3<finish){
                        var start=ShopBelt(x+3,row,90);Wire(tip,start);tip=start;
                    }else{
                        Wire(tip,l.End);stub.parameters=l.End.parameters;l.End.parameters=new int[0];continue;
                    }
                    if(row!=dest){
                        tip=ShopRun(tip,bend,row);
                        tip=ShopRun(tip,bend,dest);
                    }
                    ShopRun(tip,finish,dest,l.End);
                    stub.parameters=l.End.parameters;l.End.parameters=new int[0];
                    continue;
                }
                int begin=feed?x+3:(int)l.End.localOffset_x+1;
                int end=feed?(int)l.End.localOffset_x-1:x-3;
                for(int xx=begin;xx<=end;xx++){
                    var cell=Piece(s.Take(Stock.Belts),xx,row,90);cell.inputToSlot=1;
                    Wire(tip,cell);tip=cell;
                    if(xx==bend)while(row!=dest){row+=Math.Sign(dest-row);tip=FeedCell(tip,xx,row);}
                }
                if(row!=dest)throw new InvalidDataException("无法对齐物流带");
                if(feed){
                    Wire(tip,l.End);stub.parameters=l.End.parameters;l.End.parameters=new int[0];
                }else{
                    if(l.Face!=0){
                        int dirY=l.Face;
                        int portX=x+(int)Math.Round(ex);
                        for(int px=x-2;px<=portX;px++)tip=FeedCell(tip,px,originY);
                        if(originY!=ty+3*dirY)tip=FeedCell(tip,portX,ty+3*dirY);
                    }
                    Wire(tip,stub);Wire(stub,t,l.Slot);
                    stub.parameters=l.End.parameters;l.End.parameters=new int[0];
                    var outlets=one.SideOutlets.ContainsKey(l.End.index)?one.SideOutlets:one.Discharge;
                    outlets.Remove(l.End.index);
                    outlets.Add(stub.index,l.Material);
                }
            }
        }
    }
}
