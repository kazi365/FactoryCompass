using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        IEnumerator<int> diagnosticSample;
        PlanetFactory samplingFactory;
        // Locating hides the panel. Keep the findings for the way back.
        bool resumeScan;
        void HideForMarker(){
            bool keep=ViewingMonitor(MonitorTab.Diagnostics)&&diagnosticsUi.Scan!=null&&diagnosticsUi.Scan.Factory!=null;
            if(diagnosticSample!=null){diagnosticSample.Dispose();diagnosticSample=null;}
            Hide();resumeScan=keep;
        }
        bool ScanKept(){
            return resumeScan&&World.Playing&&GameMain.localPlanet!=null&&diagnosticsUi.Scan!=null&&
                diagnosticsUi.Scan.Recent(GameMain.localPlanet.factory,GameMain.gameTick);
        }
        void ResetDiagnosticSample(){
            if(diagnosticSample!=null)diagnosticSample.Dispose();
            diagnosticSample=null;samplingFactory=null;rankedScan=null;
            diagnosticsUi.Scan=new FactoryScan();diagnosticsUi.DiagnosticBalance=null;
            focus.Clear();surplus.Clear();rankedCount=0;SelectIssue(null,true);
        }
        // What was found while the panel was closed is on the page at once.
        void OpenScan(){
            scanDetails=false;SelectIssue(null,true);rankedScan=null;
            diagnosticsUi.DiagnosticTab=0;Top("scan");
            ReadScan();ShowMonitor(MonitorTab.Diagnostics);
        }
        void Resample(){ResetDiagnosticSample();OpenScan();}
        void ReadScan(bool viewed=true){
            if(viewed)diagnosticsUi.ScanTime=Time.unscaledTime+.1f;
            var f=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            if(diagnosticsUi.Scan==null||samplingFactory!=f||diagnosticsUi.Scan.Factory!=null&&diagnosticsUi.Scan.Factory!=f){
                ResetDiagnosticSample();samplingFactory=f;if(viewed)Dirty();
            }
            if(f==null||diagnosticSample!=null||!diagnosticsUi.Scan.Due(f,GameMain.gameTick,viewed))return;
            diagnosticSample=CollectDiagnostics(f,GameMain.gameTick).GetEnumerator();
        }
        // The recipe catalog and unmodified machine speeds belong to the
        // plugin's planner. Never cache the factory or a live entity here.
        Dictionary<int,Formula> diagnosticRecipes;
        Dictionary<int,double> diagnosticSpeeds;
        IEnumerable<int> CollectDiagnostics(PlanetFactory f,long tick){
            var next=new FactoryScan();var balance=new PlantBalance();
            if(diagnosticRecipes==null)diagnosticRecipes=planner.Recipes.Values.SelectMany(v=>v).Concat(planner.Loops.Values)
                .GroupBy(q=>q.Id).ToDictionary(q=>q.Key,q=>q.First());
            if(diagnosticSpeeds==null)diagnosticSpeeds=planner.Machines.Values.SelectMany(q=>q).GroupBy(m=>m.Id).ToDictionary(q=>q.Key,q=>(double)q.First().Speed);
            Action<int,int> register=(entity,recipe)=>{
                if(entity<1||entity>=f.entityCursor||f.entityPool[entity].id!=entity)return;
                Formula form;double speed;
                if(diagnosticRecipes.TryGetValue(recipe,out form)&&diagnosticSpeeds.TryGetValue(f.entityPool[entity].protoId,out speed))
                    balance.Count(form,speed);
            };
            foreach(var step in next.Sample(f,tick,diagnosticsUi.Scan,register))yield return step;
            if(next.Samples==0)yield break;
            yield return 0;
            diagnosticsUi.Scan=next;diagnosticsUi.DiagnosticBalance=balance;
        }
        // The ranking and the scan it came from must change together, the page
        // reads both.
        FactoryScan rankedScan;
        void RankScan(){
            var scan=diagnosticsUi.Scan;
            if(scan==null||scan==rankedScan||scan.Factory==null)return;
            rankedScan=scan;UpdateFocus(scan);
            // The acceptance page draws itself every three seconds.
            if(ViewingMonitor(MonitorTab.Diagnostics))Dirty();
        }
        // Nobody asked for this reading, so a failure must neither close the
        // panel nor come back every frame.
        float quietAfter;
        void ReadQuietly(PlanetFactory f,long deadline){
            if(Time.unscaledTime<quietAfter)return;
            try{
                if(samplingFactory!=f||diagnosticsUi.Scan==null||
                    (diagnosticSample==null&&diagnosticsUi.Scan.Due(f,GameMain.gameTick,false)))ReadScan(false);
                if(diagnosticSample!=null)ScanBudget.Step(ref diagnosticSample,ScanBudget.Quiet(deadline));
            }catch(Exception ex){
                quietAfter=Time.unscaledTime+60;
                ResetDiagnosticSample();
                Logger.LogWarning("Background diagnosis paused for a minute: "+ex);
            }
        }
        void DiagnosticTick(long deadline){
            if(worldRead!=null){
                if(!visible||!ViewingMonitor(MonitorTab.Supply)||!Here(reportSession)){
                    worldRead.Dispose();worldRead=null;
                }else ScanBudget.Step(ref worldRead,deadline);
            }
            if(!visible&&resumeScan){
                if(ScanKept())return;
                resumeScan=false;
            }
            bool priority=ViewingMonitor(MonitorTab.Diagnostics);
            var f=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            if(f==null){
                // Do not hold on to a planet or a save that was left.
                if(diagnosticsUi.Scan==null||samplingFactory!=null){
                    ResetDiagnosticSample();
                    if(visible&&page==Page.Monitor)Dirty();
                }
                return;
            }
            if(!visible||!priority&&!ViewingMonitor(MonitorTab.Acceptance)){ReadQuietly(f,deadline);return;}
            if(samplingFactory!=f||diagnosticsUi.Scan==null)ReadScan();
            if(diagnosticCamera.Dragging)return;
            if(priority&&inventoryRead!=null)ScanBudget.Step(ref inventoryRead,deadline);
            ScanBudget.Step(ref diagnosticSample,deadline);
            RankScan();
            if(priority&&diagnosticCamera.Tick(deadline))Dirty();
        }
        double Shortage(int id){
            return diagnosticsUi.DiagnosticBalance==null?0:Math.Max(0,PlantBalance.At(diagnosticsUi.DiagnosticBalance.Use,id)-PlantBalance.At(diagnosticsUi.DiagnosticBalance.Make,id));
        }
        bool IsSurplus(Observation r){return surplus.Any(f=>f.Kind==r.Kind&&f.Item==r.Item&&f.Entities.Contains(r.Entity));}
        string UpgradeTip(Observation r){
            if(IsSurplus(r))return "富余设备在等，本星下游不缺";
            double rate=Shortage(r.Item);
            if(r.Group!=2||rate<.01||!planner.Recipes.ContainsKey(r.Item))return r.Tip;
            var recipe=planner.Recipes[r.Item].FirstOrDefault(q=>World.Known(q.Id)&&q.Out.Length==1&&Family(q.Type)>=0);
            if(recipe==null)return r.Tip;
            var options=planner.Machines[recipe.Type].Where(v=>World.Item(v.Id)).OrderByDescending(v=>World.Have(v.Id)>0).ThenByDescending(v=>v.Speed);
            var m=options.FirstOrDefault();if(m==null)return r.Tip;
            var unit=m.Speed*3600*recipe.Amount(r.Item)/recipe.Ticks;
            if(unit<=0)return r.Tip;
            return "全开时缺 "+Num(rate)+" / 分，大约再加 "+Math.Ceiling(rate/unit)+" 台"+World.Name(m.Id);
        }
        Diagnosis WithDeficit(Fault kind,int entity,int item,int count,double projected=0){
            if(kind!=Fault.Input&&kind!=Fault.Matrix)return new Diagnosis(kind,entity,item,count);
            var stats=Measure(diagnosticsUi.Scan.Factory,item);
            return DiagnosticClosedLoop.Input(kind,entity,item,count,stats.Make,stats.Use,Shortage(item),projected);
        }
        Diagnosis PlanetCause(){
            var scan=diagnosticsUi.Scan;
            if(scan==null||scan.Factory==null)return null;
            // Same order as the priority page, or the two pages contradict.
            // Surplus machines rank last and are not a cause.
            var top=focus.FirstOrDefault(i=>!i.Fresh);
            if(top==null||top.Spare)return null;
            return top.Kind==Fault.Grid?scan.PowerIssue:
                WithDeficit(top.Kind,top.Entities.FirstOrDefault(),Subject(top),top.Entities.Count);
        }
        string NoCause(string none){
            return focus.Count>0&&focus[0].Spare?"没有要紧的问题。只有富余设备在等料，本星下游不缺。":none;
        }
        Diagnosis LineCause(Acceptance line){
            var scan=diagnosticsUi.Scan;
            if(!line.Complete||scan==null||scan.Factory==null)return null;
            var causes=new List<Diagnosis>();
            foreach(var s in line.Symptoms){
                if(s.Kind==Fault.Unpowered&&scan.PowerIssue!=null&&FactoryScan.HasDeficit(scan.Factory,s.Entity))
                    return scan.PowerIssue;
                if(s.Kind!=Fault.Input){causes.Add(s);continue;}
                // An unrelated tower waiting on this planet or a low final
                // rate does not establish a shortfall at this line's inlet.
                // Keep the observed machine as the navigation target. Planet
                // totals remain available separately as a top-up reference.
                causes.Add(WithDeficit(s.Kind,s.Entity,s.Item,s.Count));
            }
            return DiagnosticClosedLoop.Primary(causes);
        }
        string DiagnosisText(Diagnosis c){
            string item=c.Item>0?World.Name(c.Item):"";
            string rate=c.Amount>0?"  ·  "+c.Basis+" "+Num(c.Amount)+" / 分":"";
            switch(c.Kind){
                case Fault.Grid:return "本星 "+c.Count+" 个电网缺 "+Num(c.Amount)+" MW  ·  "+c.Basis;
                case Fault.Unpowered:return c.Count+" 台设备缺电，检查电力塔有没有连上、覆盖到";
                case Fault.GeneratorFuel:return c.Count+" 台发电机缺"+(item==""?"燃料":item);
                case Fault.Vessel:return "本星 "+c.Count+" 座塔在等"+item+"，两端都没有运输船";
                case Fault.Drone:return "本星 "+c.Count+" 座塔在等"+item+"，两端都没有运输机";
                case Fault.Range:return "本星 "+c.Count+" 座塔在等"+item+"，运输机飞不到供货的塔";
                case Fault.Delivery:return "本星 "+c.Count+" 个配送箱在等"+item+"，检查配送设置";
                case Fault.Warper:return c.Count+" 座星际塔缺翘曲器";
                case Fault.Matrix:return c.Count+" 台研究站缺"+item+rate;
                case Fault.Blocked:return c.Count+" 台设备的"+item+"送不出去，检查下游和仓储";
                case Fault.Input:return c.Count+" 台设备在等"+item+(rate.Length==0?"，检查进料带和分拣器":rate);
                default:return "检查"+item+"的回流带和出口";
            }
        }
        void DiagnosisBar(Diagnosis cause,int y,string empty,bool line=false){
            var bar=Round(body,24,y,856+Wider,42,cause==null?C(0x132337,.98f):AmberBg,7);
            if(cause==null){Label(bar,empty,14,0,828+Wider,42,13,Mute);return;}
            Label(bar,line?"停机原因":"先处理",14,0,64,42,12,Gold,TextAnchor.MiddleLeft,true);
            Label(bar,DiagnosisText(cause),84,0,550+Wider,42,13,Ice);
            int at=846+Wider;
            Action<string,Action> act=(caption,go)=>{at-=94;ButtonAt(bar,caption,at,6,88,30,go,0,13);};
            if(cause.Action==Remedy.AddPower)act("规划补电",()=>OpenPower(cause.Amount));
            else if(cause.Action==Remedy.MakeItem){
                if(planner.Recipes.ContainsKey(cause.Item))act("规划补产",()=>Gap(cause.Item,cause.Amount));
                else act("查看矿源",()=>ViewResource(cause.Item));
            }
            if(cause.Entity>0)act("定位设备",()=>MarkEntity(diagnosticsUi.Scan.Factory,cause.Entity));
        }
        void InspectItem(Observation row){
            var cause=WithDeficit(row.Kind,row.Entity,row.Item,row.Count);
            if(cause.Action==Remedy.MakeItem)Gap(cause.Item,cause.Amount);
            else ToProduct(row.Item);
        }
        void ScanView(){
            Section("工厂诊断");
            if(diagnosticsUi.Scan.Factory==null){
                if(diagnosticSample!=null){
                    Center(body,"正在检查本星设施…",45,246,814+Wider,56,18,Teal);return;
                }
                MapIcon(Round(body,416+Wider/2,172,72,72,Panel,12),GameIds.Dispenser,16,16,40);
                Center(body,"降落到行星后再打开工厂诊断",45,262,814+Wider,42,21,Ice,true);
                Center(body,"会检查供电、等料、积货和配送，告诉你哪台设备停了、缺什么、该先做什么",42,304,820+Wider,34,13,Mute);
                return;
            }
            if(!scanDetails){PriorityView();return;}
            var found=diagnosticsUi.Scan.Found;
            Options(body,24,72,856+Wider,36,new[]{"全部","供电","等料","积货","物流"}.Select((name,g)=>{
                    int n=found.Count(q=>g==0||q.Group==g);
                    return n>0?name+"  "+n:name;
                }).ToArray(),diagnosticsUi.DiagnosticTab,
                delegate(int k){diagnosticsUi.DiagnosticTab=k;Top("scan");Dirty();},14);
            // Surplus machines come last here as well.
            var rows=found.Where(q=>diagnosticsUi.DiagnosticTab==0||q.Group==diagnosticsUi.DiagnosticTab).OrderBy(IsSurplus).ToList();
            Rows(body,"scan",24,124,856+Wider,376+Taller,rows.Count,54,(host,i)=>{
                var r=rows[i];
                var row=Round(host,0,0,host.sizeDelta.x,49,Panel,7);
                Icon(row,r.Item==0?GameIds.BeltI:r.Item,11,11,27);
                string item=r.Item==0?"传送带":World.Name(r.Item);
                string detail=r.Group==1&&r.Note=="供电不足"?"供电只有 "+r.Value+"%":r.Note+(r.Item==0?" "+r.Value+"%":"");
                if(r.Group==2)detail=r.Kind==Fault.Matrix?"研究站缺矩阵":World.Name(r.Product)+"在等它";
                detail=r.Count+(r.Item==0?" 处":" 台")+"  ·  "+(r.Hits<3?"刚发现  ·  ":"")+detail;
                Title(row,item,50,3,300,23,15);
                Label(row,detail,372,3,344+Wider/2,23,13,IsSurplus(r)?Mute:r.Group<=2?Gold:Blue);
                string dist="";
                var f=diagnosticsUi.Scan.Factory;
                if(r.Entity>0&&r.Entity<f.entityCursor&&f.entityPool[r.Entity].id==r.Entity){
                    var pos=f.entityPool[r.Entity].pos;
                    dist=Mathf.RoundToInt(Vector3.Distance(pos,GameMain.mainPlayer.position))+" 米外";
                }
                Label(row,dist,50,25,300,20,12,Mute);
                Label(row,UpgradeTip(r),372,25,344+Wider/2,20,12,Mute);
                float edge=row.sizeDelta.x-10;
                // More output only helps where something is missing.
                bool lacking=r.Kind==Fault.Input||r.Kind==Fault.Matrix||r.Kind==Fault.GeneratorFuel||r.Kind==Fault.Warper||r.Kind==Fault.Delivery;
                if(lacking&&r.Item>0&&planner.Recipes.ContainsKey(r.Item))
                    ButtonAt(row,"规划产线",edge-164,9,92,31,delegate{InspectItem(r);},0,13);
                if(r.Entity>0)ButtonAt(row,"定位",edge-64,9,64,31,delegate{MarkEntity(f,r.Entity);},0,13);
            });
            if(rows.Count==0)Center(body,diagnosticsUi.Scan.Settled?"没有发现持续异常":WatchTime(diagnosticsUi.Scan)+"…",24,250,856+Wider,60,18,Teal);
            DiagnosticActions("返回重点",false);
            // What was covered, so that an empty list can be trusted.
            var scan=diagnosticsUi.Scan;
            string covered=string.Join(" · ",new[]{Tally("加工",scan.Workshops),Tally("研究站",scan.Labs),Tally("物流塔",scan.Stations),
                Tally("需求箱",scan.Boxes),Tally("传送带",scan.Paths)}.Where(s=>s!="").ToArray());
            Right(body,covered==""?"":"已检查   "+covered+(scan.Partial?"（传送带分批查）":""),320,516+Taller,560+Wider,45,12,Ghost);
        }
        static string Tally(string name,int count){return count>0?name+" "+count:"";}
    }
}
