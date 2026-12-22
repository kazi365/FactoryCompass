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
            diagnosticSample=null;samplingFactory=null;
            diagnosticsUi.Scan=new FactoryScan();diagnosticsUi.DiagnosticBalance=null;
            focus.Clear();surplus.Clear();rankedCount=0;SelectIssue(null,true);
        }
        void OpenScan(){
            scanDetails=false;ResetDiagnosticSample();
            diagnosticsUi.DiagnosticTab=0;Top("scan");
            ReadScan();ShowMonitor(MonitorTab.Diagnostics);
        }
        void ReadScan(){
            diagnosticsUi.ScanTime=Time.unscaledTime+1.35f;
            var f=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            if(diagnosticsUi.Scan==null||samplingFactory!=f||diagnosticsUi.Scan.Factory!=null&&diagnosticsUi.Scan.Factory!=f){
                ResetDiagnosticSample();samplingFactory=f;Dirty();
            }
            if(f==null||diagnosticSample!=null||!diagnosticsUi.Scan.Due(f,GameMain.gameTick))return;
            diagnosticSample=CollectDiagnostics(f,GameMain.gameTick).GetEnumerator();
        }
        IEnumerable<int> CollectDiagnostics(PlanetFactory f,long tick){
            var next=new FactoryScan();var balance=new PlantBalance();
            var types=planner.Recipes.Values.SelectMany(v=>v).Concat(planner.Loops.Values)
                .GroupBy(q=>q.Id).ToDictionary(q=>q.Key,q=>q.First());
            var speeds=planner.Machines.Values.SelectMany(q=>q).GroupBy(m=>m.Id).ToDictionary(q=>q.Key,q=>q.First().Speed);
            Action<int,int> register=(entity,recipe)=>{
                if(entity<1||entity>=f.entityCursor||f.entityPool[entity].id!=entity)return;
                Formula form;double speed;
                if(types.TryGetValue(recipe,out form)&&speeds.TryGetValue(f.entityPool[entity].protoId,out speed))
                    balance.Count(form,speed);
            };
            foreach(var step in next.Sample(f,tick,diagnosticsUi.Scan,register))yield return step;
            if(next.Samples==0)yield break;
            yield return 0;
            diagnosticsUi.Scan=next;diagnosticsUi.DiagnosticBalance=balance;
            UpdateFocus(next);Dirty();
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
            if(!visible||!World.Playing||!priority&&!ViewingMonitor(MonitorTab.Acceptance)){
                if(samplingFactory!=null&&(!visible||!World.Playing||!trail.Contains(Page.Monitor)&&page!=Page.Monitor))
                    ResetDiagnosticSample();
                return;
            }
            var f=GameMain.localPlanet==null?null:GameMain.localPlanet.factory;
            if(samplingFactory!=f||diagnosticsUi.Scan==null)ReadScan();
            if(diagnosticCamera.Dragging)return;
            if(priority&&inventoryRead!=null)ScanBudget.Step(ref inventoryRead,deadline);
            ScanBudget.Step(ref diagnosticSample,deadline);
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
            return "名义缺 "+Num(rate)+" / 分，约 "+Math.Ceiling(rate/unit)+" 台"+World.Name(m.Id);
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
            var top=focus.FirstOrDefault();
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
            string rate=c.Amount>0?"   ·   "+c.Basis+" "+Num(c.Amount)+" / 分":"";
            switch(c.Kind){
                case Fault.Grid:return "本星 "+c.Count+" 个电网缺 "+Num(c.Amount)+" MW   ·   "+c.Basis;
                case Fault.Unpowered:return c.Count+" 台设备缺电，请核对所在电网和覆盖";
                case Fault.GeneratorFuel:return c.Count+" 台发电机缺燃料   "+item;
                case Fault.Vessel:return "本星 "+c.Count+" 座塔等 "+item+"，两端未见运输船";
                case Fault.Drone:return "本星 "+c.Count+" 座塔等 "+item+"，两端未见运输机";
                case Fault.Range:return "本星 "+c.Count+" 座塔等 "+item+"，本地运输范围不足";
                case Fault.Delivery:return "本星 "+c.Count+" 个配送箱等 "+item+"，请核对配送设置";
                case Fault.Warper:return c.Count+" 座星际塔缺翘曲器";
                case Fault.Matrix:return c.Count+" 台研究站缺 "+item+rate;
                case Fault.Blocked:return c.Count+" 台设备堵在 "+item+" 出口，检查下游和仓储";
                case Fault.Input:return c.Count+" 台设备等 "+item+(rate.Length==0?"，检查进料带和分拣器":rate);
                default:return "检查 "+item+" 回流带和出口";
            }
        }
        void DiagnosisBar(Diagnosis cause,int y,string empty,bool line=false){
            if(cause==null){Label(body,empty,36,y,831,34,13,Mute);return;}
            Label(body,(line?"连续信号   ":"首要原因   ")+DiagnosisText(cause),36,y,538,34,13,Gold);
            if(cause.Entity>0)ButtonAt(body,"定位设备",582,y,116,34,
                ()=>MarkEntity(diagnosticsUi.Scan.Factory,cause.Entity),0,13);
            if(cause.Action==Remedy.AddPower)
                ButtonAt(body,"规划补电",708,y,161,34,()=>OpenPower(cause.Amount),1,14);
            else if(cause.Action==Remedy.MakeItem){
                if(planner.Recipes.ContainsKey(cause.Item))
                    ButtonAt(body,"规划补产",708,y,161,34,()=>Gap(cause.Item,cause.Amount),1,14);
                else ButtonAt(body,"查看矿源",708,y,161,34,()=>ViewResource(cause.Item),0,14);
            }
        }
        void InspectItem(Observation row){
            var cause=WithDeficit(row.Kind,row.Entity,row.Item,row.Count);
            if(cause.Action==Remedy.MakeItem)Gap(cause.Item,cause.Amount);
            else ToProduct(row.Item);
        }
        void ScanView(){
            Section("工厂诊断",diagnosticsUi.Scan.Factory==null?"只读检查":"本星  ·  采样 "+diagnosticsUi.Scan.Samples+" 次");
            if(diagnosticsUi.Scan.Factory==null){
                if(diagnosticSample!=null){
                    Center(body,"正在分帧检查本星设施…",45,246,814,56,19,Teal);return;
                }
                Icon(body,GameIds.Dispenser,413,165,78);
                Center(body,"降落到行星，再打开工厂诊断",45,246,814,56,22,Ice,true);
                Center(body,"连续观察供电、等料、积货和配送。选择缺少的零件可直接规划产线。",42,309,820,49,16,Mute);
                return;
            }
            if(!scanDetails){PriorityView();return;}
            Options(body,32,75,840,33,new[]{"全部","供电","等料","积货","物流"},diagnosticsUi.DiagnosticTab,
                delegate(int k){diagnosticsUi.DiagnosticTab=k;Top("scan");Dirty();},16);
            // Surplus machines come last here as well.
            var rows=diagnosticsUi.Scan.Rows.Where(q=>diagnosticsUi.DiagnosticTab==0||q.Group==diagnosticsUi.DiagnosticTab).OrderBy(IsSurplus).ToList();
            DiagnosisBar(PlanetCause(),114,NoCause("本星暂无持续异常。电网缺口按各电网当前缺额求和。"));
            Rows(body,"scan",32,155,840,290,rows.Count,46,(host,i)=>{
                var r=rows[i];
                var row=Round(host,0,0,host.sizeDelta.x,43,RowTone(i),5);
                Icon(row,r.Item==0?GameIds.BeltI:r.Item,9,9,25);
                string item=r.Item==0?"传送带":World.Name(r.Item);
                string detail=r.Note+(r.Item==0||r.Group==1&&r.Note=="供电不足"?" "+r.Value+"%":"")+"    × "+r.Count;
                if(r.Group==2)detail=(r.Kind==Fault.Matrix?"科研缺矩阵":World.Name(r.Product)+" 等料")+"    × "+r.Count;
                Title(row,item,45,0,225,22,15);
                Label(row,detail,278,0,333,22,13,IsSurplus(r)?Mute:r.Group<=2?Gold:Blue);
                string dist="";
                var f=diagnosticsUi.Scan.Factory;
                if(r.Entity>0&&r.Entity<f.entityCursor&&f.entityPool[r.Entity].id==r.Entity){
                    var pos=f.entityPool[r.Entity].pos;
                    dist="   距你 "+Mathf.RoundToInt(Vector3.Distance(pos,GameMain.mainPlayer.position))+" 米";
                }
                Label(row,"示例 #"+r.Entity+dist,45,21,226,21,12,Mute);
                Label(row,UpgradeTip(r),278,21,326,21,12,Mute);
                if(r.Entity>0)ButtonAt(row,"定位",614,6,91,31,delegate{MarkEntity(f,r.Entity);},0,15);
                if(r.Item>0&&planner.Recipes.ContainsKey(r.Item))
                    ButtonAt(row,"规划产线",713,6,104,31,delegate{InspectItem(r);},1,15);
            });
            if(rows.Count==0)Center(body,diagnosticsUi.Scan.Settled?"本次未发现持续异常":WatchTime(diagnosticsUi.Scan)+"…",32,237,840,83,18,Teal);
            Label(body,"加工 "+diagnosticsUi.Scan.Workshops+"    研究站 "+diagnosticsUi.Scan.Labs+"    物流塔 "+diagnosticsUi.Scan.Stations+"    需求箱 "+diagnosticsUi.Scan.Boxes+"    "+(diagnosticsUi.Scan.Partial?"轮查":"带路 ")+diagnosticsUi.Scan.Paths+" 条    ·    高密度不一定堵塞",36,449,835,40,14,Mute);
            Rule();ButtonAt(body,"重新采样",32,519,151,46,OpenScan,0,16);
            Center(body,"共 "+rows.Count+" 项",301,517,295,49,13,Mute);
            ButtonAt(body,"返回重点",703,519,170,46,()=>{scanDetails=false;Dirty();},1,15);
        }
    }
}
