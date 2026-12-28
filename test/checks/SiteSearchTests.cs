using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    // The offline half of direct building. Every option is replayed through the
    // game's own blueprint grid code, which needs no running game.
    public static class SiteSearchTests {
        static int checks;
        static void A(bool ok,string what){checks++;if(!ok)throw new Exception(what);}
        static BlueprintData Plan(int w,int h){
            var bp=new BlueprintData();
            bp.ResetAsEmpty();
            bp.areas=new[]{new BlueprintArea{index=0,parentIndex=-1,tropicAnchor=0,areaSegments=200,width=w,height=h}};
            bp.dragBoxSize_x=w;bp.dragBoxSize_y=h;bp.cursorOffset_x=w/2;bp.cursorOffset_y=h/2;
            return bp;
        }
        static Vector3 At(double latitude,double longitude){
            return BlueprintUtils.GetDir((float)(longitude*Math.PI/180),(float)(latitude*Math.PI/180));
        }
        static bool Sideways(SiteOption v){return v.Yaw==90||v.Yaw==270;}
        // The game's own box for one option, as centre and size in cells.
        internal static BPGratBox Replay(SiteOption v,int w,int h,string name){
            var bp=Plan(w,h);
            var dots=new Vector3[4];
            dots[0]=BlueprintUtils.RecalculateCursorPos(v.Pos,v.Yaw,bp,0,200);
            var box=new BPGratBox[4];var state=new IntVector4[4];
            A(BlueprintUtils.GenerateAreaGratBoxByBPData(bp,box,state,dots,1,v.Yaw,200)==1,name+" areas");
            A(state[0].x==0&&state[0].y==0&&state[0].z==0&&state[0].w==0,name+" crosses a band or a pole");
            double x0=box[0].x,x1=box[0].z,line=2*Math.PI/1000;
            if(x1<x0)x1+=2*Math.PI;
            var centre=BlueprintUtils.GetDir((float)((x0+x1)/2),(box[0].y+box[0].w)/2)*200.2f;
            A((centre-v.Center).magnitude<.2f,name+" lands elsewhere");
            int tall=(int)Math.Round((box[0].w-box[0].y)/line)+1;
            A(tall==(Sideways(v)?w:h),name+" has the wrong height");
            return box[0];
        }
        // Where the game's preview puts a building of the plan. Turned plans
        // start from another corner and swap their directions.
        static Vector3 Stand(SiteOption v,BPGratBox box,BlueprintBuilding b){
            int quarter=Mathf.FloorToInt(v.Yaw/89.9f);
            bool west=quarter==1||quarter==2,down=quarter==2||quarter==3;
            float lat=down?box.w:box.y,lng=west?box.z:box.x;
            float cell=BlueprintUtils.GetLongitudeRadPerGrid(lat,200),line=BlueprintUtils.GetLatitudeRadPerGrid(200);
            var step=BlueprintUtils.TransitionWidthAndHeight(v.Yaw,b.localOffset_x,b.localOffset_y);
            return BlueprintUtils.GetDir(lng+step.x*cell*(west?-1:1),lat+step.y*line*(down?-1:1));
        }
        static BlueprintData Page(int w,int h,int item,params int[] spots){
            var bp=Plan(w,h);
            bp.buildings=Enumerable.Range(0,spots.Length/2).Select(i=>new BlueprintBuilding{index=i,itemId=(short)item,
                localOffset_x=spots[2*i],localOffset_y=spots[2*i+1]}).ToArray();
            return bp;
        }
        // Chemical plants are 8.3 m wide. Two of them seven cells apart need
        // wide cells, so the search has to look for the right latitude.
        static int Pages(){
            int n=0;
            var plan=new Footprint(20,30,4.2f,4.2f,2.2f,2.2f);
            var page=Page(20,30,2309,4,0,11,0,4,20,4,16);
            foreach(double latitude in new double[]{0,14,24,-24,27,-27,38,52,-52}){
                var search=new SiteSearch(200,200,At(latitude,33)*200,170);
                var list=search.Find(plan,1,true,40,page);
                A(list.Count>0,"room for the page at "+latitude);
                // The cells around 27 degrees are too narrow for the two
                // plants, but not once the page lies on its side.
                A(Math.Abs(latitude)!=27||Sideways(list[0])&&list[0].Distance<9,"turning the page saves the walk");
                foreach(var v in list){
                    var box=Replay(v,20,30,"page at "+latitude);n++;
                    Vector3 a=Stand(v,box,page.buildings[0]),b=Stand(v,box,page.buildings[1]);
                    double apart=(a-b).magnitude*200.2;
                    // Turned sideways they stand one behind the other, and
                    // the other two, 4.4 m deep, come side by side.
                    A(apart>(Sideways(v)?8.8:8.33),"plants meet at "+latitude+" turned "+v.Yaw+": "+apart);
                    apart=(Stand(v,box,page.buildings[2])-Stand(v,box,page.buildings[3])).magnitude*200.2;
                    A(apart>4.42,"deep plants meet at "+latitude+" turned "+v.Yaw+": "+apart);
                    A(v.Yaw!=180||Math.Abs(a.y)<Math.Abs(v.Center.normalized.y),"on its head for no reason at "+latitude);
                }
                A(search.Find(plan,1,true,40).Count>0,"plain search still works");
            }
            // South of the equator the crowded line of this page looks to the
            // pole. On its head the page can stay closer to the player.
            var south=new SiteSearch(200,200,At(-25,33)*200,170).Find(plan,1,true,40,page);
            A(south.Any(v=>v.Yaw==180)&&south.All(v=>v.Yaw!=0||v.Center.normalized.y>-.24f),"the page is turned over in the south");
            // Taller than every band within reach, whichever way it is turned.
            A(new SiteSearch(200,200,At(70,33)*200,170).Find(new Footprint(60,60,4,4,2,2),1,true,40,Page(60,60,2309,4,0,14,0)).Count==0,"no band for a big page near the pole");
            return n;
        }
        // Distance from a point to the plan's rectangle, in metres.
        internal static double Gap(SiteOption v,int w,int h,Vector3 body){
            double line=2*Math.PI/1000;
            int row=(int)Math.Round(Math.Asin(v.Pos.normalized.y)/line);
            double cell=2*Math.PI/(5*BlueprintUtils.GetLongitudeSegmentCount(row,200));
            double lat=Math.Asin(v.Center.normalized.y),lng=BlueprintUtils.GetLongitudeRad(v.Center.normalized);
            var n=body.normalized;
            double dy=Math.Abs(Math.Asin(n.y)-lat),dx=Math.Abs(BlueprintUtils.GetLongitudeRad(n)-lng);
            if(dx>Math.PI)dx=2*Math.PI-dx;
            double x=(dx-((Sideways(v)?h:w)-1)*.5*cell)*Math.Cos(Math.Asin(n.y))*200.2,y=(dy-((Sideways(v)?w:h)-1)*.5*line)*200.2;
            return Math.Sqrt(Math.Max(0,x)*Math.Max(0,x)+Math.Max(0,y)*Math.Max(0,y));
        }
        public static string Run(){
            checks=0;
            var random=new System.Random(41021);
            int options=0,turned=0;
            for(int t=0;t<160;t++){
                var player=At(random.NextDouble()*146-73,random.NextDouble()*360-180)*200;
                int w=6+random.Next(60),h=6+random.Next(40);
                var search=new SiteSearch(200,200,player,170);
                var bodies=new List<Vector3>();
                for(int k=0;k<40;k++){
                    var p=(player+new Vector3((float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f)*180).normalized*200;
                    bodies.Add(p);search.Block(p,1.5f,0);
                }
                var plan=new Footprint(w,h,1.4f,1.4f,1.4f,1.4f);
                var list=search.Find(plan,1,true,16);
                for(int i=0;i<list.Count;i++){
                    var v=list[i];options++;if(v.Yaw!=0)turned++;
                    Replay(v,w,h,w+"x"+h+" option "+i);
                    // Two bodies of 1.5 and 1.4 m must not meet.
                    A(bodies.All(p=>Gap(v,w,h,p)>2.4),"a body stands in the plan");
                    A(v.Distance<=SiteSearch.Reach+.01f,"site out of reach");
                }
            }
            A(options>1200&&turned>300,"too few options to mean anything: "+options+"/"+turned);

            // Nothing in the way: build where the player stands.
            var near=new SiteSearch(200,200,At(12,40)*200,170).Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),2,true,8);
            A(near.Count==8&&near[0].Distance<1.5&&near[0].Yaw==0,"an empty plain needs no walk");
            A(near.Skip(1).All(v=>v.Distance>=near[0].Distance-4),"nearest first");

            // A chosen range is kept, on the far side of the planet if need be.
            foreach(var range in new[]{new[]{10,25},new[]{30,45},new[]{0,90}}){
                var wide=new SiteSearch(200,200,At(3,0)*200,640){Low=range[0],High=range[1],Everywhere=true};
                var spots=wide.Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),1,true,8);
                A(spots.Count==8&&spots.All(v=>{double at=Math.Abs(Math.Asin(v.Center.normalized.y)*180/Math.PI);return at>=range[0]&&at<=range[1];}),"places between "+range[0]+" and "+range[1]);
            }
            A(new SiteSearch(200,200,At(3,0)*200,170){Low=60,High=70}.Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),1,true,8).Count==0,"nothing outside the range");

            // A long row of machines leaves room on one side only.
            var fenced=new SiteSearch(200,200,At(0,0)*200,170);
            for(int k=-40;k<=40;k++)fenced.Block(At(3.2,k*.75)*200,1.5f,0);
            var beside=fenced.Find(new Footprint(40,16,1.4f,1.4f,1.4f,1.4f),1,true,4);
            A(beside.Count==4,"room below the row");
            Replay(beside[0],40,16,"fenced");

            // Tall plans fit the wide band only, and turn where that helps.
            var high=new SiteSearch(200,200,At(55,10)*200,170);
            A(high.Find(new Footprint(30,40,1,1,1,1),1,true,4).All(v=>v.Yaw!=0||v.Center.normalized.y<.72f),"band height");
            var strip=high.Find(new Footprint(12,24,1,1,1,1),1,true,4);
            A(strip.Count>0,"strip fits a narrow band");
            foreach(var v in strip)Replay(v,12,24,"strip");

            // Water: dry sites win, otherwise the least wet one is offered.
            var shore=new SiteSearch(200,200,At(10,10)*200,170);
            shore.Ground(p=>p.y<At(11,0).y);
            var land=shore.Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),1,true,4);
            A(land.Count>0&&land.All(v=>v.Wet==0),"dry land first");
            var island=new SiteSearch(200,200,At(10,10)*200,170);
            island.Ground(p=>Vector3.Angle(p,At(10,10))>2.2f);
            A(island.Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),1,true,4).Count==0,"no dry site on a small island");
            var filled=island.Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),1,false,4);
            A(filled.Count>0&&filled[0].Wet>0&&filled[0].Wet<26*14,"least filling");

            // Crossing the 180 degree seam is no obstacle.
            var seam=new SiteSearch(200,200,At(5,179.7)*200,170);
            seam.Block(At(5,-179)*200,1.5f,0);
            var over=seam.Find(new Footprint(26,14,1.4f,1.4f,1.4f,1.4f),1,true,8);
            A(over.Count>0&&over[0].Distance<30,"seam");
            foreach(var v in over){Replay(v,26,14,"seam");A(Gap(v,26,14,At(5,-179)*200)>2.4,"body behind the seam");}

            // Other planet sizes (mods): one band per plan, by the planet's own segments.
            foreach(int size in new[]{80,100,160,400})for(int t=0;t<20;t++){
                var player=At(random.NextDouble()*130-65,random.NextDouble()*360-180)*size;
                int w=6+random.Next(24),h=6+random.Next(14);
                foreach(var v in new SiteSearch(size,size,player,170).Find(new Footprint(w,h,1,1,1,1),1,true,6)){
                    double line=2*Math.PI/(size*5);
                    int row=(int)Math.Round(Math.Asin(v.Pos.normalized.y)/line),tall=Sideways(v)?w:h;
                    A(Enumerable.Range(row,tall).Select(r=>BlueprintUtils.GetLongitudeSegmentCount(r,size)).Distinct().Count()==1,"band on size "+size);
                    options++;
                }
            }
            int pages=Pages();

            // A whole factory in one sheet goes most of the way round. The player
            // may stand anywhere on it, and what stands behind it stays clear.
            foreach(var at in new[]{At(0,0),At(9,120),At(-14,-175)}){
                const int wide=736,tall=134;
                double lng=BlueprintUtils.GetLongitudeRad(at.normalized)*180/Math.PI;
                var planet=new SiteSearch(200,200,at*200,SiteSearch.RangeFor(wide,200));
                var town=new List<Vector3>();
                for(int k=0;k<60;k++)town.Add(At(random.NextDouble()*40-20,lng+180+random.NextDouble()*50-25)*200);
                foreach(var p in town)planet.Block(p,1.5f,0);
                var giant=planet.Find(new Footprint(wide,tall,1.4f,1.4f,1.4f,1.4f),1,true,3);
                A(giant.Count==3,"a giant sheet beside a town: "+giant.Count);
                foreach(var v in giant){
                    Replay(v,wide,tall,"giant");
                    A(town.All(p=>Gap(v,wide,tall,p)>2.4),"the town is under the giant sheet");
                }
            }

            // A big array on a crowded planet still answers at once.
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var busy=new SiteSearch(200,200,At(20,0)*200,190);
            for(int k=0;k<20000;k++)busy.Block(At(20+random.NextDouble()*60-30,random.NextDouble()*60-30)*200,.6f,0);
            busy.Ground(p=>p.x>.9f);
            busy.Find(new Footprint(100,60,2,2,2,2),1,false,24);
            A(timer.ElapsedMilliseconds<1500,"search took "+timer.ElapsedMilliseconds+" ms");
            var round=System.Diagnostics.Stopwatch.StartNew();
            var full=new SiteSearch(200,200,At(3,0)*200,SiteSearch.RangeFor(736,200));
            full.Ground(p=>p.x>.999f);full.Find(new Footprint(736,134,2,2,2,2),1,false,3);
            A(round.ElapsedMilliseconds<1500,"search round the planet took "+round.ElapsedMilliseconds+" ms");
            return "PASS "+checks+" assertions, "+options+" sites, "+pages+" with a page, busy search "+timer.ElapsedMilliseconds+" ms, round the planet "+round.ElapsedMilliseconds+" ms";
        }
    }
}
