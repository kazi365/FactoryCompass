using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using FactoryCompass;

// Plans for other latitudes. Every page is put on the ground in all the ways
// the zone allows and measured there in metres.
public static partial class ChainTests {
    static Vector3 GridPoint(double column,double row,LatitudeBand band,double radius){
        return BlueprintUtils.GetDir((float)(column*2*Math.PI/band.Around),(float)(row*2*Math.PI/(band.Segments*5)))*(float)radius;
    }
    static void ZoneTable(){
        A(string.Join(" ",Latitude.Zones(200).Select(z=>z.Name+":"+z.Rows).ToArray())=="0–29°:161 29–47°:50 47–65°:25 65–76°:15","zones of a stock planet");
        foreach(int size in new[]{80,100,160,200,400}){
            var zones=Latitude.Zones(size);var bands=Latitude.Bands(size);
            A(zones.Length>0&&zones[0].Middle&&zones.Skip(1).All(z=>!z.Middle&&z.Rows>=Latitude.LeastRows),"zones on size "+size);
            A(zones.Skip(1).Select((z,i)=>z.Rows<zones[i].Rows&&z.From>=zones[i].To).All(b=>b),"zones in order on size "+size);
            foreach(var band in bands)for(int row=band.Low;row<=band.High;row++){
                A(BlueprintUtils.GetLongitudeSegmentCount(row,size)*5==band.Around,"cells of row "+row+" on size "+size);
                double real=(GridPoint(3,row,band,size+.2)-GridPoint(4,row,band,size+.2)).magnitude;
                A(Math.Abs(real-band.Cell(row))<.006,"cell width of row "+row+" on size "+size+" "+real);
            }
            foreach(var zone in zones)foreach(int side in new[]{1,-1}){
                A(Latitude.ZoneAt(size,side*zone.Bands[0].Near)==zone&&Latitude.ZoneAt(size,side*zone.Bands.Last().Far)==zone,"zone edges on size "+size);
                A(zone.Holds(zone.Clamp(side*9999))&&zone.Clamp(side*9999)*side>0,"clamp keeps the side");
            }
            A(Latitude.ZoneAt(size,size*5/4)==zones.Last(),"the pole belongs to the last zone");
        }
    }
    // The running game is asked for its own boxes. The same ones in another
    // order change nothing, others take the place of the table.
    static void LiveSizes(){
        int[] ids={GameIds.AssemblerI,GameIds.ILS,GameIds.ArtificialStar,GameIds.TeslaTower};
        var before=ids.ToDictionary(id=>id,id=>Latitude.Body(id));
        A(Latitude.Learn(id=>null).Length==0,"sizes without a game");
        A(Latitude.Learn(id=>Latitude.Body(id).Reverse().ToArray()).Length==0&&ids.All(id=>Latitude.Body(id)==before[id]),"same boxes in another order");
        var wide=new[]{new[]{0,0,2.4,2.4,0,5.0}};
        A(Latitude.Learn(id=>id==GameIds.AssemblerI?wide:null).SequenceEqual(new[]{GameIds.AssemblerI})&&Latitude.Body(GameIds.AssemblerI)[0][2]==2.4,"a changed building");
        Latitude.Learn(id=>id==GameIds.AssemblerI?before[id]:null);
        A(Latitude.Body(GameIds.AssemblerI)[0][2]==1.91,"the old size is back");
    }
    // Near the equator the cells narrow a little too. Plants side by side
    // touch about fifty rows away from it, so a page with plants at both ends
    // has no place once it is too high.
    static void HighPages(Stock basic){
        Func<int,BlueprintData> page=last=>new BlueprintData{dragBoxSize_x=15,dragBoxSize_y=last+7,
            buildings=new[]{0,last}.SelectMany(y=>new[]{3,10}.Select(x=>new BlueprintBuilding{itemId=2317,modelIndex=376,
                localOffset_x=x,localOffset_x2=x,localOffset_y=y+3,localOffset_y2=y+3})).Select((b,i)=>{b.index=i;return b;}).ToArray()};
        var s=basic.Fresh();s.Zone=null;s.SiteHeight=0;s.Limit=0;
        A(ChainSheets.FitsPage(page(90),s),"plants 90 rows apart have a place");
        A(!ChainSheets.FitsPage(page(111),s),"plants 111 rows apart have none");
        // Do not confuse a good snap near one edge with a drawing suitable
        // for the whole zone. These pairs have the same seven-cell pitch.
        foreach(int index in new[]{0,1}){
            var zone=Latitude.Zones(200)[index];
            var band=zone.Bands[0];
            var edge=page(index==0?114:28);
            edge.buildings=edge.buildings.Skip(2).ToArray();
            edge.dragBoxSize_y=index==0?121:45;
            for(int i=0;i<edge.buildings.Length;i++)edge.buildings[i].index=i;
            var fit=new LatitudeFit(edge);
            A(fit.At(band,band.Low),"edge snap available in "+zone.Name);
            A(!fit.Fits(zone),"edge-only drawing accepted in "+zone.Name);
        }
        s.IntegratedMall=true;A(!ChainSheets.FitsPage(page(111),s),"shops near the equator are measured too");
    }
    // The same page as the game shows it after so many quarter turns.
    static BlueprintData Turned(BlueprintData page,int quarters){
        var copy=RoundTrip(page);
        for(int n=0;n<quarters;n++){
            int h=copy.dragBoxSize_y;
            foreach(var b in copy.buildings){
                float x=b.localOffset_x,x2=b.localOffset_x2;
                b.localOffset_x=h-1-b.localOffset_y;b.localOffset_y=x;
                b.localOffset_x2=h-1-b.localOffset_y2;b.localOffset_y2=x2;
                b.yaw-=90;b.yaw2-=90;
            }
            copy.dragBoxSize_y=copy.dragBoxSize_x;copy.dragBoxSize_x=h;
        }
        return copy;
    }
    // Machines, towers and poles as boxes in metres.
    static GroundBox[] Solid(BlueprintBuilding b,int from,double cell){
        double rise=b.localOffset_z*4/3;
        Vector3 p=Ground(b.localOffset_x,b.localOffset_y,from,cell,rise),up=p.normalized;
        var north=(new Vector3(0,1,0)-up*up.y).normalized;var east=Ground(b.localOffset_x+1,b.localOffset_y,from,cell,rise)-p;east=(east-up*Vector3.Dot(east,up)).normalized;
        double a=b.yaw*Math.PI/180;float c=(float)Math.Cos(a),s=(float)Math.Sin(a);
        Vector3 z=north*c+east*s,x=east*c-north*s;
        // The paste check lets bodies touch, so three millimetres are let go.
        return Latitude.Body(b.itemId).Select(k=>new GroundBox{C=p+x*(float)k[0]+z*(float)k[1]+up*(float)((k[4]+k[5])*.5),
            X=x,Y=up,Z=z,E=new Vector3((float)k[2]-.003f,(float)(k[5]-k[4])*.5f-.003f,(float)k[3]-.003f)}).ToArray();
    }
    static bool Along(BlueprintBuilding a,BlueprintBuilding b){return ((int)Math.Round(a.yaw/90)-(int)Math.Round(b.yaw/90))%2==0;}
    // A sorter as the game lays it: ends at machines on their sockets, ends on
    // belts slid along, and a longer box where it stands on a belt.
    static GroundBox Sorter(BlueprintBuilding b,int from,double cell){
        Func<BlueprintBuilding,Vector3> at=q=>Ground(q.localOffset_x,q.localOffset_y,from,cell);
        Vector3 a=at(b),e=Ground(b.localOffset_x2,b.localOffset_y2,from,cell);
        bool beltA=Stock.IsBelt(b.inputObj.itemId),beltB=Stock.IsBelt(b.outputObj.itemId);
        // Sockets keep their distance in metres whatever the cells measure.
        Func<BlueprintBuilding,double,double,Vector3> socket=(m,x,y)=>{
            Vector3 p=at(m),up=p.normalized,north=(new Vector3(0,1,0)-up*up.y).normalized;
            var east=Ground(m.localOffset_x+1,m.localOffset_y,from,cell)-p;east=(east-up*Vector3.Dot(east,up)).normalized;
            return p+east*(float)((x-m.localOffset_x)*1.2566371)+north*(float)((y-m.localOffset_y)*1.2566371);
        };
        Func<Vector3,Vector3> facing=p=>{
            Vector3 up=p.normalized,north=(new Vector3(0,1,0)-up*up.y).normalized;double turn=b.yaw*Math.PI/180;
            return north*(float)Math.Cos(turn)+Vector3.Cross(up,north)*(float)Math.Sin(turn);
        };
        if(!beltA){
            var move=socket(b.inputObj,b.localOffset_x,b.localOffset_y)-a;a+=move;
            if(beltB&&!Along(b.outputObj,b)){var f=facing(e);e+=move-f*Vector3.Dot(move,f);}
        }
        if(!beltB){
            var move=socket(b.outputObj,b.localOffset_x2,b.localOffset_y2)-e;e+=move;
            if(beltA&&!Along(b.inputObj,b)){var f=facing(a);a+=move-f*Vector3.Dot(move,f);}
        }
        var z=e-a;float length=z.magnitude;z=z.normalized;
        Vector3 rise=((a+e)*.5f).normalized,side=Vector3.Cross(rise,z).normalized;
        float ends=(beltA?.35f:0)+(beltB?.35f:0);
        return new GroundBox{C=(a+e)*.5f+z*((beltB?.35f:0)-(beltA?.35f:0)),X=side,Y=Vector3.Cross(z,side).normalized,Z=z,
            E=new Vector3(.26f,.3f,Math.Max(.1f,length*.5f-.385f+ends))};
    }
    static void CheckSorters(BlueprintBuilding[] parts,int from,double cell,string where){
        var arms=parts.Where(b=>Stock.IsArm(b.itemId)&&b.inputObj!=null&&b.outputObj!=null)
            .Select(b=>new{B=b,Box=Sorter(b,from,cell)}).OrderBy(b=>b.B.localOffset_y+b.B.localOffset_y2).ToArray();
        for(int i=0;i<arms.Length;i++)for(int j=i+1;j<arms.Length;j++){
            var a=arms[i];var b=arms[j];
            if(b.B.localOffset_y+b.B.localOffset_y2-a.B.localOffset_y-a.B.localOffset_y2>10)break;
            if((a.Box.C-b.Box.C).sqrMagnitude>30)continue;
            A(!Touch(a.Box,b.Box),"sorters clear at "+where+": "+a.B.localOffset_x+","+a.B.localOffset_y+" / "+b.B.localOffset_x+","+b.B.localOffset_y);
        }
    }
    // The three cells next to a building they are wired to may touch it.
    static HashSet<BlueprintBuilding> LaneOf(BlueprintBuilding end,BlueprintBuilding[] parts){
        var lane=new HashSet<BlueprintBuilding>();
        foreach(var b in parts.Where(b=>Stock.IsBelt(b.itemId)))
            if(b.outputObj==end){
                var step=new[]{b};
                for(int k=0;k<3;k++){lane.UnionWith(step);var now=step;step=parts.Where(q=>Stock.IsBelt(q.itemId)&&now.Contains(q.outputObj)).ToArray();}
            }else if(b.inputObj==end){
                var step=b;for(int k=0;k<3&&step!=null&&Stock.IsBelt(step.itemId);k++){lane.Add(step);step=step.outputObj;}
            }
        return lane;
    }
    static void CheckPlace(BlueprintBuilding[] parts,int from,double cell,string where){
        Func<BlueprintBuilding,Vector3> at=b=>Ground(b.localOffset_x,b.localOffset_y,from,cell,b.localOffset_z*4/3);
        Func<BlueprintBuilding,string> name=b=>b.itemId+" "+b.localOffset_x+","+b.localOffset_y;
        var solid=parts.Where(b=>b.localOffset_z<.5f&&Latitude.Body(b.itemId).Length>0).Select(b=>new{B=b,P=at(b),Boxes=Solid(b,from,cell)}).OrderBy(b=>b.B.localOffset_y).ToArray();
        for(int i=0;i<solid.Length;i++)for(int j=i+1;j<solid.Length&&solid[j].B.localOffset_y-solid[i].B.localOffset_y<13;j++){
            var a=solid[i];var b=solid[j];
            float gap=(a.P-b.P).magnitude;
            if(gap>31)continue;
            if(Layout.Tower(a.B.itemId)&&Layout.Tower(b.B.itemId))
                A(gap>(a.B.itemId==GameIds.ILS||b.B.itemId==GameIds.ILS?28.99f:14.99f),"tower distance at "+where+": "+name(a.B)+" / "+name(b.B)+" "+gap);
            if(gap<16)A(!a.Boxes.Any(x=>b.Boxes.Any(y=>Touch(x,y))),"bodies clear at "+where+": "+name(a.B)+" / "+name(b.B));
        }
        var lanes=solid.Where(g=>Layout.Tower(g.B.itemId)||g.B.itemId==GameIds.Fractionator).Select(g=>g.B).Distinct().ToDictionary(b=>b,b=>LaneOf(b,parts));
        foreach(var b in parts.Where(b=>Stock.IsBelt(b.itemId))){
            var p=at(b);p+=p.normalized*.2f;
            foreach(var g in solid){
                // a coater stands on its lane and under the one with proliferator
                if(g.B.itemId==GameIds.SprayCoater)continue;
                if(b.outputObj==g.B||b.inputObj==g.B||(g.P-p).sqrMagnitude>100)continue;
                if(lanes.ContainsKey(g.B)&&lanes[g.B].Contains(b))continue;
                A(g.Boxes.All(x=>Away(x,p)>.23f),"belt clear at "+where+": "+name(b)+" beside "+name(g.B));
            }
            if(b.outputObj!=null&&Stock.IsBelt(b.outputObj.itemId)){float d=(at(b)-at(b.outputObj)).sqrMagnitude;A(d<5.301f&&d>.16f,"belt step at "+where+": "+name(b)+" "+d);}
        }
        var nodes=parts.Where(b=>powerLinks.ContainsKey(b.itemId)).Select(b=>new{B=b,P=at(b)}).ToArray();
        for(int i=0;i<nodes.Length;i++)for(int j=i+1;j<nodes.Length;j++)
            A((nodes[i].P-nodes[j].P).magnitude>=3.5f,"power nodes apart at "+where+": "+name(nodes[i].B)+" / "+name(nodes[j].B));
        CheckSorters(parts,from,cell,where);
        CheckGroundPower(parts,from,cell,where);
    }
    // Lowest and highest place of the page in every band of the zone.
    static int CheckPlaces(BlueprintData page,LatitudeZone zone,string name){
        int places=0;
        foreach(int quarters in new[]{0,1,2,3}){
            var fit=new LatitudeFit(page,quarters%2==1);BlueprintData view=null;
            foreach(var band in zone.Bands){
                var rows=Enumerable.Range(band.Low,Math.Max(0,band.Rows-fit.Rows+1)).Where(r=>fit.At(band,r,quarters>1)).ToArray();
                if(rows.Length==0)continue;
                if(view==null)view=Turned(page,quarters);
                foreach(int row in new[]{rows[0],rows[rows.Length-1]}.Distinct()){
                    CheckPlace(view.buildings,row,2*Math.PI/band.Around,name+" turned "+quarters+" at row "+row+" of "+zone.Name);places++;
                }
            }
        }
        return places;
    }
    static void CheckZonePages(List<BlueprintData> pages,Stock s,string name,ref int count,ref int places){
        foreach(var source in pages){
            var page=RoundTrip(source);
            Layout.ValidatePowerClearance(page);
            A(ChainSheets.FitsPage(page,s)&&page.dragBoxSize_y<=s.Zone.Rows,name+" is too tall for "+s.Zone.Name);
            A(LatitudeFit.Fits(page,s.Zone),name+" has no place at "+s.Zone.Name);
            int spots=CheckPlaces(page,s.Zone,name);
            A(spots>=s.Zone.Bands.Length,name+" was not measured");
            places+=spots;count++;
        }
    }
    static ShopPlan ZoneShop(Planner p,Stock s,int mode,params int[] ids){
        var t=s.Fresh();
        t.InGame=t.IntegratedMall=t.PreferShopTech=t.Bidirectional=t.CanDeliver=true;t.Limit=45000;t.StackInput=t.StackOutput=4;
        t.CourierMaxAngle=180;t.CourierSpeed=20;t.Carry=20;
        t.Limits=ids.ToDictionary(id=>id,s.Stack);
        t.Mode=mode==3?2:1;t.ShopBoundary=mode==0?0:mode==1?1:2;t.Dock=mode>=4?mode-3:0;
        return new ShopPlanner(p,t,k=>k,Basket(ids),1,new HashSet<int>(),new HashSet<int>(),new Dictionary<int,LocalFeed>()).ChooseBus(()=>false);
    }
    // A search may find a different row or turn the sheet over. Also check the
    // requested centre directly, including both ways of rounding a half row.
    static int CheckCentres(BlueprintData source,LatitudeZone zone,string name){
        var page=RoundTrip(source);
        Layout.ValidatePowerClearance(page);
        var fit=new LatitudeFit(page,false,zone.Segments);
        var back=Turned(page,2);
        int places=0;
        foreach(var north in zone.Bands){
            var south=Latitude.Bands(zone.Segments).Single(b=>b.Low==-north.High);
            foreach(var band in new[]{north,south}){
                int room=band.Rows-fit.Rows;
                A(room>=0,name+" taller than "+zone.Name);
                foreach(int row in new[]{band.Low+room/2,band.Low+(room+1)/2}.Distinct())
                foreach(bool flip in new[]{false,true}){
                    string where=name+" row "+row+" yaw "+(flip?180:0);
                    CheckPlace((flip?back:page).buildings,row,2*Math.PI/band.Around,where);
                    A(fit.At(band,row,flip),"centre rejected at "+where);
                    places++;
                }
            }
        }
        return places;
    }
    // Use the panel search with late research and automatic station stacking,
    // as in flow/plan/Sheets.cs. Keep the control order independent of the first.
    static void LateCentres(string fixture,LatitudeZone zone,int product,int rate,bool single,int spray=0){
        Stock basic;var recipes=Vanilla(fixture,out basic);var s=basic.Fresh();
        s.Zone=zone;s.SiteHeight=zone.Rows;
        s.LabDepth=15;s.StationStack=s.StackInput=s.StackOutput=4;s.LegacyStack=6;
        s.AutoStationStack=true;s.Facilities=new FacilityProfile(78.4,200,warpDrive:true);
        s.Spray=recipes.Spray=spray;
        var task=new AutoPlan{Recipes=recipes,Product=product,PerMinute=rate,Stock=s,
            Family=i=>i,Outside=new HashSet<int>{1120,1121,1208}};
        AutoPlan.Result best=null;
        new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
            ()=>false,(m,r)=>{if(r.Complete)best=r;});
        string name="late "+product+" "+rate+(spray>0?" sprayed":"")+" in "+zone.Name;
        A(best!=null&&best.Pick!=null,name+" has no complete plan");
        var pick=best.Pick;
        A(AutoPlan.Safe(pick.Trial)&&pick.Trial.Rate[product]>=rate-1e-6,name+" misses its goal");
        var pages=pick.Layouts.Pages;
        A(pages.Count>0&&(!single||pages.Count==1),name+" unexpected page count "+pages.Count);
        int places=0;
        for(int i=0;i<pages.Count;i++)places+=CheckCentres(pages[i],zone,name+" page "+(i+1));
        Console.WriteLine(name+" checked "+pages.Count+" pages at "+places+" centre placements");
    }
    // A range of latitudes that the player typed.
    static void Ranges(string fixture){
        foreach(int size in new[]{100,200,400}){
            foreach(var zone in Latitude.Zones(size))A(Latitude.Within(size,zone.From>0?zone.From-1:0,zone.To+1)!=null,"room around "+zone.Name+" on size "+size);
            A(Latitude.Within(size,0,90)==Latitude.Zones(size)[0],"the whole planet is planned for the equator");
            for(int low=0;low<76;low+=5)for(int high=low+1;high<=90;high+=7){
                var zone=Latitude.Within(size,low,high);
                if(zone==null)continue;
                double line=360.0/(size*5);
                A(zone.Rows>=Latitude.LeastRows&&zone.Bands.All(b=>b.Near*line>=low-1e-6&&b.Far*line<=high+1e-6),"range "+low+"-"+high+" on size "+size);
                A(zone==Latitude.Within(size,low,high)&&zone.Rings().All(b=>b.Rows>0&&zone.Holds(b.Low)&&zone.Holds(b.High)),"range "+low+"-"+high+" keeps its bands");
                foreach(var b in zone.Rings())for(int row=b.Low;row<=b.High;row++)
                    A(BlueprintUtils.GetLongitudeSegmentCount(row,size)*5==b.Around,"range "+low+"-"+high+" crosses a band at row "+row);
            }
        }
        A(Latitude.Within(200,10,14)==null&&Latitude.Within(200,27,31)==null,"too narrow for a factory");
        Stock basic;var p=Vanilla(fixture,out basic);int pages=0,places=0;
        foreach(var range in new[]{new[]{0,20},new[]{10,25},new[]{20,40},new[]{50,60}}){
            var zone=Latitude.Within(200,range[0],range[1]);
            foreach(var v in new[]{new[]{1301,120},new[]{1303,90},new[]{1204,60},new[]{6003,30},new[]{1608,6}}){
                var s=basic.Fresh();s.Zone=zone;s.SiteHeight=zone.Rows;
                string name="line "+v[0]+" "+v[1]+" between "+range[0]+" and "+range[1];
                var r=PlanNetwork(p,s,v[0],v[1]);
                A(r!=null&&r.Complete&&r.Pick!=null&&AutoPlan.Safe(r.Pick.Trial)&&r.Pick.Trial.Rate[v[0]]>=v[1]-1e-6,name+" "+(r==null?"nothing":r.Problem));
                CheckZonePages(r.Pick.Layouts.Pages,r.Equipment,name,ref pages,ref places);
            }
        }
        Console.WriteLine("Typed ranges: "+pages+" pages at "+places+" places");
    }
    public static string Latitudes(string fixture,int index){
        if(index==0){Ranges(fixture);return "";}
        System.Threading.Thread.CurrentThread.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
        ZoneTable();LiveSizes();
        Stock basic;var p=Vanilla(fixture,out basic);
        HighPages(basic);
        var zone=Latitude.Zones(200)[index];
        basic.Zone=zone;basic.SiteHeight=zone.Rows;
        int lines=0,shops=0,power=0,places=0;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        // Product, rate and station of a line.
        foreach(var v in new[]{new[]{1101,360,0},new[]{1301,120,0},new[]{1303,90,0},new[]{1204,60,1},new[]{1401,60,2},new[]{1503,3,1},new[]{6003,30,0},new[]{6005,10,1},new[]{1803,6,2},new[]{1608,6,0},new[]{1804,6,0}}){
            var s=basic.Fresh();s.Dock=v[2];
            var r=PlanNetwork(p,s,v[0],v[1]);string name="line "+v[0]+" "+v[1]+" station "+v[2];
            A(r!=null&&r.Complete&&r.Pick!=null,name+" "+(r==null?"nothing":r.Problem));
            A(AutoPlan.Safe(r.Pick.Trial)&&r.Pick.Trial.Rate[v[0]]>=v[1]-1e-6,name+" misses its goal");
            CheckZonePages(r.Pick.Layouts.Pages,r.Equipment,name,ref lines,ref places);
            // Modules that only fit the outermost zone in one row, the way
            // they were planned, or on their head in one of its bands. They
            // still go on common sheets: 9 modules on one, 24 on four.
            if(v[0]==1608||v[0]==1804)A(r.Pick.Layouts.Pages.Count<=(v[0]==1608?1:4),name+" needs "+r.Pick.Layouts.Pages.Count+" sheets");
        }
        long after=timer.ElapsedMilliseconds;
        var few=new[]{2001,2011,2101,2201};var many=new[]{2001,2011,2101,2201,2203,2303,2302,2020,2301,2307,2204,2106};
        foreach(var set in new[]{few,many})foreach(int mode in new[]{0,1,3,4,5}){
            if(set==many&&mode==1)continue;
            var plan=ZoneShop(p,basic,mode,set);
            string name="shop of "+set.Length+" mode "+mode;
            A(!plan.Service.HasFatalStop&&plan.Service.First.Count==set.Length,name+" leaves shelves empty");
            CheckZonePages(plan.Layout.Layouts.Pages,plan.Stock,name,ref shops,ref places);
            A(Layout.AccessibleEnds(plan.Layout.Layouts.Pages[0])||Layout.ShopEnds(plan.Layout.Layouts.Pages[0]),name+" has a hidden inlet");
        }
        long later=timer.ElapsedMilliseconds;
        var rich=basic.Fresh();rich.Grid=1;rich.BeltTier=0;rich.ArmTier=4;rich.InGame=true;rich.Limit=-1;
        foreach(int dock in new[]{0,1})foreach(var plant in new[]{new PowerPlant(0,1006,120,null),new PowerPlant(1,1802,600,null),new PowerPlant(2,1803,2880,null),
            new PowerPlant(3,1209,300,new PowerPlant.Sun())}){
            rich.Dock=dock;plant.Build(rich);
            CheckZonePages(plant.Sheets.Select(t=>t.Data).ToList(),rich,"plant "+plant.Plant.Building+" station "+dock,ref power,ref places);
        }
        if(index==1){
            LateCentres(fixture,zone,6004,1000,true);
            LateCentres(fixture,zone,6003,120,false);
            // Rows of colliders only fit near the middle of this zone. They
            // still go on one sheet, side by side.
            LateCentres(fixture,zone,1127,90,true,1);
        }
        return "Latitude PASS "+zone.Name+": "+lines+" line pages, "+shops+" shops, "+power+" power pages on "+places+" places, "+
            after/1000+" + "+(later-after)/1000+" + "+(timer.ElapsedMilliseconds-later)/1000+" s";
    }
}
