using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    // Several fields ticked in the list and built with one press. They are
    // planned one after the other, each with the ones before it in place, so
    // machines and poles of neighbouring fields keep off each other.
    public sealed partial class Assistant {
        sealed class MineEntry {
            internal MineRow Row;
            internal MineTask Task;
        }
        // What the page works on: the ground is read here, then a worker plans.
        sealed class MineWork {
            internal IEnumerator<int> Reading;
            internal MineTask Task;
            // Null for the field that is only looked at.
            internal MineEntry For;
        }
        // Ticks outlive the page, and the fields that could not be built keep
        // theirs. They belong to one planet of one save.
        readonly List<int> mineTicks=new List<int>();
        WeakReference mineTickSession;
        int mineTickPlanet;

        void KeepTicks(int planet,IEnumerable<int> groups){
            var list=groups.Distinct().ToArray();
            mineTicks.Clear();mineTicks.AddRange(list);
            mineTickPlanet=planet;mineTickSession=SessionRef();
        }
        void RestoreTicks(MineBoard b){
            if(mineTickPlanet!=b.Planet||mineTickSession==null||!Here(mineTickSession))return;
            foreach(int group in mineTicks){
                var row=b.Rows.FirstOrDefault(r=>r.Group==group);
                if(row!=null&&Minable(row))b.Entries.Add(new MineEntry{Row=row});
            }
        }
        bool Minable(MineRow row){return row.Open>0&&World.Item(MinerFor(row.Type));}
        // Stops what is being worked out when it is of no use any more.
        void HaltMine(Func<MineEntry,bool> useless){
            var work=mine.Work;
            if(work==null||!useless(work.For))return;
            if(work.Reading!=null)work.Reading.Dispose();
            if(work.Task!=null)work.Task.Stop=true;
            mine.Work=null;
        }
        // Another machine, side or belt: every plan is out of date.
        void ReplanMine(){
            HaltMine(e=>true);mine.Loose=null;mine.Go=false;
            foreach(var e in mine.Entries)e.Task=null;
            Dirty();
        }
        // Later fields were planned round this one.
        void ReplanAfter(int index){
            var late=mine.Entries.Skip(index).ToList();
            HaltMine(late.Contains);
            foreach(var e in late)e.Task=null;
        }
        void TickField(MineRow row){
            mine.Go=false;
            int at=mine.Entries.FindIndex(e=>e.Row==row);
            if(at>=0){
                ReplanAfter(at);
                mine.Entries.RemoveAt(at);
            }else if(Minable(row)){
                var entry=new MineEntry{Row=row};
                if(mine.Chosen==row.Group){
                    // The plan on the page still holds when nothing is built before.
                    if(mine.Entries.Count==0)entry.Task=mine.Loose;
                    mine.Loose=null;HaltMine(e=>e==null);
                }
                mine.Entries.Add(entry);
            }
            KeepTicks(mine.Planet,mine.Entries.Select(e=>e.Row.Group));Dirty();
        }
        void TickAll(){
            var rows=MineRows().Where(Minable).ToArray();
            bool clear=rows.All(r=>mine.Entries.Any(e=>e.Row==r));
            mine.Go=false;
            if(clear){
                int first=mine.Entries.FindIndex(e=>rows.Contains(e.Row));
                if(first<0)return;
                ReplanAfter(first);
                mine.Entries.RemoveAll(e=>rows.Contains(e.Row));
            }else{
                HaltMine(e=>e==null);
                foreach(var r in rows)if(!mine.Entries.Any(e=>e.Row==r)){
                    mine.Entries.Add(new MineEntry{Row=r});
                    if(r.Group==mine.Chosen)mine.Loose=null;
                }
            }
            KeepTicks(mine.Planet,mine.Entries.Select(e=>e.Row.Group));Dirty();
        }
        // The next plan that is missing: the field on the page first, then the
        // ticked ones in their order.
        void StartMineWork(){
            if(mine.Rows==null||mine.Work!=null)return;
            var row=mine.Rows.FirstOrDefault(r=>r.Group==mine.Chosen);
            if(row!=null&&mine.Entry==null&&mine.Loose==null&&Minable(row)){
                mine.Work=new MineWork();
                mine.Work.Reading=ReadField(mine.Work,row,GameMain.localPlanet,new MineTask[0]).GetEnumerator();
                return;
            }
            int at=mine.Entries.FindIndex(e=>e.Task==null);
            if(at<0)return;
            var entry=mine.Entries[at];
            mine.Work=new MineWork{For=entry};
            mine.Work.Reading=ReadField(mine.Work,entry.Row,GameMain.localPlanet,FieldsBefore(at)).GetEnumerator();
        }
        // The fields a plan may count on: those that will really be built.
        MineTask[] FieldsBefore(int at){
            return mine.Entries.Take(at).Where(e=>e.Task!=null&&e.Task.Plan!=null&&MineLeftOut(e)=="").Select(e=>e.Task).ToArray();
        }
        // Why a ticked field is left out, or nothing.
        string MineLeftOut(MineEntry e){
            var plan=e.Task==null||!e.Task.Ready?null:e.Task.Plan;
            if(plan!=null)return World.Limit>0&&!World.Fits(plan.Sheet.buildings.Length)?"超过蓝图上限 "+World.Limit+" 件":"";
            return e.Task==null||!e.Task.Ready?"":MineWhy(e.Task);
        }
        List<MineEntry> MineReady(){
            return mine.Entries.Where(e=>e.Task!=null&&e.Task.Ready&&e.Task.Plan!=null&&MineLeftOut(e)=="").ToList();
        }
        void BuildTicked(){
            if(mine==null||mine.Entries.Count==0)return;
            // One press is enough, also while the last plans are made.
            if(mine.Entries.Any(e=>e.Task==null||!e.Task.Ready)){mine.Go=!mine.Go;Dirty();return;}
            mine.Go=false;
            var ready=MineReady();
            if(ready.Count==0){Alert("勾选的矿都没有排出位置，原因写在每一行。");return;}
            string reason=PasteBlock(new Entry{Count=ready.Max(e=>e.Task.Plan.Sheet.buildings.Length)});
            if(reason!=""){Alert(reason);return;}
            BuildFields(ready.Select(e=>e.Task).ToList(),true,mine.Entries.Except(ready).ToList());
        }
        static SiteOption PlaceOf(MinePlan plan){return new SiteOption{Pos=plan.Pos,Center=plan.Center};}
        void BuildFields(List<MineTask> tasks,bool batch,List<MineEntry> left=null){
            if(building!=null||undoing!=null){Alert("上一次建造还没有结束，请稍等。");return;}
            var plans=tasks.Select(t=>t.Plan).ToArray();
            var order=OrderOf(batch?"矿区":tasks[0].Name,plans.Select(p=>p.Sheet).ToList(),null,null,null,false);
            order.Planet=mine.Planet;order.Batch=batch;order.Foundations=plans.Any(p=>p.Knots.Count>0);
            foreach(var row in mine.Rows)order.FieldNames[row.Group]=VeinName(row.Type)+" · "+Whereabouts(row.At);
            for(int i=0;i<plans.Length;i++){
                order.Fields.Add(tasks[i].Row.Group);order.Tasks.Add(tasks[i]);
                if(!plans[i].Powered&&plans[i].Poles.Count==0)order.Dark.Add(tasks[i].Row.Group);
                order.Places.Add(PlaceOf(plans[i]));
            }
            // The report at the end names these too.
            if(left!=null)foreach(var e in left)order.Failed.Add(new KeyValuePair<int,string>(e.Row.Group,MineLeftOut(e).TrimEnd('。')));
            CloseMine();
            StartRun(order,order.Places[0]);
        }

        // The column on the right: what is ticked, what it takes, one button.
        void MineBasket(RectTransform panel,float w,float h){
            if(mine.Entries.Count==0){MineSingle(panel,w,h);return;}
            Title(panel,"已选矿区   "+mine.Entries.Count+" 片",14,8,w-100,30,17);
            ButtonAt(panel,"清空",w-66,10,54,26,()=>{HaltMine(e=>e!=null);mine.Go=false;mine.Entries.Clear();KeepTicks(mine.Planet,new int[0]);Dirty();},5,12);
            const int foot=212;
            Rows(panel,"mine-basket",12,46,(int)w-22,(int)(h-foot-54),mine.Entries.Count,47,(slot,i)=>{
                var e=mine.Entries[i];float wide=slot.rect.width-2;
                var row=Round(slot,0,0,wide,43,e.Row.Group==mine.Chosen?Selected:Panel,6);
                Icon(row,LDB.veins.Select((int)e.Row.Type).MiningItem,7,9,24);
                Label(row,VeinName(e.Row.Type)+"  ·  "+Whereabouts(e.Row.At),38,2,wide-72,21,13,Ice);
                var plan=e.Task==null||!e.Task.Ready?null:e.Task.Plan;string left=MineLeftOut(e);
                string state=left!=""?left:plan!=null?plan.Miners.Count+" 台  ·  每分钟 "+Math.Round(plan.Rate).ToString("N0")+(plan.Powered||!minePower.Value?"":"  ·  没接上电"):
                    mine.Work!=null&&mine.Work.For==e?"正在排位置…":"等前面的排好";
                bool sparse=left==""&&plan!=null&&plan.ShortMiners>0;
                if(sparse){
                    HintOn(row,state+"。为保留矿点和产量，"+plan.ShortMiners+" 台不足 4 点。");
                    state=plan.ShortMiners+" 台不足 4 点"+(plan.Powered||!minePower.Value?"":" · 未接电");
                }
                Label(row,state,38,22,wide-72,19,12,left!=""||sparse||plan!=null&&!plan.Powered&&minePower.Value?Gold:Mute);
                if(left!="")HintOn(row,left);
                ActionOn(row,()=>ChooseField(e.Row.Group));
                ButtonAt(row,"×",wide-30,9,24,25,()=>TickField(e.Row),5,15);
            },false);
            var ready=MineReady();int waiting=mine.Entries.Count(e=>e.Task==null||!e.Task.Ready);
            float top=h-foot;
            Tile(panel,12,top,w-24,1,LineC);
            Action<int,string,string,Color> line=(k,name,value,tone)=>{
                Label(panel,name,14,top+8+25*k,100,24,13,Mute);
                Right(panel,value,100,top+8+25*k,w-114,24,13,tone);
            };
            var plans=ready.Select(e=>e.Task.Plan).ToArray();
            line(0,"每分钟出矿",Math.Round(plans.Sum(p=>p.Rate)).ToString("N0"),Ice);
            line(1,"最多耗电",(plans.Sum(p=>p.Work)/1e6).ToString("0.##")+" MW",Ice);
            // The machines and the poles: what most often runs out.
            var bill=ready.SelectMany(e=>e.Task.Plan.Sheet.buildings).GroupBy(b=>(int)b.itemId).ToDictionary(g=>g.Key,g=>g.Count());
            int machines=bill.Where(b=>IsMiner(b.Key)).Sum(b=>b.Value),short_=bill.Where(b=>IsMiner(b.Key)).Sum(b=>Math.Max(0,b.Value-World.Have(b.Key)));
            line(2,"采矿设备",machines+" 台"+(short_>0?"，背包少 "+short_:""),short_>0?Gold:Ice);
            int rest=bill.Where(b=>!IsMiner(b.Key)).Sum(b=>Math.Max(0,b.Value-World.Have(b.Key)));
            line(3,"电塔和传送带",bill.Where(b=>!IsMiner(b.Key)).Sum(b=>b.Value)+" 件"+(rest>0?"，背包少 "+rest:""),rest>0?Gold:Ice);
            int wet=plans.Count(p=>p.Wet+p.WetPoles>0);
            Label(panel,waiting>0?"还有 "+waiting+" 片在排，先点也行，排好就动工":wet>0?wet+" 片要铺地基，建好别的以后再问你":short_+rest>0?"缺的先留着虚影，补进背包就接着建":"按现在的地面和背包排好了",14,top+112,w-28,22,12,wet>0&&waiting==0?Gold:Mute);
            string reason=ready.Count==0?"":PasteBlock(new Entry{Count=ready.Max(e=>e.Task.Plan.Sheet.buildings.Length)});
            bool open=reason==""&&(waiting>0||ready.Count>0);
            string text=reason!=""?reason:mine.Go?"排好就动工  ·  点一下取消":waiting+ready.Count==0?"没有能建的":"一键部署 "+(waiting+ready.Count)+" 片";
            ButtonAt(panel,text,w-226,h-58,212,42,open?(Action)BuildTicked:null,!open?4:mine.Go?1:2,16);
        }
        static bool IsMiner(int item){return item==GameIds.LargeMiner||item==GameIds.MiningMachine||item==GameIds.OilExtractor;}
    }
}
