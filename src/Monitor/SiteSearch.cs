using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // What a blueprint covers. Cells count from the corner the game puts under
    // the cursor. Bodies on the outer lines reach past them, in metres.
    internal sealed class Footprint {
        internal readonly int Width,Height;
        internal readonly float West,East,South,North;
        internal Footprint(int width,int height,float west,float east,float south,float north){
            Width=Math.Max(1,width);Height=Math.Max(1,height);
            West=west;East=east;South=south;North=north;
        }
        // half(b) gives the two half extents of a body in its own frame.
        internal static Footprint Of(BlueprintData bp,Func<BlueprintBuilding,Vector2> half){
            float west=0,east=0,south=0,north=0;
            int w=bp.dragBoxSize_x,h=bp.dragBoxSize_y;
            foreach(var b in bp.buildings){
                var e=half(b);
                double turn=b.yaw*Math.PI/180;
                float c=(float)Math.Abs(Math.Cos(turn)),s=(float)Math.Abs(Math.Sin(turn));
                float x=e.x*c+e.y*s,y=e.x*s+e.y*c;
                // The narrowest cell gives the largest overhang for every turn.
                west=Math.Max(west,x-b.localOffset_x*SiteSearch.Narrow);
                east=Math.Max(east,x-(w-1-b.localOffset_x)*SiteSearch.Narrow);
                south=Math.Max(south,y-b.localOffset_y*SiteSearch.Narrow);
                north=Math.Max(north,y-(h-1-b.localOffset_y)*SiteSearch.Narrow);
            }
            return new Footprint(w,h,west,east,south,north);
        }
    }

    internal struct SiteOption {
        internal Vector3 Pos,Center;
        internal float Yaw,Distance;
        internal int Wet;
    }

    // What counts for a place beside that the plan fits.
    internal sealed class SiteWish {
        // Distances are measured from here instead of from the player.
        internal Vector3? From;
        internal float Within=float.MaxValue;
        // Metres between the middles of two places on offer.
        internal float Apart;
        // One cell that needs a foundation counts like so many metres.
        internal float Fill=2;
        internal Func<SiteOption,bool> Accept;
        internal SiteTiles Tiles;
    }

    // Where the middle of a plan may stand, in tiles of a few degrees. Fine
    // enough for a picture of the planet, and small enough to draw.
    internal sealed class SiteTiles {
        internal const int Step=4;
        const int Rows=180/Step;
        readonly byte[][] cells=new byte[Rows][];
        internal SiteTiles(){
            for(int i=0;i<Rows;i++)cells[i]=new byte[Math.Max(1,(int)Math.Round(360.0/Step*Math.Cos(Middle(i))))];
        }
        static double Middle(int row){return ((row+.5)*Step-90)*Math.PI/180;}
        // Both in radians.
        internal void Add(double lat,double lng,bool dry){
            var line=cells[Math.Max(0,Math.Min(Rows-1,(int)((lat*180/Math.PI+90)/Step)))];
            double turn=lng/(2*Math.PI);
            int at=Math.Min(line.Length-1,(int)((turn-Math.Floor(turn))*line.Length));
            if(line[at]<2)line[at]=(byte)(dry?2:1);
        }
        internal void Each(Action<Vector3,bool> visit){
            for(int i=0;i<Rows;i++)for(int k=0;k<cells[i].Length;k++)
                if(cells[i][k]>0)visit(SiteSearch.Dir((k+.5)*2*Math.PI/cells[i].Length,Middle(i)),cells[i][k]==2);
        }
    }

    // Free ground near the player, on the game's own grid. A planet has bands
    // of latitude. Each band has its own number of cells round the planet, so
    // a cell is narrower towards the pole side and jumps back at the next
    // band. A blueprint must stay inside one band. Smaller planets have fewer
    // and shorter bands.
    internal sealed class SiteSearch {
        // East to west width of the narrowest cell outside the polar caps.
        internal const float Narrow=1.04f;
        internal const float Reach=120;
        // How far the middle of a sheet may be from the player. A sheet that
        // goes round half the planet only has to begin where they stand.
        internal static float ReachFor(int cells){return Math.Max(Reach,cells*.63f);}
        // How much ground to read for it, at most the way round to the far side.
        internal static float RangeFor(int cells,float planetRadius){
            return Math.Min(planetRadius*3.2f,ReachFor(cells)+cells*.7f+8);
        }
        // Grid lines must stay between Low and High, bodies may reach further.
        // A few spare rows on both sides show what stands behind the edge.
        const int Spare=8;
        sealed class Band {
            internal int Low,High,Around,First,Columns;
            // Goes all the way round, so the last column touches the first.
            internal bool Ring;
            internal bool[] Blocked,Wet;
            internal int[] BlockedSum,WetSum;
            internal int Base {get{return Low-Spare;}}
            internal int Lines {get{return High-Low+1;}}
            internal int Rows {get{return Lines+2*Spare;}}
            internal int At(int row,int column){return row*Columns+column;}
        }
        // Where the player lets plans stand, in degrees on both sides of the
        // equator. Then a place may be on the far side of the planet as well.
        internal double Low=0,High=90;
        internal bool Everywhere;
        internal float Radius {get{return radius;}}
        bool Inside(int row,int h){
            double line=latRad*180/Math.PI;
            int near=row<=0&&row+h>0?0:Math.Min(Math.Abs(row),Math.Abs(row+h-1));
            return near*line>=Low-1e-6&&Math.Max(Math.Abs(row),Math.Abs(row+h-1))*line<=High+1e-6;
        }
        readonly int segment;
        readonly float radius,latCell;
        readonly double latRad;
        readonly Vector3 origin;
        readonly double originLat,originLng;
        readonly List<Band> bands=new List<Band>();
        readonly List<Vector3> refused=new List<Vector3>();
        const float RefusedNear=30;

        internal SiteSearch(int segments,float planetRadius,Vector3 player,float range){
            segment=segments;radius=planetRadius+.2f;origin=player.normalized;
            latRad=2*Math.PI/(segment*5);
            latCell=(float)(radius*latRad);
            originLat=Math.Asin(Math.Max(-1,Math.Min(1,origin.y)));
            originLng=BlueprintUtils.GetLongitudeRad(origin);
            // Leave out the caps, where a cell row has no room for a factory.
            int polar=segment*5/4-Math.Max(4,segment/20);
            int middle=(int)Math.Round(originLat/latRad),span=(int)Math.Ceiling(range/latCell);
            int low=Math.Max(-polar,middle-span),high=Math.Min(polar,middle+span);
            for(int row=low;row<=high;){
                int around=Around(row),end=row;
                while(end<high&&Around(end+1)==around)end++;
                double narrow=radius*Math.Cos(Math.Max(Math.Abs(row),Math.Abs(end))*latRad)*2*Math.PI/around;
                int half=Math.Min(around/2-2,(int)Math.Ceiling(range/Math.Max(.4,narrow)));
                bool ring=half>=around/2-2;
                var band=new Band{Low=row,High=end,Around=around,Columns=ring?around:2*half+1,Ring=ring,
                    First=(int)Math.Round(originLng*around/(2*Math.PI))-(ring?around/2:half)};
                band.Blocked=new bool[band.Rows*band.Columns];
                band.Wet=new bool[band.Rows*band.Columns];
                bands.Add(band);
                row=end+1;
            }
        }
        // The integer overload is the only one that honours the planet size.
        int Around(int row){return 5*BlueprintUtils.GetLongitudeSegmentCount(row,segment);}
        internal static Vector3 Dir(double lng,double lat){
            double c=Math.Cos(lat);
            // GetLongitudeRad measures from -z towards +x.
            return new Vector3((float)(c*Math.Sin(lng)),(float)Math.Sin(lat),(float)(-c*Math.Cos(lng)));
        }
        Vector3 Point(Band band,double row,double column){
            return Dir(column*2*Math.PI/band.Around,row*latRad);
        }

        // An upright body: half extents along its own right and forward.
        internal void Block(Vector3 pos,Vector3 right,Vector3 forward,float x,float z,float gap){
            // Half a cell more, so a body between four grid points marks one.
            x+=gap+.65f;z+=gap+.65f;
            double reach=Math.Sqrt(x*x+z*z);
            var up=pos.normalized;
            double lat=Math.Asin(Math.Max(-1,Math.Min(1,up.y))),lng=BlueprintUtils.GetLongitudeRad(up);
            foreach(var band in bands){
                band.BlockedSum=null;
                int from=Math.Max(band.Base,(int)Math.Floor((lat*radius-reach)/latCell));
                int to=Math.Min(band.High+Spare,(int)Math.Ceiling((lat*radius+reach)/latCell));
                for(int row=from;row<=to;row++){
                    double cell=radius*Math.Cos(row*latRad)*2*Math.PI/band.Around;
                    double column=Near(lng*band.Around/(2*Math.PI),band);
                    int a=(int)Math.Floor(column-reach/cell),b=(int)Math.Ceiling(column+reach/cell);
                    if(band.Ring)b=Math.Min(b,a+band.Columns-1);
                    else{a=Math.Max(band.First,a);b=Math.Min(band.First+band.Columns-1,b);}
                    for(int k=a;k<=b;k++){
                        int at=band.At(row-band.Base,band.Ring?((k-band.First)%band.Columns+band.Columns)%band.Columns:k-band.First);
                        if(band.Blocked[at])continue;
                        var d=Point(band,row,k)*radius-up*radius;
                        if(Math.Abs(Vector3.Dot(d,right))<=x&&Math.Abs(Vector3.Dot(d,forward))<=z)band.Blocked[at]=true;
                    }
                }
            }
        }
        internal void Block(Vector3 pos,float size,float gap){
            var up=pos.normalized;
            var east=Vector3.Cross(Vector3.up,up).normalized;
            if(east.sqrMagnitude<.2f)east=Vector3.right;
            Block(pos,east,Vector3.Cross(up,east).normalized,size,size,gap);
        }
        // A place the game has turned down: the middle of a sheet may not come
        // back to it, but may stand beside it.
        internal void Refuse(Vector3 middle){refused.Add(middle);}
        // The seam at 180 degrees must not split a neighbourhood.
        static double Near(double column,Band band){
            double middle=band.First+band.Columns/2;
            return column-Math.Round((column-middle)/band.Around)*band.Around;
        }
        // wet(direction) tells whether a cell needs a foundation.
        internal void Ground(Func<Vector3,bool> wet,Func<bool> stop=null){
            foreach(var band in bands){
                band.WetSum=null;
                for(int row=0;row<band.Rows;row++){
                    if(stop!=null&&stop())return;
                    for(int k=0;k<band.Columns;k++)
                        if(wet(Point(band,row+band.Base,k+band.First)))band.Wet[band.At(row,k)]=true;
                }
            }
        }
        // Where the game puts the part at this offset. Turned plans start from
        // another corner and swap their directions, see BlueprintUtils.
        internal Vector3 Part(SiteOption v,float x,float y){
            var corner=v.Pos.normalized;
            int row=(int)Math.Round(Math.Asin(Math.Max(-1,Math.Min(1,corner.y)))/latRad),quarter=(int)(v.Yaw/89.9f);
            bool west=quarter==1||quarter==2,down=quarter==2||quarter==3;
            var step=BlueprintUtils.TransitionWidthAndHeight(v.Yaw,x,y);
            return Dir(BlueprintUtils.GetLongitudeRad(corner)+step.x*2*Math.PI/Around(row)*(west?-1:1),(row+step.y*(down?-1:1))*latRad);
        }
        static int[] Sum(bool[] cells,int rows,int columns){
            var sum=new int[(rows+1)*(columns+1)];
            for(int r=0;r<rows;r++){
                int line=0;
                for(int c=0;c<columns;c++){
                    if(cells[r*columns+c])line++;
                    sum[(r+1)*(columns+1)+c+1]=sum[r*(columns+1)+c+1]+line;
                }
            }
            return sum;
        }
        static int Count(int[] sum,Band band,int r0,int c0,int r1,int c1){
            int n=band.Columns+1;
            if(c0<0)return Count(sum,band,r0,c0+band.Columns,r1,band.Columns-1)+Count(sum,band,r0,0,r1,c1);
            if(c1>=band.Columns)return Count(sum,band,r0,c0,r1,band.Columns-1)+Count(sum,band,r0,0,r1,c1-band.Columns);
            return sum[(r1+1)*n+c1+1]-sum[r0*n+c1+1]-sum[(r1+1)*n+c0]+sum[r0*n+c0];
        }

        // Nearest first. Later options keep some distance from earlier ones, so
        // a failed check does not lead to the same spot moved by one cell.
        // The page adds the limits of its own machines, belts and poles: rows
        // with cells too narrow or too wide for it are passed over.
        internal List<SiteOption> Find(Footprint plan,int gap,bool dry,int limit,BlueprintData page=null,SiteWish wish=null){
            if(wish==null)wish=new SiteWish();
            double fromLat=originLat,fromLng=originLng;
            if(wish.From.HasValue){
                var from=wish.From.Value.normalized;
                fromLat=Math.Asin(Math.Max(-1,Math.Min(1,from.y)));fromLng=BlueprintUtils.GetLongitudeRad(from);
            }
            var found=new List<SiteOption>();
            var fits=page==null?null:new[]{new LatitudeFit(page,false,segment),new LatitudeFit(page,true,segment)};
            foreach(var band in bands){
                if(band.BlockedSum==null)band.BlockedSum=Sum(band.Blocked,band.Rows,band.Columns);
                if(band.WetSum==null)band.WetSum=Sum(band.Wet,band.Rows,band.Columns);
                var ring=new LatitudeBand(band.Low,band.High,band.Around,segment);
                for(int turn=0;turn<(fits==null?2:4);turn++){
                    bool side=turn%2==1,flip=turn>1;
                    int w=side?plan.Height:plan.Width,h=side?plan.Width:plan.Height;
                    if(h>band.Lines||w+2*gap>band.Columns)continue;
                    // Which overhang faces where once the plan is turned.
                    float west=side?plan.North:plan.West,east=side?plan.South:plan.East;
                    float south=side?plan.West:plan.South,north=side?plan.East:plan.North;
                    if(flip){float t=west;west=east;east=t;t=south;south=north;north=t;}
                    int below=Math.Min(Spare,Cells(south,latCell)+gap),above=Math.Min(Spare,Cells(north,latCell)+gap);
                    double most=Math.Min(wish.Within,Everywhere?double.MaxValue:ReachFor(Math.Max(w,h)));
                    // Neighbouring columns say little new on a whole planet.
                    int step=Everywhere?3:1;
                    for(int row=0;row+h<=band.Lines;row++){
                        bool inside=Inside(row+band.Low,h);
                        if(!inside&&wish.Tiles==null)continue;
                        // Standing on its head only helps where the plan does not fit upright.
                        if(fits!=null&&(!fits[turn%2].At(ring,row+band.Low,flip)||flip&&fits[turn%2].At(ring,row+band.Low)))continue;
                        double far=Math.Max(Math.Abs(row+band.Low),Math.Abs(row+band.Low+h-1))*latRad;
                        double cell=radius*Math.Cos(far)*2*Math.PI/band.Around;
                        int left=Cells(west,cell)+gap,right=Cells(east,cell)+gap;
                        double y=((row+band.Low+(h-1)*.5)*latRad-fromLat)*radius;
                        double wide=radius*Math.Cos((row+band.Low+(h-1)*.5)*latRad)*2*Math.PI/band.Around;
                        double here=Near(fromLng*band.Around/(2*Math.PI),band)-band.First;
                        int r0=row+Spare-below,r1=row+Spare+h-1+above;
                        if(left+w+right>band.Columns)continue;
                        // Any column can be the first one of a full ring.
                        int first=band.Ring?0:left,last=band.Ring?band.Columns-1:band.Columns-w-right;
                        for(int k=first;k<=last;k+=step){
                            double x=k+(w-1)*.5-here;
                            x=(x-Math.Round(x/band.Around)*band.Around)*wide;
                            double distance=Math.Sqrt(x*x+y*y);
                            if(distance>most)continue;
                            if(Count(band.BlockedSum,band,r0,k-left,r1,k+w-1+right)>0)continue;
                            int wet=Count(band.WetSum,band,row+Spare,k,row+Spare+h-1,k+w-1);
                            if(wish.Tiles!=null)wish.Tiles.Add((row+band.Low+(h-1)*.5)*latRad,(k+band.First+(w-1)*.5)*2*Math.PI/band.Around,wet==0);
                            if(dry&&wet>0||!inside)continue;
                            // The game hangs the plan from its first corner, which
                            // goes round with the plan: south-west, south-east,
                            // north-east, north-west.
                            var corner=Point(band,row+band.Low+(flip?h-1:0),k+band.First+(turn==1||turn==2?w-1:0));
                            found.Add(new SiteOption{Pos=corner*radius,Yaw=turn*90,Wet=wet,Distance=(float)distance,
                                Center=Point(band,row+band.Low+(h-1)*.5,k+band.First+(w-1)*.5)*radius});
                        }
                    }
                }
            }
            var chosen=new List<SiteOption>();
            foreach(var v in found.OrderBy(v=>v.Wet*wish.Fill+v.Distance+(v.Yaw>0?LatitudeFit.TurnCost:0))){
                if(chosen.Any(q=>wish.Apart>0?(q.Center-v.Center).sqrMagnitude<wish.Apart*wish.Apart:q.Yaw==v.Yaw&&(q.Center-v.Center).sqrMagnitude<30))continue;
                if(refused.Any(q=>(q-v.Center).sqrMagnitude<RefusedNear*RefusedNear))continue;
                if(wish.Accept!=null&&!wish.Accept(v))continue;
                chosen.Add(v);
                if(chosen.Count>=limit)break;
            }
            return chosen;
        }
        static int Cells(float metres,double cell){return (int)Math.Ceiling(Math.Max(0,metres)/cell-.05);}
    }
}
