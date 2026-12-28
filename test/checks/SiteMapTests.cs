using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;

namespace FactoryCompass {
    // Choosing a place on the globe: the picture, the ground that is read for
    // it, and the places on offer. Runs without the game.
    public static class SiteMapTests {
        static int checks;
        static void A(bool ok,string what){checks++;if(!ok)throw new Exception(what);}
        static Vector3 At(double latitude,double longitude){
            return BlueprintUtils.GetDir((float)(longitude*Math.PI/180),(float)(latitude*Math.PI/180));
        }
        static T Empty<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
        static BlueprintData Plan(int w,int h,params int[] spots){
            var bp=new BlueprintData();
            bp.ResetAsEmpty();
            bp.areas=new[]{new BlueprintArea{index=0,parentIndex=-1,tropicAnchor=0,areaSegments=200,width=w,height=h}};
            bp.dragBoxSize_x=w;bp.dragBoxSize_y=h;bp.cursorOffset_x=w/2;bp.cursorOffset_y=h/2;
            bp.buildings=Enumerable.Range(0,spots.Length/2).Select(i=>new BlueprintBuilding{index=i,itemId=2201,
                localOffset_x=spots[2*i],localOffset_y=spots[2*i+1]}).ToArray();
            return bp;
        }
        static Footprint Size(int w,int h){return new Footprint(w,h,1.4f,1.4f,1.4f,1.4f);}

        // What is drawn at a point is what a click on that point finds.
        // The words for a direction against the degrees the game shows.
        static void Directions(){
            var names=new[]{"北","东北","东","东南","南","西南","西","西北"};
            foreach(float lat in new[]{-1f,-.4f,0f,.4f,1f})foreach(float lng in new[]{-2.9f,-1f,0f,1f,2.9f})for(int i=0;i<8;i++){
                double a=i*Math.PI/4;
                var from=BlueprintUtils.GetDir(lng,lat)*200;var to=BlueprintUtils.GetDir(lng+(float)(Math.Sin(a)*.02/Math.Cos(lat)),lat+(float)(Math.Cos(a)*.02))*200;
                A(GlobeFrame.Compass(from,to)==names[i],"the way "+names[i]+" is called "+GlobeFrame.Compass(from,to));
            }
        }
        static void Globe(){
            var random=new System.Random(7);
            int seen=0,behind=0;
            for(int i=0;i<4000;i++){
                float zoom=i%2==0?1:1+(float)random.NextDouble()*7;
                var frame=GlobeFrame.Look((float)(random.NextDouble()*6.2-3.1),(float)(random.NextDouble()*3-1.5),zoom,150,new Vector2(20,-160));
                var way=At(random.NextDouble()*178-89,random.NextDouble()*360-180);
                Vector2 p;Vector3 back;
                if(!frame.Project(way,out p)){behind++;continue;}
                seen++;
                A(frame.Unproject(p,out back),"a visible point can be clicked");
                // Near the rim one step in the picture is a long way on the ground.
                float slope=Vector3.Dot(frame.Axis,way);
                if(slope>.05f)A(Vector3.Angle(back,way)<.1f,"the click lands elsewhere by "+Vector3.Angle(back,way)+" degrees");
            }
            A(seen>300&&behind>300,"both sides of the globe");
            var flat=GlobeFrame.Look(0,0,1,150,Vector2.zero);
            Vector3 none;
            A(!flat.Unproject(new Vector2(151,0),out none)&&!flat.Unproject(new Vector2(110,110),out none),"beside the globe there is nothing to click");
            A(flat.Unproject(Vector2.zero,out none)&&Vector3.Angle(none,At(0,0))<.01f,"the middle of the picture");
        }

