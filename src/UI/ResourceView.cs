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
