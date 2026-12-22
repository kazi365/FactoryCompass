using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        bool scanDetails,diagnosticStock;
        int diagnosticIndex;
        FocusIssue selectedIssue;
        readonly List<FocusIssue> focus=new List<FocusIssue>();
        List<FocusIssue> surplus=new List<FocusIssue>();
        int rankedCount;
        List<FactoryPlace> devices=new List<FactoryPlace>(),stock=new List<FactoryPlace>();
        IEnumerator<int> inventoryRead;
        static int Subject(FocusIssue issue){
            return issue.Kind==Fault.GeneratorFuel&&issue.Product==issue.Item?0:issue.Item;
        }
        string IssueTitle(FocusIssue issue){
            string name=issue.Item>0?World.Name(issue.Item):"";
            int count=issue.Entities.Count;
            switch(issue.Kind){
                case Fault.GeneratorFuel:return count+" 座"+World.Name(issue.Product)+"缺燃料";
                case Fault.Grid:return "电网缺口  "+Num(diagnosticsUi.Scan.PowerIssue.Amount)+" MW";
                case Fault.Unpowered:return count+" 台设备供电异常";
                case Fault.Range:return name+"   ·   本地航程不足";
                case Fault.Vessel:return name+"   ·   缺运输船";
                case Fault.Drone:return name+"   ·   缺运输机";
                case Fault.Delivery:return name+"   ·   配送箱缺货";
                case Fault.Warper:return count+" 座星际塔缺翘曲器";
                case Fault.Blocked:return name+"   ·   出料堵塞";
                case Fault.Matrix:return count+" 台研究站缺"+name;
                default:return issue.Total>count?issue.Total+" 台里有 "+count+" 台等"+name:
                    count+" 台设备"+(issue.Total>1?"全部":"")+"等"+name;
            }
        }
        // The title already counts the machines. Repeat a number only when
        // stopped consumers further down the line add to it.
        static string IssueImpact(FocusIssue issue){
            if(issue.Spare)return "还有机器在生产，本星下游没有等料";
            string lost=issue.Lost>0?"估计少产 "+Num(issue.Lost)+" 件 / 分":"";
            string wide=issue.Affected>issue.Entities.Count?"连同下游共 "+issue.Affected+" 台受影响":"";
            return wide+(wide!=""&&lost!=""?"   ·   ":"")+lost;
        }
        // What was observed. Advice belongs to the next-step card.
        string IssueReason(FocusIssue issue){
            if(issue.Downstream>0)return "因此 "+World.Name(issue.Downstream)+" 也停工 · 先补 "+World.Name(issue.Item);
            switch(issue.Kind){
                case Fault.GeneratorFuel:return Subject(issue)>0?"应供 "+World.Name(issue.Item):"没有识别到用过的燃料";
                case Fault.Grid:return diagnosticsUi.Scan.PowerIssue.Basis+"   ·   "+diagnosticsUi.Scan.PowerIssue.Count+" 个电网";
                case Fault.Input:case Fault.Matrix:
                    // Research use is not a recipe, so a matrix has no nominal gap.
                    int makers;diagnosticsUi.Scan.ProducerCounts.TryGetValue(issue.Item,out makers);
                    double gap=issue.Kind==Fault.Input?Shortage(issue.Item):0;
                    // Nothing is short now, so do not let it read as a loss.
                    if(gap>0)return issue.Spare?"全部满负荷时才缺 "+Num(gap)+" / 分":"本星名义缺口 "+Num(gap)+" / 分";
                    if(makers>0)return "本星有 "+makers+" 台设备生产它"+(issue.Kind==Fault.Input?"，名义产能够用":"");
                    return planner.Recipes.ContainsKey(issue.Item)?"本星没有设备生产它":issue.Note;
                case Fault.Range:return issue.Tip;
                case Fault.Blocked:return "本星生产它的设备都停在出料口";
                case Fault.Warper:return "超过曲速启用距离的航线不发船";
                default:return issue.Note;
            }
        }
        void SelectIssue(FocusIssue issue,bool refresh=false){
            if(!refresh&&issue==selectedIssue)return;
            if(inventoryRead!=null){inventoryRead.Dispose();inventoryRead=null;}
            if(issue==null||!issue.Same(selectedIssue)){
                diagnosticStock=false;diagnosticIndex=0;devices.Clear();stock.Clear();
                diagnosticCamera.Reset();diagnosticCamera.Zoom=1;
            }
            selectedIssue=issue;
            if(issue!=null)inventoryRead=InspectIssue(diagnosticsUi.Scan.Factory,issue).GetEnumerator();
        }
        IEnumerable<int> InspectIssue(PlanetFactory factory,FocusIssue choice){
            var targets=new List<FactoryPlace>();var found=new List<FactoryPlace>();
            int item=Subject(choice),n=0;
            foreach(int id in choice.Entities){
                if((n++&31)==0)yield return 0;
                var point=FactoryPlace.At(factory,id,item,PlaceKind.Fault);
                if(point!=null)targets.Add(point);
            }
            if(item>0)foreach(var step in FactoryLocations.Scan(factory,item,found,true))yield return step;
            stock=FactoryPlace.Ranked(found,LocalId,GameMain.mainPlayer.position,false)
                .OrderByDescending(p=>p.Entity==choice.Supplier).ToList();
            devices=targets;
            if(stock.Count==0)diagnosticStock=false;
            Dirty();
        }
        void UpdateFocus(FactoryScan scan){
            var ranked=DiagnosticPriority.Rank(scan.Observations,scan.ProducerCounts,scan.GridSamples>=3,
                id=>FactoryScan.HasDeficit(scan.Factory,id),scan.Used,scan.Exports);
            rankedCount=ranked.Count;focus.Clear();focus.AddRange(ranked.Take(3));
            surplus=ranked.Where(f=>f.Spare).ToList();
            var current=focus.FirstOrDefault(f=>f.Same(selectedIssue));
            SelectIssue(current??focus.FirstOrDefault(),true);
        }
        static string WatchTime(FactoryScan scan){
            return scan.Settled?"已观察 "+scan.Seconds+" 秒":"正在观察  "+scan.Seconds+" / "+FactoryScan.LastingTicks/60+" 秒";
        }
        // Keep resampling away from the second click of a fast double click
        // on the page switch, in either direction.
        void DiagnosticActions(string caption,bool details){
            ButtonAt(body,caption,23,516,147,45,()=>{scanDetails=details;if(details)Top("scan");Dirty();},0,15);
            ButtonAt(body,"重新采样",180,516,121,45,OpenScan,0,14);
        }
        void PriorityView(){
            var scan=diagnosticsUi.Scan;
            Title(body,"优先处理",24,68,155,36,19);
            Right(body,(rankedCount>3?"另有 "+(rankedCount-3)+" 项   ·   ":"")+WatchTime(scan),201,70,264,32,13,Mute);
            DiagnosticActions("查看全部  ›",true);
            if(focus.Count==0){
                var empty=Border(body,23,124,858,348,Ink,LineC,8);
                Icon(empty,GameIds.TeslaTower,397,77,63);
                Center(empty,scan.Settled?"暂时没有优先处理项":WatchTime(scan)+"…",30,151,798,47,21,Teal,true);
                Center(empty,scan.Settled?"已检查供电、供料、出料和配送。":"供电和物流问题几秒内提示，等料和堵料要持续 10 秒才提示。",23,209,812,36,14,Mute);
                ButtonAt(body,"查产线 / 库存",690,516,191,45,()=>OpenLocator(""),1,15);
                return;
            }
            for(int i=0;i<focus.Count;i++){
                var issue=focus[i];
                bool active=issue==selectedIssue;
                var row=Border(body,23,113+i*81,442,74,active?Selected:Panel,active?CyanLine:LineC,7);
                int icon=issue.Kind==Fault.GeneratorFuel?issue.Product:issue.Item>0?issue.Item:GameIds.TeslaTower;
                Icon(row,icon,13,17,38);
                Title(row,IssueTitle(issue),64,2,365,25,16);
                Label(row,IssueImpact(issue),64,26,365,22,13,issue.Spare?Mute:Gold);
                Label(row,IssueReason(issue),64,48,365,22,13,active?Ice:Mute);
                if(active)Tile(row,1,12,3,50,Teal);
                ActionOn(row,()=>{SelectIssue(issue);Dirty();});
            }
            var choice=selectedIssue;
            int item=Subject(choice);
            var advice=Border(body,23,365,442,130,Ink,LineC,7);
            Label(advice,"下一步",14,7,163,27,13,Blue,TextAnchor.MiddleLeft,true);
            string action=choice.Spare?"可以先不处理。想让这几台也跑满，再检查进料带和分拣器。":
                choice.Kind==Fault.Range?"核对最近的有货供货塔，在有运输机的一端提高运输范围。":
                choice.Kind==Fault.Grid?"定位缺电设备，确认电网互联后再补充发电。":
                choice.Kind==Fault.Unpowered?"从标记设备开始，检查它是否接入供电网络。":
                choice.Kind==Fault.GeneratorFuel&&item==0?"到发电机处检查供料。":
                stock.Count>0&&(choice.Kind==Fault.Input||choice.Kind==Fault.Matrix||choice.Kind==Fault.GeneratorFuel)?
                    "本星"+World.Name(stock[0].Proto)+"有"+World.Name(item)+" "+stock[0].Amount+" 件，先检查到设备的供料路径。":
                choice.Tip;
            Label(advice,action,14,36,413,42,14,Ice,TextAnchor.UpperLeft,false,true);
            if(item>0){
                ButtonAt(advice,"查找"+World.Name(item),13,84,209,34,()=>FindItem(item),1,13);
                if(planner.Recipes.ContainsKey(item))
                    ButtonAt(advice,"规划产线",233,84,193,34,()=>ToProduct(item),0,13);
            }else if(choice.Kind==Fault.Grid)
                ButtonAt(advice,"规划补电",13,84,210,34,()=>OpenPower(scan.PowerIssue.Amount),1,13);
            var map=Border(body,482,73,399,422,Ink,LineC,8);
            var points=diagnosticStock?stock:devices;
            if(stock.Count>0)TabStrip(map,10,7,379,38,new[]{"异常设备  "+devices.Count,"有货库存  "+stock.Count},
                diagnosticStock?1:0,k=>{diagnosticStock=k==1;diagnosticIndex=0;Dirty();});
            else Center(map,scan.Factory.planet.displayName+"  ·  异常设备",12,7,375,38,15,Ice,true);
            if(points.Count==0){
                Center(map,inventoryRead!=null?"正在核对设备和库存…":"暂无可标记的设备",10,162,379,53,16,Mute);return;
            }
            diagnosticIndex=Math.Min(diagnosticIndex,points.Count-1);
            var point=points[diagnosticIndex];
            Globe(map,399,50,249,point,points,diagnosticCamera);
            Center(map,diagnosticStock?PlaceLabel(point):World.Name(point.Proto)+"  #"+point.Entity,8,300,383,28,14,Ice,true);
            Center(map,Coordinates(point.Position)+"    "+Vector3.Distance(point.Position,GameMain.mainPlayer.position).ToString("0")+" 米",8,330,383,27,13,Blue);
            if(points.Count>1)Pager(map,diagnosticIndex,points.Count,87,369,225,i=>{diagnosticIndex=i;Dirty();});
            else Center(map,"拖动旋转   ·   滚轮缩放",8,367,383,37,12,Mute);
            ButtonAt(body,diagnosticStock?"定位库存":"定位设备",482,516,stock.Count>0?190:399,45,()=>NavigateTo(point),2,16);
            if(stock.Count>0)ButtonAt(body,diagnosticStock?"返回设备":"定位"+World.Name(item)+"库存",682,516,199,45,
                ()=>{if(diagnosticStock){diagnosticStock=false;diagnosticIndex=0;Dirty();}else NavigateTo(stock[0]);},1,14);
        }
    }
}
