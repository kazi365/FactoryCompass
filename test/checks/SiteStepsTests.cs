using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;

namespace FactoryCompass {
    // Stand-ins for the catalogue and the player. Parts, connections, power
    // and stations are the game's own types.
    static class LDB {
        internal sealed class Shelf {
            internal readonly Dictionary<int,PrefabDesc> All=new Dictionary<int,PrefabDesc>();
            public Entry Select(int id){PrefabDesc d;return All.TryGetValue(id,out d)?new Entry{prefabDesc=d}:null;}
        }
        internal sealed class Entry {public PrefabDesc prefabDesc;}
        public static readonly Shelf models=new Shelf();
    }
    static class GameMain {public static GameData data {get{return null;}}}
    sealed class Player {
        internal Vector3 position;
        internal Mecha mecha=(Mecha)FormatterServices.GetUninitializedObject(typeof(Mecha));
        internal StorageComponent package;
        internal void TakeItemFromPlayer(ref int id,ref int n,out int inc,bool fromPackage,object list){
            inc=0;int left=n;
            for(int i=0;i<package.size&&left>0;i++){
                if(package.grids[i].itemId!=id)continue;
                int take=Math.Min(left,package.grids[i].count);package.grids[i].count-=take;left-=take;
            }
            n-=left;
        }
    }
    // The meter has a check of its own. Here its readings are given.
    sealed class Acceptance {
        internal static int Machines=1;
        internal readonly HashSet<int> Own;
        internal int Total;
        internal bool Complete=true;
        internal double Seconds,Starved,Blocked=0;
        internal readonly Dictionary<int,double> Rates=new Dictionary<int,double>(),WaitingFor=new Dictionary<int,double>();
        internal Acceptance(PlanetFactory f,ChainSheets pages,HashSet<int> own){Own=own;Total=Machines;}
        internal void Sample(long now){}
        internal void Repeat(int least,int most){Total=Machines*most;}
    }
    public static class SiteStepsTests {
        static int count;
        static void Check(bool ok,string what){
            count++;
            if(!ok)throw new Exception(what);
        }
        static void Same(string got,string want,string what){Check(got==want,what+": "+got+" instead of "+want);}
        static string Show(List<SiteStep> steps){
            return string.Join(" | ",steps.Select(s=>(s.Done?"+":s.Idle?".":s.Warn?"!":"~")+s.Name+(s.Note==""?"":" "+s.Note)+
                (s.Items.Count==0?"":" ["+string.Join(" ",s.Items.Select(i=>i.Key+(i.Value>0?"x"+i.Value:"")).ToArray())+"]")+
                (s.Act==SiteAct.None?"":" >"+s.Act)).ToArray());
        }
        public static void Run(){
            List();Sharing();Tour();Labels();Reading();
            Console.WriteLine("Site follow-up: "+count+" checks passed.");
        }
        static void List(){
            var s=new SiteState{Parts=40,Sites=40,NeedsCarriers=true,TowersLeft=1,Measures=true};
            s.Missing[2303]=2;s.Missing[2011]=9;s.Missing[2001]=0;
            foreach(var g in new[]{new[]{1001,60},new[]{1002,360},new[]{1001,60}})s.Inlets.Add(new SiteInlet{Item=g[0],Rate=g[1]});
            Same(Show(SiteSteps.Of(s)),"!施工 0 / 40 件 [2011x9 2303x2] | .供电 | .运输机 | !接料 还有 3 处 [1002 1001] >Go | .产量","fresh site");
            s.Away=true;
            Check(SiteSteps.Now(SiteSteps.Of(s)).Kind==SiteStepKind.Build,"too far away comes first");
            // Round 91e7dec in the game: the bar at the top still missed the grid
            // while the window had ticked off the power. Now only the window says it.
            s.Gap=11.2;Same(Show(new List<SiteStep>{SiteSteps.Of(s)[1]}),".供电 离电网还差 12 米","the way to the grid");
            s.Gap=1000;Same(Show(new List<SiteStep>{SiteSteps.Of(s)[1]}),".供电 本星还没有电网","no grid at all");
            Same(Show(SiteSteps.Of(s).Take(1).ToList()),"!施工 走近才会接着建 [2011x9 2303x2] >Go","too far away");

            // Built, but without power, drones and goods.
            s.Away=false;s.Missing.Clear();s.Sites=0;s.TowersLeft=0;s.Plugged=5;s.Dark=2;s.Served=.4;
            s.Carriers.Add(new CarrierNeed{Entity=1,Item=5001,Have=1,Want=9});s.Carriers.Add(new CarrierNeed{Entity=2,Item=5001,Want=4});
            Same(Show(SiteSteps.Of(s)),"+施工 | !供电 2 台没通电 >Go | !运输机 背包里没有 [5001x12] | !接料 还有 3 处 [1002 1001] >Go | .产量","no power");
            Check(SiteSteps.Now(SiteSteps.Of(s)).Kind==SiteStepKind.Power,"power comes first");
            s.Dark=0;s.Bag[5001]=1;
            Same(Show(SiteSteps.Of(s)),"+施工 | !供电 发电只够 40% >Go | !运输机 [5001x12] >Load | !接料 还有 3 处 [1002 1001] >Go | .产量","little power");
            s.Served=1;s.Carriers.Clear();
            foreach(var i in s.Inlets)i.Fed=true;
            Same(Show(SiteSteps.Of(s)),"+施工 | +供电 | +运输机 | +接料 | ~产量 正在测","connected");
            Check(!SiteSteps.Finished(SiteSteps.Of(s)),"still to be measured");

            // Rising, stuck and at last at its rate.
            s.Measured=true;s.Rate=40.4;s.Target=60;
            Same(Show(SiteSteps.Of(s).Skip(4).ToList()),"~产量 40 / 60 每分","rising");
            s.Stalled=true;s.Waiting=1101;
            Same(Show(SiteSteps.Of(s).Skip(4).ToList()),"!产量 40 / 60 每分，缺 [1101] >Look","stuck");
            s.Met=true;s.Stalled=false;s.Rate=59.4;
            Same(Show(SiteSteps.Of(s).Skip(4).ToList()),"+产量 59 / 60 每分","at its rate");
            Check(SiteSteps.Finished(SiteSteps.Of(s))&&SiteSteps.Now(SiteSteps.Of(s))==null,"finished");
            s.Pages=3;
            Same(Show(SiteSteps.Of(s).Take(1).ToList()),"~施工 已放 1 / 3 张","sheets left");
            // Round 4e4b515 in the game: with both sheets down the window no longer said so.
            s.Placed=3;
            Same(Show(SiteSteps.Of(s).Take(1).ToList()),"+施工 已放 3 / 3 张","all sheets down");
            s.Sites=15;
            Same(Show(SiteSteps.Of(s).Take(1).ToList()),"~施工 3 / 3 张，25 / 40 件","several sheets under construction");
            s.Away=true;
            Same(Show(SiteSteps.Of(s).Take(1).ToList()),"!施工 3 / 3 张，走近才会接着建 >Go","several sheets, the last one far away");

            // Rows that the plan has no use for are left out.
            s=new SiteState{Parts=5,Sites=5,NeedsPower=false};
            Same(Show(SiteSteps.Of(s)),"~施工 0 / 5 件","belts alone");
        }
        static void Sharing(){
            Check(SiteSteps.Share(new[]{5,0,9},100).SequenceEqual(new[]{5,0,9}),"enough for all");
            Check(SiteSteps.Share(new[]{5,3,9},0).Sum()==0,"nothing to share");
            Check(SiteSteps.Share(new[]{5,3,9},2).SequenceEqual(new[]{1,0,1}),"fewer than towers");
            var random=new System.Random(7);
            for(int run=0;run<400;run++){
                var lack=Enumerable.Range(0,1+random.Next(30)).Select(i=>random.Next(4)==0?0:random.Next(60)).ToArray();
                int all=lack.Sum(),stock=random.Next(all+20),open=lack.Count(n=>n>0);
                var give=SiteSteps.Share(lack,stock);
                Check(give.Sum()==Math.Min(all,stock),"everything is handed out");
                Check(!give.Where((n,i)=>n<0||n>lack[i]).Any(),"nobody gets too many");
                Check(stock<open||!give.Where((n,i)=>lack[i]>0&&n==0).Any(),"everybody gets one");
            }
        }
        // The locate button. Round 91e7dec in the game: iron, copper, copper,
        // copper. A tower that waits for two goods hid its other goods and
        // every tower behind it.
        static void Tour(){
            Func<List<SiteWatch.Gate>,string> name=g=>g.Count==0?"-":g[0].At.Id+"x"+g.Count;
            for(int busy=0;busy<4;busy++)foreach(int goods in new[]{1,2,5}){
                var w=new SiteWatch(null,null,1,1);
                for(int i=0;i<4;i++){
                    var at=new SiteWatch.Spot{Id=-11-i,Pos=new Vector3(10*(i+1),0,0)};
                    for(int k=0;k<(i==busy?goods:1);k++)w.Gates.Add(new SiteWatch.Gate{At=at,Item=1001+k,Slot=k});
                }
                string round=string.Join(" ",Enumerable.Range(0,4).Select(i=>(-11-i)+"x"+(i==busy?goods:1)).ToArray());
                Same(string.Join(" ",Enumerable.Range(0,8).Select(n=>name(w.NextStop(Vector3.zero))).ToArray()),round+" "+round,goods+" goods at tower "+(busy+1));
            }
            var site=new SiteWatch(null,null,1,1);
            var spots=Enumerable.Range(0,3).Select(i=>new SiteWatch.Spot{Id=-11-i,Pos=new Vector3(10*(i+1),0,0)}).ToList();
            foreach(var at in spots)site.Gates.Add(new SiteWatch.Gate{At=at,Item=1001});
            Same(name(site.NextStop(Vector3.zero)),"-11x1","nearest first");
            // Built between two clicks. It keeps its turn, and what has goods is passed over.
            spots[0].Id=70;site.Gates[1].Fed=true;
            Same(name(site.NextStop(Vector3.zero))+" "+name(site.NextStop(Vector3.zero)),"-13x1 70x1","built and connected on the way");
            Same(name(site.NextStop(new Vector3(30,0,0))),"-13x1","not the same place twice");
            site.Gates[2].Fed=true;
            Same(name(site.NextStop(Vector3.zero))+" "+name(site.NextStop(Vector3.zero)),"70x1 70x1","only one is left");
            site.Gates[0].Fed=true;
            Same(name(site.NextStop(Vector3.zero)),"-","all connected");
        }
        // Labels in the world: each hangs right over its spot in every frame,
        // none covers another one, the small window or the text at the target.
        // Round 91e7dec in the game: they jumped by a row while the camera
        // turned. A single picture of them had been in order all along.
        static void Labels(){
            var screen=new Vector2(1920,980);Vector2 full=new Vector2(150,30),small=new Vector2(46,30);
            var taken=new List<Rect>();Rect box;TagState state=null;
            Func<float,float,TagForm,bool,bool,TagForm> put=(x,y,was,shrank,turns)=>{
                state=new TagState{Form=was,Shrunk=shrank?9.8f:0};
                return TagLayout.Place(taken,state,new Vector2(x,y),full,small,10,screen,1,true,10,turns?9.9f:0,out box);
            };
            Check(put(500,400,TagForm.Hidden,false,false)==TagForm.Full&&taken[0].x==425&&taken[0].yMax==390,"above its spot");
            Check(put(615,400,TagForm.Hidden,false,false)==TagForm.Small&&taken[1].center.x==615&&taken[1].yMax==390,"only the picture beside a nearer one");
            Check(put(520,400,TagForm.Full,false,false)==TagForm.Hidden&&state.Crowded&&state.Shrunk==10,"no room at all");
            Check(put(730,400,TagForm.Hidden,false,false)==TagForm.Full,"room beside them");
            Check(put(885,400,TagForm.Small,false,false)==TagForm.Small&&put(1040,400,TagForm.Full,false,false)==TagForm.Full,"text comes back with room to spare only");
            Check(put(1300,400,TagForm.Small,true,false)==TagForm.Small&&put(1500,400,TagForm.Hidden,true,false)==TagForm.Hidden,"a moment of rest");
            Check(put(1300,500,TagForm.Small,false,true)==TagForm.Small&&put(1500,500,TagForm.Hidden,false,true)==TagForm.Full,"small ones wait for the view, new ones do not");
            state=new TagState{Crowded=true,Shrunk=0};
            Check(TagLayout.Place(taken,state,new Vector2(1300,700),full,small,10,screen,1,true,10,9.9f,out box)==TagForm.Hidden&&state.Crowded,"a hidden one waits for the view");
            Check(TagLayout.Place(taken,state,new Vector2(1300,700),full,small,10,screen,1,true,10.5f,9.9f,out box)==TagForm.Full,"and comes back");
            Check(put(500,-5,TagForm.Hidden,false,false)==TagForm.Hidden&&put(20,700,TagForm.Hidden,false,false)==TagForm.Hidden&&!state.Crowded&&put(40,700,TagForm.Hidden,false,false)==TagForm.Small&&
                put(900,990,TagForm.Hidden,false,false)==TagForm.Hidden&&put(900,20,TagForm.Hidden,false,false)==TagForm.Hidden,"off the screen");
            int before=taken.Count;state=new TagState();
            Check(TagLayout.Place(taken,state,new Vector2(500,900),full,small,10,screen,1,false,10,0,out box)==TagForm.Hidden&&state.Crowded&&taken.Count==before,"no more than the limit");
            Still();
            foreach(float speed in new[]{10f,40f,90f})Turn(speed,60);
            Turn(24,170);Turn(10,240);
            Window();
        }
        static Quaternion Yaw(float degrees){
            float half=degrees*Mathf.Deg2Rad/2;return new Quaternion(Mathf.Sin(half),0,0,Mathf.Cos(half));
        }
        // A slow turn counts as one at any frame rate, a walk does not. The walk
        // comes in 60 steps a second here, so that at 500 frames a whole step
        // falls into one of them.
        static void Still(){
            foreach(int fps in new[]{10,30,60,120,170,240,500})foreach(float speed in new[]{0f,3f,6f,10f,24f,90f}){
                var view=new TagTurn();bool turns=speed>TagLayout.Turning;string at=speed+" degrees a second, "+fps+" frames";
                for(int frame=0;frame<=2*fps;frame++){
                    float now=5+frame/(float)fps;
                    view.See(Yaw(speed*(turns?now:Mathf.Floor(now*60+.01f)/60)),now);
                    if(!turns)Check(view.Last<0,"still, but seen turning: "+at);
                    else if(now>5.21f)Check(now-view.Last<=.11f,"turns, but seen still: "+at);
                }
                float last=view.Last;
                for(int frame=1;frame<=fps;frame++)view.See(Yaw(speed*7),7+frame/(float)fps);
                Check(view.Last-last<=.11f,"stopped, but seen turning: "+at);
            }
        }
        // Machines round the player, and a camera that turns for six seconds and
        // then stands still for two.
        static void Turn(float speed,int fps){
            const float radius=200.2f,high=205;const int seconds=6,still=2,limit=14;
            var me=new Vector3(radius,0,0);var spots=new List<Vector3>();
            for(int i=0;i<12;i++)for(int j=0;j<4;j++){
                float lon=(i-5.5f)*3.77f/radius,lat=(j-1.5f)*8.8f/radius;
                spots.Add(new Vector3(Mathf.Cos(lat)*Mathf.Cos(lon),Mathf.Sin(lat),Mathf.Cos(lat)*Mathf.Sin(lon))*high);
            }
            spots=spots.OrderBy(p=>(p-me).sqrMagnitude).Take(2*limit).ToList();
            var state=spots.Select(p=>new TagState()).ToArray();var view=new TagTurn();
            Rect window=new Rect(36,300,344,260);
            int all=0,changes=0,late=0,texts=0;string at=" at "+speed+" degrees a second, "+fps+" frames";
            for(int frame=0;frame<fps*(seconds+still);frame++){
                float now=frame/(float)fps,end=Mathf.Min(now,seconds),turn=end*speed*Mathf.Deg2Rad,tilt=34*Mathf.Deg2Rad;
                view.See(Yaw(end*speed),now);
                // The planet's up is x here.
                var flat=new Vector3(0,Mathf.Cos(turn),Mathf.Sin(turn));
                var back=new Vector3(Mathf.Sin(tilt),-flat.y*Mathf.Cos(tilt),-flat.z*Mathf.Cos(tilt));
                var eye=me+new Vector3(2,0,0)+back*42;var ahead=-back;
                var right=Vector3.Cross(new Vector3(1,0,0),ahead).normalized;var up=Vector3.Cross(ahead,right);
                float lens=540/Mathf.Tan(30*Mathf.Deg2Rad);
                var target=new Rect(860+100*Mathf.Sin(turn),330,300,38);
                var taken=new List<Rect>{window,target};int shown=0;texts=0;
                for(int i=0;i<spots.Count;i++){
                    var d=spots[i]-eye;float deep=Vector3.Dot(d,ahead);
                    var was=state[i].Form;bool waited=was==TagForm.Small||state[i].Crowded;
                    if(deep<=.1f){state[i].Hide();continue;}
                    var spot=new Vector2(960+Vector3.Dot(d,right)/deep*lens,540-Vector3.Dot(d,up)/deep*lens);Rect box;
                    var next=TagLayout.Place(taken,state[i],spot,new Vector2(150,30),new Vector2(46,30),10,new Vector2(1920,980),1,shown<limit,now,view.Last,out box);
                    if(next!=TagForm.Hidden){
                        shown++;
                        Check(Mathf.Abs(box.center.x-spot.x)<.01f&&Mathf.Abs(box.yMax-spot.y+10)<.01f,"label "+i+" left its machine"+at);
                    }
                    if(next==TagForm.Full)texts++;
                    if(next==was)continue;
                    if(next>was&&waited)Check(now>seconds+TagLayout.Rest-.1f,"label "+i+" flickers"+at);
                    // Leaving the screen or coming into view is no change to look at.
                    if(now<seconds){if(next!=TagForm.Hidden&&was!=TagForm.Hidden||state[i].Crowded)changes++;}
                    else if(now>seconds+2*TagLayout.Rest+.1f)late++;
                }
                all+=shown;
                for(int i=0;i<taken.Count;i++)for(int j=Math.Max(2,i+1);j<taken.Count;j++)Check(!taken[i].Overlaps(taken[j]),"a label covers another, the window or the target");
            }
            Check(all>6*fps*(seconds+still)&&texts>=6,"too few labels"+at+": "+all/(fps*(seconds+still))+" shown, "+texts+" with text at the end");
            Check(late==0,"labels change while the view is still");
            Check(changes<=4*seconds,changes+" changes in "+seconds+" seconds"+at);
        }
        // The text at the target is drawn above the small window and its buttons.
        static void Window(){
            var screen=new Vector2(1920,1080);var random=new System.Random(5);
            for(int run=0;run<2000;run++){
                var window=new Rect(random.Next(8,1560),random.Next(8,800),344,random.Next(36,270));
                var label=new Rect(random.Next(12,1500),random.Next(0,1010),random.Next(180,400),random.Next(2)==0?38:62);
                var at=MarkerView.Beside(label,window,8,screen);
                Check(!at.Overlaps(window)&&at.xMin>=0&&at.yMin>=0&&at.xMax<=screen.x&&at.yMax<=screen.y,"the target's text covers the window");
                Check(label.Overlaps(window)||at==label,"moved without need");
            }
            var free=new Rect(100,100,200,38);
            Check(MarkerView.Beside(free,new Rect(),8,screen)==free,"no window");
        }
        const int Belt=1,Arm=2,Machine=3,Tower=4,Star=5,Box=6;
        static T Raw<T>(){return (T)FormatterServices.GetUninitializedObject(typeof(T));}
        static PrefabDesc Kind(int id,Action<PrefabDesc> set){var d=Raw<PrefabDesc>();set(d);LDB.models.All[id]=d;return d;}
        // Enough of a planet for sites to be placed on and built.
        sealed class Land {
            internal readonly PlanetFactory F=Raw<PlanetFactory>();
            internal readonly List<int> Sheet=new List<int>();
            internal readonly Player Me=new Player();
            internal SiteWatch Watch;
            internal Land(){
                var planet=Raw<PlanetData>();
                typeof(PlanetFactory).GetProperty("planet").GetSetMethod(true).Invoke(F,new object[]{planet});
                F.prebuildPool=new PrebuildData[64];F.prebuildConnPool=new int[64*16];F.prebuildCursor=1;
                F.entityPool=new EntityData[64];F.entityConnPool=new int[64*16];F.entitySignPool=new SignData[64];F.entityCursor=1;
                F.powerSystem=Raw<PowerSystem>();F.powerSystem.consumerPool=new PowerConsumerComponent[64];F.powerSystem.consumerCursor=1;
                F.powerSystem.netPool=new PowerNetwork[3];F.powerSystem.netCursor=3;
                for(int i=1;i<3;i++){F.powerSystem.netPool[i]=Raw<PowerNetwork>();F.powerSystem.netPool[i].id=i;F.powerSystem.netPool[i].consumerRatio=1;}
                F.transport=Raw<PlanetTransport>();F.transport.stationPool=new StationComponent[16];F.transport.stationCursor=1;F.transport.dispenserPool=new DispenserComponent[16];
                F.cargoTraffic=Raw<CargoTraffic>();F.cargoTraffic.beltPool=new BeltComponent[1];F.cargoTraffic.beltCursor=1;
                Me.mecha.buildArea=80;Me.package=Raw<StorageComponent>();Me.package.size=4;Me.package.grids=new StorageComponent.GRID[4];
                Watch=new SiteWatch(F,new FacilityProfile(20,100,1000,1000000,1000,true),10,10);
            }
            internal int Put(int kind,params int[] set){
                int id=F.prebuildCursor++;
                F.prebuildPool[id]=new PrebuildData{id=id,protoId=(short)(2000+kind),modelIndex=(short)kind,pos=new Vector3(id,0,0),parameters=set,paramCount=set.Length};
                Sheet.Add(id);return id;
            }
            internal int Station(int kind,int[] slots,int[] ports){
                var set=new int[2048];slots.CopyTo(set,0);
                for(int i=0;i<ports.Length;i++)set[193+4*i]=ports[i];
                return Put(kind,set);
            }
            internal void Link(int from,int to,int slot){Link(from,0,to,slot);}
            internal void Link(int from,int exit,int to,int slot){F.WriteObjectConn(-from,exit,true,-to,slot);}
            internal void Give(int item,int n){Me.package.grids[0].itemId=item;Me.package.grids[0].count=n;}
            // What a finished building would be, on power network `net`.
            internal int Build(int id,int net=1){
                int e=F.entityCursor++;var p=F.prebuildPool[id];var d=LDB.models.Select(p.modelIndex).prefabDesc;
                F.entityPool[e].id=e;F.entityPool[e].pos=p.pos;F.entityPool[e].protoId=p.protoId;
                F.HandleObjectConnChangeWhenBuild(-id,e);
                if(d.isPowerConsumer){int c=F.powerSystem.consumerCursor++;F.powerSystem.consumerPool[c].id=c;F.powerSystem.consumerPool[c].networkId=net;F.entityPool[e].powerConId=c;}
                if(d.isStation){
                    int k=F.transport.stationCursor++;var s=F.transport.stationPool[k]=Raw<StationComponent>();
                    s.id=k;s.entityId=e;s.isStellar=d.isStellarStation;s.warperMaxCount=50;s.workDroneDatas=new DroneData[50];s.workShipDatas=new ShipData[10];
                    s.storage=new StationStore[d.stationMaxItemKinds];
                    for(int i=0;i<s.storage.Length;i++){s.storage[i].itemId=p.parameters[6*i];s.storage[i].localLogic=(ELogisticStorage)p.parameters[6*i+1];s.storage[i].remoteLogic=(ELogisticStorage)p.parameters[6*i+2];}
                    F.entityPool[e].stationId=k;
                }
                if(d.isDispenser){
                    var b=F.transport.dispenserPool[id]=Raw<DispenserComponent>();b.id=id;b.entityId=e;b.filter=p.filterId;b.workCourierDatas=new CourierData[10];F.entityPool[e].dispenserId=id;
                }
                F.prebuildPool[id]=new PrebuildData();Watch.Built(e,id);return e;
            }
            internal void Look(){for(int i=0;i<SiteWatch.Steps;i++)Watch.Read(i,Me,id=>Me.package.GetItemCount(id));
                if(Watch.SupplyScan!=null){while(Watch.SupplyScan.MoveNext()){}Watch.SupplyScan.Dispose();Watch.SupplyScan=null;}
            }
            internal string Steps(){Look();return Show(SiteSteps.Of(Watch.State));}
            internal string Gates(){return string.Join(" ",Watch.Gates.OrderBy(g=>g.Item).ThenBy(g=>g.Slot).Select(g=>g.Item+"/"+g.Slot+"/"+g.Rate).ToArray());}
        }
        static void Reading(){
            Kind(Belt,d=>d.isBelt=true);Kind(Arm,d=>d.isInserter=true);Kind(Machine,d=>d.isPowerConsumer=true);
            Kind(Tower,d=>{d.isStation=d.isPowerConsumer=true;d.stationMaxItemKinds=4;});
            Kind(Star,d=>{d.isStation=d.isStellarStation=d.isPowerConsumer=true;d.stationMaxItemKinds=5;});
            Kind(Box,d=>d.isDispenser=true);
            Belts();Towers();Fleet();Boxes();Output();
        }
        static void Belts(){
            var l=new Land();
            int head=l.Put(Belt,1001,360),next=l.Put(Belt,1001,360),end=l.Put(Belt);l.Link(head,next,1);l.Link(next,end,1);
            // Labels on what a sorter, a side belt or the plan itself fills.
            int arm=l.Put(Arm),filled=l.Put(Belt,1101,90),away=l.Put(Belt);l.Link(arm,filled,5);l.Link(filled,away,1);
            int side=l.Put(Belt),joined=l.Put(Belt,1002,30),on=l.Put(Belt);l.Link(side,joined,2);l.Link(joined,on,1);
            // The product leaves at the last belt, and a memo icon is no item.
            int last=l.Put(Belt,1201,60);l.Link(on,last,1);
            int memo=l.Put(Belt,12001,0),after=l.Put(Belt);l.Link(memo,after,1);
            int machine=l.Put(Machine);
            l.F.prebuildPool[machine].itemRequired=1;
            l.Watch.Add(l.Sheet);
            Same(l.Gates(),"1001/-1/360","heads of belts");
            Same(l.Steps(),"!施工 0 / 13 件 [2003x1] | .供电 | !接料 还有 1 处 [1001] >Go","belt line placed");
            l.Me.position=new Vector3(500,0,0);l.Look();Check(l.Watch.State.Away,"site out of reach");l.Me.position=Vector3.zero;
            l.F.prebuildPool[machine].itemRequired=0;
            Vector3 at;Check(l.Watch.NearestSite(Vector3.zero,out at)&&at.x==1,"nearest site");
            int e=0;foreach(int id in l.Sheet.ToArray()){int n=l.Build(id,0);if(id==machine)e=n;}
            Same(l.Steps(),"+施工 | !供电 1 台没通电 >Go | !接料 还有 1 处 [1001] >Go","belt line built");
            Check(l.Watch.NearestDark(Vector3.zero)==e,"machine without power");
            l.F.powerSystem.consumerPool[1].networkId=2;l.F.powerSystem.netPool[2].consumerRatio=.505;
            Same(l.Steps(),"+施工 | !供电 发电只够 50% >Go | !接料 还有 1 处 [1001] >Go","weak grid");
            l.F.powerSystem.netPool[2].consumerRatio=1;
            // The player's belt reaches the head.
            l.F.WriteObjectConn(l.Watch.Gates[0].At.Id,1,false,60,0);
            Same(l.Steps(),"+施工 | +供电 | +接料","belt line connected");
            l.Watch.Removed(l.Watch.Gates[0].At.Id);
            Check(l.Watch.Gates.Count==0&&l.Watch.State.Parts==12,"a part taken down is forgotten");
        }
        static int[] Slots(params int[] triples){
            var set=new int[30];
            for(int i=0;i<triples.Length;i+=3){set[2*i]=triples[i];set[2*i+1]=triples[i+1];set[2*i+2]=triples[i+2];}
            return set;
        }
        static void Towers(){
            var l=new Land();
            // Ore and coal come from outside, gears go to the second tower.
            int a=l.Station(Tower,Slots(1001,2,0, 1006,2,0, 1201,1,0),new[]{1,2,3}),b=l.Station(Tower,Slots(1201,2,0),new[]{1});
            int ore=l.Put(Belt,1001,1800),coal=l.Put(Belt,1006,120),gears=l.Put(Belt,1201,60),use=l.Put(Belt,1201,60);
            l.Link(a,0,ore,1);l.Link(a,1,coal,1);l.Link(gears,a,2);l.Link(b,0,use,1);l.Link(l.Put(Arm),gears,4);
            l.Watch.Add(l.Sheet);
            Same(l.Gates(),"1001/0/1800 1006/1/120","goods from outside");
            var big=l.Watch.Towers[0];var small=l.Watch.Towers[1];
            Check(big.Drones>small.Drones&&small.Drones>=3,"drones by need: "+big.Drones+" and "+small.Drones);
            Same(l.Steps(),"~施工 0 / 7 件 | .供电 | .运输机 | !接料 还有 2 处 [1001 1006] >Go","towers placed");
            foreach(int id in l.Sheet)l.Build(id);
            int all=big.Drones+small.Drones;
            Same(l.Steps(),"+施工 | +供电 | !运输机 背包里没有 [5001x"+all+"] | !接料 还有 2 处 [1001 1006] >Go","towers built");
            // Too few for both: each gets some, and the rest is still asked for.
            l.Give(5001,4);l.Look();
            Check(l.Watch.Load(l.Me,5001)==4&&l.Me.package.GetItemCount(5001)==0,"the bag is emptied");
            var s1=l.F.transport.stationPool[1];var s2=l.F.transport.stationPool[2];
            Check(s1.idleDroneCount>0&&s2.idleDroneCount>0&&s1.idleDroneCount+s2.idleDroneCount==4,"both towers get some");
            l.Give(5001,1000);l.Look();
            int original=s1.entityId;s1.entityId=s2.entityId;
            int before=s1.idleDroneCount;
            Check(l.Watch.Station(original)==null,"reused component is not our tower");
            l.Watch.Load(l.Me,5001);
            Check(s1.idleDroneCount==before,"stale button gave drones to a different tower");
            s1.entityId=original;l.Look();l.Watch.Load(l.Me,5001);
            Check(s1.idleDroneCount==big.Drones&&s2.idleDroneCount==small.Drones&&l.Me.package.GetItemCount(5001)==1000-all+4,"no more than needed");
            // Another tower of the planet offers ore, coal arrives by itself.
            l.F.transport.stationCursor=4;var far=l.F.transport.stationPool[3]=Raw<StationComponent>();far.id=3;far.storage=new StationStore[4];
            far.storage[0].itemId=1001;far.storage[0].localLogic=ELogisticStorage.Supply;
            l.Watch.Read(2,l.Me,id=>0);
            Check(!l.Watch.Gates.Single(g=>g.Item==1001).Fed,"defer the supplier scan until there is a frame budget");
            Same(l.Steps(),"+施工 | +供电 | +运输机 | !接料 还有 1 处 [1006] >Go","ore on offer");
            s1.storage[1].count=5;
            Same(l.Steps(),"+施工 | +供电 | +运输机 | +接料","coal has come");
            s1.storage[1].count=0;far.storage[0].itemId=0;
            Same(l.Steps(),"+施工 | +供电 | +运输机 | +接料","a pause is no missing connection");
        }
        static void Fleet(){
            // Fetched from another planet and passed on here: the second tower
            // has its supply, the first one needs vessels and warpers.
            var l=new Land();
            int a=l.Station(Star,Slots(1002,1,2),new int[0]),b=l.Station(Tower,Slots(1002,2,0),new[]{1}),use=l.Put(Belt,1002,600);
            l.Link(b,0,use,1);
            l.Watch.Add(l.Sheet);
            Same(l.Gates(),"1002/0/0","one inlet for the relay");
            Check(l.Watch.Towers[0].Ships==1&&l.Watch.Towers[0].Warpers==10,"a vessel with warpers");
            foreach(int id in l.Sheet)l.Build(id);
            l.Look();
            Same(string.Join(" ",l.Watch.State.Carriers.Select(c=>c.Item).Distinct().OrderBy(i=>i).Select(i=>i.ToString()).ToArray()),"1210 5001 5002","carriers of three kinds");
            // The next sheet will make what this one asks for.
            l=new Land();l.Watch.Inside.Add(1201);
            l.Station(Tower,Slots(1201,2,0, 1001,2,0),new int[0]);l.Watch.Add(l.Sheet);
            Same(l.Gates(),"1001/1/0","made by a later sheet");
            // And once it is there, its towers feed the first one.
            l=new Land();l.Station(Tower,Slots(1201,2,0),new int[0]);l.Watch.Add(l.Sheet);Same(l.Gates(),"1201/0/0","first sheet alone");
            l.Sheet.Clear();l.Station(Tower,Slots(1201,1,0),new int[0]);l.Watch.Add(l.Sheet);Same(l.Gates(),"","second sheet feeds the first");
        }
        static void Boxes(){
            var l=new Land();
            int want=l.Put(Box,0,2),send=l.Put(Box,0,1),take=l.Put(Box,0,2),shelf=l.Put(Box,0,1);
            l.F.prebuildPool[want].filterId=1001;l.F.prebuildPool[send].filterId=l.F.prebuildPool[take].filterId=1201;l.F.prebuildPool[shelf].filterId=2001;
            l.Watch.Add(l.Sheet,new Dictionary<int,double>{{1001,60}},true);
            Same(l.Gates(),"1001/-2/0","boxes that wait for goods");
            var bots=l.Watch.Depots.Select(d=>d.Bots).ToArray();
            Check(bots[0]>0&&bots[1]>0&&bots[2]==0&&bots[3]==0,"one end of a delivery has the bots");
            foreach(int id in l.Sheet)l.Build(id);
            l.Give(5003,50);
            Same(l.Steps(),"+施工 | !运输机 [5003x"+(bots[0]+bots[1])+"] >Load | !接料 还有 1 处 [1001] >Go","boxes built");
            l.Watch.Load(l.Me,5003);l.F.transport.dispenserPool[want].pairCount=1;
            Same(l.Steps(),"+施工 | +运输机 | +接料","boxes at work");
        }
        static void Output(){
            var l=new Land();int m=l.Put(Machine);l.Watch.Add(l.Sheet);
            l.Watch.Expect(null,new Dictionary<int,double>{{1101,100},{1201,10}});
            var meter=l.Watch.Meter;Check(meter.Own==l.Watch.Parts,"measures its own machines");
            l.Build(m);
            Same(l.Steps(),"+施工 | +供电 | ~产量 正在测","about to be measured");
            meter.Seconds=60;meter.Rates[1101]=50;meter.Rates[1201]=9;l.Watch.Measure(1000);
            Same(l.Steps(),"+施工 | +供电 | ~产量 50 / 100 每分 [1101]","the product that lags most");
            meter.Rates[1101]=70;l.Watch.Measure(1000+SiteWatch.Patience-1);l.Watch.Measure(1000+2*SiteWatch.Patience-2);
            Check(!l.Watch.State.Stalled,"still rising");
            meter.Starved=5;meter.WaitingFor[1001]=5;l.Watch.Measure(1000+2*SiteWatch.Patience);
            Same(l.Steps(),"+施工 | +供电 | !产量 70 / 100 每分，缺 [1001] >Look","stuck for too long");
            meter.Seconds=0;l.Watch.RestoreReading();l.Watch.Measure(1000+2*SiteWatch.Patience);
            Same(l.Steps(),"+施工 | +供电 | !产量 70 / 100 每分，缺 [1001] >Look","retain last measurement during reload");
            meter.Seconds=60;
            meter.Rates[1101]=97;meter.Rates[1201]=9.8;l.Watch.Measure(1001+2*SiteWatch.Patience);
            Check(SiteSteps.Finished(SiteSteps.Of(l.Watch.State)),"both products at their rate");
            meter.Rates[1101]=10;l.Watch.Measure(1002+2*SiteWatch.Patience);
            Check(l.Watch.State.Met,"stays done");
            // A second copy of the sheet doubles what is asked for.
            l.Watch.Repeat(2);Check(!l.Watch.State.Met&&meter.Total==2*Acceptance.Machines,"two copies are measured together");
            meter.Rates[1101]=150;meter.Rates[1201]=20;l.Watch.Measure(1003+2*SiteWatch.Patience);
            Same(l.Steps(),"+施工 | +供电 | ~产量 150 / 200 每分 [1101]","both copies have to deliver");
            meter.Rates[1101]=196;l.Watch.Measure(1004+2*SiteWatch.Patience);Check(l.Watch.State.Met,"both copies at their rate");
        }
    }
}
