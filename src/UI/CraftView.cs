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
            return kind==InletKind.Box?"箱":kind==InletKind.Station?"塔":kind==InletKind.Planet?"行星":kind==InletKind.Star?"星际":kind==InletKind.Belt?"带":"自动";
        }
        InletKind RequestedPort(int id){
            int kind;
            return lineUi.Ports.TryGetValue(id,out kind)?(InletKind)kind:InletKind.Auto;
        }
        string PortSummary(){
            var q=lineUi.Ports;
            if(!q.ContainsValue(2))return "点右边材料旁的按钮可以逐项更换";
            string count=HasLayout && !lineUi.SenderDispatch?" "+lineUi.Displayed.Pick.Couriers+" 架":"";
            return "同星配送约 "+lineUi.DeliveryMetres+" 米，"+(lineUi.SenderDispatch?"运输机放在供货端":"需求端放运输机"+count);
        }
        bool CanUseBoxes(){
            return (!World.Playing||GameMain.history.dispenserUnlocked)&&World.Item(GameIds.SmallStorage)&&
                World.Item(GameIds.Dispenser)&&World.Item(GameIds.LogisticsBot);
        }
        void CyclePort(int id){
            InletKind next=(InletKind)(((int)RequestedPort(id)+1)%(InletPolicy.MostKinds+1));
            if(next==InletKind.Box&&!CanUseBoxes()){
                Alert("配送箱尚未解锁，跳过此项");next=InletKind.Station;
            }
            if(next==InletKind.Station&&!World.Item(GameIds.PLS)&&!World.Item(GameIds.ILS)){
                Alert("物流塔尚未解锁，恢复自动");next=InletKind.Auto;
            }
            // Locked towers are passed over: "塔" already takes the other one.
            if(next==InletKind.Planet&&!World.Item(GameIds.PLS))next=InletKind.Star;
            if(next==InletKind.Star&&!World.Item(GameIds.ILS))next=InletKind.Auto;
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
        // Names what the displayed plan really uses, in the shop page's words.
        string LineInlet(){
            if(!HasLayout||!lineUi.Displayed.Complete)return "进料方式";
            var q=lineUi.Displayed.Pick;
            return q.Docks>0&&q.TowerIn?(lineUi.Displayed.Equipment.Dock==1?"行星塔":"星际塔")+" × "+q.Docks:q.Bots?"配送箱":"带头";
        }
        void TransportSelector(Transform host,int x,int y,int width,int height,bool detail){
            int mode=lineUi.StationMode;
            bool mixed=lineUi.Ports.Count>0;
            string label=mode==0?(lineUi.BeltOnly?"传送带":"自动"):mode==1?"行星塔":"星际塔";
            if(mode>0&&lineUi.DockSide==2)label=detail?"带进料，成品进塔":"带进塔出";
            if(AtWorkspace)label=detail?"跟随供料预设":LineInlet();
            if(mixed)label=(detail?"逐项指定 ":"混接 ")+lineUi.Ports.Count+(detail?" 种":"");
            var selector=Selector(host,x,y,width,height,label,delegate{
                var menu=new List<MenuEntry>();
                if(AtWorkspace)menu.Add(new MenuEntry("整体方式在左侧供料预设，这里可逐项指定",null));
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
                menu.Add(new MenuEntry("自动混接 · 量少用配送箱，量大种类多用塔",()=>AssignInlets(true)));
                menu.Add(new MenuEntry("运输机放在 · "+(lineUi.SenderDispatch?"图外供货端":"图内需求端"),
                    ()=>EditPorts(()=>lineUi.SenderDispatch=!lineUi.SenderDispatch)));
                foreach(int d in new[]{15,30,60,120,300,600}){
                    int metres=d;
                    menu.Add(new MenuEntry("供货点距离约 "+d+" 米",()=>EditPorts(()=>lineUi.DeliveryMetres=metres),lineUi.DeliveryMetres==metres));
                }
                menu.Add(new MenuEntry("撤销上一次入口调整",lineUi.UndoPorts==null?null:(Action)delegate{
                    lineUi.UndoPorts();lineUi.UndoPorts=null;Schedule();
                }));
                return menu;
            },0,330);
            HintOn(selector,"也可以点材料旁的按钮，单独选传送带、配送箱、行星塔或星际塔。配送箱只能送同星的货。");
        }

        bool CanSelectSource(int id){
            return planner.Sources(id).Skip(1).Any();
        }
        const string PlainMining="采矿直采";
        static string GatherName(int id){
            if(id==GameIds.SulfuricAcid)return "硫酸海直抽";
            if(id==GameIds.OrganicCrystal)return "有机晶体矿直采";
            if(id==GameIds.Deuterium||id==GameIds.Hydrogen)return "巨星直采";
            return PlainMining;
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
        void OpenLineSource(RectTransform button,CraftRow row,bool quick){
            if(quick){
                var choices=planner.Sources(row.Item).Where(c=>!c.IsMining).ToArray();
                if(choices.Length==1&&IngredientRestriction(row.Item,choices[0].Recipe,false)==""){
                    ChooseIngredient(row.Item,choices[0].Id);return;
                }
            }
            OpenFlyout(button,SourceMenu(row),440);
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

        void FocusMaterial(CraftPlan craft,List<MaterialLine> lines,int id){
            if(id!=lineUi.FocusItem){
                int pos=lines.FindIndex(l=>l.Row!=null&&l.Row.Item==id);
                if(pos<0)pos=lines.FindIndex(l=>l.Row!=null&&craft.Highlight(l.Row.Item,id));
                if(pos>=0)offsets["route"]=Math.Max(0,pos-1)*CraftPitch;
            }
            FocusRoute(id);
        }
        int InletSummary(RectTransform tree,int width,CraftPlan craft,Plan plan,List<MaterialLine> lines){
            var inputs=craft.Inputs.OrderBy(r=>r.Item).ToList();
            lineUi.InletRates=inputs.ToDictionary(row=>row.Item,row=>row.InletRate);
            InletHeader(tree,width,inputs.Count,false);
            var chips=new List<RouteChip>();
            foreach(var item in inputs){
                var row=item;
                int id=row.Item;
                var chip=new RouteChip{Item=id,Level=row.Level,Quantity=CompactRate(row.InletRate)+"/分",
                    Tip=World.Name(id)+"    ·    每分钟 "+Num(row.InletRate)+" 件    ·    点击看哪些工序在用",
                    Focus=()=>FocusMaterial(craft,lines,id)};
                if(row.Level==1&&!FixedChain(plan)&&CanSelectSource(id))chip.Source=b=>OpenLineSource(b,row,true);
                else if(row.Level>1&&Changeable(row,plan))chip.Cancel=()=>ToggleFeed(id,true);
                chip.Transport=(parent,x)=>{
                    var via=RequestedPort(id);
                    var button=ButtonAt(parent,PortShort(via),x,1,32,19,()=>CyclePort(id),via==InletKind.Auto?3:0,11);
                    BoxSupply flight;
                    string tip=via==InletKind.Box&&HasLayout&&lineUi.Displayed.Pick.BoxSupplies.TryGetValue(id,out flight)
                        ?"，"+(lineUi.SenderDispatch?"运输机放在图外供货端":"每箱放 "+flight.Count+" 架运输机")+"，单程约 "+lineUi.DeliveryMetres+" 米":"";
                    HintOn(button,"怎么送进来："+InletPolicy.Name(via)+tip+"    ·    点击依次换成传送带、配送箱、物流塔、行星塔、星际塔");
                };
                chips.Add(chip);
            }
            return RouteInlets(tree,width,"entries",chips,lineUi.FocusItem);
        }
        void CraftSettings(RectTransform tree,int y,int width,CraftPlan craft,Plan plan){
            RouteTools(tree,y,width,lineUi.RecipeTreeMode?1:0,lineUi.HighFirst,
                k=>{lineUi.RecipeTreeMode=k==1;Top("route");Dirty();},
                ()=>{lineUi.HighFirst=!lineUi.HighFirst;Top("route");Dirty();},
                ()=>{lineUi.Folded.Clear();Top("route");Dirty();},
                lineUi.RouteScale==2?"每秒":"每分钟",()=>{lineUi.RouteScale=lineUi.RouteScale==2?1:2;Dirty();},
                FixedChain(plan)?null:(Action<int>)(cutoff=>ApplyLevelPreset(craft,cutoff)));
        }
        // Most recipes share the name of their product. Only name the others.
        static string RouteUse(int id,string recipe,int[] uses){
            string name=World.Name(id);
            string use=uses.Length==0?"":"用于 "+string.Join("、",uses.Take(3).Select(World.Name).ToArray())+
                (uses.Length>3?" 等 "+uses.Length+" 种":"");
            // The row's own tag already says 直采, so ordinary mining is not named twice.
            return recipe==""||recipe==name||recipe==PlainMining?use:use==""?recipe:recipe+"  ·  "+use;
        }
        void DrawMaterial(RectTransform host,MaterialLine item,CraftPlan craft,Plan plan){
            int w=(int)host.sizeDelta.x;
            if(item.Row==null){
                RouteLevel(host,item.Level,item.Group.Length==0?null:(Action<bool>)(outsideGroup=>SetGroup(item.Group,outsideGroup)));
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
            var entry=new RouteEntry{Id=id,Highlight=highlight,Outside=outside,Target=row.Final,State=state,
                Focus=()=>FocusRoute(id)};
            if(edge!=null){
                entry.Depth=edge.Depth;entry.Last=edge.Last;entry.Folded=lineUi.Folded.Contains(id);
                if(edge.Expandable)entry.Fold=delegate{
                    if(!lineUi.Folded.Add(id))lineUi.Folded.Remove(id);Dirty();
                };
            }
            if(choices)entry.Source=b=>OpenLineSource(b,row,false);
            if(editable)entry.Supply=external=>ToggleFeed(id,!external);
            double rate=edge==null?row.TotalRate:edge.PerMinute;
            double unit=lineUi.RouteScale==2?60:1;
            bool wide=w>540&&!recycle;
            bool showTotal=edge!=null&&!recycle&&Math.Abs(rate-row.TotalRate)>1e-6&&!(wide&&row.IsInput&&!row.Made);
            // The level list has headings. The tree names the level where it has room.
            string caption=(edge!=null&&w>300?row.Level+"级  ·  ":"")+CompactRate(rate/unit)+(unit==1?"/分":"/秒");
            if(row.Made&&!recycle&&!showTotal&&!wide)caption+="  ·  "+row.MachineCount+" 台";
            entry.Caption=caption;
            if(showTotal&&!wide)entry.Total="全线共 "+CompactRate(row.TotalRate/unit);
            var cell=RouteRow(host,entry);
            RouteCard(cell,plan,row,edge,state,choices);
            if(wide){
                Label(cell,RouteUse(id,row.Source.IsMining?GatherName(id):World.RecipeName(row.Source.Id),
                    row.Consumers.OrderBy(n=>n).ToArray()),w/3,0,w*5/12-44,38,13,Mute);
                if(row.Made){
                    var line=plan.Steps[id];
                    Right(cell,World.Name(line.Machine.Id)+" × "+row.MachineCount,w*3/4-36,showTotal?2:0,w/4-55,showTotal?20:38,13,Ice);
                    if(showTotal)Right(cell,"全线共 "+CompactRate(row.TotalRate/unit)+(unit==1?"/分":"/秒"),w*3/4-36,20,w/4-55,18,12,Ghost);
                }else if(row.IsInput)Right(cell,"需送入  "+CompactRate(row.InletRate/unit)+(unit==1?"/分":"/秒"),w*3/4-36,0,w/4-55,38,13,Ice);
            }
        }

        void RecipeTree(Plan plan){
            int x=lineUi.WideRoute&&lineUi.RouteTab==0?RouteExpandedLeft:RouteLeft;
            int width=WorkWidth-x-20;
            var tree=Border(body,x,66,width,597,Panel,NoEdge,8);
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
            RouteFooter(tree,width,(plan.FromLayout?"图内 ":"预计 ")+Num(plan.Machines)+" 台",
                lineUi.FocusItem!=0?(Action)(()=>FocusRoute(0)):null,desk.Before!=null?(Action)UndoFeeds:null,ResetFeedChoices);
        }
    }
}
