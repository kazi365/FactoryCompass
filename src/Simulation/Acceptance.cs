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
        // A line that was built with the plugin is known part by part. Any
        // other one is told apart by the machines that were there before.
        readonly HashSet<int> own;
        readonly HashSet<int> previous=new HashSet<int>();
        readonly Dictionary<int,int> plan;
        // How often the same plan may stand here, and how often it does.
        int least=1,most=1;
        internal int Times {get;private set;}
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
        public string Status {get{return (nearby?"附近的同配方设备 ":own!=null?"这次建的设备 ":"建造后新增的设备 ")+Count+" / "+Total+" 台"+(ambiguous?"  ·  同类太多，请靠近厂区点「就近选取」":"");}}
        public Dictionary<int,double> Rates=new Dictionary<int,double>();
        internal readonly Dictionary<int,double> Consumed=new Dictionary<int,double>();
        public Acceptance(PlanetFactory f,ChainSheets pages,HashSet<int> own=null){
            world=f;this.own=own;
            plan=pages.Layouts.Pages.SelectMany(bp=>bp.buildings).Where(b=>b.recipeId>0||b.itemId==GameIds.Fractionator)
                .GroupBy(b=>Key(b.itemId,b.itemId==GameIds.Fractionator?115:b.recipeId)).ToDictionary(g=>g.Key,g=>g.Count());
            Times=1;Total=plan.Values.Sum();
            if(own==null)foreach(var m in Match())previous.Add(m.Entity);
        }
        internal IDictionary<int,int> Recipes {get{return plan;}}
        // After loading, start a fresh observation window on the same machines.
        internal Acceptance(PlanetFactory f,HashSet<int> parts,Dictionary<int,int> recipes){
            world=f;own=parts;plan=recipes;Times=1;Total=plan.Values.Sum();
        }
        bool Other(int entity){return !nearby&&(own!=null?!own.Contains(entity):previous.Contains(entity));}
        public void Nearby(Vector3 pos){
            center=pos;nearby=true;tick=-1;bound.Clear();SetTimes(least);Reset();
        }
        void ClearEvidence(){
            Observed=Starved=Blocked=Unpowered=0;
            WaitingFor.Clear();
        }
        public void Reset(){
            Seconds=0;window.Clear();left=null;Rates.Clear();Consumed.Clear();
            Symptoms.Clear();bound.Clear();ClearEvidence();
        }
        internal void Repeat(int least,int most){
            this.least=least;this.most=most;SetTimes(Math.Max(least,Math.Min(most,Times)));
        }
        void SetTimes(int times){
            if(times==Times)return;
            Times=times;Total=plan.Values.Sum()*times;Reset();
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
        // A component index alone is not an identity. Check its backlink too
        // so a recycled slot cannot contribute to a restored line.
        IEnumerable<KeyValuePair<int,int>> Components(int cursor,Func<EntityData,int> component){
            if(own==null||nearby){
                for(int i=1;i<cursor;i++)yield return new KeyValuePair<int,int>(i,0);
                yield break;
            }
            foreach(int id in own){
                if(id<=0||id>=world.entityCursor)continue;
                var entity=world.entityPool[id];if(entity.id!=id)continue;
                int index=component(entity);
                if(index>0&&index<cursor)yield return new KeyValuePair<int,int>(index,id);
            }
        }
        IEnumerable<Meter> Match(){
            var sys=world.factorySystem;if(sys==null)yield break;
            foreach(var slot in Components(sys.assemblerCursor,x=>x.assemblerId)){
                int i=slot.Key;
                var a=sys.assemblerPool[i];if(slot.Value!=0&&slot.Value!=a.entityId||a.id!=i||a.recipeId==0)continue;
                if(Other(a.entityId))continue;
                var m=ReadMachine(a.entityId,a.recipeId,a.cycleCount,a.extraCycleCount,a.replicating,a.served,
                    DiagnosticClosedLoop.BlockedProduct(a.recipeExecuteData,a.produced,a.time,a.recipeType));
                if(m!=null)yield return m;
            }
            foreach(var slot in Components(sys.labCursor,x=>x.labId)){
                int i=slot.Key;
                var a=sys.labPool[i];if(slot.Value!=0&&slot.Value!=a.entityId||a.id!=i||a.recipeId==0||a.researchMode)continue;
                if(Other(a.entityId))continue;
                var m=ReadMachine(a.entityId,a.recipeId,a.cycleCount,a.extraCycleCount,a.replicating,a.served,
                    DiagnosticClosedLoop.BlockedProduct(a.recipeExecuteData,a.produced,a.time,ERecipeType.Research,a.speedOverride));
                if(m!=null)yield return m;
            }
            if(sys.fractionatorPool!=null&&plan.ContainsKey(Key(GameIds.Fractionator,115)))foreach(var slot in Components(sys.fractionatorCursor,x=>x.fractionatorId)){
                int i=slot.Key;
                var fr=sys.fractionatorPool[i];if(slot.Value!=0&&slot.Value!=fr.entityId||fr.id!=i||fr.entityId<=0||fr.entityId>=world.entityCursor)continue;
                if(Other(fr.entityId))continue;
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
            var groups=Match().GroupBy(m=>Key(m.Model,m.Recipe)).ToList();
            if(!nearby&&most>least)SetTimes(groups.Select(g=>(g.Count()+plan[g.Key]-1)/plan[g.Key]).Concat(new[]{least}).Max(n=>Math.Min(most,n)));
            foreach(var group in groups){
                int limit=plan[group.Key]*Times;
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
            // Built with this plugin: the small window keeps the count.
            if(follow!=null&&follow.Owner==job&&follow.Watch.Meter!=null&&MonitorReady()){boundJob=job;liveLine=follow.Watch.Meter;return;}
            if(Time.unscaledTime<nextRead)return;
            nextRead=Time.unscaledTime+1.15f;
            if(!MonitorReady()){boundJob=null;liveLine=null;return;}
            try{
                if(boundJob!=job){
                    boundJob=job;liveLine=new Acceptance(GameMain.localPlanet.factory,job.Pages);liveLine.Repeat(1,job.Copies);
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
            if(!line.Complete||line.Observed<=0)return "";
            // Machine-seconds mean little to a reader. Give the share of time lost.
            double total=line.Observed*Math.Max(1,line.Total);
            var worst=line.WaitingFor.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).FirstOrDefault();
            Func<string,double,string> part=(name,lost)=>lost/total<.005?"":name+" "+(100*lost/total).ToString("0")+"%";
            string[] parts=new[]{part(worst.Key==0?"等料":"等料（主要是"+World.Name(worst.Key)+"）",line.Starved),
                part("出口堵塞",line.Blocked),part("供电不足",line.Unpowered)}.Where(s=>s!="").ToArray();
            return parts.Length==0?"设备几乎没有停过":"停机时间占比   "+string.Join("  ·  ",parts);
        }
        void PlantMonitor(PlanSpec intent){
            nextRead=0;PollLine();
            var a=liveLine;
            if(a==null||diagnosticsUi.WatchList.Count==0){Center(body,"正在读取本地生产设备…",24,250,856+Wider,50,18,Teal);return;}
            var r=diagnosticsUi.WatchList[0];int id=r.Item;double target;
            if(!intent.Rates.TryGetValue(id,out target))target=intent.Orders[id];
            // Several copies of one sheet are judged together.
            target*=a.Times;
            double actual=0;bool valid=a.Rates.TryGetValue(id,out actual);
            double model=0;bool simulated=job.Pages.Trial!=null&&job.Pages.Trial.Rate.TryGetValue(id,out model);model*=a.Times;
            Icon(body,id,24,72,32);Title(body,World.Name(id),66,70,250,36,18);
            Right(body,a.Status,330,70,550+Wider,36,13,a.Complete?Mute:Gold);
            bool ready=valid&&a.Seconds>=60&&a.Complete;
            bool gap=ready&&actual<target*FlowResult.Target;
            double change=DiagnosticClosedLoop.Deviation(actual,target);
            string[] titles={"目标 / 分","实际 / 分","差距","本星每分钟产出 / 消耗"};
            string[] values={Num(target),ready?Num(actual):a.Complete?"还需 "+Math.Max(1,60-(int)a.Seconds)+" 秒":"—",
                ready?change.ToString("+0.0%;-0.0%;0.0%"):"—",r.Make.ToString("N0")+" / "+r.Use.ToString("N0")};
            for(int k=0;k<4;k++){
                int span=(856+Wider+8)/4;
                var tile=Round(body,24+span*k,114,span-8,72,Panel,8);
                Label(tile,titles[k],14,8,184,20,12,Mute);
                Label(tile,values[k],14,30,184,34,21,k!=1&&k!=2||!ready?Ice:gap?Gold:Teal,TextAnchor.MiddleLeft,true);
            }
            string conclusion=a.Count==0?"还没找到这条产线。建好后会自动识别，已有的产线请靠近后点「就近选取」。":
                a.Count<a.Total?"只找到一部分设备，建完或靠近厂区后再看":
                !ready?"正在统计，满 1 分钟后给出结论":gap?"每分钟少 "+Num(target-actual):"实际产量已达标";
            // The design can fall short even with full inlets. Say so only then.
            if(ready&&simulated&&model<target*FlowResult.Target)conclusion+="。这套方案进料充足时也只有 "+Num(model)+" / 分";
            Label(body,conclusion,24,194,600+Wider/2,28,14,gap?Gold:ready?Teal:Ice);
            Right(body,StopSummary(a),520+Wider/2,194,360+Wider/2,28,12,Mute);
            var cause=!a.Complete||ready&&!gap?null:LineCause(a);
            // A line that meets its target needs no cause, so the table moves up.
            int y=234;
            if(cause!=null||gap||!a.Complete){
                DiagnosisBar(cause,228,!a.Complete?"选取时只认同配方设备，旁边的同类产线也可能被算进来。":
                    "还没发现停机原因，请检查进料、转运和出货。",true);
                y=280;
            }
            var raw=job.Pages.NetInlets.ToArray();
            if(raw.Length>0){
                Title(body,"进料",24,y,160,26,14);
                Label(body,ready?"每分钟用量 / 需要":"每分钟需要",224+Wider/6,y,190,26,12,Ghost);
                Label(body,"本星余缺",444+Wider/3,y,150,26,12,Ghost);
                Right(body,"本星供应塔",604+Wider,y,264,26,12,Ghost);
            }
            Rows(body,"incoming90",24,y+28,856+Wider,480+Taller-y-28,raw.Length,34,(host,i)=>{
                var e=raw[i];int site;long num;int n=SupplySlots(e.Key,out site,out num);
                var info=Measure(GameMain.localPlanet.factory,e.Key);
                // An ingredient also produced inside the line may be recycled.
                // Gross machine consumption cannot be compared to net imports.
                double used=0,need=e.Value*a.Times;
                bool comparable=ready&&!a.Rates.ContainsKey(e.Key)&&a.Consumed.TryGetValue(e.Key,out used);
                var row=Round(host,0,0,host.sizeDelta.x,31,RowTone(i),6);
                Icon(row,e.Key,8,4,23);Label(row,World.Name(e.Key),40,0,150+Wider/6,31,13,Ice);
                Label(row,(!ready?"":comparable?CompactRate(used)+" / ":"—  / ")+CompactRate(need),200+Wider/6,0,210,31,13,comparable&&used<need*FlowResult.Target?Gold:Ice);
                long net=info.Make-info.Use;
                Label(row,info.Make+info.Use==0?"—":net<0?"缺 "+(-net).ToString("N0"):net>0?"余 "+net.ToString("N0"):"持平",420+Wider/3,0,150,31,13,net<0?Gold:Mute);
                Right(row,n>0?n+" 座，有 "+num.ToString("N0"):"没有",580+Wider/3,0,row.sizeDelta.x-592-Wider/3,31,13,n>0?Mute:Ghost);
            });
            Label(body,"每 3 秒统计一次最近 1 分钟。用量按已完成的生产周期折算，不是传送带流量；本星余缺包含其他产线。",24,488+Taller,856+Wider,24,12,Ghost);
            HintOn(ButtonAt(body,"就近选取",24,522+Taller,104,42,()=>{a.Nearby(GameMain.mainPlayer.position);RefreshMonitor();},0,13),"把离你最近的同配方设备当作这条产线来统计");
            HintOn(ButtonAt(body,"重新采样",136,522+Taller,104,42,()=>{a.Reset();RefreshMonitor();},0,13),"清空已有统计，重新计满 1 分钟");
            int left=248;
            if(gap){ButtonAt(body,"规划补产",left,522+Taller,104,42,()=>Gap(id,target-actual),0,13);left+=112;}
            int loc;long count;
            if(cause!=null&&cause.Item>0&&cause.Kind!=Fault.Blocked&&SupplySlots(cause.Item,out loc,out count)>0&&loc>0)
                ButtonAt(body,"定位供应塔",left,522+Taller,116,42,()=>MarkEntity(GameMain.localPlanet.factory,loc),0,13);
            ButtonAt(body,"返回建造",690+Wider,522+Taller,190,42,ResumeJob,2,14);
        }
    }
}
