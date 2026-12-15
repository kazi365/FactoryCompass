using System;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Round down the measured 10.5/26.5 m service and 22.5/53.5 m link
        // distances in equatorial grid cells. Leave room for arm pivots and latitude.
        sealed class Site {
            internal int X,Y,Id;
            internal int[] Covers;
            internal int Distance(Site other){
                int dx=X-other.X,dy=Y-other.Y;
                return dx*dx+dy*dy;
            }
            internal bool Connected(Site b){return Distance(b)<=(Id==GameIds.SatelliteSubstation&&b.Id==GameIds.SatelliteSubstation?39*39:16*16);}
            internal bool Clears(Site b){
                int d=Id==GameIds.SatelliteSubstation&&b.Id==GameIds.SatelliteSubstation?7:Id==GameIds.SatelliteSubstation||b.Id==GameIds.SatelliteSubstation?4:3;
                return Math.Abs(X-b.X)>=d||Math.Abs(Y-b.Y)>=d;
            }
        }
        static int GridKey(int x,int y){return x*2048+y;}
        // The game permits 1.5-cell belt spans. An integer grid point
        // can sit on the middle of the mesh without being a belt node.
        static void ReserveBelt(HashSet<int> floor,BlueprintBuilding b){
            var next=b.outputObj;
            if(next==null||!Stock.Belts.Contains(next.itemId))next=b;
            // A pole can pierce an elevated span even with its base clear.
            // Keep the complete projected segment out of the power grid.
            double x=b.localOffset_x,y=b.localOffset_y;
            double dx=next.localOffset_x-x,dy=next.localOffset_y-y;
            double length=dx*dx+dy*dy;
            int left=(int)Math.Floor(Math.Min(x,x+dx)),right=(int)Math.Ceiling(Math.Max(x,x+dx));
            int bottom=(int)Math.Floor(Math.Min(y,y+dy)),top=(int)Math.Ceiling(Math.Max(y,y+dy));
            for(int i=left;i<=right;i++)for(int j=bottom;j<=top;j++){
                double t=length==0?0:Math.Max(0,Math.Min(1,((i-x)*dx+(j-y)*dy)/length));
                double u=i-x-dx*t,v=j-y-dy*t;
                if(u*u+v*v<.81)floor.Add(GridKey(i,j));
            }
        }
        internal static void ValidatePowerClearance(BlueprintData data){
            var floor=new HashSet<int>();
            foreach(var b in data.buildings)if(Stock.Belts.Contains(b.itemId))ReserveBelt(floor,b);
            foreach(var b in data.buildings)if(b.itemId==GameIds.TeslaTower||b.itemId==GameIds.SatelliteSubstation){
                if(floor.Contains(GridKey((int)Math.Round(b.localOffset_x),(int)Math.Round(b.localOffset_y))))
                    throw new System.IO.InvalidDataException("供电设施覆盖了传送带");
            }
        }
        void GridPower(int generator=0,int reserveX=0,int reserveY=0,bool steelEnds=false){
            var floor=new HashSet<int>();var high=new HashSet<int>();
            var targets=new List<float[]>();
            int l=999,r=-999,bottom=999,top=-999;
            int grid=Stock.AvailableGrid(s.Grid,s.Unlocked(GameIds.TeslaTower),s.Unlocked(GameIds.SatelliteSubstation));
            bool tower=grid!=3&&s.Unlocked(GameIds.TeslaTower);
            bool wide=grid!=1&&s.Unlocked(GameIds.SatelliteSubstation)&&(grid>=2||!s.InGame||s.Left(GameIds.SatelliteSubstation)>0||!tower);
            if(!tower&&!wide)throw new InvalidOperationException("需要解锁电力感应塔或卫星配电站");
            foreach(var b in parts){
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                l=Math.Min(x,l);r=Math.Max(x,r);bottom=Math.Min(y,bottom);top=Math.Max(y,top);
                if(Stock.Arms.Contains((int)b.itemId)){
                    float u=b.localOffset_x,v=b.localOffset_y,dx=b.localOffset_x2-u,dy=b.localOffset_y2-v;
                    targets.Add(new[]{u+dx*.5f,v+dy*.5f});
                    for(int k=0;k<=10;k++)floor.Add(GridKey((int)Math.Round(u+dx*k/10),(int)Math.Round(v+dy*k/10)));
                    continue;
                }
                int id=b.itemId;
                if(Stock.Belts.Contains(id))ReserveBelt(floor,b);
                if(id==generator||Tower(id)||b.recipeId>0||id==GameIds.SprayCoater||id==GameIds.Fractionator||id==Piler||id==GameIds.Dispenser)targets.Add(new[]{b.localOffset_x,b.localOffset_y});
                // Leave clearance for the fractionator's three short belt stubs.
                int pad=id==GameIds.Fractionator?2:b.recipeId>0||Junction(id)||id==GameIds.SmallStorage?1:0;
                int px=Tower(id)?3:id==GameIds.ParticleCollider?5:id==GameIds.ChemicalPlant||id==GameIds.QuantumChemicalPlant||id==GameIds.Refinery?3:id==GameIds.MatrixLab||id==GameIds.SelfEvolutionLab?2:pad;
                int py=Tower(id)?3:px>1&&id!=GameIds.Refinery?2:pad;
                if(id==generator){px=reserveX;py=reserveY;}
                for(int i=x-px;i<=x+px;i++)for(int j=y-py;j<=y+py;j++)floor.Add(GridKey(i,j));
                if(wide&&(id==generator||b.recipeId>0||Tower(id)||id==GameIds.Fractionator||id==GameIds.Dispenser)){
                    // The satellite canopy is wider than the base, especially
                    // next to labs, chemical plants and particle colliders.
                    int h=px>1||id==GameIds.RecomposingAssembler||id==GameIds.NegentropySmelter?3:2;
                    for(int i=x-px-h;i<=x+px+h;i++)for(int j=y-py-h;j<=y+py+h;j++)high.Add(GridKey(i,j));
                }
            }
            if(steelEnds){
                // Keep the exposed output clear for a straight extension,
                // including the unoccupied side cell of the last furnace.
                foreach(int index in one.Discharge.Keys){
                    var port=parts[index];
                    for(int x=(int)port.localOffset_x+1;x<=r+2;x++)floor.Add(GridKey(x,(int)port.localOffset_y));
                }
            }
            if(s.IntegratedMall)foreach(var tail in parts.Where(v=>Stock.Belts.Contains(v.itemId)&&
                v.outputObj==null&&v.yaw==90&&v.localOffset_z<.1f))
                floor.Add(GridKey((int)Math.Ceiling(tail.localOffset_x)+1,(int)tail.localOffset_y));
            if(shortShop)foreach(var head in parts.Where(v=>Stock.Belts.Contains(v.itemId)&&v.parameters.Length>1&&(!steelEnds||!one.Discharge.ContainsKey(v.index)))){
                int y=(int)head.localOffset_y;
                for(int x=l-2;x<(int)head.localOffset_x;x++)floor.Add(GridKey(x,y));
            }
            if(wide)foreach(int key in floor)
                for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)high.Add(key+GridKey(dx,dy));
            var options=new List<Site>();
            var relays=new List<Site>();
            var chosen=new List<Site>();
            var seen=new bool[targets.Count];int remain=targets.Count;
            var work=new List<int>();
            // A lone receiver without a belt has only a one-cell bounding box.
            // Search outside the reserved footprint even for this smallest case.
            int margin=generator==0?2:Math.Max(reserveX,reserveY)+(tower?1:4);
            for(int x=l-margin;x<=r+margin;x++)for(int y=bottom-margin;y<=top+margin;y++){
                int cell=GridKey(x,y);
                if(floor.Contains(cell))continue;
                bool sat=wide&&!high.Contains(cell);
                for(int kind=0;kind<=1;kind++){
                    if(kind==0?!tower:!sat)continue;
                    var site=new Site{Id=kind==0?GameIds.TeslaTower:GameIds.SatelliteSubstation,X=x,Y=y};
                    if(kind==0||!tower)relays.Add(site);
                    if(kind>0&&tower&&(x+y)%2!=0)continue;
                    work.Clear();
                    float radius=kind>0?19.4f:s.IntegratedMall?6.25f:7.35f;
                    for(int k=0;k<targets.Count;k++){
                        var p=targets[k];float dx=p[0]-x,dy=p[1]-y;
                        if(dx*dx+dy*dy<=radius*radius)work.Add(k);
                    }
                    if(work.Count==0)continue;
                    site.Covers=work.ToArray();options.Add(site);
                }
            }
            var blocked=new HashSet<Site>();
            while(remain>0){
                Site best=null;int score=Int32.MinValue;
                foreach(var p in options){
                    if(blocked.Contains(p)||p.Id==GameIds.SatelliteSubstation&&grid==0&&tower&&s.InGame&&s.Left(GameIds.SatelliteSubstation)<=0)continue;
                    int count=0;foreach(int k in p.Covers)if(!seen[k])count++;
                    if(count==0){blocked.Add(p);continue;}
                    // Compare spare stock first. Avoid paying for a substation
                    // when an ordinary tower covers the same small group.
                    int value=count*100-(p.Id==GameIds.SatelliteSubstation&&tower?135:0)
                        -(p.X<l||p.X>r||p.Y<bottom||p.Y>top?50:0);
                    if(steelEnds&&(p.X<l||p.X>r||p.Y<bottom||p.Y>top))value-=100000;
                    if(grid==2&&p.Id==GameIds.SatelliteSubstation)value+=1000000;
                    else if(s.InGame&&s.Left(p.Id)<=0)value-=1000000;
                    if(value<=score)continue;
                    bool ok=true,link=chosen.Count==0;
                    foreach(var a in chosen){
                        if(!p.Clears(a)){ok=false;break;}
                        if(p.Connected(a))link=true;
                    }
                    if(!ok){blocked.Add(p);continue;}
                    if(!link)value-=80;
                    if(value>score){score=value;best=p;}
                }
                if(best==null)throw new InvalidOperationException(grid==3?"仅用卫星配电站无法覆盖，试试卫星优先":"没有可覆盖全部设备的供电位置");
                chosen.Add(best);Piece(s.Take(new[]{best.Id}),best.X,best.Y);
                foreach(int k in best.Covers)if(!seen[k]){seen[k]=true;remain--;}
            }
            // Join separated clusters. Coverage alone is insufficient: a long
            // return lane can put an otherwise covered piler on a separate grid.
            var network=new List<Site>{chosen[0]};var rest=chosen.Skip(1).ToList();
            while(rest.Count>0){
                int next=rest.FindIndex(a=>network.Any(a.Connected));
                if(next>=0){network.Add(rest[next]);rest.RemoveAt(next);continue;}
                Site goal=null;int nearest=Int32.MaxValue;
                foreach(var p in rest)foreach(var n in network)if(n.Distance(p)<nearest){nearest=n.Distance(p);goal=p;}
                Site bridge=null;
                foreach(var p in relays){
                    int d=p.Distance(goal);
                    if(d>=nearest||!network.Any(p.Connected)||!chosen.All(p.Clears))continue;
                    bridge=p;nearest=d;
                }
                if(bridge==null)throw new InvalidOperationException(grid==3?"卫星配电站之间缺少空位，试试卫星优先":"两段供电网间缺少接力位置");
                network.Add(bridge);chosen.Add(bridge);Piece(s.Take(new[]{bridge.Id}),bridge.X,bridge.Y);
            }
        }
    }
}
