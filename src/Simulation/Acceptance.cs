using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    // Track factory cycle counters, including extra (proliferated) cycles. Never
    // infer one line's output from planetary inventory changes or import traffic.
    internal sealed class Acceptance {
        internal sealed class Meter {
            public int Entity,Model,Recipe,Item;
            public Fault Kind=Fault.Other;
            public long Cycles,Extra;
            public Vector3 Pos;
        }
        class Reading {
            internal long Tick,From;
            internal Dictionary<int,long> Items=new Dictionary<int,long>();
            internal Dictionary<int,long> Used=new Dictionary<int,long>();
            internal Diagnosis[] Stops;
        }
        readonly HashSet<int> previous=new HashSet<int>();
        readonly Dictionary<int,int> plan;
        readonly Queue<Reading> window=new Queue<Reading>();
        Reading left;
        readonly PlanetFactory world;
        readonly Dictionary<int,Meter> bound=new Dictionary<int,Meter>();
        Vector3 center;
        long tick=-1;
        bool nearby,ambiguous;
        public int Total,Count;
        public double Seconds;
        public readonly List<Diagnosis> Symptoms=new List<Diagnosis>();
        // Two neighbouring samples must agree for the very same device and
        // item. These are sampled machine-seconds, not measured belt traffic.
        internal double Observed,Starved,Blocked,Unpowered;
        internal readonly Dictionary<int,double> WaitingFor=new Dictionary<int,double>();
        internal bool Complete {get{return !ambiguous&&Total>0&&Count==Total;}}
        public string Status {get{return (nearby?"附近同配方":"建造后新增")+"  "+Count+" / "+Total+" 台"+(ambiguous?"  ·  同类过多，请靠近厂区重新选取":"");}}
        public Dictionary<int,double> Rates=new Dictionary<int,double>();
        internal readonly Dictionary<int,double> Consumed=new Dictionary<int,double>();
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
        void ClearEvidence(){
            Observed=Starved=Blocked=Unpowered=0;
            WaitingFor.Clear();
        }
        public void Reset(){
            Seconds=0;window.Clear();left=null;Rates.Clear();Consumed.Clear();
            Symptoms.Clear();bound.Clear();ClearEvidence();
        }
        static int Key(int machine,int recipe){return (machine<<16)|recipe;}
        Meter ReadMachine(int id,int recipe,long cycles,long extra,bool running,int[] served,int blocked){
            if(id<=0||id>=world.entityCursor||recipe<=0)return null;
            var e=world.entityPool[id];
            if(e.id!=id||!plan.ContainsKey(Key(e.protoId,recipe)))return null;
            var power=FactoryScan.Power(world,e.powerConId);
            var m=new Meter{Entity=id,Model=e.protoId,Recipe=recipe,Pos=e.pos,Cycles=cycles,Extra=extra};
            if(power<DiagnosticClosedLoop.GridThreshold)m.Kind=Fault.Unpowered;
            else if(!running&&blocked>0){m.Kind=Fault.Blocked;m.Item=blocked;}
            else if(!running){
                var f=LDB.recipes.Select(recipe);
                if(f!=null&&served!=null)for(int k=0;k<Math.Min(f.Items.Length,served.Length);k++){
                    if(served[k]<f.ItemCounts[k]){m.Kind=Fault.Input;m.Item=f.Items[k];break;}
                }
            }
            return m;
        }
        IEnumerable<Meter> Match(){
            var sys=world.factorySystem;if(sys==null)yield break;
            for(int i=1;i<sys.assemblerCursor;i++){
                var a=sys.assemblerPool[i];if(a.id!=i||a.recipeId==0)continue;
                if(!nearby&&previous.Contains(a.entityId))continue;
                var m=ReadMachine(a.entityId,a.recipeId,a.cycleCount,a.extraCycleCount,a.replicating,a.served,
                    DiagnosticClosedLoop.BlockedProduct(a.recipeExecuteData,a.produced,a.time,a.recipeType));
                if(m!=null)yield return m;
            }
            for(int i=1;i<sys.labCursor;i++){
                var a=sys.labPool[i];if(a.id!=i||a.recipeId==0||a.researchMode)continue;
                if(!nearby&&previous.Contains(a.entityId))continue;
                var m=ReadMachine(a.entityId,a.recipeId,a.cycleCount,a.extraCycleCount,a.replicating,a.served,
                    DiagnosticClosedLoop.BlockedProduct(a.recipeExecuteData,a.produced,a.time,ERecipeType.Research,a.speedOverride));
                if(m!=null)yield return m;
            }
            if(sys.fractionatorPool!=null&&plan.ContainsKey(Key(GameIds.Fractionator,115)))for(int i=1;i<sys.fractionatorCursor;i++){
                var fr=sys.fractionatorPool[i];if(fr.id!=i||fr.entityId<=0||fr.entityId>=world.entityCursor)continue;
                if(!nearby&&previous.Contains(fr.entityId))continue;
                var e=world.entityPool[fr.entityId];if(e.id!=fr.entityId)continue;
                var power=FactoryScan.Power(world,fr.pcId);
                var m=new Meter{Entity=fr.entityId,Model=GameIds.Fractionator,Recipe=115,Pos=e.pos,Cycles=fr.productOutputTotal};
                if(power<DiagnosticClosedLoop.GridThreshold)m.Kind=Fault.Unpowered;
                else if(!fr.isWorking){
                    if(fr.productOutputCount>=fr.productOutputMax){m.Kind=Fault.Blocked;m.Item=GameIds.Deuterium;}
                    else if(fr.fluidInputCount<=0){m.Kind=Fault.Input;m.Item=GameIds.Hydrogen;}
                    else {m.Kind=Fault.Delivery;m.Item=GameIds.Hydrogen;}
                }
                yield return m;
            }
        }
        // The extra counter is independent of ordinary cycles. Bonus batches
        // create goods without another withdrawal from the return belt.
        internal static long NetOutput(long cycles,long extra,int amount,int returned){
            return cycles*(amount-returned)+extra*amount;
        }
        void MeasureRates(Dictionary<int,long> current,Dictionary<int,long> first,Dictionary<int,long> before,
            double fraction,Dictionary<int,double> result){
            foreach(var item in current){
                long baseline=first[item.Key];
                double amount=item.Value-baseline;
                if(before!=null)amount+=(baseline-before[item.Key])*fraction;
                result[item.Key]=amount*60.0/Seconds;
            }
        }
        void Observe(long start){
            ClearEvidence();
            foreach(var sample in window){
                if(sample.Stops==null)continue;
                double dt=(sample.Tick-Math.Max(sample.From,start))/60.0;
                Observed+=dt;
                foreach(var stop in sample.Stops){
                    double seconds=stop.Count*dt;
                    if(stop.Kind==Fault.Input){
                        Starved+=seconds;
                        double prior;WaitingFor.TryGetValue(stop.Item,out prior);
                        WaitingFor[stop.Item]=prior+seconds;
                    }
                    else if(stop.Kind==Fault.Blocked)Blocked+=seconds;
                    else if(stop.Kind==Fault.Unpowered)Unpowered+=seconds;
                }
            }
        }
        public void Sample(long now){
            if(now>=tick&&tick>=0&&now-tick<60)return;
            if(now<tick||now-tick>DiagnosticClosedLoop.MinuteTicks&&tick>=0)Reset();
            long last=tick;
            tick=now;ambiguous=false;
            var actual=new List<Meter>();
            foreach(var group in Match().GroupBy(m=>Key(m.Model,m.Recipe))){
                int limit=plan[group.Key];
                if(!nearby&&group.Count()>limit){ambiguous=true;continue;}
                actual.AddRange(nearby?group.OrderBy(m=>(m.Pos-center).sqrMagnitude).ThenBy(m=>m.Entity).Take(limit):group.AsEnumerable());
            }
            Count=actual.Count;
            // A partly built line can include all of the final assemblers
            // while missing an entire upstream row. Don't score that subset.
            if(!Complete){Reset();return;}
            if(Count!=bound.Count||actual.Any(m=>!bound.ContainsKey(m.Entity)||bound[m.Entity].Recipe!=m.Recipe||bound[m.Entity].Model!=m.Model||
                (bound[m.Entity].Pos-m.Pos).sqrMagnitude>.1f||bound[m.Entity].Cycles>m.Cycles||bound[m.Entity].Extra>m.Extra))Reset();
            Symptoms.Clear();
            var row=new Reading{Tick=now,From=last};
            // A long sampling gap does not prove a continuous stoppage.
            if(bound.Count>0&&now-last<=180){
                var recurring=actual.Where(m=>m.Kind!=Fault.Other&&
                    bound[m.Entity].Kind==m.Kind&&bound[m.Entity].Item==m.Item);
                foreach(var group in recurring.GroupBy(m=>new{m.Kind,m.Item}))
                    Symptoms.Add(new Diagnosis(group.Key.Kind,group.Min(m=>m.Entity),group.Key.Item,group.Count()));
                row.Stops=Symptoms.ToArray();
            }
            bound.Clear();
            foreach(var m in actual){
                bound.Add(m.Entity,m);
                if(m.Model==GameIds.Fractionator){
                    long qty;row.Items.TryGetValue(GameIds.Deuterium,out qty);
                    row.Items[GameIds.Deuterium]=qty+m.Cycles;
                    continue;
                }
                var r=LDB.recipes.Select(m.Recipe);if(r==null){Reset();return;}
                // Only ordinary completed cycles consume recipe ingredients.
                // Extra output consumes no second batch of inputs. A recipe
                // can appear in several rows, all drawing the same material.
                for(int j=0;j<r.Items.Length;j++){
                    long used;row.Used.TryGetValue(r.Items[j],out used);
                    row.Used[r.Items[j]]=used+m.Cycles*r.ItemCounts[j];
                }
                for(int i=0;i<r.Results.Length;i++){
                    long qty;row.Items.TryGetValue(r.Results[i],out qty);
                    // Recycling consumes the same item only on ordinary cycles.
                    // Deduct each recipe's own return once, never another line's inputs.
                    int returned=0;
                    if(Array.IndexOf(r.Results,r.Results[i])==i)
                        for(int j=0;j<r.Items.Length;j++)
                            if(r.Items[j]==r.Results[i])returned+=r.ItemCounts[j];
                    row.Items[r.Results[i]]=qty+NetOutput(m.Cycles,m.Extra,r.ResultCounts[i],returned);
                }
            }
            // Samples need not land on a second boundary. Keep the two
            // observations bracketing the start of the last 3,600 ticks.
            long start=now-DiagnosticClosedLoop.MinuteTicks;
            Reading prior=null;
            while(window.Count>0&&window.Peek().Tick<start)prior=window.Dequeue();
            if(prior!=null)left=prior;
            window.Enqueue(row);
            var oldest=window.Peek();
            if(oldest.Tick==start)left=null;
            Seconds=left==null?(now-oldest.Tick)/60.0:60;
            Rates.Clear();Consumed.Clear();
            if(Seconds<1)return;
            double fraction=left==null?0:(double)(oldest.Tick-start)/(oldest.Tick-left.Tick);
            MeasureRates(row.Items,oldest.Items,left==null?null:left.Items,fraction,Rates);
            MeasureRates(row.Used,oldest.Used,left==null?null:left.Used,fraction,Consumed);
            Observe(start);
        }
    }
    public sealed partial class Assistant {
        Acceptance liveLine;
        Job boundJob;
        float nextRead;
        void PollLine(){
            if(!hasJob||job.Pages==null||(!job.Pages.Single&&!job.Pages.Modular)||job.Pages.IntegratedMall){liveLine=null;boundJob=null;return;}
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
            var tr=GameMain.localPlanet.factory.transport;if(tr==null||tr.stationPool==null)return 0;
            foreach(var t in tr.stationPool.Take(tr.stationCursor)){
                if(t==null||t.id==0||t.storage==null)continue;
                foreach(var v in t.storage)if(v.itemId==id&&v.localLogic==ELogisticStorage.Supply){
                    if(v.count>0)entity=t.entityId;stock+=v.count;count++;
                }
            }
            return count;
        }
        void Gap(int id,double amount){
            if(!planner.Recipes.ContainsKey(id)){ViewResource(id);return;}
            ToProduct(id);
            if(page!=Page.Calc)return;
            lineUi.Seconds=false;
            rateField.text=RateInput.Show(Math.Min(10000,Math.Max(1e-6,amount)),false);
            Schedule();
            if(amount>10000)Alert("所需 "+Num(amount)+" / 分，已填入单线目标上限 10000 / 分。");
        }
        string StopSummary(Acceptance line){
            if(!line.Complete)return "设备未完整匹配，暂不计算本线实产、配方耗用或停等。";
            if(line.Observed<=0)return "等候连续采样。同一设备连续两次出现相同信号才累计停等。";
            var worst=line.WaitingFor.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).FirstOrDefault();
            string material=worst.Key==0?"":"（最多等 "+World.Name(worst.Key)+" "+Num(Math.Round(worst.Value,1))+"）";
            return "连续停等抽样 "+Num(Math.Round(line.Observed,1))+" 秒    ·    累计台秒    等料 "+
                Num(Math.Round(line.Starved,1))+material+"    出口堵塞 "+Num(Math.Round(line.Blocked,1))+
                "    供电不足 "+Num(Math.Round(line.Unpowered,1));
        }
        void PlantMonitor(PlanSpec intent){
            nextRead=0;PollLine();
            var a=liveLine;
            if(a==null||diagnosticsUi.WatchList.Count==0){Label(body,"等待读取本地生产设备…",32,94,756,50,14,Mute);Rule();return;}
            var r=diagnosticsUi.WatchList[0];int id=r.Item;double target;
            if(!intent.Rates.TryGetValue(id,out target))target=intent.Orders[id];
            double actual=0;bool valid=a.Rates.TryGetValue(id,out actual);
            double model=0;bool simulated=job.Pages.Trial!=null&&job.Pages.Trial.Rate.TryGetValue(id,out model);
            Icon(body,id,36,82,33);Title(body,World.Name(id),79,80,237,36,17);
            Right(body,a.Status,320,80,546,36,13,a.Complete?Teal:Gold);
            var card=Round(body,33,125,839,83,Panel,8);
            bool ready=valid&&a.Seconds>=60&&a.Complete;
            double change=DiagnosticClosedLoop.Deviation(actual,target);
            string[] titles={"规划目标 / 分","本线近 1 分钟实产","偏差","本星近 1 分钟产 / 耗"};
            string[] values={Num(target),ready?Num(actual):!a.Complete?"匹配未齐":"采样中",
                ready?change.ToString("+0.0%;-0.0%;0.0%"):"—",r.Make+" / "+r.Use};
            for(int k=0;k<4;k++){Label(card,titles[k],17+202*k,7,190,26,12,Mute);Title(card,values[k],17+202*k,34,191,37,18);}
            string conclusion=a.Count==0?"待建造或就近选取已有产线":a.Count<a.Total?"仅匹配部分设备，请核对建造进度":
                !ready?"预热采样中":actual>=target*FlowResult.Target?"本线实产达标":"每分钟差 "+Num(target-actual);
            Label(body,conclusion+"    ·    窗口 "+(int)a.Seconds+" 秒，按周期净产计，边界插值，含增产"+
                (simulated?"    ·    满供试算 "+Num(model)+" / 分":""),36,213,834,35,13,Blue);
            bool gap=ready&&actual<target*FlowResult.Target;
            var cause=!a.Complete||ready&&!gap?null:LineCause(a);
            DiagnosisBar(cause,250,!a.Complete?"请靠近厂区选取同配方设备，核对是否包含周边厂区。":
                ready&&!gap?"本线已达标。其他设备可查工厂诊断。":"尚未发现连续两次的停机信号，请检查进料、转运与出货。",true);
            var raw=job.Pages.NetInlets.ToArray();
            Rows(body,"incoming90",32,289,841,116,raw.Length,29,(host,i)=>{
                var e=raw[i];int site;long num;int n=SupplySlots(e.Key,out site,out num);
                var info=Measure(GameMain.localPlanet.factory,e.Key);
                // An ingredient also produced inside the line may be recycled.
                // Gross machine consumption cannot be compared to net imports.
                double used=0;
                bool comparable=ready&&!a.Rates.ContainsKey(e.Key)&&a.Consumed.TryGetValue(e.Key,out used);
                string amount=comparable?CompactRate(used):ready?"不可比":"—";
                Icon(host,e.Key,4,3,22);Label(host,World.Name(e.Key),34,0,128,27,13,Ice);
                Label(host,"配方耗用 "+amount+"   目标 "+CompactRate(e.Value)+" / 分",166,0,253,27,13,Ice);
                Label(host,"本星净产 "+(info.Make-info.Use),425,0,166,27,13,Blue);
                Label(host,n>0?"供应塔 "+n+" 座    库存 "+num:"未发现本地供应塔",595,0,232,27,12,Mute);
            });
            Label(body,StopSummary(a),36,408,834,28,13,Blue);
            Label(body,"按本线普通完成周期折算耗用，未测带头流入。耗用偏低也可能因分拣、堵塞或缺电。回用或非配方用料不直接对比。",36,436,834,26,12,Mute);
            Label(body,"就近匹配可能包含邻厂。本星数据含其他产线，补产前请检查进料带与库存。",36,462,615,30,12,Mute);
            int loc;long count;
            if(cause!=null&&cause.Item>0&&cause.Kind!=Fault.Blocked&&SupplySlots(cause.Item,out loc,out count)>0&&loc>0)
                ButtonAt(body,"定位供应塔  "+count,665,462,205,34,()=>MarkEntity(GameMain.localPlanet.factory,loc),1,13);
            Rule();
            ButtonAt(body,"就近选取",32,519,134,44,()=>{a.Nearby(GameMain.mainPlayer.position);RefreshMonitor();},0,13);
            ButtonAt(body,"重新采样",175,519,127,44,()=>{a.Reset();RefreshMonitor();},0,13);
            ButtonAt(body,"工厂诊断",310,519,125,44,OpenScan,0,13);
            ButtonAt(body,"规划补产",445,519,135,44,gap?(Action)(()=>Gap(id,target-actual)):null,gap?1:4,14);
            ButtonAt(body,"返回建造",675,516,196,49,ResumeJob,2,15);
        }
    }
}
