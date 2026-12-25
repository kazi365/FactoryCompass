using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // One recipe in rows that share the aisles between them. Aisles
        // alternate between two sets of lanes, so a row reaches one set on
        // its upper face and the other set on its lower face. A lane serves
        // the row above and the row below.
        internal sealed class DenseForm {
            internal int Rows,Sides,Split;
            internal double Score;
        }
        sealed class DenseLane {
            internal int Item;
            internal bool Out,Side;
            internal double PerMachine;
        }
        sealed class DenseAisle {
            internal DenseLane[] Lanes;
            // Socket index to lane, for the row above and the row below.
            internal int[] Upper,Lower;
            internal double Fill;
        }
        static readonly int[] densePitch={4,3,6,7,9,6};
        int DensePitch(Need stage){
            int kind=stage.Kind,pitch=densePitch[kind];
            if(s.Zone==null||s.Zone.Middle)return pitch;
            return Math.Max(pitch,s.Zone.BodyPitch(stage.Machines[0].FixedMachine,kind==5));
        }
        static int DenseNorth(int kind){return PadY(kind);}
        static int DenseSouth(int kind){return kind==3?2:PadY(kind);}
        static int DenseSockets(int kind){return kind==3?4:3;}
        // Rows between two machines of a kind that face the same way.
        static int DenseClose(int machine,bool turned){
            var body=Latitude.Body(machine);
            if(body.Length==0)return 6;
            Func<double[],double,double> edge=(b,side)=>turned?-b[0]+side*b[2]:b[1]+side*b[3];
            return Math.Max(4,(int)Math.Ceiling((body.Max(b=>edge(b,1))-body.Min(b=>edge(b,-1))+.03)/Latitude.Row));
        }
        // Where every row stands, and the first lane of the aisle above it.
        // Rows run from the top down. Aisle k lies above row k.
        static int[] DenseLevels(int kind,int machine,int[] lanes,out int[] top){
            // Rows without lanes between them stand as close as their bodies let them.
            int close=DenseClose(machine,kind==5),near=(close+1)/2,back=close/2,rows=lanes.Length-1,y=0;
            var level=new int[rows];top=new int[rows+1];
            for(int k=0;k<=rows;k++){
                int n=lanes[k];
                if(k>0)y-=n>0?DenseSouth(kind):back;
                top[k]=y;y-=Math.Max(0,n-1);
                if(k<rows){y-=n>0?DenseNorth(kind):k>0?near:2;level[k]=y;}
            }
            return level;
        }

        // Sockets of one face from west to east.
        End[] DenseFace(Band band,BlueprintBuilding machine,int side){
            return Enumerable.Range(0,DenseSockets(band.N.Kind)).Select(p=>Position(band,machine,side,p)).OrderBy(e=>e.X).ToArray();
        }
        // Give every good of an aisle its sockets. Two sorters that face each
        // other must not meet: the upper one reaches down to its lane, the
        // lower one up to its own, and both a little past it. On one lane
        // they need the width of a sorter between their middles. A good may
        // run on two lanes.
        DenseAisle DenseTaps(DenseLane[] lanes,float[] upper,float[] lower,int pitch,int arm){
            int n=lanes.Length;
            var goods=lanes.Distinct().ToArray();
            Func<float[],bool,List<KeyValuePair<double,int[]>>> plans=(sockets,above)=>{
                var list=new List<KeyValuePair<double,int[]>>();
                if(sockets==null){list.Add(new KeyValuePair<double,int[]>(9,null));return list;}
                int m=sockets.Length,total=1;
                for(int i=0;i<m;i++)total*=n+1;
                for(int code=0;code<total;code++){
                    var a=new int[m];
                    for(int i=0,k=code;i<m;i++){a[i]=k%(n+1)-1;k/=n+1;}
                    double low=double.PositiveInfinity;
                    foreach(var g in goods){
                        double rate=0;
                        foreach(int j in a)if(j>=0&&lanes[j]==g){
                            int span=above?j+1:n-j;
                            if(span>3){rate=-99;break;}
                            rate+=ArmTransport.Rate(s,arm,span,g.Out);
                        }
                        low=Math.Min(low,rate/g.PerMachine);
                    }
                    if(low>0)list.Add(new KeyValuePair<double,int[]>(Math.Min(low,1.02)-.001*a.Count(v=>v>=0),a));
                }
                return list.OrderByDescending(q=>q.Key).ToList();
            };
            var ups=plans(upper,true);var downs=plans(lower,false);
            var best=new DenseAisle{Lanes=lanes};
            double score=0,apart=2*LatitudeArm.Wide+.03,cell=ChainSheets.SheetZone(s).Narrowest;
            foreach(var u in ups){
                if(u.Key<=score)break;
                foreach(var d in downs){
                    double r=Math.Min(u.Key,d.Key);
                    if(r<=score)break;
                    bool clash=false;
                    if(u.Value!=null&&d.Value!=null)
                        for(int i=0;i<upper.Length&&!clash;i++)for(int k=0;k<lower.Length;k++){
                            int a=u.Value[i],b=d.Value[k];
                            if(a<b||b<0)continue;
                            double dx=Math.Abs(upper[i]-lower[k])%pitch;dx=Math.Min(dx,pitch-dx);
                            if(dx*cell>apart)continue;
                            clash=true;break;
                        }
                    if(clash)continue;
                    score=r;best.Upper=u.Value;best.Lower=d.Value;best.Fill=r;
                    break;
                }
            }
            return score>0?best:null;
        }
        // Three goods taken from both sides need a fourth lane, unless the
        // sockets of the two rows are far enough apart.
        DenseAisle DenseAisleFor(DenseLane[] lanes,float[] upper,float[] lower,int pitch,int arm){
            var plain=DenseTaps(lanes,upper,lower,pitch,arm);
            if(plain!=null&&plain.Fill>.98||lanes.Length!=3||upper==null||lower==null)return plain;
            var wide=DenseTaps(lanes.Concat(lanes.Take(1)).ToArray(),upper,lower,pitch,arm);
            return plain==null||wide!=null&&wide.Fill>plain.Fill?wide:plain;
        }
        // Two sets of lanes, the busiest ones shared out evenly. The middle
        // of three lanes is close to both rows, so it takes the most. Where the
        // second set has its towers in the east it may have to do without
        // ingredients: the proliferator comes from the west.
        static DenseLane[][] DenseSplit(List<DenseLane> lanes,int second,bool leaving){
            var sets=new[]{new List<DenseLane>(),new List<DenseLane>()};
            var room=new[]{lanes.Count-second,second};
            var load=new double[2];
            if(leaving&&lanes.Count(l=>l.Out)<second)return null;
            foreach(var lane in lanes.OrderByDescending(l=>l.PerMachine)){
                int k=sets[0].Count>=room[0]?1:sets[1].Count>=room[1]?0:leaving?lane.Out?1:0:load[0]<=load[1]?0:1;
                sets[k].Add(lane);load[k]+=lane.PerMachine;
            }
            return sets.Select(q=>q.Count==3?new[]{q[1],q[0],q[2]}:q.ToArray()).ToArray();
        }

        static List<DenseLane> DenseLanes(Need stage,double cycles){
            var f=stage.Recipe;var lanes=new List<DenseLane>();
            for(int j=0;j<f.In.Length;j++)lanes.Add(new DenseLane{Item=f.In[j],PerMachine=cycles*f.Qty[j]});
            for(int j=0;j<f.Out.Length;j++)lanes.Add(new DenseLane{Item=f.Out[j],Out=true,Side=f.Out[j]!=stage.Id,
                PerMachine=cycles*f.Yield[j]*stage.Gain});
            return lanes;
        }

        // Shapes in the order of their likely size. Only the best few are built.
        internal List<DenseForm> DenseForms(SupplyChain plan){
            SelectLineBelt();
            var stage=plan.Steps.Single();var f=stage.Recipe;
            bool coat=s.Applies(f);
            int kind=stage.Kind,pitch=DensePitch(stage),arm=s.Fresh().Take(Stock.Arms),count=stage.Machines.Count;
            int levels=kind==2?ArmTransport.LabHeight(s,stage,plan.Data.Machines[f.Type].First(m=>m.Id==stage.Machines[0].FixedMachine)):1;
            int stacks=(count+levels-1)/levels,lanes=f.In.Length+f.Out.Length;
            bool lateral=kind==2&&lanes==7;
            double cycles=stage.Rate/(stage.Gain*f.Amount(stage.Id))/stacks;
            // Reserve machines draw real cargo when starting together. Keep
            // their peak separate from the nominal rates used for conservation.
            if(stage.InstalledMinimum>0)cycles*=stage.Capacity/stage.Rate;
            double feed=cycles*f.Qty.Max()/(bandwidth*Math.Max(1,s.StationStack));
            double drain=cycles*Math.Max(stage.Gain,1)*f.Yield.Max()/(bandwidth*ArmTransport.Layers(s,arm));
            if(lateral)lanes--;
            int slots=s.Dock==1||s.DockWarper?4:5,gap=TowerPitch(s.Dock==2,true);
            var list=new List<DenseForm>();
            for(int rows=1;rows<=Math.Min(12,stacks);rows++)for(int sides=1;sides<=2;sides++)
            for(int second=0;second*2<=lanes;second++){
                if(lanes-second>3||second>3||sides==2&&second==0||lateral&&second!=3)continue;
                int columns=(stacks+rows-1)/rows,served=columns*(rows==1?1:2);
                if(served*Math.Max(feed,lateral?0:drain)>1+1e-7)continue;
                int[] n={lanes-second,second};
                DenseLane[][] sets=null;
                if(coat){
                    sets=DenseSplit(DenseLanes(stage,cycles).Where(l=>!lateral||!l.Out).ToList(),lateral?3:second,sides==2);
                    if(sets==null)continue;
                }
                int west=0,east=0,high=0;
                for(int k=0;k<=rows;k++){
                    int c=n[k%2];
                    if(c==3&&k>0&&k<rows&&(lateral||c-(k%2==0?1:0)==3))c++;
                    if(sides==2&&k%2==1)east+=c;else west+=c;
                    high+=c;
                }
                if(lateral)west++;
                if(coat)west++;
                if(s.SiteHeight>0&&(lateral?columns/2*11:(columns-1)*pitch)>s.SiteHeight){
                    // Too wide to stand on its side. Do not draw it when the rows alone are too tall.
                    int[] top,level=DenseLevels(kind,stage.Machines[0].FixedMachine,Enumerable.Range(0,rows+1).Select(k=>n[k%2]).ToArray(),out top);
                    if((n[0]>0?0:level[0])-(n[rows%2]>0?top[rows]-n[rows%2]:level[rows-1]-1)>s.SiteHeight)continue;
                }
                int goods=(sides==1?lanes:n[0])+(lateral?1:0)+(coat?1:0);
                int towers=Math.Max((west+11)/12,(goods+slots-1)/slots);
                double wide=columns*pitch+(kind==1?columns/4:kind==5?columns:kind==0?0:columns/2)+2;
                foreach(int ports in sides==1?new[]{west}:new[]{west,east})wide+=8+Math.Min(5,ports*.5);
                double tall=Math.Max(high+rows*(kind==2||kind==4?5:3),(towers-1)*gap+5);
                if(coat){
                    wide+=3;
                    if(sets[0].Any(l=>!l.Out)&&sets[rows%2].Any(l=>!l.Out))tall+=2;
                }
                double score=wide*tall*(1+.02*Math.Max(0,Math.Max(wide/tall,tall/wide)-4));
                list.Add(new DenseForm{Rows=rows,Split=second,Sides=sides,Score=score});
            }
            return list.OrderBy(v=>v.Score).ToList();
        }

        // The product of six ingredients leaves on one belt that visits every
        // pair of laboratories from east to west. It climbs over the aisles.
        TowerLane DenseReturn(List<BlueprintBuilding>[] units,int[] level,int above,int below,int west,int item,double rate){
            int pairs=(units.Max(r=>r.Count)+1)/2;
            var heights=new Dictionary<int,float>();
            for(int y=above;y>=below;y--){
                int near=level.Min(v=>Math.Abs(v-y));
                heights[y]=y==above||y==below?1:Math.Min(1,near*.5f);
            }
            BlueprintBuilding belt=null;
            bool down=pairs%2==1;
            for(int p=pairs-1;p>=0;p--,down=!down){
                int x=p*11+3,from=down?above:below,to=down?below:above;
                if(belt==null){from=down?level[0]:level[level.Length-1];}
                for(int y=from;;y+=down?-1:1){
                    belt=FeedCell(belt,x,y,heights[y]);
                    int row=Array.IndexOf(level,y);
                    if(row>=0)for(int c=2*p;c<Math.Min(2*p+2,units[row].Count);c++){
                        var lab=units[row][c];
                        Arm(new End(lab,c%2==0?1:3,0),new End(belt,x),item);
                    }
                    if(y==to)break;
                }
                int next=p>0?x-11:west;
                for(int i=x-1;i>(p>0?next:next-1);i--)belt=FeedCell(belt,i,to,p>0?1:Math.Max(0,1-.5f*(x-i)));
            }
            return new TowerLane{End=belt,Material=item,Return=true,Order=(int)Math.Ceiling(rate-1e-7)};
        }
        // One coater on each lane, and one belt with proliferator over all of
        // them. It climbs in the two rows before the edge that it is given and
        // runs north, or south where way is -1 and the edge counts downwards.
        TowerLane DenseCoat(int x,int west,List<int> gates,int edge,int way){
            ink=true;
            one.Drug=GameIds.Proliferator(s.Grade);
            if(!s.Unlocked(one.Drug)||!s.Unlocked(GameIds.SprayCoater))throw new InvalidOperationException("喷涂机或增产剂尚未解锁");
            one.PlainBottles=doseCount/Math.Max(1,s.Doses);
            one.Bottles=doseCount/s.NetDoses;
            if(one.Bottles>bandwidth)throw new InvalidOperationException("增产剂超过单带运力");
            foreach(int y in gates){
                var gate=Piece(s.Take(new[]{GameIds.SprayCoater}),x,y,90);
                gate.inputFromSlot=gate.outputFromSlot=15;gate.inputToSlot=gate.outputToSlot=14;
            }
            one.Coaters=gates.Count;
            int column=x-1,from=edge-(s.SelfSpray?1:2),to=gates.Max(y=>y*way)+1,first=parts.Count;
            BlueprintBuilding belt=null;
            if(s.SelfSpray)belt=SelfSprayLoop(column,from,one.Drug,true);
            else for(int i=west;i<column;i++)belt=FeedCell(belt,i,from*way);
            for(int y=from;y<=to;y++)belt=FeedCell(belt,column,y*way,s.SelfSpray?1:Math.Min(1,(y-from)*.5f));
            return new TowerLane{End=parts[first],Material=one.Drug,Order=(int)Math.Ceiling(one.Bottles-1e-7)};
        }
        void DenseDock(List<TowerLane> bank,int product){
            var main=new Dictionary<int,int>(one.Discharge);var side=new Dictionary<int,int>(one.SideOutlets);
            one.Discharge.Clear();one.SideOutlets.Clear();
            foreach(var lane in bank){
                lane.Target=(int)lane.End.localOffset_y;
                lane.End.parameters=new[]{lane.Material,lane.Order};
                if(!lane.Return)continue;
                (lane.Material==product?one.Discharge:one.SideOutlets).Add(lane.End.index,lane.Material);
                one.RawOutlets++;
            }
            int tower=s.Dock==1?GameIds.PLS:GameIds.ILS;
            if(!s.Unlocked(tower))throw new InvalidOperationException(s.Name(tower)+" 未解锁，请选择纯带模式");
            var lanes=bank.OrderBy(l=>l.Target).ToArray();
            var packs=SharedBank(lanes,s.Dock==1?4:s.DockWarper?4:5,s.Dock==2&&s.DockWarper);
            if(s.InGame&&s.Left(tower)<packs.Count)
                one.NoteTowerStock("要 "+packs.Count+" 座"+s.Name(tower)+"，背包里不够，也可以改用传送带进料");
            Mount(lanes,packs,(int)Math.Floor(parts.Min(b=>b.localOffset_x)),-1);
            foreach(var p in main)one.Discharge.Add(p.Key,p.Value);
            foreach(var p in side)one.SideOutlets.Add(p.Key,p.Value);
        }
        void DenseTurn(){
            foreach(var b in parts){
                b.localOffset_x=-b.localOffset_x;b.localOffset_x2=-b.localOffset_x2;
                b.localOffset_y=-b.localOffset_y;b.localOffset_y2=-b.localOffset_y2;
                b.yaw=(b.yaw+180)%360;b.yaw2=(b.yaw2+180)%360;
            }
        }

        internal Draft DenseLine(SupplyChain plan,ChainSheets set,DenseForm form){
            one=set;SelectLineBelt();
            var stage=plan.Steps.Single();
            var f=stage.Recipe;
            int kind=stage.Kind,pitch=DensePitch(stage),arm=s.Fresh().Take(Stock.Arms);
            var band=new Band{N=stage};
            var jobs=stage.Machines.ToList();
            int levels=kind==2?ArmTransport.LabHeight(s,stage,plan.Data.Machines[f.Type].First(m=>m.Id==jobs[0].FixedMachine)):1;
            int stacks=(jobs.Count+levels-1)/levels,columns=(stacks+form.Rows-1)/form.Rows;
            double cycles=stage.Rate/(stage.Gain*f.Amount(stage.Id))/stacks;
            double peak=stage.InstalledMinimum>0 ? Math.Max(1,stage.Capacity/stage.Rate) : 1;
            var lanes=DenseLanes(stage,cycles);
            bool lateral=kind==2&&lanes.Count==7;
            int shift=0;
            var sets=DenseSplit(lateral?lanes.Where(l=>!l.Out).ToList():lanes,lateral?3:form.Split,s.Applies(f)&&form.Sides==2);
            int[] gapAt={0,4,2,2,2,2},gapWide={0,1,1,1,1,2};
            // Two laboratories face one belt between them, and stand back to
            // back with the next pair.
            Func<int,int,int> column=(row,c)=>lateral?c/2*11+c%2*6:
                c*pitch+(gapAt[kind]>0?c/gapAt[kind]*gapWide[kind]:0)+(row%2)*shift;
            // Rows stand in line, or half a pitch apart where that saves a
            // lane or makes room for a sorter.
            DenseAisle[] aisles=null;
            double fill=0;int tracks=0;
            foreach(int move in lateral||form.Rows==1?new[]{0}:new[]{0,pitch/2}){
                var faces=new float[2,2][];
                for(int odd=0;odd<2;odd++){
                    var m=new BlueprintBuilding{itemId=(short)jobs[0].FixedMachine,localOffset_x=odd*move,yaw=kind==5?90:0};
                    for(int side=0;side<2;side++)faces[odd,side]=DenseFace(band,m,side*2).Select(e=>e.X).ToArray();
                }
                var trial=new DenseAisle[form.Rows+1];
                double low=2;int count=0;
                for(int k=0;k<=form.Rows&&low>0;k++){
                    if(sets[k%2].Length==0)continue;
                    trial[k]=k>2&&k<form.Rows?trial[k-2]:DenseAisleFor(sets[k%2],k>0?faces[(k-1)%2,1]:null,
                        k<form.Rows?faces[k%2,0]:null,lateral?11:pitch,arm);
                    if(trial[k]==null){low=0;break;}
                    low=Math.Min(low,trial[k].Fill);count+=trial[k].Lanes.Length;
                }
                low=Math.Min(low,.98);
                if(low<=0||low<fill||low==fill&&count>=tracks)continue;
                fill=low;tracks=count;aisles=trial;shift=move;
            }
            if(aisles==null)throw new InvalidOperationException("走道放不下分拣器");
            int[] top,level=DenseLevels(kind,jobs[0].FixedMachine,aisles.Select(a=>a==null?0:a.Lanes.Length).ToArray(),out top);
            var units=new List<BlueprintBuilding>[form.Rows];
            int placed=0;
            for(int r=0;r<form.Rows;r++){
                units[r]=new List<BlueprintBuilding>();
                int count=(stacks-placed+form.Rows-r-1)/(form.Rows-r);
                for(int c=0;c<count;c++){
                    BlueprintBuilding below=null;
                    for(int h=0;h<levels&&(placed+c)*levels+h<jobs.Count;h++){
                        var m=Machine(jobs[(placed+c)*levels+h],column(r,c),level[r]);
                        if(kind==5)m.yaw=m.yaw2=90;
                        if(below!=null)OnTop(m,below,3);else units[r].Add(m);
                        below=m;
                    }
                }
                placed+=count;
            }
            var docks=new[]{new List<TowerLane>(),new List<TowerLane>()};
            // Keep the extra clearance at the end of the row too, where
            // the tower bank can otherwise clip the last machine.
            int margin=pitch-densePitch[kind];
            int far=units.Max(r=>r.Count==0?0:(int)r.Last().localOffset_x)+(kind==2?3:2)+margin,outer=-2-margin;
            // Coaters stand clear of the first sorters. The drug belt crosses
            // the lanes a cell further out, and they need another straight one.
            var gates=new List<int>();
            int coater=0;
            if(s.Applies(f)){
                coater=units.Where(r=>r.Count>0).SelectMany(r=>new[]{0,2}.Select(side=>(int)Math.Round(DenseFace(band,r[0],side)[0].X))).Min()-2;
                outer=Math.Min(outer,coater-(s.SelfSpray?3:2));
            }
            if(lateral){
                double rate=cycles*stacks*stage.Gain*f.Amount(stage.Id);
                if(rate>bandwidth*ArmTransport.Layers(s,arm)+1e-6)throw new InvalidOperationException("单条带运力不足");
                docks[0].Add(DenseReturn(units,level,top[0]+1,top[form.Rows]-(aisles[form.Rows]==null?0:aisles[form.Rows].Lanes.Length),outer,stage.Id,rate));
            }
            for(int k=0;k<=form.Rows;k++){
                var taps=aisles[k];
                if(taps==null)continue;
                var items=taps.Lanes;
                bool east=form.Sides==2&&k%2==1;
                var above=k>0?units[k-1]:new List<BlueprintBuilding>();
                var under=k<form.Rows?units[k]:new List<BlueprintBuilding>();
                for(int j=0;j<items.Length;j++){
                    var lane=items[j];
                    int row=top[k]-j;
                    var ends=new List<End>();
                    double rate=0;
                    if(above.Count>0&&taps.Upper.Contains(j)){
                        foreach(var m in above)ends.AddRange(DenseFace(band,m,2).Where((e,i)=>taps.Upper[i]==j));
                        rate+=lane.PerMachine*above.Count*taps.Upper.Count(v=>v==j)/taps.Upper.Count(v=>v>=0&&items[v]==lane);
                    }
                    if(under.Count>0&&taps.Lower.Contains(j)){
                        foreach(var m in under)ends.AddRange(DenseFace(band,m,0).Where((e,i)=>taps.Lower[i]==j));
                        rate+=lane.PerMachine*under.Count*taps.Lower.Count(v=>v==j)/taps.Lower.Count(v=>v>=0&&items[v]==lane);
                    }
                    if(ends.Count==0)continue;
                    int start=east?far:outer,last=east?ends.Min(e=>(int)Math.Round(e.X)):ends.Max(e=>(int)Math.Round(e.X));
                    int step=start<last?1:-1;
                    if(rate*peak>bandwidth*(lane.Out?ArmTransport.Layers(s,arm):Math.Max(1,s.StationStack))+1e-6)
                        throw new InvalidOperationException("单条带运力不足");
                    var cells=new Dictionary<int,BlueprintBuilding>();
                    BlueprintBuilding belt=null;
                    for(int x=lane.Out?last:start;;x+=lane.Out?-step:step){
                        belt=FeedCell(belt,x,row);cells[x]=belt;
                        if(x==(lane.Out?start:last))break;
                    }
                    foreach(var e in ends){
                        var tap=new End(cells[(int)Math.Round(e.X)],e.X);
                        if(lane.Out)Arm(e,tap,lane.Item);else Arm(tap,e,lane.Item);
                    }
                    if(lane.Side)Plan.Add(one.Surplus,lane.Item,rate);
                    if(!lane.Out&&s.Applies(f)){
                        if(east)throw new InvalidOperationException("东侧进料没有喷涂位置");
                        gates.Add(row);doseCount+=rate;
                    }
                    docks[east?1:0].Add(new TowerLane{End=cells[start],Material=lane.Item,Return=lane.Out,Order=(int)Math.Ceiling(rate-1e-7)});
                }
            }
            if(gates.Count>0){
                // Rows between two aisles are free in the west. Without such a
                // row the drug belt has to climb outside of the module. The
                // product of six ingredients leaves in the south.
                Func<int,bool> coated=k=>aisles[k]!=null&&aisles[k].Lanes.Any(l=>!l.Out);
                var fed=Enumerable.Range(0,form.Rows+1).Where(coated).ToArray();
                int low=fed.Last(),high=fed.First();
                bool south=s.SelfSpray||!lateral&&(low<form.Rows||high==0);
                int edge=south?top[low]-aisles[low].Lanes.Length+1:top[high];
                if(s.SelfSpray)edge=(int)parts.Min(b=>b.localOffset_y);
                docks[0].Add(DenseCoat(coater,outer,gates,south?edge:-edge,south?1:-1));
            }
            s.WestBank=true;
            foreach(var side in docks){
                if(side.Count>0)DenseDock(side,stage.Id);
                if(form.Sides==2)DenseTurn();
            }
            StretchLines();
            CheckRoom();
            GridPower(compactEnds:true);
            var feeds=lanes.Where(l=>!l.Out).Select(l=>new Circuit{Id=l.Item,Rate=l.PerMachine*stacks,External=true}).ToList();
            return FinishLine(jobs,stage,feeds,peak);
        }
    }
    public sealed partial class ChainSheets {
        internal bool Dense {get;private set;}
        // Below this many machines on the floor the usual rows are as small, and
        // several steps can still share one page and its towers. Laboratories
        // with six ingredients are far smaller in pairs from the first one on.
        const int DenseMin=16;
        static bool DenseWorth(SupplyChain plan,Stock s){
            var stage=plan.Steps.Single();int depth=stage.Kind==2?Math.Max(1,s.LabDepth):1;
            return stage.Recipe.In.Length==6||(stage.Machines.Count+depth-1)/depth>=DenseMin;
        }
        static bool OwnTower(Stock s,int id){
            int tower=InletPolicy.Tower(s,id);
            return tower==0||tower==(s.Dock==1?GameIds.PLS:GameIds.ILS);
        }
        static bool DenseReady(Stock s,Need n){
            var f=n.Recipe;
            return s.Dock>0&&s.DockSide==0&&s.Feed==0&&s.Outlet==0&&InletPolicy.TowerFed(s,f)&&f.In.All(id=>OwnTower(s,id))&&!s.KeepLanes&&!s.KeepOrder&&
                f.Out.Length<=2&&(f.In.Length+f.Out.Length<=6||n.Kind==2&&f.In.Length==6&&f.Out.Length==1);
        }
        // The smallest verified sheet of a few promising shapes.
        internal static ChainSheets DensePick(SupplyChain plan,Stock setup,Func<bool> stop,ref int candidates,ref int trials){
            ChainSheets best=null;double score=0;
            int good=0,built=0;
            foreach(var form in new Layout(setup.Fresh()).DenseForms(plan)){
                if(stop())throw new OperationCanceledException();
                if(good==3||built==14)break;
                built++;
                try{
                    var pick=DenseBuild(plan,setup,form);
                    candidates++;
                    var bp=pick.Layouts.Pages[0];
                    if(!FitsPage(bp,setup)||pick.TransportBound<.999999||!pick.IntakeNetwork||!pick.TowerOut||pick.Docks<1)continue;
                    double wide=Math.Max(bp.dragBoxSize_x,bp.dragBoxSize_y)/(double)Math.Min(bp.dragBoxSize_x,bp.dragBoxSize_y);
                    double cost=pick.Area*(1+.02*Math.Max(0,wide-4));
                    if(best!=null&&cost>=score){good++;continue;}
                    trials++;
                    pick.Trial=pick.Forecast(plan,setup,stop,false,0,true);
                    if(!AutoPlan.Verified(pick))continue;
                    pick.Layouts.Pages[0]=RoundTripModule(bp,false,setup.Inlets);
                    good++;best=pick;score=cost;
                }catch(InvalidOperationException){}
                 catch(InvalidDataException){}
            }
            return best;
        }
        internal static ChainSheets DenseBuild(SupplyChain plan,Stock setup,Layout.DenseForm form){
            var stock=setup.Fresh();
            stock.Outlet=0;
            var set=new ChainSheets(stock.Facilities){Joined=true,Dense=true,Variant=stock.Variant};
            var layout=new Layout(stock);
            set.Append(layout.DenseLine(plan,set,form),0);
            set.ReadUnits(plan);
            set.Flights.Add("");
            set.Missing=set.Layouts.Short=stock.Miss;
            set.Audit(plan,stock);set.Estimate(plan);
            if(stock.Inlets!=null)set.CheckInlets(stock);
            var stage=plan.Steps.Single();
            if(PlantBalance.At(set.Capacity,stage.Id)+1e-6<stage.Rate)throw new InvalidOperationException("工序产能不足");
            return set;
        }
    }
}
