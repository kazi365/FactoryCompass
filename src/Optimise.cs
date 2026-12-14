using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        readonly List<ChainSheets> candidates=new List<ChainSheets>();
        readonly HashSet<string> signatures=new HashSet<string>();
        int roundIndex,tried;
        const int Rounds=21;
        void AssistTick(){
            if((page==Page.Examples||page==Page.Optimise)&&historyPending)ReadHistory();
            if(page==Page.Optimise&&!historyPending&&roundIndex<Rounds)NextRound();
            if(ViewingMonitor(MonitorTab.Acceptance)&&Time.unscaledTime>diagnosticsUi.NextSample)RefreshMonitor();
        }
        void OpenOptimise(){
            if(chain==null){Alert("单级分馏/循环方案已在主界面完成优选");return;}
            historyPending=historyIndex<catalog.All.Count;
            BuildRanks();roundIndex=tried=0;candidates.Clear();signatures.Clear();
            Go(Page.Optimise);
        }
        void AddCandidate(ChainSheets v,Stock s){
            tried++;
            string key=PlanSpec.Hash(string.Join(" ",v.Layouts.Pages.Select(b=>b.ToBase64String().Split('"')[1]).ToArray()));
            if(!signatures.Add(key))return;
            v.Trial=v.Forecast(chain,s);candidates.Add(v);
        }
        void NextRound(){
            var s=lineUi.ActiveStock.Fresh();s.Variant=roundIndex++;
            if(s.Variant>=10)s.LabDepth=1;

            try{
                foreach(var v in ChainSheets.Compare(chain,s))AddCandidate(v,s);
            }catch(InvalidOperationException){}catch(System.IO.InvalidDataException){}
            if(roundIndex==Rounds||roundIndex%4==0)Dirty();
        }
        ChainSheets[] Picks(){
            if(candidates.Count==0)return new ChainSheets[0];
            bool enough=candidates.Any(v=>v.Missing==0);
            var eligible=candidates.Where(v=>!enough||v.Missing==0).ToList();
            int minArea=eligible.Min(v=>v.ServiceArea),minParts=eligible.Min(v=>v.Installed);
            var best=eligible.OrderBy(v=>v.ServiceArea/(double)minArea*.35+v.Installed/(double)minParts*.15+
                (1-v.Trial.Fulfilment)*3+v.Layouts.Pages.Count*.018+v.Constraints.Count*.035+v.Missing/(double)minParts*.28).First();
            var compact=eligible.OrderBy(v=>v.Area).ThenByDescending(v=>v.Trial.Fulfilment).ThenBy(v=>v.Parts).First();
            var quick=candidates.OrderByDescending(v=>Math.Round(v.Trial.Fulfilment,4)).ThenBy(v=>v.Constraints.Count).ThenBy(v=>v.ServiceArea).First();
            return new[]{best,compact,quick};
        }
        void ChoosePick(ChainSheets v){
            lineUi.PlanVariant=v.Variant;if(lineUi.PlanVariant>=10)lineUi.LabCap=1;
            if(!mallUi.Choices.Contains(v))mallUi.Choices.Add(v);
            sheets=v;Go(Page.Goals);
        }
        void OptimisePage(){
            Section("深度优选",historyPending?"读取蓝图 "+historyIndex+" / "+catalog.All.Count:"完成 "+roundIndex+" / "+Rounds+" 轮");
            Label(body,historyPending?"分析同类历史排布…":"已试排 "+tried+" 个方案    ·    "+candidates.Count+" 种布局    ·    优先出货可选缺件图",35,97,833,47,16,Blue);
            var results=Picks();int k=0;
            foreach(var value in results){
                var v=value;
                var row=Round(body,32,157+k*85,840,78,k==0?Selected:Panel,11);
                Title(row,new[]{"均衡","省地","优先出货"}[k],16,0,122,78,18);
                Label(row,v.Title+"    "+v.Area+" 格    "+v.Parts+" 件    "+v.Layouts.Pages.Count+" 张",158,3,493,38,16,Ice);
                Label(row,"模拟达标 "+(100*v.Trial.Fulfilment).ToString("0.#")+"%     "+v.Constraints.Count+" 项提醒"+(v.Missing>0?"     缺 "+v.Missing+" 件":""),158,40,490,32,15,Mute);
                ButtonAt(row,v==sheets?"已选用":"选用",680,16,140,46,()=>ChoosePick(v),k==0?2:0,16);
                k++;
            }
            if(results.Length==0&&!historyPending)Center(body,"还没有可比较的排布，请调整设备和供料。",36,198,830,112,17,Gold);
            Label(body,"试排分段长度、供料带顺序、双排、直连和堆叠。多个目标可能选中同一张。",35,424,830,52,15,Mute);
            Rule();ButtonAt(body,"历史参考",32,518,170,46,OpenExamples,0,16);
            if(results.Length>0)ButtonAt(body,"使用均衡方案",651,516,221,52,()=>ChoosePick(results[0]),2,17);
        }
        void OpenTrial(){
            if(sheets==null)return;
            if(!sheets.SpecialLine&&chain!=null)sheets.Trial=sheets.Forecast(chain,lineUi.ActiveStock);
            if(sheets.Trial==null||(!sheets.SpecialLine&&chain==null)){Alert("请先重新计算方案");return;}
            Top("trial");Go(Page.Trial);
        }
        void TrialPage(){
            if(sheets==null||sheets.Trial==null||(!sheets.SpecialLine&&chain==null)){Back();return;}
            var t=sheets.Trial;
            if(sheets.SpecialLine){
                int id=sheets.SpecialProduct;
                Section("试运行","单级循环 · 稳态估算");
                Title(body,World.Name(id)+"    目标 "+sheets.SpecialTarget+" / 分    预计 "+Num(t.Rate[id])+" / 分",34,88,830,45,19);
                Label(body,"达标率 "+(100*t.Fulfilment).ToString("0.#")+"%    ·    生产设备 "+sheets.Units[id].Count+" 台    ·    "+Num(sheets.Power)+" MW",34,143,830,38,16,Teal);
                Label(body,"满载进料 / 分    "+RatesText(sheets.Layouts.Strips[0].InputRates),34,204,830,62,15,Ice);
                Label(body,sheets.ConnectionHint,34,282,830,42,15,Ice);
                Label(body,sheets.IsFractionator?"按循环带吞吐量与分馏概率估算，短时产量会波动。":"按回流稳定后的净产量估算。首次启动需要投入少量循环原料。",34,360,830,42,15,Gold);
                Label(body,"假设供料和供电充足，产物及时取走。建成后可在施工验收中核对。",34,422,830,42,15,Mute);
                Rule();ButtonAt(body,"返回目标",32,518,164,46,Back,0,16);
                ButtonAt(body,"看布局   →",651,516,221,52,BeginJob,2,17);
                return;
            }
            Section("试运行","模拟 "+t.Seconds+" 秒");
            int missing=t.Lost.OrderByDescending(x=>x.Value).Select(x=>x.Key).FirstOrDefault();
            string note=missing>0?"等料最多    "+World.Name(missing):"未发现持续缺料";
            var head=Round(body,32,74,840,43,Selected,7);
            Title(head,"最低达标率   "+(t.Fulfilment*100).ToString("0.#")+"%",11,0,345,43,19);
            Right(head,note,376,0,444,43,13,Teal);
            var items=chain.Steps.Where(n=>n.IsFinal).OrderBy(n=>t.Rate[n.Id]/n.Final).ToArray();
            Rows(body,"trial",32,130,840,272,items.Length,34,(host,i)=>{
                var n=items[i];var row=Round(host,0,0,host.sizeDelta.x,31,RowTone(i),5);
                int first;bool arrived=t.First.TryGetValue(n.Id,out first);
                Icon(row,n.Id,7,4,23);Label(row,World.Name(n.Id),39,0,193,31,13,Ice);
                Label(row,"目标 "+Num(n.Final),245,0,155,31,13,Mute);
                Label(row,"预计 "+Num(Math.Round(t.Rate[n.Id],2))+" / 分",409,0,215,31,13,t.Rate[n.Id]+.01<n.Final?Gold:Teal);
                Right(row,arrived?"首件约 "+first+" 秒":"未出货",618,0,190,31,13,Mute);
            });
            Label(body,"取最后 "+(t.Seconds>360?3:1)+" 分钟的平均出货量。假定供料、供电充足，成品与副产物及时取走。",35,407,833,38,15,Mute);
            Label(body,t.SideBlocked>0?"副产物缓冲受限，检查出料分拣器、带宽、余量出口和回用下游。":t.Blocked>0?"有工序等待出货。检查出料分拣、带速和分流，落地后用「施工验收」核对。":"流量模型按秒估算，未计缺电、运输碰撞和图外物流等待。",35,450,830,35,15,Gold);
            Rule();ButtonAt(body,"深度优选",32,518,164,46,OpenOptimise,0,16);
            ButtonAt(body,"看布局   →",651,516,221,52,BeginJob,2,17);
        }
    }
}
