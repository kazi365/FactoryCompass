using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        static readonly string[] StepNames={"自动","I","II","III","IV"};
        static readonly string[] WorkFamilies={"制造台","熔炉","研究站","化工厂"};
        static readonly int[] WorkTypes={(int)ERecipeType.Assemble,(int)ERecipeType.Smelt,(int)ERecipeType.Research,(int)ERecipeType.Chemical};
        void ChoiceRow(string name,int[] items,float y,int pick,Action<int> apply,bool spray=false,float height=31){
            int count=items.Length+1;
            float step=214f/count;
            Label(body,name,36,y,72,height,13,Mute);
            for(int j=0;j<count;j++){
                int k=j;int id=k>0?items[k-1]:0;
                bool open=k==0||World.Item(id);
                string title=k==0&&spray?"关":k==0&&pick<0?"混合":StepNames[k];
                bool chosen=pick==k||k==0&&pick<0;
                var r=Round(body,110+k*step,y,step-4,height,chosen?C(0x195153):open?Strip:C(0x142335),6);
                if(id>0)HintOn(r,World.Name(id)+(open?"":"   ·   未解锁"));
                if(chosen)Round(r,5,height-4,step-14,2,Teal,1);
                if(k>0&&step>=52){
                    Icon(r,id,3,(height-21)/2,21);
                    Center(r,title,22,0,step-28,height-1,13,chosen?Teal:open?Ice:Ghost,chosen);
                }else Center(r,title,1,0,step-6,height-1,13,chosen?Teal:open?Ice:Ghost,chosen);
                ActionOn(r,delegate{
                    if(!open){Alert(World.Name(id)+" 尚未解锁");return;}
                    apply(k);
                });
            }
        }
        static readonly string[] PowerModes={"自动","仅电塔","卫星优先","仅卫星"};
        static readonly string[] PowerDetails={
            "按科技和背包搭配供电设备",
            "只用电力感应塔，不消耗卫星配电站",
            "优先布置卫星配电站，用电塔补空隙",
            "只用卫星配电站，空间不足时提示换方案"
        };
        void BenchControls(Plan theoretical){
            var card=Round(body,20,66,316,597,Panel,13);
            var choose=Round(card,15,14,286,51,Strip,9);
            ActionOn(choose,delegate{OpenProducts();});
            Icon(choose,lineUi.Product,7,5,41);
            Title(choose,World.Name(lineUi.Product),56,0,159,51,16);
            Right(choose,"更换  ›",211,0,63,51,13,Blue);
            Label(body,"目标产量",36,137,130,29,13,Mute);
            Right(body,World.Playing?"科技与背包":"主菜单试算",169,137,151,29,12,Ghost);
            Options(body,196,170,124,39,new[]{"每分","每秒"},lineUi.Seconds?1:0,delegate(int i){if(lineUi.Seconds!=(i==1)){ToggleUnit();Schedule();}},13);
            Tile(body,36,224,284,1,LineC);
            Title(body,"设备等级",36,232,132,30,14);
            ButtonAt(body,"全部自动",237,231,83,28,delegate{
                lineUi.CalcBelt=lineUi.CalcArm=lineUi.CalcGrid=lineUi.CalcRouting=0;planner.ByType.Clear();planner.ByProduct.Clear();planner.Tier=4;Schedule();
            },5,12);
            var families=WorkTypes.Where(type=>theoretical.Steps.Values.Any(l=>l.Formula.Type==type)).ToList();
            float gap=Math.Min(57,254f/(families.Count+2)),y=268;
            float h=Math.Min(33,gap-5);
            foreach(var value in families){
                int type=value,kind=ProductionKind(type),id;
                int[] items=Stock.Pools[kind];
                int picked=planner.ByType.TryGetValue(type,out id)?Array.IndexOf(items,id)+1:0;
                var overrides=theoretical.Steps.Where(p=>p.Value.Formula.Type==type&&planner.ByProduct.ContainsKey(p.Key)).ToList();
                if(overrides.Count>0){
                    var ids=theoretical.Steps.Values.Where(l=>l.Formula.Type==type).Select(l=>l.Machine.Id).Distinct().ToList();
                    picked=ids.Count>1?-1:Array.IndexOf(items,ids[0])+1;
                }
                ChoiceRow(WorkFamilies[kind],items,y,picked,k=>SetFamily(type,k),false,h);y+=gap;
            }
            ChoiceRow("传送带",Stock.Belts,y,lineUi.CalcBelt,k=>{lineUi.CalcBelt=k;Schedule();},false,h);y+=gap;
            ChoiceRow("分拣器",Stock.Arms,y,lineUi.CalcArm,k=>{lineUi.CalcArm=k;Schedule();},false,h);y+=gap;
            const float upper=527;
            Tile(body,36,upper,284,1,LineC);
            float sy=upper+12;
            Formula loop;
            bool speedOnly=lineUi.LoopRecipe>0&&planner.Loops.TryGetValue(lineUi.LoopRecipe,out loop)&&!loop.Productive;
            ChoiceRow("增产剂",new[]{GameIds.ProliferatorI,GameIds.ProliferatorII,GameIds.ProliferatorIII},sy,planner.Spray==0?0:lineUi.CalcGrade,delegate(int k){
                if(k==0)planner.Spray=0;
                else {ApplyGrade(k);if(planner.Spray==0)planner.Spray=speedOnly?2:1;}
                Schedule();
            },true);
            Label(body,"效果",36,sy+39,66,31,13,Mute);
            Options(body,110,sy+39,210,31,new[]{"额外产出","生产加速"},planner.Spray-1,delegate(int k){
                if(k==0&&speedOnly){Alert("该循环配方不支持额外产出，可选择生产加速");return;}
                int grade=lineUi.CalcGrade;
                if(!World.Item(GameIds.Proliferator(grade)))grade=Enumerable.Range(1,3).LastOrDefault(g=>World.Item(GameIds.Proliferator(g)));
                if(grade==0){Alert("增产剂尚未解锁");return;}
                ApplyGrade(grade);planner.Spray=k+1;Schedule();
            },13);
            if(HasLayout&&lineUi.Displayed.Pick.Drug>0){
                var p=lineUi.Displayed.Pick;
                Icon(body,p.Drug,36,622,26);
                var coat=ButtonAt(body,lineUi.CoatFeed?"内置自喷环 ✓":"内置自喷环",66,620,87,31,delegate{lineUi.CoatFeed=!lineUi.CoatFeed;Schedule();},lineUi.CoatFeed?1:0,12);
                HintOn(coat,"在药带入口内置 1 台自喷喷涂机和回环，直接送入未喷增产剂即可自喷。");
                string inlet=p.TowerIn?"塔":p.DrugInlet.Substring(0,1);
                Label(body,inlet+"  "+p.PlainBottles.ToString("0.##")+(lineUi.CoatFeed?" → "+p.Bottles.ToString("0.##"):"")+" 瓶/分",159,618,171,35,12,Gold);
            }else{
                Label(body,speedOnly?"该循环只支持生产加速，额外产出不生效。":planner.Spray==0?"选择增产剂等级后，可开启内置自喷环。":"生成药带后，可在此开启内置自喷环。",36,618,286,35,12,Ghost);
            }
        }
        void ResetControls(){
            desk.Before=null;lineUi.RouteTab=0;lineUi.RouteScale=1;
            lineUi.Folded.Clear();Top("route");Defaults();lineUi.CoatFeed=false;lineUi.StationMode=lineUi.DockSide=lineUi.DockStack=lineUi.LoopRecipe=lineUi.SiteW=lineUi.SiteH=lineUi.FormMode=0;
            lineUi.DockWarper=lineUi.Fractionate=false;
            ResetPlanTabs();
            lineUi.Trades.Clear();lineUi.ReverseLine=lineUi.LikeHistory=false;
            lineUi.CalcBelt=lineUi.CalcArm=lineUi.CalcPriority=lineUi.CalcOutlet=lineUi.CalcGrid=lineUi.CalcRouting=0;
            Schedule();
        }
        void ResetFeedChoices(){
            RememberFeeds();
            planner.External.RemoveWhere(k=>k>GameIds.LastRawResource);
            planner.External.UnionWith(new[]{GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon});
            lineUi.Folded.Clear();Top("route");Schedule();
        }
        void RecipeTree(Plan plan){
            if(lineUi.HideRoute)return;
            var tree=Round(body,1108,66,276,597,Panel,12);
            var all=planner.Route(plan,lineUi.Product);
            var rows=lineUi.Folded.Count==0?all:planner.Route(plan,lineUi.Product,lineUi.Folded);
            int external=all.Where(e=>e.External).Select(e=>e.Item).Distinct().Count();
            bool special=plan.Seed.Count>0||lineUi.Fractionate;
            TabStrip(tree,6,4,264,34,new[]{"合成路线","外接推荐","本星产能"},lineUi.RouteTab,SupplyTab);
            if(lineUi.RouteTab==1){Recommendations(tree,special);return;}
            if(lineUi.RouteTab==2){LocalSupplies(tree);return;}
            Options(tree,10,46,174,27,new[]{"每轮","每分","每秒"},lineUi.RouteScale,k=>{lineUi.RouteScale=k;Dirty();},12);
            if(!special)ButtonAt(tree,"默认原料",186,46,80,27,ResetFeedChoices,5,12);
            var target=Round(tree,11,80,254,34,Selected,6);
            Icon(target,lineUi.Product,7,6,21);
            Title(target,World.Name(lineUi.Product),34,1,139,32,14);
            Line rootLine;
            double batch=plan.Steps.TryGetValue(lineUi.Product,out rootLine)?
                (plan.Seed.Count>0?rootLine.Rate/plan.Cycles:rootLine.Formula.Amount(lineUi.Product)*rootLine.Boost):0;
            double output=lineUi.RouteScale==0?batch:plan.Required(lineUi.Product)/(lineUi.RouteScale==1?1:60);
            Right(target,(lineUi.RouteScale==0?"×":"")+CompactRate(output),173,0,70,34,13,Teal);
            ActionOn(target,()=>FocusRoute(lineUi.Product));HintOn(target,RouteHint(plan,lineUi.Product)+"    ·    点击定位设备");
            if(rows.Count==0)Center(tree,"当前配方没有可展开的原料",11,142,254,30,13,Mute);
            Rows(tree,"route",10,119,257,406,rows.Count,31,(row,i)=>{
                var edge=rows[i];int id=edge.Item;
                int width=(int)row.sizeDelta.x;
                int shift=4+Math.Min(edge.Depth,5)*8;
                // Keep the parent branch visible between its siblings, including
                // when the scroll view starts halfway through a subtree.
                int level=edge.Depth;
                for(int j=i-1;j>=0&&level>0;j--){
                    var ancestor=rows[j];
                    if(ancestor.Depth>=level)continue;
                    level=ancestor.Depth;
                    if(!ancestor.Last&&level<5)Tile(row,4+level*8,0,1,31,LineC);
                }
                Tile(row,shift,0,1,edge.Last?15:31,LineC);
                Tile(row,shift,15,9,1,LineC);
                int x=shift+10;
                var leaf=Round(row,x,1,width-x-1,28,lineUi.FocusItem==id?C(0x27597c):edge.External?C(0x155151):edge.Depth==0?Strip:RowTone(i),5);
                int w=width-x-1;
                bool closed=lineUi.Folded.Contains(id);
                if(edge.Expandable)ButtonAt(leaf,closed?"+":"−",2,3,19,22,delegate{
                    if(!lineUi.Folded.Remove(id))lineUi.Folded.Add(id);
                    Dirty();
                },5,13);
                int iconX=edge.Expandable?23:5;
                FocusButton(leaf,id,iconX,4,20);
                int nameX=iconX+23;
                Label(leaf,World.Name(id),nameX,0,w-nameX-82,28,12,edge.External?Teal:Ice);
                string amount=(lineUi.RouteScale==0?"×":"")+CompactRate(edge.Amount(lineUi.RouteScale));
                Right(leaf,amount,w-83,0,46,28,12,Ice);
                string state=edge.Return?"回流":edge.External?"外接":edge.Shared?"共用":
                    edge.Expandable?"自制":edge.Byproduct?"副产":id<=GameIds.LastRawResource?"采集":"外供";
                Right(leaf,state,w-38,0,32,28,12,edge.Return?Gold:edge.External?Teal:edge.Toggle?Blue:Mute);
                string tip=World.Name(edge.Parent)+" 需 "+Num(edge.PerMinute)+"/分    ·    "+RouteHint(plan,id);
                if(edge.Return)tip=World.Name(id)+" 每轮回流 "+edge.Quantity+" 件，内部循环 "+Num(edge.PerMinute)+"/分";
                if(edge.Shared)tip+="    ·    共用产线";
                if(edge.Toggle){
                    tip+=edge.External?"    ·    点击改自制":"    ·    点击外接";
                    ActionOn(leaf,delegate{
                        RememberFeeds();
                        if(!planner.External.Remove(id))planner.External.Add(id);
                        lineUi.Folded.Remove(id);Schedule();
                    });
                }
                else ActionOn(leaf,()=>FocusRoute(id));
                HintOn(leaf,tip);
            },false);
            Label(tree,"点图标定位设备或物流，点名称切换外接",12,526,254,26,12,Mute);
            Tile(tree,12,555,252,1,LineC);
            if(special)Label(tree,"供料方式由当前循环配方决定",14,560,247,30,12,Mute);
            else{
                Label(tree,"外接 "+external+" 种",14,560,79,30,12,external>0?Teal:Mute);
                if(desk.Before!=null)ButtonAt(tree,"撤销外接",88,562,86,26,UndoFeeds,1,12);
                if(all.Any(e=>e.Expandable)){
                    bool folded=all.Any(e=>e.Expandable&&lineUi.Folded.Contains(e.Item));
                    ButtonAt(tree,folded?"全部展开":"全部收起",179,562,84,26,delegate{
                        lineUi.Folded.Clear();
                        if(!folded)lineUi.Folded.UnionWith(all.Where(e=>e.Expandable).Select(e=>e.Item));
                        Top("route");Dirty();
                    },5,12);
                }
            }
        }

        int RecipeSelector(){
            if(lineUi.Product==GameIds.Deuterium){
                Label(body,"生产方式",356,112,87,32,13,Ice);
                Options(body,444,112,240,30,new[]{"粒子对撞机","分馏塔循环"},lineUi.Fractionate?1:0,k=>{
                    if(k==1&&!World.Item(GameIds.Fractionator)){Alert("分馏塔尚未解锁");return;}
                    lineUi.Fractionate=k==1;lineUi.LoopRecipe=0;Top("route");Schedule();
                },12);
                Label(body,lineUi.Fractionate?"氢直供，回流优先":"按所选配方生产重氢",698,112,380,30,12,Mute);
                return 154;
            }
            var loops=planner.LoopRecipesFor(lineUi.Product);
            if(loops.Count==0)return 112;
            Label(body,"生产方式",356,112,87,32,13,Ice);
            var labels=new List<string>{"常规配方"};
            foreach(var lf in loops)labels.Add(World.RecipeName(lf.Id)+" (循环)");
            int active=loops.FindIndex(lf=>lf.Id==lineUi.LoopRecipe)+1;
            Options(body,444,112,Math.Min(420,130*labels.Count),30,labels.ToArray(),active,k=>{
                if(k>0&&!World.Known(loops[k-1].Id)){Alert(World.RecipeName(loops[k-1].Id)+" 尚未解锁");return;}
                if(k>0&&!World.Item(GameIds.Splitter)){Alert("自循环需要解锁四向分流器");return;}
                lineUi.LoopRecipe=k==0?0:loops[k-1].Id;lineUi.Fractionate=false;Top("route");Schedule();
            },12);
            if(active>0)Label(body,"优先回流，首次投入少量启动料",870,112,219,30,12,Mute);
            return 154;
        }
        Plan SpecialTheoretical(double rate){
            if(lineUi.Fractionate&&lineUi.Product==GameIds.Deuterium){
                var a=new Plan();
                double prob=0.01*(planner.Spray>0?1+planner.Acc:1);
                double perUnit=1800*prob;
                var f=new Formula{Id=115,Type=(int)ERecipeType.Fractionate,Ticks=60,In=new[]{GameIds.Hydrogen},Qty=new[]{1},Out=new[]{GameIds.Deuterium},Yield=new[]{1},Productive=false};
                var m=new Machine(GameIds.Fractionator,1,0.72);
                double eq=Math.Max(1,Math.Ceiling(rate/Math.Max(1e-6,perUnit)));
                if(HasLayout&&lineUi.Displayed.Pick.IsFractionator){
                    var options=lineUi.Displayed.FractionatorCounts;
                    if(options!=null&&options[planner.Spray>0?1:0]>0)eq=options[planner.Spray>0?1:0];
                    if(lineUi.Displayed.Equipment!=null&&(lineUi.Displayed.Equipment.Spray>0)==(planner.Spray>0))
                        eq=lineUi.Displayed.Pick.Units[GameIds.Deuterium].Count;
                }
                a.Steps[GameIds.Deuterium]=new Line{Product=GameIds.Deuterium,Machine=m,Formula=f,Rate=rate,Equivalent=eq,Factor=planner.Spray>0?planner.Power:1,Boost=1};
                a.Order.Add(GameIds.Deuterium);
                a.Supply[GameIds.Hydrogen]=rate;
                return a;
            }
            Formula lf;
            if(lineUi.LoopRecipe>0&&planner.Loops.TryGetValue(lineUi.LoopRecipe,out lf)&&lf.Out.Contains(lineUi.Product)){
                var m=planner.GetMachine(lf.Type,lineUi.Product);
                if(m!=null){
                    bool gain=planner.Spray==1&&lf.Productive;
                    double yield=gain?1+planner.Bonus:1;
                    double speed=planner.Spray==2?1+planner.Acc:1;
                    var net=Planner.Balance(lf,lineUi.Product,rate,gain?planner.Bonus:0);
                    double eq=net.Cycles*lf.Ticks/(3600.0*m.Speed*speed*ChainSheets.LoopDuty(m.Id,speed));
                    net.Steps[lineUi.Product]=new Line{Product=lineUi.Product,Machine=m,Formula=lf,Rate=rate,Equivalent=eq,Factor=gain||planner.Spray==2?planner.Power:1,Boost=yield};
                    net.Order.Add(lineUi.Product);
                    net.Extra.Remove(lineUi.Product);
                    return net;
                }
            }
            return planner.Calculate(lineUi.Product,rate);
        }
        void Workbench(){
            ButtonAt(body,"‹  返回",21,13,79,33,Back,0,14);
            Options(body,354,13,404,33,new[]{"均衡","省地","保产量","省材料"},lineUi.CalcPriority,k=>{lineUi.CalcPriority=k;Schedule();},13);
            ButtonAt(body,"恢复默认",889,13,100,33,ResetControls,5,13);
            if(desk.Return==null)Title(body,"产线规划",116,9,168,41,21);
            else{
                ButtonAt(body,"取消补产",108,13,96,33,()=>desk.Return(false),0,13);
                bool canConnect=FeederReady();
                ButtonAt(body,"外接并返回主线",210,13,135,33,canConnect?(Action)(()=>desk.Return(true)):null,canConnect?1:4,13);
            }
            ButtonAt(body,lineUi.HideRoute?"展开路线":"收起路线",772,13,105,33,delegate{lineUi.HideRoute=!lineUi.HideRoute;Dirty();},lineUi.HideRoute?0:1,13);
            Tile(body,20,57,WorkWidth-40,1,LineC);
            double goal;
            bool valid=Goal(out goal);
            var theoretical=SpecialTheoretical(valid?goal:1);
            BenchControls(theoretical);
            RecipeTree(theoretical);
            TabStrip(body,354,65,737,37,new[]{"图纸预览","物流与布局","配方与物料","方案对比"},(int)lineUi.Tab,k=>{
                lineUi.Tab=(PlanTab)k;lineUi.Detail=LogisticsDetail.None;
                Dirty();
            });

            bool done=HasLayout&&lineUi.Displayed.Complete;
            const int h=484;
            if(lineUi.Tab==PlanTab.Preview)PreviewPanel(theoretical,valid,goal);
            else{
                var panel=Border(body,354,112,737,h,Ink,LineC,10);
                switch(lineUi.Tab){
                    case PlanTab.Logistics: LogisticsPanel(panel,h,done);break;
                    case PlanTab.Materials: MaterialsPanel(panel,h,theoretical,valid);break;
                    case PlanTab.Compare: ComparePanel(panel,h,done);break;
                }
            }
            WorkbenchActions(done);
        }
        void WorkbenchActions(bool done){
            Tile(body,355,608,736,1,LineC);
            bool loop=lineUi.Tab==PlanTab.Materials&&lineUi.Materials==MaterialTab.Loop;
            string status;
            if(loop)status="点击「生成蓝图」可直接生成该循环配方的闭环图纸。";
            else if(lineUi.Tab==PlanTab.Preview)
                status="供电  "+PowerModes[lineUi.CalcGrid]+"      线内运输  "+RoutingModes[lineUi.CalcRouting];
            else if(HasLayout)
                status=World.Name(lineUi.Product)+"     预计 "+Num(Math.Round(lineUi.Displayed.Pick.Trial.Rate[lineUi.Product],2))+" 件 / 分";
            else status=lineUi.Invalid!=""?lineUi.Invalid:"等待有效的排布结果";
            if(desk.Return!=null){
                status=desk.Split;
                if(done&&!FeederReady())status="补产图需达到 "+Num(desk.Minimum)+" 件 / 分，并符合蓝图上限才能接回主线";
            }
            if(lineUi.FocusItem!=0&&lineUi.Tab==PlanTab.Preview)
                ButtonAt(body,"定位  "+World.Name(lineUi.FocusItem)+"    ·    点击取消高亮",358,621,382,33,()=>FocusRoute(0),1,13);
            else Label(body,status,358,617,391,43,13,loop?Blue:Mute);
            bool enabledActions=done&&!loop;
            ButtonAt(body,"保存蓝图",766,619,132,39,enabledActions?(Action)SaveLive:null,enabledActions?1:4,14);
            ButtonAt(body,HasLayout&&!done&&!loop?"优选中…":"查看施工图  →",908,619,183,39,enabledActions?(Action)(()=>UseLive(false)):null,enabledActions?2:4,14);
        }
        void PreviewPanel(Plan theoretical,bool valid,double goal){
            int top=RecipeSelector(),height=498-top;
            var map=Border(body,354,top,737,height,Ink,LineC,12);
            if(HasLayout){
                DrawLine(map,height);
                Summary(goal);
            }else {
                string message=!valid?(goal>10000?"每分钟超过 10,000 件，请分批规划":"输入大于零的目标或算式"):lineUi.Invalid!=""?lineUi.Invalid:"正在安排生产线…";
                Icon(map,lineUi.Product,340,42,57);
                Center(map,message,48,110,641,46,16,!valid||lineUi.Invalid!=""?Gold:Ice,true);
                if(!valid)Center(map,"例如  180    或    60 × 3",35,156,666,37,13,Mute);
                if(valid&&lineUi.Invalid!=""){
                    Center(map,"在合成路线中选择已有原料，或降低目标后再试",36,155,664,32,13,Mute);
                    var goods=planner.Route(theoretical,lineUi.Product).Where(e=>e.Toggle).Select(e=>e.Item).ToList();
                    var f=planner.Get(lineUi.Product);
                    if(f!=null&&f.In.Any(k=>goods.Contains(k)&&!planner.External.Contains(k)))
                        ButtonAt(map,"接入现成的配方原料",251,199,232,38,delegate{
                            RememberFeeds();foreach(int k in f.In)if(goods.Contains(k))planner.External.Add(k);
                            Schedule();
                        },1,14);
                    if(theoretical.Steps.ContainsKey(lineUi.Product))
                        Label(body,"理论需求    "+World.Name(theoretical.Steps[lineUi.Product].Machine.Id)+" × "+Num(theoretical.Steps[lineUi.Product].Count)+"    ·    共 "+Num(theoretical.Machines)+" 台",362,518,695,40,14,Blue);
                }
            }
        }
        void DrawLine(RectTransform map,int height){
            var set=lineUi.Displayed.Pick;var layout=set.Layouts;var bp=layout.Pages[0];var row=layout.Strips[0];
            Icon(map,lineUi.Product,12,5,30);Title(map,World.Name(lineUi.Product),50,4,149,34,14);
            Label(map,"一体图     "+bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格     "+bp.buildings.Length+" 件",206,5,253,32,13,Mute);
            string outgoing=set.RawOutlets==set.Discharge.Count?set.Discharge.Count+" 条带":set.RawOutlets+" → "+set.Discharge.Count+" 路";
            Right(map,set.Docks>0?World.Name(lineUi.StationMode==1?GameIds.PLS:GameIds.ILS)+" × "+set.Docks:set.OutfeedName+"   "+outgoing,462,5,165,31,13,Teal);
            ButtonAt(map,"放大编辑",644,6,78,29,lineUi.Displayed.Complete?(Action)(()=>OpenLarge(bp)):null,lineUi.Displayed.Complete?1:4,13);
            Tile(map,12,41,711,1,LineC);
            int h=height-88;
            float aspect=bp.dragBoxSize_x/(float)bp.dragBoxSize_y;
            bool list=aspect<2.15f||row.Feeds.Length>6;
            if(list){
                Label(map,set.Docks>0&&lineUi.DockSide!=2?"塔内进料 / 分":"带头进料 / 分",16,49,130,26,12,Mute);
                int maxRows=(h-32)/25;
                int intakeWidth=row.Feeds.Any(id=>World.Name(id).Length>5)?202:147;
                Rows(map,"intakes",10,76,intakeWidth,maxRows*25,row.Feeds.Length,25,(slot,n)=>{
                    int id=row.Feeds[n];int w=(int)slot.sizeDelta.x;
                    if(lineUi.FocusItem==id)Round(slot,0,0,w,24,Selected,4);
                    Icon(slot,id,0,2,21);
                    Label(slot,World.Name(id),24,0,w-73,24,12,id==set.Drug?Gold:Ice);
                    Right(slot,Num(Math.Round(row.InputRates[id],1)),w-49,0,48,24,12,Blue);
                },false);
                PaintPlan(map,bp,14+intakeWidth,46,707-intakeWidth,h,false);
            }else PaintPlan(map,bp,11,46,714,h,false);
            Tile(map,12,height-38,711,1,LineC);
            string grid="卫星配电站 × "+set.BillCount(GameIds.SatelliteSubstation)+"    电塔 × "+set.BillCount(GameIds.TeslaTower);
            if(list)Label(map,"线内   分流器 × "+set.FeedSplitters+"    集装机 × "+set.FeedPilers+"       "+grid,16,height-35,515,31,12,Mute);
            else{
                Label(map,"进料 / 分",15,height-35,72,31,12,Mute);
                int i=0;
                foreach(var id in row.Feeds){
                    float x=87+78*i++;
                    if(lineUi.FocusItem==id)Round(map,x,height-34,75,28,Selected,4);
                    Icon(map,id,x,height-32,24);Label(map,Num(Math.Round(row.InputRates[id],1)),x+26,height-35,51,31,12,Ice);
                }
            }
            Right(map,!list?grid:set.Inlet+"进料  ·  "+set.Outlet+"出货",539,height-35,181,31,12,set.Drug>0?Gold:Teal);
        }
        void Metric(float left,string title,string value,Color color){
            Label(body,title,left,509,134,23,12,Mute);
            Label(body,value,left,531,141,30,16,color,TextAnchor.MiddleLeft,true);
        }
        void PartsMetric(float left,int[] pool,ChainSheets set,string name){
            var bill=set.Layouts.Bill;
            var matches=pool.Where(bill.ContainsKey).ToArray();
            if(matches.Length==0){Metric(left,name,"—",Mute);return;}
            int id=matches.OrderByDescending(k=>bill[k]).First();
            var c=pool==Stock.Belts?PlanDrawing.BeltColor(id):PlanDrawing.ArmColor(id);
            Label(body,name+"  "+(matches.Length==1?StepNames[Array.IndexOf(pool,id)+1]+" 级":"混用"),left,509,125,23,12,Mute);
            Icon(body,id,left-1,533,26);Label(body,"× "+matches.Sum(k=>bill[k]),left+31,530,94,31,15,c,TextAnchor.MiddleLeft,true);
        }
        string ShortStep(ChainSheets q){
            if(lineUi.PreviewModel==null||lineUi.PreviewModel.Chain==null)return "预计不足，请升级传送带或开启集装";
            var n=lineUi.PreviewModel.Chain.Steps.Where(m=>m.Rate>0&&m.Recipe!=null).OrderBy(m=>PlantBalance.At(q.Trial.Delivered,m.Id)/m.Rate).FirstOrDefault();
            if(n!=null&&n.Id!=lineUi.Product&&PlantBalance.At(q.Trial.Delivered,n.Id)<n.Rate*.999)
                return World.Name(n.Id)+" 工序产量偏低，可升级或外接";
            int raw=q.Trial.Lost.OrderByDescending(e=>e.Value).Select(e=>e.Key).FirstOrDefault();
            return raw>0?"常等 "+World.Name(raw)+"，检查进料或分拣":"预计不足，可升级分拣器或多选外接料";
        }
        void Summary(double goal){
            var r=lineUi.Displayed.Pick;
            int last=r.Units[lineUi.Product].Count,total=r.Units.Values.Sum(x=>x.Count);
            double rate=r.Trial.Rate[lineUi.Product];bool slow=rate+.01<lineUi.PreviewModel.PerMinute;
            Metric(358,"预计出货 / 分",Num(Math.Round(rate,2)),slow?Gold:Teal);
            Metric(507,"成品 / 总设备",last+" / "+total+" 台",Ice);
            PartsMetric(673,Stock.Belts,r,"传送带");
            PartsMetric(807,Stock.Arms,r,"分拣器");
            Metric(951,"设备功率",Num(Math.Round(r.Power,2))+" MW",Ice);
            string note=!lineUi.Displayed.Complete?"正在比较布局…":ChainSheets.Latitude(r.Layouts.Pages[0].dragBoxSize_y)+"    ·    "+r.Area+" 格    ·    "+lineUi.Displayed.Tested+" 个方案";
            if(r.Missing>0)note+="    缺 "+r.Missing+" 件";
            if(Math.Abs(goal-lineUi.PreviewModel.PerMinute)>.00001)note+="    按 "+lineUi.PreviewModel.PerMinute+" / 分取整";
            Label(body,note,358,563,399,39,12,r.Missing>0?Gold:Mute);
            bool limited=World.Playing&&!World.Fits(r.Parts);
            string tip=limited?"本档上限 "+World.Limit+" 件，可多选外接料":
                rate<=0?"模拟结束时还未出货，可外接中间品":
                slow?ShortStep(r):
                r.Constraints.Count>0?r.Constraints[0]:r.Reuse.Count>0?"回用 "+RatesText(r.Reuse)+"/分，留意下游堵塞":r.FeedPilers>0?"同料满带集装合流，分给下游工序":r.Pilers>0?"集装需连续进料，未提高单机产量":r.Splitters>0?"两路合计，单路堵塞时另一侧可接走":r.Drug>0?World.Name(r.Drug)+" · "+sprayNames[planner.Spray]:r.Docks>0?"塔内供需已设，需对端供货和运输工具":r.FeedSplitters>0&&total>=60?"多级分流可能等料，建成后请验收":r.Linked>0?"机间直连 "+r.Linked+" 处":r.Paired>0?"双排共用进料带":"带头标记为每分钟需求";
            Right(body,tip,766,563,322,39,12,limited||slow||r.Constraints.Count>0?Gold:Blue);
        }
    }
}
