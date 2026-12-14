using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    // Track factory cycle counters, including extra (proliferated) cycles. Never
    // infer one line's output from planetary inventory changes or import traffic.
    internal sealed class Acceptance {
        internal sealed class Meter {
            public int Entity,Model,Recipe,Need;
            public long Cycles,Extra;
            public Vector3 Pos;
            public string State;
            public double Power;
        }
        class Reading {
            internal long Tick;
            internal Dictionary<int,long> Items=new Dictionary<int,long>();
        }
        readonly HashSet<int> previous=new HashSet<int>();
        readonly Dictionary<int,int> plan;
        readonly Queue<Reading> window=new Queue<Reading>();
        readonly PlanetFactory world;
        readonly Dictionary<int,Meter> bound=new Dictionary<int,Meter>();
        Vector3 center;
        long tick=-1;
        bool nearby,ambiguous;
        public int Total,Count;
        public double Seconds;
        public Meter Cause;
        public int Faults;
        public string Status {get{return (nearby?"附近同配方":"施工后新增")+"  "+Count+" / "+Total+" 台"+(ambiguous?"  ·  同类过多，请靠近厂区重新选取":"");}}
        public Dictionary<int,double> Rates=new Dictionary<int,double>();
        public Acceptance(PlanetFactory f,ChainSheets pages){
            world=f;
            plan=pages.Layouts.Pages.SelectMany(bp=>bp.buildings).Where(b=>b.recipeId>0||b.itemId==GameIds.Fractionator)
                .GroupBy(b=>Key(b.itemId,b.itemId==GameIds.Fractionator?115:b.recipeId)).ToDictionary(g=>g.Key,g=>g.Count());
            Total=plan.Values.Sum();
            foreach(var m in Match())previous.Add(m.Entity);
        }
        public void Nearby(Vector3 pos){
            center=pos;nearby=true;tick=-1;bound.Clear();Reset();
        }
        public void Reset(){Seconds=0;window.Clear();Rates.Clear();Cause=null;Faults=0;}
        static int Key(int machine,int recipe){return (machine<<16)|recipe;}
        Meter ReadMachine(int id,int recipe,long cycles,long extra,bool running,int[] served,int[] stock){
            if(id<=0||id>=world.entityCursor||recipe<=0)return null;
            var e=world.entityPool[id];
            if(e.id!=id||!plan.ContainsKey(Key(e.protoId,recipe)))return null;
            var power=FactoryScan.Power(world,e.powerConId);
            var m=new Meter{Entity=id,Model=e.protoId,Recipe=recipe,Pos=e.pos,Cycles=cycles,Extra=extra,Power=power,State=""};
            if(power<.95)m.State="供电 "+Math.Round(power*100)+"%";
            else if(!running){
                var f=LDB.recipes.Select(recipe);
                if(f!=null&&served!=null)for(int k=0;k<Math.Min(f.Items.Length,served.Length);k++){
                    if(served[k]<f.ItemCounts[k]){m.Need=f.Items[k];m.State="等 "+World.Name(m.Need);break;}
                }
                if(m.State==""&&stock!=null&&stock.Any(n=>n>0))m.State="等待出货";
            }
            return m;
        }
        IEnumerable<Meter> Match(){
            var sys=world.factorySystem;if(sys==null)yield break;
            for(int i=1;i<sys.assemblerCursor;i++){
                var a=sys.assemblerPool[i];if(a.id!=i||a.recipeId==0)continue;
                if(!nearby&&previous.Contains(a.entityId))continue;
                var m=ReadMachine(a.entityId,a.recipeId,a.cycleCount,a.extraCycleCount,a.replicating,a.served,a.produced);
                if(m!=null)yield return m;
            }
            for(int i=1;i<sys.labCursor;i++){
                var a=sys.labPool[i];if(a.id!=i||a.recipeId==0||a.researchMode)continue;
                if(!nearby&&previous.Contains(a.entityId))continue;
                var m=ReadMachine(a.entityId,a.recipeId,a.cycleCount,a.extraCycleCount,a.replicating,a.served,a.produced);
                if(m!=null)yield return m;
            }
            if(sys.fractionatorPool!=null&&plan.ContainsKey(Key(GameIds.Fractionator,115)))for(int i=1;i<sys.fractionatorCursor;i++){
                var fr=sys.fractionatorPool[i];if(fr.id!=i||fr.entityId<=0||fr.entityId>=world.entityCursor)continue;
                if(!nearby&&previous.Contains(fr.entityId))continue;
                var e=world.entityPool[fr.entityId];if(e.id!=fr.entityId)continue;
                var power=FactoryScan.Power(world,fr.pcId);
                var m=new Meter{Entity=fr.entityId,Model=GameIds.Fractionator,Recipe=115,Pos=e.pos,Cycles=fr.productOutputTotal,Power=power,State=""};
                if(power<.95)m.State="供电 "+Math.Round(power*100)+"%";
                else if(!fr.isWorking){
                    if(fr.productOutputCount>=fr.productOutputMax)m.State="重氢出口已满";
                    else if(fr.fluidInputCount<=0){m.Need=GameIds.Hydrogen;m.State="等 "+World.Name(GameIds.Hydrogen);}
                    else m.State="等待进料或回流阻塞";
                }
                yield return m;
            }
        }
        public void Sample(long now){
            if(now>=tick&&tick>=0&&now-tick<60)return;
            if(now<tick)Reset();
            tick=now;ambiguous=false;
            var actual=new List<Meter>();
            foreach(var group in Match().GroupBy(m=>Key(m.Model,m.Recipe))){
                int limit=plan[group.Key];
                if(!nearby&&group.Count()>limit){ambiguous=true;continue;}
                actual.AddRange(nearby?group.OrderBy(m=>(m.Pos-center).sqrMagnitude).Take(limit):group.AsEnumerable());
            }
            Count=actual.Count;
            if(Count!=bound.Count||actual.Any(m=>!bound.ContainsKey(m.Entity)||bound[m.Entity].Recipe!=m.Recipe||
                (bound[m.Entity].Pos-m.Pos).sqrMagnitude>.1f||bound[m.Entity].Cycles>m.Cycles||bound[m.Entity].Extra>m.Extra))Reset();
            var symptom=actual.Where(m=>m.State!=""&&bound.ContainsKey(m.Entity)&&bound[m.Entity].State==m.State)
                .GroupBy(m=>m.State).OrderByDescending(g=>g.Count()).FirstOrDefault();
            Cause=symptom==null?null:symptom.First();Faults=symptom==null?0:symptom.Count();
            bound.Clear();
            var row=new Reading{Tick=now};
            foreach(var m in actual){
                bound.Add(m.Entity,m);
                if(m.Model==GameIds.Fractionator){
                    long qty;row.Items.TryGetValue(GameIds.Deuterium,out qty);
                    row.Items[GameIds.Deuterium]=qty+m.Cycles;
                    continue;
                }
                var r=LDB.recipes.Select(m.Recipe);if(r==null)continue;
                for(int i=0;i<r.Results.Length;i++){
                    long qty;row.Items.TryGetValue(r.Results[i],out qty);
                    // Recycling consumes the same item only on ordinary cycles.
                    // Deduct each recipe's own return once, never another line's inputs.
                    long made=(m.Cycles+m.Extra)*r.ResultCounts[i];
                    if(Array.IndexOf(r.Results,r.Results[i])==i)
                        for(int j=0;j<r.Items.Length;j++)
                            if(r.Items[j]==r.Results[i])made-=m.Cycles*r.ItemCounts[j];
                    row.Items[r.Results[i]]=qty+made;
                }
            }
            if(Count==0||ambiguous){Reset();return;}
            window.Enqueue(row);
            while(window.Count>1&&now-window.Peek().Tick>3600+75)window.Dequeue();
            var oldest=window.Peek();
            Seconds=(now-oldest.Tick)/60.0;Rates.Clear();
            if(Seconds<1)return;
            foreach(var k in row.Items.Keys)Rates[k]=(row.Items[k]-oldest.Items[k])*60.0/Seconds;
        }
    }
    public sealed partial class Assistant {
        Acceptance liveLine;
        Job boundJob;
        float nextRead;
        void PollLine(){
            if(!hasJob||job.Pages==null||!job.Pages.Single){liveLine=null;boundJob=null;return;}
            if(Time.unscaledTime<nextRead)return;
            nextRead=Time.unscaledTime+1.15f;
            if(!MonitorReady()){boundJob=null;liveLine=null;return;}
            try{
                if(boundJob!=job){
                    boundJob=job;liveLine=new Acceptance(GameMain.localPlanet.factory,job.Pages);
                }
                liveLine.Sample(GameMain.gameTick);
            }catch(Exception ex){Logger.LogWarning("Line sample "+ex.Message);liveLine=null;boundJob=null;nextRead+=15;}
        }
        int SupplySlots(int id,out int entity,out long stock){
            int count=0;stock=0;entity=0;
            if(!World.Playing||GameMain.localPlanet==null||GameMain.localPlanet.factory==null)return 0;
            var tr=GameMain.localPlanet.factory.transport;if(tr==null)return 0;
            foreach(var t in tr.stationPool.Take(tr.stationCursor)){
                if(t==null||t.id==0||t.storage==null)continue;
                foreach(var v in t.storage)if(v.itemId==id&&v.localLogic==ELogisticStorage.Supply){
                    if(v.count>0)entity=t.entityId;stock+=v.count;count++;
                }
            }
            return count;
        }
        void MatchSupplies(){
            if(!World.Playing){Alert("进入存档后可参考本星供货");return;}
            int added=0;
            foreach(var id in SuppliesForLine()){
                int entity;long stock;
                if(id<=GameIds.LastRawResource||SupplySlots(id,out entity,out stock)==0||stock<=0)continue;
                var report=Measure(GameMain.localPlanet.factory,id);
                if(report.Make<report.Use)continue;
                if(planner.External.Add(id))added++;
            }
            Schedule();Alert("已外接 "+added+" 种本地供应料。库存不保证持续吞吐。");
        }
        void Gap(int id,double amount){
            ToProduct(id);lineUi.Seconds=false;
            rateField.text=Math.Min(10000,Math.Max(1,Math.Ceiling(amount))).ToString();
            MatchSupplies();
        }
        void PlantMonitor(PlanSpec intent){
            nextRead=0;PollLine();
            var a=liveLine;
            if(a==null||diagnosticsUi.WatchList.Count==0){Label(body,"等待读取本地生产设备…",32,94,756,50,14,Mute);Rule();return;}
            var r=diagnosticsUi.WatchList[0];int id=r.Item,target;
            if(!intent.Rates.TryGetValue(id,out target))target=1;
            double actual=0;bool valid=a.Rates.TryGetValue(id,out actual);
            double model=0;bool simulated=job.Pages.Trial!=null&&job.Pages.Trial.Rate.TryGetValue(id,out model);
            Icon(body,id,36,82,33);Title(body,World.Name(id),79,80,237,36,17);
            Right(body,a.Status,296,80,570,36,13,a.Count==a.Total?Teal:Gold);
            var card=Round(body,33,125,839,83,Panel,8);
            string[] titles={"目标 / 分","模拟出货 / 分","设备净产估算 / 分","本星产 / 耗"};
            string[] values={target.ToString(),simulated?Num(Math.Round(model,2)):"—",valid?Num(Math.Round(actual,2)):"采样中",r.Make+" / "+r.Use};
            for(int k=0;k<4;k++){Label(card,titles[k],17+202*k,7,190,26,12,Mute);Title(card,values[k],17+202*k,34,191,37,18);}
            string conclusion=a.Count==0?"等待建造。已有产线可在厂区中心选取附近设备。":!valid||a.Seconds<55?"预热采样中":
                a.Count<a.Total?"只找到部分设备，请核对施工进度":actual>=target*.99?"本次采样达到目标的 99%":"每分钟差 "+Num(Math.Round(target-actual,2));
            Label(body,conclusion+"     ·     已观察 "+Math.Round(a.Seconds)+" 秒，按轮次扣除配方回流，含增产。",36,213,834,35,13,Blue);
            var m=a.Cause;
            if(m!=null){
                Label(body,World.Name(m.Model)+"   "+m.State+"  × "+a.Faults+"    #"+m.Entity,36,252,421,31,14,Gold);
                ButtonAt(body,"定位设备",477,250,106,34,delegate{MarkEntity(GameMain.localPlanet.factory,m.Entity);},0,13);
                if(m.Need>0){
                    int loc;long count;
                    if(SupplySlots(m.Need,out loc,out count)>0&&loc>0)
                        ButtonAt(body,"定位供应塔  "+count,592,250,157,34,()=>MarkEntity(GameMain.localPlanet.factory,loc),1,13);
                    if(planner.Recipes.ContainsKey(m.Need))ButtonAt(body,"补上游",759,250,111,34,()=>InspectItem(m.Need),0,13);
                }
            }else Label(body,"暂未发现持续两次采样的等料、缺电或积货。",36,250,760,38,13,Mute);
            var raw=job.Pages.Layouts.Strips[0].InputRates.ToArray();
            Rows(body,"incoming90",32,297,841,119,raw.Length,29,(host,i)=>{
                var e=raw[i];int site;long num;int n=SupplySlots(e.Key,out site,out num);
                var info=Measure(GameMain.localPlanet.factory,e.Key);
                Icon(host,e.Key,4,3,22);Label(host,World.Name(e.Key),35,0,177,27,13,Ice);
                Label(host,"需 "+Num(Math.Round(e.Value,1))+" / 分",226,0,171,27,13,Mute);
                Label(host,"本星净产 "+(info.Make-info.Use),388,0,194,27,13,Blue);
                Label(host,n>0?"供应塔 "+n+" 座    库存 "+num:"未发现本地供应塔",597,0,228,27,12,Mute);
            });
            Label(body,"按图纸配方、设备和数量匹配。附近模式取离你最近的同类设备，若有相邻同类工厂，请核对。",36,425,839,32,12,Mute);
            Label(body,"补差额会带入本星已有库存的供应料。先检查等料与出货，避免重复扩建。",36,458,835,31,12,Mute);
            Rule();
            ButtonAt(body,"就近选取",32,519,134,44,()=>{a.Nearby(GameMain.mainPlayer.position);RefreshMonitor();},0,13);
            ButtonAt(body,"重新采样",175,519,127,44,()=>{a.Reset();RefreshMonitor();},0,13);
            ButtonAt(body,"工厂诊断",310,519,125,44,OpenScan,0,13);
            bool gap=valid&&a.Seconds>=55&&actual<target*.99&&a.Count==a.Total;
            ButtonAt(body,"补差额",445,519,135,44,gap?(Action)(()=>Gap(id,target-actual)):null,gap?1:4,14);
            ButtonAt(body,"回施工图",675,516,196,49,ResumeJob,2,15);
        }
    }
}
