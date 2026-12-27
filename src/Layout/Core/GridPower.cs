using System;
using System.Linq;
using System.Collections.Generic;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // How a draft measures power distances. On the equator a cell counts
        // as one in both directions. A plan for another latitude has to work
        // with the widest cell there, which pulls poles apart, and with the
        // narrowest, which pushes them together.
        sealed class PowerScale {
            internal readonly bool Zone;
            internal readonly float X=1,Y=1;
            internal readonly double NearX=1,NearY=1;
            internal PowerScale(LatitudeZone zone,bool straight,bool turned){
                if(zone==null)return;
                Zone=true;
                float wide=(float)(zone.Widest/Latitude.Row);
                double near=zone.Narrowest/Latitude.Row;
                if(straight){X=wide;NearX=near;}
                if(turned){Y=wide;NearY=near;}
            }
        }
        // Round down the measured 10.5/26.5 m service and 22.5/53.5 m link
        // distances in equatorial grid cells. Leave room for arm pivots.
        // A row is 1.2579 m, so a zone can use nearly the full reach.
        internal const float PoleReach=8.15f,SatelliteReach=20.8f;
        sealed class Site {
            internal int X,Y,Id;
            readonly PowerScale scale;
            internal Site(PowerScale grid){scale=grid;}
            internal int CenterX2,CenterY2;
            internal bool ConnectedTo(List<Site> grid){
                foreach(var other in grid)if(Connected(other))return true;
                return false;
            }
            internal bool ClearsAll(List<Site> grid){
                foreach(var other in grid)if(!Clears(other))return false;
                return true;
            }
            internal double Distance(Site other){
                double dx=(X-other.X)*scale.X,dy=(Y-other.Y)*scale.Y;
                return dx*dx+dy*dy;
            }
            internal bool Connected(Site b){
                bool far=Id==GameIds.SatelliteSubstation&&b.Id==GameIds.SatelliteSubstation;
                return Distance(b)<=(scale.Zone?far?42*42:17.6*17.6:far?39*39:16*16);
            }
            internal bool Clears(Site b){
                int d=Id==GameIds.SatelliteSubstation&&b.Id==GameIds.SatelliteSubstation?7:Id==GameIds.SatelliteSubstation||b.Id==GameIds.SatelliteSubstation?4:3;
                if(scale.Zone){
                    // The game wants 3.5 m between any two poles.
                    double x=(X-b.X)*scale.NearX,y=(Y-b.Y)*scale.NearY;
                    if(x*x+y*y<2.86*2.86)return false;
                    if(d==3)return true;
                }
                // At the far edges of a tall paste the ground distance of
                // three longitude cells can fall below the native pole
                // clearance. Test both possible orientations before rotation.
                if(d==3 && Distance(b)==9 &&
                    (Y==b.Y && Math.Abs(2*Y-CenterY2)>=116 ||
                     X==b.X && Math.Abs(2*X-CenterX2)>=116))return false;
                return Math.Abs(X-b.X)>=d||Math.Abs(Y-b.Y)>=d;
            }
        }
        // Column differences encode the number of unserved loads within
        // reach of each grid cell. A circular footprint contributes one
        // inclusive Y interval per X, regardless of how many sites it spans.
        sealed class PowerCoverage {
            readonly int left,right,bottom,top,height;
            readonly float radius;
            readonly PowerScale scale;
            readonly int[] Delta;
            // Loads within reach of every cell. Only columns that a change
            // went through are counted again.
            internal readonly int[] Count;
            readonly int[] most;
            int first,last;

            internal PowerCoverage(int x0,int x1,int y0,int y1,float reach,PowerScale grid){
                left=x0;right=x1;bottom=y0;top=y1;radius=reach;scale=grid;
                height=top-bottom+1;
                Delta=new int[(right-left+1)*height+1];
                Count=new int[Delta.Length-1];
                most=new int[right-left+1];
                first=left;last=right;
            }
            // The best free cell of a column, never too low.
            internal int Most(int x){return most[x-left];}
            internal void Refresh(byte[] blocked,byte mask){
                for(int x=first;x<=last;x++){
                    // An interval that ends in the top row is taken back in
                    // the first cell of the next column.
                    int cell=(x-left)*height,count=cell==0?0:Count[cell-1],best=0;
                    for(int end=cell+height;cell<end;cell++){
                        count+=Delta[cell];
                        Count[cell]=count;
                        if(count>best&&(blocked[cell]&mask)==0)best=count;
                    }
                    most[x-left]=best;
                }
                first=right+1;last=left-1;
            }

            internal bool Covers(float[] target,int x,int y){
                float dx=(target[0]-x)*scale.X,dy=(target[1]-y)*scale.Y;
                return dx*dx+dy*dy<=radius*radius;
            }

            internal void Change(float[] target,int amount){
                // Walk away from the target in each direction. The interval
                // only narrows. Keep the original float comparison at both
                // endpoints, including targets exactly on the radius.
                int center=(int)Math.Floor(target[0]);
                int start=Math.Max(bottom,(int)Math.Floor(target[1]-radius));
                int end=Math.Min(top,(int)Math.Ceiling(target[1]+radius));
                for(int step=-1;step<=1;step+=2){
                    int x=step<0?Math.Min(center,right):Math.Max(center+1,left);
                    int lo=start,hi=end;
                    for(;x>=left&&x<=right;x+=step){
                        while(lo<=hi&&!Covers(target,x,lo))lo++;
                        if(lo>hi)break;
                        while(hi>lo&&!Covers(target,x,hi))hi--;
                        int index=(x-left)*height-bottom;
                        Delta[index+lo]+=amount;
                        Delta[index+hi+1]-=amount;
                        if(x<first)first=x;
                        if(x>last)last=x;
                    }
                }
            }
        }

        static int GridKey(int x,int y){return x*2048+y;}
        // The placement pass only queries its search rectangle and a
        // one-cell halo. Decode *relative keys*, not coordinates, so two
        // positions with the same GridKey still occupy the very same cell.
        struct PowerMask {
            readonly HashSet<int> sparse;
            readonly bool[] cells;
            readonly int origin,width,height;
            internal PowerMask(HashSet<int> set):this(){sparse=set;}
            internal PowerMask(int left,int right,int low,int upper):this(){
                long w=(long)right-left+1,h=(long)upper-low+1;
                if(w<=0 || h<=0 || h>2048 || w*h>65536){
                    sparse=new HashSet<int>();
                    return;
                }
                origin=GridKey(left,low);
                width=(int)w;height=(int)h;
                cells=new bool[width*height];
            }
            internal void Add(int key){
                if(sparse!=null){sparse.Add(key);return;}
                uint offset=unchecked((uint)(key-origin));
                int column=(int)(offset>>11),row=(int)(offset&2047);
                if(column<width && row<height)cells[column*height+row]=true;
            }
            internal bool Contains(int key){
                if(sparse!=null)return sparse.Contains(key);
                uint offset=unchecked((uint)(key-origin));
                return cells[(int)(offset>>11)*height+(int)(offset&2047)];
            }
        }
        // The game permits 1.5-cell belt spans. An integer grid point
        // can sit on the middle of the mesh without being a belt node.
        static void ReserveBelt(HashSet<int> floor,BlueprintBuilding b){
            ReserveBelt(new PowerMask(floor),b);
        }
        static void ReserveBelt(PowerMask floor,BlueprintBuilding b){
            var next=b.outputObj;
            if(next==null||!Stock.IsBelt(next.itemId))next=b;
            // A pole can pierce an elevated span even with its base clear.
            // Keep the complete projected segment out of the power grid.
            double x=b.localOffset_x,y=b.localOffset_y;
            double dx=next.localOffset_x-x,dy=next.localOffset_y-y;
            // On an integer grid line with half-cell endpoints every
            // point in the rounded-out interval is at most .5 cells away.
            if(dy==0 && y==(int)y && x*2==(int)(x*2) && (x+dx)*2==(int)((x+dx)*2)){
                int end=(int)Math.Ceiling(Math.Max(x,x+dx));
                for(int i=(int)Math.Floor(Math.Min(x,x+dx));i<=end;i++)floor.Add(GridKey(i,(int)y));
                return;
            }
            if(dx==0 && x==(int)x && y*2==(int)(y*2) && (y+dy)*2==(int)((y+dy)*2)){
                int end=(int)Math.Ceiling(Math.Max(y,y+dy));
                for(int j=(int)Math.Floor(Math.Min(y,y+dy));j<=end;j++)floor.Add(GridKey((int)x,j));
                return;
            }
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
            foreach(var b in data.buildings)if(Stock.IsBelt(b.itemId))ReserveBelt(floor,b);
            foreach(var b in data.buildings)if(b.itemId==GameIds.TeslaTower||b.itemId==GameIds.SatelliteSubstation){
                if(floor.Contains(GridKey((int)Math.Round(b.localOffset_x),(int)Math.Round(b.localOffset_y))))
                    throw new System.IO.InvalidDataException("供电设施覆盖了传送带");
            }
        }
        // Machine envelopes in the unrotated draft. The refinery itself
        // is placed sideways, before the optional rotation of the page.
        static int BodyPadding(BlueprintBuilding b,bool horizontal){
            int id=b.itemId;
            if(Tower(id))return 3;
            if(id==GameIds.ParticleCollider)return horizontal?5:2;
            if(id==GameIds.Refinery)return horizontal?3:1;
            if(id==GameIds.ChemicalPlant||id==GameIds.QuantumChemicalPlant)return horizontal?3:2;
            if(IsLab(b)||id==GameIds.Fractionator||id==Tank)return 2;
            return b.recipeId>0||Junction(id)||id==GameIds.SmallStorage?1:0;
        }
        static double CanopyExtent(int item){
            double reach=0;
            foreach(var box in Latitude.Body(item))
                reach=Math.Max(reach,Math.Max(Math.Abs(box[0])+box[2],Math.Abs(box[1])+box[3]));
            return reach;
        }
        void GridPower(int generator=0,int reserveX=0,int reserveY=0,bool compactEnds=false,
            Func<BlueprintBuilding,bool> turnedBody=null){
            var targets=new List<float[]>();
            var pickups=new List<float[]>();
            int l=999,r=-999,bottom=999,top=-999;
            int grid=Stock.AvailableGrid(s.Grid,s.Unlocked(GameIds.TeslaTower),s.Unlocked(GameIds.SatelliteSubstation));
            bool tower=grid!=3&&s.Unlocked(GameIds.TeslaTower);
            bool wide=grid!=1&&s.Unlocked(GameIds.SatelliteSubstation)&&(grid>=2||!s.InGame||s.Left(GameIds.SatelliteSubstation)>0||!tower);
            if(!tower&&!wide)throw new InvalidOperationException("需要解锁电力感应塔或卫星配电站");
            foreach(var b in parts){
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                l=Math.Min(x,l);r=Math.Max(x,r);bottom=Math.Min(y,bottom);top=Math.Max(y,top);
            }
            // OrientLine turns a line that is too tall for its site. A few
            // cells short of that limit the poles themselves can tip it over.
            int tall=top-bottom+1;
            bool turns=!s.IntegratedMall&&s.SiteHeight>0&&tall>s.SiteHeight;
            bool unsure=!s.IntegratedMall&&(turnedBody!=null||
                !turns&&(s.SiteHeight>0&&tall+4>s.SiteHeight||s.Narrow||one!=null&&one.Perimeter));
            var scale=new PowerScale(s.Zone,!turns||unsure,turns||unsure);
            // A lone receiver without a belt has only a one-cell bounding box.
            // Search outside the reserved footprint even for this smallest case.
            int margin=generator==0?2:Math.Max(reserveX,reserveY)+(tower?1:4);
            int left=l-margin,right=r+margin,low=bottom-margin,upper=top+margin;
            if(s.Zone!=null&&!turns&&!unsure){
                // Poles must not push the page over the rows of its latitude.
                int spare=Math.Max(0,s.SiteHeight-tall);
                low=bottom-Math.Min(margin,spare/2);
                upper=top+Math.Min(margin,spare-spare/2);
            }
            int halo=wide?1:0;
            var floor=new PowerMask(left-halo,right+halo,low-halo,upper+halo);
            var high=wide?new PowerMask(left,right,low,upper):default(PowerMask);
            foreach(var b in parts){
                if(Stock.IsArm((int)b.itemId)){
                    float u=b.localOffset_x,v=b.localOffset_y,dx=b.localOffset_x2-u,dy=b.localOffset_y2-v;
                    // The game powers a sorter at the end where it picks up.
                    if(scale.Zone)targets.Add(new[]{u,v});
                    else{targets.Add(new[]{u+dx*.5f,v+dy*.5f});pickups.Add(new[]{u,v});}
                    for(int k=0;k<=10;k++)floor.Add(GridKey((int)Math.Round(u+dx*k/10),(int)Math.Round(v+dy*k/10)));
                    continue;
                }
                int id=b.itemId;
                if(Stock.IsBelt(id))ReserveBelt(floor,b);
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                if(id==generator||Tower(id)||b.recipeId>0||id==GameIds.SprayCoater||id==GameIds.Fractionator||id==Piler||id==GameIds.Dispenser)targets.Add(new[]{b.localOffset_x,b.localOffset_y});
                // Mounted modules may already have been rotated at export.
                bool turn=turnedBody!=null && turnedBody(b);
                int px=BodyPadding(b,!turn),py=BodyPadding(b,turn);
                if(id==generator){px=reserveX;py=reserveY;}
                int west=x-px,east=x+px,south=y-py,north=y+py;
                if(id==GameIds.Refinery){
                    // Its body ends 3.3 m in front of the middle and 3.9 m
                    // behind it. The third cell in front takes a power tower.
                    // Away from the equator it is too narrow for that, and the
                    // parts of a shop end up in any row of the sheet.
                    int face=((int)Math.Round(b.yaw/90)+4)%4;
                    if(s.ShopClosed&&!s.IntegratedMall){}
                    else if(face==0)north--;else if(face==1)east--;else if(face==2)south++;else west++;
                }
                for(int i=west;i<=east;i++)for(int j=south;j<=north;j++)floor.Add(GridKey(i,j));
                if(scale.Zone){
                    // Cells get narrow towards the pole. Keep the post of a
                    // power tower clear of the real body there.
                    int side=((int)Math.Round(b.yaw/90)+4)%4;
                    foreach(var box in Latitude.Body(id)){
                        double e=side==0?box[0]:side==1?box[1]:side==2?-box[0]:-box[1];
                        double n=side==0?box[1]:side==1?-box[0]:side==2?-box[1]:box[0];
                        double w=(side%2==0?box[2]:box[3])+.31,h=(side%2==0?box[3]:box[2])+.31;
                        double cx=Latitude.Row*scale.NearX,cy=Latitude.Row*scale.NearY;
                        for(int i=(int)Math.Ceiling(x+(e-w)/cx);i<=(int)Math.Floor(x+(e+w)/cx);i++)
                            for(int j=(int)Math.Ceiling(y+(n-h)/cy);j<=(int)Math.Floor(y+(n+h)/cy);j++)floor.Add(GridKey(i,j));
                    }
                }
                if(wide&&(id==generator||b.recipeId>0||Tower(id)||id==GameIds.Fractionator||id==GameIds.Dispenser)){
                    // The satellite canopy is wider than the base, especially
                    // next to labs, chemical plants and particle colliders.
                    int h=px>1||turn&&py>1||id==GameIds.RecomposingAssembler||id==GameIds.NegentropySmelter?3:2;
                    int hx=px+h,hy=py+h;
                    if(scale.Zone&&Tower(id)){
                        // The post can clear a station while the canopy clips
                        // its upper body on the narrower side of the band.
                        double gap=CanopyExtent(id)+CanopyExtent(GameIds.SatelliteSubstation)+.02;
                        hx=Math.Max(hx,(int)Math.Floor(gap/(Latitude.Row*scale.NearX)));
                        hy=Math.Max(hy,(int)Math.Floor(gap/(Latitude.Row*scale.NearY)));
                    }
                    for(int i=x-hx;i<=x+hx;i++)for(int j=y-hy;j<=y+hy;j++)high.Add(GridKey(i,j));
                }
            }
            if(compactEnds){
                // Leave the approach clear right up to the edge of the page,
                // even when a shorter row now ends inside the bounding box.
                var incoming=new HashSet<int>(parts.Where(p=>p.outputObj!=null&&Stock.IsBelt(p.itemId))
                    .Select(p=>p.outputObj.index));
                foreach(var port in parts.Where(p=>Stock.IsBelt(p.itemId)&&p.parameters.Length>=2&&p.parameters[0]>0)){
                    int x=(int)port.localOffset_x,y=(int)port.localOffset_y;
                    bool exit=port.outputObj==null;
                    if(!exit&&(port.inputObj!=null||incoming.Contains(port.index)))continue;
                    int heading=((int)Math.Round(port.yaw/90)+(exit?4:6))%4;
                    int dx=AxisX[heading],dy=AxisY[heading];
                    // Reserve a straight, unobstructed extension even when
                    // the last tap is inside another group's bounding box.
                    for(int i=x+dx,j=y+dy;i>=l-2&&i<=r+2&&j>=bottom-2&&j<=top+2;i+=dx,j+=dy)
                        floor.Add(GridKey(i,j));
                }
            }
            if(s.IntegratedMall)foreach(var tail in parts.Where(v=>Stock.IsBelt(v.itemId)&&
                v.outputObj==null&&(v.yaw==90||s.ShopFold&&v.yaw==270)&&v.localOffset_z<.1f))
                floor.Add(GridKey(tail.yaw==90?(int)Math.Ceiling(tail.localOffset_x)+1:(int)Math.Floor(tail.localOffset_x)-1,(int)tail.localOffset_y));
            foreach(int cell in approach)floor.Add(cell);
            // Between two belts, the way to the next section leads up or down.
            if(s.ShopClosed&&!s.IntegratedMall)foreach(var end in parts.Where(v=>Stock.IsBelt(v.itemId)&&v.parameters!=null&&v.parameters.Length>1&&v.parameters[0]>0&&v.localOffset_z<.1f)){
                floor.Add(GridKey((int)end.localOffset_x,(int)end.localOffset_y-1));
                floor.Add(GridKey((int)end.localOffset_x,(int)end.localOffset_y+1));
            }
            if(shortShop&&!compactEnds)foreach(var head in parts.Where(v=>Stock.IsBelt(v.itemId)&&v.parameters.Length>1)){
                int y=(int)head.localOffset_y;
                // Another section joins here. Its belt may not touch a pole.
                if(s.ShopClosed)for(int x=(int)head.localOffset_x-2;x<=(int)head.localOffset_x+1;x++){floor.Add(GridKey(x,y-1));floor.Add(GridKey(x,y+1));}
                if(approach.Contains(GridKey((int)head.localOffset_x-1,y)))continue;
                if(s.ShopFold&&head.yaw==270)for(int x=(int)head.localOffset_x+1;x<=r+2;x++)floor.Add(GridKey(x,y));
                else for(int x=l-2;x<(int)head.localOffset_x;x++)floor.Add(GridKey(x,y));
            }
            int height=upper-low+1,area=(right-left+1)*height;
            var poles=tower?new PowerCoverage(left,right,low,upper,scale.Zone?PoleReach:s.IntegratedMall?6.25f:7.35f,scale):null;
            var satellites=wide?new PowerCoverage(left,right,low,upper,scale.Zone?SatelliteReach:19.4f,scale):null;
            foreach(var target in targets){
                if(tower)poles.Change(target,1);
                if(wide)satellites.Change(target,1);
            }

            // Project the canopy exclusion onto the finite grid instead of
            // inserting the same 3x3 neighbourhood into a hash set per belt.
            const byte pole=1,sat=2;
            var blocked=new byte[area];
            for(int x=left-halo;x<=right+halo;x++)for(int y=low-halo;y<=upper+halo;y++){
                bool inside=x>=left&&x<=right&&y>=low&&y<=upper;
                int index=(x-left)*height+y-low,key=GridKey(x,y);
                if(inside&&wide&&(high.Contains(key)||tower&&(x+y)%2!=0))blocked[index]|=sat;
                if(!floor.Contains(key))continue;
                if(inside)blocked[index]|=pole;
                if(wide)
                    for(int i=Math.Max(x-1,left);i<=Math.Min(x+1,right);i++)
                        for(int j=Math.Max(y-1,low);j<=Math.Min(y+1,upper);j++)
                            blocked[(i-left)*height+j-low]|=sat;
            }

            var chosen=new List<Site>();
            var seen=new List<bool>(new bool[targets.Count]);int remain=targets.Count;
            var columns=new int[right-left+1];
            var bounds=new int[right-left+1];
            var candidate=new Site(scale){CenterX2=l+r,CenterY2=bottom+top};
            while(true){
                if(remain==0){
                    // The middle of a long sorter can be in reach of a pole
                    // while its pick-up end is not. Serve those ends as well.
                    foreach(var end in pickups){
                        if(chosen.Any(p=>{
                            double dx=end[0]-p.X,dy=end[1]-p.Y,reachable=p.Id==GameIds.TeslaTower?PoleReach:SatelliteReach;
                            return dx*dx+dy*dy<=reachable*reachable;}))continue;
                        targets.Add(end);seen.Add(false);remain++;
                        if(tower)poles.Change(end,1);
                        if(wide)satellites.Change(end,1);
                    }
                    pickups.Clear();
                    if(remain==0)break;
                }
                Site best=null;int score=Int32.MinValue;
                // Taking a piece changes stock only between passes.
                bool noSat=wide&&s.InGame&&grid!=2&&s.Left(GameIds.SatelliteSubstation)<=0;
                bool allowSat=wide&&!(grid==0&&tower&&noSat);
                int poleBias=tower&&s.InGame&&s.Left(GameIds.TeslaTower)<=0?-1000000:0;
                int satBias=(grid==2?1000000:noSat?-1000000:0)-(tower?135:0);
                if(tower)poles.Refresh(blocked,pole);
                if(wide)satellites.Refresh(blocked,sat);
                for(int x=left;x<=right;x++){
                    int near=tower?poles.Most(x):0,far=allowSat?satellites.Most(x):0;
                    bounds[x-left]=Math.Max(near==0?Int32.MinValue:near*100+poleBias,far==0?Int32.MinValue:far*100+satBias);
                    columns[x-left]=x;
                }
                Array.Sort(columns,(a,b)=>{int c=bounds[b-left].CompareTo(bounds[a-left]);return c!=0?c:a.CompareTo(b);});
                int found=0;
                // Edge and connection penalties can only reduce a score, so
                // the most promising columns settle the choice. Of equal
                // scores the first counts: by X, then Y, then the pole.
                foreach(int x in columns){
                    if(bounds[x-left]==Int32.MinValue||bounds[x-left]<score)break;
                    int cell=(x-left)*height;
                    if(bounds[x-left]==score&&cell>found)continue;
                    for(int y=low;y<=upper;y++,cell++){
                    int small=tower?poles.Count[cell]:0,large=allowSat?satellites.Count[cell]:0;
                    // One more point than the score so far, unless this cell
                    // comes before the one that has it.
                    int least=best!=null&&cell<found?score-1:score;
                    if((small==0 || small*100+poleBias<=least) &&
                       (large==0 || large*100+satBias<=least))continue;
                    if(blocked[cell]==(pole|sat))continue;
                    int edge=x<l||x>r||y<bottom||y>top?(compactEnds?100050:50):0;
                    for(int kind=0;kind<=1;kind++){
                        byte mask=kind==0?pole:sat;
                        int count=kind==0?small:large;
                        if(count==0||(blocked[cell]&mask)!=0)continue;
                        int value=count*100+(kind==0?poleBias:satBias)-edge;
                        if(value<=least)continue;
                        candidate.X=x;candidate.Y=y;
                        candidate.Id=kind==0?GameIds.TeslaTower:GameIds.SatelliteSubstation;
                        bool ok=true,link=chosen.Count==0;
                        foreach(var a in chosen){
                            if(!candidate.Clears(a)){ok=false;break;}
                            if(candidate.Connected(a))link=true;
                        }
                        if(!ok){blocked[cell]|=mask;continue;}
                        if(!link)value-=80;
                        if(value<=least)continue;
                        if(best==null)best=new Site(scale);
                        score=least=value;found=cell;best.X=x;best.Y=y;best.Id=candidate.Id;
                    }
                    }
                }
                if(best==null)throw new InvalidOperationException(grid==3?"仅用卫星配电站无法覆盖，试试卫星优先":"没有可覆盖全部设备的供电位置");
                chosen.Add(best);Piece(s.Take(new[]{best.Id}),best.X,best.Y);
                var reach=best.Id==GameIds.TeslaTower?poles:satellites;
                for(int k=0;k<targets.Count;k++){
                    var target=targets[k];
                    if(seen[k]||!reach.Covers(target,best.X,best.Y))continue;
                    seen[k]=true;remain--;
                    if(tower)poles.Change(target,-1);
                    if(wide)satellites.Change(target,-1);
                }
            }
            // Join separated clusters. Coverage alone is insufficient: a long
            // return lane can put an otherwise covered piler on a separate grid.
            var network=new List<Site>{chosen[0]};var rest=chosen.GetRange(1,chosen.Count-1);
            while(rest.Count>0){
                int next=-1;
                for(int i=0;i<rest.Count;i++)if(rest[i].ConnectedTo(network)){next=i;break;}
                if(next>=0){network.Add(rest[next]);rest.RemoveAt(next);continue;}
                Site goal=null;double nearest=double.MaxValue;
                foreach(var p in rest)foreach(var n in network)if(n.Distance(p)<nearest){nearest=n.Distance(p);goal=p;}
                // Enumerate relay positions only when needed. Cells rejected
                // for lack of coverage can still connect separated clusters.
                Site bridge=null;
                candidate.Id=tower?GameIds.TeslaTower:GameIds.SatelliteSubstation;
                for(int x=left;x<=right;x++)for(int y=low;y<=upper;y++){
                    if((blocked[(x-left)*height+y-low]&(tower?pole:sat))!=0)continue;
                    candidate.X=x;candidate.Y=y;
                    double d=candidate.Distance(goal);
                    if(d>=nearest||!candidate.ConnectedTo(network)||!candidate.ClearsAll(chosen))continue;
                    if(bridge==null)bridge=new Site(scale){Id=candidate.Id};
                    bridge.X=x;bridge.Y=y;nearest=d;
                }
                if(bridge==null)throw new InvalidOperationException(grid==3?"卫星配电站之间缺少空位，试试卫星优先":"两段供电网间缺少接力位置");
                network.Add(bridge);chosen.Add(bridge);Piece(s.Take(new[]{bridge.Id}),bridge.X,bridge.Y);
            }
        }
    }
}