        // Places on offer: apart from each other, nearest first, dry first.
        static void Offers(){
            var map=new SiteSearch(200,200,At(12,40)*200,640){Everywhere=true};
            var tiles=new SiteTiles();
            var plan=Plan(26,14,2,2,20,10);
            var picks=SiteChoices.Offer(map,Size(26,14),plan,new SheetNode[0],new List<PowerSpot>(),null,5,tiles);
            A(picks.Count==5&&picks[0].Option.Distance<4,"five places, the first where the player stands");
            for(int i=0;i<picks.Count;i++)for(int j=0;j<i;j++)
                A((picks[i].Option.Center-picks[j].Option.Center).magnitude>80,"two places are nearly the same");
            A(picks.Zip(picks.Skip(1),(a,b)=>a.Option.Distance<=b.Option.Distance+LatitudeFit.TurnCost).All(x=>x),"nearest first");
            A(picks.All(p=>float.IsNaN(p.Gap)),"no pole in the plan, nothing to say about the grid");
            int free=0,wet=0;
            tiles.Each((way,dry)=>{free++;if(!dry)wet++;});
            A(free>1500&&wet==0,"an empty planet is free nearly everywhere: "+free);

            // The chosen latitudes hold for the list, the picture shows all.
            tiles=new SiteTiles();
            picks=SiteChoices.Offer(map,Size(26,14),plan,new SheetNode[0],new List<PowerSpot>(),new double[]{30,45},4,tiles);
            A(picks.Count==4&&picks.All(p=>{double at=Math.Abs(Math.Asin(p.Option.Center.normalized.y))*180/Math.PI;return at>=30&&at<=45;}),"places in the chosen latitudes");
            int more=0;tiles.Each((way,dry)=>more++);
            A(more==free,"the free ground does not depend on the range: "+more+" / "+free);

            // One dry island in an ocean, too small for a second sheet.
            var sea=new SiteSearch(200,200,At(10,10)*200,640){Everywhere=true};
            sea.Ground(p=>Vector3.Angle(p,At(10,30))>8);
            tiles=new SiteTiles();
            picks=SiteChoices.Offer(sea,Size(26,14),plan,new SheetNode[0],new List<PowerSpot>(),null,4,tiles);
            A(picks.Count==4&&picks[0].Option.Wet==0&&picks.Skip(1).All(p=>p.Option.Wet>0),"dry land first, then places that need foundations");
            bool shore=false,ocean=false;
            tiles.Each((way,dry)=>{if(dry)shore|=Vector3.Angle(way,At(10,30))<8;else ocean|=Vector3.Angle(way,At(-20,-100))<8;if(dry)A(Vector3.Angle(way,At(10,30))<12,"dry far out at sea");});
            A(shore&&ocean,"land and water look different");

            // A click: the nearest place that fits, never on what stands there.
            var town=new SiteSearch(200,200,At(0,0)*200,640){Everywhere=true};
            for(int x=-6;x<=6;x++)for(int y=-6;y<=6;y++)town.Block(At(20+y*.8,60+x*.8)*200,2f,0);
            var hit=SiteChoices.Near(town,Size(26,14),plan,new SheetNode[0],new List<PowerSpot>(),At(20,60));
            A(hit!=null&&(hit.Option.Center-At(20,60)*200).magnitude<50&&(hit.Option.Center-At(20,60)*200).magnitude>12,"beside the town that was clicked");
            hit=SiteChoices.Near(town,Size(26,14),plan,new SheetNode[0],new List<PowerSpot>(),At(-50,-120));
            A(hit!=null&&(hit.Option.Center-At(-50,-120)*200).magnitude<30,"far from the player, close to the click");
            for(int y=-90;y<=90;y+=1)for(int x=-180;x<180;x+=1)town.Block(At(y,x)*200,2f,0);
            A(SiteChoices.Near(town,Size(26,14),plan,new SheetNode[0],new List<PowerSpot>(),At(0,0))==null,"a full planet has no place");
        }

        // The poles of the plan, where the game's preview puts them.
        static void Poles(){
            var plan=Plan(30,20,3,4,26,15);
            foreach(double latitude in new double[]{0,18,-18,41,-41}){
                var map=new SiteSearch(200,200,At(latitude,77)*200,170);
                foreach(var v in map.Find(Size(30,20),1,true,12)){
                    var dots=new Vector3[4];
                    dots[0]=BlueprintUtils.RecalculateCursorPos(v.Pos,v.Yaw,plan,0,200);
                    var box=new BPGratBox[4];var state=new IntVector4[4];
                    BlueprintUtils.GenerateAreaGratBoxByBPData(plan,box,state,dots,1,v.Yaw,200);
                    int quarter=Mathf.FloorToInt(v.Yaw/89.9f);
                    bool west=quarter==1||quarter==2,down=quarter==2||quarter==3;
                    float lat=down?box[0].w:box[0].y,lng=west?box[0].z:box[0].x;
                    float cell=BlueprintUtils.GetLongitudeRadPerGrid(lat,200),line=BlueprintUtils.GetLatitudeRadPerGrid(200);
                    foreach(var b in plan.buildings){
                        var step=BlueprintUtils.TransitionWidthAndHeight(v.Yaw,b.localOffset_x,b.localOffset_y);
                        var game=BlueprintUtils.GetDir(lng+step.x*cell*(west?-1:1),lat+step.y*line*(down?-1:1));
                        A(Vector3.Angle(game,map.Part(v,b.localOffset_x,b.localOffset_y))*Mathf.Deg2Rad*200<.3f,"a pole stands elsewhere, turned "+v.Yaw+" at "+latitude);
                    }
                }
            }
        }

