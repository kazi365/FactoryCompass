using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        void OpenScan(){
            diagnosticsUi.Scan=new FactoryScan();diagnosticsUi.DiagnosticTab=0;Top("scan");
            ReadScan();ShowMonitor(MonitorTab.Diagnostics);
        }
        void ReadScan(){
            if(diagnosticsUi.Scan==null)diagnosticsUi.Scan=new FactoryScan();
            diagnosticsUi.ScanTime=Time.unscaledTime+1.35f;
            var f=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            if(f==null){if(diagnosticsUi.Scan.Factory!=null){diagnosticsUi.Scan=new FactoryScan();Dirty();}return;}
            var last=diagnosticsUi.Scan.Factory;
            int prev=diagnosticsUi.Scan.Samples;
            diagnosticsUi.Scan.Read(f,GameMain.gameTick);
            if(diagnosticsUi.Scan.Samples==prev&&last==diagnosticsUi.Scan.Factory)return;
            if(diagnosticsUi.Scan.Samples==1||diagnosticsUi.DiagnosticBalance==null||diagnosticsUi.Scan.Samples%6==0)diagnosticsUi.DiagnosticBalance=ReadPlanet();
            Dirty();
        }
        double Shortage(int id){
            return diagnosticsUi.DiagnosticBalance==null?0:Math.Max(0,PlantBalance.At(diagnosticsUi.DiagnosticBalance.Use,id)-PlantBalance.At(diagnosticsUi.DiagnosticBalance.Make,id));
        }
        string UpgradeTip(Observation r){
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
            return scan.PowerIssue??DiagnosticClosedLoop.Primary(scan.Rows.Where(r=>r.Kind!=Fault.Other)
                .Select(r=>WithDeficit(r.Kind,r.Entity,r.Item,r.Count)));
        }
        Diagnosis LineCause(Acceptance line,double lost){
            var scan=diagnosticsUi.Scan;
            if(scan==null||scan.Factory==null)return null;
            var causes=new List<Diagnosis>();
            foreach(var s in line.Symptoms){
                if(s.Kind==Fault.Unpowered&&scan.PowerIssue!=null&&FactoryScan.HasDeficit(scan.Factory,s.Entity))
                    return scan.PowerIssue;
                if(s.Kind!=Fault.Input){causes.Add(s);continue;}
                double need;
                if(!job.Pages.NetInlets.TryGetValue(s.Item,out need))
                    job.Pages.Capacity.TryGetValue(s.Item,out need);
                causes.Add(WithDeficit(s.Kind,s.Entity,s.Item,s.Count,need*lost));
                // A matching tower is a lead on this planet, not proof that
                // the observed input belt is physically connected to it.
                if(scan.Rows.Any(row=>row.Kind==Fault.Warper))causes.Add(scan.MissingWarper(s.Item));
                foreach(var row in scan.Rows)
                    if(row.Item==s.Item&&(row.Kind==Fault.Vessel||row.Kind==Fault.Drone))
                        causes.Add(new Diagnosis(row.Kind,row.Entity,row.Item,row.Count));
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
                case Fault.Warper:return c.Count+" 座星际塔缺翘曲器";
                case Fault.Matrix:return c.Count+" 台研究站缺 "+item+rate;
                case Fault.Blocked:return c.Count+" 台设备堵在 "+item+" 出口，检查下游和仓储";
                case Fault.Input:return c.Count+" 台设备等 "+item+(rate.Length==0?"，检查进料带和分拣器":rate);
                default:return "检查 "+item+" 回流带和出口";
            }
        }
        // The main cause is the one place on the page allowed to look urgent.
        void DiagnosisBar(Diagnosis cause,int y,string empty){
            if(cause==null){
                var calm=Round(body,32,y-1,840,36,Panel,8);
                Label(calm,"✓  "+empty,14,0,800,36,13,Teal);
                return;
            }
            var bar=Round(body,32,y-1,840,36,C(0x2b2617),8);
            Round(bar,0,0,4,36,Gold,2);
            Label(bar,"首要原因",14,0,70,36,13,Gold,TextAnchor.MiddleLeft,true);
            Label(bar,DiagnosisText(cause),86,0,462,36,13,Ice);
            if(cause.Entity>0)ButtonAt(bar,"定位设备",550,3,116,30,
                ()=>MarkEntity(diagnosticsUi.Scan.Factory,cause.Entity),0,13);
            if(cause.Action==Remedy.AddPower)
                ButtonAt(bar,"一键补电",676,3,161,30,()=>OpenPower(cause.Amount),1,13);
            else if(cause.Action==Remedy.MakeItem){
                if(planner.Recipes.ContainsKey(cause.Item))
                    ButtonAt(bar,"一键补产差额",676,3,161,30,()=>Gap(cause.Item,cause.Amount),1,13);
                else ButtonAt(bar,"查看矿源",676,3,161,30,()=>ViewResource(cause.Item),0,13);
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
                Icon(body,GameIds.Dispenser,413,165,78);
                Center(body,"降落到行星后开始诊断",45,246,814,56,22,Ice,true);
                Center(body,"持续观察供电、等料、积货和物流。缺什么零件，可以直接去规划产线。",42,309,820,49,14,Mute);
                return;
            }
            // Each filter says how many problems it holds before it is clicked.
            string[] groups={"全部","供电","等料","积货","物流"};
            var all=diagnosticsUi.Scan.Rows;
            var captions=groups.Select((g,k)=>{int n=k==0?all.Count:all.Count(q=>q.Group==k);return n>0?g+"  "+n:g;}).ToArray();
            Options(body,32,75,840,33,captions,diagnosticsUi.DiagnosticTab,
                delegate(int k){diagnosticsUi.DiagnosticTab=k;Top("scan");Dirty();},14);
            var rows=all.Where(q=>diagnosticsUi.DiagnosticTab==0||q.Group==diagnosticsUi.DiagnosticTab).ToList();
            DiagnosisBar(PlanetCause(),115,"本星暂无持续异常");
            Rows(body,"scan",32,155,840,290,rows.Count,46,(host,i)=>{
                var r=rows[i];
                var row=Round(host,0,0,host.sizeDelta.x,43,RowTone(i),5);
                Icon(row,r.Item==0?GameIds.BeltI:r.Item,9,9,25);
                string item=r.Item==0?"传送带":World.Name(r.Item);
                string detail=r.Note+(r.Item==0||r.Group==1&&r.Note=="供电不足"?" "+r.Value+"%":"")+"    × "+r.Count;
                if(r.Group==2)detail=(r.Kind==Fault.Matrix?"科研缺矩阵":World.Name(r.Product)+" 等料")+"    × "+r.Count;
                Title(row,item,45,0,225,22,15);
                Label(row,detail,278,0,333,22,13,r.Group<=2?Gold:Blue);
                string dist="";
                var f=diagnosticsUi.Scan.Factory;
                if(r.Entity>0&&r.Entity<f.entityCursor&&f.entityPool[r.Entity].id==r.Entity){
                    var pos=f.entityPool[r.Entity].pos;
                    dist="   距你 "+Mathf.RoundToInt(Vector3.Distance(pos,GameMain.mainPlayer.position))+" 米";
                }
                Label(row,"例 #"+r.Entity+dist,45,21,226,21,12,Mute);
                Label(row,UpgradeTip(r),278,21,326,21,12,Mute);
                if(r.Entity>0)ButtonAt(row,"定位",614,6,91,31,delegate{MarkEntity(f,r.Entity);},0,15);
                if(r.Item>0&&planner.Recipes.ContainsKey(r.Item))
                    ButtonAt(row,"规划产线",713,6,104,31,delegate{InspectItem(r);},1,15);
            });
            if(rows.Count==0)Center(body,diagnosticsUi.Scan.Samples<3?"正在采样，连续出现三次才提示…":"本次未发现持续异常",32,237,840,83,18,Teal);
            Label(body,"已检查  加工 "+diagnosticsUi.Scan.Workshops+"  ·  研究站 "+diagnosticsUi.Scan.Labs+"  ·  物流塔 "+diagnosticsUi.Scan.Stations+"  ·  需求箱 "+diagnosticsUi.Scan.Boxes+"  ·  "+(diagnosticsUi.Scan.Partial?"轮查带路 ":"带路 ")+diagnosticsUi.Scan.Paths+" 条",36,449,835,40,12,Mute);
            Rule();ButtonAt(body,"重新采样",32,519,151,40,OpenScan,0,14);
            Right(body,"连续三次出现才列出，高密度不一定堵塞",420,519,452,40,12,Ghost);
        }
    }
}
