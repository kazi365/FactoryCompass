using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using BepInEx.Configuration;
using UnityEngine;

namespace FactoryCompass {
    // "矿区规划": choose a field, see where the machines would stand and what
    // they bring, and build them. Only for the planet the player stands on.
    public sealed partial class Assistant {
        internal sealed class MineRow {
            internal int Group,Count,Open,Fields;
            internal EVeinType Type;
            internal Vector3 At;
            internal long Amount;
            internal float Distance;
        }
        // Everything the worker needs, read on the main thread before.
        sealed class MineTask {
            internal MineRow Row;
            internal MineGround Ground;
            internal MineModel Machine;
            // Null when the player brings the power, the wide one also without the technology.
            internal MineModel Pole,Far;
            internal string Name,Version;
            internal double Speed,Cost;
            internal bool Endless;
            // Only for miners that need a belt. The page shows these and not
            // what has been unlocked since.
            internal MineWish Wish;
            internal int Side,Limit;
            internal string Why="";
            internal MinePlan Plan {get;private set;}
            internal MineSketch Sketch;
            internal Exception Failure;
            internal volatile bool Stop;
            volatile bool ready;
            internal bool Ready {get{return ready;}}
            // The same wishes on other ground.
            internal MineTask On(MineGround ground){
                return new MineTask{Row=Row,Ground=ground,Machine=Machine,Pole=Pole,Far=Far,Name=Name,Version=Version,Speed=Speed,Cost=Cost,Endless=Endless,Wish=Wish,Limit=Limit};
            }
            internal void Run(object state){
                try{
                    Ground.Index();
                    var search=new MineSearch(Ground,Machine,Row.Group,Row.Type,Wish);
                    var candidates=search.Run(()=>Stop).Select(p=>search.Plan(p,Speed,Cost,Endless));
                    Action<MinePlan> wire=p=>MinePower.Join(Ground,p,Machine,Pole,()=>Stop,Far);
                    Plan=MineSearch.SelectPlan(candidates,Limit,Pole==null?null:wire,()=>Stop,Wish.Full);
                    if(Plan!=null&&Pole==null)wire(Plan);
                    Side=search.Side;Why=search.Why;
                    if(!Stop&&Plan!=null){
                        search.Draw(Plan,Pole,Name,Version,Far);
                        Sketch=MineSketch.Of(Ground,Plan,Machine,Pole,Row.Group,Far);
                    }
                }catch(Exception ex){Failure=ex;Plan=null;}
                ready=true;
            }
        }
        sealed class MineBoard {
            internal WeakReference Session;
            internal int Planet,Chosen=-1;
            // Go: build the ticked fields as soon as the last plan is there.
            internal bool Fresh,Go;
            internal List<MineRow> Rows;
            internal readonly HashSet<EVeinType> Expanded=new HashSet<EVeinType>();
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

