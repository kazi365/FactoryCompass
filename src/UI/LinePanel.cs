using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        static string RatesText(Dictionary<int,double> entries){
            return string.Join("  ",entries.Select(x=>World.Name(x.Key)+" "+x.Value.ToString("0.##")).ToArray());
        }
        void PowerOptions(RectTransform host,float y){
            Selector(host,94,y,203,32,PowerModes[lineUi.CalcGrid],delegate{
                var entries=new List<MenuEntry>();
                for(int i=0;i<PowerModes.Length;i++){
                    int k=i,id=k==0?0:k==1?GameIds.TeslaTower:GameIds.SatelliteSubstation;
                    bool open=id==0||World.Item(id);
                    string note=!open?"未解锁":id>0&&World.Playing?"有 "+World.Have(id):"";
                    entries.Add(new MenuEntry(PowerModes[k],open?(Action)delegate{
                        if(id>0&&!World.Item(id)){Alert(World.Name(id)+" 尚未解锁");return;}
                        lineUi.CalcGrid=k;Schedule();
                    }:null,k==lineUi.CalcGrid,id,note));
                }
                return entries;
            },0,234);
            Label(host,PowerDetails[lineUi.CalcGrid],314,y,397,32,13,Mute);
        }
        static readonly string[] RoutingModes={"自动","直连","分流","集装"};
        void RoutingOptions(RectTransform host){
            string[] tips={"按产量、占地和用料比较接法","每条带依次经过各道工序","同种原料供多排设备时，使用四向分流器","两条同种中间品满带，先集装合流，再分给下游"};
            ChoiceList(host,94,140,203,32,RoutingModes,lineUi.CalcRouting,k=>{
                if(k>=2&&!World.Item(GameIds.Splitter)){Alert(World.Name(GameIds.Splitter)+" 尚未解锁");return;}
                if(k==3&&!World.Item(GameIds.Piler)){Alert(World.Name(GameIds.Piler)+" 尚未解锁");return;}
                lineUi.CalcRouting=k;Schedule();
            });
            string info=tips[lineUi.CalcRouting];
            if(HasLayout){
                var pick=lineUi.Displayed.Pick;
                var ids=pick.FeedPilers>0?pick.Packed:pick.Branched;
                string names=string.Join("、",ids.Take(3).Select(World.Name).ToArray());
                if(ids.Count>3)names+="等 "+ids.Count+" 种";
                if(lineUi.CalcRouting==3&&pick.FeedPilers==0)info="未找到可合并的两条同料满带"+(pick.FeedSplitters>0?"，已分流":"");
                else if(ids.Count>0)info=(pick.FeedPilers>0?"集装   ":"分流   ")+names;
                else if(lineUi.CalcRouting==2)info="没有合适的共用支路或分流器不足";
                else info=lineUi.CalcRouting==0?"本图采用直连，省去额外设备":tips[lineUi.CalcRouting];
            }
            Label(host,info,314,140,397,32,13,Mute);
        }
        void LogisticsPanel(RectTransform host,int h,bool ready){
            if(ready&&lineUi.Detail==LogisticsDetail.Facilities){
                FacilityPanel(host,h,lineUi.Displayed.Pick,delegate{lineUi.Detail=LogisticsDetail.None;Dirty();});
                return;
            }
            if(lineUi.StationMode!=0&&lineUi.Detail==LogisticsDetail.Ports){
                StationTrades(host,h);
                return;
            }
            Label(host,"物流接入",16,13,76,30,13,Ice);
            TransportSelector(host,94,13,203,32,true);
            if(lineUi.Ports.Count>0)Label(host,PortSummary(),314,13,385,32,13,Blue);
            else if(ready&&lineUi.Displayed.Pick.Modular)Label(host,SplitSummary(lineUi.Displayed),314,13,280,32,13,Blue);
            else if(lineUi.StationMode==0)Label(host,lineUi.BeltOnly?"仅使用传送带进料":
                AtWorkspace&&workspace.Feed==SupplyPreset.Box?"使用配送箱，可逐项指定入口":"自动选择接入方式，必要时使用物流塔",314,13,368,32,13,Mute);
            else if(lineUi.DockSide!=1)Label(host,"同料满带可自动集装进塔",314,13,276,32,13,Mute);
            if(lineUi.StationMode==0){
                Label(host,"成品出口",16,51,76,30,13,Mute);
                ChoiceList(host,94,53,203,32,new[]{"直出","分两路","集装","自动"},lineUi.CalcOutlet,k=>{
                    if(k==1&&!World.Item(GameIds.Splitter)||k==2&&!World.Item(GameIds.Piler)){Alert("出货设备尚未解锁");return;}
                    lineUi.CalcOutlet=k;Schedule();
                });
                Label(host,"只改变成品带，仓储和运输自行接入",314,53,397,32,13,Mute);
            }else{
                ButtonAt(host,"塔内供需  ›",599,13,111,30,delegate{lineUi.Detail=LogisticsDetail.Ports;Top("ports90");Dirty();},1,13);
                Label(host,"对接方式",16,51,76,30,13,Mute);
                Options(host,94,51,616,30,new[]{"进出都接塔","塔进料 · 成品留带","带进料 · 塔收成品"},lineUi.DockSide,k=>{lineUi.DockSide=k;Schedule();},13);
            }
            Tile(host,16,92,704,1,LineC);
            Label(host,"供电",16,101,76,30,13,Ice);
            PowerOptions(host,101);
            Label(host,"线内运输",16,138,76,30,13,Mute);
            RoutingOptions(host);
            Tile(host,16,202,704,1,LineC);
            Label(host,"布局排列",16,214,76,32,13,Ice);
            ChoiceList(host,94,214,203,32,new[]{"自动","普通排","共带 / 直连","短排续建","窄纬带","紧凑矩阵"},lineUi.FormMode,k=>{lineUi.FormMode=k;Schedule();});
            Label(host,"走向",372,214,70,32,13,Mute);
            ChoiceList(host,445,214,217,32,new[]{"左进右出","右进左出"},lineUi.ReverseLine?1:0,k=>{lineUi.ReverseLine=k==1;Schedule();});
            ButtonAt(host,"参考本地蓝图  "+(lineUi.LikeHistory?"开":"关"),16,384,174,32,delegate{lineUi.LikeHistory=!lineUi.LikeHistory;Schedule();},lineUi.LikeHistory?1:0,13);
            SpanControl(host,16,LogisticsDetail.Width,lineUi.SiteW,v=>{lineUi.SiteW=v;Schedule();});
            SpanControl(host,372,LogisticsDetail.Height,lineUi.SiteH,v=>{lineUi.SiteH=v;Schedule();});
            if(lineUi.Detail==LogisticsDetail.None)
                Label(host,"点宽高上限选择预设或逐格调整。窄纬带会比较两个方向。",17,300,700,30,12,Mute);
            Tile(host,16,377,704,1,LineC);
            var st=lineUi.PreviewModel==null?null:lineUi.PreviewModel.Stock;
            string sample=!lineUi.LikeHistory?"启用本地参考后，按同产品蓝图比较间距、带长、分流和直连。收藏权重更高。":
                historyPending?"读取本地蓝图  "+historyIndex+" / "+catalog.All.Count:
                st==null||st.RefCount==0?"本地未找到同产品样本，使用通用排布。":
                "参考 "+st.RefCount+" 张    平均排长 "+st.RefRun+" 台    间距 "+st.RefPitch+" 格    单机占地 "+Num(Math.Round(st.RefArea,1))+" 格";
            Label(host,sample,203,380,504,39,13,lineUi.LikeHistory?Blue:Mute);
            if(ready){
                var q=lineUi.Displayed.Pick;
                int alerts=q.Facilities.Warnings;
                ButtonAt(host,alerts>0?"配船与功耗 · "+alerts+" 塔提醒":"配船与功耗  ›",16,434,163,32,delegate{
                    lineUi.Detail=LogisticsDetail.Facilities;Top("facility");Dirty();
                },alerts>0?1:0,13);
                Label(host,FacilityPower(q),187,428,384,44,12,Blue);
            }
            bool tune=ready&&!lineUi.Displayed.Pick.IsFractionator&&lineUi.Displayed.Pick.LoopRecipe==0;
            if(tune)ButtonAt(host,"高级调整  ›",577,434,130,32,()=>UseLive(true),0,13);
        }
        static string FacilityPower(ChainSheets q,bool total=true){
            if(q.Power<=0)return "辅助/物流 "+Num(q.AuxiliaryMW)+" MW（未记录设备功率）";
            return "设备 "+Num(q.Power)+" MW + 辅助/物流 "+Num(q.AuxiliaryMW)+" MW"+(total?"（估算总计 "+Num(q.TotalMW)+" MW）":"");
        }
        void FacilityPanel(RectTransform host,int h,ChainSheets set,Action close){
            var f=set.Facilities;var p=f.Profile;
            ButtonAt(host,"‹  返回",16,12,90,30,close,0,13);
            Label(host,FacilityPower(set),120,10,592,34,15,Ice);
            Label(host,"分拣 "+Num(f.SorterMW)+"   喷涂 "+Num(f.CoaterMW)+"   集装 "+Num(f.PilerMW)+
                "   配送 "+Num(f.DispenserMW)+"   物流塔 "+Num(f.TowerMW)+" MW",16,49,696,25,13,Blue);
            Label(host,set.CourierMW>0?"设备含配送飞行 "+Num(set.CourierMW)+" MW，配送仅计剩余充电额度。物流塔按充电上限估算。":"全套蓝图按设备满载、配送器与物流塔同时以设定上限充电估算。实际用电随负载变化。",16,75,700,25,12,Mute);
            Tile(host,16,106,700,1,LineC);
            if(f.Towers.Count==0){
                Center(host,"本方案没有物流塔，无需配置塔内运输机或运输船。",16,183,700,42,14,Mute);
                return;
            }
            Label(host,(World.Playing?"存档科技":"主菜单假设已解锁曲速")+"   运输机 "+Num(p.DroneSpeed)+" m/s · "+p.DroneCarry+
                " 件    运输船 "+Num(p.ShipSpeed)+" m/s · "+p.ShipCarry+" 件    "+
                (p.WarpDrive?"曲速 "+Num(p.WarpSpeed)+" m/s":"曲速未解锁"),16,113,700,26,13,Ice);
            Label(host,"每塔最低建议    本地单程约 314 米    跨星系按 5 / 10 光年试算    翘曲器按满载往返 2 个",16,142,700,26,12,Mute);
            Rows(host,"facility",16,175,702,h-225,f.Towers.Count,63,(row,i)=>{
                var t=f.Towers[i];
                var card=Round(row,0,0,row.sizeDelta.x,60,RowTone(i),5);
                string name="第 "+t.Page+" 页 · "+(t.Item==GameIds.PLS?"行星塔":"星际塔")+" "+t.Number;
                Label(card,name,9,1,177,29,13,Ice);
                Label(card,t.Local<=0?"本地 —":t.NoDrone?"运输机参数不足":"运输机 ≥ "+t.Drones+" 架",189,1,148,29,13,Teal);
                string ships=t.Remote<=0?"星际 —":t.NoWarp?"曲速不可用，跨星系运输未计":
                    "运输船 ≥ "+t.Ships5+" / "+t.Ships10+" 艘    翘曲器 "+Num(t.WarperRate)+" 个/分";
                Label(card,ships,340,1,339,29,13,t.NoWarp?Gold:Teal);
                string note="本地 "+Num(t.Local)+" / 分   星际 "+Num(t.Remote)+" / 分";
                if(t.Busy.Count>0)note+="    带口超过 90%（"+string.Join("、",t.Busy.ToArray())+"）";
                if(t.MissingWarper)note+="    未预留翘曲器槽";
                if(t.OverBays)note+="    超出泊位";
                Label(card,note,9,29,672,27,12,t.Warning?Gold:Mute);
            });
            Label(host,"按本塔独立派遣、满载往返估算。双模式分别按全量计算。若超出泊位，请分塔或由对端分担。",16,h-42,697,31,12,Mute);
        }
        void StationTrades(RectTransform host,int h){
            ButtonAt(host,"‹  返回布局",15,12,110,32,delegate{lineUi.Detail=LogisticsDetail.None;Dirty();},0,13);
            Title(host,"塔内供需",146,12,123,32,17);
            Right(host,"每塔最多 6 个接口（面向 3 口 + 南北 3 口），按需增塔",270,12,440,32,12,Mute);
            Tile(host,15,51,702,1,LineC);
            Label(host,"塔出集装",16,58,76,29,13,Ice);
            int maxStack=World.Playing?Math.Max(1,Math.Min(4,GameMain.history.stationPilerLevel)):4;
            string[] stackLabels={"自动","1 层","2 层","3 层","4 层"};
            for(int k=0;k<5;k++){
                int layer=k;
                bool ok=layer==0||layer<=maxStack;
                bool active=lineUi.DockStack==layer;
                var chip=ButtonAt(host,stackLabels[k],94+k*66,58,62,29,delegate{
                    if(!ok){Alert("当前集装科技上限为 "+maxStack+" 层");return;}
                    lineUi.DockStack=layer;Schedule();
                },active?1:ok?0:4,12);
                HintOn(chip,layer==0?(World.Playing?"按当前科技 "+maxStack+" 层出货":"主菜单默认 1 层，可手动试算 2~4 层"):"需求塔按 "+layer+" 层集装出带");
            }
            if(lineUi.StationMode==2){
                var warp=ButtonAt(host,lineUi.DockWarper?"预留翘曲器槽 ✓":"预留翘曲器槽",458,58,150,29,delegate{lineUi.DockWarper=!lineUi.DockWarper;Schedule();},lineUi.DockWarper?1:0,12);
                HintOn(warp,"为有星际物流的星际塔自动在 5 号槽设空间翘曲器本地需求");
            }
            if(!HasLayout){
                Center(host,"生成有效图纸后，可在此查看和设置各项物料。",16,150,700,55,14,Mute);
                return;
            }
            var outputs=new HashSet<int>(lineUi.Displayed.Pick.SideOutlets.Values);
            outputs.UnionWith(lineUi.Displayed.Pick.Surplus.Keys);outputs.Add(lineUi.Product);
            var ids=lineUi.Displayed.Pick.NetInlets.Keys.Concat(outputs).Distinct().Where(i=>lineUi.Displayed.Pick.Modular||(outputs.Contains(i)?lineUi.DockSide!=1:lineUi.DockSide!=2)).ToList();
            Rows(host,"ports90",12,96,710,h-153,ids.Count,34,(r,i)=>{
                int id=ids[i],mode;lineUi.Trades.TryGetValue(id,out mode);
                Icon(r,id,6,4,23);Label(r,World.Name(id),36,1,163,30,13,Ice);
                Label(r,id==lineUi.Product?"成品供应":outputs.Contains(id)?"副产 "+PlantBalance.At(lineUi.Displayed.Pick.Surplus,id).ToString("0.##")+"/分":"原料需求",208,1,136,30,13,Teal);
                if(lineUi.StationMode==2)Options(r,341,1,339,29,new[]{"本地 + 星际","仅本地","仅星际"},mode,k=>{lineUi.Trades[id]=k;Schedule();},12);
                else Label(r,"本地物流",361,1,211,30,13,Mute);
            });
            Label(host,"已接入带路并预设供需。请另备运输机、运输船和对端货源，跨星系需考虑翘曲器。",20,h-49,687,39,12,Blue);
        }
        void SpanControl(RectTransform host,int left,LogisticsDetail axis,int n,Action<int> set){
            const int y=257;
            bool expanded=lineUi.Detail==axis;
            string name=axis==LogisticsDetail.Width?"宽度":"高度";
            Label(host,name+"上限",left,y,74,30,13,Mute);

            var value=ButtonAt(host,(n==0?"不限":n+" 格")+(expanded?"   ∧":"   ∨"),left+78,y,203,32,delegate{
                lineUi.Detail=expanded?LogisticsDetail.None:axis;
                Dirty();
            },expanded?1:0,13);
            HintOn(value,"按转向后的整图"+name+"限制，点击选择预设");
            if(!expanded)return;
            ButtonAt(host,"−",left+78,y+37,97,28,()=>set(n<=1?0:n-1),0,14);
            ButtonAt(host,"+",left+182,y+37,99,28,()=>set(n==0?16:Math.Min(400,n+1)),0,14);
            int[] vals={0,32,48,64,80,100,128,160};
            Label(host,name+"预设",16,336,74,30,13,Blue);
            Options(host,94,336,616,30,vals.Select(v=>v==0?"不限":v.ToString()).ToArray(),Array.IndexOf(vals,n),k=>{
                lineUi.Detail=LogisticsDetail.None;
                set(vals[k]);
            },12);
        }
    }
}