        // PowerSystem.OnNodeAdded and the spacing in CheckBuildConditions.
        static void Grid(){
            var plan=Plan(26,14,13,7);
            var nodes=new[]{new SheetNode{X=13,Y=7,Reach=20,Kind=0}};
            var world=new List<PowerSpot>{new PowerSpot{At=At(12,40+20)*200,Reach=30}};
            var map=new SiteSearch(200,200,At(12,40)*200,640){Everywhere=true};
            var near=SiteChoices.Near(map,Size(26,14),plan,nodes,world,At(12,40));
            double arc=2*200.2*Math.Sin(Vector3.Angle(map.Part(near.Option,13,7),At(12,60))*Math.PI/360);
            A(Math.Abs(near.Gap-(arc-30))<.6,"metres to the grid: "+near.Gap+" / "+(arc-30));
            near=SiteChoices.Near(map,Size(26,14),plan,nodes,world,At(12,53));
            A(near.Gap==0,"linked to the grid");
            // The pole of the sheet must not come within 3.5 m of another pole.
            world.Clear();
            for(int y=-3;y<=3;y++)for(int x=-3;x<=3;x++)world.Add(new PowerSpot{At=At(12+y*1.2,40+x*1.2)*200,Reach=20});
            near=SiteChoices.Near(map,Size(26,14),plan,nodes,world,At(12,40));
            A(world.All(n=>(n.At.normalized-map.Part(near.Option,13,7)).magnitude*200>3.5f),"poles too close");
            // Wind turbines keep 10.5 m, but only from each other.
            nodes[0].Kind=1;world.Clear();world.Add(new PowerSpot{At=At(12,40)*200,Reach=20,Kind=1});
            near=SiteChoices.Near(map,Size(26,14),plan,nodes,world,At(12,40));
            A((world[0].At.normalized-map.Part(near.Option,13,7)).magnitude*200>10.5f,"turbines too close");
            world[0]=new PowerSpot{At=world[0].At,Reach=20};
            near=SiteChoices.Near(map,Size(26,14),plan,nodes,world,At(12,40));
            float apart=(world[0].At.normalized-map.Part(near.Option,13,7)).magnitude*200;
            A(apart>3.5f&&apart<10.5f,"a pole beside a turbine: "+apart);
        }

        // A planet has no edge. The map starts on the far side of the player,
        // and a sheet may lie across that line like anywhere else.
        static void Ring(){
            var plan=Plan(26,14,2,2,20,10);
            foreach(double latitude in new double[]{0,-20,35}){
                var map=new SiteSearch(200,200,At(latitude,10)*200,640){Everywhere=true};
                var empty=new SheetNode[0];var world=new List<PowerSpot>();
                var seam=At(latitude,-170);
                var pick=SiteChoices.Near(map,Size(26,14),plan,empty,world,seam);
                A((pick.Option.Center-seam*200).magnitude<5,"no place across the seam at "+latitude+": "+(pick.Option.Center-seam*200).magnitude);
                SiteSearchTests.Replay(pick.Option,26,14,"across the seam");
                // Something just behind the line is in the way on both sides.
                var bodies=new[]{At(latitude,-169.6)*200,At(latitude,-170.4)*200,At(latitude+3,-170)*200};
                foreach(var b in bodies)map.Block(b,1.5f,0);
                foreach(double lng in new double[]{-168,-170,-172}){
                    pick=SiteChoices.Near(map,Size(26,14),plan,empty,world,At(latitude,lng));
                    SiteSearchTests.Replay(pick.Option,26,14,"beside the seam");
                    A(bodies.All(b=>SiteSearchTests.Gap(pick.Option,26,14,b)>2.4),"a body behind the seam stands in the plan");
                }
                // A sea on both sides of the line, too wide to step aside.
                map=new SiteSearch(200,200,At(latitude,10)*200,640){Everywhere=true};
                map.Ground(p=>Vector3.Angle(p,seam)<25);
                pick=SiteChoices.Near(map,Size(26,14),plan,empty,world,seam);
                A((pick.Option.Center-seam*200).magnitude<5&&pick.Option.Wet>=26*14,"water across the seam: "+pick.Option.Wet);
            }
            // Nearly all the way round, 1000 cells at the equator. One body
            // leaves room, two on opposite sides do not.
            var belt=new SiteSearch(200,200,At(0,0)*200,640){Everywhere=true};
            for(int y=-28;y<=28;y+=1)belt.Block(At(y,90)*200,1.5f,0);
            var round=belt.Find(Size(960,20),1,true,3);
            A(round.Count>0&&round.All(v=>SiteSearchTests.Gap(v,960,20,At(0,90)*200)>2.4),"room for a sheet round the planet");
            for(int y=-28;y<=28;y+=1)belt.Block(At(y,-90)*200,1.5f,0);
            A(belt.Find(Size(960,20),1,true,3).Count==0,"no room between two walls");
        }

