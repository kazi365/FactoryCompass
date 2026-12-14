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
            diagnosticsUi.ScanTime=Time.unscaledTime+1.35f;
            var f=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            if(f==null){if(diagnosticsUi.Scan.Factory!=null){diagnosticsUi.Scan=new FactoryScan();Dirty();}return;}
            int prev=diagnosticsUi.Scan.Samples;
            diagnosticsUi.Scan.Read(f,GameMain.gameTick);
            if(diagnosticsUi.Scan.Samples==prev&&f==diagnosticsUi.Scan.Factory)return;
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
        void InspectItem(int id){
            double rate=Shortage(id);
            ToProduct(id);
            if(rate>.001&&rate<1000000){
                lineUi.Seconds=false;
                rateField.text=rate.ToString("0.#####",System.Globalization.CultureInfo.InvariantCulture);
                Alert("已带入名义缺口，外来供货、停机和喷涂需另行核对。");
            }else Alert("未估出名义缺口，请核对供料和运力。");
        }
        void ScanView(){
            Section("工厂诊断",diagnosticsUi.Scan.Factory==null?"只读检查":"本星  ·  采样 "+diagnosticsUi.Scan.Samples+" 次");
            if(diagnosticsUi.Scan.Factory==null){
                Icon(body,GameIds.Dispenser,413,165,78);
                Center(body,"降落到行星，再打开工厂诊断",45,246,814,56,22,Ice,true);
                Center(body,"连续观察供电、等料、积货和配送。选择缺少的零件可直接规划产线。",42,309,820,49,16,Mute);
                return;
            }
            Options(body,32,75,840,33,new[]{"全部","供电","等料","积货","物流"},diagnosticsUi.DiagnosticTab,
                delegate(int k){diagnosticsUi.DiagnosticTab=k;Top("scan");Dirty();},16);
            var rows=diagnosticsUi.Scan.Rows.Where(q=>diagnosticsUi.DiagnosticTab==0||q.Group==diagnosticsUi.DiagnosticTab).ToList();
            Rows(body,"scan",32,122,840,324,rows.Count,46,(host,i)=>{
                var r=rows[i];
                var row=Round(host,0,0,host.sizeDelta.x,43,RowTone(i),5);
                Icon(row,r.Item==0?GameIds.BeltI:r.Item,9,9,25);
                string item=r.Item==0?"传送带":World.Name(r.Item);
                string detail=r.Note+(r.Item==0||r.Group==1&&r.Note=="供电不足"?" "+r.Value+"%":"")+"    × "+r.Count;
                if(r.Group==2)detail=(r.Product==GameIds.MatrixLab?"科研缺矩阵":World.Name(r.Product)+" 等料")+"    × "+r.Count;
                Title(row,item,45,0,225,22,15);
                Label(row,detail,278,0,333,22,13,r.Group<=2?Gold:Blue);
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
                    ButtonAt(row,"规划产线",713,6,104,31,delegate{InspectItem(r.Item);},1,15);
            });
            if(rows.Count==0)Center(body,diagnosticsUi.Scan.Samples<3?"正在采样，连续出现三次才提示…":"本次未发现持续异常",32,237,840,83,18,Teal);
            Label(body,"加工 "+diagnosticsUi.Scan.Workshops+"    研究站 "+diagnosticsUi.Scan.Labs+"    物流塔 "+diagnosticsUi.Scan.Stations+"    需求箱 "+diagnosticsUi.Scan.Boxes+"    "+(diagnosticsUi.Scan.Partial?"轮查":"带路 ")+diagnosticsUi.Scan.Paths+" 条    ·    高密度不一定堵塞",36,449,835,40,14,Mute);
            Rule();ButtonAt(body,"重新采样",32,519,151,46,OpenScan,0,16);
            Center(body,"共 "+rows.Count+" 项",301,517,295,49,13,Mute);
        }
    }
}
