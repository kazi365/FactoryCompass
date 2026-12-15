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
        bool checkingOre;
        string oreInput="",oreTime="";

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
            Label(map,demand+points+(per>0?" 点":""),16,top+2,585,22,12,Ice);
            Label(map,speed,16,top+23,585,22,12,Blue);
            ButtonAt(map,"矿源试算",614,top+8,106,32,OpenOreCheck,1,13);
        }

        static string ArmNote(string material,BlueprintBuilding arm,Stock stock){
            return arm==null?"":"    ·    "+material+"最慢单爪 "+ArmTransport.Span(arm)+" 格 "+
                CompactRate(ArmTransport.Rate(stock,arm)/60)+"/秒";
        }

        void OpenOreCheck(){
            surveySnapshot=null;
            lineUi.RouteTab=1;lineUi.HideRoute=false;
            if(!checkingOre)oreInput="";
            checkingOre=true;
            var here=World.Playing?GameMain.localPlanet:null;
            oreSource=here==null?null:ResourceSurveyLive.ReadOre(here,GameIds.IronOre,GameMain.history.miningSpeedScale);
            oreHistory=oreSource==null?null:Measure(here.factory,GameIds.IronOre);
            oreTime=DateTime.Now.ToString("HH:mm:ss");
            Dirty();
        }

        void OreCheckPanel(RectTransform tree){
            var q=lineUi.Displayed.Pick;
            double need=q.NetInlets[GameIds.IronOre],per=CurrentPointRate();
            Label(tree,"铁矿供料核对",12,46,119,31,14,Ice);
            ButtonAt(tree,"刷新",147,47,54,29,OpenOreCheck,1,12);
            ButtonAt(tree,"返回",208,47,55,29,()=>SupplyTab(1),0,12);
            Label(tree,"目标需矿 "+CompactRate(need)+"/分    ·    "+oreTime,13,81,251,25,13,Blue);
            if(per>0)Label(tree,"普通矿机满电 "+CompactRate(per)+"/分/点，需 "+
                OreSource.Points(need,per)+" 点",13,105,251,24,12,Ice);
            Tile(tree,13,137,251,1,LineC);
            if(oreSource!=null){
                var a=oreSource;
                Label(tree,"本星小矿机 "+a.Miners+" 台    大矿机 "+a.Advanced+" 台",13,146,251,24,13,Ice);
                Label(tree,"共采 "+a.Taps+" 点（重叠按台计）",13,170,251,23,12,Mute);
                Label(tree,"机端估算 "+CompactRate(a.Extraction)+"/分，含供电影响",13,193,251,23,12,Ice);
                Label(tree,"小矿机直出 "+a.Direct+" 台，约 "+CompactRate(a.DirectRate)+"/分",13,216,251,23,12,Ice);
                Label(tree,a.Limited>0?a.Limited+" 台直出带低于额定采速，建议升带":"只计直连首段，合流后还需核对带速",
                    13,239,251,23,12,a.Limited>0?Gold:Mute);
                var h=oreHistory;
                Label(tree,"全星近 1 分钟   产 "+CompactRate(h.Make)+"   耗 "+CompactRate(h.Use),13,267,251,24,12,Blue);
                double spare=Math.Max(0,h.Make-h.Use);
                double gap=Math.Max(0,need-spare);
                Label(tree,"仅按净余 "+CompactRate(spare)+"/分，还需 "+CompactRate(gap)+"/分",
                    13,291,251,23,12,gap>0?Gold:Teal);
            }else Center(tree,"进入有矿机的星球后刷新\n查看本星采矿、带速与产耗",12,171,251,87,13,Mute);
            Label(tree,"全星净余不代表本线实送量。多路进矿\n请按各带头标注分配，注意共用带分流。",13,317,251,47,12,Mute);
            Tile(tree,13,373,251,1,LineC);
            Label(tree,"本线带头实送铁矿 / 分（多路合计）",13,381,251,25,12,Ice);
            const string prompt="输入本线每分钟实际供矿量，再点试算。";
            var result=Label(tree,prompt,14,455,248,77,13,Blue);
            // Keep the input local to this panel. Results are invalidated on
            // edits or redraws and the simulation runs only when requested.
            var input=InputBox(14,412,168,33,"如 180 或 6 × 30",oreInput,36,t=>{
                oreInput=t;result.text=prompt;
            });
            var frame=(RectTransform)input.transform.parent;
            frame.SetParent(tree,false);
            frame.anchoredPosition=new Vector2(13,-411);
            ButtonAt(tree,"试算",191,412,72,33,()=>{
                if(!SteelPreview()||lineUi.Displayed.Pick!=q)return;
                double amount;
                if(!Expression.Try(input.text,out amount)||amount<0){
                    result.text="请输入非负供矿量或算式。";return;
                }
                result.text=q.SteelSupplyHint(lineUi.PreviewModel.Chain,lineUi.Displayed.Equipment,amount);
            },2,13);
            ButtonAt(tree,"按供矿量重算",14,531,248,32,()=>{
                if(!SteelPreview()||lineUi.Displayed.Pick!=q)return;
                double amount,goal;
                if(!Goal(out goal)||!Expression.Try(input.text,out amount)||amount<=0){
                    result.text="请输入正数供矿量后重算。";return;
                }
                double next=OreSource.AdjustedTarget(goal,need,amount);
                if(next>=goal){result.text="供矿达到原目标，无需调低。";return;}
                if(next<1e-6){result.text="供矿量过低，请先补足矿源。";return;}
                // Use the same change handler as the main rate editor. Do
                // not alter its units, equipment choices or supply boundary.
                rateField.text=RateInput.Show(next,lineUi.Seconds);
            },1,13);
            Label(tree,"仅下调钢材目标，保留单位与设备设置。",13,565,251,26,12,Mute);
        }

        bool SurveyCurrent(){
            return surveySnapshot!=null&&World.Playing&&Here(surveySession)&&GameMain.localStar!=null&&
                GameMain.localStar.id==surveySnapshot.Star&&
                (GameMain.localPlanet==null?0:GameMain.localPlanet.id)==surveySnapshot.Local;
        }

        void ViewResource(int item){
            surveySnapshot=null;
            OpenResourceSurvey();
            if(surveySnapshot==null)return;
            surveyFocus=item;
            ResetPlanTabs();lineUi.RouteTab=1;lineUi.HideRoute=false;
            Go(Page.Calc);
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
            if(!SurveyCurrent()){
                surveySnapshot=null;return false;
            }
            var scope=snapshot.Planets.FirstOrDefault(p=>p.Planet==surveyPlanet)??snapshot.SystemTotal;
            bool local=scope.Planet!=0&&scope.Planet==snapshot.Local;
            Selector(tree,11,47,134,29,local?"本星资源":scope.Name,()=>{
                var list=new List<MenuEntry>{new MenuEntry("本星系合计",()=>ChooseSurveyPlanet(0),scope.Planet==0)};
                foreach(var p in snapshot.Planets){
                    int id=p.Planet;
                    list.Add(new MenuEntry(p.Name,()=>ChooseSurveyPlanet(id),id==scope.Planet,0,id==snapshot.Local?"本星":""));
                }
                return list;
            },0,255);
            ButtonAt(tree,"刷新",151,47,53,29,OpenResourceSurvey,1,12);
            ButtonAt(tree,"返回",210,47,54,29,()=>{surveySnapshot=null;Dirty();},0,12);
            Label(tree,"已读 "+snapshot.Planets.Count+" / "+snapshot.PlanetCount+" 颗星球    ·    "+snapshot.TimeLabel,12,79,254,24,12,Blue);
            bool actual=HasLayout;
            var plan=actual?null:FeedPlan();
            var demand=actual?lineUi.Displayed.Pick.NetInlets:plan==null?new Dictionary<int,double>():plan.Supply;
            var rows=scope.Items.Values.ToList();
            // Keep required resources in the list even if this planet lacks them.
            if(snapshot.Planets.Count>0){
                foreach(int item in demand.Keys.Concat(new[]{surveyFocus}).Distinct())
                    if(snapshot.Raw.Contains(item)&&!scope.Items.ContainsKey(item))rows.Add(new ResourceAmount(item));
            }
            rows=rows.OrderByDescending(a=>a.Item==surveyFocus).ThenByDescending(a=>demand.ContainsKey(a.Item))
                .ThenBy(a=>a.Balance(PlantBalance.At(demand,a.Item))).ThenBy(a=>a.Item).ToList();
            Label(tree,(actual?"蓝图净需求":plan==null?"目标无效":"配方需求")+" · "+(local?"本星":"所选范围")+"在采估算 / 分",12,102,254,24,12,Ice);
            Rows(tree,"resources",10,131,257,365,rows.Count,90,(row,i)=>{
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
                Center(tree,"暂无可读资源\n请先解锁宇宙探索并在星图探测",10,224,256,48,13,Mute);
            Label(tree,"按供电、采速和库存快照估算\n余量未扣其他产线用量或运输损耗",12,501,253,48,12,Mute);
            Tile(tree,12,555,252,1,LineC);
            Label(tree,"仅统计已探测星球，悬停查看设备明细",12,560,253,30,12,Blue);
            return true;
        }
    }
}