        // Every place on offer goes through the game's own grid code.
        static void Replays(){
            var random=new System.Random(5);
            var plan=Plan(40,24,3,3,30,20);
            for(int t=0;t<6;t++){
                var map=new SiteSearch(200,200,At(random.NextDouble()*120-60,random.NextDouble()*360-180)*200,640){Everywhere=true};
                var town=Enumerable.Range(0,1500).Select(i=>At(random.NextDouble()*140-70,random.NextDouble()*360-180)*200).ToArray();
                foreach(var b in town)map.Block(b,1.5f,0);
                var all=SiteChoices.Offer(map,Size(40,24),plan,new SheetNode[0],new List<PowerSpot>(),null,5,new SiteTiles());
                for(int k=0;k<4;k++)all.Add(SiteChoices.Near(map,Size(40,24),plan,new SheetNode[0],new List<PowerSpot>(),At(random.NextDouble()*120-60,random.NextDouble()*360-180)));
                foreach(var p in all.Where(p=>p!=null)){
                    SiteSearchTests.Replay(p.Option,40,24,"on offer");
                    A(town.All(b=>SiteSearchTests.Gap(p.Option,40,24,b)>2.4),"a building stands in a place on offer");
                }
            }
        }

        static void Clicks(){
            var c=new SiteClicks();Vector3? again;
            A(!c.Waiting&&c.Ask(At(1,1))&&c.Waiting,"the first click is asked at once");
            A(c.Answer(out again)&&!again.HasValue&&!c.Waiting,"and answered");
            // The player picks from the list while the worker is still busy.
            c.Ask(At(1,1));c.Forget();
            A(!c.Waiting&&c.Busy,"the list wins over the click, but the map is still in use");
            A(!c.Answer(out again)&&!again.HasValue&&!c.Busy,"the old answer is dropped");
            // Three quick clicks: the last one counts, one question at a time.
            c.Ask(At(1,1));A(!c.Ask(At(2,2))&&!c.Ask(At(3,3))&&c.Waiting,"one question at a time");
            A(!c.Answer(out again)&&again.HasValue&&Vector3.Angle(again.Value,At(3,3))<.01f,"the last click is asked next");
            A(c.Ask(again.Value)&&c.Answer(out again),"and answered");
            c.Ask(At(1,1));c.Forget();c.Ask(At(4,4));
            A(c.Waiting&&!c.Answer(out again)&&again.HasValue,"a click after the list counts again");
            c.Ask(again.Value);A(c.Answer(out again),"its answer is used");

            bool more=false;
            A(SheetsLeft.Of(4,new[]{1,2},ref more).SequenceEqual(new[]{0,3}),"what does not stand yet");
            A(SheetsLeft.Of(2,new[]{0,1},ref more).Length==0,"a plan that stands");
            more=true;
            A(SheetsLeft.Of(2,new[]{0,1},ref more).SequenceEqual(new[]{0,1})&&more,"built once more");
            A(SheetsLeft.Of(2,new[]{0},ref more).SequenceEqual(new[]{1})&&!more,"on another planet only the rest");
        }

