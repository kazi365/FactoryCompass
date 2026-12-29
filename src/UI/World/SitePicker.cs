using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    // "选位置" shows a whole planet and builds a sheet where the player points.
    // Another planet only shows its veins and what stands there: the game has
    // no ground to stand a building on before somebody lands.
    public sealed partial class Assistant {
        // What is to be built. Kept in memory only, and only for one save.
        sealed class SiteOrder {
            internal string Name;
            internal readonly List<BlueprintData> Plans=new List<BlueprintData>();
            internal readonly List<int> Numbers=new List<int>();
            internal int[] Shelves;
            internal Job Owner;
            internal double[] Area;
            internal bool Planned;
            internal WeakReference Session;
            // The planet it waits for, while the player is on the way.
            internal int Planet;
            internal bool Told,Guided;
            // Every sheet stands already and is built once more.
            internal bool Again;
            // Mining plans fit in one place only: the vein group and the place
            // of each sheet.
            internal readonly List<int> Fields=new List<int>();
            internal readonly List<SiteOption> Places=new List<SiteOption>();
            internal readonly List<MineTask> Tasks=new List<MineTask>();
            // Fields that come without any poles.
            internal readonly HashSet<int> Dark=new HashSet<int>();
            // Several fields at once. One that cannot be built does not hold up
            // the others, the reasons are told at the end.
            internal bool Batch;
            internal readonly Dictionary<int,string> FieldNames=new Dictionary<int,string>();
            internal readonly List<KeyValuePair<int,string>> Failed=new List<KeyValuePair<int,string>>();
            // It may stand where foundations have to be laid first.
            internal bool Foundations;
            // Places the game has turned down, by planet.
            internal readonly List<KeyValuePair<int,Vector3>> Refused=new List<KeyValuePair<int,Vector3>>();
            internal int Parts {get{return Plans.Max(p=>p.buildings.Length);}}
        }
        sealed class SiteBoard {
            internal SiteOrder Order;
            internal WeakReference Session;
            internal int Planet;
            internal bool Local,Explored,Scanned,Fresh;
            internal GlobeMarks Marks;
            internal SiteGround Ground;
            internal IEnumerator<int> Reading;
            internal SiteOffer Offer;
            internal List<SitePick> Picks;
            // The place found for the last click comes after those on offer.
            internal SitePick Own;
            internal SiteAsk Ask;
            internal readonly SiteClicks Clicks=new SiteClicks();
            internal int Chosen=-1,ShopVersion;
            internal string Info="";
            internal IEnumerable<SitePick> All {get{return (Picks??new List<SitePick>()).Concat(Own==null?new SitePick[0]:new[]{Own});}}
            internal SitePick Current {get{return All.Skip(Math.Max(0,Chosen)).FirstOrDefault();}}
            internal void Mark(){
                Marks.Spots=All.Select(p=>p.Option.Center.normalized).ToArray();Marks.Chosen=Chosen;
            }
        }
        const int SitesOffered=5;
        // Makes the map of the planet and the first places. Touches nothing of
        // the game: everything in here was copied before.
        sealed class SiteOffer {
            readonly SiteGround ground;
            readonly BlueprintData plan;
            readonly double[] area;
            readonly Vector3[] refused;
            internal readonly Footprint Size;
            internal readonly SheetNode[] Nodes;
            internal readonly SiteTiles Tiles=new SiteTiles();
            internal SiteSearch Map;
            internal List<SitePick> Picks;
            internal Exception Failure;
            internal volatile bool Stop;
            volatile bool ready;
            internal bool Ready {get{return ready;}}
            internal SiteOffer(SiteGround ground,SiteOrder order,int planet){
                this.ground=ground;plan=order.Plans[0];area=order.Area;refused=order.Refused.Where(r=>r.Key==planet).Select(r=>r.Value).ToArray();
                Size=Footprint.Of(plan,b=>ItemBody(b.itemId));
                Nodes=SheetNode.Of(plan,id=>{var item=LDB.items.Select(id);return item==null?null:item.prefabDesc;});
            }
            internal void Run(object state){
                try{
                    var map=ground.Map(()=>Stop);
                    if(map!=null){
                        foreach(var at in refused)map.Refuse(at);
                        Picks=SiteChoices.Offer(map,Size,plan,Nodes,ground.Nodes,area,SitesOffered,Tiles);
                        Map=map;
                    }
                }catch(Exception ex){Failure=ex;}
                ready=true;
            }
        }
        // The nearest place to a click. Runs only while nothing else uses the map.
        sealed class SiteAsk {
            readonly SiteOffer offer;
            readonly SiteGround ground;
            readonly BlueprintData plan;
            readonly Vector3 way;
            internal SitePick Pick;
            internal Exception Failure;
            volatile bool ready;
            internal bool Ready {get{return ready;}}
            internal SiteAsk(SiteBoard board,Vector3 way){offer=board.Offer;ground=board.Ground;plan=board.Order.Plans[0];this.way=way;}
            internal void Run(object state){
                try{Pick=SiteChoices.Near(offer.Map,offer.Size,plan,offer.Nodes,ground.Nodes,way);}
                catch(Exception ex){Failure=ex;}
                ready=true;
            }
        }
        SiteBoard board;
        SiteOrder awaiting;
        readonly GlobeView siteCamera=new GlobeView();
        readonly bool[] siteLayers={true,true,true,true};
        const string PickTip="在圆球上看整颗星球，挑一处再建。不在这颗星球上也可以先看";

        // What stops a plan from being built anywhere. Where the player is
        // does not matter yet, PasteBlock asks for that.
        static string SiteBlock(int parts){
            return !World.Playing?"进入存档后可以选位置":World.Limit==0?"请先解锁批量建造":!World.Fits(parts)?"建筑数超过蓝图上限":"";
        }
        // The nearest place in one press, or a look around first. Both share
        // the room of the one main button.
        RectTransform BuildButtons(float x,float y,string text,Action build,Action choose,int size=16){
            if(choose!=null)HintOn(ButtonAt(body,"选位置",x,y,72,42,choose,0,14),PickTip);
            float left=choose==null?0:80;
            return ButtonAt(body,text,x+left,y,190-left,42,build,build==null?4:2,size);
        }
        // A planet seen before keeps its factory while its terrain is made
        // again, see GameData.ArrivePlanet.
        static bool OnGround(int planet){
            if(planet==0||LocalId!=planet)return false;
            var p=GameMain.localPlanet;
            return p.factory!=null&&p.loaded&&p.factoryLoaded&&p.data!=null&&p.aux!=null;
        }
        static PlanetData PlanetOf(int id){
            return id==0||GameMain.data==null||GameMain.data.galaxy==null?null:GameMain.data.galaxy.PlanetById(id);
        }
        // This system, and wherever else the player has a factory.
        static List<PlanetData> SitePlanets(){
            var list=new List<PlanetData>();
            if(!World.Playing)return list;
            if(GameMain.localStar!=null&&GameMain.localStar.planets!=null)
                list.AddRange(GameMain.localStar.planets.Where(p=>p!=null&&p.type!=EPlanetType.Gas));
            var data=GameMain.data;
            for(int i=0;data.factories!=null&&i<Math.Min(data.factoryCount,data.factories.Length);i++){
                var p=data.factories[i]==null?null:data.factories[i].planet;
                if(p!=null&&p.type!=EPlanetType.Gas&&!list.Contains(p))list.Add(p);
            }
            return list.Take(13).ToList();
        }

        void PickSite(string name,IEnumerable<BlueprintData> pages,int[] shelves=null,Job owner=null,IEnumerable<int> numbers=null){
            var plans=pages.ToList();
            if(plans.Count==0)return;
            string reason=SiteBlock(plans.Max(p=>p.buildings.Length));
            if(reason!=""){Alert(reason);return;}
            var order=OrderOf(name,plans,shelves,owner,numbers,true);
            if(order==null)return;
            order.Again=owner!=null&&owner.Done.Count>=owner.Total;
            OpenSite(order);
        }
        void OpenSite(SiteOrder order,int planet=0){
            if(building!=null||undoing!=null){Alert("上一次建造还没有结束，请稍等。");return;}
            var planets=SitePlanets();
            if(planets.Count==0){Alert("附近没有能建造的星球，先飞到一颗恒星旁边。");return;}
            if(planet==0||planets.All(p=>p.id!=planet)){
                var first=planets.FirstOrDefault(p=>p.id==LocalId)??planets.FirstOrDefault(p=>p.factory!=null)??planets[0];
                planet=first.id;
            }
            CloseBoard();
            // One plan at a time: a new choice replaces the one on the way.
            awaiting=null;
            board=new SiteBoard{Order=order,Session=SessionRef()};
            ShowPlanet(planet);
            if(board!=null)Go(Page.Site);
        }
        void ShowPlanet(int planet){
            var order=board.Order;var session=board.Session;
            CloseBoard();
            // Also when the player lands while the page is open.
            if(OnGround(planet)&&!MoveJob(order)){
                if(page==Page.Site){StartHome();Dirty();}
                Alert("这份规划在这颗星球上已经建完了。");return;
            }
            board=new SiteBoard{Order=order,Session=session,Planet=planet,Local=OnGround(planet),Marks=new GlobeMarks{Show=siteLayers}};
            siteCamera.Reset();siteCamera.Planet=planet;siteCamera.Zoom=1;
            if(board.Local)siteCamera.Turn(GameMain.mainPlayer.position.normalized);
            board.Reading=ReadPlanet(board,PlanetOf(planet)).GetEnumerator();
            Dirty();
        }
        void CloseBoard(){
            if(board==null)return;
            if(board.Reading!=null)board.Reading.Dispose();
            if(board.Offer!=null)board.Offer.Stop=true;
            board=null;siteCamera.Reset();
        }
        // Main thread only, in steps. The slow part is the ground.
        IEnumerable<int> ReadPlanet(SiteBoard b,PlanetData planet){
            if(planet==null)yield break;
            var f=planet.factory;
            // UIPlanetDetail.OnPlanetDataSet shows no veins before that either.
            b.Scanned=planet.scanned;
            b.Explored=ResourceSurveyLive.Visible(b.Local,f!=null,planet.scanned,GameMain.history.universeObserveLevel);
            var groups=b.Explored?planet.runtimeVeinGroups:null;
            for(int i=1;groups!=null&&i<groups.Length;i++){
                var g=groups[i];
                if(g.type!=EVeinType.None&&g.count>0&&g.pos.sqrMagnitude>.1f)
                    b.Marks.Ores.Add(new VeinMark{Way=g.pos.normalized,Type=g.type,Count=g.count,Amount=g.amount});
            }
            if(!b.Local){
                if(f!=null&&f.entityCursor>1)siteCamera.Turn(FirstBuilding(f));
                else if(b.Marks.Ores.Count>0)siteCamera.Turn(b.Marks.Ores[0].Way);
            }
            b.Fresh=true;
            yield return 0;
            // The links the game draws. A very large grid is thinned evenly.
            var power=f==null?null:f.powerSystem;int n=0;
            int thin=power==null?1:Math.Max(1,(power.nodeCursor+7999)/8000);
            for(int i=1;power!=null&&i<power.netCursor;i++){
                var net=power.netPool[i];
                if(net==null||net.id!=i)continue;
                for(int k=0;k<net.nodes.Count;k+=thin){
                    if((n++&31)==0)yield return 0;
                    if(k>=net.nodes.Count)break;
                    var node=net.nodes[k];
                    foreach(var other in node.lines){
                        if(other.id<=node.id)continue;
                        b.Marks.Links.Add(new Vector3(node.x,node.y,node.z).normalized);
                        b.Marks.Links.Add(new Vector3(other.x,other.y,other.z).normalized);
                    }
                }
            }
            b.Fresh=true;
            if(!b.Local)yield break;
            b.Ground=GroundOf(planet,GameMain.mainPlayer.position,1,true);
            foreach(var step in ReadGround(b.Ground,planet))yield return step;
            b.Offer=new SiteOffer(b.Ground,b.Order,b.Planet);
        }
        static Vector3 FirstBuilding(PlanetFactory f){
            for(int i=1;i<Math.Min(f.entityCursor,f.entityPool.Length);i++)
                if(f.entityPool[i].id==i)return f.entityPool[i].pos.normalized;
            return Vector3.back;
        }

        void PickerTick(long deadline){
            AwaitTick();
            if(board==null)return;
            if(!Here(board.Session)){CloseBoard();if(visible&&page==Page.Site){StartHome();Dirty();}return;}
            if(!visible||page!=Page.Site){CloseBoard();return;}
            // Taking off or landing changes what can be asked about a planet.
            if(OnGround(board.Planet)!=board.Local){ShowPlanet(board.Planet);return;}
            if(board.Reading!=null&&ScanBudget.Step(ref board.Reading,deadline)&&board.Offer!=null)
                ThreadPool.QueueUserWorkItem(board.Offer.Run);
            if(board.Picks==null&&board.Offer!=null&&board.Offer.Ready){
                if(board.Offer.Failure!=null)Logger.LogWarning("Sites: "+board.Offer.Failure);
                board.Picks=board.Offer.Picks??new List<SitePick>();board.Marks.Tiles=board.Offer.Tiles;
                board.Chosen=board.Picks.Count>0?0:-1;
                board.Mark();board.Fresh=true;
            }
            if(board.Ask!=null&&board.Ask.Ready){
                var ask=board.Ask;board.Ask=null;
                if(ask.Failure!=null)Logger.LogWarning("Site near a click: "+ask.Failure);
                Vector3? again;
                if(board.Clicks.Answer(out again)){
                    if(ask.Pick==null)Alert("整颗星球都没有能放的空地。");
                    else TakeClick(ask.Pick);
                }else if(again.HasValue)AskNear(again.Value);
                board.Fresh=true;
            }
            if(siteCamera.Dragging)return;
            if(ShopsKnown&&board.ShopVersion!=indexVersion){
                board.ShopVersion=indexVersion;board.Fresh=true;
                board.Marks.Shops=shopIndex.Where(e=>e.Site.Planet==board.Planet).Select(e=>e.Card.Center.Position.normalized).ToArray();
            }
            if(siteCamera.Tick(deadline))board.Fresh=true;
            if(!board.Fresh||flyout||Input.GetMouseButton(0))return;
            board.Fresh=false;Dirty();
        }
        // A click close to a place on offer means that one.
        void TakeClick(SitePick pick){
            int same=board.Picks.FindIndex(p=>p.Option.Yaw==pick.Option.Yaw&&(p.Option.Center-pick.Option.Center).sqrMagnitude<9);
            board.Own=same<0?pick:null;board.Chosen=same<0?board.Picks.Count:same;
            board.Mark();
        }
        void ClickGlobe(Vector3 way,int spot,int vein){
            if(board==null)return;
            if(spot>=0){ChoosePick(spot);return;}
            board.Info=vein<0?"":VeinText(board.Marks.Ores[vein]);
            if(board.Offer!=null&&board.Offer.Map!=null&&board.Picks!=null)AskNear(way);
            Dirty();
        }
        void AskNear(Vector3 way){
            if(!board.Clicks.Ask(way))return;
            board.Ask=new SiteAsk(board,way);
            ThreadPool.QueueUserWorkItem(board.Ask.Run);
        }
        void ChoosePick(int index){
            board.Clicks.Forget();
            board.Chosen=index;board.Info="";board.Mark();Dirty();
        }
        static string VeinName(EVeinType type){
            var vein=LDB.veins.Select((int)type);
            return vein==null?"矿脉":World.Name(vein.MiningItem);
        }
        static string VeinText(VeinMark v){
            // An oil well counts its speed, not a stock.
            bool stock=v.Type!=EVeinType.Oil&&!GameMain.data.gameDesc.isInfiniteResource;
            return VeinName(v.Type)+"  ·  "+v.Count+(v.Type==EVeinType.Oil?" 口油井":" 个矿点")+(stock?"  ·  还有 "+v.Amount.ToString("N0"):"");
        }

        // The game may still say no. Then the run offers another look, which
        // leaves out what it has turned down.
        void BuildChosen(){
            var pick=board==null?null:board.Current;
            if(pick==null||board.Clicks.Waiting)return;
            var order=board.Order;
            string reason=PasteBlock(new Entry{Count=order.Parts});
            if(reason!=""){Alert(reason);return;}
            if(!OnGround(board.Planet)){Alert("星球已变化，正在重新看地形。");return;}
            if(order.Planned&&!Unlocked(order.Plans)){Alert("科技有变化，请返回并重新选型。");return;}
            CloseBoard();
            StartRun(order,pick.Option);
        }
        void PickAgain(BuildRun run){
            run.Order.Refused.Add(new KeyValuePair<int,Vector3>(run.Planet.id,run.Chosen.Value.Center));
            ReopenSite(run.Order,run.Planet.id);
        }
        void ReopenSite(SiteOrder order,int planet){
            if(!Here(order.Session))return;
            if(visible||page!=Page.Site)StartHome();
            OpenSite(order,planet);
            if(!visible)Show();
        }

        // The plan waits until the player has landed over there.
        void TravelToSite(){
            var order=board.Order;int planet=board.Planet;
            CloseBoard();StopTravel();
            order.Planet=planet;order.Told=false;order.Guided=false;awaiting=order;
            var nav=GameMain.mainPlayer.navigation;
            if(nav!=null&&LocalId!=planet){nav.indicatorAstroId=planet;order.Guided=true;}
            var there=PlanetOf(planet);
            Hide();
            ShowBar("记下了  "+order.Name,"落地到"+(there==null?"那颗星球":there.displayName)+"以后，接着选位置");
        }
        bool SiteWaits {get{return awaiting!=null&&Here(awaiting.Session)&&OnGround(awaiting.Planet);}}
        void AwaitTick(){
            if(awaiting==null)return;
            if(!Here(awaiting.Session)){awaiting=null;return;}
            if(!OnGround(awaiting.Planet)){awaiting.Told=false;return;}
            var nav=GameMain.mainPlayer.navigation;
            if(awaiting.Guided&&nav!=null&&nav.indicatorAstroId==awaiting.Planet)nav.indicatorAstroId=0;
            awaiting.Guided=false;
            if(awaiting.Told||visible||bar!=null||building!=null||undoing!=null||PasteBlock(new Entry{Count=1})!="")return;
            awaiting.Told=true;
            ShowBar("已经到了"+GameMain.localPlanet.displayName,"接着给 "+awaiting.Name+" 选位置","选位置",ContinueSite,"不建了",()=>{awaiting=null;});
        }
        void ContinueSite(){
            if(!SiteWaits)return;
            var order=awaiting;
            if(!MoveJob(order)){awaiting=null;if(!visible)Show();Alert("这份规划在这颗星球上已经建完了。");return;}
            // Nothing below this page belongs to the planet it was opened on.
            StartHome();
            ReopenSite(order,order.Planet);
        }
        // Progress belongs to a planet. The same plan starts its own list here,
        // while the copies of a repeated sheet count for the whole save.
        // False when nothing is left to build here.
        bool MoveJob(SiteOrder order){
            var old=order.Owner;
            if(old==null||old.World==Location()&&old==job)return true;
            job=new Job{Spec=old.Spec,Pages=old.Pages,Copies=old.Copies,Key=old.Key,World=Location(),Inventory=old.Inventory,Session=SessionRef()};
            LoadProgress();
            stagePage=job.Page;order.Owner=job;
            var pages=job.Pages.Layouts.Pages;
            var left=SheetsLeft.Of(job.Total,job.Done,ref order.Again);
            if(left.Length==0)return false;
            order.Plans.Clear();order.Numbers.Clear();
            foreach(int i in left){order.Plans.Add(CheckCopy(pages[i%pages.Count]));order.Numbers.Add(i);}
            return true;
        }

        void SiteView(){
            Section("选位置");
            if(board==null){Center(body,"这次选址已经结束，请从图纸页重新打开。",24,250,856+Wider,40,15,Mute);return;}
            var order=board.Order;var plan=order.Plans[0];
            Title(body,order.Name,24,66,300,30,18);
            Label(body,plan.dragBoxSize_x+" × "+plan.dragBoxSize_y+" 格  ·  "+plan.buildings.Length+" 件"+
                (order.Plans.Count>1?"  ·  第 1 张，共 "+order.Plans.Count+" 张":""),24,94,300,22,13,Mute);
            if(board.Local)SitePicks();else SiteVeins();
            SiteMap(Round(body,340,66,540+Wider,498+Taller,Ink,9));
        }
        void SitePicks(){
            string wait=board.Reading!=null?"正在看这颗星球的地形…":board.Picks==null?"正在找能放的地方…":"";
            var list=board.All.ToArray();
            if(list.Length==0)Center(body,wait!=""?wait:"这颗星球上没有放得下的空地。可以换颗星球，或把图纸改小。",24,220,300,70,14,wait!=""?Ice:Gold);
            for(int i=0;i<list.Length;i++){
                int index=i;var v=list[i].Option;bool on=i==board.Chosen;
                var row=Round(body,24,124+63*i,300,58,on?Selected:Panel,7);
                Center(Round(row,10,17,24,24,on?Gold:C(0xe3ffff),11),(i+1).ToString(),0,0,24,23,14,Ink,true);
                double lat=Math.Asin(Mathf.Clamp(v.Center.normalized.y,-1,1))*180/Math.PI;
                Title(row,Whereabouts(v.Center),44,5,158,26,15);
                Right(row,(lat<0?"南":"北")+"纬 "+Math.Round(Math.Abs(lat))+"°",200,5,90,26,13,Mute);
                float gap=list[i].Gap;
                string grid=float.IsNaN(gap)?"":float.IsInfinity(gap)?"  ·  还没有电网":gap<=0?"  ·  能接上电网":"  ·  离电网 "+Math.Ceiling(gap)+" 米";
                Label(row,(v.Wet==0?"不用铺地基":"约 "+v.Wet+" 格要铺地基")+grid,44,30,248,22,12,v.Wet==0?Mute:Gold);
                ActionOn(row,()=>{
                    if(board==null)return;
                    siteCamera.Turn(v.Center.normalized);ChoosePick(index);
                });
            }
            bool free=PasteBlock(new Entry{Count=board.Order.Parts})=="";
            HintOn(ButtonAt(body,"自己选位置",24,522+Taller,146,42,free?(Action)PlaceByHand:null,free?0:4,14),HandTip);
            HintOn(ButtonAt(body,"重新找",178,522+Taller,146,42,wait==""?(Action)(()=>ShowPlanet(board.Planet)):null,wait==""?0:4,14),"从你现在站的地方重新找一遍");
        }
        void PlaceByHand(){
            var o=board.Order;
            PasteByHand(o.Plans[0],o.Shelves,o.Owner,o.Numbers.Count>0?o.Numbers[0]:-1,o);
        }
        void SiteVeins(){
            Label(body,"人在这颗星球上才能看地形。先看矿脉和已有的工厂，落地以后接着选位置。",24,122,300,44,13,Ice,TextAnchor.UpperLeft,false,true);
            var ores=board.Marks.Ores.GroupBy(v=>v.Type).OrderBy(g=>g.Key).ToArray();
            if(ores.Length==0){
                Center(body,board.Reading!=null?"正在读取…":board.Explored?"这颗星球没有矿脉。":board.Scanned?"宇宙探索的等级还不够，看不到这颗星球的矿脉。":"还没有探明这颗星球，看不到矿脉。在星图里点开它，探明以后再来看。",24,230,300,70,14,Mute);
                return;
            }
            Rows(body,"site-ores",24,176,300,388+Taller,ores.Length,35,(slot,i)=>{
                var g=ores[i];var row=Round(slot,0,0,slot.rect.width,31,Panel,6);
                Round(row,10,11,9,9,GlobeMarks.Tone(g.Key),3);
                Icon(row,LDB.veins.Select((int)g.Key).MiningItem,27,5,21);
                Label(row,VeinName(g.Key),56,0,130,31,13,Ice);
                Right(row,g.Count()+" 处",186,0,slot.rect.width-196,31,13,Mute);
            });
        }
        void SiteMap(RectTransform panel){
            var here=PlanetOf(board.Planet);
            Selector(panel,12,9,250,33,here==null?"选星球":here.displayName,()=>SitePlanets().Select(p=>{
                int id=p.id;
                string note=id==LocalId?"你在这里":p.factory!=null?"有工厂":!ResourceSurveyLive.Visible(false,false,p.scanned,GameMain.history.universeObserveLevel)?"没探明":"";
                return new MenuEntry(p.displayName,()=>ShowPlanet(id),id==board.Planet,0,note);
            }).ToList(),0,300);
            var globe=Box(panel,"Globe",4,48,532+Wider,326+Taller).gameObject.AddComponent<SiteGlobe>();
            globe.View=siteCamera;globe.Marks=board.Marks;
            if(board.Local)globe.Player=GameMain.mainPlayer.position.normalized;
            globe.Pick=(way,spot,vein)=>{
                try{ClickGlobe(way,spot,vein);}
                catch(Exception ex){Logger.LogWarning(ex);Alert("这一步没有完成  "+ex.Message);}
            };
            ButtonAt(panel,"+",494+Wider,53,33,32,()=>globe.Scale(1.4f),0,17);
            ButtonAt(panel,"−",494+Wider,90,33,32,()=>globe.Scale(1/1.4f),0,17);
            string[] names={"矿脉","工厂和超市","电网","能放的空地"};
            var tones=new[]{GlobeMarks.Tone(EVeinType.Copper),Teal,GlobeMarks.Wire,GlobeMarks.Dry};
            for(int i=0;i<4;i++){
                int layer=i;bool on=siteLayers[i],there=i<3||board.Local;
                var chip=Round(panel,12+Wider/2+130*i,380+Taller,126,31,on&&there?Selected:C(0x203650,.35f),6);
                Round(chip,11,11,9,9,on&&there?tones[i]:Ghost,3);
                Label(chip,names[i],27,0,95,30,13,there?on?Ice:Mute:Ghost);
                if(there)ActionOn(chip,()=>{siteLayers[layer]=!siteLayers[layer];Dirty();});
            }
            var pick=board.Current;
            string tip=board.Info!=""?board.Info:board.Clicks.Waiting?"正在找离那里最近的空地…":!board.Local?"点矿脉看是什么矿，拖动可以转，滚轮缩放":
                "点哪里，就在离那里最近的空地上放。拖动可以转，滚轮缩放";
            Center(panel,tip,12,415+Taller,516+Wider,26,13,board.Info!=""?Ice:Mute);
            if(!board.Local){
                bool local=board.Planet==LocalId;
                ButtonAt(panel,local?"正在降落…":"去这颗星球，落地以后接着选",12+Wider/2,444+Taller,516,42,local?(Action)null:TravelToSite,local?4:2,16);
            }else ButtonAt(panel,pick!=null&&pick.Option.Wet>0?"建在这里，先看要铺多少地基":"建在这里",12+Wider/2,444+Taller,516,42,pick==null||board.Clicks.Waiting?(Action)null:BuildChosen,pick==null||board.Clicks.Waiting?4:2,16);
        }
    }
}
