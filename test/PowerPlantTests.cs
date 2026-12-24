using System;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using UnityEngine;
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
    static int powerPlaces;
    // Put a sheet on the ground at the widest and the narrowest place of every
    // latitude band it fits, then test it with the game's own numbers: build
    // colliders, sorter lengths, link and cover distances (all in metres).
    struct GroundBox {public Vector3 C,X,Y,Z,E;}
    static readonly Dictionary<int,float[][]> powerBoxes=new Dictionary<int,float[][]>{
        {2204,new[]{new[]{-.6f,1.5f,.25f,2.05f,2,4.15f}}},{2211,new[]{new[]{-.6f,1.5f,.25f,2.05f,2,4.15f}}},
        {2210,new[]{new[]{0,6.4f,0,2.9f,3.865f,4.3f},new[]{0,6.4f,0,4.3f,3.865f,2.9f},new[]{0,4.83f,0,2.325f,5.41f,2.325f}}},
        {2208,new[]{new[]{0,5f,0,4.7f,.5f,2.7f},new[]{0,5f,0,2.7f,.5f,4.7f},new[]{0,5f,0,2.925f,5,2.35f}}},
        {2201,new[]{new[]{0,2.9f,0,.3f,2.9f,.3f}}},{2212,new[]{new[]{0,6.5f,0,3.45f,.5f,3.45f},new[]{.01f,3,0,1.331f,3,1.5f}}}
    };
    static readonly Dictionary<int,float[]> powerLinks=new Dictionary<int,float[]>{
        {2204,new[]{11.75f,4.5f}},{2211,new[]{11.75f,4.5f}},{2210,new[]{15f,5f}},{2208,new[]{22.5f,10.5f}},{2201,new[]{22.5f,10.5f}},{2212,new[]{53.5f,26.5f}}};
    static readonly int[] bandTops={80,130,155,180,195,210};
    static Vector3 Ground(double x,double y,int from,double cell,double up=0){
        double lat=(from+y)*2*Math.PI/1000,lon=x*cell,r=200.2+up;
        return new Vector3((float)(r*Math.Cos(lat)*Math.Cos(lon)),(float)(r*Math.Sin(lat)),(float)(r*Math.Cos(lat)*Math.Sin(lon)));
    }
    static IEnumerable<GroundBox> Boxes(BlueprintBuilding b,int from,double cell){
        float[][] boxes;if(!powerBoxes.TryGetValue(b.itemId,out boxes))yield break;
        Vector3 p=Ground(b.localOffset_x,b.localOffset_y,from,cell),up=p.normalized;
        var north=(new Vector3(0,1,0)-up*up.y).normalized;var east=(Ground(b.localOffset_x+1,b.localOffset_y,from,cell)-p);east=(east-up*Vector3.Dot(east,up)).normalized;
        double a=b.yaw*Math.PI/180;float c=(float)Math.Cos(a),s=(float)Math.Sin(a);
        Vector3 z=north*c+east*s,x=east*c-north*s;
        foreach(var k in boxes)yield return new GroundBox{C=p+x*k[0]+up*k[1]+z*k[2],X=x,Y=up,Z=z,E=new Vector3(k[3],k[4],k[5])};
    }
    static float Reach(GroundBox b,Vector3 n){return b.E.x*Math.Abs(Vector3.Dot(b.X,n))+b.E.y*Math.Abs(Vector3.Dot(b.Y,n))+b.E.z*Math.Abs(Vector3.Dot(b.Z,n));}
    static bool Touch(GroundBox a,GroundBox b){
        var d=b.C-a.C;Vector3[] u={a.X,a.Y,a.Z},v={b.X,b.Y,b.Z};
        var axes=u.Concat(v).Concat(u.SelectMany(p=>v.Select(q=>Vector3.Cross(p,q)))).Where(n=>n.sqrMagnitude>1e-6f);
        return axes.All(n=>Math.Abs(Vector3.Dot(d,n))<=Reach(a,n)+Reach(b,n));
    }
    static float Away(GroundBox b,Vector3 p){
        var d=p-b.C;float x=Math.Max(0,Math.Abs(Vector3.Dot(d,b.X))-b.E.x),y=Math.Max(0,Math.Abs(Vector3.Dot(d,b.Y))-b.E.y),z=Math.Max(0,Math.Abs(Vector3.Dot(d,b.Z))-b.E.z);
        return (float)Math.Sqrt(x*x+y*y+z*z);
    }
    static int CheckPowerGround(BlueprintData data){
        int places=0,h=data.dragBoxSize_y,low=0;
        foreach(int top in bandTops){
            var starts=new List<int>();
            if(low==0&&h<=161)starts.Add(-h/2);
            if(h<=top-low+1){
                starts.Add(low);
                // Meridians close in quickly past 70 degrees. The builder
                // takes a lower row there, so only that one has to work.
                if(low<196)starts.Add(top-h+1);
            }
            foreach(int from in starts){
                double cell=2*Math.PI/(5*BlueprintUtils.GetLongitudeSegmentCount(low,200));
                CheckPowerPlace(data.buildings,from,cell,"row "+from+" of band "+low+" size "+data.dragBoxSize_x+"x"+h);places++;
            }
            low=top+1;
        }
        return places;
    }
    static void CheckPowerPlace(BlueprintBuilding[] parts,int from,double cell,string where){
        Func<BlueprintBuilding,Vector3> at=b=>Ground(b.localOffset_x,b.localOffset_y,from,cell);
        var solid=parts.Where(b=>powerBoxes.ContainsKey(b.itemId)).Select(b=>new{B=b,P=at(b),Boxes=Boxes(b,from,cell).ToArray()}).OrderBy(b=>b.B.localOffset_y).ToArray();
        for(int i=0;i<solid.Length;i++)for(int j=i+1;j<solid.Length&&solid[j].B.localOffset_y-solid[i].B.localOffset_y<13;j++){
            if((solid[i].P-solid[j].P).sqrMagnitude>400)continue;
            A(!solid[i].Boxes.Any(a=>solid[j].Boxes.Any(b=>Touch(a,b))),"bodies clear at "+where+": "+solid[i].B.itemId+" "+solid[i].B.localOffset_x+","+solid[i].B.localOffset_y+" / "+solid[j].B.itemId+" "+solid[j].B.localOffset_x+","+solid[j].B.localOffset_y);
        }
        foreach(var b in parts.Where(b=>Stock.IsBelt(b.itemId))){
            var p=at(b);p+=p.normalized*.2f;
            foreach(var g in solid)if(b.outputObj!=g.B&&b.inputObj!=g.B&&(g.P-p).sqrMagnitude<200)
                A(g.Boxes.All(x=>Away(x,p)>.3f),"belt clear at "+where+": "+b.localOffset_x+","+b.localOffset_y+" beside "+g.B.itemId+" "+g.B.localOffset_x+","+g.B.localOffset_y);
            if(b.outputObj!=null&&Stock.IsBelt(b.outputObj.itemId)){float d=(at(b)-at(b.outputObj)).sqrMagnitude;A(d<5.3f&&d>.16f,"belt spacing at "+where+" "+d);}
        }
        CheckGroundPower(parts,from,cell,where);
    }
    // One grid that reaches every sorter, machine and station, plants included.
    static void CheckGroundPower(BlueprintBuilding[] parts,int from,double cell,string where){
        Func<BlueprintBuilding,Vector3> at=b=>Ground(b.localOffset_x,b.localOffset_y,from,cell);
        var nodes=parts.Where(b=>powerLinks.ContainsKey(b.itemId)).ToArray();var places=nodes.Select(at).ToArray();
        var seen=new bool[nodes.Length];var queue=new Queue<int>();
        if(nodes.Length>0){seen[0]=true;queue.Enqueue(0);}
        while(queue.Count>0){
            int i=queue.Dequeue();
            for(int j=0;j<nodes.Length;j++)if(!seen[j]){
                float link=Math.Max(powerLinks[nodes[i].itemId][0],powerLinks[nodes[j].itemId][0])-.05f;
                if((places[i]-places[j]).sqrMagnitude<=link*link){seen[j]=true;queue.Enqueue(j);}
            }
        }
        A(seen.All(b=>b),"one power grid at "+where);
        foreach(var b in parts.Where(b=>Stock.IsArm(b.itemId)||Layout.Tower(b.itemId)||b.recipeId>0&&b.localOffset_z<.5f||
            b.itemId==GameIds.Fractionator||b.itemId==GameIds.SprayCoater||b.itemId==GameIds.Piler||b.itemId==GameIds.Dispenser)){
            var p=at(b);
            A(nodes.Where((n,i)=>(places[i]-p).magnitude<=powerLinks[n.itemId][1]-.05f).Any(),"powered at "+where+": "+b.itemId+" "+b.localOffset_x+","+b.localOffset_y);
            if(!Stock.IsArm(b.itemId))continue;
            float length=(p-Ground(b.localOffset_x2,b.localOffset_y2,from,cell)).magnitude;
            bool belts=Stock.IsBelt(b.inputObj.itemId)&&Stock.IsBelt(b.outputObj.itemId);
            bool machines=!Stock.IsBelt(b.inputObj.itemId)&&!Stock.IsBelt(b.outputObj.itemId);
            A(length>(belts?.45f:.65f)&&length<(belts?4.9f:machines?7.4f:5.4f),"sorter length at "+where+" "+length);
        }
    }
    static void CheckEnergyPage(PowerPlant p,Stock s){
        A(p.Count==p.Sheets.Sum(t=>t.Units*t.Copies),"total units");
        foreach(var sheet in p.Sheets){
            var data=RoundTrip(sheet.Data);
            Layout.ValidatePowerClearance(data);
            A(ChainSheets.FitsPage(data,s)&&data.buildings.Length<=LayoutLimits.PageParts,"power page limits");
            // GridCheck counts poles only. Generators carry the grid here, so
            // CheckPowerGround tests links and cover for every node in metres.
            var parts=data.buildings;
            var plants=parts.Where(b=>b.itemId==p.Plant.Building).ToArray();
            A(plants.Length==sheet.Units&&plants.All(b=>b.modelIndex==s.Model(b.itemId)),"units");
            var towers=parts.Where(b=>Layout.Tower(b.itemId)).ToArray();
            A(s.Dock==0?towers.Length==0:towers.Length>0&&towers.All(b=>b.parameters[0]==p.Fuel&&b.parameters[1]==2),"station feed");
            powerPlaces+=CheckPowerGround(data);
            if(p.Receiver){
                foreach(var plant in plants){
                    A(plant.parameters[0]==(p.Photon?1208:0),"gamma mode");
                    A(parts.Count(b=>b.inputObj==plant)==(p.Photon?1:0)&&parts.Count(b=>b.outputObj==plant)==(p.Fuel==0?0:1),"gamma ports");
                }
                A(sheet.Feeds==(p.Fuel==0?0:1)&&(p.Photon?sheet.Outlets>=1&&sheet.Outlets<=2:sheet.Outlets==0),"one inlet and a joined outlet "+sheet.Outlets);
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
        return "PowerPlant PASS: "+pages+" deterministic pages on "+powerPlaces+" places, 4 generator types, 8 fuels, ray modes, grid, capacity and unlock gates";
    }
}
