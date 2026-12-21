using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        static readonly string[] StepNames={"自动","I","II","III","IV"};
        static readonly string[] WorkFamilies={"制造台","熔炉","研究站","化工厂"};
        static readonly int[] WorkTypes={(int)ERecipeType.Assemble,(int)ERecipeType.Smelt,(int)ERecipeType.Research,(int)ERecipeType.Chemical};
        void ChoiceRow(string name,int[] items,float y,int pick,Action<int> apply,bool spray=false,float height=31,int actual=0){
            Label(body,name,36,y,72,height,13,Ice);
            string automatic=spray?"关":"自动";
            string caption=pick>0?World.Name(items[pick-1]):pick<0?"混合选型":
                actual>0?automatic+" · "+World.Name(actual):actual<0?automatic+" · 混合选型":automatic;
            Selector(body,110,y,210,height,caption,delegate{
                var choices=new List<MenuEntry>{new MenuEntry(automatic,()=>apply(0),pick==0)};
                for(int i=0;i<items.Length;i++){
                    int id=items[i],level=i+1;bool ok=World.Item(id);
                    string stock=MallGoals&&World.Playing?"有 "+CompactRate(World.Have(id)):"";
                    choices.Add(new MenuEntry(World.Name(id),ok?(Action)(()=>apply(level)):null,pick==level,id,ok?stock:"未解锁"));
                }
                return choices;
            },pick>0?items[pick-1]:Math.Max(0,actual),MallGoals?266:208);
        }
        static readonly string[] PowerModes={"自动","仅电塔","卫星优先","仅卫星"};
        static readonly string[] PowerDetails={
            "按科技和背包搭配供电设备",
            "只用电力感应塔，不消耗卫星配电站",
            "优先布置卫星配电站，用电塔补空隙",
            "只用卫星配电站，空间不足时提示换方案"
        };
        void BenchControls(Plan theoretical){
            var card=Border(body,20,66,316,597,Panel,LineC,6);
            var choose=Border(card,14,13,286,50,C(0x142a42),CyanLine,5);
            ActionOn(choose,delegate{OpenProducts();});
            Icon(choose,lineUi.Product,7,4,40);
            Title(choose,World.Name(lineUi.Product),52,0,120,48,16);
            Right(choose,"更换",174,0,40,48,13,Teal);
            ButtonAt(choose,"定位",222,8,54,32,()=>FindItem(lineUi.Product),1,13);
            Label(body,"目标产量",36,137,130,29,13,Mute);
            Right(body,World.Playing?"科技与背包":"主菜单试算",169,137,151,29,12,Ghost);
            Options(body,196,170,124,39,new[]{"每分","每秒"},lineUi.Seconds?1:0,delegate(int i){if(lineUi.Seconds!=(i==1)){ToggleUnit();Schedule();}},13);
            if(!WeightControls()){
            Title(body,"设备等级",36,285,132,30,14);
            if(lineUi.CalcBelt!=0||lineUi.CalcArm!=0||planner.ByType.Count!=0||planner.ByProduct.Count!=0)
                ButtonAt(body,"全部自动",237,285,83,28,delegate{
                lineUi.CalcBelt=lineUi.CalcArm=0;planner.ByType.Clear();planner.ByProduct.Clear();planner.Tier=4;Schedule();
            },5,12);
            var families=WorkTypes.Where(type=>theoretical.Steps.Values.Any(l=>l.Formula.Type==type)).ToList();
            float gap=Math.Min(57,207f/(families.Count+2)),y=317;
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
            }
            SprayControls();
        }
        void SprayControls(){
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
            if(planner.Spray==0){
                Label(body,"开启增产后可选择效果与自喷环",36,sy+44,286,29,12,Mute);
                return;
            }
            if(planner.Spray==1&&!speedOnly)
                ButtonAt(body,autoSpray.Value?"分层 ✓":"全链",36,sy+39,67,31,()=>{autoSpray.Value=!autoSpray.Value;Schedule();},autoSpray.Value?1:0,12);
            else Label(body,"效果",36,sy+39,66,31,13,Mute);
            ChoiceList(body,110,sy+39,210,31,new[]{"额外产出","生产加速"},planner.Spray-1,delegate(int k){
                if(k==0&&speedOnly){Alert("该循环配方不支持额外产出，可选择生产加速");return;}
                int grade=lineUi.CalcGrade;
                if(!World.Item(GameIds.Proliferator(grade)))grade=Enumerable.Range(1,3).LastOrDefault(g=>World.Item(GameIds.Proliferator(g)));
                if(grade==0){Alert("增产剂尚未解锁");return;}
                ApplyGrade(grade);planner.Spray=k+1;Schedule();
            });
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
            if(AtWorkspace){workspace.Feed=SupplyPreset.Auto;workspace.ChangeSettings();}
            preset.Value=0;editingWeights=false;referenceMetrics=null;autoSpray.Value=true;
            desk.Inside.Clear();desk.Before=null;lineUi.RouteTab=0;lineUi.RouteScale=1;
            lineUi.Folded.Clear();Top("route");Defaults();lineUi.CoatFeed=false;lineUi.StationMode=lineUi.DockSide=lineUi.DockStack=lineUi.LoopRecipe=lineUi.SiteW=lineUi.SiteH=lineUi.FormMode=0;
            lineUi.DockWarper=lineUi.Fractionate=false;
            lineUi.RecipeTreeMode=lineUi.HighFirst=lineUi.WideRoute=false;
            Top("entries");ResetPlanTabs();
            lineUi.Trades.Clear();lineUi.ReverseLine=lineUi.LikeHistory=false;
            lineUi.CalcBelt=lineUi.CalcArm=lineUi.CalcOutlet=lineUi.CalcGrid=lineUi.CalcRouting=0;
            Schedule();
        }
        void ResetFeedChoices(){
            RememberFeeds();
            ClearFeedOverrides();Top("entries");
            lineUi.Folded.Clear();Top("route");Schedule();
        }
        string IngredientRestriction(int id,Formula f,bool shop){
            if(id==GameIds.SiliconOre&&f.Id!=RecipeIds.SiliconFromStone)return "不支持";
            if(!World.Known(f.Id)||!World.Item(id))return "未解锁";
            int kind=ProductionKind(f.Type);
            if(shop&&!ShopPlanner.OnBus(f,kind,false))return f.Out.Length>1?"有副产":"需专线";
            if(kind<0||kind>=Stock.Pools.Length||f.In.Length<1||f.In.Length>6||
                f.Out.Length>2||f.In.Distinct().Count()!=f.In.Length)return "不支持";
            return Stock.Pools[kind].Any(World.Item)?"":"缺设备";
        }
        List<MenuEntry> IngredientMenu(int id,bool external,int current,int pin,bool shop){
            Action<int,int> choose=shop?(Action<int,int>)ChooseShopRecipe:ChooseIngredient;
            if(id==GameIds.SiliconOre){
                var smelt=planner.Recipes[id].First(f=>f.Id==RecipeIds.SiliconFromStone);
                string block=IngredientRestriction(id,smelt,shop);
                return new List<MenuEntry>{
                    new MenuEntry("直接采集",()=>choose(id,0),external,id,"默认"),
                    new MenuEntry("石矿冶炼  ·  石矿×"+smelt.Qty[0]+" → 硅石×"+smelt.Amount(id),
                        block==""?(Action)(()=>choose(id,smelt.Id)):null,!external,GameIds.Stone,block)
                };
            }
            var list=new List<MenuEntry>{new MenuEntry(external?"自动配方（保持外接）":"自动配方",
                ()=>choose(id,0),pin==0)};
            foreach(var f in planner.Recipes[id]){
                int recipe=f.Id;
                string reason=IngredientRestriction(id,f,shop);
                string inputs=string.Join(" + ",f.In.Select((item,k)=>World.Name(item)+"×"+f.Qty[k]).ToArray());
                string note=reason!=""?reason:external?"转自制":recipe==current?"使用中":"#"+recipe;
                list.Add(new MenuEntry(World.RecipeName(recipe)+"  ·  "+inputs,
                    reason==""?(Action)(()=>choose(id,recipe)):null,recipe==pin,f.In.FirstOrDefault(),note));
            }
            return list;
        }
        Action IngredientButton(RectTransform leaf,int x,int id,bool external,int current,bool shop){
            int pin=shop?ShopRecipe(id):planner.ChosenRecipe(id);
            bool pinned=pin!=0&&!external;
            var button=Round(leaf,x,shop?3:2,32,24,pinned?Selected:Ink,5);
            Center(button,id==GameIds.SiliconOre?"来源":"配方",0,0,32,24,12,pinned?Teal:Blue);
            Action open=()=>OpenFlyout(button,IngredientMenu(id,external,current,pin,shop),420);
            ActionOn(button,open);
            return open;
        }
        Plan CurrentPlan(double rate){
            if(!HasLayout)return SpecialTheoretical(rate,manualLoop);
            return CraftProjection.Read(lineUi.PreviewModel,lineUi.Displayed);
        }
        int manualLoop;
        void RouteOptions(){
            int id=lineUi.Product;
            ChoiceList(body,354,13,152,33,new[]{"常规默认","优先稀有矿","省电省地"},(int)planner.Preference,k=>{
                lineUi.LastSources.Clear();planner.Preference=(RoutePreference)k;
                planner.Choices.Remove(id);manualLoop=0;Schedule();
            },"路线  ");
            var fs=planner.Recipes[id];
            int pin=manualLoop!=0?manualLoop:planner.ChosenRecipe(id);
            var ids=fs.Select(f=>f.Id).Concat(planner.LoopRecipesFor(id).Select(f=>f.Id)).ToList();
            if(id==GameIds.Deuterium)ids.Add(115);
            if(ids.Count<2)return;
            Selector(body,514,13,200,33,pin==0?"自动配方":World.RecipeName(pin),delegate{
                var list=new List<MenuEntry>{new MenuEntry("自动配方",()=>{planner.ChooseRecipe(id,0);manualLoop=0;Schedule();},pin==0)};
                foreach(int key in ids){
                    int recipe=key,ix=fs.FindIndex(f=>f.Id==recipe);
                    bool known=World.Known(recipe);
                    list.Add(new MenuEntry(World.RecipeName(recipe),!known?null:(Action)(()=>{
                        if(!planner.ChooseRecipe(id,ix<0?0:recipe)){Alert("配方尚未解锁");return;}
                        manualLoop=ix<0?recipe:0;
                        if(manualLoop!=0&&manualLoop!=115&&planner.Spray==1&&!planner.Loops[manualLoop].Productive)planner.Spray=2;
                        Schedule();
                    }),pin==recipe,0,known?"#"+recipe:"未解锁"));
                }
                return list;
            },0,236);
        }
        void RecipeNote(Plan plan){
            Line stage;
            if(!HasLayout||!plan.Steps.TryGetValue(lineUi.Product,out stage))return;
            int local=plan.Supply.Count(p=>Local(p.Key).Covers(p.Value));
            string name=lineUi.Fractionate?"分馏":World.RecipeName(stage.Formula.Id);
            if(AtWorkspace&&workspace.HasPair&&lineUi.WideRoute&&lineUi.RouteTab==0)name="产线 · "+name;
            string note=plan.Seed.Count>0?"首次投入"+string.Join("、",plan.Seed.Keys.Select(World.Name).ToArray())+"启动回流":
                local>0?"本星供料 "+local+" 种，需接入物流":"需接入 "+plan.Supply.Count+" 种原料";
            if(WorkWidth>BenchW)Label(body,name+"  ·  "+note,722,10,WorkWidth-1080,39,13,Blue);
        }
        Plan SpecialTheoretical(double rate,int requestedLoop=0){
            if((lineUi.Fractionate||requestedLoop==115)&&lineUi.Product==GameIds.Deuterium){
                var a=new Plan();
                double prob=0.01*(planner.Spray>0?1+planner.Acc:1);
                double perUnit=1800*prob;
                var f=Planner.FractionRecipe();f.Type=(int)ERecipeType.Fractionate;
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
            int loop=lineUi.LoopRecipe!=0?lineUi.LoopRecipe:requestedLoop;
            if(loop>0&&planner.Loops.TryGetValue(loop,out lf)&&lf.Out.Contains(lineUi.Product)){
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
            if(desk.Return==null&&Target==null){
                Title(body,"生产规划",114,9,180,41,21);
                ProductionControls(null);
                Center(body,"选择目标后，在此查看蓝图与合成路线",354,185,WorkWidth-380,110,16,Mute);
                return;
            }
            Selector(body,WorkWidth-230,13,105,33,"更多",delegate{
                var entries=new List<MenuEntry>();
                if(HasLayout&&lineUi.Displayed.Complete){
                    entries.Add(new MenuEntry("保存蓝图",SaveLive));
                    if(World.Playing)entries.Add(new MenuEntry("找空地",()=>OpenTerrain(lineUi.Displayed.Pick.Layouts.Pages[Math.Min(modulePage,lineUi.Displayed.Pick.Layouts.Pages.Count-1)])));
                    if(World.Playing)entries.Add(new MenuEntry("查看布局",()=>UseLive(false)));
                }
                entries.Add(new MenuEntry("发电阵列",()=>OpenPower(200)));
                entries.Add(new MenuEntry("恢复默认",ResetControls));
                return entries;
            },0,164);
            if(desk.Return==null){
                Title(body,"生产规划",114,9,137,41,21);
                ButtonAt(body,"定位",255,13,77,33,()=>FindItem(lineUi.Product),1,13);
            }
            else{
                Title(body,"补产",114,9,68,41,21);
                bool canConnect=FeederReady();
                ButtonAt(body,"外接并返回主线",210,13,135,33,canConnect?(Action)(()=>desk.Return(true)):null,canConnect?1:4,13);
            }
            ButtonAt(body,lineUi.HideRoute?"展开路线":"收起路线",WorkWidth-350,13,105,33,delegate{
                lineUi.HideRoute=!lineUi.HideRoute;
                if(lineUi.HideRoute)InvalidateLoads();
                Dirty();
            },0,13);
            Tile(body,20,57,WorkWidth-40,1,LineC);
            double goal;
            bool valid=Goal(out goal);
            var theoretical=CurrentPlan(valid?goal:1);
            RouteOptions();RecipeNote(theoretical);
            if(desk.Return==null)ProductionControls(theoretical);else BenchControls(theoretical);
            RecipeTree(theoretical);
            if(!lineUi.HideRoute&&lineUi.WideRoute&&lineUi.RouteTab==0)return;
            var tabs=AtWorkspace&&workspace.HasPair?new[]{"产线 · 图纸预览","物流与布局"}:new[]{"图纸预览","物流与布局"};
            TabStrip(body,354,65,737,37,tabs,(int)lineUi.Tab,k=>{
                lineUi.Tab=(PlanTab)k;lineUi.Detail=LogisticsDetail.None;
                Dirty();
            });

            bool done=HasLayout&&lineUi.Displayed.Complete;
            const int h=484;
            if(lineUi.Tab==PlanTab.Preview)PreviewPanel(theoretical,valid,goal);
            else{
                var panel=Border(body,354,112,737,h,Ink,LineC,10);
                LogisticsPanel(panel,h,done);
            }
            WorkbenchActions(done);
        }
        void WorkbenchActions(bool done){
            Tile(body,355,608,736,1,LineC);
            string status;
            if(lineUi.Tab==PlanTab.Preview)
                status=done?(lineUi.Displayed.Pick.Layouts.Pages.All(b=>b.dragBoxSize_y<=156)&&
                    lineUi.Displayed.Pick.Layouts.Pages.Any(b=>b.desc!=null&&b.desc.Contains(Layout.EquatorAdvice))?
                    Layout.EquatorAdvice:ChainSheets.Latitude(lineUi.Displayed.Pick.Layouts.Pages.Max(b=>b.dragBoxSize_y)))+"    ·    "+(World.Playing?(lineUi.Displayed.Pick.Missing>0?"背包还缺 "+lineUi.Displayed.Pick.Missing+" 件":"建造用料已备齐"):"主菜单预览"):"按目标自动计算占地、进料和设备";
            else if(HasLayout)
                status=World.Name(lineUi.Product)+"     满载预估 "+Num(Math.Round(lineUi.Displayed.Pick.Trial.Rate[lineUi.Product],2))+" 件 / 分";
            else status=lineUi.Invalid!=""?lineUi.Invalid:"等待有效的排布结果";
            if(desk.Return!=null){
                status=desk.Split;
                if(done&&!FeederReady())status="补产图需达到 "+Num(desk.Minimum)+" 件 / 分，并符合蓝图上限才能接回主线";
            }
            if(lineUi.FocusItem!=0&&lineUi.Tab==PlanTab.Preview)
                ButtonAt(body,"定位  "+World.Name(lineUi.FocusItem)+"    ·    点击取消高亮",358,621,382,33,()=>FocusRoute(0),1,13);
            else Label(body,status,358,617,391,43,13,Mute);
            bool enabledActions=done;
            if(desk.Return!=null)ButtonAt(body,"保存补产图",766,619,132,39,enabledActions?(Action)SaveLive:null,enabledActions?1:4,14);
            else if(done){
                var pick=lineUi.Displayed.Pick;
                var badge=Border(body,754,622,145,32,C(0x13273d),CyanLine,4);
                Center(badge,(pick.Layouts.Pages.Count>1?"最高 ":"")+BlueprintTech.Label(pick.LargestPage),2,0,139,30,12,Blue);
                HintOn(badge,"按最大单页 "+pick.LargestPage+" 件计算。Lv.1 ≤150，Lv.2 ≤300，Lv.3 ≤900，Lv.4 ≤3600，Lv.5 无上限。");
            }
            string mainText=HasLayout&&!done?"计算中…":World.Playing?"建造":"建造预览";
            ButtonAt(body,mainText,908,619,183,39,enabledActions?(Action)(()=>UseLive(false,true)):null,enabledActions?2:4,14);
        }
        void PreviewPanel(Plan theoretical,bool valid,double goal){
            int top=112,height=498-top;
            var map=Border(body,354,top,737,height,Ink,LineC,6);
            if(HasLayout){
                DrawLine(map,height);
                Summary(goal);
                if(editingWeights)WeightOverlay(map,height);
            }else {
                string message=!valid?(goal>10000?"每分钟超过 10,000 件，请分批规划":"输入大于零的目标或算式"):lineUi.Invalid!=""?lineUi.Invalid:"正在安排生产线…";
                Icon(map,lineUi.Product,340,42,57);
                Center(map,message,48,110,641,46,16,!valid||lineUi.Invalid!=""?Gold:Ice,true);
                if(!valid)Center(map,"例如  180    或    60 × 3",35,156,666,37,13,Mute);
                if(valid&&lineUi.Invalid!=""&&WorkspaceIssue()==""){
                    Center(map,"在合成路线中选择已有原料，或降低目标后再试",36,155,664,32,13,Mute);
                    var goods=new CraftPlan(planner,theoretical,lineUi.Product).Materials.Where(e=>e.Editable&&e.Made).Select(e=>e.Item).ToList();
                    var f=planner.Get(lineUi.Product);
                    if(f!=null&&f.In.Any(goods.Contains))
                        ButtonAt(map,"接入现成的配方原料",251,199,232,38,delegate{
                            RememberFeeds();
                            foreach(int k in f.In)if(goods.Contains(k)){
                                planner.SetImport(k,true,desk.Inside);
                            }
                            Schedule();
                        },1,14);
                    if(theoretical.Steps.ContainsKey(lineUi.Product))
                        Label(body,"理论需求    "+World.Name(theoretical.Steps[lineUi.Product].Machine.Id)+" × "+Num(theoretical.Steps[lineUi.Product].Count)+"    ·    共 "+Num(theoretical.Machines)+" 台",362,518,695,40,14,Blue);
                }
            }
        }
        int modulePage;
        void DrawLine(RectTransform map,int height){
            var set=lineUi.Displayed.Pick;var layout=set.Layouts;
            int pageIndex=set.Modular?Math.Min(modulePage,layout.Pages.Count-1):0;
            var bp=layout.Pages[pageIndex];var row=layout.Strips[pageIndex];
            int product=set.Modular?bp.icon0:lineUi.Product;
            bool delivery=SupplyPreview();
            Icon(map,product,12,5,30);Title(map,World.Name(product),50,4,149,34,14);
            int sizeWidth=delivery?204:set.Modular?214:246;
            Label(map,(set.BeltCopies?"并行线":set.Grouped?"整图":set.Modular?"塔模块":"一体图")+"   "+bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",205,1,sizeWidth,20,12,Mute);
            Label(map,bp.buildings.Length+" 件   ·   "+BlueprintTech.Label(bp.buildings.Length),205,19,sizeWidth,20,12,Blue);
            if(set.Modular){
                var other=lineUi.Displayed.AlternativePages;
                if(other!=null){
                    string title=other.ReducedPages?(other.Level.Count==1?"切至整图":"合为 "+other.Level.Count+" 张"):"原紧凑方案";
                    ButtonAt(map,title,426,4,101,33,SwitchPreviewPages,1,13);
                    if(layout.Pages.Count==1)Right(map,set.BeltCopies?"一次铺设 · 分路进料":"一次铺设 · "+set.Docks+" 座塔",537,5,178,31,13,Teal);
                    else Pager(map,pageIndex,layout.Pages.Count,535,4,185,k=>{modulePage=k;Dirty();});
                }else Pager(map,pageIndex,layout.Pages.Count,487,4,234,k=>{modulePage=k;Dirty();});
            }else{
                string outgoing=set.RawOutlets==set.Discharge.Count?set.Discharge.Count+" 条带":set.RawOutlets+" → "+set.Discharge.Count+" 路";
                string ports=set.Docks>0&&set.TowerOut&&set.Pilers>0?"入塔口 "+outgoing:
                    set.Docks>0?World.Name(lineUi.Displayed.Equipment.Dock==1?GameIds.PLS:GameIds.ILS)+" × "+set.Docks:
                    set.OutfeedName+"   "+outgoing;
                if(lineUi.Displayed.AlternativePages!=null)
                    ButtonAt(map,"原紧凑方案",426,4,110,33,SwitchPreviewPages,1,13);
                else Right(map,ports,delivery?414:462,5,delivery?124:165,31,13,Teal);
                if(delivery)ButtonAt(map,"实供试算",550,6,85,29,OpenSupplyCheck,1,13);
                ButtonAt(map,"放大编辑",644,6,78,29,lineUi.Displayed.Complete?(Action)(()=>OpenLarge(bp)):null,lineUi.Displayed.Complete?1:4,13);
            }
            Tile(map,12,41,711,1,LineC);
            int h=height-88;
            if(SteelPreview()){
                h-=48;
                SteelBanner(map,bp,height-86);
            }
            float aspect=bp.dragBoxSize_x/(float)bp.dragBoxSize_y;
            bool list=set.HasMixedPorts||set.ReducedPages||set.Modular||aspect<2.15f||row.Feeds.Length>6;
            if(list){
                var amounts=set.Grouped && layout.Pages.Count==1?set.NetInlets:row.InputRates;
                var items=amounts==row.InputRates?row.Feeds:amounts.Keys.ToArray();
                var ports=set.HasMixedPorts?InletPolicy.Ports(bp):null;
                Label(map,set.HasMixedPorts?"混合进料 / 分":amounts!=row.InputRates?"外部进料 / 分":set.TowerIn?"塔内进料 / 分":"带头进料 / 分",16,49,130,26,12,Mute);
                int maxRows=(h-32)/25;
                int intakeWidth=set.HasMixedPorts?216:items.Any(id=>World.Name(id).Length>5)?202:147;
                Rows(map,"intakes",10,76,intakeWidth,maxRows*25,items.Length,25,(slot,n)=>{
                    int id=items[n];int w=(int)slot.sizeDelta.x;
                    if(lineUi.FocusItem==id)Round(slot,0,0,w,24,Selected,4);
                    Icon(slot,id,0,2,21);
                    var via=ports!=null&&ports.ContainsKey(id)?PortShort(ports[id])+" · ":"";
                    Label(slot,via+World.Name(id),24,0,w-73,24,12,id==set.Drug?Gold:Ice);
                    Right(slot,Num(Math.Round(amounts[id],1)),w-49,0,48,24,12,Blue);
                },false);
                PaintPlan(map,bp,14+intakeWidth,46,707-intakeWidth,h,false);
            }else PaintPlan(map,bp,11,46,714,h,false);
            Tile(map,12,height-38,711,1,LineC);
            string grid="卫星配电站 × "+set.BillCount(GameIds.SatelliteSubstation)+"    电塔 × "+set.BillCount(GameIds.TeslaTower);
            if(set.ReducedPages && set.Single)Label(map,"线内直连    ·    物流塔 × "+set.Docks+"    ·    "+grid,16,height-35,394,31,12,Mute);
            else if(set.Modular)Label(map,"全套 "+set.Layouts.Pages.Count+" 张    ·    "+(set.BeltCopies?"每张独立进出料":"物流塔 × "+set.Docks)+"    ·    "+grid,16,height-35,lineUi.Displayed.AlternativePages==null?515:401,31,12,Mute);
            else if(list)Label(map,"线内   分流器 × "+set.FeedSplitters+"    集装机 × "+set.FeedPilers+"       "+grid,16,height-35,lineUi.Displayed.AlternativePages==null?515:401,31,12,Mute);
            else{
                Label(map,"进料 / 分",15,height-35,72,31,12,Mute);
                int i=0;
                foreach(var id in row.Feeds){
                    float x=87+78*i++;
                    if(lineUi.FocusItem==id)Round(map,x,height-34,75,28,Selected,4);
                    Icon(map,id,x,height-32,24);Label(map,Num(Math.Round(row.InputRates[id],1)),x+26,height-35,51,31,12,Ice);
                }
            }
            var labs=bp.buildings.Where(b=>b.itemId==GameIds.MatrixLab||b.itemId==GameIds.SelfEvolutionLab).ToArray();
            string detail=!list?grid:set.Inlet+"进料  ·  "+set.Outlet+"出货";
            var alt=lineUi.Displayed.AlternativePages;
            if(alt!=null)detail=(alt.ReducedPages?"合页":"原图")+" "+alt.Level.Count+" 张 · "+(alt.Area-set.Area).ToString("+0;-0;0")+" 格 · "+
                (alt.Parts-set.Parts).ToString("+0;-0;0")+" 件";
            else if(labs.Length>0){
                int bases=labs.Count(b=>b.localOffset_z==0);
                int levels=1+(int)(labs.Max(b=>b.localOffset_z)/3);
                detail="研究站 "+labs.Length+" 台"+(levels==1?" · 平铺":" / "+bases+" 组 · 最高 "+levels+" 层");
            }
            Right(map,detail,alt==null?524:421,height-35,alt==null?196:299,31,12,set.Drug>0?Gold:Teal);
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
            if(q.Trial.LateRate>q.Trial.Rate[lineUi.Product]+.01)return "长链铺料，模拟至第 60 分钟约 "+Num(Math.Round(q.Trial.LateRate,2))+" / 分";
            if(lineUi.PreviewModel==null||lineUi.PreviewModel.Chain==null)return "预计不足，请升级传送带或开启集装";
            var n=lineUi.PreviewModel.Chain.Steps.Where(m=>m.Rate>0&&m.Recipe!=null).OrderBy(m=>PlantBalance.At(q.Trial.Delivered,m.Id)/m.Rate).FirstOrDefault();
            if(n!=null&&n.Id!=lineUi.Product&&PlantBalance.At(q.Trial.Delivered,n.Id)<n.Rate*.999)
                return World.Name(n.Id)+" 工序产量偏低，可升级或外接";
            int raw=q.Trial.Lost.OrderByDescending(e=>e.Value).Select(e=>e.Key).FirstOrDefault();
            return raw>0?"常等 "+World.Name(raw)+"，检查进料或分拣":"预计不足，可升级分拣器或多选外接料";
        }
        void Summary(double goal){
            var r=lineUi.Displayed.Pick;
            int total=r.Units.Values.Sum(x=>x.Count);
            var delivery=DisplayedDelivery(r);
            double full=r.Trial.Rate[lineUi.Product];
            double rate=delivery==null?full:delivery.Rate;
            bool slow=delivery==null?rate+.01<lineUi.PreviewModel.PerMinute:!delivery.Met;
            bool queued=deliveryPreview!=null&&deliveryPreview.Pick==r;
            string caption=queued?"按需试算 / 分":
                r.SpecialLine||rate>lineUi.PreviewModel.PerMinute+.01?"满载预估 / 分":"预计出货 / 分";
            string quantity=queued&&delivery==null?(deliveryPreview.Ready?"未核实":"计算中…"):Num(Math.Round(rate,2));
            Metric(358,caption,quantity,queued&&delivery==null?Mute:slow?Gold:Teal);
            Metric(507,"占地",Num(r.Area)+" 格",Ice);
            Metric(655,"建造用料",Num(r.Parts)+" 件",Ice);
            Label(body,"总功率",803,509,56,23,12,Mute);
            ButtonAt(body,"配电方案",861,508,78,24,()=>OpenPower(r.TotalMW),0,12);
            Label(body,Num(r.TotalMW)+" MW",803,531,141,30,16,Ice,TextAnchor.MiddleLeft,true);
            Metric(951,"折算原矿 / 分",Num(r.Raw),Teal);
            string note=Comparison(r,goal);
            Label(body,FacilityPower(r),358,559,404,22,12,Blue);
            Label(body,note,358,581,404,24,12,Mute);
            bool limited=World.Playing&&!World.Fits(r.LargestPage);
            string reason=SelectionReason(r,goal);
            string feedTip=delivery==null?"带头标记为每分钟需求":"满供 "+Num(Math.Round(full,2))+" / 分  ·  带头标注为需求量";
            string tip=limited?"本档上限 "+World.Limit+" 件，可多选外接料":
                rate<=0?"模拟结束时还未出货，可外接中间品":
                slow?ShortStep(r):
                r.Constraints.Count>0?r.Constraints[0]:reason!=""?reason:r.BeltCopies?"各页单独供料，全部建成后达到总目标":r.Modular?"最大 "+r.LargestPage+" 件 / 张，按同星塔间足额供货估算":r.Reuse.Count>0?"回用 "+RatesText(r.Reuse)+"/分，留意下游堵塞":r.FeedPilers>0?"同料满带集装合流，分给下游工序":r.Pilers>0?"集装需连续进料，未提高单机产量":r.Splitters>0?"两路合计，单路堵塞时另一侧可接走":r.Drug>0?World.Name(r.Drug)+" · "+sprayNames[planner.Spray]:r.Docks>0?"塔内供需已设，需对端供货和运输工具":r.FeedSplitters>0&&total>=60?"多级分流可能等料，建成后请验收":r.Linked>0?"机间直连 "+r.Linked+" 处":r.Paired>0?"双排共用进料带":feedTip;
            if(!limited&&queued&&delivery==null)
                tip=deliveryPreview.Ready?"按需试算失败，请核对实际到带量":"正在按各入口需求试算 6 小时";
            else if(!limited&&delivery!=null){
                if(slow)tip=delivery.SideBlocked?"副产物积压，请检查出料口":
                    delivery.Missing>0?World.Name(delivery.Stage)+" 缺 "+World.Name(delivery.Missing)+"，请核对实供":"按需试算未达标，请核对进料与出货";
            }
            Right(body,tip,766,563,322,39,12,limited||slow||r.Constraints.Count>0?Gold:Blue);
        }
    }
}
