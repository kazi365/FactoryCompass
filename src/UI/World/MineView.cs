using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    // "矿区规划": choose a field, see where the machines would stand and what
    // they bring, and build them. Only for the planet the player stands on.
    public sealed partial class Assistant {
        internal sealed class MineRow {
            internal int Group,Count,Open;
            internal EVeinType Type;
            internal Vector3 At;
            internal long Amount;
            internal float Distance;
        }
        // Everything the worker needs, read on the main thread before.
        sealed class MineTask {
            internal MineRow Row;
            internal MineGround Ground;
            internal MineModel Machine,Pole;
            internal string Name,Version;
            internal double Speed,Cost;
            internal bool Endless;
            // Only for miners that need a belt. The page shows these and not
            // what has been unlocked since.
            internal MineWish Wish;
            internal int Side;
            internal string Why="";
            internal readonly List<MinePlan> Plans=new List<MinePlan>();
            internal readonly List<MineSketch> Sketches=new List<MineSketch>();
            internal int Enough;
            internal Exception Failure;
            internal volatile bool Stop;
            volatile bool ready;
            internal bool Ready {get{return ready;}}
            internal void Run(object state){
                try{
                    Ground.Index();
                    var search=new MineSearch(Ground,Machine,Row.Group,Row.Type,Wish);
                    foreach(var poses in search.Run(()=>Stop)){
                        if(Stop)break;
                        var plan=search.Plan(poses,Speed,Cost,Endless);
                        MinePower.Join(Ground,plan,Machine,Pole,()=>Stop);
                        search.Draw(plan,Pole,Name,Version);
                        var sketch=MineSketch.Of(Ground,plan,Machine,Pole,Row.Group);
                        Plans.Add(plan);Sketches.Add(sketch);
                    }
                    Enough=search.Enough;Side=search.Side;Why=search.Why;
                }catch(Exception ex){Failure=ex;}
                ready=true;
            }
        }
        sealed class MineBoard {
            internal WeakReference Session;
            internal int Planet,Chosen=-1,Plan=-1;
            internal bool Fresh;
            internal List<MineRow> Rows;
            internal IEnumerator<int> Reading;
            internal MineTask Task;
            internal bool Done {get{return Task!=null&&Plan>=0;}}
            internal MinePlan Current {get{return Done&&Plan<Task.Plans.Count?Task.Plans[Plan]:null;}}
        }
        MineBoard mine;
        // Parts the game would not have, until the page is opened anew.
        readonly List<KeyValuePair<Vector3,Vector3>> mineRefused=new List<KeyValuePair<Vector3,Vector3>>();
        EVeinType mineKind;
        // What the player picked for miners with belts. Below zero: the best
        // side, and the fastest belt there is.
        bool mineSmall;
        int mineSide=-1,mineBelt=-1;
        static readonly string[] MineSides={"北","东","南","西"};
        static readonly Dictionary<int,MineModel> mineModels=new Dictionary<int,MineModel>();
        static MineModel MineBody(int model){
            MineModel m;
            if(!mineModels.TryGetValue(model,out m))mineModels[model]=m=MineModel.Of(0,model,BodyModel(model));
            return m;
        }
        static MineModel MineItem(int id){
            var item=LDB.items.Select(id);
            return item==null?null:MineModel.Of(id,item.ModelIndex,item.prefabDesc);
        }
        // Without a choice between two the unlocked one is taken, and the
        // ordinary one while neither is.
        bool SmallMiner(){return !World.Item(GameIds.LargeMiner)||mineSmall&&World.Item(GameIds.MiningMachine);}
        int MinerFor(EVeinType type){return type==EVeinType.Oil?GameIds.OilExtractor:SmallMiner()?GameIds.MiningMachine:GameIds.LargeMiner;}
        static int[] MineBelts(){return Stock.Belts.Where(World.Item).ToArray();}
        int MineBelt(){
            var open=MineBelts();
            return open.Contains(mineBelt)?mineBelt:open.LastOrDefault();
        }

        void OpenMine(int group=-1){
            if(building!=null||undoing!=null){Alert("上一次建造还没有结束，请稍等。");return;}
            if(!World.Playing||!OnGround(LocalId)){Alert("先降落到一颗有矿的星球，再来规划。");return;}
            CloseMine();
            if(group<0)mineRefused.Clear();
            mine=new MineBoard{Session=SessionRef(),Planet=LocalId,Chosen=group};
            mine.Reading=ReadFields(mine,GameMain.localPlanet).GetEnumerator();
            Go(Page.Mine);Dirty();
        }
        void CloseMine(){
            if(mine==null)return;
            if(mine.Reading!=null)mine.Reading.Dispose();
            if(mine.Task!=null)mine.Task.Stop=true;
            mine=null;
        }
        // Main thread, in steps. A field that is worked in part still counts
        // with the veins nobody works on.
        static IEnumerable<int> ReadFields(MineBoard b,PlanetData planet){
            var f=planet.factory;
            var open=new Dictionary<int,int>();
            for(int i=1;i<Math.Min(f.veinCursor,f.veinPool.Length);i++){
                if((i&63)==0)yield return 0;
                var v=f.veinPool[i];
                if(v.id!=i||v.minerCount>0||v.amount<=0)continue;
                int n;open.TryGetValue(v.groupIndex,out n);open[v.groupIndex]=n+1;
            }
            var here=GameMain.mainPlayer.position;var rows=new List<MineRow>();
            var groups=f.veinGroups;
            for(int i=1;groups!=null&&i<groups.Length;i++){
                var g=groups[i];
                if(g.type==EVeinType.None||g.count<=0||g.pos.sqrMagnitude<.1f)continue;
                int free;open.TryGetValue(i,out free);
                rows.Add(new MineRow{Group=i,Type=g.type,Count=g.count,Amount=g.amount,Open=free,At=g.pos.normalized*planet.realRadius,
                    Distance=Vector3.Angle(here,g.pos)*Mathf.Deg2Rad*planet.realRadius});
            }
            b.Rows=rows.OrderBy(r=>r.Open==0).ThenBy(r=>r.Distance).ToList();
        }
        void ChooseField(int group){
            var row=mine.Rows.FirstOrDefault(r=>r.Group==group);
            if(row==null)return;
            if(mine.Reading!=null)mine.Reading.Dispose();
            if(mine.Task!=null)mine.Task.Stop=true;
            mine.Reading=null;mine.Task=null;mine.Plan=-1;mine.Chosen=group;
            if(row.Open>0&&World.Item(MinerFor(row.Type)))mine.Reading=ReadField(mine,row,GameMain.localPlanet).GetEnumerator();
            Dirty();
        }
        IEnumerable<int> ReadField(MineBoard b,MineRow row,PlanetData planet){
            var history=GameMain.history;
            var ground=new MineGround(planet.aux.mainGrid.segment,planet.realRadius,row.At);
            foreach(var step in ground.Read(planet.factory,MineBody))yield return step;
            // BuildTool_BlueprintPaste keeps the landing place clear for as long.
            if(planet.id==GameMain.galaxy.birthPlanetId&&history.SpaceCapsuleExist())ground.Capsule=planet.birthPoint;
            ground.Refused.AddRange(mineRefused);
            ground.Terrain(planet.data,DryAbove(planet));
            int belt=MineBelt();
            b.Task=new MineTask{Row=row,Wish=new MineWish{Side=mineSide,Belt=belt>0?MineItem(belt):null,Tech=history.miningSpeedScale},Ground=ground,Machine=MineItem(MinerFor(row.Type)),Pole=World.Item(GameIds.TeslaTower)?MineItem(GameIds.TeslaTower):null,
                Name=VeinName(row.Type)+"矿区",Version=GameConfig.gameVersion.ToFullString(),Speed=history.miningSpeedScale,Cost=history.miningCostRate,
                Endless=GameMain.data.gameDesc.isInfiniteResource};
        }
        void MineTick(long deadline){
            if(mine==null)return;
            if(!Here(mine.Session)||!visible||page!=Page.Mine||!OnGround(mine.Planet)){
                bool stay=visible&&page==Page.Mine;
                CloseMine();
                if(stay){StartHome();Dirty();}
                return;
            }
            if(mine.Reading!=null&&ScanBudget.Step(ref mine.Reading,deadline)){
                mine.Fresh=true;
                if(mine.Task!=null)ThreadPool.QueueUserWorkItem(mine.Task.Run);
                else{
                    var first=mine.Rows.FirstOrDefault(r=>r.Group==mine.Chosen)??MineRows().FirstOrDefault(r=>r.Open>0);
                    if(first!=null)ChooseField(first.Group);
                }
            }
            if(mine.Task!=null&&mine.Plan<0&&mine.Task.Ready){
                if(mine.Task.Failure!=null)Logger.LogWarning("Mining field: "+mine.Task.Failure);
                mine.Plan=Math.Max(0,Math.Min(mine.Task.Plans.Count,mine.Task.Enough)-1);mine.Fresh=true;
            }
            if(!mine.Fresh||flyout||Input.GetMouseButton(0))return;
            mine.Fresh=false;Dirty();
        }
        MineRow[] MineRows(){
            return mine.Rows==null?new MineRow[0]:mine.Rows.Where(r=>mineKind==EVeinType.None||r.Type==mineKind).ToArray();
        }
        void BuildMine(){
            var plan=mine==null?null:mine.Current;
            if(plan==null)return;
            string reason=PasteBlock(new Entry{Count=plan.Sheet.buildings.Length});
            if(reason!=""){Alert(reason);return;}
            var order=OrderOf(mine.Task.Name,new List<BlueprintData>{plan.Sheet},null,null,null,false);
            order.Field=mine.Chosen;order.Planet=mine.Planet;order.Foundations=plan.Knots.Count>0;
            CloseMine();
            StartRun(order,new SiteOption{Pos=plan.Pos,Center=plan.Center});
        }
        // Back after the game has said no. The next plan keeps away from the
        // parts it did not accept.
        void ReopenMine(SiteOrder order,List<KeyValuePair<Vector3,Vector3>> refused){
            bool same=Here(order.Session)&&LocalId==order.Planet;
            if(!visible){StartHome();Show();}
            if(!same){OpenMine();return;}
            OpenMine(order.Field);
            mineRefused.AddRange(refused);
        }

        static string MineTime(MinePlan p){
            if(double.IsNaN(p.Reserve))return "越采越慢";
            if(double.IsInfinity(p.Reserve))return "采不完";
            double hours=p.Reserve/Math.Max(1e-6,p.Rate)/60;
            return hours<1?"不到 1 小时":hours<1000?"约 "+Math.Round(hours)+" 小时":"1000 小时以上";
        }
        string MineGrid(MinePlan p){
            if(p.Powered)return p.Poles.Count==0?"已经在电网里，不用加电线杆":"接得上现有电网";
            if(float.IsNaN(p.Gap)||mine.Task.Pole==null)return "还没解锁电力感应塔，要自己接电";
            if(float.IsInfinity(p.Gap))return "这颗星球还没有发电的电网，要自己供电";
            return p.Gap>0?"离电网还差 "+Math.Ceiling(p.Gap)+" 米，要自己接上":"有的采矿机旁边放不下电线杆，要自己补";
        }
        void MineView(){
            Section("矿区规划");
            if(mine==null){Center(body,"请从首页重新打开矿区规划。",24,250,856,40,15,Mute);return;}
            var kinds=mine.Rows==null?new EVeinType[0]:mine.Rows.Select(r=>r.Type).Distinct().OrderBy(t=>t).ToArray();
            Selector(body,24,66,300,34,mineKind==EVeinType.None?"全部矿种":VeinName(mineKind),()=>
                new[]{EVeinType.None}.Concat(kinds).Select(t=>new MenuEntry(t==EVeinType.None?"全部矿种":VeinName(t),()=>{mineKind=t;Top("mine-fields");Dirty();},
                    t==mineKind,t==EVeinType.None?0:LDB.veins.Select((int)t).MiningItem)).ToList(),0,300);
            var rows=MineRows();
            if(rows.Length==0)Center(body,mine.Rows==null?"正在读取矿区…":"这颗星球没有这种矿。",24,250,300,40,14,Mute);
            Rows(body,"mine-fields",24,108,300,456,rows.Length,57,(slot,i)=>MineField(slot,rows[i]));
            MinePanel(Round(body,340,66,540,498,Ink,9));
        }
        void MineField(RectTransform slot,MineRow r){
            bool on=r.Group==mine.Chosen,oil=r.Type==EVeinType.Oil;
            var row=Round(slot,0,0,slot.rect.width,52,on?Selected:Panel,7);
            Icon(row,LDB.veins.Select((int)r.Type).MiningItem,10,13,26);
            Title(row,VeinName(r.Type),46,3,120,26,15);
            Right(row,Math.Round(r.Distance)+" 米",166,3,row.rect.width-176,26,13,Mute);
            string count=r.Count+(oil?" 口油井":" 个矿点");
            Label(row,r.Open==0?count+"  ·  都有机器在采":r.Open<r.Count?count+"  ·  "+r.Open+" 个没人采":count,46,27,row.rect.width-56,21,12,r.Open==0?Ghost:Mute);
            int group=r.Group;
            ActionOn(row,()=>{if(mine!=null&&mine.Rows!=null)ChooseField(group);});
        }
        void MinePanel(RectTransform panel){
            var row=mine.Rows==null?null:mine.Rows.FirstOrDefault(r=>r.Group==mine.Chosen);
            var plan=mine.Current;
            if(row==null){Center(panel,mine.Rows==null?"":"在左边选一片矿。",24,200,492,40,14,Mute);return;}
            bool oil=row.Type==EVeinType.Oil,small=(mine.Task!=null?mine.Task.Machine.Item:MinerFor(row.Type))==GameIds.MiningMachine;
            Title(panel,VeinName(row.Type)+"  ·  "+Whereabouts(row.At),16,8,oil?508:330,30,17);
            if(!oil){
                MineChoice(panel,"大型",362,!small,World.Item(GameIds.LargeMiner));
                MineChoice(panel,"普通",447,small,World.Item(GameIds.MiningMachine));
            }
            if(small&&World.Item(GameIds.MiningMachine)&&row.Open>0)MineOutlet(panel,plan);
            // The settings of the belts stand to the right of the picture.
            float wide=small?346:532;
            if(plan==null){
                int id=MinerFor(row.Type);
                string why=!World.Item(id)?"要先解锁「"+World.Name(id)+"」。":row.Open==0?"这片矿已经都有机器在采。":!mine.Done?"正在排位置…":
                    mine.Task.Failure!=null?"这片矿没有算成，原因写在日志里。":mine.Task.Why!=""?mine.Task.Why:
                    oil?"油井在水里或被挡住，要先铺地基或清理旁边的建筑。":"没有放得下的位置，可以先铺地基，或拆掉旁边的建筑。";
                Center(panel,why,20,200,wide-32,60,14,mine.Task!=null&&!mine.Done?Ice:Gold);
                return;
            }
            var map=Box(panel,"Field",4,42,wide,248).gameObject.AddComponent<MineMap>();
            map.Sketch=mine.Task.Sketches[mine.Plan];map.Ore=GlobeMarks.Tone(row.Type);map.raycastTarget=false;
            Right(panel,"上面是北",wide-108,42,100,20,12,Ghost);
            MineFigure(panel,0,0,oil?"油井":"矿点",plan.Covered+" / "+plan.Free);
            MineFigure(panel,1,0,"每分钟",Math.Round(plan.Rate).ToString("N0"));
            MineFigure(panel,2,0,"能采多久",MineTime(plan));
            MineFigure(panel,1,1,"最多耗电",(plan.Work/1e6).ToString("0.##")+" MW");
            MineFigure(panel,2,1,"电线杆",plan.Poles.Count+" 根");
            var step=Round(panel,12,347,166,46,Panel,7);
            ButtonAt(step,"−",6,7,32,32,mine.Plan>0?(Action)(()=>TurnMine(-1)):null,mine.Plan>0?0:4,17);
            Center(step,plan.Miners.Count+" 台",40,0,86,46,15,Ice,true);
            bool more=mine.Plan+1<mine.Task.Plans.Count;
            ButtonAt(step,"+",128,7,32,32,more?(Action)(()=>TurnMine(1)):null,more?0:4,17);
            Label(panel,MineGrid(plan),16,398,508,20,13,plan.Powered?Mute:Gold);
            string tip=small?MineBeltTip(plan):oil?"萃取站要接传送带，把原油运走":mine.Plan>=mine.Task.Enough?"比够用的多，几台共用矿点：产量高，也采得更快":
                "采矿机自己就是物流站，行星塔需求这种矿就会来取";
            Label(panel,tip,16,418,508,20,13,small&&(plan.Blocked>=1||plan.Wet+plan.WetPoles>0)?Gold:Mute);
            string reason=PasteBlock(new Entry{Count=plan.Sheet.buildings.Length});
            ButtonAt(panel,reason==""?"建在这里":reason,12,444,516,42,reason==""?(Action)BuildMine:null,reason==""?2:4,16);
        }
        void MineChoice(RectTransform panel,string name,float x,bool on,bool open){
            ButtonAt(panel,name,x,9,81,28,open&&!on?(Action)(()=>{mineSmall=name=="普通";ChooseField(mine.Chosen);}):null,on?1:open?0:4,14);
        }
        // Which way the ore goes and on what. Whoever picks either wants to stay
        // with this miner, also when the large one was unlocked meanwhile.
        void MineOutlet(RectTransform panel,MinePlan plan){
            const float x=362,w=166;
            Label(panel,"从哪一侧送出",x,46,w,20,12,Mute);
            var sides=new[]{-1,0,1,2,3};
            Func<int,string> name=s=>s<0?"自动选":MineSides[s]+"侧";
            Selector(panel,x,67,w,34,mineSide<0&&plan!=null?"自动选："+MineSides[mine.Task.Side]+"侧":name(mineSide),()=>
                sides.Select(s=>new MenuEntry(name(s),()=>{mineSide=s;mineSmall=true;ChooseField(mine.Chosen);},s==mineSide)).ToList(),0,w);
            int belt=mine.Task==null?MineBelt():mine.Task.Wish.Belt==null?0:mine.Task.Wish.Belt.Item;
            Label(panel,"用哪种传送带",x,109,w,20,12,Mute);
            if(belt>0)Selector(panel,x,130,w,34,World.Name(belt),()=>
                MineBelts().Select(b=>new MenuEntry(World.Name(b),()=>{mineBelt=b;mineSmall=true;ChooseField(mine.Chosen);},b==belt,b)).ToList(),belt,w);
            if(plan==null)return;
            var lanes=Round(panel,x,180,w,46,Panel,7);
            Label(lanes,"传送带",10,0,60,46,12,Mute);
            Right(lanes,plan.Lanes.Count+" 条",66,0,92,46,15,Ice,true);
            var length=Round(panel,x,231,w,46,Panel,7);
            Label(length,"一共长",10,0,60,46,12,Mute);
            Right(length,Math.Ceiling(plan.Length)+" 米",66,0,92,46,15,Ice,true);
        }
        string MineBeltTip(MinePlan plan){
            string wet=plan.Wet+plan.WetPoles==0?"":(plan.Wet>0?plan.Wet+" 台采矿机":"")+(plan.Wet>0&&plan.WetPoles>0?"、":"")+(plan.WetPoles>0?plan.WetPoles+" 根电线杆":"")+"要铺地基";
            if(plan.Blocked>=1)return "传送带每分钟运不完 "+Math.Round(plan.Blocked).ToString("N0")+" 个"+(wet==""?"，堵在采矿机里":"  ·  "+wet);
            if(wet!="")return wet+(plan.Wet>0?"，图上是黄边的采矿机":"")+"。建之前会先报要多少地基";
            return mine.Plan>=mine.Task.Enough?"比够用的多，几台共用矿点：产量高，也采得更快":
                "矿石从"+MineSides[mine.Task.Side]+"侧的带子尽头出来，接着往下铺就行";
        }
        void TurnMine(int way){
            if(mine==null||!mine.Done)return;
            mine.Plan=Math.Max(0,Math.Min(mine.Task.Plans.Count-1,mine.Plan+way));Dirty();
        }
        void MineFigure(RectTransform panel,int column,int line,string name,string value){
            var cell=Round(panel,12+175*column,296+51*line,166,46,Panel,7);
            Label(cell,name,10,0,60,46,12,Mute);
            Right(cell,value,66,0,92,46,15,Ice,true);
        }
    }
}
