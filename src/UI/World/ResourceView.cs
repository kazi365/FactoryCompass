using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        ResourceSurveyLive surveySnapshot;
        WeakReference surveySession;
        int surveyPlanet,surveyFocus;

        OreSource oreSource;
        Report oreHistory;

        // This is a rate check for an ordinary steel line. Never infer how
        // much of a planet's ore reaches the selected blueprint from totals.
        bool SteelPreview(){
            if(lineUi.Product!=GameIds.Steel||!HasLayout||!lineUi.Displayed.Complete||
               lineUi.Displayed.Equipment==null||lineUi.PreviewModel.Chain==null)return false;
            var q=lineUi.Displayed.Pick;
            return q.Single&&!q.TowerIn&&!q.SpecialLine&&q.NetInlets.ContainsKey(GameIds.IronOre)&&
                q.Units.ContainsKey(GameIds.IronIngot)&&q.Capacity.ContainsKey(GameIds.IronIngot);
        }

        static double CurrentPointRate(){
            return ResourceSurveyLive.PointRate(World.Playing?GameMain.history.miningSpeedScale:1);
        }

        void SteelBanner(RectTransform map,BlueprintData bp,int top){
            var q=lineUi.Displayed.Pick;
            var stock=lineUi.Displayed.Equipment;
            double need=q.NetInlets[GameIds.IronOre];
            string demand="铁矿每分钟要 "+CompactRate(need);
            double per=CurrentPointRate();
            string points=per>0?"，小矿机要覆盖 "+OreSource.Points(need,per)+" 个矿点":"";
            var iron=lineUi.PreviewModel.Chain.Nodes[GameIds.IronIngot];
            if(iron.Recipe!=null&&iron.Recipe.In.Length==1&&iron.Recipe.In[0]==GameIds.IronOre&&iron.Gain>0){
                double full=q.Capacity[GameIds.IronIngot]*iron.Recipe.Qty[0]/iron.Recipe.Amount(iron.Id)/iron.Gain;
                // Furnaces are whole machines, so they can draw more than the target needs.
                if(full>need+.5)points+="。"+q.Units[iron.Id].Count+" 座铁块炉全开要 "+CompactRate(full)+(per>0?"（"+OreSource.Points(full,per)+" 个矿点）":"");
            }
            double belt=double.MaxValue;
            int lanes=0;
            BlueprintBuilding oreArm=null,ingotArm=null;
            foreach(var b in bp.buildings){
                if(Stock.Belts.Contains(b.itemId)&&b.parameters!=null&&b.parameters.Length>0&&
                    b.parameters[0]==GameIds.IronOre&&b.inputObj==null){
                    lanes++;
                    var cell=b;
                    for(int step=0;cell!=null&&step<bp.buildings.Length&&Stock.Belts.Contains(cell.itemId);step++){
                        belt=Math.Min(belt,ArmTransport.Belt(cell.itemId));
                        cell=cell.outputObj;
                    }
                }
                if(!Stock.Arms.Contains(b.itemId))continue;
                if(b.filterId==GameIds.IronOre){
                    if(oreArm==null||ArmTransport.Rate(stock,b)<ArmTransport.Rate(stock,oreArm))oreArm=b;
                }else if(b.filterId==GameIds.IronIngot&&
                    (ingotArm==null||ArmTransport.Rate(stock,b)<ArmTransport.Rate(stock,ingotArm)))ingotArm=b;
            }
            string speed=lanes>0?"每秒最多：矿带 "+CompactRate(belt/60)+(lanes>1?"（"+lanes+" 路，各自计算）":""):"每秒最多：";
            speed+=ArmNote("取矿分拣器",oreArm,stock)+ArmNote("取铁块分拣器",ingotArm,stock);
            Tile(map,12,top,711,1,LineC);
            Label(map,demand+points,16,top+2,698,22,12,Ice);
            Label(map,speed,16,top+23,698,22,12,Mute);
        }

        static string ArmNote(string material,BlueprintBuilding arm,Stock stock){
            return arm==null?"":"，"+material+" "+CompactRate(ArmTransport.Rate(stock,arm)/60)+"（跨 "+ArmTransport.Span(arm)+" 格）";
        }

        // The selected port and entered rates belong to this preview only.
        // Clear them on inventory, session, configuration and editing changes.
        SupplyTrial supplyTrial;
        SupplyTrial.Port supplyPort;
        readonly Dictionary<SupplyTrial.Port,string> supplyFields=new Dictionary<SupplyTrial.Port,string>();
        SupplyRun supplyRun;

        sealed class SupplyRun {
            internal volatile bool Canceled,Ready;
            internal bool Replan;
            internal SupplyTrial.Estimate Answer;
            internal Exception Error;
            internal void Execute(SupplyTrial trial,Dictionary<SupplyTrial.Port,double> entries){
                try{Answer=trial.Measure(entries,()=>Canceled);}
                catch(OperationCanceledException){Canceled=true;}
                catch(Exception e){Error=e;}
                finally{Ready=true;}
            }
        }

        bool SupplyPreview(){
            return HasLayout&&lineUi.Displayed.Complete&&lineUi.Displayed.Equipment!=null&&
                SupplyTrial.Available(lineUi.Displayed.Pick,lineUi.PreviewModel.Chain);
        }

        bool CheckingSupply(){
            return supplyTrial!=null&&SupplyPreview()&&supplyTrial.Pick==lineUi.Displayed.Pick&&
                lineUi.RouteTab==1;
        }

        void ClearSupplyTrial(){
            if(supplyRun!=null)supplyRun.Canceled=true;
            supplyRun=null;supplyTrial=null;supplyPort=null;supplyFields.Clear();
            oreSource=null;oreHistory=null;
        }

        void OpenSupplyCheck(){
            if(!SupplyPreview())return;
            if(!CheckingSupply()){
                ClearSupplyTrial();
                var m=lineUi.PreviewModel;
                supplyTrial=new SupplyTrial(lineUi.Displayed.Pick,m.Chain,lineUi.Displayed.Equipment,m.Product,m.PerMinute);
                supplyPort=supplyTrial.Ports.FirstOrDefault(p=>p.Item==lineUi.FocusItem)??supplyTrial.Ports[0];
                Top("deliveries");
            }
            surveySnapshot=null;
            lineUi.RouteTab=1;
            SelectDelivery(supplyPort);
        }

        void SelectDelivery(SupplyTrial.Port port){
            if(!CheckingSupply()||!supplyTrial.Ports.Contains(port))return;
            supplyPort=port;
            var here=World.Playing?GameMain.localPlanet:null;
            int item=port.Item;
            bool solid=LDB.veins.dataArray.Any(v=>v!=null&&v.MiningItem==item&&(EVeinType)v.ID!=EVeinType.Oil);
            oreSource=here==null||!solid?null:ResourceSurveyLive.ReadOre(here,item,GameMain.history.miningSpeedScale);
            oreHistory=here!=null&&here.factory!=null&&Stats(here.factory)!=null?Measure(here.factory,item):null;
            Dirty();
        }

        static string SupplyResult(SupplyTrial.Estimate e){
            string status="每分钟能产 "+CompactRate(e.Rate)+" 件，目标是 "+CompactRate(e.Target)+" 件";
            if(e.Met)status+="\n能达到目标，偶尔等料属于正常。";
            else if(e.Waiting>0)
                status+="\n缺"+World.Name(e.Missing)+(e.Shortfall>1e-7?"，每分钟差 "+CompactRate(e.Shortfall)+" 件":"")+
                    "，"+World.Name(e.Stage)+"有 "+e.Waiting+" 台在等料。";
            else status+="\n原料够，卡在传送带、分拣器或出货上。";
            if(e.SideBlocked)status+="\n副产物出口会堵住。";
            else if(e.OverCapacity)status+="\n填的数超过带速，已按带速算。";
            return status;
        }

        void ApplySupplyTarget(SupplyRun run,Text result){
            if(!CheckingSupply()||run==null||run!=supplyRun||run.Canceled)return;
            if(!run.Ready){run.Replan=true;result.text="算完就按这个产量重新规划…";return;}
            if(run.Answer==null)return;
            var e=run.Answer;
            if(e.Suggested>=e.Target){
                result.text=e.SideBlocked?"产量够，但副产物出口会堵住。":"能达到原目标，不用调低。";return;
            }
            if(e.Suggested<1e-6){result.text="这样几乎产不出东西，先补足原料。";return;}
            // Only the production rate changes. The editor owns conversion
            // to items/second, validation and invalidation of the old plan.
            rateField.text=RateInput.Show(e.Suggested,lineUi.Seconds);
        }

        System.Collections.IEnumerator DeliverSupply(SupplyRun run,SupplyTrial trial,
            Dictionary<SupplyTrial.Port,double> rates,Text result){
            // No per-keystroke long simulation on the Unity thread.
            yield return new WaitForSecondsRealtime(.12f);
            if(run.Canceled||!result||!CheckingSupply())yield break;
            System.Threading.ThreadPool.QueueUserWorkItem(_=>run.Execute(trial,rates));
            while(!run.Ready){
                if(run.Canceled||!result||!CheckingSupply()||!visible||page!=Page.Calc){
                    run.Canceled=true;yield break;
                }
                yield return null;
            }
            if(run.Canceled||supplyRun!=run||!result||!CheckingSupply()||!visible||page!=Page.Calc)yield break;
            if(run.Error!=null){
                Logger.LogWarning("Supply estimate failed. "+run.Error);
                result.text="试算失败，请重新生成蓝图后再试。";
                yield break;
            }
            result.text=SupplyResult(run.Answer);
            if(run.Replan)ApplySupplyTarget(run,result);
        }

        void UpdateDelivery(Text result,Dictionary<SupplyTrial.Port,Text> labels){
            if(supplyRun!=null)supplyRun.Canceled=true;
            supplyRun=null;
            var rates=new Dictionary<SupplyTrial.Port,double>();
            foreach(var entry in supplyFields){
                double amount;
                if(Expression.Try(entry.Value,out amount)&&amount>=0)rates.Add(entry.Key,amount);
            }
            foreach(var pair in labels)
                if(pair.Value)pair.Value.text=DeliveryValue(pair.Key);
            if(rates.Count!=supplyFields.Count){result.text="请填 0 或更大的数，也可以写算式。";return;}
            if(rates.Count==0){result.text="填好任意一种原料后，这里显示能产多少。";return;}
            result.text="正在算…";
            supplyRun=new SupplyRun();
            StartCoroutine(DeliverSupply(supplyRun,supplyTrial,rates,result));
        }

        string DeliveryValue(SupplyTrial.Port port){
            string text;double amount;
            if(!supplyFields.TryGetValue(port,out text))return "够用";
            return Expression.Try(text,out amount)&&amount>=0?CompactRate(amount)+"/分":"填错了";
        }

        void SupplyCheckPanel(RectTransform tree){
            var selected=supplyPort;
            int wide=(int)tree.sizeDelta.x-276;
            var trial=supplyTrial;
            Title(tree,"实供试算",13,46,120,30,14);
            ButtonAt(tree,"清空",147+wide,47,56,28,()=>{supplyFields.Clear();Dirty();},5,12);
            ButtonAt(tree,"返回",208+wide,47,56,28,()=>SupplyTab(1),5,12);
            Label(tree,"填上每种原料每分钟实际能送到多少，看产量会变成多少。没填的按够用算。",13,79,251+wide,42,12,Mute,
                TextAnchor.MiddleLeft,false,true);
            var labels=new Dictionary<SupplyTrial.Port,Text>();
            Rows(tree,"deliveries",11,126,254+wide,116,trial.Ports.Count,29,(row,i)=>{
                var port=trial.Ports[i];float w=row.sizeDelta.x;
                bool on=port==selected;
                var r=Round(row,0,0,w,27,on?Selected:C(0x203650,.4f),5);
                Icon(r,port.Item,6,3,20);
                string lane=port.IsLane?"  第 "+port.Number+" 路":port.Count>1?"  合计":"";
                Label(r,World.Name(port.Item)+lane,31,0,w-110,27,12,on?Teal:Ice);
                labels[port]=Label(r,DeliveryValue(port),w-78,0,70,27,12,supplyFields.ContainsKey(port)?Ice:Mute,TextAnchor.MiddleRight);
                ActionOn(r,()=>SelectDelivery(port));
            },false);
            string title=World.Name(selected.Item)+(selected.IsLane?" 第 "+selected.Number+" 路":selected.Count>1?" 合计":"");
            Label(tree,title+"每分钟送到",13,252,150+wide,26,13,Ice);
            Right(tree,"满产要 "+CompactRate(selected.Demand),143+wide,252,121,26,12,Mute);
            var result=Label(tree,"",25,379,227+wide,72,13,Ice);
            Round(tree,13,369,251+wide,92,Track,6);
            result.transform.SetAsLastSibling();
            string initial;
            supplyFields.TryGetValue(selected,out initial);
            var input=InputBox(14,282,177+wide,33,"如 180 或 6 × 30",initial??"",36,t=>{
                if(!CheckingSupply()||trial!=supplyTrial||supplyPort!=selected)return;
                if(String.IsNullOrWhiteSpace(t))supplyFields.Remove(selected);
                else{
                    foreach(var p in trial.Ports)
                        if(p.Item==selected.Item&&p.IsLane!=selected.IsLane)supplyFields.Remove(p);
                    supplyFields[selected]=t;
                }
                UpdateDelivery(result,labels);
            });
            var frame=(RectTransform)input.transform.parent;
            frame.SetParent(tree,false);
            frame.anchoredPosition=new Vector2(13,-281);
            ButtonAt(tree,"清除",199+wide,282,65,33,()=>{input.text="";},5,13);
            string belts=selected.Limit>0?"这路传送带每分钟最多送 "+CompactRate(selected.Limit)+" 件。":"";
            if(selected.Count>1)belts+=selected.IsLane?"黄圈是选中的带口。填了分路就不看合计。":"填了合计就不看分路。";
            Label(tree,belts,13,319,251+wide,42,12,Mute,TextAnchor.MiddleLeft,false,true);
            HintOn(ButtonAt(tree,"按这个产量重新规划",13,469,251+wide,32,()=>ApplySupplyTarget(supplyRun,result),0,13),
                "只把目标产量调低到能做到的数，其他设置不变");
            Label(tree,DeliveryFacts(selected),13,508,251+wide,80,12,Mute,TextAnchor.UpperLeft,false,true);
            UpdateDelivery(result,labels);
        }
        // Planet figures are only a reference. Other lines may take a share.
        string DeliveryFacts(SupplyTrial.Port port){
            string text="";
            if(oreHistory!=null&&oreHistory.Make+oreHistory.Use>0)
                text="参考：本星近 1 分钟产 "+CompactRate(oreHistory.Make)+"，耗 "+CompactRate(oreHistory.Use)+"。";
            if(oreSource==null)return text;
            double per=CurrentPointRate();
            if(text!="")text+="\n";
            string rigs=string.Join("、",new[]{oreSource.Miners>0?"小矿机 "+oreSource.Miners+" 台":"",
                oreSource.Advanced>0?"大矿机 "+oreSource.Advanced+" 台":""}.Where(s=>s!="").ToArray());
            text+=rigs==""?"本星还没有矿机在采它。":"本星有"+rigs+"，每分钟约采 "+CompactRate(oreSource.Extraction)+
                (oreSource.Limited>0?"，其中 "+oreSource.Limited+" 台被带速限制":"")+"。";
            if(per>0)text+="满产要覆盖 "+OreSource.Points(port.Demand,per)+" 个矿点。";
            return text;
        }

        bool SurveyCurrent(){
            return surveySnapshot!=null&&World.Playing&&Here(surveySession)&&GameMain.localStar!=null&&
                GameMain.localStar.id==surveySnapshot.Star&&
                (GameMain.localPlanet==null?0:GameMain.localPlanet.id)==surveySnapshot.Local;
        }

        void ViewResource(int item){
            if(LastTarget(false)!=null)OpenLines();
            else if(LastTarget(true)!=null)OpenShop();
            else ToProduct(lineUi.Product);
            surveySnapshot=null;
            OpenResourceSurvey();
            if(surveySnapshot==null)return;
            surveyFocus=item;
            if(MallGoals){shopView=1;Dirty();return;}
            ResetPlanTabs();lineUi.RouteTab=1;
            Dirty();
        }

        void OpenResourceSurvey(){
            var here=World.Playing?GameMain.localPlanet:null;
            var star=World.Playing?GameMain.localStar:null;
            if(star==null||star.planets==null){Alert("进入星系后可盘点已探测资源。");return;}
            bool refresh=SurveyCurrent();
            surveySnapshot=new ResourceSurveyLive(star,here,GameMain.history,GameMain.data.gameDesc.isInfiniteResource);
            surveySession=SessionRef();
            if(!refresh){surveyPlanet=surveySnapshot.Local;surveyFocus=0;}
            Top("resources");Dirty();
        }

        void ChooseSurveyPlanet(int id){
            surveyPlanet=id;Top("resources");Dirty();
        }

        static string ReserveText(ResourceAmount a){
            if(a.Oil)return "涌量 "+CompactRate(a.OilFlow)+"/分";
            if(a.Nodes>0){
                string reserve=a.Ore>=100000000?Num(a.Ore/100000000.0)+"亿":
                    a.Ore>=10000?Num(a.Ore/10000.0)+"万":a.Ore.ToString();
                return (a.Infinite?"储量无限":"还剩 "+reserve)+(a.GasGiants>0?"，气态行星也有":"");
            }
            if(a.Oceans>0)return "海洋，水泵 "+a.Pumps+" 台";
            if(a.GasGiants>0)return "气态行星，采集器 "+a.Collectors+" 台";
            return "没有发现";
        }

        static HintInfo ResourceHint(ResourceAmount a,double need){
            var info=new HintInfo{Item=a.Item,Title=World.Name(a.Item),Status="每分钟"};
            if(need>0)info.Add("规划要用",Num(need));
            info.Add("现在约采",Num(a.Rate));
            if(need>0)info.Add(a.Rate>=need?"多出":"还差",Num(Math.Abs(a.Balance(need))));
            if(a.Nodes>0){
                info.Add(a.Oil?"油井":"小矿机 / 大矿机",a.Oil?a.Wells.ToString():a.Miners+" / "+a.Advanced);
                info.Add(a.Oil?"自然涌量 / 分":"剩余储量",a.Oil?Num(a.OilFlow):a.Infinite?"无限":a.Ore.ToString());
                info.Add("在采 / 总矿点",a.Covered+" / "+a.Nodes);
                if(!a.Oil)info.Add("没开采的储量",a.Infinite&&a.FreeNodes>0?"无限":a.UncoveredOre.ToString());
                info.Add("还能多采 / 分",Num(a.Potential));
                info.Action="按普通矿机满电、每点一台估算";
            }
            if(a.Oceans>0)info.Add("有海洋的星球 / 水泵",a.Oceans+" / "+a.Pumps);
            if(a.GasGiants>0){
                info.Add("气态行星 / 采集器",a.GasGiants+" / "+a.Collectors);
                info.Add("气源基础量 / 分",Num(a.GasFlow));
            }
            return info;
        }

        bool DrawResourceSurvey(RectTransform tree){
            var snapshot=surveySnapshot;
            int wide=(int)tree.sizeDelta.x-276;
            if(!SurveyCurrent()){
                surveySnapshot=null;return false;
            }
            var scope=snapshot.Planets.FirstOrDefault(p=>p.Planet==surveyPlanet)??snapshot.SystemTotal;
            bool local=scope.Planet!=0&&scope.Planet==snapshot.Local;
            Selector(tree,11,47,134+wide,29,local?"本星资源":scope.Name,()=>{
                var list=new List<MenuEntry>{new MenuEntry("本星系合计",()=>ChooseSurveyPlanet(0),scope.Planet==0)};
                foreach(var p in snapshot.Planets){
                    int id=p.Planet;
                    list.Add(new MenuEntry(p.Name,()=>ChooseSurveyPlanet(id),id==scope.Planet,0,id==snapshot.Local?"本星":""));
                }
                return list;
            },0,255);
            ButtonAt(tree,"刷新",151+wide,47,54,29,OpenResourceSurvey,5,12);
            ButtonAt(tree,"返回",210+wide,47,54,29,()=>{surveySnapshot=null;Dirty();},5,12);
            bool actual=HasLayout;
            var plan=actual||MallGoals?null:FeedPlan();
            var demand=actual?lineUi.Displayed.Pick.NetInlets:MallGoals&&shopResult!=null?
                shopResult.Layout.NetInlets:plan==null?new Dictionary<int,double>():plan.Supply;
            var rows=scope.Items.Values.ToList();
            // Keep required resources in the list even if this planet lacks them.
            if(snapshot.Planets.Count>0){
                foreach(int item in demand.Keys.Concat(new[]{surveyFocus}).Distinct())
                    if(snapshot.Raw.Contains(item)&&!scope.Items.ContainsKey(item))rows.Add(new ResourceAmount(item));
            }
            rows=rows.OrderByDescending(a=>a.Item==surveyFocus).ThenByDescending(a=>demand.ContainsKey(a.Item))
                .ThenBy(a=>a.Balance(PlantBalance.At(demand,a.Item))).ThenBy(a=>a.Item).ToList();
            // Only resources this plan uses can be short. The rest just list what is there.
            Label(tree,(rows.Any(a=>demand.ContainsKey(a.Item))?"这份规划要用的排在前面。":"")+"每分钟件数，按现有矿机和供电估算。",12,79,252+wide,36,12,Mute,
                TextAnchor.MiddleLeft,false,true);
            const int pitch=70;
            Rows(tree,"resources",10,118,257+wide,428,rows.Count,pitch,(row,i)=>{
                var a=rows[i];double need=PlantBalance.At(demand,a.Item),balance=a.Balance(need);
                float w=row.sizeDelta.x;
                var r=Round(row,0,0,w,pitch-5,C(0x203650,.45f),6);
                Icon(r,a.Item,6,4,19);
                Label(r,World.Name(a.Item),30,2,w-140,22,13,Ice);
                if(need>0)Right(r,balance<0?"还差 "+CompactRate(-balance):"够用，多 "+CompactRate(balance),w-108,2,99,22,12,balance<0?Gold:Teal);
                int gear=a.Miners+a.Advanced+a.Wells+a.Pumps+a.Collectors;
                Label(r,(need>0?"要用 "+CompactRate(need)+"，":"")+(a.Rate>0?"现在约采 "+CompactRate(a.Rate):gear>0?gear+" 台采集设备没在出货":"还没有开采"),9,23,w-18,20,12,need>0?Ice:Mute);
                Label(r,ReserveText(a)+(a.FreeNodes>0?"，"+a.FreeNodes+" 个矿点没开采"+(a.Potential>0&&wide>60?"，约可多采 "+CompactRate(a.Potential):""):""),9,42,w-18,20,12,Mute);
                DataHint(r,()=>ResourceHint(a,need));
            },false);
            if(snapshot.Planets.Count==0||rows.Count==0){
                Center(tree,"还没有资源数据",10,224,256+wide,30,14,Ice,true);
                Center(tree,"先解锁宇宙探索，再到星图里探测星球",10,254,256+wide,26,12,Mute);
            }
            Tile(tree,12,555,252+wide,1,LineC);
            Label(tree,"已探测 "+snapshot.Planets.Count+" / "+snapshot.PlanetCount+" 颗星球，没扣其他产线的用量",12,560,253+wide,30,12,Mute);
            return true;
        }
    }
}