        // Large miners have no ring: one of them reaches most of a field.
        enum MineAim {Few,Ring,Most}
        enum LargeAim {Few,Most}
        ConfigEntry<MineAim> mineAim;
        ConfigEntry<LargeAim> largeMineAim;
        ConfigEntry<bool> minePower;
        void InitMine(){
            // Keep the existing key for ordinary miners when upgrading.
            mineAim=Config.Bind("Mining","Miners",MineAim.Ring,"普通采矿机排法：Few 最少台数，Ring 围一圈、优先每台 6～8 点，低于 4 点时提示，Most 产量最大");
            largeMineAim=Config.Bind("Mining","LargeMiners",LargeAim.Few,"大型采矿机排法：Few 最少台数，Most 产量最大");
            minePower=Config.Bind("Mining","Power",false,"矿区规划自动放电塔并接到最近的电网");
        }
        MineAim AimFor(bool small){
            if(small)return mineAim.Value;
            return largeMineAim.Value==LargeAim.Most?MineAim.Most:MineAim.Few;
        }
        void ChooseAim(bool small,MineAim aim){
            if(small)mineAim.Value=aim;
            else largeMineAim.Value=aim==MineAim.Most?LargeAim.Most:LargeAim.Few;
            ReplanMine();
        }
        bool MinePoles(){return minePower.Value&&World.Item(GameIds.TeslaTower);}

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
            b.Rows=new List<MineRow>();
            foreach(var kind in rows.GroupBy(r=>r.Type).OrderBy(g=>g.All(r=>r.Open==0)).ThenBy(g=>g.Key)){
                var group=kind.OrderBy(r=>r.Open==0).ThenBy(r=>r.Distance).ThenBy(r=>r.Group).ToArray();
                b.Rows.AddRange(group);
            }
        }
        void ChooseField(int group){
            var row=mine.Rows.FirstOrDefault(r=>r.Group==group);
            if(row==null)return;
            if(mine.Expanded.Add(row.Type)){RevealField(group);Dirty();}
            if(mine.Chosen==group)return;
            HaltMine(e=>e==null);
            mine.Loose=null;mine.Chosen=mineAt=group;
            Dirty();
        }
        static string FieldName(EVeinType type){
            if(type==EVeinType.Oil)return "原油井";
            string name=VeinName(type);
            return name.EndsWith("矿",StringComparison.Ordinal)?name+"区":name+"矿区";
        }
        IEnumerable<int> ReadField(MineWork work,MineRow row,PlanetData planet,MineTask[] before){
            var history=GameMain.history;
            var ground=new MineGround(planet.aux.mainGrid.segment,planet.realRadius,row.At);
            foreach(var t in before)if(t.Plan!=null)ground.Reserve(t.Plan,t.Machine,t.Pole,t.Far);
            foreach(var step in ReadGround(ground,planet,mineRefused))yield return step;
            int belt=MineBelt();
            int machine=MinerFor(row.Type);
            var aim=machine==GameIds.OilExtractor?MineAim.Few:AimFor(machine==GameIds.MiningMachine);
            work.Task=new MineTask{Row=row,Limit=World.Limit,Wish=new MineWish{Side=mineSide,Full=aim!=MineAim.Few,Ring=aim==MineAim.Ring,FeedSpeeds=MineBelts().Select(id=>MineItem(id).Speed).ToArray(),
                Belt=belt>0?MineItem(belt):null,Tech=history.miningSpeedScale},Ground=ground,Machine=MineItem(machine),Pole=MinePoles()?MineItem(GameIds.TeslaTower):null,
                Far=MinePoles()&&World.Item(GameIds.WirelessTower)?MineItem(GameIds.WirelessTower):null,
                Name=FieldName(row.Type),Version=GameConfig.gameVersion.ToFullString(),Speed=history.miningSpeedScale,Cost=history.miningCostRate,
                Endless=GameMain.data.gameDesc.isInfiniteResource};
        }
        static IEnumerable<int> ReadGround(MineGround ground,PlanetData planet,List<KeyValuePair<Vector3,Vector3>> refused){
            foreach(var step in ground.Read(planet.factory,MineBody))yield return step;
            // BuildTool_BlueprintPaste keeps the landing place clear for as long.
            if(planet.id==GameMain.galaxy.birthPlanetId&&GameMain.history.SpaceCapsuleExist())ground.Capsule=planet.birthPoint;
            ground.Refused.AddRange(refused);
            ground.Terrain(planet.data,DryAbove(planet));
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
                if(MineRows().All(r=>r.Group!=mine.Chosen)){
                    var first=MineRows().Where(r=>r.Open>0).OrderBy(r=>r.Distance).FirstOrDefault();
                    mine.Chosen=first==null?-1:first.Group;
                }
                var selected=mine.Rows.FirstOrDefault(r=>r.Group==mine.Chosen);
                if(selected!=null){mine.Expanded.Add(selected.Type);RevealField(selected.Group);}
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
            return mine.Rows==null?new MineRow[0]:mine.Rows.ToArray();
        }
        const int MinePitch=37;
        MineRow[] MineItems(){
            var items=new List<MineRow>();
            foreach(var group in MineRows().GroupBy(r=>r.Type)){
                items.Add(new MineRow{Type=group.Key,Fields=group.Count()});
                if(mine.Expanded.Contains(group.Key))items.AddRange(group);
            }
            return items.ToArray();
        }
        void RevealField(int group){
            int at=Array.FindIndex(MineItems(),r=>r.Group==group);
            offsets["mine-fields"]=Math.Max(0,at-4)*MinePitch;
        }
        void ToggleKind(EVeinType kind){
            if(mine==null)return;
            if(!mine.Expanded.Add(kind))mine.Expanded.Remove(kind);
            Dirty();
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
            if(p.Powered)return p.Poles.Count==0?"已经在电网里，不用加电塔":"接得上电网，用 "+Towers(p);
            if(mine.Task.Pole==null)return (minePower.Value?"还没解锁电力感应塔，要自己接电":"不带电塔，要自己接电")+
                (float.IsNaN(p.Gap)||float.IsInfinity(p.Gap)?"":"。最近的电网约 "+Math.Ceiling(Math.Max(0,p.Gap))+" 米");
            if(float.IsInfinity(p.Gap))return "这颗星球还没有发电的电网，要自己供电";
            return p.Gap>0?"离电网还差 "+Math.Ceiling(p.Gap)+" 米，要自己接上":"有的采矿机旁边放不下电塔，要自己补";
        }
        static string Towers(MinePlan p){
            return p.Poles.Count+" 根电力感应塔"+(p.Towers.Count>0?"、"+p.Towers.Count+" 座无线输电塔":"");
        }
        string MineWhy(MineTask t){
            return t.Failure!=null?"这片矿没有算成，原因写在日志里。":t.Why!=""?t.Why:
                t.Row.Type==EVeinType.Oil?"油井在水里或被挡住，要先铺地基或清理旁边的建筑。":"没有放得下的位置，可以先铺地基，或拆掉旁边的建筑。";
        }
        // Drones can still be building when the short-lived notice closes.
        // Use the same tracked parts, never reconstruct them by proximity.
        bool CanUndoMine(BuiltPlan last){
            return last!=null&&last==built&&last.Mine&&last.Parts.Count>0&&mine!=null&&!mine.Go&&barLeft==null&&
                MineOpens()&&Here(last.Session)&&last.Factory==GameMain.localPlanet.factory;
        }
        void MineView(){
            Section("矿区规划");
            var last=built;
            if(CanUndoMine(last)){
                Right(frame,last.Pages>1?last.Pages+" 片矿区":last.Name,WorkWidth-460,10,270,38,14,Mute);
                ButtonAt(frame,"撤销上次部署",WorkWidth-174,12,150,34,()=>{
                    if(!CanUndoMine(last)){Dirty();return;}
                    CloseMine();Hide();UndoBuild();
                },5,14);
            }
            const int list=344,side=312;
            int high=CalcH-66-20,middle=WorkWidth-48-list-side-28;
            if(mine==null){
                Center(body,building!=null||undoing!=null?"上一次建造还没有结束，请稍等。":World.Playing?"先降落到一颗有矿的星球，再来规划。":"进入存档，站到一颗有矿的星球上再来规划。",24,250,WorkWidth-48,40,15,Mute);return;
            }
            var rows=MineRows();var kinds=rows.Select(r=>r.Type).Distinct().ToArray();
            var open=rows.Where(Minable).ToArray();
            bool all=open.Length>0&&open.All(r=>mine.Entries.Any(e=>e.Row==r));
            bool unfold=mine.Expanded.Count<kinds.Length;
            Title(body,"矿种"+(kinds.Length>0?"  "+kinds.Length:""),28,66,list-195,34,15);
            ButtonAt(body,unfold?"全部展开":"全部收起",24+list-181,66,98,32,kinds.Length==0?null:(Action)(()=>{
                mine.Expanded.Clear();if(unfold)mine.Expanded.UnionWith(kinds);Top("mine-fields");Dirty();
            }),5,13);
            ButtonAt(body,all?"全不选":"全选",24+list-76,66,76,32,open.Length>0?(Action)TickAll:null,open.Length>0?0:4,13);
            if(rows.Length==0)Center(body,mine.Rows==null?"正在读取矿区…":"这颗星球没有矿。",24,250,list,40,14,Mute);
            var items=MineItems();
            Rows(body,"mine-fields",24,105,list,high-39,items.Length,MinePitch,(slot,i)=>{
                var r=items[i];
                if(r.Fields>0)MineHeading(slot,r);else MineField(slot,r);
            });
            MinePanel(Round(body,24+list+14,66,middle,high,Ink,9),middle,high);
            MineBasket(Round(body,WorkWidth-24-side,66,side,high,Ink,9),side,high);
        }
        void MineHeading(RectTransform slot,MineRow r){
            bool expanded=mine.Expanded.Contains(r.Type);
            int selected=mine.Entries.Count(e=>e.Row.Type==r.Type);
            var row=Round(slot,0,0,slot.rect.width,34,expanded?C(0x213d55):Panel,6);
            if(expanded){
                Stroke(row,14,17,8,1.8f,-45,Ice);Stroke(row,19,17,8,1.8f,45,Ice);
            }else{
                Stroke(row,16,14,8,1.8f,-45,Mute);Stroke(row,16,20,8,1.8f,45,Mute);
            }
            Icon(row,LDB.veins.Select((int)r.Type).MiningItem,32,5,24);
            Title(row,VeinName(r.Type),64,0,130,34,15);
            string count=(selected>0?"已选 "+selected+" / ":"")+r.Fields+" 片";
            Right(row,count,185,0,row.rect.width-198,34,13,selected>0?Teal:Mute);
            ActionOn(row,()=>ToggleKind(r.Type));
        }
        void MineBox(RectTransform row,MineRow r,bool ticked){
            var box=Round(row,10,7,20,20,ticked?Teal:C(0x547792),4);
            if(ticked)Tick(box,10,10,Ink);
            else Round(box,2,2,16,16,Ink,3);
            var hit=Box(row,"Tick",0,0,40,34);Fill(hit,Color.clear,true);
            ActionOn(hit,()=>{if(mine!=null&&mine.Rows!=null)TickField(r);});
        }
        void MineField(RectTransform slot,MineRow r){
            bool on=r.Group==mine.Chosen,oil=r.Type==EVeinType.Oil;
            var row=Round(slot,15,0,slot.rect.width-15,34,on?Selected:Ink,5);
            bool can=Minable(r);
            string count=r.Count+(oil?" 口油井":" 个矿点");
            Label(row,count,42,0,88,34,14,on?Teal:can?Ice:Mute);
            string free=r.Open==0?"已开采":r.Open<r.Count?"余 "+r.Open+" 个":"";
            Label(row,Whereabouts(r.At),132,0,row.rect.width-204,34,13,r.Open==0?Ghost:Mute);
            if(free!="")Right(row,free,row.rect.width-75,0,64,34,12,Mute);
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
            if(small&&World.Item(GameIds.MiningMachine)&&row.Open>0)MineOutlet(panel,plan,pw);
            int y=small?126:84;
            MineOptions(panel,small?84:46,pw,oil,small);
            float wide=pw-24,tall=ph-y-172;
            if(plan==null){
                int id=MinerFor(row.Type);
                string why=!World.Item(id)?"要先解锁「"+World.Name(id)+"」。":row.Open==0?"这片矿已经都有机器在采。":!mine.Done?"正在排位置…":MineWhy(mine.Task);
                Center(panel,why,20,200,wide-32,60,14,Minable(row)&&!mine.Done?Ice:Gold);
                return;
            }
            var stage=Round(panel,12,y,wide,tall,C(0x0b1c2a),8);
            var map=Box(stage,"Field",0,0,wide,tall).gameObject.AddComponent<MineMap>();
            map.Sketch=mine.Task.Sketch;map.Ore=GlobeMarks.Tone(row.Type);map.raycastTarget=false;
            Label(stage,"北",14,9,26,22,13,Mute);
            if(small)Right(stage,MineSides[mine.Task.Side]+"侧出矿   "+plan.Lanes.Count+" 条带",wide-190,9,176,22,13,Ice);
            if(plan.ShortMiners>0)
                Label(stage,"为保留矿点和产量，"+plan.ShortMiners+" 台不足 4 点",48,9,wide-238,22,13,Gold);
            float cell=(pw-24-18)/3,top=ph-164;
            Action<int,int,string,string> figure=(column,line,name,value)=>MineFigure(panel,12+(cell+9)*column,top+48*line,cell,name,value);
            figure(0,0,oil?"油井":"矿点",plan.Covered+" / "+plan.Free);
            figure(1,0,"每分钟",Math.Round(plan.Rate).ToString("N0"));
            figure(2,0,"能采多久",MineTime(plan));
            figure(0,1,oil?"萃取站":"采矿机",plan.Miners.Count+" 台");
            figure(1,1,"满载耗电",(plan.Work/1e6).ToString("0.##")+" MW");
            figure(2,1,"占地",Math.Ceiling(plan.Area).ToString("N0")+" 米²");
            Label(panel,MineGrid(plan),16,top+99,pw-32,24,13,plan.Powered||!minePower.Value?Mute:Gold);
            string tip=small?MineBeltTip(plan):oil?"接上传送带就能运走原油":"大型采矿机自带物流站，行星塔可直接取矿";
            Label(panel,tip,16,top+124,pw-32,24,13,small&&(plan.Blocked>=1||plan.Wet+plan.WetPoles>0)?Gold:Mute);
        }
        void MineChoice(RectTransform panel,string name,float x,bool on,bool open){
            ButtonAt(panel,name,x,9,84,28,open&&!on?(Action)(()=>{mineSmall=name=="普通";ReplanMine();}):null,on?1:open?0:4,14);
        }
        // Kept for the next time: how many machines, and whose job the power is.
        void MineOptions(RectTransform panel,float y,float x,bool oil,bool small){
            const float w=166;
            if(!oil){
                Label(panel,"采矿机",14,y,72,32,13,Mute);
                var now=AimFor(small);
                var open=small?new[]{MineAim.Few,MineAim.Ring,MineAim.Most}:new[]{MineAim.Few,MineAim.Most};
                Func<MineAim,string> name=a=>a==MineAim.Most?"产量最大":a==MineAim.Ring?"围一圈":"最少台数";
                Func<MineAim,string> tip=a=>a==MineAim.Most?"（多占地）":a==MineAim.Ring?"（优先 6～8 点）":"（少占地）";
                Selector(panel,90,y,w,32,name(now),()=>
                    open.Select(a=>new MenuEntry(name(a)+tip(a),()=>ChooseAim(small,a),a==now)).ToList(),0,small?212:w);
            }
            Label(panel,"供电",oil?14:x-w-80,y,66,32,13,Mute);
            Selector(panel,oil?90:x-w-12,y,w,32,minePower.Value?"自动接电":"自己接电",()=>
                new[]{false,true}.Select(power=>new MenuEntry(power?"自动接电":"自己接电",()=>{minePower.Value=power;ReplanMine();},power==minePower.Value)).ToList(),0,w);
        }
        // Which way the ore goes and on what. Whoever picks either wants to stay
        // with this miner, also when the large one was unlocked meanwhile.
        void MineOutlet(RectTransform panel,MinePlan plan,float x){
            const float w=166;
            Label(panel,"出矿方向",14,46,72,32,13,Mute);
            var sides=new[]{-1,0,1,2,3};
            Func<int,string> name=s=>s<0?"自动":MineSides[s]+"侧";
            Selector(panel,90,46,w,32,mineSide<0&&plan!=null?"自动 · "+MineSides[mine.Task.Side]+"侧":name(mineSide),()=>
                sides.Select(s=>new MenuEntry(name(s),()=>{mineSide=s;mineSmall=true;ReplanMine();},s==mineSide)).ToList(),0,w);
            int belt=mine.Task==null?MineBelt():mine.Task.Wish.Belt==null?0:mine.Task.Wish.Belt.Item;
            Label(panel,"传送带",x-w-80,46,66,32,13,Mute);
            if(belt>0)Selector(panel,x-w-12,46,w,32,World.Name(belt),()=>
                MineBelts().Select(b=>new MenuEntry(World.Name(b),()=>{mineBelt=b;mineSmall=true;ReplanMine();},b==belt,b)).ToList(),belt,w);
        }
        string MineBeltTip(MinePlan plan){
            string wet=plan.Wet+plan.WetPoles==0?"":(plan.Wet>0?plan.Wet+" 台采矿机":"")+(plan.Wet>0&&plan.WetPoles>0?"、":"")+(plan.WetPoles>0?plan.WetPoles+" 座电塔":"")+"要铺地基";
            if(plan.Blocked>=1)return "传送带每分钟运不完 "+Math.Round(plan.Blocked).ToString("N0")+" 个"+(wet==""?"，堵在采矿机里":"  ·  "+wet);
            if(wet!="")return wet+(plan.Wet>0?"，图上是黄边的采矿机":"")+"。建之前会先报要多少地基";
            return "传送带共 "+Math.Ceiling(plan.Length)+" 米，沿箭头方向接出";
        }
        void MineSingle(RectTransform panel,float w,float h){
            Title(panel,"部署清单",16,8,w-32,30,17);
            var plan=mine.Current;
            if(plan==null){
                Label(panel,"选好矿区后，这里会列出所需建筑",16,56,w-32,30,13,Mute);
                return;
            }
            int y=52;
            foreach(var item in plan.Sheet.buildings.GroupBy(b=>(int)b.itemId)){
                int n=item.Count(),lack=n-World.Have(item.Key);
                Icon(panel,item.Key,14,y,28);
                Label(panel,World.Name(item.Key),50,y,w-145,28,13,Ice);
                Right(panel,"× "+n,w-92,y,76,28,14,Ice,true);
                if(lack>0)Right(panel,"缺 "+lack,w-92,y+24,76,18,12,Gold);
                y+=46;
            }
            if(plan.Lanes.Count>0){
                Tile(panel,14,y,w-28,1,LineC);
                Label(panel,"出口负载",16,y+10,96,26,14,Ice);
                Right(panel,"每分钟",w-110,y+10,94,26,12,Mute);
                double cap=OreSource.OutletRate(mine.Task.Wish.Belt.Speed,CargoPath.kCargoLength,1);
                Rows(panel,"mine-loads",14,y+46,(int)w-28,(int)h-y-174,plan.Lanes.Count,34,(slot,i)=>{
                    var lane=plan.Lanes[i];float width=slot.rect.width;
                    double limit=lane.Machines==1?OreSource.OutletRate(mine.Task.Wish.Belt.Speed,CargoPath.kCargoLength,lane.Made):cap;
                    Label(slot,lane.Machines+" 台汇入",2,0,84,22,12,Mute);
                    Right(slot,Math.Round(lane.Rate).ToString("N0")+" / "+limit.ToString("N0"),86,0,width-90,22,13,Ice);
                    Tile(slot,2,24,width-6,4,LineC);
                    Tile(slot,2,24,(width-6)*(float)Math.Min(1,lane.Rate/limit),4,lane.Made>limit+.01?Gold:Teal);
                },false);
            }
            Label(panel,"勾选左侧多片矿区可一起部署",16,h-103,w-32,24,13,Mute);
            string reason=PasteBlock(new Entry{Count=plan.Sheet.buildings.Length});
            if(reason!="")Label(panel,reason,16,h-80,w-32,22,12,Gold);
            ButtonAt(panel,"一键部署",w-162,h-56,146,40,reason==""?(Action)BuildMine:null,reason==""?2:4,16);
        }
        void MineFigure(RectTransform panel,float x,float y,float w,string name,string value){
            var cell=Round(panel,x,y,w,46,Panel,7);
            Label(cell,name,10,0,60,46,12,Mute);
            Right(cell,value,66,0,w-74,46,15,Ice,true);
        }
    }
}
