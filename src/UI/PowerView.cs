using System;
using System.Linq;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        InputField plantTarget,plantLatitude;
        int plantKind,plantFuel,plantDock,plantBelt,plantWarm=2,plantMode,plantTime,plantUnit,plantPage;
        PowerPlant generation;
        string powerError="";

        void ResetPower(){
            generation=null;powerError="";plantPage=0;Dirty();
        }
        void OpenPower(double mw){
            plantUnit=plantMode=0;
            plantTarget.text=mw.ToString("0.#########",CultureInfo.InvariantCulture);
            var player=World.Playing?GameMain.mainPlayer:null;
            plantLatitude.text=(player==null?0:Math.Asin(player.position.normalized.y)*180/Math.PI).ToString("0.#",CultureInfo.InvariantCulture);
            int kind=Array.FindIndex(PowerPlant.Types,t=>World.Item(t.Building));
            plantKind=Math.Max(0,kind);plantFuel=plantDock=plantBelt=0;
            Go(Page.Power);
            GeneratePower();
        }
        PowerPlant.Sun SolarInput(){
            double latitude;
            if(!Expression.Try(plantLatitude.text,out latitude)||Math.Abs(latitude)>90)
                throw new InvalidOperationException("纬度范围为 -90° 至 90°");
            var sun=new PowerPlant.Sun{Latitude=latitude,Warmup=plantWarm*.5,DayMean=plantTime==1,
                Photon=plantMode==1,Loss=World.Playing?GameMain.history.solarEnergyLossRate:Configs.freeMode.solarEnergyLossRate};
            var planet=World.Playing?GameMain.localPlanet:null;
            if(planet!=null){
                sun.Declination=Math.Asin(Math.Max(-1,Math.Min(1,planet.runtimeLocalSunDirection.y)))*180/Math.PI;
                double radius=planet.realRadius,top=radius+.6*planet.ionHeight;
                if(top>radius)sun.Ionosphere=Math.Sqrt(top*top-radius*radius)/top;
                var spheres=GameMain.data.dysonSpheres;
                int i=planet.star.index;
                if(spheres!=null&&i>=0&&i<spheres.Length&&spheres[i]!=null&&planet.sunDistance>0)
                    sun.Orbit=spheres[i].grossRadius/(planet.sunDistance*40000.0);
            }
            return sun;
        }
        static void MatchPlant(PowerPlant plan){
            var spec=plan.Plant;
            var proto=LDB.items.Select(spec.Building);
            var d=proto==null?null:proto.prefabDesc;
            if(d==null||d.genEnergyPerTick!=spec.Generation||d.useFuelPerTick!=spec.Consumption||
               Math.Abs(d.roughRadius-spec.Radius)>.001||
               (plan.Receiver?
                d.portPoses==null||d.portPoses.Length!=2||Math.Abs(d.portPoses[0].position.z-spec.Reach)>.001||
                Math.Abs(d.portPoses[1].position.z+spec.Reach)>.001||d.powerProductHeat!=PowerPlant.PhotonHeat||
                d.powerProductId!=GameIds.Photon||ItemProto.catalystAbilityById[GameIds.GravitonLens]!=2:
                d.slotPoses==null||d.slotPoses.Length<=spec.Slot||Math.Abs(d.slotPoses[spec.Slot].position.x+spec.Reach)>.001||
                LDB.items.Select(plan.Fuel).HeatValue!=PowerPlant.Heat(plan.Fuel)))
                throw new InvalidOperationException("设备或燃料原型与原版不符，已停止出图");
        }
        void GeneratePower(){
            ResetPower();
            try{
                double mw;
                if(!PowerPlant.ParseMW(plantTarget.text,plantUnit==1,out mw))
                    throw new InvalidOperationException("请输入正数或算式，如 200、1.2 * 1000 或 1.2 GW");
                int fuel=PowerPlant.Fuels[plantKind][plantFuel];
                var plan=new PowerPlant(plantKind,fuel,mw,plantKind==3?SolarInput():null);
                if(plan.Fuel==GameIds.GravitonLens&&World.Playing&&!GameMain.history.useIonLayer)
                    throw new InvalidOperationException("请先解锁行星电离层利用技术，或取消透镜");
                if(plan.Photon&&World.Playing&&!GameMain.history.ultraPhotonUnlocked)
                    throw new InvalidOperationException("临界光子尚未解锁");
                MatchPlant(plan);
                var stock=Snapshot(1,0);
                stock.Dock=fuel==0?0:plantDock;stock.BeltTier=plantBelt;
                stock.Grid=stock.Unlocked(GameIds.TeslaTower)?1:3;
                plan.Build(stock);
                generation=plan;
            }catch(Exception ex){powerError=ex.Message;}
        }

        void PowerPanel(){
            bool ray=plantKind==3;
            bool photon=ray&&plantMode==1;
            bool feed=!ray||plantFuel==1;
            Section("发电阵列",World.Playing?"按本档科技与件数上限出图":"主菜单试算 · 原版额定值");
            Options(body,22,68,860,37,PowerPlant.Types.Select(t=>World.Name(t.Building)+(World.Item(t.Building)?"":" · 未解锁")).ToArray(),
                plantKind,k=>{plantKind=k;plantFuel=plantMode=0;ResetPower();},15);
            Label(body,photon?"目标接收功率":"目标发电功率",24,123,108,35,14,Ice);
            Options(body,278,123,104,35,new[]{"MW","GW"},plantUnit,k=>{plantUnit=k;ResetPower();},13);
            Label(body,ray?"引力透镜":"燃料",24,174,98,32,13,Mute);
            if(ray){
                Options(body,130,174,252,32,new[]{"不用","接入供料带"},plantFuel,k=>{plantFuel=k;ResetPower();},13);
                Options(body,24,219,358,32,new[]{"直接发电","临界光子 · 不发电"},plantMode,k=>{plantMode=k;ResetPower();},13);
                Label(body,"纬度 °",24,264,68,32,13,Mute);
                Options(body,183,264,199,32,new[]{"正午","昼夜均值"},plantTime,k=>{plantTime=k;ResetPower();},13);
                Label(body,"连续接收",24,309,89,32,13,Mute);
                Options(body,114,309,268,32,new[]{"0%","50%","100%"},plantWarm,k=>{plantWarm=k;ResetPower();},13);
            }else{
                int[] fuels=PowerPlant.Fuels[plantKind];
                for(int j=0;j<fuels.Length;j++){
                    int k=j,id=fuels[j];
                    var entry=Round(body,24+181*(j%2),208+44*(j/2),176,38,k==plantFuel?Selected:Panel,5);
                    Icon(entry,id,9,7,24);
                    Label(entry,World.Name(id)+(World.Item(id)?"":" · 未解锁"),39,0,134,38,13,!World.Item(id)?Ghost:k==plantFuel?Teal:Ice);
                    ActionOn(entry,()=>{plantFuel=k;ResetPower();});
                }
            }
            Tile(body,24,358,358,1,LineC);
            if(feed){
                Label(body,"供料",24,373,68,32,13,Mute);
                Options(body,96,373,286,32,new[]{"纯带","行星塔","星际塔"},plantDock,k=>{plantDock=k;ResetPower();},13);
            }
            if(feed||photon){
                Label(body,"传送带",24,418,71,32,13,Mute);
                Options(body,96,418,286,32,new[]{"最高档","I","II","III"},plantBelt,k=>{plantBelt=k;ResetPower();},13);
            }
            Label(body,ray?"按当前太阳赤纬及固定连续系数估算，不含增产。":"按满载耗料计算，不含增产与供料设施自用电。",24,466,363,34,12,Mute);
            // Generate is the main action until there is a result; then copying is.
            ButtonAt(body,generation==null?"生成发电阵列":"重新生成",24,515,358,46,GeneratePower,generation==null?2:0,15);
            Tile(body,392,122,1,440,LineC);
            var map=Border(body,401,122,481,235,Ink,LineC,8);
            var p=generation;
            if(p==null){
                Center(map,powerError==""?"选好设备和目标功率，点「生成发电阵列」":powerError,16,63,449,105,14,powerError==""?Mute:Gold);
                Label(body,photon?"此模式只生产光子，目标按射线接收功率计算。":"可输入 200、1.2 * 1000 或 1.2 GW。",404,373,477,32,14,Ice);
                return;
            }
            var sheet=p.Sheets[plantPage];var bp=sheet.Data;
            Label(map,"本图 "+sheet.Units+" 台 · "+bp.buildings.Length+" 件 · 铺设 "+sheet.Copies+" 次",12,4,354,32,13,Ice);
            ButtonAt(map,"放大",399,6,69,27,()=>OpenLarge(bp),0,13);
            PaintPlan(map,bp,10,40,461,184,false);
            Label(body,p.Count+" 台 · "+(p.Photon?"接收 ":"发电 ")+Num(p.Rated)+" MW · "+p.Parts+" 件",404,363,476,31,16,Teal);
            Label(body,(p.Fuel==0?"无需透镜":World.Name(p.Fuel)+" "+Num(p.FuelRate)+"/分 · "+p.Feeds+" 路进料")+
                (p.Photon?" · 光子 "+Num(p.Photons)+"/分":""),404,396,478,26,14,Ice);
            string hint=ray?"需戴森球 "+Num(p.SphereGW)+" GW · 日照系数 "+Num(100*p.Strength)+"% · 效率 "+Num(p.Efficiency*100)+"%":
                "单台 "+Num(p.UnitMW)+" MW · 效率 "+Num(p.Efficiency*100)+"%"+(plantDock==0?" · 按带头图标供料":" · 物流塔需另配运力");
            Label(body,hint,404,424,478,26,13,Blue);
            Pager(body,plantPage,p.Sheets.Count,404,461,195,k=>{plantPage=k;Dirty();});
            if(feed&&planner.Recipes.ContainsKey(p.Fuel)){
                int copies=(int)Math.Ceiling(p.FuelRate/10000);
                ButtonAt(body,copies==1?"去规划燃料产线":"规划燃料 · 同线建 "+copies+" 次",606,461,276,36,
                    ()=>Gap(p.Fuel,p.FuelRate/copies),0,14);
            }else if(feed)Label(body,"采集原料 · 需外部持续供应",610,461,267,36,12,Mute);
            ButtonAt(body,"保存全部图样",404,515,230,46,delegate{
                int saved=0;
                foreach(var part in p.Sheets)
                    if(WritePage(part.Data,"发电阵列","铺设"+part.Copies+"次 "))saved++;
                catalog.Scan();Alert(saved==0?"已保存过同一布局":"已保存 "+saved+" 张至「发电阵列」");
            },0,14);
            ButtonAt(body,"复制本图",644,515,238,46,delegate{
                GUIUtility.systemCopyBuffer=bp.ToBase64String();Alert("蓝图已复制，铺设 "+sheet.Copies+" 次");
            },2,15);
        }
    }
}
