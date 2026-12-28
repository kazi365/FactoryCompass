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
        float powerDue;

        // Any change draws a new array once the choices rest for a moment.
        void ResetPower(){
            generation=null;powerError="";plantPage=0;powerDue=Time.unscaledTime+.35f;Dirty();
        }
        void PowerTick(){
            if(powerDue==0||page!=Page.Power||Time.unscaledTime<powerDue)return;
            GeneratePower();Dirty();
        }
        void OpenPower(double mw){
            plantUnit=plantMode=0;
            plantTarget.text=mw.ToString("0.#########",CultureInfo.InvariantCulture);
            var player=World.Playing?GameMain.mainPlayer:null;
            plantLatitude.text=(player==null?0:Math.Asin(player.position.normalized.y)*180/Math.PI).ToString("0.#",CultureInfo.InvariantCulture);
            int kind=Array.FindIndex(PowerPlant.Types,t=>World.Item(t.Building));
            plantKind=Math.Max(0,kind);plantDock=plantBelt=0;plantFuel=FirstFuel(plantKind);
            Go(Page.Power);
            GeneratePower();
        }
        // Receivers list "no lens" first. Others start with a fuel at hand.
        static int FirstFuel(int kind){return kind==3?0:Math.Max(0,Array.FindIndex(PowerPlant.Fuels[kind],World.Item));}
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
            ResetPower();powerDue=0;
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
                PlaceStock(stock);
                plan.Build(stock);
                generation=plan;
            }catch(Exception ex){powerError=ex.Message;}
        }

        void PowerPanel(){
            bool ray=plantKind==3;
            bool photon=ray&&plantMode==1;
            bool feed=!ray||plantFuel==1;
            Section("发电阵列",World.Playing?"":"主菜单试算");
            if(!ray)LatitudeSelector(body,300,13,176,33);
            Options(body,24,72,856+Wider,38,PowerPlant.Types.Select(t=>World.Name(t.Building)+(World.Item(t.Building)?"":"  未解锁")).ToArray(),
                plantKind,k=>{plantKind=k;plantMode=0;plantFuel=FirstFuel(k);ResetPower();},14);
            Label(body,photon?"接收功率":"发电功率",24,126,84,36,13,Mute);
            Options(body,284,126,98,36,new[]{"MW","GW"},plantUnit,k=>{plantUnit=k;ResetPower();},13);
            if(ray){
                Label(body,"用途",24,174,84,34,13,Mute);
                Options(body,110,174,272,34,new[]{"直接发电","生产临界光子"},plantMode,k=>{plantMode=k;ResetPower();},13);
                Label(body,"引力透镜",24,220,84,34,13,Mute);
                Options(body,110,220,272,34,new[]{"不用","用传送带送入"},plantFuel,k=>{plantFuel=k;ResetPower();},13);
                Label(body,"纬度",24,266,84,34,13,Mute);
                Options(body,202,266,180,34,new[]{"正午","昼夜平均"},plantTime,k=>{plantTime=k;ResetPower();},13);
                Label(body,"连续接收",24,312,84,34,13,Mute);
                Options(body,110,312,272,34,new[]{"0%","50%","100%"},plantWarm,k=>{plantWarm=k;ResetPower();},13);
            }else{
                int[] fuels=PowerPlant.Fuels[plantKind];
                Label(body,"燃料",24,172,84,28,13,Mute);
                for(int j=0;j<fuels.Length;j++){
                    int k=j,id=fuels[j];
                    var entry=Round(body,24+183*(j%2),202+46*(j/2),175,40,k==plantFuel?Selected:Panel,7);
                    Icon(entry,id,9,8,24);
                    Label(entry,World.Name(id),41,0,World.Item(id)?128:80,40,13,k==plantFuel?Teal:World.Item(id)?Ice:Ghost);
                    if(!World.Item(id))Right(entry,"未解锁",119,0,48,40,12,Ghost);
                    ActionOn(entry,()=>{plantFuel=k;ResetPower();});
                }
            }
            if(feed){
                Label(body,"供料方式",24,364,84,34,13,Mute);
                Options(body,110,364,272,34,new[]{"传送带","行星塔","星际塔"},plantDock,k=>{plantDock=k;ResetPower();},13);
            }
            if(feed||photon){
                Label(body,"传送带",24,410,84,34,13,Mute);
                Options(body,110,410,272,34,new[]{"最高","I","II","III"},plantBelt,k=>{plantBelt=k;ResetPower();},13);
            }
            Label(body,photon?"只生产光子，不发电。按当前太阳角度估算，不含增产。":ray?"按当前太阳角度估算，不含增产。":
                "按满负荷耗料计算，不含增产和供料设施的耗电。",24,456,358,30,12,Ghost);
            var map=Round(body,402,126,478+Wider,250+Taller,Ink,9);
            var p=generation;
            if(p==null){
                Center(map,powerError==""?"正在出图…":powerError,20,84,438+Wider,82,14,powerError==""?Mute:Gold);
                return;
            }
            var sheet=p.Sheets[plantPage];var bp=sheet.Data;
            string reaches=ReachText(p.Sheets.Select(t=>t.Data).ToList());
            Label(map,sheet.Units+" 台  ·  "+bp.buildings.Length+" 件"+(reaches==""?"":"  ·  "+reaches)+(sheet.Copies>1?"  ·  这张要铺 "+sheet.Copies+" 次":""),14,5,360+Wider,32,13,Ice);
            ButtonAt(map,"放大",398+Wider,7,70,28,()=>OpenLarge(bp),0,13);
            PaintPlan(map,bp,10,42,458+Wider,198+Taller,false);
            // The three figures a player checks before building.
            string[] titles={p.Photon?"接收功率":"发电功率","设备",p.Photon?"光子 / 分":p.Fuel==0?"戴森球供能":World.Name(p.Fuel)+" / 分"};
            string[] values={Num(p.Rated)+" MW",p.Count+" 台",p.Photon?Num(p.Photons):p.Fuel==0?Num(p.SphereGW)+" GW":Num(p.FuelRate)};
            for(int k=0;k<3;k++){
                int span=(486+Wider)/3;
                var tile=Round(body,402+span*k,386+Taller,span-8,60,Panel,8);
                Label(tile,titles[k],12,6,134,20,12,Mute);
                Label(tile,values[k],12,25,134,30,18,k==0?Teal:Ice,TextAnchor.MiddleLeft,true);
            }
            string hint=(p.Sheets.Count>1?"共 "+p.Parts+" 件  ·  ":"")+(p.Fuel==0?"":p.Feeds+" 路进料  ·  ")+(p.Outlets==0?"":p.Outlets+" 路光子  ·  ")+
                (ray?"日照 "+Num(100*p.Strength)+"%  ·  "+(p.Photon||p.Fuel!=0?"需戴森球 "+Num(p.SphereGW)+" GW":"效率 "+Num(p.Efficiency*100)+"%"):
                "单台 "+Num(p.UnitMW)+" MW"+(plantDock==0?"":"  ·  物流塔需要另配运输机"));
            Label(body,hint,404,450+Taller,476+Wider,26,12,Mute);
            Pager(body,plantPage,p.Sheets.Count,402,478+Taller,176,k=>{plantPage=k;Dirty();});
            int fuelX=p.Sheets.Count>1?594:402;
            if(feed&&planner.Recipes.ContainsKey(p.Fuel)){
                int copies=(int)Math.Ceiling(p.FuelRate/10000);
                string line="规划"+(ray?"透镜":"燃料")+"产线";
                ButtonAt(body,copies==1?"去"+line:line+"，建 "+copies+" 条",fuelX,480+Taller,copies==1?160:220,32,
                    ()=>Gap(p.Fuel,p.FuelRate/copies),0,13);
            }else if(feed)Label(body,World.Name(p.Fuel)+"靠采集获得，需要持续供应",fuelX+2,480+Taller,280,32,12,Gold);
            bool fits=World.Playing&&World.Fits(bp.buildings.Length);
            ButtonAt(body,"保存蓝图",(World.Playing?474:690)+Wider,522+Taller,World.Playing?104:190,42,delegate{
                int saved=0;
                foreach(var part in p.Sheets)
                    if(WritePage(part.Data,"发电阵列","铺设"+part.Copies+"次 "))saved++;
                catalog.Scan();Alert(saved==0?"已保存过同一布局":"已保存 "+saved+" 张至「发电阵列」");
            },World.Playing?0:2,14);
            if(!World.Playing){Right(body,OnlyInGame,402+Wider,522+Taller,276,42,13,Mute);return;}
            HintOn(ButtonAt(body,"自己选位置",586+Wider,522+Taller,96,42,fits?(Action)(()=>PreviewPage(bp)):null,fits?0:4,14),HandTip);
            BuildButtons(690+Wider,522+Taller,fits?"建造":"超出蓝图上限 "+World.Limit,
                fits?(Action)(()=>BuildHere("发电阵列",p.Sheets.SelectMany(s=>Enumerable.Repeat(s.Data,s.Copies)))):null,
                fits?(Action)(()=>PickSite("发电阵列",p.Sheets.SelectMany(s=>Enumerable.Repeat(s.Data,s.Copies)))):null,fits?15:13);
        }
    }
}
