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
                case Fault.Grid:return "供电不够，差 "+Num(diagnosticsUi.Scan.PowerIssue.Amount)+" MW";
                case Fault.Unpowered:return count+" 台设备供电不足";
                case Fault.Range:return name+"离得太远，运输机到不了";
                case Fault.Vessel:return name+"没有运输船来送";
                case Fault.Drone:return name+"没有运输机来送";
                case Fault.Delivery:return "配送箱缺"+name;
                case Fault.Warper:return count+" 座星际塔缺翘曲器";
                case Fault.Blocked:return name+"出料口堵住了";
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
            return wide+(wide!=""&&lost!=""?"  ·  ":"")+lost;
        }
        // What was observed. Advice belongs to the next-step card.
        string IssueReason(FocusIssue issue){
            if(issue.Downstream>0)return World.Name(issue.Downstream)+"也跟着停工，先补"+World.Name(issue.Item);
            switch(issue.Kind){
                case Fault.GeneratorFuel:return Subject(issue)>0?"用的燃料是"+World.Name(issue.Item):"没有识别到用过的燃料";
                case Fault.Grid:
                    var grid=diagnosticsUi.Scan.PowerIssue;
                    return grid.Basis+(grid.Count>1?"  ·  "+grid.Count+" 个电网":"");
                case Fault.Vessel:case Fault.Drone:return issue.Entities.Count+" 座塔在等货";
                case Fault.Input:case Fault.Matrix:
                    // Research use is not a recipe, so a matrix has no nominal gap.
                    int makers;diagnosticsUi.Scan.ProducerCounts.TryGetValue(issue.Item,out makers);
                    double gap=issue.Kind==Fault.Input?Shortage(issue.Item):0;
                    // Nothing is short now, so do not let it read as a loss.
                    if(gap>0)return issue.Spare?"全部满负荷时才缺 "+Num(gap)+" / 分":"全部满负荷时缺 "+Num(gap)+" / 分";
                    if(makers>0)return "本星有 "+makers+" 台设备生产它"+(issue.Kind==Fault.Input?"，全开时够用":"");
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
            var ranked=DiagnosticPriority.WithNew(scan.Observations,scan.ProducerCounts,scan.GridSamples>=3,scan.PowerIssue!=null,
                id=>FactoryScan.HasDeficit(scan.Factory,id),scan.Used,scan.Exports);
            surplus=ranked.Where(f=>f.Spare).ToList();
            // Surplus machines that have just begun to wait are not worth a card.
            ranked.RemoveAll(f=>f.Fresh&&f.Spare);
            rankedCount=ranked.Count;focus.Clear();focus.AddRange(ranked.Take(3));
            var current=focus.FirstOrDefault(f=>f.Same(selectedIssue));
            SelectIssue(current??focus.FirstOrDefault(),true);
        }
        static string WatchTime(FactoryScan scan){
            return scan.Settled?"已观察 "+(scan.Seconds<120?scan.Seconds+" 秒":scan.Seconds/60+" 分钟"):"正在观察  "+Math.Min(scan.Seconds,FactoryScan.LastingTicks/60)+" / "+FactoryScan.LastingTicks/60+" 秒";
        }
        // Keep resampling away from the second click of a fast double click
        // on the page switch, in either direction.
        void DiagnosticActions(string caption,bool details){
            ButtonAt(body,caption,24,516+Taller,147,45,()=>{scanDetails=details;if(details)Top("scan");Dirty();},0,15);
            ButtonAt(body,"重新采样",180,516+Taller,121,45,Resample,0,14);
        }
        // Asks for as much as the details page says is missing.
        void PlanIssue(FocusIssue issue,int need){
            var cause=need==Subject(issue)?WithDeficit(issue.Kind,issue.Entities.FirstOrDefault(),need,issue.Entities.Count):null;
            if(cause!=null&&cause.Action==Remedy.MakeItem)Gap(cause.Item,cause.Amount);
            else ToProduct(need);
        }
        void PriorityView(){
            var scan=diagnosticsUi.Scan;
            DiagnosticActions("查看全部  ›",true);
            if(focus.Count==0){
                var empty=Round(body,24,72,856+Wider,424+Taller,Ink,9);
                MapIcon(Round(empty,392+Wider/2,118+Taller/2,72,72,Panel,12),GameIds.TeslaTower,16,16,40);
                Center(empty,scan.Settled?"没有持续的问题":WatchTime(scan)+"…",30,208+Taller/2,796+Wider,40,21,scan.Settled?Teal:Ice,true);
                Center(empty,scan.Settled?"供电、供料、出料和配送都检查过了":"刚发现的问题会先列出来，持续 10 秒才算确认",23,248+Taller/2,810+Wider,32,13,Mute);
                return;
            }
            Title(body,"优先处理",24,70,155,32,18);
            Right(body,(rankedCount>3?"另有 "+(rankedCount-3)+" 项  ·  ":"")+WatchTime(scan),172+ListMore,70,264,32,12,Ghost);
            for(int i=0;i<focus.Count;i++){
                var issue=focus[i];
                bool active=issue==selectedIssue;
                var row=Round(body,24,108+i*108,412+ListMore,100,active?Selected:Panel,8);
                int icon=issue.Kind==Fault.GeneratorFuel?issue.Product:issue.Item>0?issue.Item:GameIds.TeslaTower;
                MapIcon(row,icon,14,33,34);
                // A card without a measured loss closes up instead of leaving a gap.
                string impact=issue.Fresh?"刚发现，正在确认":IssueImpact(issue);
                int top=impact==""?26:14;
                Title(row,IssueTitle(issue),62,top,340+ListMore,26,18);
                if(impact!="")Label(row,impact,62,39,340+ListMore,22,13,issue.Spare?Mute:Gold);
                Label(row,IssueReason(issue),62,impact==""?53:61,340+ListMore,22,12,active?Ice:Mute);
                ActionOn(row,()=>{SelectIssue(issue);Dirty();});
            }
            var choice=selectedIssue;
            int item=Subject(choice);
            var advice=Round(body,24,440,412+ListMore,152,Ink,8);
            Label(advice,"下一步",14,8,163,24,12,Teal,TextAnchor.MiddleLeft,true);
            string action=choice.Spare?"可以先不处理。想让这几台也跑满，再检查进料带和分拣器。":
                choice.Kind==Fault.Range?"核对最近的有货供货塔，在有运输机的一端提高运输范围。":
                choice.Kind==Fault.Grid?"定位缺电设备，确认电网互联后再补充发电。":
                choice.Kind==Fault.Unpowered?"从标记设备开始，检查它是否接入供电网络。":
                choice.Kind==Fault.GeneratorFuel&&item==0?"到发电机处检查供料。":
                stock.Count>0&&(choice.Kind==Fault.Input||choice.Kind==Fault.Matrix||choice.Kind==Fault.GeneratorFuel)?
                    "本星"+World.Name(stock[0].Proto)+"里有 "+stock[0].Amount+" 件"+World.Name(item)+"，先查它怎么送到设备":
                choice.Tip;
            Label(advice,action,14,36,386+ListMore,56,13,Ice,TextAnchor.UpperLeft,false,true);
            // Offer only what can solve this fault. A tower without ships needs
            // ships, and more output does not help a full belt or a dead grid.
            int need=choice.Kind==Fault.Vessel?GameIds.LogisticsVessel:choice.Kind==Fault.Drone?GameIds.LogisticsDrone:item;
            if(item>0&&choice.Kind!=Fault.Unpowered){
                bool made=choice.Kind!=Fault.Blocked&&planner.Recipes.ContainsKey(need);
                if(made)ButtonAt(advice,"规划产线",14,104,188,34,()=>PlanIssue(choice,need),0,13);
                ButtonAt(advice,"查找"+World.Name(need),made?210:14,104,188,34,()=>FindItem(need),0,13);
            }else if(choice.Kind==Fault.Grid)
                ButtonAt(advice,"规划补电",14,104,188,34,()=>OpenPower(scan.PowerIssue.Amount),0,13);
            var map=Round(body,452+ListMore,72,608,424+Taller,Ink,9);
            var points=diagnosticStock?stock:devices;
            // One tab decides what the globe, the pager and the button refer to.
            if(stock.Count>0)TabStrip(map,14,6,580,38,new[]{"异常设备  "+devices.Count,"有货库存  "+stock.Count},
                diagnosticStock?1:0,k=>{diagnosticStock=k==1;diagnosticIndex=0;Dirty();});
            else Title(map,"异常设备  "+devices.Count,18,8,300,34,18);
            if(points.Count==0){
                Center(map,inventoryRead!=null?"正在核对设备和库存…":"暂无可标记的设备",10,186,588,53,14,Mute);return;
            }
            diagnosticIndex=Math.Min(diagnosticIndex,points.Count-1);
            var point=points[diagnosticIndex];
            Globe(map,608,50,266+Taller,point,points,diagnosticCamera);
            Center(map,(diagnosticStock?PlaceLabel(point):World.Name(point.Proto)+"  #"+point.Entity)+"  ·  "+DistanceLabel(point),
                8,318+Taller,592,26,14,Ice,true);
            Center(map,Coordinates(point.Position),8,344+Taller,592,24,13,Blue);
            if(points.Count>1)Pager(map,diagnosticIndex,points.Count,194,376+Taller,220,i=>{diagnosticIndex=i;Dirty();});
            else Legend(map,382+Taller,608,diagnosticStock?"库存":"设备","同类","你");
            ButtonAt(body,diagnosticStock?"定位"+World.Name(item)+"库存":"定位设备",452+ListMore,516+Taller,608,45,()=>NavigateTo(point),2,16);
        }
    }
}
