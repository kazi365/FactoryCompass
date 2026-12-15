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
            internal int Copies,Units,Feeds;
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
                perLane=Math.Min(12,(int)Math.Floor(capacity*Count/FuelRate+1e-9));
            }
            if(perLane<1)throw new InvalidOperationException("单机燃料吞吐超出带宽");
            int max=Receiver?(s.Dock==0?36:16):perLane*5;
            int left=Count;
            while(left>0){
                int n=Math.Min(max,left);
                Sheet page;
                while(true){
                    var layout=new Layout(s.Fresh());
                    page=layout.PowerArray(this,n,perLane);
                    int parts=page.Data.buildings.Length;
                    if(parts<=cap&&page.Data.dragBoxSize_y<=156)break;
                    if(n==1)throw new InvalidOperationException("单台连同进料及供电设施超过蓝图件数或高度上限");
                    n=Math.Max(1,Math.Min(n-1,n*cap/parts));
                }
                page.Copies=left/n;
                if(Copies+page.Copies>LayoutLimits.Pages)throw new InvalidOperationException("蓝图页数过多，请分区规划");
                left-=page.Copies*n;
                Sheets.Add(page);
                max=n;
            }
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
        BlueprintBuilding FeedNode(int x,float y,int direction,BlueprintBuilding prev){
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
        void FuelColumn(PowerPlant plan,int x,int n){
            var spec=plan.Plant;
            int start=s.Dock==0?3:10;
            int offset=spec.Building==GameIds.ArtificialStar?4:3;
            double rate=plan.FuelRate/plan.Count;
            var tower=s.Dock==0?null:FuelTower(x,0,plan.Fuel);
            var belt=FeedStart(tower,x,0,1,plan.Fuel,n*rate);
            for(int y=tower==null?1:3;y<=start+10*(n-1)+1;y++){
                belt=FeedNode(x,y,1,belt);
                if(y<start||(y-start)%10!=0)continue;
                var plant=Piece(s.Take(new[]{spec.Building}),x+offset,y);
                var port=new End{B=plant,Slot=spec.Slot,Y=y,
                    X=plant.localOffset_x-(float)(spec.Reach/PowerPlant.GridMetres)};
                Arm(new End(belt,x),port,plan.Fuel);
                if(ArmTransport.Rate(s,parts.Last())+1e-7<rate)
                    throw new InvalidOperationException("分拣器运力不足，请提升档位");
            }
        }

        // The receiver is a two-port belt device. It has no sorter slots.
        // Two receivers can draw lenses from opposite ports of one station.
        void ReceiverPair(PowerPlant plan,int x,int y,int n){
            var tower=s.Dock==0?null:FuelTower(x,y,plan.Fuel);
            for(int i=0;i<n;i++){
                int dir=i==0?1:-1;
                int ry=y+(tower==null?6:10)*dir;
                float offset=dir*(float)(plan.Plant.Reach/PowerPlant.GridMetres);
                var receiver=Piece(s.Take(new[]{plan.Plant.Building}),x,ry);
                receiver.parameters=new[]{plan.Photon?GameIds.Photon:0};
                if(plan.Fuel!=0){
                    var end=FeedStart(tower,x,y,dir,plan.Fuel,PowerPlant.LensPerMinute);
                    for(int k=tower==null?1:3;k<=Math.Abs(ry-y)-2;k++)
                        end=FeedNode(x,y+dir*k,dir,end);
                    end=FeedNode(x,ry-offset,dir,end);
                    Wire(end,receiver,dir>0?1:0);
                }
                if(plan.Photon){
                    var outlet=FeedNode(x,ry+offset,dir,null);
                    outlet.inputObj=receiver;outlet.tempInputObjIdx=receiver.index;
                    outlet.inputFromSlot=dir>0?0:1;
                    for(int k=2;k<=6;k++)outlet=FeedNode(x,ry+dir*k,dir,outlet);
                    outlet.parameters=new[]{GameIds.Photon,(int)Math.Ceiling(plan.Photons/plan.Count)};
                }
            }
        }

        internal PowerPlant.Sheet PowerArray(PowerPlant plan,int units,int perLane){
            one=new ChainSheets(s.Facilities);
            var spec=plan.Plant;
            int feeds=0;
            if(plan.Receiver){
                int group=s.Dock==0?1:2;
                int width=(int)Math.Ceiling(Math.Sqrt((units+group-1)/group));
                for(int i=0;i<units;i+=group){
                    int x=(i/group%width)*(s.Dock==0?12:TowerPitch(s.Dock==2,true));
                    int y=(i/group/width)*(s.Dock==0?16:38);
                    ReceiverPair(plan,x,y,Math.Min(units-i,group));
                }
                if(plan.Fuel!=0)feeds=units;
            }else{
                feeds=(units+perLane-1)/perLane;
                int pitch=s.Dock!=0?TowerPitch(s.Dock==2,true):spec.Building==GameIds.ArtificialStar?11:8;
                for(int i=0;i<feeds;i++)FuelColumn(plan,i*pitch,Math.Min(units-perLane*i,perLane));
            }
            GridPower(spec.Building,spec.PadX,spec.PadY);
            var bp=FinishIds(new[]{spec.Building},false,units);
            bp.time=new DateTime(2026,1,1);
            bp.shortDesc=s.Name(spec.Building)+" ×"+units+(plan.Photon?" · 临界光子":"");
            bp.desc=(plan.Fuel==0?"无需燃料。":(s.Dock==0?"按带头图标供料。":"向物流塔供货并配置运力。")+
                s.Name(plan.Fuel)+" "+(plan.FuelRate*units/plan.Count).ToString("0.###",CultureInfo.InvariantCulture)+"/分。")+
                (plan.Photon?"接出临界光子，不并网发电。":"并入目标电网，启动时请外接电源。")+
                (plan.Receiver?"实际接收量随日照与球功率变化。":"");
            ValidatePowerClearance(bp);
            var copy=new BlueprintData();
            if(copy.FromBase64String(bp.ToBase64String())!=BlueprintDataIOError.OK||copy.buildings.Length!=bp.buildings.Length)
                throw new InvalidDataException("发电蓝图往返校验失败");
            Validate(copy);ValidatePowerClearance(copy);
            return new PowerPlant.Sheet{Data=copy,Units=units,Feeds=feeds};
        }
    }
}