        // Reading in small steps gives the same ground as reading at once, and
        // the terrain can be asked on another thread.
        static string Ground(){
            var random=new System.Random(11);
            var f=Empty<PlanetFactory>();
            const int count=30000;
            f.entityPool=new EntityData[count];f.entityCursor=count;
            for(int i=1;i<count;i++){
                if(i%7==0)continue;
                f.entityPool[i].id=i;f.entityPool[i].pos=At(random.NextDouble()*120-60,random.NextDouble()*360-180)*200;
                f.entityPool[i].rot=new Quaternion(0,0,0,1);
            }
            f.prebuildPool=new PrebuildData[4];f.prebuildCursor=3;
            f.prebuildPool[1].id=1;f.prebuildPool[1].pos=At(5,5)*200;f.prebuildPool[1].rot=new Quaternion(0,0,0,1);
            f.veinPool=new VeinData[4];f.veinCursor=3;
            f.veinPool[2].id=2;f.veinPool[2].pos=At(-5,-5)*200;f.veinPool[2].type=EVeinType.Oil;
            var here=At(0,0)*200;
            var all=new SiteGround(200,200,here,0,true);
            int steps=0;
            foreach(var s in all.Read(f,model=>new Vector2(1.5f,1.5f),model=>null))steps++;
            A(steps>count/200,"the reading can pause: "+steps);
            A(all.Bodies.Count==Enumerable.Range(1,count-1).Count(i=>i%7!=0)+2,"every building, site and vein");
            var near=new SiteGround(200,200,here,100,false);
            foreach(var s in near.Read(f,model=>new Vector2(1.5f,1.5f),model=>null)){}
            A(near.Bodies.Count<all.Bodies.Count/10&&near.Bodies.Count>10,"only what is close");

            // A hill of raised cells, some of them levelled by the player.
            var raw=new PlanetRawData(80);
            raw.InitModData(null);
            // CalcVerts needs the engine. One vertex under each asked place
            // is enough to compare the two answers.
            var used=new HashSet<int>();
            var ways=Enumerable.Range(0,3000).Select(i=>At(random.NextDouble()*178-89,random.NextDouble()*360-180))
                .Where(w=>used.Add(raw.PositionHash(w))).ToArray();
            for(int i=0;i<ways.Length;i++){
                raw.vertices[1000+8*i]=ways[i];raw.indexMap[raw.PositionHash(ways[i])]=1000+8*i;
            }
            for(int i=0;i<raw.heightData.Length;i++)raw.heightData[i]=(ushort)(raw.vertices[i].x>.3f?19000:20100+i%50);
            for(int i=0;i<raw.heightData.Length;i+=3)raw.SetModLevel(i,3);
            var other=new SiteGround(200,200,here,0,true);
            other.Terrain(raw,199.7f);
            var copy=other.Heights;
            A(copy.heightData!=raw.heightData&&copy.modData!=raw.modData,"the game may change its terrain meanwhile");
            A(ways.Select(w=>raw.QueryModifiedHeight(w)).Distinct().Count()>15,"heights that differ");
            foreach(var way in ways){
                A(raw.QueryModifiedHeight(way)==copy.QueryModifiedHeight(way),"another height in the copy");
            }

            // The whole planet for a big sheet, on the worker.
            // As many questions about the height as such a map has cells.
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int k=0;k<400000/ways.Length;k++)foreach(var way in ways)copy.QueryModifiedHeight(way);
            var map=all.Map(()=>false);
            map.Ground(way=>way.x>.8f);
            var tiles=new SiteTiles();
            SiteChoices.Offer(map,Size(140,60),Plan(140,60,70,30),new[]{new SheetNode{X=70,Y=30,Reach=20}},all.Nodes,null,5,tiles);
            long spent=timer.ElapsedMilliseconds;
            A(spent<8000,"a big sheet on a full planet took "+spent+" ms");
            // A page that is closed must not keep a processor core busy.
            timer.Reset();timer.Start();
            A(all.Map(()=>true)==null&&timer.ElapsedMilliseconds<200,"a cancelled search stops");
            return spent+" ms for a whole planet";
        }

        public static string Run(){
            checks=0;
            Directions();Globe();Offers();Poles();Grid();Ring();Replays();Clicks();
            string time=Ground();
            return "PASS "+checks+" assertions on the site map, "+time;
        }
    }
}
