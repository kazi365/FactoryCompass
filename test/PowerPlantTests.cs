using System;
using System.Linq;
using System.IO;
using System.Globalization;
using FactoryCompass;

public static partial class ChainTests {
    static void CheckPowerData(string source){
        var lines=File.ReadAllLines(source).Select(line=>line.Split('|')).ToArray();
        foreach(var spec in PowerPlant.Types){
            var g=lines.Single(row=>row[0]=="G"&&int.Parse(row[1])==spec.Building);
            A(spec.Model==int.Parse(g[3])&&spec.Generation==long.Parse(g[4])&&spec.Consumption==long.Parse(g[5]),"generator ratings");
            A(Math.Abs(spec.Radius-double.Parse(g[10],CultureInfo.InvariantCulture))<1e-5,"radius");
            if(spec.Slot<0)A(g[15]==""&&g[16]=="0,0,1.41,0;0,0,-1.41,180"&&PowerPlant.PhotonHeat==long.Parse(g[9]),"receiver ports");
            else{
                var position=g[15].Split(';')[spec.Slot].Split(',');
                A(position[2]=="0"&&position[3]=="270"&&-spec.Reach==double.Parse(position[0],CultureInfo.InvariantCulture),"sorter port");
            }
        }
        foreach(int fuel in PowerPlant.Fuels.Take(3).SelectMany(i=>i))
            A(PowerPlant.Heat(fuel)==long.Parse(lines.Single(row=>row[0]=="F"&&int.Parse(row[1])==fuel)[3]),"fuel heat");
    }
    static void CheckEnergyPage(PowerPlant p,Stock s){
        A(p.Count==p.Sheets.Sum(t=>t.Units*t.Copies),"total units");
        foreach(var sheet in p.Sheets){
            var data=RoundTrip(sheet.Data);
            Layout.ValidatePowerClearance(data);
            A(ChainSheets.FitsPage(data,s)&&data.buildings.Length<=LayoutLimits.PageParts,"power page limits");
            GridCheck(data);
            var parts=data.buildings;
            var plants=parts.Where(b=>b.itemId==p.Plant.Building).ToArray();
            A(plants.Length==sheet.Units&&plants.All(b=>b.modelIndex==s.Model(b.itemId)),"units");
            var towers=parts.Where(b=>Layout.Tower(b.itemId)).ToArray();
            A(s.Dock==0?towers.Length==0:towers.Length>0&&towers.All(b=>b.parameters[0]==p.Fuel&&b.parameters[1]==2),"station feed");
            var poles=parts.Where(b=>b.itemId==GameIds.TeslaTower||b.itemId==GameIds.SatelliteSubstation).ToArray();
            foreach(var pole in poles.Where(b=>b.itemId==GameIds.TeslaTower&&
                Math.Abs(2*b.localOffset_y-data.dragBoxSize_y+1)>=116))
                A(!poles.Any(b=>b.itemId==GameIds.TeslaTower&&b.localOffset_y==pole.localOffset_y&&
                    Math.Abs(b.localOffset_x-pole.localOffset_x)==3),"high-latitude Tesla clearance");
            foreach(var b in plants.Concat(towers)){
                A(poles.Any(t=>Math.Pow(b.localOffset_x-t.localOffset_x,2)+Math.Pow(b.localOffset_y-t.localOffset_y,2)
                    <=(t.itemId==GameIds.TeslaTower?70:444)),"grid range");
            }
            if(p.Receiver){
                foreach(var plant in plants){
                    A(plant.parameters[0]==(p.Photon?1208:0),"gamma mode");
                    A(parts.Count(b=>b.inputObj==plant)==(p.Photon?1:0)&&parts.Count(b=>b.outputObj==plant)==(p.Fuel==0?0:1),"gamma ports");
                }
            }else{
                var arms=parts.Where(b=>Stock.Arms.Contains(b.itemId)).ToArray();
                A(arms.Length==plants.Length&&arms.All(a=>a.filterId==p.Fuel&&a.outputToSlot==p.Plant.Slot&&a.outputObj.itemId==p.Plant.Building),"fuel sorting");
                var heads=parts.Where(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>=2).ToArray();
                A(heads.Length==sheet.Feeds&&heads.All(b=>b.parameters[0]==p.Fuel&&b.parameters[1]<=ArmTransport.Belt(b.itemId)),"fuel bandwidth");
            }
        }
    }
    public static string PowerPlantChecks(string fixture,string source,string folder){
        Stock s;Vanilla(fixture,out s);s.Grid=1;s.BeltTier=1;s.ArmTier=1;
        CheckPowerData(source);
        double mw;
        A(PowerPlant.ParseMW("1.2 * 1000",false,out mw)&&mw==1200&&PowerPlant.ParseMW("1.2 GW",false,out mw)&&mw==1200&&
            PowerPlant.ParseMW("200 MW",true,out mw)&&mw==200&&!PowerPlant.ParseMW("1/0",true,out mw),"expression");
        if(folder!="")Directory.CreateDirectory(folder);
        int pages=0;
        var rates=new[]{60.0,36,18,24,3,1.5,.6,.12};
        int index=0;
        for(int kind=0;kind<4;kind++)foreach(int fuel in PowerPlant.Fuels[kind]){
            foreach(bool photon in kind==3?new[]{false,true}:new[]{false}){
                var sun=new PowerPlant.Sun{Photon=photon,Loss=.25};
                double unit=kind==0?2.16:kind==1?15:kind==2?(fuel==1804?144:72):(photon?120:15)*(fuel==0?1:2);
                int units=kind==0?8:kind==1?13:5;
                var p=new PowerPlant(kind,fuel,(units-.01)*unit,sun);
                A(p.Count==units&&Math.Abs(p.UnitMW-unit)<1e-8,"count and output");
                double rate=kind==3?(fuel==0?0:.1):rates[index++];
                A(Math.Abs(p.FuelRate-rate*units)<1e-8,"full-load consumption");
                if(p.Receiver)A(Math.Abs(p.SphereGW-p.Rated/.85/1000)<1e-8&&Math.Abs(p.Photons-(photon?p.Rated/20:0))<1e-8,"gamma loss / photon heat");
                for(s.Dock=0;s.Dock<=(fuel==0?0:2);s.Dock++){
                    p.Build(s);
                    CheckEnergyPage(p,s);
                    if(fuel==1006)A(p.Feeds==2,"coal split at 360/min");
                    var bp=p.Sheets.Single().Data;
                    string name="power-"+p.Plant.Building+"-"+fuel+"-"+(photon?"photon":"grid")+"-"+new[]{"belt","pls","ils"}[s.Dock];
                    string code=bp.ToBase64String();
                    p.Build(s);
                    A(p.Sheets.Single().Data.ToBase64String()==code,"array determinism");
                    if(folder!="")File.WriteAllText(Path.Combine(folder,name+".txt"),code);
                    pages++;
                }
            }
        }
        // User-facing presets, large blocks, partial pages and receivers with
        // no belts. Exercise real world defaults (highest belt / pile sorter).
        s.BeltTier=0;s.ArmTier=4;s.InGame=true;s.Limit=-1;
        foreach(int dock in new[]{0,1,2}){
            s.Dock=dock;
            var stress=new[]{
                new PowerPlant(0,1006,200,null),
                new PowerPlant(1,1802,1200,null),
                new PowerPlant(2,1804,8640,null),
                new PowerPlant(2,1804,17280,null),
                new PowerPlant(3,1209,8640,new PowerPlant.Sun{Photon=true}),
                new PowerPlant(3,1209,1800,new PowerPlant.Sun()),
                new PowerPlant(3,1209,5,new PowerPlant.Sun())};
            foreach(var p in stress){
                p.Build(s);CheckEnergyPage(p,s);
                A(p.Copies==1,"fit a full array before paginating "+p.Plant.Building+" dock "+dock);
                foreach(var part in p.Sheets){
                    string name="large-"+p.Plant.Building+"-"+dock+"-"+part.Units+(p.Photon?"-photon":"");
                    if(folder!="")File.WriteAllText(Path.Combine(folder,name+".txt"),part.Data.ToBase64String());
                    pages++;
                }
            }
        }
        s.Dock=0;
        var one=new PowerPlant(3,0,1,new PowerPlant.Sun());
        one.Build(s);CheckEnergyPage(one,s);
        if(folder!="")File.WriteAllText(Path.Combine(folder,"single-ray.txt"),one.Sheets[0].Data.ToBase64String());
        pages++;
        var warm=new PowerPlant(3,1209,600,new PowerPlant.Sun());
        A(warm.Count==20&&warm.FuelRate==2,"3600 points every tenth tick: 2 lenses per minute");
        var mean=new PowerPlant.Sun{DayMean=true,Latitude=0};
        A(Math.Abs(mean.Strength(false)-.5)<1e-7,"equatorial mean");
        mean.Latitude=80;mean.Declination=-20;
        A(mean.Strength(false)==0,"polar night");
        var limited=new PowerPlant(0,1006,80,null);
        var fusion=new PowerPlant(1,1802,1200,null);
        s.Limit=900;
        fusion.Build(s);CheckEnergyPage(fusion,s);
        A(fusion.Copies==1&&fusion.Count==80&&fusion.Parts<=900,"join full array under the save cap");
        s.SiteWidth=30;s.SiteHeight=70;
        fusion.Build(s);CheckEnergyPage(fusion,s);
        A(fusion.Copies>1,"respect array site restrictions");
        s.SiteWidth=s.SiteHeight=0;
        s.Dock=0;s.Limit=50;s.BeltTier=1;s.ArmTier=1;
        limited.Build(s);CheckEnergyPage(limited,s);
        A(limited.Copies>1&&limited.Sheets.All(x=>x.Data.buildings.Length<=50),"blueprint cap");
        s.Unlocked=id=>id!=2204;
        bool rejected=false;
        try{limited.Build(s);}catch(InvalidOperationException){rejected=true;}
        A(rejected&&limited.Sheets.Count==0,"technology gate");
        return "PowerPlant PASS: "+pages+" deterministic pages, 4 generator types, 8 fuels, ray modes, grid, capacity and unlock gates";
    }
}
