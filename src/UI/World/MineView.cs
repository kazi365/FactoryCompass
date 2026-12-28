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
            // The plan the player looks at, by its number of machines.
            internal int Pick;
            internal MinePlan Plan {get{return Pick<Plans.Count?Plans[Pick]:null;}}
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
                    Pick=Math.Max(0,Math.Min(Plans.Count,Enough)-1);
                }catch(Exception ex){Failure=ex;}
                ready=true;
            }
        }
        sealed class MineBoard {
            internal WeakReference Session;
            internal int Planet,Chosen=-1;
            // Go: build the ticked fields as soon as the last plan is there.
            internal bool Fresh,Go;
            internal List<MineRow> Rows;
            internal IEnumerator<int> Listing;
            internal MineWork Work;
            // The plan of a field that is looked at without a tick. A ticked
            // one keeps its plan in its entry, so what is shown is built.
            internal MineTask Loose;
            internal readonly List<MineEntry> Entries=new List<MineEntry>();
            internal MineEntry Entry {get{return Entries.FirstOrDefault(e=>e.Row.Group==Chosen);}}
            internal MineTask Task {get{var e=Entry;return e!=null?e.Task:Loose;}}
            internal bool Done {get{var t=Task;return t!=null&&t.Ready;}}
            internal MinePlan Current {get{return Done?Task.Plan:null;}}
        }
        MineBoard mine;
        // Parts the game would not have, until the page is opened anew.
        readonly List<KeyValuePair<Vector3,Vector3>> mineRefused=new List<KeyValuePair<Vector3,Vector3>>();
        int mineAt=-1;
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

        void OpenMine(){OpenMine(-1,false);}
        void OpenMine(int group,bool again){
            // The page says why there is nothing to plan, and starts by itself.
            if(!MineOpens()){CloseMine();Go(Page.Mine);Dirty();return;}
            CloseMine();
            if(!again)mineRefused.Clear();
            StartMine(group);Go(Page.Mine);Dirty();
        }
        void StartMine(int group){
            mine=new MineBoard{Session=SessionRef(),Planet=LocalId,Chosen=group<0?mineAt:group};
            mine.Listing=ReadFields(mine,GameMain.localPlanet).GetEnumerator();
        }
        bool MineOpens(){return World.Playing&&building==null&&undoing==null&&OnGround(LocalId);}
        void CloseMine(){
            if(mine==null)return;
            if(mine.Listing!=null)mine.Listing.Dispose();
            HaltMine(e=>true);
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
            if(mine.Chosen==group||mine.Rows.All(r=>r.Group!=group))return;
            HaltMine(e=>e==null);
            mine.Loose=null;mine.Chosen=mineAt=group;
            Dirty();
        }
        IEnumerable<int> ReadField(MineWork work,MineRow row,PlanetData planet,MineTask[] before){
            var history=GameMain.history;
            var ground=new MineGround(planet.aux.mainGrid.segment,planet.realRadius,row.At);
            foreach(var t in before)if(t.Plan!=null)ground.Reserve(t.Plan,t.Machine,t.Pole);
            foreach(var step in ground.Read(planet.factory,MineBody))yield return step;
            // BuildTool_BlueprintPaste keeps the landing place clear for as long.
            if(planet.id==GameMain.galaxy.birthPlanetId&&history.SpaceCapsuleExist())ground.Capsule=planet.birthPoint;
            ground.Refused.AddRange(mineRefused);
            ground.Terrain(planet.data,DryAbove(planet));
            int belt=MineBelt();
            work.Task=new MineTask{Row=row,Wish=new MineWish{Side=mineSide,Belt=belt>0?MineItem(belt):null,Tech=history.miningSpeedScale},Ground=ground,Machine=MineItem(MinerFor(row.Type)),Pole=World.Item(GameIds.TeslaTower)?MineItem(GameIds.TeslaTower):null,
                Name=VeinName(row.Type)+"矿区",Version=GameConfig.gameVersion.ToFullString(),Speed=history.miningSpeedScale,Cost=history.miningCostRate,
                Endless=GameMain.data.gameDesc.isInfiniteResource};
        }
        void MineTick(long deadline){
            if(mine==null){
                if(visible&&page==Page.Mine&&MineOpens()){StartMine(-1);Dirty();}
                return;
            }
            if(!Here(mine.Session)||!visible||page!=Page.Mine||!OnGround(mine.Planet)){
                bool stay=visible&&page==Page.Mine;
                CloseMine();
                if(stay){StartHome();Dirty();}
                return;
            }
            if(mine.Listing!=null){
                if(!ScanBudget.Step(ref mine.Listing,deadline))return;
                mine.Fresh=true;RestoreTicks(mine);
                if(mine.Rows.All(r=>r.Group!=mine.Chosen)){
                    var first=MineRows().FirstOrDefault(r=>r.Open>0);
                    mine.Chosen=first==null?-1:first.Group;
                }
            }
            StartMineWork();
            var work=mine.Work;
            if(work!=null&&work.Reading!=null&&ScanBudget.Step(ref work.Reading,deadline))ThreadPool.QueueUserWorkItem(work.Task.Run);
            if(work!=null&&work.Reading==null&&work.Task.Ready){
                if(work.Task.Failure!=null)Logger.LogWarning("Mining field: "+work.Task.Failure);
                if(work.For!=null)work.For.Task=work.Task;else mine.Loose=work.Task;
                mine.Work=null;mine.Fresh=true;
                if(mine.Go&&mine.Entries.All(e=>e.Task!=null)){BuildTicked();if(mine==null)return;}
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
            BuildFields(new List<MineTask>{mine.Task},false);
        }
        // Back after the game has said no. The next plan keeps away from the
        // parts it did not accept.
        void ReopenMine(SiteOrder order,List<KeyValuePair<Vector3,Vector3>> refused){
            bool same=Here(order.Session)&&LocalId==order.Planet;
            if(!visible){StartHome();Show();}
            if(!same){OpenMine();return;}
            OpenMine(order.Failed.Count>0?order.Failed[0].Key:order.Fields[0],true);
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
        string MineWhy(MineTask t){
            return t.Failure!=null?"这片矿没有算成，原因写在日志里。":t.Why!=""?t.Why:
                t.Row.Type==EVeinType.Oil?"油井在水里或被挡住，要先铺地基或清理旁边的建筑。":"没有放得下的位置，可以先铺地基，或拆掉旁边的建筑。";
        }
        void MineView(){
            Section("矿区规划");
            const int list=344,side=312;
            int high=CalcH-66-20,middle=WorkWidth-48-list-side-28;
            if(mine==null){
                Center(body,building!=null||undoing!=null?"上一次建造还没有结束，请稍等。":World.Playing?"先降落到一颗有矿的星球，再来规划。":"进入存档，站到一颗有矿的星球上再来规划。",24,250,WorkWidth-48,40,15,Mute);return;
            }
            var kinds=mine.Rows==null?new EVeinType[0]:mine.Rows.Select(r=>r.Type).Distinct().OrderBy(t=>t).ToArray();
            Selector(body,24,66,list-96,34,mineKind==EVeinType.None?"全部矿种":VeinName(mineKind),()=>
                new[]{EVeinType.None}.Concat(kinds).Select(t=>new MenuEntry(t==EVeinType.None?"全部矿种":VeinName(t),()=>{mineKind=t;Top("mine-fields");Dirty();},
                    t==mineKind,t==EVeinType.None?0:LDB.veins.Select((int)t).MiningItem)).ToList(),0,list-96);
            var rows=MineRows();var open=rows.Where(Minable).ToArray();
            bool all=open.Length>0&&open.All(r=>mine.Entries.Any(e=>e.Row==r));
            ButtonAt(body,all?"全不选":"全选",24+list-88,66,88,34,open.Length>0?(Action)TickAll:null,open.Length>0?0:4,13);
            if(rows.Length==0)Center(body,mine.Rows==null?"正在读取矿区…":"这颗星球没有这种矿。",24,250,list,40,14,Mute);
            Rows(body,"mine-fields",24,108,list,high-42,rows.Length,57,(slot,i)=>MineField(slot,rows[i]));
            MinePanel(Round(body,24+list+14,66,middle,high,Ink,9),middle,high);
            MineBasket(Round(body,WorkWidth-24-side,66,side,high,Ink,9),side,high);
        }
        void MineBox(RectTransform row,MineRow r,bool ticked){
            var box=Border(row,11,17,20,20,ticked?Teal:Ink,ticked?Teal:C(0x4d6d88),4);
            if(ticked)Tick(box,9,9,Ink);
            var hit=Box(row,"Tick",0,0,42,52);Fill(hit,Color.clear,true);
            ActionOn(hit,()=>{if(mine!=null&&mine.Rows!=null)TickField(r);});
        }
        void MineField(RectTransform slot,MineRow r){
            bool on=r.Group==mine.Chosen,oil=r.Type==EVeinType.Oil;
            var row=Round(slot,0,0,slot.rect.width,52,on?Selected:Panel,7);
            bool can=Minable(r);
            Icon(row,LDB.veins.Select((int)r.Type).MiningItem,44,13,26);
            Title(row,VeinName(r.Type),80,3,120,26,15);
            Right(row,Math.Round(r.Distance)+" 米",166,3,row.rect.width-176,26,13,Mute);
            string count=r.Count+(oil?" 口油井":" 个矿点");
            Label(row,r.Open==0?count+"  ·  都有机器在采":r.Open<r.Count?count+"  ·  "+r.Open+" 个没人采":count,80,27,row.rect.width-90,21,12,r.Open==0?Ghost:Mute);
            int group=r.Group;
            ActionOn(row,()=>{if(mine!=null&&mine.Rows!=null)ChooseField(group);});
            if(can)MineBox(row,r,mine.Entries.Any(e=>e.Row==r));
        }
        void MinePanel(RectTransform panel,float pw,float ph){
            var row=mine.Rows==null?null:mine.Rows.FirstOrDefault(r=>r.Group==mine.Chosen);
            var plan=mine.Current;
            if(row==null){Center(panel,mine.Rows==null?"":"在左边选一片矿。",24,200,pw-48,40,14,Mute);return;}
            bool oil=row.Type==EVeinType.Oil,small=(mine.Task!=null?mine.Task.Machine.Item:MinerFor(row.Type))==GameIds.MiningMachine;
            Title(panel,VeinName(row.Type)+"  ·  "+Whereabouts(row.At),16,8,oil?pw-32:pw-210,30,17);
            if(!oil){
                MineChoice(panel,"大型",pw-178,!small,World.Item(GameIds.LargeMiner));
                MineChoice(panel,"普通",pw-93,small,World.Item(GameIds.MiningMachine));
            }
            if(small&&World.Item(GameIds.MiningMachine)&&row.Open>0)MineOutlet(panel,plan,pw-178);
            // The settings of the belts stand to the right of the picture.
            float wide=small?pw-194:pw-8,tall=ph-250;
            if(plan==null){
                int id=MinerFor(row.Type);
                string why=!World.Item(id)?"要先解锁「"+World.Name(id)+"」。":row.Open==0?"这片矿已经都有机器在采。":!mine.Done?"正在排位置…":MineWhy(mine.Task);
                Center(panel,why,20,200,wide-32,60,14,Minable(row)&&!mine.Done?Ice:Gold);
                return;
            }
            var map=Box(panel,"Field",4,42,wide,tall).gameObject.AddComponent<MineMap>();
            map.Sketch=mine.Task.Sketches[mine.Task.Pick];map.Ore=GlobeMarks.Tone(row.Type);map.raycastTarget=false;
            Right(panel,"上面是北",wide-108,42,100,20,12,Ghost);
            float cell=(pw-24-18)/3,top=ph-202;
            Action<int,int,string,string> figure=(column,line,name,value)=>MineFigure(panel,12+(cell+9)*column,top+51*line,cell,name,value);
            figure(0,0,oil?"油井":"矿点",plan.Covered+" / "+plan.Free);
            figure(1,0,"每分钟",Math.Round(plan.Rate).ToString("N0"));
            figure(2,0,"能采多久",MineTime(plan));
            figure(1,1,"最多耗电",(plan.Work/1e6).ToString("0.##")+" MW");
            figure(2,1,"电线杆",plan.Poles.Count+" 根");
            var step=Round(panel,12,top+51,cell,46,Panel,7);int pick=mine.Task.Pick;
            ButtonAt(step,"−",6,7,32,32,pick>0?(Action)(()=>TurnMine(-1)):null,pick>0?0:4,17);
            Center(step,plan.Miners.Count+" 台",40,0,cell-80,46,15,Ice,true);
            bool more=pick+1<mine.Task.Plans.Count;
            ButtonAt(step,"+",cell-38,7,32,32,more?(Action)(()=>TurnMine(1)):null,more?0:4,17);
            Label(panel,MineGrid(plan),16,top+102,pw-32,20,13,plan.Powered?Mute:Gold);
            string tip=small?MineBeltTip(plan):oil?"萃取站要接传送带，把原油运走":pick>=mine.Task.Enough?"比够用的多，几台共用矿点：产量高，也采得更快":
                "采矿机自己就是物流站，行星塔需求这种矿就会来取";
            Label(panel,tip,16,top+122,pw-32,20,13,small&&(plan.Blocked>=1||plan.Wet+plan.WetPoles>0)?Gold:Mute);
            string reason=PasteBlock(new Entry{Count=plan.Sheet.buildings.Length});
            // With ticks on the list the button beside it leads.
            bool lead=mine.Entries.Count==0;
            // The poles of this plan may end at a field that was ticked before.
            bool leans=FieldsBefore(Math.Max(0,mine.Entries.IndexOf(mine.Entry))).Length>0,can=reason==""&&!leans;
            var only=ButtonAt(panel,reason!=""?reason:lead?"建在这里":"只建这一片",12,ph-52,pw-24,40,can?(Action)BuildMine:null,!can?4:lead?2:0,lead?16:14);
            if(leans&&reason=="")HintOn(only,"这片按前面勾选的已经建好来排，电线可能接在它们上面。点右边一起部署，或者先取消前面的勾选");
        }
        void MineChoice(RectTransform panel,string name,float x,bool on,bool open){
            ButtonAt(panel,name,x,9,81,28,open&&!on?(Action)(()=>{mineSmall=name=="普通";ReplanMine();}):null,on?1:open?0:4,14);
        }
        // Which way the ore goes and on what. Whoever picks either wants to stay
        // with this miner, also when the large one was unlocked meanwhile.
        void MineOutlet(RectTransform panel,MinePlan plan,float x){
            const float w=166;
            Label(panel,"从哪一侧送出",x,46,w,20,12,Mute);
            var sides=new[]{-1,0,1,2,3};
            Func<int,string> name=s=>s<0?"自动选":MineSides[s]+"侧";
            Selector(panel,x,67,w,34,mineSide<0&&plan!=null?"自动选："+MineSides[mine.Task.Side]+"侧":name(mineSide),()=>
                sides.Select(s=>new MenuEntry(name(s),()=>{mineSide=s;mineSmall=true;ReplanMine();},s==mineSide)).ToList(),0,w);
            int belt=mine.Task==null?MineBelt():mine.Task.Wish.Belt==null?0:mine.Task.Wish.Belt.Item;
            Label(panel,"用哪种传送带",x,109,w,20,12,Mute);
            if(belt>0)Selector(panel,x,130,w,34,World.Name(belt),()=>
                MineBelts().Select(b=>new MenuEntry(World.Name(b),()=>{mineBelt=b;mineSmall=true;ReplanMine();},b==belt,b)).ToList(),belt,w);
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
            return mine.Task.Pick>=mine.Task.Enough?"比够用的多，几台共用矿点：产量高，也采得更快":
                "矿石从"+MineSides[mine.Task.Side]+"侧的带子尽头出来，接着往下铺就行";
        }
        void TurnMine(int way){
            if(mine==null||!mine.Done)return;
            var task=mine.Task;var entry=mine.Entry;mine.Go=false;
            task.Pick=Math.Max(0,Math.Min(task.Plans.Count-1,task.Pick+way));
            if(entry!=null)ReplanAfter(mine.Entries.IndexOf(entry)+1);
            Dirty();
        }
        void MineFigure(RectTransform panel,float x,float y,float w,string name,string value){
            var cell=Round(panel,x,y,w,46,Panel,7);
            Label(cell,name,10,0,60,46,12,Mute);
            Right(cell,value,66,0,w-74,46,15,Ice,true);
        }
    }
}
