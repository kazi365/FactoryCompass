using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // One place on the grid: the row under the plan's lowest line. A flipped
    // plan stands on its head, so its lines count down from the top.
    internal sealed class LatitudeSpot {
        internal readonly LatitudeBand Band;
        internal readonly int Row,Rows;
        internal readonly bool Flip;
        internal LatitudeSpot(LatitudeBand band,int row,int rows,bool flip){Band=band;Row=row;Rows=rows;Flip=flip;}
        internal double RowOf(double line){return Flip?Row+Rows-1-line:Row+line;}
        internal double LineOf(double row){return Flip?Row+Rows-1-row:row-Row;}
        // Width of a cell on this line of the plan against its height.
        internal double Ratio(double line){return Band.Cell(RowOf(line))/Latitude.Row;}
        internal double Degrees(double line){return Band.Degrees(RowOf(line));}
    }

    // Where on a planet one blueprint can stand: in one band, with every pair
    // of neighbours clear of each other, sorters and belts within reach and
    // one power grid. The rules are those of the game's paste check, in metres.
    internal sealed class LatitudeFit {
        const double Slim=.97,Broad=1.65,Even=Latitude.Row;
        internal readonly int Rows;
        readonly int columns,segments,far;
        readonly BlueprintBuilding[] parts;
        readonly double[] px,py;
        readonly int[] turns;
        // What the sorters on a line, and the power poles, ask of its cells.
        readonly double[] need,most;
        struct Use {internal LatitudePair Pair;internal int Line,From,To;}
        readonly List<Use> uses=new List<Use>();
        readonly Dictionary<long,Dictionary<long,LatitudePair>> pairs=new Dictionary<long,Dictionary<long,LatitudePair>>();
        readonly HashSet<long> placed=new HashSet<long>();
        int kinds;
        readonly sbyte[] starts;
        internal LatitudeFit(BlueprintData page,bool turned=false,int segments=Latitude.Stock){
            this.segments=segments;
            parts=page.buildings;
            Rows=turned?page.dragBoxSize_x:page.dragBoxSize_y;
            columns=turned?page.dragBoxSize_y:page.dragBoxSize_x;
            need=new double[Rows];most=Enumerable.Repeat(Broad,Rows).ToArray();
            far=segments*5/4+Rows+2;starts=new sbyte[2*far+1];
            px=new double[parts.Length];py=new double[parts.Length];turns=new int[parts.Length];
            for(int i=0;i<parts.Length;i++){
                var b=parts[i];
                px[i]=turned?page.dragBoxSize_y-1-b.localOffset_y:b.localOffset_x;
                py[i]=turned?b.localOffset_x:b.localOffset_y;
                turns[i]=((int)Math.Round(b.yaw/90)+(turned?3:0)+4)%4;
            }
            var at=new Dictionary<BlueprintBuilding,int>();
            for(int i=0;i<parts.Length;i++)at[parts[i]]=i;
            Bodies();Steps(at);Sorters(at,turned);Towers();Power();
        }
        int Line(double y){return (int)Math.Max(0,Math.Min(Rows-1,Math.Round(y)));}
        void Narrow(double y,double width){int k=Line(y);if(width>need[k]&&width<=Even+.0005)need[k]=width;}
        void Wide(double y,double width){int k=Line(y);if(width<most[k]&&width>=Even-.0005)most[k]=width;}
        // The same pair on the same line counts once, and a pair that is the
        // same elsewhere is only worked out once.
        void Add(LatitudePair.Rule rule,int from,int to,int piece,LatitudeBox a,LatitudeBox b,double limit){
            int line=(int)Math.Floor(py[from]+1e-6);
            double fraction=py[from]-line,dx=px[to]-px[from],dy=py[to]-py[from];
            long shape=((((long)rule*16+piece)*32768+parts[from].itemId*4+turns[from])*32768+parts[to].itemId*4+turns[to])*128+(long)Math.Round(fraction*100);
            long place=(((long)Math.Round(dx*500)+32768)*65536+(long)Math.Round(dy*500)+32768)*1048576+(long)Math.Round(limit*1000);
            Dictionary<long,LatitudePair> group;
            if(!pairs.TryGetValue(shape,out group))pairs[shape]=group=new Dictionary<long,LatitudePair>();
            LatitudePair pair;
            if(!group.TryGetValue(place,out pair)){
                group[place]=pair=new LatitudePair(rule,a,b,fraction,dx,dy,limit,segments);
                pair.Number=kinds++;
            }
            if(placed.Add(pair.Number*1000L+line))uses.Add(new Use{Pair=pair,Line=line,From=from,To=to});
        }
        LatitudeBox Turned(int i,double[] b){
            int c=new[]{1,0,-1,0}[turns[i]],s=new[]{0,1,0,-1}[turns[i]];
            bool side=turns[i]%2==1;
            return new LatitudeBox{E=b[0]*c+b[1]*s,N=b[1]*c-b[0]*s,W=side?b[3]:b[2],H=side?b[2]:b[3],Low=b[4],High=b[5]};
        }
        struct Solid {internal int Id,Piece;internal LatitudeBox Box;}
        // Rotation and the bend of a row, at most, for parts so many cells apart.
        internal static double Lean(double dx){return Math.Abs(dx)*.029;}
        internal static double Bend(double dx){return dx*dx*.0145;}
        void Bodies(){
            var solid=new List<Solid>();
            var belts=new Dictionary<int,List<int>>();
            for(int i=0;i<parts.Length;i++){
                var b=parts[i];
                if(Stock.IsBelt(b.itemId)){
                    int row=(int)Math.Round(py[i]);List<int> line;
                    if(!belts.TryGetValue(row,out line))belts[row]=line=new List<int>();
                    line.Add(i);
                }else if(b.localOffset_z<.5f){
                    int piece=0;
                    foreach(var k in Latitude.Body(b.itemId))solid.Add(new Solid{Id=i,Piece=piece++,Box=Turned(i,k)});
                }
            }
            foreach(var line in belts.Values)line.Sort((a,b)=>px[a].CompareTo(px[b]));
            var docks=Docks();
            solid.Sort((a,b)=>py[a.Id].CompareTo(py[b.Id]));
            for(int i=0;i<solid.Count;i++){
                var s=solid[i];var a=s.Box;
                for(int j=i+1;j<solid.Count&&(py[solid[j].Id]-py[s.Id])*Latitude.Row<12;j++){
                    var t=solid[j];var b=t.Box;
                    double dx=px[t.Id]-px[s.Id],dy=py[t.Id]-py[s.Id];
                    if(t.Id==s.Id||a.Low>=b.High||b.Low>=a.High||
                        Math.Abs(dx)*Slim>a.W+b.W+Math.Abs(b.E-a.E)+(a.H+b.H)*Lean(dx)+.05||
                        dy*Latitude.Row>a.H+b.H+Math.Abs(b.N-a.N)+(a.W+b.W)*Lean(dx)+Bend(dx)+.05)continue;
                    Add(LatitudePair.Rule.Bodies,s.Id,t.Id,s.Piece*4+t.Piece,a,b,0);
                }
                var item=parts[s.Id];
                // A coater stands on its lane and under the one with
                // proliferator, and is too slim for the lanes beside it.
                if(item.itemId==GameIds.SprayCoater)continue;
                // Lanes run into a tower under its docks and close along a
                // fractionator. The game lets the three cells next to the
                // building they are wired to pass, and no other belt.
                HashSet<BlueprintBuilding> lanes;
                docks.TryGetValue(item,out lanes);
                double wide=a.W+Math.Abs(a.E)+LatitudePair.Ball+.03,reach=wide/Slim,bend=Bend(reach)+.03;
                int low=(int)Math.Floor(py[s.Id]+(a.N-a.H-LatitudePair.Ball-bend)/Latitude.Row);
                int high=(int)Math.Ceiling(py[s.Id]+(a.N+a.H+LatitudePair.Ball+bend)/Latitude.Row);
                for(int row=low;row<=high;row++){
                    List<int> line;if(!belts.TryGetValue(row,out line))continue;
                    for(int k=First(line,px[s.Id]-reach);k<line.Count&&px[line[k]]<=px[s.Id]+reach;k++){
                        var b=parts[line[k]];
                        if(b.outputObj==item||b.inputObj==item||lanes!=null&&lanes.Contains(b))continue;
                        double z=b.localOffset_z*4/3+.2;
                        if(z+LatitudePair.Ball<=a.Low||z-LatitudePair.Ball>=a.High)continue;
                        Add(LatitudePair.Rule.Belt,s.Id,line[k],s.Piece,a,new LatitudeBox(),0);
                    }
                }
            }
        }
        // The cells of every lane that may touch the building it ends at.
        Dictionary<BlueprintBuilding,HashSet<BlueprintBuilding>> Docks(){
            var all=new Dictionary<BlueprintBuilding,HashSet<BlueprintBuilding>>();
            var before=new Dictionary<BlueprintBuilding,List<BlueprintBuilding>>();
            Action<BlueprintBuilding,BlueprintBuilding> add=(end,belt)=>{
                HashSet<BlueprintBuilding> set;
                if(!all.TryGetValue(end,out set))all[end]=set=new HashSet<BlueprintBuilding>();
                set.Add(belt);
            };
            foreach(var b in parts)if(Stock.IsBelt(b.itemId)&&b.outputObj!=null&&Stock.IsBelt(b.outputObj.itemId)){
                List<BlueprintBuilding> list;
                if(!before.TryGetValue(b.outputObj,out list))before[b.outputObj]=list=new List<BlueprintBuilding>();
                list.Add(b);
            }
            foreach(var b in parts){
                if(!Stock.IsBelt(b.itemId))continue;
                if(b.outputObj!=null&&!Stock.IsBelt(b.outputObj.itemId)){
                    var step=new List<BlueprintBuilding>{b};
                    for(int k=0;k<3;k++){
                        var next=new List<BlueprintBuilding>();
                        foreach(var c in step){
                            add(b.outputObj,c);List<BlueprintBuilding> list;
                            if(before.TryGetValue(c,out list))next.AddRange(list);
                        }
                        step=next;
                    }
                }
                if(b.inputObj!=null&&!Stock.IsBelt(b.inputObj.itemId)){
                    var c=b;
                    for(int k=0;k<3&&c!=null&&Stock.IsBelt(c.itemId);k++){add(b.inputObj,c);c=c.outputObj;}
                }
            }
            return all;
        }
        int First(List<int> line,double x){
            int a=0,b=line.Count;
            while(a<b){int m=(a+b)/2;if(px[line[m]]<x)a=m+1;else b=m;}
            return a;
        }
        void Steps(Dictionary<BlueprintBuilding,int> at){
            for(int i=0;i<parts.Length;i++){
                var b=parts[i];
                if(!Stock.IsBelt(b.itemId)||b.outputObj==null)continue;
                int j;if(!at.TryGetValue(b.outputObj,out j))continue;
                double dx=px[j]-px[i],dy=(py[j]-py[i])*Latitude.Row,dz=(parts[j].localOffset_z-b.localOffset_z)*4/3;
                double limit=(Stock.IsBelt(parts[j].itemId)?5.3:16)-dz*dz;
                if(Math.Abs(dx)<.01||dx*dx*Broad*Broad+dy*dy<limit)continue;
                Add(LatitudePair.Rule.Step,i,j,0,new LatitudeBox(),new LatitudeBox(),limit);
            }
        }
        struct Arm {internal double Bx,By,Sax,Say,Sbx,Sby,Rise;internal bool BeltA,BeltB,LongA,LongB;internal int Face;}
        static readonly int[] east={0,1,0,-1},north={1,0,-1,0};
        // The game snaps a sorter to the socket of its machine, in metres,
        // and slides the end on the belt along. Then it counts cells between
        // both ends.
        static bool Reaches(Arm a,double w){
            double ax=0,ay=0,bx=a.Bx*w,by=a.By*Latitude.Row;
            int fx=east[a.Face],fy=north[a.Face];
            double grid=fx!=0?w:Latitude.Row;
            if(!a.BeltA){
                double ox=a.Sax,oy=a.Say,mx=ax-ox*w/Latitude.Unit,my=ay-oy*Latitude.Row/Latitude.Unit;
                double vx=mx+ox-ax,vy=my+oy-ay;
                if(!Snapped(vx,vy,fx,fy,grid))return false;
                ax+=vx;ay+=vy;
                if(a.BeltB&&!a.LongB){double t=vx*fx+vy*fy;bx+=vx-fx*t;by+=vy-fy*t;}
                if((bx-ax)*fx+(by-ay)*fy<0)return false;
            }
            if(!a.BeltB){
                double ox=a.Sbx,oy=a.Sby,mx=bx-ox*w/Latitude.Unit,my=by-oy*Latitude.Row/Latitude.Unit;
                double vx=mx+ox-bx,vy=my+oy-by;
                if(!Snapped(vx,vy,fx,fy,grid))return false;
                bx+=vx;by+=vy;
                if(a.BeltA&&!a.LongA){double t=vx*fx+vy*fy;ax+=vx-fx*t;ay+=vy-fy*t;}
                if((bx-ax)*fx+(by-ay)*fy<0)return false;
            }
            double dx=bx-ax,dy=by-ay,flat=Math.Sqrt(dx*dx+dy*dy),length=Math.Sqrt(flat*flat+a.Rise*a.Rise);
            bool both=a.BeltA&&a.BeltB,none=!a.BeltA&&!a.BeltB;
            if(length>(both?5:none?7.5:5.5)||length<(both?.4:none?.9:.6))return false;
            double sum=Math.Abs(dx)+Math.Abs(dy),cell=sum<1e-6?Latitude.Row:(w*Math.Abs(dx)+Latitude.Row*Math.Abs(dy))/sum;
            double cells=flat/cell,rise=a.Rise/.2;
            if(cells>(both?3.2:none?3.799:3.499)||Math.Sqrt(cells*cells+rise*rise)<(both?.8:none?1.451:.88))return false;
            // At most 24 degrees off the socket's own direction.
            return flat<1e-6||(dx*fx+dy*fy)/flat>.9135;
        }
        static bool Snapped(double vx,double vy,int fx,int fy,double grid){
            double off=Math.Sqrt(vx*vx+vy*vy)/grid,side=Math.Abs(vx*fy-vy*fx);
            return off<=.8||side<.1&&off<=1.6;
        }
        void Sorters(Dictionary<BlueprintBuilding,int> at,bool turned){
            var known=new Dictionary<string,double[]>();
            var shapes=new Dictionary<string,int>();var arms=new List<LatitudeArm>();var shape=new List<int>();var ids=new List<int>();
            for(int i=0;i<parts.Length;i++){
                var b=parts[i];
                if(!Stock.IsArm(b.itemId)||b.inputObj==null||b.outputObj==null)continue;
                int from=at[b.inputObj],to=at[b.outputObj];
                double x2=turned?b.localOffset_y+px[i]-b.localOffset_y2:b.localOffset_x2,y2=turned?b.localOffset_x2:b.localOffset_y2;
                var a=new Arm{Bx=x2-px[i],By=y2-py[i],Face=turns[i],BeltA=Stock.IsBelt(b.inputObj.itemId),BeltB=Stock.IsBelt(b.outputObj.itemId),
                    Rise=Math.Abs(b.localOffset_z2-b.localOffset_z)*4/3,LongA=turns[from]%2==turns[i]%2,LongB=turns[to]%2==turns[i]%2};
                if(!a.BeltA){a.Sax=(px[i]-px[from])*Latitude.Unit;a.Say=(py[i]-py[from])*Latitude.Unit;}
                if(!a.BeltB){a.Sbx=(x2-px[to])*Latitude.Unit;a.Sby=(y2-py[to])*Latitude.Unit;}
                string key=string.Join(" ",new[]{a.Bx,a.By,a.Sax,a.Say,a.Sbx,a.Sby,a.Rise}.Select(v=>Math.Round(v*50).ToString()).ToArray())+
                    a.Face+(a.BeltA?a.LongA?"l":"b":"m")+(a.BeltB?a.LongB?"l":"b":"m");
                int number;
                if(!shapes.TryGetValue(key,out number)){
                    shapes[key]=number=arms.Count;
                    arms.Add(new LatitudeArm{X=a.Bx,Y=a.By,Face=a.Face,BeltA=a.BeltA,BeltB=a.BeltB,LongA=a.LongA,LongB=a.LongB,
                        Ax=px[from]-px[i],Ay=py[from]-py[i],Asx=a.Sax,Asy=a.Say,Bx=px[to]-px[i],By=py[to]-py[i],Bsx=a.Sbx,Bsy=a.Sby});
                }
                ids.Add(i);shape.Add(number);
                double[] range;
                if(!known.TryGetValue(key,out range)){
                    range=new[]{Even,Even};
                    if(!Reaches(a,Even)){range[0]=9;range[1]=0;}
                    else{
                        while(range[0]>Slim&&Reaches(a,range[0]-.004))range[0]-=.004;
                        while(range[1]<Broad&&Reaches(a,range[1]+.004))range[1]+=.004;
                    }
                    known[key]=range;
                }
                if(range[0]>Slim)Narrow(py[i],range[0]);
                if(range[1]<Broad)Wide(py[i],range[1]);
            }
            Crowded(ids,shape,arms);
        }
        // Sorters must not touch each other either. The game overlooks what
        // else a sorter passes in the same plan.
        void Crowded(List<int> ids,List<int> shape,List<LatitudeArm> arms){
            const int Side=4;
            var near=new Dictionary<long,List<int>>();
            for(int k=0;k<ids.Count;k++){
                int i=ids[k];var a=arms[shape[k]];
                double x=px[i]+a.X*.5,y=py[i]+a.Y*.5;
                int column=(int)Math.Floor(x/Side),row=(int)Math.Floor(y/Side);
                for(int u=-1;u<=1;u++)for(int v=-1;v<=1;v++){
                    List<int> list;if(!near.TryGetValue((column+u)*65536L+row+v,out list))continue;
                    foreach(int o in list){
                        int j=ids[o];var b=arms[shape[o]];
                        double sx=Math.Abs(x-px[j]-b.X*.5),sy=Math.Abs(y-py[j]-b.Y*.5);
                        // Half of each one, what it reaches further and what moves it.
                        if(sx>(Math.Abs(a.X)+Math.Abs(b.X))*.5+1.6||sy>(Math.Abs(a.Y)+Math.Abs(b.Y))*.5+1.6||
                            Math.Abs(parts[i].localOffset_z-parts[j].localOffset_z)>.9f&&Math.Abs(parts[i].localOffset_z2-parts[j].localOffset_z2)>.9f)continue;
                        int low=py[j]<py[i]?o:k,high=low==o?k:o;
                        Meet(ids[low],ids[high],shape[low],shape[high],arms);
                    }
                }
                long key=column*65536L+row;List<int> own;
                if(!near.TryGetValue(key,out own))near[key]=own=new List<int>();
                own.Add(k);
            }
        }
        void Meet(int from,int to,int one,int two,List<LatitudeArm> arms){
            int line=(int)Math.Floor(py[from]+1e-6);
            double fraction=py[from]-line,dx=px[to]-px[from],dy=py[to]-py[from];
            long kind=-1-(one*65536L+two)*128-(long)Math.Round(fraction*100);
            long place=((long)Math.Round(dx*500)+32768)*65536+(long)Math.Round(dy*500)+32768;
            Dictionary<long,LatitudePair> group;
            if(!pairs.TryGetValue(kind,out group))pairs[kind]=group=new Dictionary<long,LatitudePair>();
            LatitudePair pair;
            if(!group.TryGetValue(place,out pair)){
                group[place]=pair=new LatitudePair(arms[one],arms[two],fraction,dx,dy,segments);
                pair.Number=kinds++;
            }
            if(placed.Add(pair.Number*1000L+line))uses.Add(new Use{Pair=pair,Line=line,From=from,To=to});
        }
        void Towers(){
            var towers=Enumerable.Range(0,parts.Length).Where(i=>Layout.Tower(parts[i].itemId)).ToArray();
            for(int i=0;i<towers.Length;i++)for(int j=0;j<i;j++){
                bool far=parts[towers[i]].itemId==GameIds.ILS||parts[towers[j]].itemId==GameIds.ILS;
                Gap(towers[i],towers[j],far?29:15);
                if(Math.Abs(px[towers[i]]-px[towers[j]])>=SeamFrom)
                    seam.Add(new[]{Math.Abs(px[towers[i]]-px[towers[j]]),py[towers[i]],py[towers[j]],far?29:15});
            }
            var poles=Enumerable.Range(0,parts.Length).Where(i=>{double l,c;return Latitude.Node(parts[i].itemId,out l,out c);}).ToArray();
            for(int i=0;i<poles.Length;i++)for(int j=0;j<i;j++)Gap(poles[i],poles[j],3.5);
        }
        void Gap(int a,int b,double metres){
            double dx=(px[a]-px[b])*Slim,dy=(py[a]-py[b])*Latitude.Row,safe=metres+.1;
            if(dx*dx+dy*dy>safe*safe)return;
            Add(LatitudePair.Rule.Apart,a,b,0,new LatitudeBox(),new LatitudeBox(),metres);
        }
        // Wide cells pull poles apart. One limit holds for the whole plan.
        void Power(){
            var nodes=new List<int>();var links=new List<double>();var covers=new List<double>();
            for(int i=0;i<parts.Length;i++){
                double link,cover;if(!Latitude.Node(parts[i].itemId,out link,out cover))continue;
                nodes.Add(i);links.Add(link-.05);covers.Add(cover-.05);
            }
            if(nodes.Count==0)return;
            var users=Enumerable.Range(0,parts.Length).Where(i=>{
                var b=parts[i];
                return Stock.IsArm(b.itemId)||Layout.Tower(b.itemId)||(b.recipeId>0||b.itemId==GameIds.Fractionator)&&b.localOffset_z<.5f||
                    b.itemId==GameIds.SprayCoater||b.itemId==GameIds.Piler||b.itemId==GameIds.Dispenser;}).ToArray();
            if(Powered(nodes,links,covers,users,Broad))return;
            double low=Even,high=Broad;
            if(!Powered(nodes,links,covers,users,Even))low=0;
            else while(high-low>.001){
                double w=(low+high)/2;
                if(Powered(nodes,links,covers,users,w))low=w;else high=w;
            }
            for(int y=0;y<Rows;y++)Wide(y,low);
        }
        bool Powered(List<int> nodes,List<double> links,List<double> covers,int[] users,double w){
            Func<int,int,double> away=(a,b)=>{double x=(px[a]-px[b])*w,y=(py[a]-py[b])*Latitude.Row;return x*x+y*y;};
            foreach(int u in users){
                bool lit=false;
                for(int k=0;k<nodes.Count&&!lit;k++)lit=away(u,nodes[k])<=covers[k]*covers[k];
                if(!lit)return false;
            }
            var seen=new bool[nodes.Count];var queue=new Queue<int>();
            seen[0]=true;queue.Enqueue(0);int joined=1;
            while(queue.Count>0){
                int i=queue.Dequeue();
                for(int j=0;j<nodes.Count;j++){
                    if(seen[j])continue;
                    double link=Math.Max(links[i],links[j]);
                    if(away(nodes[i],nodes[j])<=link*link){seen[j]=true;joined++;queue.Enqueue(j);}
                }
            }
            return joined==nodes.Count;
        }
        // The plan's lowest line on this grid row. Flipped plans stand on
        // their head: in the north that is the upright plan in the south.
        internal bool At(LatitudeBand band,int row,bool flip=false){
            if(row<band.Low||row+Rows-1>band.High||!Round(band))return false;
            return Good(flip?-(row+Rows-1):row,band.Around);
        }
        // The ends of a wide plan must not meet behind the pole.
        bool Round(LatitudeBand band){return columns+10<=band.Around;}
        // Nor may the towers there come closer than the game allows.
        bool Seam(int start,int around){
            foreach(var pair in seam){
                double cell=Math.Min(Latitude.Cell(start+pair[1],around,segments),Latitude.Cell(start+pair[2],around,segments));
                double radius=around*cell/(2*Math.PI),north=(pair[1]-pair[2])*Latitude.Row;
                double east=2*radius*Math.Sin(Math.Min(Math.PI/2,(around-pair[0])*cell/(2*radius)));
                if(east*east+north*north<(pair[3]+.1)*(pair[3]+.1))return false;
            }
            return true;
        }
        // The outermost ring of the smallest zone is several hundred cells
        // round, so towers closer than this never meet on the far side.
        const int SeamFrom=100;
        readonly List<double[]> seam=new List<double[]>();
        bool Good(int start,int around){
            int k=start+far;
            if(k<0||k>=starts.Length)return false;
            if(starts[k]!=0)return starts[k]>0;
            bool good=Seam(start,around);
            for(int y=0;y<Rows&&good;y++)good=Suits(y,Latitude.Cell(start+y,around,segments));
            for(int i=0;i<uses.Count&&good;i++){
                var use=uses[i];
                if(use.Pair.Holds(start+use.Line,around))continue;
                // The next row will mostly fail for the same reason.
                good=false;uses[i]=uses[0];uses[0]=use;
            }
            starts[k]=(sbyte)(good?1:-1);
            return good;
        }
        bool Suits(int line,double cell){return cell>=need[line]-1e-4&&cell<=most[line]+1e-4;}
        // What stands in the way there. For checks and reports.
        internal List<string> Why(LatitudeBand band,int row,bool flip=false){
            var why=new List<string>();
            int start=flip?-(row+Rows-1):row;
            if(row<band.Low||row+Rows-1>band.High)why.Add("height "+Rows+" of "+band.Rows);
            if(!Round(band))why.Add("width "+columns+" of "+band.Around);
            for(int y=0;y<Rows;y++){
                double cell=Latitude.Cell(start+y,band.Around,segments);
                if(!Suits(y,cell))why.Add("line "+y+" cell "+cell.ToString("0.000")+" outside "+need[y].ToString("0.000")+"-"+most[y].ToString("0.000"));
            }
            if(!Seam(start,band.Around))why.Add("towers at the two ends");
            foreach(var u in uses.Where(u=>!u.Pair.Holds(start+u.Line,band.Around)))
                why.Add(u.Pair.Kind+" "+parts[u.From].itemId+" "+px[u.From]+","+py[u.From]+" / "+parts[u.To].itemId+" "+px[u.To]+","+py[u.To]);
            return why;
        }
        // What it costs to turn a plan when looking for a place, in metres.
        // The preview and the search for free ground both go by it.
        internal const double TurnCost=3;
        // The place whose middle is closest to a row. Null when there is none.
        internal LatitudeSpot Nearest(LatitudeBand[] bands,double middle){
            LatitudeSpot best=null;double least=double.MaxValue;
            foreach(var band in bands)for(int row=band.Low;row+Rows-1<=band.High;row++){
                double away=Math.Abs(row+(Rows-1)*.5-middle);
                if(away>=least)continue;
                bool flip=!At(band,row);
                if(flip&&((away+=TurnCost/Latitude.Row)>=least||!At(band,row,true)))continue;
                best=new LatitudeSpot(band,row,Rows,flip);least=away;
            }
            return best;
        }
        // Rows of the band where the plan can start, one way or the other.
        internal int Places(LatitudeBand band){
            int n=0;
            for(int row=band.Low;row+Rows-1<=band.High;row++)if(At(band,row)||At(band,row,true))n++;
            return n;
        }
        // At already mirrors a half-turn to the opposite hemisphere. Check
        // both roundings of the midpoint, including the band over the equator.
        // If the centre is a single row, require room to nudge the plan too.
        internal bool Fits(LatitudeZone zone){
            foreach(var band in zone.Bands){
                int free=band.Rows-Rows;
                if(free<0)return false;
                int lo=band.Low+free/2,hi=band.Low+(free+1)/2;
                if(lo==hi&&free>=2){lo--;hi++;}
                for(int row=lo;row<=hi;row++)
                    if(!At(band,row)||!At(band,row,true))return false;
            }
            return true;
        }
        // Only score final sheets that passed Fits. Spare rows beyond the
        // two central roundings make manual placement more forgiving.
        internal bool HasMargin(LatitudeZone zone){
            foreach(var band in zone.Bands){
                int free=band.Rows-Rows;
                if(free<2)return false;
                int lo=band.Low+free/2-1,hi=band.Low+(free+1)/2+1;
                if(!At(band,lo)||!At(band,hi)||!At(band,lo,true)||!At(band,hi,true))return false;
            }
            return true;
        }
        internal static bool Fits(BlueprintData page,LatitudeZone zone){
            return page.dragBoxSize_y<=zone.Rows&&new LatitudeFit(page,false,zone.Segments).Fits(zone);
        }
    }
}
