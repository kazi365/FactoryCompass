using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // Stock 0.10.35, from ExportPower.cs. Distances below are in metres.
    // Slot 1 on both long generators and slot 3 on the star face west.
    internal sealed class PowerPlant {
        internal sealed class Spec {
            internal readonly int Building,Model,Slot,PadX,PadY;
            internal readonly long Generation,Consumption;
            internal readonly double Radius,Reach;
            internal Spec(int id,int model,long generation,long consumption,double radius,
                int slot,double reach,int padX,int padY){
                Building=id;Model=model;Generation=generation;Consumption=consumption;
                Radius=radius;Slot=slot;Reach=reach;PadX=padX;PadY=padY;
            }
        }
        // Conservative grid envelopes include the off-centre collider and
        // the full canopy, not just the footprint at ground level.
        internal static readonly Spec[] Types={
            new Spec(GameIds.ThermalPlant,54,36000,45000,6.50112534,1,2.12,2,4),
            new Spec(GameIds.FusionPlant,118,250000,250000,6.50112534,1,2.12,2,4),
            new Spec(GameIds.ArtificialStar,56,1200000,1200000,12.0337982,3,2.25,4,4),
            new Spec(GameIds.RayReceiver,73,100000,0,12.5677223,-1,1.41,4,4)
        };
        internal static readonly int[][] Fuels={
            new[]{GameIds.Coal,GameIds.RefinedOil,GameIds.Hydrogen,GameIds.Graphite,GameIds.HydrogenRod},
            new[]{GameIds.DeuteronRod},new[]{GameIds.AntimatterRod,GameIds.AnnihilationRod},
            new[]{0,GameIds.GravitonLens}
        };
        internal static long Heat(int fuel){
            switch(fuel){
                case GameIds.Coal:return 2700000;
                case GameIds.RefinedOil:return 4500000;
                case GameIds.Hydrogen:return 9000000;
                case GameIds.Graphite:return 6750000;
                case GameIds.HydrogenRod:return 54000000;
                case GameIds.DeuteronRod:return 600000000;
                case GameIds.AntimatterRod:return 7200000000L;
                case GameIds.AnnihilationRod:return 72000000000L;
                default:throw new ArgumentException("不支持该燃料");
            }
        }
        internal const long PhotonHeat=1200000000;
        // PowerSystem.GameTick passes useCata=(time % 10 == 0).
        // GameTick_Gamma decrements a 3600-point lens only on those ticks.
        internal const double LensPerMinute=3600.0/(10*3600);
        internal const double GridMetres=400*Math.PI/1000;
        internal static bool ParseMW(string text,bool gw,out double value){
            string raw=(text??"").Trim();
            if(raw.EndsWith("GW",StringComparison.OrdinalIgnoreCase)||raw.EndsWith("MW",StringComparison.OrdinalIgnoreCase)){
                gw=raw.EndsWith("GW",StringComparison.OrdinalIgnoreCase);
                raw=raw.Substring(0,raw.Length-2);
            }
            if(!Expression.Try(raw,out value))return false;
            if(gw)value*=1000;
            return value>0&&value<=1000000;
        }

        // The game uses the dot product with the local sun direction.
        // Hold declination and warmup fixed over a 96-point longitude sweep.
        // Noon is a separate design point, not guaranteed continuous output.
        internal sealed class Sun {
            internal double Latitude=0,Declination=0,Warmup=1,Loss=0,Orbit=0,Ionosphere=0;
            internal bool DayMean=false,Photon=false;
            internal double Strength(bool lens){
                if(!(Math.Abs(Latitude)<=90&&Math.Abs(Declination)<=90&&Warmup>=0&&Warmup<=1&&Loss>=0&&Loss<1&&Orbit>=0&&Ionosphere>=0))
                    throw new InvalidOperationException("请核对纬度、连续接收系数和射线效率");
                double a=Latitude*Math.PI/180,d=Declination*Math.PI/180,total=0;
                int n=DayMean?96:1;
                for(int i=0;i<n;i++){
                    double dot=Math.Sin(a)*Math.Sin(d)+Math.Cos(a)*Math.Cos(d)*Math.Cos(2*Math.PI*i/n);
                    total+=Math.Max(0,Math.Min(1,6*(dot+.8*Orbit+(lens?Ionosphere:0))+.5));
                }
                return total/n;
            }
        }
        internal sealed class Sheet {
            internal BlueprintData Data;
            internal int Copies,Units,Feeds,Outlets;
        }
        internal readonly List<Sheet> Sheets=new List<Sheet>();
        internal readonly Spec Plant;
        internal readonly int Fuel,Count;
        internal readonly double Target,UnitMW,FuelRate,Photons,SphereGW,Strength,Efficiency;
        internal bool Receiver {get{return Plant.Building==GameIds.RayReceiver;}}
        internal bool Photon {get{return Photons>0;}}
        internal double Rated {get{return Count*UnitMW;}}
        internal int Copies {get{return Sheets.Sum(p=>p.Copies);}}
        internal int Feeds {get{return Sheets.Sum(p=>p.Feeds*p.Copies);}}
        internal int Outlets {get{return Sheets.Sum(p=>p.Outlets*p.Copies);}}
        internal int Parts {get{return Sheets.Sum(p=>p.Data.buildings.Length*p.Copies);}}
        internal PowerPlant(int kind,int fuel,double target,Sun sun){
            if(kind<0||kind>=Types.Length||!Fuels[kind].Contains(fuel))
                throw new InvalidOperationException("燃料与发电设备不匹配");
            if(!(target>0&&target<=1000000))throw new InvalidOperationException("目标应大于零且不超过 1000 GW");
            Plant=Types[kind];Fuel=fuel;Target=target;
            // PowerGeneratorComponent.EnergyCap_Fuel and GenEnergyByFuel.
            // No proliferation or sandbox-only boost.
            UnitMW=Plant.Generation*60/1e6;
            if(Receiver){
                Strength=sun.Strength(fuel!=0);
                Efficiency=1-sun.Loss*(1-.4*sun.Warmup*sun.Warmup);
                UnitMW*=Strength*(1+1.5*sun.Warmup)*(fuel==0?1:2)*(sun.Photon?8:1);
            }else{
                Efficiency=(double)Plant.Generation/Plant.Consumption;
                if(fuel==GameIds.AnnihilationRod)UnitMW*=2;
            }
            if(!(UnitMW>0))throw new InvalidOperationException("该纬度与日照条件下无法接收射线，请换纬度或接入透镜");
            double units=Math.Ceiling(target/UnitMW);
            if(units>1&&(units-1)*UnitMW>=target)units--;
            if(units>100000)throw new InvalidOperationException("发电设备超过 10 万台，请分区规划");
            Count=(int)units;
            if(Receiver){
                SphereGW=Rated/Efficiency/1000;
                if(sun.Photon)Photons=Rated*60e6/PhotonHeat;
                FuelRate=fuel==0?0:Count*LensPerMinute;
            }else FuelRate=Rated*60e6/(Heat(fuel)*Efficiency);
        }

        internal void Build(Stock input){
            Sheets.Clear();
            if(!input.Unlocked(Plant.Building))throw new InvalidOperationException(input.Name(Plant.Building)+" 尚未解锁");
            if(input.Model(Plant.Building)!=Plant.Model)throw new InvalidOperationException(input.Name(Plant.Building)+" 建筑模型不符");
            if(Fuel!=0&&!input.Unlocked(Fuel))throw new InvalidOperationException(input.Name(Fuel)+" 尚未解锁");
            if(Photon&&!input.Unlocked(GameIds.Photon))throw new InvalidOperationException("请先解锁临界光子");
            if(input.Dock<0||input.Dock>2||input.Dock!=0&&Fuel==0)throw new InvalidOperationException("物流塔进料需要选用燃料或引力透镜");
            if(input.InGame&&input.Limit==0)throw new InvalidOperationException("请先解锁批量建造");
            var s=input.Fresh();
            int cap=s.Limit>0?Math.Min(s.Limit,LayoutLimits.PageParts):LayoutLimits.PageParts;
            bool belt=Fuel!=0||Photon;
            if(s.BeltTier<0||s.BeltTier>Stock.Belts.Length)throw new InvalidOperationException("传送带档位超出范围");
            if(belt&&s.BeltTier==0)s.BeltTier=Array.FindLastIndex(Stock.Belts,id=>s.Unlocked(id))+1;
            if(belt&&s.BeltTier==0)throw new InvalidOperationException("请先解锁传送带");
            int perLane=1;
            if(!Receiver){
                double capacity=ArmTransport.Belt(Stock.Belts[s.BeltTier-1]);
                perLane=(int)Math.Floor(capacity*Count/FuelRate+1e-9);
            }
            if(perLane<1)throw new InvalidOperationException("单机燃料吞吐超出带宽");
            var pages=Arrange(s,cap,perLane);
            if(pages.Sum(p=>p.Copies)>LayoutLimits.Pages)throw new InvalidOperationException("蓝图页数过多，请分区规划");
            Sheets.AddRange(pages);
        }
        List<Sheet> Arrange(Stock s,int cap,int perFeed){
            var pages=new List<Sheet>();
            var fuel=Receiver?null:new Layout.PowerShape(this,s,perFeed);
            var ray=Receiver?new Layout.RayShape(this,s):null;
            Func<int,bool> fits=n=>ray!=null?ray.Choose(n):fuel.Choose(n);
            var zone=s.Zone??Latitude.Zones(Latitude.Stock)[0];
            int max=cap,left=Count;
            while(left>0){
                int n=Math.Min(max,left);
                Sheet page=null;
                while(n>0){
                    if(!fits(n)){
                        // The largest array the site or one latitude band takes.
                        int low=0,high=n;
                        while(high-low>1){int mid=(low+high)/2;if(fits(mid))low=mid;else high=mid;}
                        n=low;
                        if(n<1)break;
                        fits(n);
                    }
                    page=new Layout(s.Fresh()).PowerArray(this,n,fuel,ray);
                    int parts=page.Data.buildings.Length;
                    if(parts>cap)n=Math.Min(n-1,(int)((long)n*cap/parts));
                    // Bodies may touch in the outer rows, where cells are
                    // narrow. Then take another number of rows.
                    else if(LatitudeFit.Fits(page.Data,zone))break;
                    else if(ray!=null)ray.Refused.Add(ray.Columns);
                    else fuel.Refused.Add(fuel.Rows);
                }
                if(n<1)throw new InvalidOperationException("单台连同进料及供电设施超过蓝图件数或场地上限");
                page.Copies=left/n;
                left-=page.Copies*n;
                pages.Add(page);
                max=n;
            }
            return pages;
        }
    }

    internal sealed partial class Layout {
        BlueprintBuilding FuelTower(int x,int y,int fuel){
            var t=TowerAt(x,y);
            int[] a=t.parameters;
            a[0]=fuel;a[1]=2;a[2]=s.Dock==2?2:0;a[3]=s.Dock==2?5000:1000;
            if(s.Dock==2&&s.Unlocked(GameIds.SpaceWarper)){
                a[24]=GameIds.SpaceWarper;a[25]=2;a[27]=100;
            }
            return t;
        }
        BlueprintBuilding FeedNode(float x,float y,int direction,BlueprintBuilding prev){
            var b=Piece(s.Take(Stock.Belts),x,y,direction>0?0:180);
            b.inputToSlot=1;
            if(prev!=null)Wire(prev,b);
            return b;
        }
        BlueprintBuilding FeedStart(BlueprintBuilding tower,int x,int y,int direction,int fuel,double rate){
            BlueprintBuilding b;
            if(tower==null)b=FeedNode(x,y,direction,null);
            else{
                int port=direction>0?1:7;
                double dx,dy;
                ExpectedPortOffset(port,out dx,out dy);
                b=FeedNode(x,y+(float)dy,direction,null);
                b.inputObj=tower;b.tempInputObjIdx=tower.index;b.inputFromSlot=port;
                tower.parameters[192+4*port]=1;tower.parameters[193+4*port]=1;
            }
            if(rate>ArmTransport.Belt(b.itemId)+1e-7)throw new InvalidDataException("燃料带运力不足");
            b.parameters=new[]{fuel,(int)Math.Ceiling(rate-1e-8)};
            return b;
        }
        // One belt runs between two lines of plants and turns back and forth
        // through several of them, so a whole array needs very few inlets.
        // Every generator is a power node of its own (11.75 m or more), so
        // neighbours link up and power the sorters beside them without poles.
        static int WidestPage(Stock s){
            int width=s.Zone==null?950:Math.Min(950,s.Zone.Columns);
            return s.SiteWidth>0?Math.Min(width,s.SiteWidth):width;
        }
        internal sealed class PowerShape {
            // Plants stand Side cells from the belt, lines of rows are Pitch
            // cells apart and belts turn Turn cells beyond the last plant.
            // Across the belt the plants are one row further on: the game
            // does not take two sorters that face each other on one cell.
            internal readonly int Side,Pitch,Turn,First,PerFeed,Width,Height;
            internal readonly int TowerGap;
            internal int Rows;
            // Numbers of rows that turned out to have no place at the latitude.
            internal readonly HashSet<int> Refused=new HashSet<int>();
            internal const int Row=7;
            internal PowerShape(PowerPlant plan,Stock stock,int perFeed){
                bool star=plan.Plant.Building==GameIds.ArtificialStar;
                // Two nodes need 3.5 m between them, three narrow cells are less.
                bool narrow=stock.Zone!=null&&3*stock.Zone.Narrowest<3.5;
                Side=star?4:3;Pitch=star?16:narrow?10:9;Turn=star?3:4;PerFeed=perFeed;
                First=stock.Dock==0?Turn:9;
                TowerGap=stock.Dock==0?0:(TowerPitch(stock.Dock==2,true)+Pitch-1)/Pitch;
                Width=WidestPage(stock);
                Height=stock.SiteHeight>0?Math.Min(156,stock.SiteHeight):156;
            }
            internal int Lines(int units){return (units+2*Rows-1)/(2*Rows);}
            // Belts before the last one always carry a full load.
            internal void Size(int units,out int width,out int height){
                int lines=0;bool turns=false;
                for(int left=units;left>0;left-=PerFeed){
                    int n=Lines(Math.Min(left,PerFeed));
                    if(n>1)turns=true;
                    lines+=left>PerFeed?Math.Max(n,TowerGap):n;
                }
                width=Pitch*(lines-1)+2*Side+1;
                height=First+Row*(Rows-1)+(units>1?1:0)+(turns?Turn:0)+1;
            }
            internal bool Choose(int units){
                double best=double.PositiveInfinity;int rows=0,w,h;
                for(Rows=1;Rows<=(units+1)/2;Rows++){
                    if(Refused.Contains(Rows))continue;
                    Size(units,out w,out h);
                    if(h>Height)break;
                    if(w>Width)continue;
                    // The bodies reach a few cells past the outer belts.
                    double across=w+3,along=h+5,ratio=Math.Max(across/along,along/across);
                    double score=across*along*(1+.12*ratio);
                    if(score<best-1e-9){best=score;rows=Rows;}
                }
                Rows=rows;return rows>0;
            }
        }
        int FuelArray(PowerPlant plan,int units,PowerShape shape){
            int feeds=0,line=0;
            for(int left=units;left>0;left-=shape.PerFeed,feeds++){
                int n=Math.Min(left,shape.PerFeed),x=line*shape.Pitch;
                if(feeds>0)Bridge(x-shape.Side,shape.First);
                FuelLine(plan,x,n,shape);
                line+=Math.Max(shape.Lines(n),shape.TowerGap);
            }
            return feeds;
        }
        // Stations keep the belts of an array apart, sometimes further than
        // plants link. Poles 17 cells or less apart join the two groups.
        void Bridge(int x,int y){
            int from=(int)parts.Where(b=>powerNodes.Contains(b.itemId)&&Math.Abs(b.localOffset_y-y)<1.5f).Max(b=>b.localOffset_x);
            double wide=s.Zone==null?0:s.Zone.Widest;
            int near=wide==0?8:(int)(11.7/wide),far=wide==0?17:(int)(22.4/wide);
            int gap=x-from,steps=gap<=near?1:Math.Max(2,(gap+far-1)/far);
            for(int i=1;i<steps;i++)Pole(from+gap*i/steps,y,0,0);
        }
        static readonly int[] powerNodes={GameIds.ThermalPlant,GameIds.FusionPlant,GameIds.ArtificialStar};
        void FuelLine(PowerPlant plan,int x,int units,PowerShape shape){
            double rate=plan.FuelRate/plan.Count;
            int top=shape.First+PowerShape.Row*(shape.Rows-1);
            var tower=s.Dock==0?null:FuelTower(x,0,plan.Fuel);
            if(tower!=null)Pole(x+4,5,x+6,4);
            var belt=FeedStart(tower,x,0,1,plan.Fuel,units*rate);
            int y=tower==null?0:2;
            for(int line=0;units>0;line++,x+=shape.Pitch){
                int way=line%2==0?1:-1;
                if(line>0){
                    int end=way>0?shape.First-shape.Turn:top+1+shape.Turn;
                    while(y!=end)belt=FeedNode(x-shape.Pitch,y+=-way,-way,belt);
                    for(int k=shape.Pitch-1;k>=0;k--)belt=FeedNode(x-k,y,way,belt);
                }
                int rows=Math.Min(shape.Rows,(units+1)/2);
                for(int i=0;i<rows;i++){
                    int row=way>0?shape.First+PowerShape.Row*i:top-PowerShape.Row*i;
                    if(way<0)row++;
                    // A last single plant stands on the side of the line before.
                    int first=line==0?1:-1;
                    for(int k=0;k<2&&units>0;k++,units--,row+=way){
                        while(y!=row)belt=FeedNode(x,y+=way,way,belt);
                        Fuel(plan,belt,x,y,(k==0?first:-first)*shape.Side,rate);
                    }
                }
                // A star reaches 5 m, its sorters pick up 4 cells away.
                if(plan.Plant.Building==GameIds.ArtificialStar)
                    for(int i=0;i<rows;i+=2){
                        int row=way>0?shape.First+PowerShape.Row*i:top-PowerShape.Row*(i+1<rows?i+1:i);
                        Pole(x+way,row+(i+1<rows?4:-3),0,0);
                    }
            }
        }
        void Fuel(PowerPlant plan,BlueprintBuilding belt,int x,int y,int offset,double rate){
            var spec=plan.Plant;
            var plant=Piece(s.Take(new[]{spec.Building}),x+offset,y,offset>0?0:180);
            var port=new End{B=plant,Slot=spec.Slot,Y=y,
                X=plant.localOffset_x-Math.Sign(offset)*(float)(spec.Reach/PowerPlant.GridMetres)};
            Arm(new End(belt,x),port,plan.Fuel);
            if(ArmTransport.Rate(s,parts.Last())+1e-7<rate)
                throw new InvalidOperationException("分拣器运力不足，请提升档位");
        }
        void Pole(int x,int y,int wideX,int wideY){
            if(s.Unlocked(GameIds.TeslaTower))Piece(s.Take(new[]{GameIds.TeslaTower}),x,y);
            else if(wideX>0&&s.Unlocked(GameIds.SatelliteSubstation))Piece(s.Take(new[]{GameIds.SatelliteSubstation}),wideX,wideY);
            else throw new InvalidOperationException("需要解锁电力感应塔或卫星配电站");
        }
        // Receivers have belt ports at both ends and no sorter slots. Rows
        // stand 8 cells apart; the gaps between them carry lenses and photons
        // in turn. Sorters move both between the shared belts and the short
        // ones at the ports, so an array has one inlet and one outlet.
        internal sealed class RayShape {
            internal const int Row=8;
            internal readonly int Column;
            internal readonly bool Lens,Photon;
            internal readonly int Width,Height;
            readonly bool dock;
            internal int Columns;
            internal readonly HashSet<int> Refused=new HashSet<int>();
            internal RayShape(PowerPlant plan,Stock stock){
                Lens=plan.Fuel!=0;Photon=plan.Photon;dock=stock.Dock!=0;
                Column=stock.Zone==null?9:Math.Max(9,stock.Zone.Cells(4.7,2.7));
                Width=WidestPage(stock);
                Height=stock.SiteHeight>0?Math.Min(156,stock.SiteHeight):156;
            }
            internal int Rows(int units){return (units+Columns-1)/Columns;}
            // Gap g lies south of row g, the last one north of the top row.
            internal static int GapY(int g){return Row*g-Row/2;}
            internal int[] Gaps(bool lens,int units){
                if(!(lens?Lens:Photon))return new int[0];
                int odd=lens&&Photon?0:1;
                return Enumerable.Range(0,Rows(units)+1).Where(g=>g%2==odd).ToArray();
            }
            internal void Size(int units,out int width,out int height){
                int[] lens=Gaps(true,units),photon=Gaps(false,units);
                int rows=Rows(units),low=0,high=Row*(rows-1);
                foreach(int g in lens.Concat(photon)){low=Math.Min(low,GapY(g));high=Math.Max(high,GapY(g));}
                height=high-low+1;
                width=Column*(Math.Min(units,Columns)-1)+1+(rows>1?1:0)+(!Lens?0:dock?10:lens.Length>1?4:2)+
                    (!Photon?0:photon.Length>1?4:2);
            }
            internal bool Choose(int units){
                double best=double.PositiveInfinity;int columns=0,w,h;
                for(Columns=1;Columns<=units;Columns++){
                    if(Refused.Contains(Columns))continue;
                    Size(units,out w,out h);
                    if(w>Width)break;
                    if(h>Height)continue;
                    double across=w+7,along=h+7,ratio=Math.Max(across/along,along/across);
                    double score=across*along*(1+.12*ratio);
                    if(score<best-1e-9){best=score;columns=Columns;}
                }
                Columns=columns;return columns>0;
            }
        }
        int RayArray(PowerPlant plan,int units,RayShape shape,out int outlets){
            // Every second row stands one cell further east. The sorters of two
            // rows then take from different cells of the belt between them.
            int rows=shape.Rows(units),last=shape.Column*(Math.Min(units,shape.Columns)-1)+(rows>1?1:0);
            int[] lens=shape.Gaps(true,units),photon=shape.Gaps(false,units);
            var rays=new List<BlueprintBuilding>();
            // A short top row stands next to the belt that serves it alone.
            int shift=lens.Contains(rows)?rows*shape.Columns-units:0;
            for(int i=0;i<units;i++){
                int row=i/shape.Columns,column=i%shape.Columns+(row==rows-1?shift:0);
                var ray=Piece(s.Take(new[]{plan.Plant.Building}),column*shape.Column+row%2,row*RayShape.Row);
                ray.parameters=new[]{plan.Photon?GameIds.Photon:0};rays.Add(ray);
            }
            if(lens.Length>0)Lenses(plan,rays,lens,last);
            outlets=photon.Length==0?0:Photons(plan,rays,photon);
            return lens.Length==0?0:1;
        }
        // 1 for a receiver just north of this gap, -1 for one just south.
        static int Beside(BlueprintBuilding ray,int gap){
            int row=(int)Math.Round(ray.localOffset_y)/RayShape.Row;
            return row==gap?1:row==gap-1?-1:0;
        }
        // Lay a belt along a line, keep its cells by position.
        BlueprintBuilding Lay(BlueprintBuilding belt,int x,int y,int toX,int toY,Dictionary<int,BlueprintBuilding> cells){
            cells[GridKey(x,y)]=belt;
            while(x!=toX||y!=toY){
                x+=Math.Sign(toX-x);y+=Math.Sign(toY-y);
                cells[GridKey(x,y)]=belt=FeedNode(x,y,1,belt);
            }
            return belt;
        }
        void Pass(BlueprintBuilding from,BlueprintBuilding to,int item,double rate){
            Arm(new End(from,from.localOffset_x),new End(to,to.localOffset_x),item);
            if(ArmTransport.Rate(s,parts.Last())+1e-7<rate)
                throw new InvalidOperationException("分拣器运力不足，请提升档位");
        }
        void Lenses(PowerPlant plan,List<BlueprintBuilding> rays,int[] gaps,int last){
            var cells=new Dictionary<int,BlueprintBuilding>();
            double all=PowerPlant.LensPerMinute*rays.Count;
            int low=RayShape.GapY(gaps[0]),high=RayShape.GapY(gaps[gaps.Length-1]);
            int main=last+(gaps.Length>1?4:2);
            BlueprintBuilding head;
            if(s.Dock==0)head=FeedStart(null,main,low,1,plan.Fuel,all);
            else{
                var tower=FuelTower(last+10,low,plan.Fuel);
                head=FeedNode(last+10-2.148f,low,1,null);
                head.inputObj=tower;head.tempInputObjIdx=tower.index;head.inputFromSlot=4;
                tower.parameters[192+4*4]=1;tower.parameters[193+4*4]=1;
                head.parameters=new[]{plan.Fuel,(int)Math.Ceiling(all-1e-8)};
                head=Lay(FeedNode(last+7,low,1,head),last+7,low,main,low,cells);
                Pole(last+6,0,last+6,0);
            }
            if(gaps.Length>1)Lay(head,main,low,main,high,cells);
            foreach(int gap in gaps){
                int y=RayShape.GapY(gap);
                var near=rays.Where(r=>Beside(r,gap)!=0).ToArray();
                int end=(int)Math.Round(near.Min(r=>r.localOffset_x));
                if(gaps.Length>1){
                    var branch=FeedNode(main-2,y,1,null);
                    Pass(cells[GridKey(main,y)],branch,plan.Fuel,PowerPlant.LensPerMinute*near.Length);
                    Lay(branch,main-2,y,end,y,cells);
                }else Lay(head,main,y,end,y,cells);
                foreach(var ray in near){
                    int side=Beside(ray,gap),x=(int)Math.Round(ray.localOffset_x);
                    var stub=FeedNode(x,y+1.5f*side,side,null);
                    Pass(cells[GridKey(x,y)],stub,plan.Fuel,PowerPlant.LensPerMinute);
                    var port=FeedNode(x,ray.localOffset_y-side*PortY(plan),side,stub);
                    Wire(port,ray,side>0?1:0);
                }
            }
        }
        static float PortY(PowerPlant plan){return (float)(plan.Plant.Reach/PowerPlant.GridMetres);}
        int Photons(PowerPlant plan,List<BlueprintBuilding> rays,int[] gaps){
            double each=plan.Photons/plan.Count,all=each*rays.Count;
            var ends=new List<BlueprintBuilding>();var loads=new List<double>();
            foreach(int gap in gaps){
                var cells=new Dictionary<int,BlueprintBuilding>();
                int y=RayShape.GapY(gap);
                var near=rays.Where(r=>Beside(r,gap)!=0).ToArray();
                int start=(int)Math.Round(near.Max(r=>r.localOffset_x));
                ends.Add(Lay(FeedNode(start,y,1,null),start,y,-2,y,cells));loads.Add(each*near.Length);
                foreach(var ray in near){
                    int side=Beside(ray,gap),x=(int)Math.Round(ray.localOffset_x);
                    var port=FeedNode(x,ray.localOffset_y-side*PortY(plan),-side,null);
                    port.inputObj=ray;port.tempInputObjIdx=ray.index;port.inputFromSlot=side>0?1:0;
                    Pass(FeedNode(x,y+1.5f*side,-side,port),cells[GridKey(x,y)],GameIds.Photon,each);
                }
            }
            double belt=ArmTransport.Belt(ends[0].itemId);
            if(loads.Max()>belt+1e-7)throw new InvalidOperationException("光子产量超出带宽");
            // Join the rows when one belt and one sorter per row can take it.
            var most=loads.Max();
            if(ends.Count>1&&all<=belt+1e-7&&ArmTransport.Rate(s,parts.Last(b=>Stock.IsArm(b.itemId)).itemId,2,true)+1e-7>=most){
                var cells=new Dictionary<int,BlueprintBuilding>();
                int low=RayShape.GapY(gaps[0]),high=RayShape.GapY(gaps[gaps.Length-1]);
                var exit=Lay(FeedNode(-4,high,-1,null),-4,high,-4,low,cells);
                for(int i=0;i<ends.Count;i++)Pass(ends[i],cells[GridKey(-4,RayShape.GapY(gaps[i]))],GameIds.Photon,loads[i]);
                ends.Clear();loads.Clear();ends.Add(exit);loads.Add(all);
            }
            for(int i=0;i<ends.Count;i++)ends[i].parameters=new[]{GameIds.Photon,(int)Math.Ceiling(loads[i]-1e-8)};
            return ends.Count;
        }

        internal PowerPlant.Sheet PowerArray(PowerPlant plan,int units,PowerShape fuel,RayShape ray){
            one=new ChainSheets(s.Facilities);
            var spec=plan.Plant;
            int outlets=0;
            int feeds=ray!=null?RayArray(plan,units,ray,out outlets):FuelArray(plan,units,fuel);
            var bp=FinishIds(new[]{spec.Building},false,units);
            bp.time=new DateTime(2026,1,1);
            bp.shortDesc=s.Name(spec.Building)+" ×"+units+(plan.Photon?" · 临界光子":"");
            bp.desc=(plan.Fuel==0?"无需燃料。":(s.Dock==0?"按带头图标供料。":"向物流塔供货并配置运力。")+
                s.Name(plan.Fuel)+" "+(plan.FuelRate*units/plan.Count).ToString("0.###",CultureInfo.InvariantCulture)+"/分。")+
                (plan.Photon?"接出临界光子，不并网发电。":"并入目标电网，启动时请外接电源。")+
                (plan.Receiver?"实际接收量随日照与球功率变化。":"");
            ValidatePowerClearance(bp);
            var copy=BlueprintCopy.Of(bp);
            if(copy==null)throw new InvalidDataException("发电蓝图往返校验失败");
            Validate(copy);ValidatePowerClearance(copy);
            return new PowerPlant.Sheet{Data=copy,Units=units,Feeds=feeds,Outlets=outlets};
        }
    }
}
