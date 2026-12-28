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
            bool shopArms=MallGoals&&items==Stock.Arms&&Target!=null&&Target.Inventory;
            bool onlyPile=shopArms&&workspace.OnlyPile;
            if(onlyPile)caption="仅集装分拣器";
            else if(shopArms&&pick==items.Length&&actual==0)caption="集装（可混用）";
            string detail="";
            if(shopArms&&actual<0&&shopResult!=null&&shopResult.Layout==sheets&&sheets!=null){
                var bill=sheets.Layouts.Bill;
                var used=items.Where(id=>bill.ContainsKey(id)&&bill[id]>0).ToArray();
                caption=string.Join(" + ",used.Reverse().Select(id=>World.Name(id).Replace("分拣器","")).ToArray());
                if(pick==0)caption=automatic+" · "+caption;
                detail=string.Join("，",used.Select(id=>World.Name(id)+" "+bill[id]+" 个").ToArray());
                if(pick>0&&used.Contains(GameIds.PileSorter))detail+="。往传送带放料用"+World.Name(used.First(id=>id!=GameIds.PileSorter))+"，减少等料";
            }
            var selector=Selector(body,110,y,210,height,caption,delegate{
                var choices=new List<MenuEntry>{new MenuEntry(automatic,()=>apply(0),pick==0)};
                for(int i=0;i<items.Length;i++){
                    int id=items[i],level=i+1;bool ok=World.Item(id);
                    string stock=MallGoals&&World.Playing?"有 "+CompactRate(World.Have(id)):"";
                    if(shopArms&&id==GameIds.PileSorter){
                        choices.Add(new MenuEntry("集装（出料可混用）",ok?(Action)delegate{workspace.OnlyPile=false;apply(level);}:null,
                            pick==level&&!onlyPile,id,ok?stock:"未解锁"));
                        choices.Add(new MenuEntry("仅集装分拣器",ok?(Action)delegate{workspace.OnlyPile=true;apply(level);}:null,
                            onlyPile,id,ok?"等料较久":"未解锁"));
                        continue;
                    }
                    choices.Add(new MenuEntry(World.Name(id),ok?(Action)(()=>apply(level)):null,pick==level,id,ok?stock:"未解锁"));
                }
                return choices;
            },pick>0?items[pick-1]:Math.Max(0,actual),MallGoals?266:208);
            if(detail!="")HintOn(selector,detail);
        }
        static readonly string[] PowerModes={"自动","仅电塔","卫星优先","仅卫星"};
        static readonly string[] PowerDetails={
            "按科技和背包搭配供电设备",
            "只用电力感应塔，不消耗卫星配电站",
            "优先布置卫星配电站，用电塔补空隙",
            "只用卫星配电站，空间不足时提示换方案"
        };
        // Which poles the plan uses and how many, next to the other equipment.
        void PowerRow(float y,float h,bool shop=false){
            Label(body,"供电",36,y,72,h,13,Ice);
            int selected=shop?workspace.ShopGrid:lineUi.CalcGrid;
            string caption=PowerModes[selected],detail=PowerDetails[selected];
            var plan=shop?(shopResult==null?null:sheets):HasLayout&&lineUi.Displayed.Complete?lineUi.Displayed.Pick:null;
            if(plan!=null){
                var bill=plan.Layouts.Bill;
                int poles,stations;
                bill.TryGetValue(GameIds.TeslaTower,out poles);bill.TryGetValue(GameIds.SatelliteSubstation,out stations);
                if(poles>0&&stations>0){
                    caption+=" · 塔 "+poles+" 星 "+stations;
                    detail+="。电力感应塔 "+poles+" 座，卫星配电站 "+stations+" 座";
                }else caption+=poles>0?" · 电塔 "+poles+" 座":stations>0?" · 配电站 "+stations+" 座":"";
                foreach(var use in new[]{new{Id=GameIds.TeslaTower,Count=poles},new{Id=GameIds.SatelliteSubstation,Count=stations}})
                    if(World.Playing&&use.Count>World.Have(use.Id))detail+="。背包里的"+World.Name(use.Id)+"还差 "+(use.Count-World.Have(use.Id))+" 座";
                detail+="。整张图最多耗电 "+Num(plan.TotalMW)+" MW";
            }
            HintOn(Selector(body,110,y,210,h,caption,delegate{
                var entries=new List<MenuEntry>();
                for(int i=0;i<PowerModes.Length;i++){
                    int k=i,id=k==0?0:k==1?GameIds.TeslaTower:GameIds.SatelliteSubstation;
                    bool open=id==0||World.Item(id);
                    entries.Add(new MenuEntry(PowerModes[k],open?(Action)delegate{
                        if(shop){workspace.ShopGrid=k;SettingsChanged();}
                        else{lineUi.CalcGrid=k;Schedule();}
                    }:null,k==selected,id,!open?"未解锁":id>0&&World.Playing?"有 "+World.Have(id):""));
                }
                return entries;
            },0,234),detail);
        }
        void BenchControls(Plan theoretical){
            var card=Border(body,20,66,316,597,Panel,NoEdge,8);
            if(showWeights){
                ButtonAt(card,"返回补产目标",9,44,110,28,delegate{editingWeights=showWeights=false;Dirty();},5,13);
                WeightControls();return;
            }
            var choose=Round(card,12,12,290,50,C(0x203650,.5f),6);
            ActionOn(choose,delegate{OpenProducts();});
            Icon(choose,lineUi.Product,8,5,40);
            Title(choose,World.Name(lineUi.Product),54,0,168,50,16);
            Right(choose,"更换",226,0,52,50,13,Blue);
            Label(body,"目标产量",36,137,130,29,13,Ice);
            Options(body,196,170,124,39,new[]{"件/分","件/秒"},lineUi.Seconds?1:0,delegate(int i){if(lineUi.Seconds!=(i==1)){ToggleUnit();Schedule();}},13);
            Title(body,"设备等级",36,226,83,26,14);
            HintOn(ButtonAt(body,"偏好 · "+WeightTitle,119,226,112,26,OpenWeights,5,12),"优先省地、省电、省原矿，还是好施工");
            if(lineUi.CalcBelt!=0||lineUi.CalcArm!=0||planner.ByType.Count!=0||planner.ByProduct.Count!=0)
                ButtonAt(body,"全部自动",237,226,83,26,delegate{
                lineUi.CalcBelt=lineUi.CalcArm=0;planner.ByType.Clear();planner.ByProduct.Clear();planner.Tier=4;Schedule();
            },5,12);
            var families=WorkTypes.Where(type=>theoretical.Steps.Values.Any(l=>l.Formula.Type==type)).ToList();
            float gap=Math.Min(39,262f/(families.Count+3)),y=258;
            float h=Math.Min(31,gap-3);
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
            PowerRow(y,h);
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
            if(planner.Spray==0)return;
            if(planner.Spray==1&&!speedOnly)
                HintOn(ButtonAt(body,autoSpray.Value?"按需喷涂":"全部喷涂",36,sy+39,67,31,()=>{autoSpray.Value=!autoSpray.Value;Schedule();},0,12),
                    autoSpray.Value?"只喷划算的工序。点击改成每道工序都喷。":"每道工序都喷。点击改成只喷划算的工序。");
            else Label(body,"效果",36,sy+39,66,31,13,Ice);
            ChoiceList(body,110,sy+39,210,31,new[]{"额外产出","生产加速"},planner.Spray-1,delegate(int k){
                if(k==0&&speedOnly){Alert("这个循环配方不能用额外产出，可以选生产加速");return;}
                int grade=lineUi.CalcGrade;
                if(!World.Item(GameIds.Proliferator(grade)))grade=Enumerable.Range(1,3).LastOrDefault(g=>World.Item(GameIds.Proliferator(g)));
                if(grade==0){Alert("增产剂尚未解锁");return;}
                ApplyGrade(grade);planner.Spray=k+1;Schedule();
            });
            if(HasLayout&&lineUi.Displayed.Pick.Drug>0){
                var p=lineUi.Displayed.Pick;
                Icon(body,p.Drug,36,622,26);
                HintOn(ButtonAt(body,"增产剂自喷",66,620,87,31,delegate{lineUi.CoatFeed=!lineUi.CoatFeed;Schedule();},lineUi.CoatFeed?1:0,12),
                    "多放 1 台喷涂机，先给增产剂自己喷一遍，同样的瓶数能多喷一些");
                HintOn(Label(body,"每分钟 "+(lineUi.CoatFeed?p.Bottles:p.PlainBottles).ToString("0.##")+" 瓶",163,618,165,35,12,Mute).rectTransform,
                    (p.TowerIn?"增产剂从物流塔进":p.HasMixedPorts?"增产剂按图上标记送":"增产剂从"+p.DrugInlet+"进")+
                    (lineUi.CoatFeed?"    ·    不自喷每分钟要 "+p.PlainBottles.ToString("0.##")+" 瓶":""));
            }else{
                Label(body,speedOnly?"这个循环配方只能用生产加速，额外产出不起作用。":HasLayout&&lineUi.Displayed.Complete?"这份方案不用喷涂。":"",36,618,286,35,12,Ghost);
            }
        }
        void ResetControls(){
            workspace.Site=0;
            if(AtWorkspace){
                workspace.Feed=SupplyPreset.Auto;workspace.ChangeSettings();
                foreach(var row in workspace.Targets)row.ClearPorts();
            }
            preset.Value=0;editingWeights=false;referenceMetrics=null;autoSpray.Value=true;
            desk.Inside.Clear();desk.Before=null;lineUi.RouteTab=0;lineUi.RouteScale=1;
            lineUi.Folded.Clear();Top("route");Defaults();lineUi.CoatFeed=false;lineUi.StationMode=lineUi.DockSide=lineUi.DockStack=lineUi.LoopRecipe=lineUi.SiteW=lineUi.SiteH=lineUi.FormMode=0;
            lineUi.Fractionate=false;
            lineUi.RecipeTreeMode=lineUi.HighFirst=lineUi.WideRoute=false;
            Top("entries");ResetPlanTabs();
            lineUi.Trades.Clear();lineUi.ReverseLine=lineUi.LikeHistory=false;lineUi.ClosedLine=true;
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
            LatitudeSelector(body,354,13,176,33);
            ChoiceList(body,538,13,152,33,new[]{"常规默认","优先稀有矿","省电省地"},(int)planner.Preference,k=>{
                lineUi.LastSources.Clear();planner.Preference=(RoutePreference)k;
                planner.Choices.Remove(id);manualLoop=0;Schedule();
            },"路线  ");
            var fs=planner.Recipes[id];
            int pin=manualLoop!=0?manualLoop:planner.ChosenRecipe(id);
            var ids=fs.Select(f=>f.Id).Concat(planner.LoopRecipesFor(id).Select(f=>f.Id)).ToList();
            if(id==GameIds.Deuterium)ids.Add(115);
            if(ids.Count<2)return;
            Selector(body,698,13,200,33,pin==0?"自动配方":World.RecipeName(pin),delegate{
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
            int times=lineUi.Displayed.Repeat;
            int local=plan.Supply.Count(p=>Local(p.Key).Covers(p.Value*times));
            string name=lineUi.Fractionate?"分馏":World.RecipeName(stage.Formula.Id);
            if(AtWorkspace&&workspace.HasPair&&lineUi.WideRoute&&lineUi.RouteTab==0)name="产线 · "+name;
            // The list of inlets is on the page. Only say what it does not.
            string note=times>1?"数量按一张图算，共要 "+times+" 张":plan.Seed.Count>0?"首次要放入"+string.Join("、",plan.Seed.Keys.Select(World.Name).ToArray())+"，启动回流":
                local>0?"本星供料 "+local+" 种，需接入物流":"";
            if(note!="")Label(body,name+"  ·  "+note,906,10,WorkWidth-1154,39,13,Blue);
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
            BackKey();
            Tile(body,20,56,WorkWidth-40,1,LineC);
            if(desk.Return==null&&Target==null){
                Title(body,"生产规划",114,8,180,42,23);
                ProductionControls(null);
                Center(body,"先选要生产的东西",354,130,WorkWidth-380,40,21,Ice,true);
                Center(body,"会自动算好设备、原料和占地，画出可以直接建造的蓝图",354,170,WorkWidth-380,30,13,Mute);
                StarterCards(body,354,226,WorkWidth-380);
                ButtonAt(body,"添加物品",354+(WorkWidth-380)/2-88,490,176,42,()=>OpenProducts(),0,14);
                return;
            }
            Selector(body,WorkWidth-230,13,105,33,"更多",delegate{
                var entries=new List<MenuEntry>();
                if(HasLayout&&lineUi.Displayed.Complete){
                    if(World.Playing)entries.Add(new MenuEntry("查看布局",()=>UseLive(false)));
                    if(World.Playing)entries.Add(new MenuEntry("按现在的背包重算",PlanAfresh));
                }
                if(lineUi.Product>0&&planner.Recipes.ContainsKey(lineUi.Product))entries.Add(new MenuEntry("配方结构图",()=>OpenStructure(lineUi.Product)));
                entries.Add(new MenuEntry("发电阵列",()=>OpenPower(200)));
                entries.Add(new MenuEntry("恢复默认",ResetControls));
                return entries;
            },0,164);
            if(desk.Return==null){
                Title(body,"生产规划",114,8,137,42,23);
                HintOn(ButtonAt(body,"查找",262,13,74,33,()=>FindItem(lineUi.Product),0,13),"看"+World.Name(lineUi.Product)+"哪里有货、哪里在生产");
            }
            else{
                Title(body,"补产",114,8,68,42,23);
                bool canConnect=FeederReady();
                HintOn(ButtonAt(body,"接回主线",190,13,92,33,canConnect?(Action)(()=>desk.Return(true)):null,canConnect?0:4,13),
                    "先保存或建好这张图，再回主线。主线会把"+World.Name(lineUi.Product)+"改成外供，两张图用传送带或物流塔接起来。");
            }
            double goal;
            bool valid=Goal(out goal);
            var theoretical=CurrentPlan(valid?goal:1);
            RouteOptions();RecipeNote(theoretical);
            if(desk.Return==null)ProductionControls(theoretical);else BenchControls(theoretical);
            RecipeTree(theoretical);
            if(lineUi.WideRoute&&lineUi.RouteTab==0)return;
            var tabs=AtWorkspace&&workspace.HasPair?new[]{"产线 · 图纸预览","物流与布局"}:new[]{"图纸预览","物流与布局"};
            TabStrip(body,354,65,737,37,tabs,(int)lineUi.Tab,k=>{
                lineUi.Tab=(PlanTab)k;lineUi.Detail=LogisticsDetail.None;
                Dirty();
            });

            bool done=HasLayout&&lineUi.Displayed.Complete;
            const int h=484;
            if(lineUi.Tab==PlanTab.Preview)PreviewPanel(theoretical,valid,goal);
            else{
                var panel=Border(body,354,112,737,h,Panel,NoEdge,8);
                LogisticsPanel(panel,h,done);
            }
            WorkbenchActions(done);
        }
        void WorkbenchActions(bool done){
            string status="",note="";
            bool warn=false;
            var pick=done?lineUi.Displayed.Pick:null;
            int times=done&&desk.Return==null?lineUi.Displayed.Repeat:1;
            // Copies that stand already, maybe on another planet, are not built again.
            int sheetsAll=done?times*pick.Layouts.Pages.Count:1,stand=done?SheetsBuilt(times,pick.Layouts.Pages.Count,lineUi.Product,lineUi.PreviewModel.PerMinute):0;
            if(done){
                var pages=pick.Layouts.Pages;
                string reaches=ReachText(pages);
                note=(reaches==""?"":reaches+"  ·  ")+(pages.Count>1?"最多要":"要")+BlueprintTech.Label(pick.LargestPage);
            }else if(!HasLayout&&lineUi.Invalid!=""&&lineUi.Tab!=PlanTab.Preview){status="没有排出图纸，原因见「图纸预览」";warn=true;}
            if(desk.Return!=null){
                note=desk.Split;
                if(done&&!FeederReady()){status="还不能接回主线";note="补产图要达到 "+Num(desk.Minimum)+" 件 / 分，并且不超过蓝图上限";warn=true;}
            }
            if(lineUi.FocusItem!=0&&lineUi.Tab==PlanTab.Preview)
                ButtonAt(body,World.Name(lineUi.FocusItem)+"已高亮  ·  点击取消",358,621,300,33,()=>FocusRoute(0),1,13);
            else{
                if(done&&status=="")BuildStatus(pick,358,614,316,stand>=sheetsAll?times:(sheetsAll-stand+pick.Layouts.Pages.Count-1)/pick.Layouts.Pages.Count);
                else Label(body,status,358,614,320,24,14,warn?Gold:Ice);
                var tip=Label(body,note,358,638,320,20,12,Ghost);
                if(done&&desk.Return==null)HintOn(tip.rectTransform,"按最大的一张 "+pick.LargestPage+" 件计算。批量建造 Lv.1 最多 150 件，Lv.2 300 件，Lv.3 900 件，Lv.4 3600 件，Lv.5 不限。");
            }
            if(done){
                if(World.Playing&&desk.Return==null)HintOn(ButtonAt(body,"自己选位置",797,617,96,42,()=>UseLive(false,true,true),0,14),HandTip);
                ButtonAt(body,desk.Return!=null?"保存补产图":"保存蓝图",685,617,104,42,SaveLive,0,14);
            }
            string mainText=HasLayout&&!done?"计算中…":!World.Playing?"建造预览":times<2?"建造":
                stand>=sheetsAll?"再建一套":stand>0?"建剩下的 "+(sheetsAll-stand)+" 张":"建造 "+sheetsAll+" 张";
            bool choose=done&&World.Playing&&desk.Return==null&&SiteBlock(pick.LargestPage)=="";
            var main=BuildButtons(901,617,mainText,done?(Action)(()=>UseLive(false,true)):null,choose?(Action)(()=>UseLive(false,true,false,true)):null,15);
            if(times>1&&World.Playing)HintOn(main,"依次找空地全部建好。这颗星球放不下的，到别的星球打开同一份规划再点一次，会接着建");
        }
        // A very large order takes a minute or more. Show that it still runs.
        UnityEngine.UI.Text waitLine;
        string WaitText(){
            int seconds=(int)(Time.unscaledTime-lineUi.RunAfter);
            return seconds<5?"":"已经算了 "+seconds+" 秒，产量越大、工序越多，算得越久";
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
                else if(lineUi.Invalid=="")waitLine=Label(map,WaitText(),36,155,664,32,13,Mute,TextAnchor.MiddleCenter);
                if(valid&&lineUi.Invalid!=""&&WorkspaceIssue()==""){
                    // Without belts or sorters no other target or supply helps.
                    string first=ResearchFirst(lineUi.Product);
                    var lower=first!=""?null:NextZone(lineUi.Invalid);
                    int suggest=first!=""||lineUi.Displayed==null?0:lineUi.Displayed.Suggest;
                    var goods=new CraftPlan(planner,theoretical,lineUi.Product).Materials.Where(e=>e.Editable&&e.Made).Select(e=>e.Item).ToList();
                    var f=planner.Get(lineUi.Product);
                    var ways=new List<KeyValuePair<string,Action>>();var hints=new List<string>();
                    Action<string,string,Action> way=(name,hint,act)=>{ways.Add(new KeyValuePair<string,Action>(name,act));hints.Add(hint);};
                    // Around the equator is the most room, so do not try zone by zone.
                    if(lower!=null&&suggest!=0)lower=Latitude.Zones(GridSegments())[0];
                    // A whole line has no place. Never let goods into towers
                    // behind the player's back.
                    if(suggest!=0&&CanOpenLine())way("允许半成品进塔","大单分段做，各段靠物流塔互相送料，别的工厂也能取走",OpenLine);
                    if(lower!=null)way("改按 "+lower.Name+" 出图","",()=>ChooseSite(lower.Index+1));
                    if(suggest>0&&goods.Contains(suggest))way("外接「"+World.Name(suggest)+"」","这一样从外面送进来，图里不再做",delegate{
                        RememberFeeds();planner.SetImport(suggest,true,desk.Inside);Schedule();
                    });
                    else if(first==""&&f!=null&&f.In.Any(goods.Contains))way("直接用现成的零件","把这个配方要的零件全部改成外供，只做最后一道工序",delegate{
                        RememberFeeds();
                        foreach(int k in f.In)if(goods.Contains(k)){
                            planner.SetImport(k,true,desk.Inside);
                        }
                        Schedule();
                    });
                    Center(map,first!=""?first:suggest!=0?"选一种办法，或者在右边把一部分材料改成外供":lower!=null?"换个纬度，或者在右边把一部分材料改成外供":"在右边把一部分材料改成外供，或者把目标调低再试",36,155,664,32,13,Mute);
                    for(int k=0;k<ways.Count;k++)
                        HintOn(ButtonAt(map,ways[k].Key,(737-216*ways.Count+16)/2+216*k,199,200,38,ways[k].Value,k==0?2:0,14),hints[k]);
                    if(theoretical.Steps.ContainsKey(lineUi.Product))
                        Label(body,"按目标产量，"+World.Name(lineUi.Product)+"要用 "+Num(theoretical.Steps[lineUi.Product].Count)+" 台"+World.Name(theoretical.Steps[lineUi.Product].Machine.Id)+"，整条线一共 "+Num(theoretical.Machines)+" 台",362,518,695,40,13,Mute);
                }
            }
        }
        bool CanOpenLine(){
            return lineUi.ClosedLine&&!lineUi.BeltOnly&&(World.Item(GameIds.PLS)||World.Item(GameIds.ILS));
        }
        void OpenLine(){lineUi.ClosedLine=false;Schedule();}
        int modulePage;
        static string OutletNote(ChainSheets set){
            int lanes=set.Discharge.Count;
            string where=set.Docks>0&&set.TowerOut?"进塔 ":"出货 ";
            if(set.Pilers>0)return lanes<set.RawOutlets?set.RawOutlets+" 条带集装成 "+lanes+" 条":where+lanes+" 条带，集装";
            return set.Splitters>0&&lanes>set.RawOutlets?"分成 "+lanes+" 条带出货":where+lanes+" 条带";
        }
        static string More(int diff,string unit){
            return diff==0?"不变":(diff>0?"多 ":"少 ")+Math.Abs(diff)+" "+unit;
        }
        // Separate sheets need room between them. Their sizes leave that out.
        static string AreaChange(ChainSheets now,ChainSheets other){
            return (other.Level.Count>now.Level.Count?"不算间隔":"含间隔")+"占地"+More(other.Area-now.Area,"格");
        }
        static string PageSwitchHint(ChainSheets now,ChainSheets other){
            return "换成 "+other.Level.Count+" 张，"+AreaChange(now,other);
        }
        void DrawLine(RectTransform map,int height){
            var set=lineUi.Displayed.Pick;var layout=set.Layouts;
            int pageIndex=set.Modular?Math.Min(modulePage,layout.Pages.Count-1):0;
            var bp=layout.Pages[pageIndex];var row=layout.Strips[pageIndex];
            int product=set.Modular?bp.icon0:lineUi.Product;
            bool delivery=SupplyPreview();
            Icon(map,product,12,5,30);Title(map,World.Name(product),50,4,149,34,14);
            int sizeWidth=delivery?204:set.Modular?112:246;
            // The totals below already cover a plan that is one blueprint.
            bool part=bp.buildings.Length!=set.Parts;
            Label(map,bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",205,part?2:10,sizeWidth,20,12,Mute);
            if(part)Label(map,"这张 "+bp.buildings.Length+" 件",205,19,sizeWidth,20,12,Mute);
            if(set.Modular){
                var other=lineUi.Displayed.AlternativePages;
                if(other!=null){
                    string title=other.ReducedPages?(other.Level.Count==1?"换成整张图":"合成 "+other.Level.Count+" 张"):"分成 "+other.Level.Count+" 张";
                    HintOn(ButtonAt(map,title,322,6,101,29,SwitchPreviewPages,0,13),PageSwitchHint(set,other));
                }
                // The number of towers stands below the drawing.
                bool single=layout.Pages.Count==1;
                if(single)Right(map,set.BeltCopies?"一次放下，分路进料":"一次放下",487,5,149,31,13,Mute);
                else Pager(map,pageIndex,layout.Pages.Count,535,4,185,k=>{modulePage=k;Dirty();});
                ButtonAt(map,"放大查看",single?644:429,6,78,29,lineUi.Displayed.Complete?(Action)(()=>OpenLarge(bp)):null,lineUi.Displayed.Complete?0:4,13);
            }else{
                string ports=set.Docks>0&&!(set.TowerOut&&set.Pilers>0)?
                    set.Docks+" 座"+(lineUi.Displayed.Equipment.Dock==1?"行星塔":"星际塔"):OutletNote(set);
                if(lineUi.Displayed.AlternativePages!=null)
                    HintOn(ButtonAt(map,"分成 "+lineUi.Displayed.AlternativePages.Level.Count+" 张",426,6,110,29,SwitchPreviewPages,0,13),PageSwitchHint(set,lineUi.Displayed.AlternativePages));
                else Right(map,ports,delivery?414:462,5,delivery?124:165,31,13,Mute);
                if(delivery)HintOn(ButtonAt(map,"实供试算",550,6,85,29,OpenSupplyCheck,0,13),"填入实际能送到的原料，看产量会变成多少");
                ButtonAt(map,"放大编辑",644,6,78,29,lineUi.Displayed.Complete?(Action)(()=>OpenLarge(bp)):null,lineUi.Displayed.Complete?0:4,13);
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
                Label(map,"进料 / 分",16,49,130,26,12,Mute);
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
            // Only name what the drawing holds.
            Func<string,int,string> tally=(name,n)=>n>0?name+" × "+n:"";
            Func<string[],string> join=words=>string.Join("  ·  ",words.Where(t=>t!="").ToArray());
            string grid=join(new[]{tally("卫星配电站",set.BillCount(GameIds.SatelliteSubstation)),tally("电力感应塔",set.BillCount(GameIds.TeslaTower))});
            int footWidth=lineUi.Displayed.AlternativePages==null?515:401;
            if(set.ReducedPages && set.Single)Label(map,join(new[]{"线内直连",tally("物流塔",set.Docks),grid}),16,height-35,394,31,12,Mute);
            else if(set.Modular)Label(map,join(new[]{"全套 "+set.Layouts.Pages.Count+" 张",set.BeltCopies?"每张独立进出料":tally("物流塔",set.Docks),grid}),16,height-35,footWidth,31,12,Mute);
            else if(list)Label(map,join(new[]{tally("四向分流器",set.FeedSplitters),tally("自动集装机",set.FeedPilers),grid}),16,height-35,footWidth,31,12,Mute);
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
            string detail=!list?grid:set.Inlet+"进料，"+set.Outlet+"出货";
            var alt=lineUi.Displayed.AlternativePages;
            if(alt!=null)detail=(alt.ReducedPages?"合成 ":"分成 ")+alt.Level.Count+" 张，"+AreaChange(set,alt)+"，用料"+More(alt.Parts-set.Parts,"件");
            else if(labs.Length>0){
                int bases=labs.Count(b=>b.localOffset_z==0);
                int levels=1+(int)(labs.Max(b=>b.localOffset_z)/3);
                detail="研究站 "+labs.Length+" 台"+(levels==1?" · 平铺":" / "+bases+" 组 · 最高 "+levels+" 层");
            }
            Right(map,detail,alt==null?524:421,height-35,alt==null?196:299,31,12,Mute);
        }
        RectTransform Metric(int place,string title,string value,Color color){
            var tile=Round(body,354+149*place,506,141,56,Panel,7);
            Label(tile,title,11,5,122,19,12,Mute);
            Label(tile,value,11,24,126,28,17,color,TextAnchor.MiddleLeft,true);
            return tile;
        }

        string ShortStep(ChainSheets q){
            if(q.Trial.LateRate>q.Trial.Rate[lineUi.Product]+.01)return "产线比较长，铺满料要一会儿，第 60 分钟时约 "+Num(Math.Round(q.Trial.LateRate,2))+" / 分";
            if(lineUi.PreviewModel==null||lineUi.PreviewModel.Chain==null)return "达不到目标，可以换快一级的传送带，或者开启集装";
            var n=lineUi.PreviewModel.Chain.Steps.Where(m=>m.Rate>0&&m.Recipe!=null).OrderBy(m=>PlantBalance.At(q.Trial.Delivered,m.Id)/m.Rate).FirstOrDefault();
            if(n!=null&&n.Id!=lineUi.Product&&PlantBalance.At(q.Trial.Delivered,n.Id)<n.Rate*.999)
                return World.Name(n.Id)+"做得不够快，可以升级设备或改成外供";
            int raw=q.Trial.Lost.OrderByDescending(e=>e.Value).Select(e=>e.Key).FirstOrDefault();
            return raw>0?"经常缺"+World.Name(raw)+"，可以换快一级的传送带或分拣器":"达不到目标，可以升级分拣器，或者多外供几种材料";
        }
        void Summary(double goal){
            var r=lineUi.Displayed.Pick;
            int total=r.Units.Values.Sum(x=>x.Count);
            var delivery=DisplayedDelivery(r);
            double full=r.Trial.Rate[lineUi.Product];
            double rate=delivery==null?full:delivery.Rate;
            bool slow=delivery==null?rate+.01<lineUi.PreviewModel.PerMinute:!delivery.Met;
            bool queued=deliveryPreview!=null&&deliveryPreview.Pick==r;
            string quantity=queued&&delivery==null?(deliveryPreview.Ready?"未核实":"计算中…"):Num(Math.Round(rate,2));
            int times=lineUi.Displayed.Repeat;
            // The same sheet several times over: all figures are for one.
            Func<string,double,string,string> all=(hint,one,unit)=>times<2?hint:(hint==""?"":hint+"    ·    ")+times+" 张合计 "+Num(Math.Round(one*times,2))+unit;
            Func<string,string,string> each=(whole,sheet)=>times<2?whole:sheet;
            HintOn(Metric(0,each("预计产量 / 分","每张产量 / 分"),quantity,queued&&delivery==null?Mute:slow?Gold:Teal),
                all(queued?"按各入口的需求量供料，模拟 6 小时后的稳定产量":"按原料供足、设备满负荷估算",rate," / 分"));
            HintOn(Metric(1,each("占地","每张占地"),Num(r.Area)+" 格",Ice),all("",r.Area," 格"));
            HintOn(Metric(2,each("建造用料","每张用料"),Num(r.Parts)+" 件",Ice),all("",r.Parts," 件"));
            var power=Metric(3,each("总功率","每张功率"),Num(r.TotalMW)+" MW",Ice);
            HintOn(power,all(FacilityPower(r,false),r.TotalMW," MW"));
            ButtonAt(power,"配电方案",68,4,66,21,()=>OpenPower(r.TotalMW*times),0,12);
            HintOn(Metric(4,each("消耗原矿 / 分","每张原矿 / 分"),Num(r.Raw),Ice),all("全部从原矿做起时，每分钟消耗的矿石总量",r.Raw," / 分"));
            string note=Comparison(r,goal);
            bool limited=World.Playing&&!World.Fits(r.LargestPage);
            string reason=SelectionReason(r,goal);
            string feedTip=delivery==null||Math.Abs(full-rate)<.01?"建好后，传送带起点的数字是每分钟要送的数量":"原料供足时可到 "+Num(Math.Round(full,2))+" / 分";
            string tip=limited?"一张图现在最多放 "+World.Limit+" 件，可以多外供几种材料":
                rate<=0?"模拟到最后还没有出货，可以把一部分零件改成外供":
                slow?ShortStep(r):
                r.Constraints.Count>0?r.Constraints[0]:reason!=""?reason:r.BeltCopies?"每张图各自送料，全部建好才够总目标":r.Modular?"按各张之间的物流塔送得及估算":r.Reuse.Count>0?"每分钟会回用 "+RatesText(r.Reuse)+"，出货别堵住":r.FeedPilers>0?"同种材料先叠起来并成一条带，再分给下游":r.Pilers>0?"集装要一直有料才有效，单台机器的产量不变":r.Splitters>0?"成品分两条带出货，一条堵了另一条还能走":r.Drug>0?World.Name(r.Drug)+" · "+sprayNames[planner.Spray]:r.Docks>0?"塔里的供需已经设好，还要对面供货、放好运输工具":r.FeedSplitters>0&&total>=60?"分料次数比较多，可能有机器等料，建好后看一下「施工验收」":r.Linked>0?"机器直接相连 "+r.Linked+" 处":r.Paired>0?"两排机器共用一条进料带":feedTip;
            if(!limited&&queued&&delivery==null)
                tip=deliveryPreview.Ready?"没算出稳定产量，建好后请看实际产出":"正在模拟 6 小时，看能不能稳定达标";
            else if(!limited&&delivery!=null){
                if(slow)tip=delivery.SideBlocked?"副产物会堆满，记得一直取走":
                    delivery.Missing>0?"做"+World.Name(delivery.Stage)+"时缺"+World.Name(delivery.Missing)+"，请多送一些":"按需要的量送料也达不到目标，可以升级传送带或分拣器";
            }
            // Say whether research or the ground asks for several sheets.
            string cap=World.Playing&&World.Limit>0&&r.Parts*times>World.Limit?BlueprintTech.Label(World.Limit)+" 每张最多 "+World.Limit+" 件":"";
            if(note==""&&cap!=""&&r.Layouts.Pages.Count>1)note=cap+"，所以分成 "+r.Layouts.Pages.Count+" 张，升级后可以少分";
            bool open=times>1&&CanOpenLine();
            if(times>1&&!limited&&!slow){
                int room=SheetsPerPlanet(r.Layouts.Pages[0],SiteZone());
                note=tip;
                int stand=SheetsBuilt(times,r.Layouts.Pages.Count,lineUi.Product,lineUi.PreviewModel.PerMinute);
                // The figure above is what the sheet makes, often a little more.
                tip=(cap!=""?cap:"一张放不下")+"。每张至少 "+Num(Math.Round(lineUi.PreviewModel.PerMinute,2))+" / 分，共要 "+times+" 张"+(stand>0?"，已建 "+stand+" 张":"")+
                    (room<times?"。这个纬度一颗星球只放得下 "+Math.Max(1,room)+" 张":"，这颗星球放得下");
            }
            Label(body,tip,358,566,open?590:729,22,12,limited||slow||r.Constraints.Count>0||times>1?Gold:Mute);
            Label(body,note,358,587,open?590:729,20,12,Ghost);
            if(open)HintOn(ButtonAt(body,"允许半成品进塔",961,570,130,32,OpenLine,0,13),"改成分段做，靠物流塔互相送料，看能不能放进一张图");
        }
    }
}
