using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // Inlet preferences are UI state. Workers only see frozen copies.
        void ResetInlets(){
            lineUi.Ports.Clear();lineUi.InletRates.Clear();
            lineUi.UndoPorts=null;lineUi.SenderDispatch=false;lineUi.DeliveryMetres=30;
        }
        Action SnapshotInlets(){
            var ports=new Dictionary<int,int>(lineUi.Ports);
            var rates=new Dictionary<int,double>(lineUi.InletRates);
            int dock=lineUi.StationMode,side=lineUi.DockSide,metres=lineUi.DeliveryMetres;
            bool belts=lineUi.BeltOnly,sender=lineUi.SenderDispatch;
            return delegate{
                lineUi.Ports=new Dictionary<int,int>(ports);lineUi.InletRates=new Dictionary<int,double>(rates);
                lineUi.StationMode=dock;lineUi.DockSide=side;lineUi.BeltOnly=belts;
                lineUi.DeliveryMetres=metres;lineUi.SenderDispatch=sender;
            };
        }
        void EditPorts(Action edit){
            lineUi.UndoPorts=SnapshotInlets();
            edit();
            lineUi.Detail=LogisticsDetail.None;
            Schedule();
        }
        static string PortShort(InletKind kind){
            return kind==InletKind.Box?"箱":kind==InletKind.Station?"塔":kind==InletKind.Belt?"带":"自";
        }
        InletKind RequestedPort(int id){
            int kind;
            return lineUi.Ports.TryGetValue(id,out kind)?(InletKind)kind:InletKind.Auto;
        }
        string PortSummary(){
            var q=lineUi.Ports;
            if(!q.ContainsValue(2))return "逐项指定 "+q.Count+" 种，点入口材料旁的小按钮切换";
            string count=HasLayout && !lineUi.SenderDispatch?" × "+lineUi.Displayed.Pick.Couriers:"";
            return "同星配送约 "+lineUi.DeliveryMetres+" 米 · "+(lineUi.SenderDispatch?"供货端派机":"需求端配机"+count);
        }
        bool CanUseBoxes(){
            return (!World.Playing||GameMain.history.dispenserUnlocked)&&World.Item(GameIds.SmallStorage)&&
                World.Item(GameIds.Dispenser)&&World.Item(GameIds.LogisticsBot);
        }
        void CyclePort(int id){
            InletKind next=(InletKind)(((int)RequestedPort(id)+1)%4);
            if(next==InletKind.Box&&!CanUseBoxes()){
                Alert("配送箱尚未解锁，跳过此项");next=InletKind.Station;
            }
            if(next==InletKind.Station&&!World.Item(GameIds.PLS)&&!World.Item(GameIds.ILS)){
                Alert("物流塔尚未解锁，恢复自动");next=InletKind.Auto;
            }
            EditPorts(delegate{
                if(lineUi.BeltOnly){
                    foreach(var item in lineUi.InletRates.Keys)lineUi.Ports[item]=(int)InletKind.Belt;
                    lineUi.BeltOnly=false;
                }
                if(next==InletKind.Auto)lineUi.Ports.Remove(id);
                else lineUi.Ports[id]=(int)next;
            });
        }
        void AssignInlets(bool suggest){
            var rates=HasLayout?lineUi.Displayed.Pick.NetInlets:lineUi.InletRates;
            if(rates.Count==0){Alert("请先展开合成路线，查看入口材料");return;}
            bool tower=World.Item(GameIds.PLS)||World.Item(GameIds.ILS);
            bool box=CanUseBoxes();
            var choices=new Dictionary<int,int>();
            var s=Snapshot(1,0);
            s.Inlets=new InletPolicy(choices,lineUi.DeliveryMetres);
            s.CourierMaxAngle=World.Playing?GameMain.history.dispenserDeliveryMaxAngle:0;
            // Only assign a few low-volume depots automatically. Fill one
            // station with the largest remaining imports and keep small
            // belt feeds local. Manual selections have no such cap.
            int depots=0;
            foreach(var p in rates.OrderBy(x=>x.Value).ThenBy(x=>x.Key)){
                bool small=box&&p.Value<=30&&depots<4;
                if(suggest&&small){
                    try{BoxSupply.Size(s,p.Key,Math.Ceiling(p.Value));}
                    catch(InvalidOperationException){small=false;}
                }
                if(!suggest||small){choices[p.Key]=2;depots++;}
                else choices[p.Key]=1;
            }
            if(suggest&&tower&&rates.Count>=8){
                int slots=World.Item(GameIds.PLS)?4:5;
                foreach(var p in rates.Where(x=>choices[x.Key]==1).OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).Take(slots))
                    choices[p.Key]=3;
            }
            EditPorts(delegate{
                lineUi.StationMode=lineUi.DockSide=0;lineUi.BeltOnly=false;lineUi.Ports=choices;
            });
        }
        void TransportSelector(Transform host,int x,int y,int width,int height,bool detail){
            int mode=lineUi.StationMode;
            bool mixed=lineUi.Ports.Count>0;
            string label=mode==0?(lineUi.BeltOnly?"传送带":"自动"):mode==1?"行星塔":"星际塔";
            if(mode>0&&lineUi.DockSide==2)label=detail?"带进料 · 塔收成品":"带进塔出";
            if(AtWorkspace)label=detail?"逐项指定与配送":"混接";
            if(mixed)label=(detail?"逐项指定 ":"混接 ")+lineUi.Ports.Count;
            var selector=Selector(host,x,y,width,height,label,delegate{
                var menu=new List<MenuEntry>();
                if(desk.Return==null){
                    menu.Add(new MenuEntry("清除逐项指定",()=>EditPorts(delegate{
                        lineUi.Ports.Clear();ApplySharedSettings();
                    }),!mixed));
                }else{
                Action<int,bool> set=(station,belt)=>EditPorts(delegate{
                    lineUi.Ports.Clear();
                    lineUi.StationMode=station;lineUi.BeltOnly=belt;lineUi.DockSide=0;
                });
                menu.Add(new MenuEntry("自动 · 清除逐项指定",()=>set(0,false),!mixed&&mode==0&&!lineUi.BeltOnly));
                menu.Add(new MenuEntry("全部传送带",()=>set(0,true),!mixed&&mode==0&&lineUi.BeltOnly,Stock.Belts[0]));
                bool boxes=CanUseBoxes();
                menu.Add(new MenuEntry("全部配送箱",boxes?(Action)(()=>AssignInlets(false)):null,
                    mixed&&lineUi.Ports.Values.All(v=>v==2)&&lineUi.Ports.Count==lineUi.InletRates.Count,GameIds.Dispenser,boxes?"":"未解锁"));
                for(int i=1;i<=2;i++){
                    int station=i,id=i==1?GameIds.PLS:GameIds.ILS;
                    bool known=World.Item(id);
                    menu.Add(new MenuEntry("全部"+World.Name(id),known?(Action)(()=>set(station,false)):null,
                        !mixed&&mode==i,id,known?"":"未解锁"));
                }
                }
                menu.Add(new MenuEntry("智能混接 · 少量用箱，多种大宗用塔",()=>AssignInlets(true)));
                menu.Add(new MenuEntry("配送派机端 · "+(lineUi.SenderDispatch?"图外供货端":"图内需求端"),
                    ()=>EditPorts(()=>lineUi.SenderDispatch=!lineUi.SenderDispatch)));
                foreach(int d in new[]{15,30,60,120,300,600}){
                    int metres=d;
                    menu.Add(new MenuEntry("预估同星单程 "+d+" 米",()=>EditPorts(()=>lineUi.DeliveryMetres=metres),lineUi.DeliveryMetres==metres));
                }
                menu.Add(new MenuEntry("撤销上一次入口调整",lineUi.UndoPorts==null?null:(Action)delegate{
                    lineUi.UndoPorts();lineUi.UndoPorts=null;Schedule();
                }));
                return menu;
            },0,330);
            HintOn(selector,"点材料旁的 自 / 带 / 箱 / 塔 切换。配送箱需同星供货端，实际距离和可用运输机影响到货。");
        }

        bool CanSelectSource(int id){
            return planner.Sources(id).Skip(1).Any();
        }
        static string GatherName(int id){
            if(id==GameIds.SulfuricAcid)return "硫酸海直抽";
            if(id==GameIds.OrganicCrystal)return "有机晶体矿直采";
            if(id==GameIds.Deuterium||id==GameIds.Hydrogen)return "巨星直采";
            return "采矿直采";
        }
        List<MenuEntry> SourceMenu(CraftRow row){
            int id=row.Item,pin=planner.SourceChoice(id);
            var list=new List<MenuEntry>{new MenuEntry("恢复自动来源",()=>ChooseIngredient(id,0),pin==0)};
            foreach(var source in planner.Sources(id)){
                int recipe=source.Id;
                if(source.IsMining){
                    list.Add(new MenuEntry(GatherName(id),()=>ChooseIngredient(id,recipe),pin==recipe,id,
                        row.Source.IsMining?"使用中":"1级"));
                    continue;
                }
                if(recipe==115&&id==GameIds.Deuterium){
                    string block=!World.Item(GameIds.Fractionator)||!World.Known(115)?"未解锁":
                        desk.Return!=null?"补产中":row.TotalRate<=0?"无需求":"";
                    list.Add(new MenuEntry("氢分馏 · 打开独立专线，接回后按外供计算",
                        block==""?(Action)(()=>StartFeeder(id,row.TotalRate,new LocalFeed(),true)):null,
                        pin==115,GameIds.Fractionator,block));
                    continue;
                }
                var f=source.Recipe;
                string reason=IngredientRestriction(id,f,false);
                string inputs=string.Join(" + ",f.In.Select((item,k)=>World.Name(item)+"×"+f.Qty[k]).ToArray());
                string title=id==GameIds.SiliconOre?"石矿冶炼":World.RecipeName(recipe);
                list.Add(new MenuEntry(title+"  ·  "+inputs,reason==""?(Action)(()=>ChooseIngredient(id,recipe)):null,
                    recipe==pin,f.In.FirstOrDefault(),reason!=""?reason:recipe==row.Source.Id?"使用中":"#"+recipe));
            }
            return list;
        }
        void SourceButton(RectTransform parent,int x,int y,CraftRow row,bool quick){
            int id=row.Item;
            var b=Border(parent,x,y,25,21,C(0x10253a),CyanLine,3);
            Center(b,"⇄",0,-1,23,20,15,Teal);
            ActionOn(b,delegate{
                if(quick){
                    var choices=planner.Sources(id).Where(c=>!c.IsMining).ToArray();
                    if(choices.Length==1&&IngredientRestriction(id,choices[0].Recipe,false)==""){
                        ChooseIngredient(id,choices[0].Id);return;
                    }
                }
                OpenFlyout(b,SourceMenu(row),440);
            });
            HintOn(b,(row.Source.IsMining?GatherName(id):World.RecipeName(row.Source.Id))+" · 切换配方或直采来源");
        }

        sealed class MaterialLine {
            internal CraftRow Row;
            internal RecipeEdge Edge;
            internal int Level;
            internal int[] Group;
        }
        List<MaterialLine> MaterialLines(CraftPlan craft,Plan plan){
            var list=new List<MaterialLine>();
            if(lineUi.RecipeTreeMode){
                CraftRow root;
                if(craft.Items.TryGetValue(lineUi.Product,out root))list.Add(new MaterialLine{Row=root});
                foreach(var edge in craft.Tree(lineUi.Folded))
                    list.Add(new MaterialLine{Row=craft.Items[edge.Item],Edge=edge});
                // Spray and independent inlets do not have a recipe edge.
                foreach(var r in craft.Inputs.Where(r=>r.Item==plan.Coating||r.Consumers.Count==0))
                    if(!list.Any(l=>l.Row.Item==r.Item))list.Add(new MaterialLine{Row=r});
            }else{
                foreach(var group in craft.Materials.GroupBy(r=>r.Level).OrderBy(g=>lineUi.HighFirst?-g.Key:g.Key)){
                    list.Add(new MaterialLine{Level=group.Key,Group=group.Where(r=>Changeable(r,plan)).Select(r=>r.Item).ToArray()});
                    foreach(var r in group.OrderBy(r=>r.Item))list.Add(new MaterialLine{Row=r});
                }
            }
            return list;
        }
        bool FixedChain(Plan plan){
            return plan.Seed.Count>0||manualLoop!=0||lineUi.Fractionate||lineUi.LoopRecipe!=0;
        }
        bool Changeable(CraftRow row,Plan plan){
            return row.Editable&&!FixedChain(plan)&&row.Item!=plan.Coating&&row.Source.Id!=115;
        }
        void SetGroup(IEnumerable<int> ids,bool external){
            RememberFeeds();
            foreach(int id in ids){
                planner.SetImport(id,external,desk.Inside);
                lineUi.Folded.Remove(id);
            }
            Top("entries");Schedule();
        }
        void ApplyLevelPreset(CraftPlan craft,int cutoff){
            RememberFeeds();
            planner.External.RemoveWhere(id=>planner.SourceChoice(id)!=115);
            desk.Inside.Clear();
            foreach(int id in craft.ReachableRecipes())
                planner.SetImport(id,craft.CraftLevel(id)<=cutoff,desk.Inside);
            lineUi.Folded.Clear();Top("entries");Top("route");Schedule();
        }

        const int CraftPitch=44;
        void FocusMaterial(CraftPlan craft,List<MaterialLine> lines,int id){
            if(id!=lineUi.FocusItem){
                int pos=lines.FindIndex(l=>l.Row!=null&&l.Row.Item==id);
                if(pos<0)pos=lines.FindIndex(l=>l.Row!=null&&craft.Highlight(l.Row.Item,id));
                if(pos>=0)offsets["route"]=Math.Max(0,pos-1)*CraftPitch;
            }
            FocusRoute(id);
        }
        // Lay out the chip lines before virtualizing them. Reserve the rail
        // up front so overflow cannot push the last action under the scrollbar.
        int InletSummary(RectTransform tree,int width,CraftPlan craft,Plan plan,List<MaterialLine> lines){
            var inputs=craft.Inputs.OrderBy(r=>r.Item).ToList();
            lineUi.InletRates=inputs.ToDictionary(row=>row.Item,row=>row.InletRate);
            bool narrow=width<440;
            Label(tree,"最终入口 · "+inputs.Count,11,42,width-160,26,13,Ice,TextAnchor.MiddleLeft,true);
            TransportSelector(tree,width-148,42,88,26,false);
            ButtonAt(tree,lineUi.WideRoute?"缩小":"放大",width-56,42,46,26,delegate{
                lineUi.WideRoute=!lineUi.WideRoute;Top("entries");Dirty();
            },0,12);
            int limit=width-28;
            var bands=new List<List<Action<RectTransform>>>();
            foreach(bool direct in new[]{false,true}){
                var items=inputs.Where(r=>(r.Level==1)==direct).ToList();
                string title=direct?"1级 · 原矿与流体直采":"外部输入";
                Color tone=direct?Blue:Gold;
                var headerBand=new List<Action<RectTransform>>();
                headerBand.Add(host=>{
                    Label(host,title+"  ·  "+items.Count,2,2,limit-4,20,12,items.Count>0?tone:Ghost,TextAnchor.MiddleLeft,items.Count>0);
                });
                bands.Add(headerBand);
                if(items.Count==0)continue;
                var band=new List<Action<RectTransform>>();
                bands.Add(band);
                int used=0;
                foreach(var item in items){
                    var row=item;
                    int id=row.Item;
                    bool quick=direct&&!FixedChain(plan)&&CanSelectSource(id);
                    bool cancel=!direct&&Changeable(row,plan);
                    string name=World.Name(id);
                    string rate=(direct||narrow?"":"L"+row.Level+" · ")+CompactRate(row.InletRate)+"/m";
                    int action=25+(quick?27:cancel?22:0);
                    int w=Math.Min(limit,31+Math.Min(narrow?74:118,name.Length*13)+rate.Length*7+action);
                    if(used>0&&used+w>limit){
                        band=new List<Action<RectTransform>>();bands.Add(band);used=0;
                    }
                    int x=used;used+=w+4;
                    band.Add(host=>{
                        bool focused=lineUi.FocusItem==id;
                        Color bg=focused?Selected:direct?C(0x13263b):AmberBg;
                        Color edge=focused?Teal:direct?LineC:AmberLine;
                        var chip=Border(host,x,1,w,23,bg,edge,4);
                        Icon(chip,id,4,2,17);
                        int right=rate.Length*7+4;
                        Label(chip,name,23,0,Math.Max(18,w-action-right-25),21,12,Ice);
                        Right(chip,rate,w-action-right-4,0,right,21,12,tone);
                        ActionOn(chip,()=>FocusMaterial(craft,lines,id));
                        HintOn(chip,World.Name(id)+" · L"+row.Level+" · "+Num(row.InletRate)+" / 分 · 点击定位消耗方");
                        var via=RequestedPort(id);
                        var transport=ButtonAt(chip,PortShort(via),w-action,1,22,19,()=>CyclePort(id),via==InletKind.Auto?0:3,12);
                        BoxSupply flight;
                        string tip=via==InletKind.Box && HasLayout && lineUi.Displayed.Pick.BoxSupplies.TryGetValue(id,out flight)
                            ?" · "+(lineUi.SenderDispatch?"图外派机":"需求端每箱 "+flight.Count+" 架")+"，单程约 "+lineUi.DeliveryMetres+" 米":"";
                        HintOn(transport,World.Name(id)+" · "+InletPolicy.Name(via)+tip+"，点击循环切换自动、传送带、配送箱和物流塔");
                        if(quick)SourceButton(chip,w-27,0,row,true);
                        else if(cancel)HintOn(ButtonAt(chip,"×",w-23,1,20,19,()=>ToggleFeed(id,true),6,14),"改回自制");
                    });
                }
            }
            int rowPitch=25;
            int maxRows=5;
            int height=Math.Min(maxRows,bands.Count)*rowPitch;
            Rows(tree,"entries",9,72,width-18,height,bands.Count,rowPitch,(host,i)=>{
                foreach(var draw in bands[i])draw(host);
            },false);
            Tile(tree,10,75+height,width-20,1,LineC);
            return 79+height;
        }

        void CraftSettings(RectTransform tree,int y,int width,CraftPlan craft,Plan plan){
            int span=width-18;
            int view=(span-98)/2;
            TabStrip(tree,9,y,2*view,27,new[]{"按等级","配方树"},lineUi.RecipeTreeMode?1:0,k=>{
                lineUi.RecipeTreeMode=k==1;Top("route");Dirty();
            });
            int x=12+2*view;
            if(lineUi.RecipeTreeMode)
                ButtonAt(tree,"展开",x,y,45,27,delegate{lineUi.Folded.Clear();Top("route");Dirty();},0,12);
            else HintOn(ButtonAt(tree,lineUi.HighFirst?"高→低":"低→高",x,y,45,27,delegate{
                lineUi.HighFirst=!lineUi.HighFirst;Top("route");Dirty();
            },0,12),"切换等级顺序");
            ButtonAt(tree,lineUi.RouteScale==2?"/秒":"/分",x+48,y,47,27,delegate{
                lineUi.RouteScale=lineUi.RouteScale==2?1:2;Dirty();
            },0,12);
            if(FixedChain(plan)){
                Label(tree,"专线按净消耗计入，内部回流无需外供",12,y+29,span-6,25,12,Mute);
                return;
            }
            int third=(span-6)/3;
            ButtonAt(tree,"全部自制",9,y+30,third,24,()=>ApplyLevelPreset(craft,0),5,12);
            ButtonAt(tree,"2级全外供",12+third,y+30,third,24,()=>ApplyLevelPreset(craft,2),5,12);
            ButtonAt(tree,"≤3级全外供",15+third*2,y+30,span-2*third-6,24,()=>ApplyLevelPreset(craft,3),5,12);
        }
        void DrawMaterial(RectTransform host,MaterialLine item,CraftPlan craft,Plan plan){
            int w=(int)host.rect.width;
            if(item.Row==null){
                var lvTag=Border(host,2,10,44,22,Selected,CyanLine,3);
                Center(lvTag,item.Level+"级",0,0,42,20,12,Teal,true);
                int lineEnd=item.Group.Length!=0?w-154:w-4;
                if(lineEnd>54)Tile(host,52,21,lineEnd-52,1,LineC);
                if(item.Group.Length!=0){
                    ButtonAt(host,"本级自制",w-148,9,72,24,()=>SetGroup(item.Group,false),5,12);
                    ButtonAt(host,"本级外供",w-73,9,72,24,()=>SetGroup(item.Group,true),5,12);
                }
                return;
            }
            var edge=item.Edge;
            var row=item.Row;
            int id=row.Item;
            bool highlight=craft.Highlight(id,lineUi.FocusItem);
            bool recycle=edge!=null&&edge.Return;
            bool editable=!recycle&&Changeable(row,plan);
            bool choices=!row.Final&&!row.Byproduct&&!recycle&&!FixedChain(plan)&&id!=plan.Coating&&CanSelectSource(id);
            bool outside=row.IsInput&&!row.Made&&row.Level>1;
            string state=recycle?"回流":row.Final?"目标":row.Byproduct?"副产回用":
                row.Level==1?"直采":id==plan.Coating?"喷涂耗材":row.Source.Id==115?"分馏外供":outside?"外供":"自制";
            Color rowBg=highlight?Selected:outside?C(0x231d14):C(0x112438);
            Color rowEdge=highlight?Teal:outside?AmberLine:C(0x1c3752,.8f);
            var cell=Border(host,0,1,w,CraftPitch-3,rowBg,rowEdge,4);
            ActionOn(cell,()=>FocusRoute(id));
            RouteCard(cell,plan,row,edge,state,choices);
            int x=5;
            if(edge!=null){
                x+=Math.Min(w>400?156:24,edge.Depth*(w>400?15:6));
                if(edge.Expandable)ButtonAt(cell,lineUi.Folded.Contains(id)?"+":"−",x,4,19,19,delegate{
                    if(!lineUi.Folded.Add(id))lineUi.Folded.Remove(id);Dirty();
                },3,13);
                else{
                    Tile(cell,x+9,0,1,edge.Last?13:CraftPitch-5,LineC);
                    Tile(cell,x+9,13,9,1,LineC);
                }
                x+=21;
            }
            int iconX=x;
            Icon(cell,id,iconX,3,19);x+=22;
            int right=editable?84:64;
            string name=World.Name(id);
            int textWidth=Math.Min(name.Length*15+5,w-right-x-(choices?28:3));
            Label(cell,name,x,1,textWidth,22,14,highlight?Teal:outside?Gold:Ice);
            if(choices)SourceButton(cell,x+textWidth,2,row,false);
            if(editable){
                ButtonAt(cell,"自制",w-82,6,37,27,()=>{if(outside)ToggleFeed(id,true);},outside?4:0,12);
                ButtonAt(cell,"外供",w-43,6,37,27,()=>{if(!outside)ToggleFeed(id,false);},outside?6:4,12);
            }else Right(cell,state,w-right,0,right-7,38,12,row.Final?Teal:outside?Gold:Blue);
            double rate=edge==null?row.TotalRate:edge.PerMinute;
            double unit=lineUi.RouteScale==2?60:1;
            bool wide=w>540&&!recycle;
            bool showTotal=edge!=null&&!recycle&&Math.Abs(rate-row.TotalRate)>1e-6&&!(wide&&row.IsInput&&!row.Made);
            string caption="L"+row.Level+"  "+CompactRate(rate/unit)+(unit==1?"/分":"/秒");
            if(row.Made&&!recycle&&!showTotal)caption+="  ·  "+row.MachineCount+" 台";
            int noteWidth=showTotal&&!wide?Math.Min(122,(w-right)/2):0;
            Label(cell,caption,x,21,Math.Max(40,w-right-x-4-noteWidth),17,12,highlight?Ice:outside?Gold:Mute);
            if(showTotal&&!wide)Right(cell,"(共 "+CompactRate(row.TotalRate/unit)+")",w-right-noteWidth-2,21,noteWidth,17,12,Ghost);
            if(wide){
                string detail=row.Source.IsMining?GatherName(id):World.RecipeName(row.Source.Id);
                if(row.Consumers.Count>0){
                    var uses=row.Consumers.OrderBy(n=>n).Select(World.Name).ToArray();
                    detail+="   →   "+string.Join("、",uses.Take(3).ToArray())+(uses.Length>3?" 等 "+uses.Length+" 项":"");
                }
                Label(cell,detail,w/3,0,w*5/12-44,38,13,Mute);
                if(row.Made){
                    var line=plan.Steps[id];
                    Right(cell,World.Name(line.Machine.Id)+" × "+row.MachineCount,w*3/4-36,showTotal?2:0,w/4-55,showTotal?20:38,13,Ice);
                    if(showTotal)Right(cell,"全线共 "+CompactRate(row.TotalRate/unit)+(unit==1?"/分":"/秒"),w*3/4-36,20,w/4-55,18,12,Ghost);
                }else if(row.IsInput)Right(cell,"净入口  "+CompactRate(row.InletRate/unit)+(unit==1?"/分":"/秒"),w*3/4-36,0,w/4-55,38,13,outside?Gold:Blue);
            }
        }

        void RecipeTree(Plan plan){
            if(lineUi.HideRoute)return;
            int x=lineUi.WideRoute&&lineUi.RouteTab==0?354:1108;
            int width=WorkWidth-x-20;
            var tree=Border(body,x,66,width,597,Panel,LineC,6);
            TabStrip(tree,6,4,width-14,33,new[]{"合成路线","本星产能"},lineUi.RouteTab,SupplyTab);
            if(lineUi.RouteTab==1){LocalSupplies(tree);return;}
            if(plan.FromLayout&&!FixedChain(plan))
                foreach(var line in plan.Steps.Values)lineUi.LastSources[line.Product]=line.Formula;
            var craft=new CraftPlan(planner,plan,lineUi.Product,lineUi.LastSources);
            var lines=MaterialLines(craft,plan);
            int y=InletSummary(tree,width-2,craft,plan,lines);
            CraftSettings(tree,y,width-2,craft,plan);
            y+=58;
            int bottom=552;
            if(plan.FromLayout&&HasLayout&&!FixedChain(plan))
                bottom=IndependentNotice(tree,width,bottom,lineUi.PreviewModel.Chain,desk.Local,
                    desk.Inside.Concat(planner.Choices.Keys),planner.External,
                    id=>plan.Steps.ContainsKey(id)&&craft.Items.ContainsKey(id)&&Changeable(craft.Items[id],plan)&&
                        !planner.ByProduct.ContainsKey(id)&&!planner.ByType.ContainsKey(plan.Steps[id].Formula.Type),
                    id=>ToggleFeed(id,false));
            Rows(tree,"route",9,y,width-20,bottom-y,lines.Count,CraftPitch,(host,i)=>DrawMaterial(host,lines[i],craft,plan));
            Tile(tree,10,555,width-22,1,LineC);
            if(lineUi.FocusItem!=0)
                ButtonAt(tree,"取消定位",10,561,82,27,()=>FocusRoute(0),1,12);
            else Label(tree,(plan.FromLayout?"图内 ":"预计 ")+Num(plan.Machines)+" 台",11,560,width-181,29,12,Mute);
            if(desk.Before!=null)ButtonAt(tree,"撤销",width-162,561,60,27,UndoFeeds,1,12);
            ButtonAt(tree,"恢复自动",width-98,561,86,27,ResetFeedChoices,0,12);
        }
    }
}
