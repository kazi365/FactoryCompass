using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        static string RatesText(Dictionary<int,double> entries){
            return string.Join("  ",entries.Select(x=>World.Name(x.Key)+" "+x.Value.ToString("0.##")).ToArray());
        }
        void LoopPanel(RectTransform host,int h){
            double goal;
            if(!Goal(out goal)){Center(host,"先填写目标净产量",15,100,700,30,14,Gold);return;}
            var loops=planner.Loops.Values.Where(f=>f.Out.Intersect(f.In).Any(id=>
                f.Amount(id)>f.Qty[Array.IndexOf(f.In,id)])).OrderBy(f=>f.Id).ToList();
            double bonus=planner.Spray==1?planner.Bonus:0;
            Label(host,"按左侧数值计算每分钟净产出"+(bonus>0?"（含增产额外产出）":"（不计喷涂）")+"。每台先投少量启动料。",15,53,700,30,13,Blue);
            Rows(host,"netloops",12,85,710,h-134,loops.Count,74,(r,i)=>{
                var f=loops[i];
                int id=f.Out.Intersect(f.In).First(x=>f.Amount(x)>f.Qty[Array.IndexOf(f.In,x)]);
                var net=Planner.Balance(f,id,goal,bonus);
                string name=LDB.recipes.Select(f.Id).name;
                Label(r,name+(World.Known(f.Id)?"":" · 未解锁"),8,0,198,32,14,Ice);
                Label(r,"净产出    "+RatesText(net.Extra),202,0,375,32,13,Teal);
                Label(r,"启动    "+RatesText(net.Seed),8,32,192,30,12,Gold);
                Label(r,"外供    "+RatesText(net.Supply),202,32,375,30,12,Mute);
                bool ok=World.Known(f.Id)&&World.Item(GameIds.Splitter);
                ButtonAt(r,"生成蓝图 →",583,17,108,34,delegate{
                    if(!World.Known(f.Id)){Alert(name+" 尚未解锁");return;}
                    if(!World.Item(GameIds.Splitter)){Alert("自循环需要解锁四向分流器");return;}
                    if(desk.Return!=null)desk.Return(false);ClearSupplyContext();
                    lineUi.Product=id;lineUi.Fractionate=false;lineUi.LoopRecipe=f.Id;lineUi.Tab=PlanTab.Preview;Schedule();
                },ok?1:4,12);
                Tile(r,6,69,670,1,LineC);
            });
            Label(host,"支持一键生成优先回流防卡死闭环蓝图，也兼容增产喷涂与物流塔接入。",15,h-42,701,33,12,Teal);
        }
        void PowerOptions(RectTransform host,float y){
            bool satellite=World.Item(GameIds.SatelliteSubstation);
            const float height=30;
            float[] widths={155f,155f,155f,155f};
            float x=94;
            for(int i=0;i<4;i++){
                int k=i,id=i==0?0:i==1?GameIds.TeslaTower:GameIds.SatelliteSubstation;
                bool open=id==0||World.Item(id);
                bool lockedPair=!satellite&&i==2;
                float width=widths[i]+(lockedPair?widths[3]:0)-4;
                bool active=k==lineUi.CalcGrid&&open;
                var item=Round(host,x,y,width,height,active?C(0x195153):open?Strip:C(0x142335),6);
                string title=lockedPair?"卫星未解锁":PowerModes[k];
                bool icon=id!=0;
                if(icon)Icon(item,id,5,(height-19)/2,19);
                Center(item,title,icon?24:1,0,width-(icon?26:2),height-1,13,active?Teal:open?Ice:Ghost,active);
                if(active)Round(item,5,height-4,width-10,2,Teal,1);
                string tip=open?PowerDetails[k]:World.Name(id)+"尚未解锁";
                if(open&&id!=0&&World.Playing)tip+="   ·   背包 "+World.Have(id);
                HintOn(item,tip);
                if(open)ActionOn(item,delegate{
                    if(k==lineUi.CalcGrid)return;
                    if(id!=0&&!World.Item(id)){Alert(World.Name(id)+"尚未解锁");return;}
                    lineUi.CalcGrid=k;
                    Schedule();
                });
                if(lockedPair)break;
                x+=widths[i];
            }
        }
        static readonly string[] RoutingModes={"自动","直连","分流","集装"};
        void RoutingOptions(RectTransform host){
            string[] tips={"按产量、占地和用料比较接法","每条带依次经过各道工序","同种原料供多排设备时，使用四向分流器","两条同种中间品满带，先集装合流，再分给下游"};
            for(int i=0;i<RoutingModes.Length;i++){
                int k=i;
                var chip=ButtonAt(host,RoutingModes[i],94+155*i,138,151,30,delegate{
                    if(k>=2&&!World.Item(GameIds.Splitter)){Alert(World.Name(GameIds.Splitter)+" 尚未解锁");return;}
                    if(k==3&&!World.Item(GameIds.Piler)){Alert(World.Name(GameIds.Piler)+" 尚未解锁");return;}
                    lineUi.CalcRouting=k;Schedule();
                },lineUi.CalcRouting==k?1:0,13);
                HintOn(chip,tips[i]);
            }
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
            Label(host,info,94,171,610,24,12,Mute);
        }
        void LogisticsPanel(RectTransform host,int h,bool ready){
            if(lineUi.StationMode!=0&&lineUi.Detail==LogisticsDetail.Ports){
                StationTrades(host,h);
                return;
            }
            Label(host,"物流接入",16,13,76,30,13,Ice);
            Options(host,94,13,379,30,new[]{"纯带","行星物流站","星际物流站"},lineUi.StationMode,k=>{
                if(k!=0&&!World.Item(k==1?GameIds.PLS:GameIds.ILS)){Alert("该物流站尚未解锁");return;}
                lineUi.Detail=LogisticsDetail.None;lineUi.StationMode=k;Schedule();
            },13);
            if(World.Playing)ButtonAt(host,"接本星供货",483,13,105,30,MatchSupplies,5,12);
            if(lineUi.StationMode==0){
                Label(host,"成品出口",16,51,76,30,13,Mute);
                Options(host,94,51,379,30,new[]{"直出","分两路","集装","自动"},lineUi.CalcOutlet,k=>{
                    if(k==1&&!World.Item(GameIds.Splitter)||k==2&&!World.Item(GameIds.Piler)){Alert("出货设备尚未解锁");return;}
                    lineUi.CalcOutlet=k;Schedule();
                },13);
                Label(host,"只改变成品带，仓储和运输自行接入",488,51,230,30,12,Mute);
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
            bool canTune=ready&&!lineUi.Displayed.Pick.IsFractionator&&lineUi.Displayed.Pick.LoopRecipe==0;
            var tuneBtn=ButtonAt(host,"高级调整  ›",591,253,119,30,canTune?(Action)(()=>UseLive(true)):null,canTune?5:4,12);
            if(ready&&!canTune)HintOn(tuneBtn,"分馏/自循环产线的所有选项可直接在当前界面调节");
            Label(host,"布局排列",16,214,76,30,13,Mute);
            Options(host,94,214,616,30,new[]{"自动比较","普通排","共带 / 直连","短排续建","窄纬带"},lineUi.FormMode,k=>{lineUi.FormMode=k;Schedule();},13);
            Label(host,"走向",16,253,76,30,13,Mute);
            Options(host,94,253,304,30,new[]{"左进右出","右进左出"},lineUi.ReverseLine?1:0,k=>{lineUi.ReverseLine=k==1;Schedule();},13);
            ButtonAt(host,"参考本地蓝图  "+(lineUi.LikeHistory?"开":"关"),409,253,173,30,delegate{lineUi.LikeHistory=!lineUi.LikeHistory;Schedule();},lineUi.LikeHistory?1:0,13);
            SpanControl(host,16,LogisticsDetail.Width,lineUi.SiteW,v=>{lineUi.SiteW=v;Schedule();});
            SpanControl(host,397,LogisticsDetail.Height,lineUi.SiteH,v=>{lineUi.SiteH=v;Schedule();});
            if(lineUi.Detail==LogisticsDetail.None)
                Label(host,"点数值选择预设，或用加减号逐格调整。窄纬带会比较两个方向，尽量缩短南北高度。",17,336,700,30,12,Mute);
            Tile(host,16,377,704,1,LineC);
            var st=lineUi.PreviewModel==null?null:lineUi.PreviewModel.Stock;
            string sample=!lineUi.LikeHistory?"启用本地参考后，按同产品蓝图比较间距、带长、分流和直连。收藏权重更高。":
                historyPending?"读取本地蓝图  "+historyIndex+" / "+catalog.All.Count:
                st==null||st.RefCount==0?"本地未找到同产品样本，使用通用排布。":
                "参考 "+st.RefCount+" 张    平均排长 "+st.RefRun+" 台    间距 "+st.RefPitch+" 格    单机占地 "+Num(Math.Round(st.RefArea,1))+" 格";
            Label(host,sample,17,388,695,38,13,lineUi.LikeHistory?Blue:Mute);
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
            outputs.Add(lineUi.Product);
            var ids=lineUi.Displayed.Pick.Layouts.Strips[0].Feeds.Concat(outputs).Distinct().Where(i=>outputs.Contains(i)?lineUi.DockSide!=1:lineUi.DockSide!=2).ToList();
            Rows(host,"ports90",12,96,710,h-153,ids.Count,34,(r,i)=>{
                int id=ids[i],mode;lineUi.Trades.TryGetValue(id,out mode);
                Icon(r,id,6,4,23);Label(r,World.Name(id),36,1,163,30,13,Ice);
                Label(r,id==lineUi.Product?"成品供应":outputs.Contains(id)?"副产 "+PlantBalance.At(lineUi.Displayed.Pick.Surplus,id).ToString("0.##")+"/分":"原料需求",208,1,136,30,13,Teal);
                if(lineUi.StationMode==2)Options(r,341,1,339,29,new[]{"本地 + 星际","仅本地","仅星际"},mode,k=>{lineUi.Trades[id]=k;Schedule();},12);
                else Label(r,"本地物流",361,1,211,30,13,Mute);
            });
            Label(host,"已接入带路并预设供需。请另备运输机、运输船和对端货源，跨星系需考虑翘曲器。",20,h-49,687,39,12,Blue);
        }
        void ComparePanel(RectTransform host,int h,bool ready){
            Title(host,"可选方案",17,8,131,30,17);
            Tile(host,13,44,710,1,LineC);
            if(!ready){Center(host,"等待可用的排布结果",23,92,690,68,15,Blue);return;}
            var current=lineUi.Displayed.Pick;
            var options=lineUi.Displayed.Settings.Keys.OrderByDescending(q=>q==current).ThenByDescending(q=>q.Trial.Fulfilment)
                .ThenBy(q=>q.Area).ThenBy(q=>q.Parts).GroupBy(q=>q.Area+"/"+q.Parts+"/"+q.Linked+"/"+q.FeedSplitters+"/"+GradeList(q,Stock.Belts)+"/"+GradeList(q,Stock.Arms)+"/"+q.Missing+"/"+Math.Round(q.Trial.Rate[lineUi.Product],2)).Select(g=>g.First()).ToList();
            Label(host,"点击一行采用。保留目标和手动档位，同类方案合并显示。",157,8,450,30,12,Mute);
            string[] cols={"接法","预计 / 分","宽 × 高","件数 / 缺件","带 / 分拣","设备功率"};
            int[] xpos={20,153,256,366,488,593};
            for(int c=0;c<cols.Length;c++)Label(host,cols[c],xpos[c],48,105,28,12,Blue);
            Rows(host,"alternatives",12,78,710,h-117,options.Count,33,(r,i)=>{
                var q=options[i];var bp=q.Layouts.Pages[0];
                var a=Round(r,0,0,r.sizeDelta.x,30,q==current?Selected:RowTone(i),4);
                string name=q.Linked>0?"机间直连":q.Paired>0?"双排共带":q.FeedPilers>0?"集装干线":q.FeedSplitters>0?"分流干线":"顺序直送";
                Label(a,(q==current?"✓ ":"")+name,8,0,122,30,13,q==current?Teal:Ice);
                Label(a,Num(Math.Round(q.Trial.Rate[lineUi.Product],2)),141,0,85,30,13,q.Trial.Fulfilment>=.999999?Teal:Gold);
                Label(a,bp.dragBoxSize_x+" × "+bp.dragBoxSize_y,244,0,96,30,13,Ice);
                Label(a,q.Parts+" / "+q.Missing,354,0,106,30,13,Ice);
                Label(a,GradeList(q,Stock.Belts)+" / "+GradeList(q,Stock.Arms),476,0,82,30,13,Blue);
                Label(a,Num(Math.Round(q.Power,1))+" MW",581,0,106,30,13,Mute);
                ActionOn(a,delegate{
                    InvalidateComparison();lineUi.FocusItem=0;
                    lineUi.Displayed.Pick=q;lineUi.Displayed.Equipment=lineUi.Displayed.Settings[q];
                    lineUi.Displayed.Options=options.Where(x=>lineUi.Displayed.Settings[x].BeltTier==lineUi.Displayed.Equipment.BeltTier&&lineUi.Displayed.Settings[x].ArmTier==lineUi.Displayed.Equipment.ArmTier).Take(6).ToList();
                    lineUi.Tab=PlanTab.Preview;Dirty();
                });
            });
            string rationale=current.Trial.Fulfilment<.99999?ShortStep(current):"达标后"+new[]{"综合占地、用料与缺件","优先小占地","优先少分流、少限制","优先少用建筑"}[lineUi.CalcPriority];
            Label(host,rationale+"    ·    预计值假定满电、连续进料和畅通出料",18,h-36,698,30,12,Mute);
        }
        string GradeList(ChainSheets q,int[] pool){
            var k=pool.Where(id=>q.BillCount(id)>0).Select(v=>StepNames[Array.IndexOf(pool,v)+1]).ToList();
            return k.Count==1?k[0]:"混";
        }
        void SpanControl(RectTransform host,int left,LogisticsDetail axis,int n,Action<int> set){
            const int y=295;
            bool expanded=lineUi.Detail==axis;
            string name=axis==LogisticsDetail.Width?"宽度":"高度";
            Label(host,name+"上限",left,y,74,30,13,Mute);
            ButtonAt(host,"−",left+78,y,45,30,()=>set(n<=1?0:n-1),0,14);
            var value=ButtonAt(host,(n==0?"不限":n+" 格")+(expanded?"   ∧":"   ∨"),left+128,y,135,30,delegate{
                lineUi.Detail=expanded?LogisticsDetail.None:axis;
                Dirty();
            },expanded?1:0,13);
            HintOn(value,"按转向后的整图"+name+"限制，点击选择预设");
            ButtonAt(host,"+",left+268,y,45,30,()=>set(n==0?16:Math.Min(400,n+1)),0,14);
            if(!expanded)return;
            int[] vals={0,32,48,64,80,100,128,160};
            Label(host,name+"预设",16,336,74,30,13,Blue);
            Options(host,94,336,616,30,vals.Select(v=>v==0?"不限":v.ToString()).ToArray(),Array.IndexOf(vals,n),k=>{
                lineUi.Detail=LogisticsDetail.None;
                set(vals[k]);
            },12);
        }
    }
}
