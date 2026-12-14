using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        static readonly int[] targets={2,6,12};
        int goalIndex,planTab,stagePage;
        bool borrowLocal,canBorrow;
        string planIssue="";
        PlantBalance local;
        SupplyChain chain;
        ChainSheets sheets;
        readonly HashSet<int> buy=new HashSet<int>();

        // One read-only scan when opening the page or explicitly refreshing.
        // Estimate unallocated nominal production, not live inventory or guaranteed supply.
        PlantBalance ReadPlanet() {
            var stock=new PlantBalance();
            var f=World.Playing && GameMain.localPlanet!=null?GameMain.localPlanet.factory:null;
            canBorrow=f!=null&&f.factorySystem!=null;
            if(!canBorrow)return stock;
            var types=planner.Recipes.Values.SelectMany(v=>v).Concat(planner.Loops.Values).GroupBy(q=>q.Id).ToDictionary(q=>q.Key,q=>q.First());
            var system=f.factorySystem;
            var speeds=planner.Machines.Values.SelectMany(q=>q).GroupBy(m=>m.Id).ToDictionary(q=>q.Key,q=>q.First().Speed);
            Action<int,int> register=delegate(int entity,int recipe) {
                if(entity<1 || entity>=f.entityCursor || f.entityPool[entity].id!=entity)return;
                Formula form;double speed;
                if(recipe>0 && types.TryGetValue(recipe,out form)&&speeds.TryGetValue(f.entityPool[entity].protoId,out speed))stock.Count(form,speed);
            };
            for(int i=1;i<system.assemblerCursor;i++) {
                var a=system.assemblerPool[i];if(a.id==i)register(a.entityId,a.recipeId);
            }
            for(int i=1;i<system.labCursor;i++) {
                var a=system.labPool[i];if(a.id==i&&!a.researchMode)register(a.entityId,a.recipeId);
            }
            if(f.transport!=null)for(int i=1;i<f.transport.dispenserCursor;i++){
                var d=f.transport.dispenserPool[i];
                if(d==null||d.id!=i||FactoryScan.Power(f,d.pcId)<.94||d.storageMode!=EStorageDeliveryMode.Supply||d.filter<=0||d.storage==null)continue;
                int amount;stock.Stores.TryGetValue(d.filter,out amount);
                stock.Stores[d.filter]=amount+d.storage.GetItemCount(d.filter);
            }
            return stock;
        }
        void OpenPlanning(){
            CheckPlace();savedRevision="";planTab=0;Top("plan");Top("goals");
            ComputePlan(true);Go(Page.Goals);
        }
        void ComputePlan(bool refresh=false){
            planIssue="";chain=null;sheets=null;mallUi.Choices.Clear();
            stagePage=0;
            try {
                CheckPlace();
                if(refresh||local==null)local=ReadPlanet();
                var s=Snapshot(mallUi.MallMode,mallUi.MallTier);
                ConfigureFactory(s);
                s.Shape=mallUi.MallShape;s.Feed=mallUi.MallFeed;
                if(s.Spray>0&&!World.Item(GameIds.Proliferator(lineUi.LineGrade)))throw new InvalidOperationException("这一级增产剂还未解锁，请返回计算器更换等级。");
                if(mallUi.MallShape==3){s.Feed=2;s.Mode=1;}
                local.Confirmed.Clear();
                local.Confirmed.UnionWith(mallUi.Confirmed);
                bool trio=mallUi.Basket.Count==3&&mallUi.Basket.ContainsKey(GameIds.AssemblerI)&&mallUi.Basket.ContainsKey(GameIds.SorterI)&&mallUi.Basket.ContainsKey(GameIds.BeltI);
                foreach(var kv in mallUi.Basket){
                    if(mallUi.Refill)s.Limits[kv.Key]=TargetFor(kv.Key,true);
                    else s.Rates[kv.Key]=TargetFor(kv.Key,false);
                }
                if(s.Single&&mallUi.Basket.Count==1&&(s.Fractionate&&mallUi.Basket.ContainsKey(GameIds.Deuterium)||s.LoopRecipe>0&&planner.Loops.ContainsKey(s.LoopRecipe))){
                    int prod=mallUi.Basket.Keys.First();
                    int goal=TargetFor(prod,false);
                    var special=s.Fractionate&&prod==GameIds.Deuterium?
                        ChainSheets.FractionateOne(s,goal):
                        ChainSheets.LoopOne(planner,s,planner.Loops[s.LoopRecipe],prod,goal,ProductionKind);
                    lineUi.ActiveStock=s;
                    mallUi.Choices=new List<ChainSheets>{special};
                    sheets=special;
                    Dirty();return;
                }
                chain=new SupplyChain(planner,s,lineUi.FactoryMode?(Func<int,int>)ProductionKind:Family,mallUi.Basket,mallUi.Refill?(trio?6:2):targets[goalIndex],buy,local,borrowLocal&&canBorrow);
                if(chain.Active.Any(n=>n.Borrow>0&&mallUi.Confirmed.Contains(n.Id)&&(!local.Stores.ContainsKey(n.Id)||local.Stores[n.Id]<=0))){
                    if(mallUi.MallMode==2)throw new InvalidOperationException("手动接带的余量需选择传送带，或取消确认并接好供货箱。");
                    s.Mode=1;
                }
                lineUi.ActiveStock=s;mallUi.Choices=ChainSheets.Compare(chain,s);
                if(!s.Single&&lineUi.FactoryMode&&lineUi.PlanVariant==0&&!mallUi.Refill&&chain.Steps.Sum(n=>n.Machines.Count)<=140&&mallUi.MallShape==0){
                    var fast=s.Fresh();fast.Variant=18;fast.Shape=1;fast.LabDepth=1;
                    try{mallUi.Choices.AddRange(ChainSheets.Compare(chain,fast));}catch(InvalidOperationException){}
                    foreach(var set in mallUi.Choices)set.Trial=set.Forecast(chain,s);
                    mallUi.Choices=mallUi.Choices.OrderBy(v=>v.Missing>0).ThenByDescending(v=>Math.Round(v.Trial.Fulfilment,3)).ThenBy(v=>v.Missing).ThenBy(v=>v.Constraints.Count).ThenBy(v=>v.ServiceArea).ToList();
                }
                sheets=mallUi.Choices[0];
            } catch(Exception ex){
                planIssue=ex.Message;
                if(!(ex is InvalidOperationException))Logger.LogWarning("Planning: "+ex);
            }
            Dirty();
        }
        string MachinesFor(Need n){
            if(n.Rate<1e-7)return n.Borrow>1e-7?"由本星供货":n.Boundary;
            var units=sheets==null?n.Machines:sheets.Units[n.Id];
            var names=units.GroupBy(v=>v.FixedMachine).ToArray();
            return (names.Length>1?"混合机型":World.Name(names[0].Key))+" × "+units.Count;
        }
        static string SafeName(string s) {
            foreach(char c in System.IO.Path.GetInvalidFileNameChars())s=s.Replace(c,'_');
            return s;
        }
        void PlanningView(){
            Section("生产规划",World.Playing?"本星试算":"主菜单试算");
            Label(body,mallUi.Refill?"按格补库存   ·   下列为备料估算":"持续生产   ·   每分钟用量",34,71,331,33,13,Ice);
            if(canBorrow&&borrowLocal)ButtonAt(body,"确认手动接带",373,71,184,33,delegate{planTab=3;Top("plan");Dirty();},planTab==3?1:0,15);
            if(canBorrow){
                if(!lineUi.FactoryMode)ButtonAt(body,borrowLocal?"已用本星余量":"用本星余量",579,71,165,33,delegate{borrowLocal=!borrowLocal;planTab=0;Top("plan");ComputePlan(true);},borrowLocal?1:0,15);
                ButtonAt(body,"刷新",754,71,118,33,delegate{ComputePlan(true);},0,15);
            } else Right(body,"进入存档后可按本星产能补缺",566,71,302,33,15,Mute);
            if(sheets!=null&&sheets.SpecialLine)Title(body,"单级循环方案",32,112,360,33,16);
            else Options(body,32,112,360,33,new[]{"生产工序","外部进料","检查"},planTab,delegate(int k){planTab=k;Top("plan");Dirty();},15);
            if(chain==null){
                if(sheets!=null&&(sheets.IsFractionator||sheets.LoopRecipe>0)){
                    Right(body,sheets.Units.Values.Sum(q=>q.Count)+" 台生产设备    ·    "+Num(sheets.Power)+" MW    ·    "+sheets.Layouts.Pages.Count+" 张图",396,112,475,33,16,Blue);
                    Center(body,sheets.IsFractionator?"分馏塔循环产线（单级闭环，可直接查看施工图）":"自循环闭环产线（单级闭环，可直接查看施工图）",42,220,820,129,17,Ice);
                    Rule();ButtonAt(body,"返回目标",32,519,138,46,Back,0,16);
                    ButtonAt(body,"查看施工图   →",639,516,233,52,BeginJob,2,17);return;
                }
                Center(body,planIssue,42,220,820,129,18,Gold);
                Rule();ButtonAt(body,"返回目标",674,517,198,50,Back,2,17);return;
            }
            if(sheets!=null)Right(body,sheets.Units.Values.Sum(q=>q.Count)+" 台生产设备    ·    "+Num(sheets.Power)+" MW    ·    "+sheets.Layouts.Pages.Count+" 张图",396,112,475,33,16,Blue);
            int count=0;
            if(planTab==2)count=ChecksView();
            else if(planTab==3)count=SupplyView();
            else {
                var rows=chain.Active.Where(n=>planTab==1?n.Import>1e-7:n.Recipe!=null||buy.Contains(n.Id))
                    .OrderByDescending(n=>n.IsFinal).ThenBy(n=>n.Level).ThenBy(n=>n.Id).ToList();
                count=rows.Count;
                Rows(body,"plan",32,157,840,288,count,32,(host,i)=>{
                    var n=rows[i];
                    int id=n.Id;
                    var row=Round(host,0,0,host.sizeDelta.x,30,RowTone(i),5);
                    Icon(row,id,7,4,22);
                    Label(row,World.Name(id),38,0,200,30,13,Ice);
                    Right(row,Num(planTab==1?n.Import:n.Input+n.Final)+" / 分",250,0,130,30,13,Teal);
                    string mode=planTab==1?(n.Borrow>0?"本星调入":n.Boundary):MachinesFor(n);
                    if(planTab==0&&n.Borrow>0&&n.Rate>1e-7)mode+="  +  调入 "+Num(n.Borrow);
                    Label(row,mode,411,0,292,30,13,Mute);
                    if(planTab==1){
                        int available;
                        if(local.Stores.TryGetValue(id,out available))Right(row,"供货箱 "+available,671,0,150,30,12,Blue);
                    }
                    else if(n.IsFinal)Right(row,"成品 "+Num(n.Final),650,0,168,30,13,Blue);
                    else ButtonAt(row,buy.Contains(id)?"恢复自制":"外接",699,2,119,26,delegate{
                        if(!buy.Remove(id))buy.Add(id);ComputePlan();
                    },buy.Contains(id)?1:0,15);
                });
                if(count==0)Center(body,"本页暂无项目",32,264,840,100,17,Mute);
            }
            string info=planIssue!=""?planIssue:planTab==3?"仅在能接通时确认，换存档或星球后需重新确认。":borrowLocal?"只抵扣供货箱有货或手动确认的名义余量，仍需接通。":
                planTab==0?"已有零件厂可点「外接」。目标用于配设备，实际出货受供料影响。":
                planTab==1?"列出整套需要外部提供的数量，按每分钟计。":"目标用来选设备。实际出货还受抢料、运距和电网影响。";
            Label(body,info,35,453,835,39,15,planIssue==""?Mute:Gold);
            Rule();
            ButtonAt(body,"返回目标",32,519,138,46,Back,0,16);
            if(buy.Count!=0)ButtonAt(body,"恢复自制",180,519,123,46,delegate{buy.Clear();ComputePlan();},0,15);
            Center(body,"共 "+count+" 项",337,522,202,38,13,Mute);
            if(sheets!=null)ButtonAt(body,lineUi.FactoryMode?"查看施工图   →":"看全链蓝图   →",639,516,233,52,BeginJob,2,17);
        }
        int SupplyView(){
            var list=chain.Active.Where(n=>n.Input>0&&local.Free(n.Id)>0&&n.Recipe!=null).OrderBy(v=>v.Id).ToList();
            Rows(body,"plan",32,157,840,288,list.Count,32,(host,i)=>{
                var n=list[i];
                int id=n.Id;bool chosen=mallUi.Confirmed.Contains(id);
                var row=Round(host,0,0,host.sizeDelta.x,30,RowTone(i),5);Icon(row,id,7,4,22);
                Label(row,World.Name(id),38,0,191,30,13,Ice);
                Label(row,"名义余量 "+Num(local.Free(id))+" / 分",240,0,220,30,13,Blue);
                int cnt;local.Stores.TryGetValue(id,out cnt);
                if(cnt>0)Right(row,"供货箱有 "+cnt+" 件，仍需接通",461,0,349,30,13,Teal);
                else {
                    Label(row,chosen?"手动供货":"无供货现货",479,0,135,30,13,chosen?Teal:Gold);
                    ButtonAt(row,chosen?"取消确认":"我会接带",628,2,188,26,delegate{
                        if(!mallUi.Confirmed.Remove(id))mallUi.Confirmed.Add(id);ComputePlan();
                    },chosen?1:0,15);
                }
            });
            if(list.Count==0)Center(body,"当前工序没有可调入的本星余量",32,264,840,100,17,Mute);
            return list.Count;
        }
        int ChecksView(){
            var lines=new List<KeyValuePair<string,string>>();
            Action<string,string> add=(name,note)=>lines.Add(new KeyValuePair<string,string>(name,note));
            if(sheets!=null){
                if(World.Playing)add("背包",sheets.Missing==0?"按清单已备齐":"还缺 "+sheets.Missing+" 件，见全链蓝图的整套清单");
                foreach(string msg in sheets.Constraints)add("运输压力",msg+"。可提高档位或调低目标。");
                if(sheets.Dispatch.Count>0)add("多处用料",string.Join("、",sheets.Dispatch.OrderBy(id=>id).Select(World.Name).Take(4).ToArray())+" 由上游送。多处争料时，各成品可能达不到目标。");
                var busy=chain.Steps.OrderByDescending(n=>n.Rate/sheets.Capacity[n.Id]).Take(3);
                foreach(var n in busy){
                    var rate=sheets.Capacity[n.Id];
                    add(World.Name(n.Id), "需要 "+Num(n.Rate)+" / 分    设备上限 "+Num(rate)+" / 分    负荷 "+(100*n.Rate/rate).ToString("0.#")+"%");
                }
                if(sheets.Bots){
                    add("配送运输机","建议 "+sheets.Couriers+" 架，按单程 30 米估算。只给标有数量的箱子放机。");
                    for(int k=0;k<sheets.Flights.Count;k++)add("第 "+(k+1)+" 张",sheets.Flights[k]);
                }
                if(sheets.Constraints.Count==0)add("带速与分拣","按单层带和单件分拣估计，未发现明显超量。");
            }
            if(canBorrow)foreach(var n in chain.Active.Where(n=>n.Input>0&&local.Free(n.Id)>0)){
                add(World.Name(n.Id),"本星估计可用 "+Num(local.Free(n.Id))+" / 分    计入 "+Num(n.Borrow)+" / 分");
            }
            foreach(var n in chain.Active.Where(n=>n.Import>0&&n.Boundary!="采集或外供"&&n.Borrow==0))add(World.Name(n.Id),n.Boundary+"，请另接 "+Num(n.Import)+" / 分");
            Rows(body,"plan",32,157,840,288,lines.Count,32,(host,i)=>{
                var pair=lines[i];
                var row=Round(host,0,0,host.sizeDelta.x,30,RowTone(i),5);
                Label(row,pair.Key,15,0,199,30,13,pair.Key=="运输压力"?Gold:Blue);
                Label(row,pair.Value,213,0,599,30,13,Ice);
            });
            return lines.Count;
        }
        void PortsPage(){
            Section("本页接线表","第 "+(stagePage+1)+" / "+sheets.Level.Count+" 张");
            var rows=sheets.Layouts.Strips;var row=rows[stagePage];
            Label(body,sheets.Bots?"依次核对需求箱、供货箱和配送范围":"按带头图标接料，同种材料的分支按每分钟流量分配",34,71,830,33,13,Blue);
            Rows(body,"ports",32,116,840,330,row.Feeds.Length,33,(host,n)=>{
                int id=row.Feeds[n];
                var line=Round(host,0,0,host.sizeDelta.x,30,RowTone(n),5);
                Icon(line,id,7,4,22);Label(line,World.Name(id),38,0,188,30,13,Ice);
                double rate;bool found=row.InputRates.TryGetValue(id,out rate);
                Label(line,found?Num(rate)+" / 分":"旧图未记用量",244,0,176,30,13,Teal);
                var suppliers=Enumerable.Range(0,rows.Count).Where(i=>i!=stagePage&&rows[i].Orders.Any(q=>q.Product==id)).ToList();
                string via=suppliers.Count==0?"外部输入":"来自第 "+string.Join("、",suppliers.Take(5).Select(i=>(i+1).ToString()).ToArray())+(suppliers.Count>5?" 等":"")+" 张";
                Label(line,via,429,0,229,30,13,Mute);
                double all=rows.Sum(r=>PlantBalance.At(r.InputRates,id));
                Right(line,found&&all>rate+.001?"本页用 "+(100*rate/all).ToString("0.#")+"%":"",659,0,151,30,13,Gold);
            });
            Label(body,"按目标平均分配。先让各支路都有料，预留缓冲和回堵空间。外借余量也要接到相应入口。",34,451,832,36,15,Mute);
            Rule();Pager(body,stagePage,rows.Count,345,522,212,i=>SetPage(i));
            ButtonAt(body,"回施工图",662,516,210,52,Back,2,17);
        }
        void StageView(){
            var d=sheets.Layouts;
            var bp=d.Pages[stagePage];var row=d.Strips[stagePage];
            var goods=sheets.Single?World.Name(bp.icon0):string.Join("、",row.Orders.Select(q=>q.Product).Distinct().Select(World.Name).ToArray());
            Section("施工图");
            ButtonAt(body,"找空地",448,13,103,33,delegate{OpenTerrain(bp);},0,15);
            ButtonAt(body,"验收",561,13,80,33,OpenMonitor,1,15);
            ButtonAt(body,"接线表",652,13,109,33,delegate{Top("ports");Go(Page.Ports);},0,15);
            if(trail.Count>0&&trail.Peek()!=Page.Goals&&trail.Peek()!=Page.ComparePlans&&trail.Peek()!=Page.Planning)
                ButtonAt(body,"调整目标",285,13,147,33,delegate{StartHome();RestoreIntent(PlanSpec.Parse(job.Spec),true);},0,15);
            Title(body,(marked.Contains(stagePage)?"已完成   ":"")+goods,34,92,415,49,18);
            Label(body,bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格    ·    "+bp.buildings.Length+" 件",465,93,208,48,15,Mute);
            if(sheets.Single)ButtonAt(body,"放大",755,98,114,38,delegate{OpenLarge(bp);},1,15);
            else Pager(body,stagePage,d.Pages.Count,678,98,194,delegate(int k){SetPage(k);});
            if(sheets.Single)PaintPlan(body,bp,42,153,820,237,false);else DrawMap(bp,sheets.Bots,true);
            Label(body,sheets.Bots?(row.Feeds.Any(sheets.Dispatch.Contains)?"标 ×0 的箱子由上游送货，这里不用放运输机。":"接好电网，供货箱需同星、同物品，并在配送范围内。"):(sheets.Single?(sheets.TowerIn?"物流塔需求    ":"按带头图标进料    "):"从上到下    ")+string.Join("、",row.Feeds.Select(World.Name).ToArray()),34,399,836,39,16,Ice);
            string status=sheets.Bots?"运输机建议    "+sheets.Flights[stagePage]:
                row.Form==5?"左侧上方接铁矿，下方接铜矿。从右侧的两个箱子取货。":
                sheets.Single?sheets.ConnectionHint:
                sheets.Joined?"从左侧接入原矿，通电后从下方取货。":
                sheets.Level[stagePage]==0?"接好上游和外部原料，成品从箱子取。":"将出料带接到后续页的同名入口，侧出料箱另接分拣器。";
            Label(body,status,34,439,830,38,15,Mute);
            Rule();
            ButtonAt(body,"整套清单",32,519,137,46,delegate{Top("bill");Go(Page.SuiteBill);},0,16);
            ButtonAt(body,sheets.Single?"保存蓝图":"保存整套",183,519,140,46,SaveSeries,1,16);
            if(World.Playing)ButtonAt(body,marked.Contains(stagePage)?"撤销本页完成":stagePage+1<d.Pages.Count?"完成本页，下一张":"标记本页完成",341,519,207,46,MarkPage,marked.Contains(stagePage)?1:0,16);
            string block=PasteBlock(new Entry{Count=bp.buildings.Length});
            if(block=="")ButtonAt(body,"预览放置",662,516,210,52,delegate{PreviewPage(bp);},2,18);
            else Right(body,block,551,517,316,50,15,Gold);
        }
    }
}
