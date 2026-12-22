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
        string oreTime="";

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
            string demand="铁矿需 "+CompactRate(need)+"/分";
            double per=CurrentPointRate();
            string points=per>0?"    ·    满电小矿机需覆盖 "+OreSource.Points(need,per):"";
            var iron=lineUi.PreviewModel.Chain.Nodes[GameIds.IronIngot];
            if(iron.Recipe!=null&&iron.Recipe.In.Length==1&&iron.Recipe.In[0]==GameIds.IronOre&&iron.Gain>0){
                double full=q.Capacity[GameIds.IronIngot]*iron.Recipe.Qty[0]/iron.Recipe.Amount(iron.Id)/iron.Gain;
                demand+="    ·    "+q.Units[iron.Id].Count+" 座铁块炉全开 "+CompactRate(full)+"/分";
                if(per>0)points+=" / "+OreSource.Points(full,per);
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
            string speed=lanes>0?"矿带 "+lanes+" 路，最慢 "+CompactRate(belt/60)+"/秒":"";
            speed+=ArmNote("进矿",oreArm,stock)+ArmNote("铁块",ingotArm,stock);
            Tile(map,12,top,711,1,LineC);
            Label(map,demand+points+(per>0?" 点":""),16,top+2,698,22,12,Ice);
            Label(map,speed,16,top+23,698,22,12,Blue);
        }

        static string ArmNote(string material,BlueprintBuilding arm,Stock stock){
            return arm==null?"":"    ·    "+material+"最慢单爪 "+ArmTransport.Span(arm)+" 格 "+
                CompactRate(ArmTransport.Rate(stock,arm)/60)+"/秒";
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
            oreTime=DateTime.Now.ToString("HH:mm:ss");
            Dirty();
        }

        static string SupplyResult(SupplyTrial.Estimate e){
            string status="预计 "+CompactRate(e.Rate)+" / 目标 "+CompactRate(e.Target)+" 件/分";
            if(e.Met)status+="\n预计达标，末端可间歇待料。";
            else if(e.Waiting>0)
                status+="\n"+World.Name(e.Stage)+"工序 "+e.Waiting+" 台待料\n缺 "+World.Name(e.Missing)+
                    (e.Shortfall>1e-7?" "+CompactRate(e.Shortfall)+"/分":"");
            else status+="\n检查进带、分拣器跨距和出货。";
            if(e.SideBlocked)status+="\n副产物出口有积压。";
            else if(e.OverCapacity)status+="\n已按各路带宽限流。";
            else if(e.Seconds==21600)status+="\n已复核 6 小时供料。";
            return status;
        }

        void ApplySupplyTarget(SupplyRun run,Text result){
            if(!CheckingSupply()||run==null||run!=supplyRun||run.Canceled)return;
            if(!run.Ready){run.Replan=true;result.text="试算完毕后按实供重算…";return;}
            if(run.Answer==null)return;
            var e=run.Answer;
            if(e.Suggested>=e.Target){
                result.text=e.SideBlocked?"请检查副产物出口。":"预计达到原目标，无需调低。";return;
            }
            if(e.Suggested<1e-6){result.text="预计产出过低，请补足原料后再重算。";return;}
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
            if(rates.Count!=supplyFields.Count){result.text="请输入非负到带量或算式，断料填 0。";return;}
            if(rates.Count==0){result.text="填写一项或多项实际到带量。\n未填的进料口按充足供料试算。";return;}
            result.text="按带速和分拣器跨距试算中…";
            supplyRun=new SupplyRun();
            StartCoroutine(DeliverSupply(supplyRun,supplyTrial,rates,result));
        }

        string DeliveryValue(SupplyTrial.Port port){
            string text;double amount;
            if(!supplyFields.TryGetValue(port,out text))return "—";
            return Expression.Try(text,out amount)&&amount>=0?CompactRate(amount):"请检查";
        }

        void SupplyCheckPanel(RectTransform tree){
            var selected=supplyPort;
            int wide=(int)tree.sizeDelta.x-276;
            var trial=supplyTrial;
            Label(tree,"到带量 / 分",12,46,96,30,14,Ice);
            ButtonAt(tree,"刷新",103+wide,47,49,28,OpenSupplyCheck,1,12);
            ButtonAt(tree,"清空",158+wide,47,49,28,()=>{supplyFields.Clear();Dirty();},0,12);
            ButtonAt(tree,"返回",213+wide,47,50,28,()=>SupplyTab(1),0,12);
            var labels=new Dictionary<SupplyTrial.Port,Text>();
            Rows(tree,"deliveries",11,83,254+wide,116,trial.Ports.Count,29,(row,i)=>{
                var port=trial.Ports[i];float w=row.sizeDelta.x;
                var r=Round(row,0,0,w,27,port==selected?Selected:RowTone(i),4);
                Icon(r,port.Item,4,3,20);
                string lane=port.IsLane?"  第 "+port.Number+" 路":port.Count>1?"  合计":"";
                Label(r,World.Name(port.Item)+lane,29,0,w-92,27,12,Ice);
                labels[port]=Label(r,DeliveryValue(port),w-62,0,54,27,12,Teal,TextAnchor.MiddleRight);
                ActionOn(r,()=>SelectDelivery(port));
            },false);
            string demand=selected.IsLane?"带口标注 ":"目标需求 ";
            Label(tree,demand+CompactRate(selected.Demand)+"/分"+(selected.Limit>0?
                "   ·   带宽 "+CompactRate(selected.Limit)+"/分":""),13,202,251+wide,24,12,Blue);
            string hint=selected.Count<=1?"本星产耗只作参考，请填写本线实收量。":
                selected.IsLane?"黄圈为所选带口，按分路填会清除合计。":"按合计填会清除该原料的分路限量。";
            Label(tree,hint,13,226,251+wide,23,12,Mute);
            Tile(tree,13,253,251+wide,1,LineC);
            if(oreSource!=null){
                var a=oreSource;
                double per=CurrentPointRate();
                Label(tree,"普通矿机满电 "+CompactRate(per)+"/分/点，需 "+
                    OreSource.Points(selected.Demand,per)+" 点",13,258,251+wide,22,12,Ice);
                Label(tree,"小矿机 "+a.Miners+" 台，大矿机 "+a.Advanced+" 台，估采 "+CompactRate(a.Extraction)+"/分",
                    13,280,251+wide,22,12,Ice);
                Label(tree,"小矿机直出约 "+CompactRate(a.DirectRate)+"/分"+
                    (a.Limited>0?"，"+a.Limited+" 台带速不足":"，仅计首段"),13,302,251+wide,22,12,a.Limited>0?Gold:Mute);
            }else{
                Label(tree,"填每分钟送至带头的数量，可用算式。\n合流或分流后请分别核对实际带速。\n本星总量未扣其他线路分走的份额。",
                    13,255,251+wide,69,12,Mute);
            }
            if(oreHistory!=null)
                Label(tree,"本星近 1 分钟  产 "+CompactRate(oreHistory.Make)+"  耗 "+CompactRate(oreHistory.Use)+
                    "   "+oreTime,13,323,251+wide,23,12,Blue);
            else Label(tree,"暂无本星产耗记录，可直接输入。",13,323,251+wide,23,12,Mute);
            Tile(tree,13,350,251+wide,1,LineC);
            string title=World.Name(selected.Item)+(selected.IsLane?" 第 "+selected.Number+" 路":selected.Count>1?" 合计":"");
            Label(tree,title+" 实收 / 分",13,353,251+wide,24,13,Ice);
            var result=Label(tree,"",14,440,248+wide,86,13,Blue);
            string initial;
            supplyFields.TryGetValue(selected,out initial);
            var input=InputBox(14,382,177+wide,33,"如 180 或 6 × 30",initial??"",36,t=>{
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
            frame.anchoredPosition=new Vector2(13,-381);
            ButtonAt(tree,"清除",199+wide,382,64,33,()=>{input.text="";},0,13);
            Label(tree,"自动试算，未填原料及喷涂用药按足量。",13,418,251+wide,23,12,Mute);
            ButtonAt(tree,"按实供重算",14,531,248+wide,32,()=>ApplySupplyTarget(supplyRun,result),1,13);
            Label(tree,"仅下调目标，保留单位与设备设置。",13,565,251+wide,26,12,Mute);
            UpdateDelivery(result,labels);
        }

        bool SurveyCurrent(){
            return surveySnapshot!=null&&World.Playing&&Here(surveySession)&&GameMain.localStar!=null&&
                GameMain.localStar.id==surveySnapshot.Star&&
                (GameMain.localPlanet==null?0:GameMain.localPlanet.id)==surveySnapshot.Local;
        }

        void ViewResource(int item){
            if(Target==null)ToProduct(lineUi.Product);
            else OpenProduction();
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
                return (a.Infinite?"无限矿":"余矿 "+reserve)+(a.GasGiants>0?" + 气源":"");
            }
            if(a.Oceans>0)return "海洋液源";
            if(a.GasGiants>0)return "轨道气源";
            return "未发现";
        }

        static HintInfo ResourceHint(ResourceAmount a,double need){
            var info=new HintInfo{Item=a.Item,Title=World.Name(a.Item),Status="每分"};
            info.Add("规划需求",Num(need));
            info.Add("在采估算",Num(a.Rate));
            info.Add(a.Rate>=need?"余量":"缺口",Num(Math.Abs(a.Balance(need))));
            if(a.Nodes>0){
                info.Add(a.Oil?"油井":"小矿机 / 大矿机",a.Oil?a.Wells.ToString():a.Miners+" / "+a.Advanced);
                info.Add(a.Oil?"自然涌量 / 分":"剩余储量",a.Oil?Num(a.OilFlow):a.Infinite?"无限":a.Ore.ToString());
                info.Add("已覆盖 / 总点数",a.Covered+" / "+a.Nodes);
                if(!a.Oil)info.Add("未覆盖储量",a.Infinite&&a.FreeNodes>0?"无限":a.UncoveredOre.ToString());
                info.Add("可增采 / 分",Num(a.Potential));
                info.Action="按普通设备满电、每点覆盖一次估算";
            }
            if(a.Oceans>0)info.Add("液源星 / 水泵",a.Oceans+" / "+a.Pumps);
            if(a.GasGiants>0){
                info.Add("气源星 / 采集器",a.GasGiants+" / "+a.Collectors);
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
            ButtonAt(tree,"刷新",151+wide,47,53,29,OpenResourceSurvey,1,12);
            ButtonAt(tree,"返回",210+wide,47,54,29,()=>{surveySnapshot=null;Dirty();},0,12);
            Label(tree,"已读 "+snapshot.Planets.Count+" / "+snapshot.PlanetCount+" 颗星球    ·    "+snapshot.TimeLabel,12,79,254,24,12,Blue);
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
            Label(tree,(actual?"蓝图净需求":MallGoals?"超市进料":plan==null?"目标无效":"配方需求")+" · "+(local?"本星":"所选范围")+"在采估算 / 分",12,102,254,24,12,Ice);
            Rows(tree,"resources",10,131,257+wide,365,rows.Count,90,(row,i)=>{
                var a=rows[i];double need=PlantBalance.At(demand,a.Item),balance=a.Balance(need);
                float w=row.sizeDelta.x;
                var r=Round(row,0,0,w,85,RowTone(i),6);
                r.GetComponent<Image>().raycastTarget=true;
                Icon(r,a.Item,5,4,19);
                Label(r,World.Name(a.Item),29,1,w-120,24,13,Ice);
                Right(r,(balance<0?"缺口 ":"余量 ")+CompactRate(Math.Abs(balance)),w-93,1,85,24,12,balance<0?Gold:Teal);
                Label(r,"需 "+CompactRate(need)+"    ·    在采 "+CompactRate(a.Rate),9,22,w-16,21,12,Blue);
                Label(r,ReserveText(a)+(a.Nodes>0?"    未覆盖 "+a.FreeNodes+" 点":""),9,42,w-16,21,12,Mute);
                string potential=a.Nodes>0?"可增采约 "+CompactRate(a.Potential)+"/分":"";
                if(a.GasGiants>0)potential+="   轨道采集器 "+a.Collectors;
                if(a.Oceans>0)potential="水泵 "+a.Pumps+" 台   ·   液源星 "+a.Oceans+" 颗";
                Label(r,potential,9,62,w-16,21,12,Mute);
                DataHint(r,()=>ResourceHint(a,need));
            },false);
            if(snapshot.Planets.Count==0||rows.Count==0)
                Center(tree,"暂无可读资源\n请先解锁宇宙探索并在星图探测",10,224,256+wide,48,13,Mute);
            Label(tree,"按供电、采速和库存快照估算\n余量未扣其他产线用量或运输损耗",12,501,253,48,12,Mute);
            Tile(tree,12,555,252+wide,1,LineC);
            Label(tree,"仅统计已探测星球，悬停查看设备明细",12,560,253,30,12,Blue);
            return true;
        }
    }
}
