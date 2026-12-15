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
            if(lineUi.StationMode!=0&&lineUi.Detail==LogisticsDetail.Ports){
                StationTrades(host,h);
                return;
            }
            Label(host,"物流接入",16,13,76,30,13,Ice);
            ChoiceList(host,94,13,203,32,new[]{"纯带","行星物流站","星际物流站"},lineUi.StationMode,k=>{
                if(k!=0&&!World.Item(k==1?GameIds.PLS:GameIds.ILS)){Alert("该物流站尚未解锁");return;}
                lineUi.Detail=LogisticsDetail.None;lineUi.StationMode=k;Schedule();
            });
            if(ready&&lineUi.Displayed.Pick.Modular)Label(host,lineUi.Displayed.Pick.BeltCopies?"并行拆页，每页独立接带":"超限拆页，各页均为塔进塔出",314,13,280,32,13,Blue);
            else if(lineUi.StationMode==0)Label(host,"使用传送带接入原料",314,13,163,32,13,Mute);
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
            ChoiceList(host,94,214,203,32,new[]{"自动","普通排","共带 / 直连","短排续建","窄纬带"},lineUi.FormMode,k=>{lineUi.FormMode=k;Schedule();});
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
            bool tune=ready&&!lineUi.Displayed.Pick.IsFractionator&&lineUi.Displayed.Pick.LoopRecipe==0;
            if(tune)ButtonAt(host,"高级调整  ›",577,434,130,32,()=>UseLive(true),0,13);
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
