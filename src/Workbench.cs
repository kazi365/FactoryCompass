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
            var card=Round(body,20,66,316,553,Panel,13);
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
            float gap=Math.Min(51,210f/(families.Count+2)),y=268;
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
            const float upper=483;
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
                Icon(body,p.Drug,36,578,26);
                var coat=ButtonAt(body,lineUi.CoatFeed?"内置自喷环 ✓":"内置自喷环",66,576,87,31,delegate{lineUi.CoatFeed=!lineUi.CoatFeed;Schedule();},lineUi.CoatFeed?1:0,12);
                HintOn(coat,"在药带入口内置 1 台自喷喷涂机和回环，直接送入未喷增产剂即可自喷。");
                string inlet=p.Docks>0&&lineUi.DockSide!=2?"塔":p.Turned?(lineUi.ReverseLine?"右":"左"):lineUi.ReverseLine?"上":"下";
                Label(body,inlet+"  "+p.PlainBottles.ToString("0.##")+(lineUi.CoatFeed?" → "+p.Bottles.ToString("0.##"):"")+" 瓶/分",159,574,171,35,12,Gold);
            }else{
                Label(body,speedOnly?"该循环只支持生产加速，额外产出不生效。":planner.Spray==0?"选择增产剂等级后，可开启内置自喷环。":"生成药带后，可在此开启内置自喷环。",36,574,286,35,12,Ghost);
            }
        }
        void ResetControls(){
            Defaults();lineUi.CoatFeed=false;lineUi.StationMode=lineUi.DockSide=lineUi.DockStack=lineUi.LoopRecipe=lineUi.SiteW=lineUi.SiteH=lineUi.FormMode=0;
            lineUi.DockWarper=lineUi.Fractionate=false;
            ResetPlanTabs();
            lineUi.Trades.Clear();lineUi.ReverseLine=lineUi.LikeHistory=false;
            lineUi.CalcBelt=lineUi.CalcArm=lineUi.CalcPriority=lineUi.CalcOutlet=lineUi.CalcGrid=lineUi.CalcRouting=0;
            Schedule();
        }
        List<int> SuppliesForLine(){
            var open=new List<int>{lineUi.Product};
            var visited=new HashSet<int>{lineUi.Product};
            for(int i=0;i<open.Count;i++){
                int id=open[i];if(i>0&&planner.External.Contains(id))continue;
                var f=planner.Get(id);if(f==null)continue;
                foreach(int item in f.In)
                    if(item>GameIds.LastRawResource&&planner.Recipes.ContainsKey(item)&&visited.Add(item))open.Add(item);
            }
            return open.Skip(1).ToList();
        }
        int SupplyChips(List<int> goods){
            int count=goods.Count;
            Label(body,"外接原料",356,112,73,32,13,Ice,TextAnchor.MiddleLeft,true);
            ButtonAt(body,"默认原料",1005,112,86,30,delegate{
                planner.External.RemoveWhere(k=>k>GameIds.LastRawResource);
                planner.External.UnionWith(new[]{GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon});
                Schedule();
            },5,12);
            var loops=planner.LoopRecipesFor(lineUi.Product);
            if(count==0||lineUi.LoopRecipe>0||lineUi.Product==GameIds.Deuterium){
                if(lineUi.Product==GameIds.Deuterium){
                    Options(body,444,112,240,30,new[]{"粒子对撞机","分馏塔循环"},lineUi.Fractionate?1:0,k=>{
                        if(k==1&&!World.Item(GameIds.Fractionator)){Alert("分馏塔尚未解锁");return;}
                        lineUi.Fractionate=k==1;lineUi.LoopRecipe=0;Schedule();
                    },12);
                    if(count==0||lineUi.Fractionate){
                        Label(body,lineUi.Fractionate?"氢直供，回流优先":"基础氢直供",694,112,300,30,12,Mute);
                        return 154;
                    }
                }else if(loops.Count>0){
                    var labels=new List<string>{"常规配方"};
                    foreach(var lf in loops)labels.Add(World.RecipeName(lf.Id)+"(循环)");
                    int activeLoop=lineUi.LoopRecipe>0?loops.FindIndex(lf=>lf.Id==lineUi.LoopRecipe)+1:0;
                    Options(body,444,112,Math.Min(420,130*labels.Count),30,labels.ToArray(),activeLoop,k=>{
                        if(k>0&&!World.Known(loops[k-1].Id)){Alert(World.RecipeName(loops[k-1].Id)+" 尚未解锁");return;}
                        if(k>0&&!World.Item(GameIds.Splitter)){Alert("自循环需要解锁四向分流器");return;}
                        lineUi.LoopRecipe=k==0?0:loops[k-1].Id;lineUi.Fractionate=false;Schedule();
                    },12);
                    if(activeLoop>0)Label(body,"优先回流闭环，首启投少量启动料",Math.Min(872,452+130*labels.Count),112,150,30,12,Mute);
                }else Label(body,"已从基础原料开始",444,112,392,32,13,Mute);
                if(lineUi.Product!=GameIds.Deuterium)return 154;
            }
            bool shortcut=loops.Count>0&&lineUi.Product!=GameIds.Deuterium;
            if(shortcut){
                var lf=loops[0];
                ButtonAt(body,World.RecipeName(lf.Id)+" ›",892,112,107,30,delegate{
                    if(!World.Known(lf.Id)){Alert(World.RecipeName(lf.Id)+" 尚未解锁");return;}
                    if(!World.Item(GameIds.Splitter)){Alert("自循环需要解锁四向分流器");return;}
                    lineUi.LoopRecipe=lf.Id;lineUi.Fractionate=false;Schedule();
                },0,12);
            }
            // Reserve the selector at [444,684) or the loop shortcut at [892,999).
            int materialX=lineUi.Product==GameIds.Deuterium?696:433;
            int materialWidth=(shortcut?885:994)-materialX;
            int namedCols=Math.Max(1,materialWidth/90);
            bool compact=count>2*namedCols;
            int cols=compact?Math.Max(1,materialWidth/35):namedCols;
            int pitch=33,rows=count>cols?2:1;
            Grid(body,"materials",materialX,112,materialWidth,pitch*rows,count,cols,pitch,(slot,i,w)=>{
                int id=goods[i];bool use=planner.External.Contains(id);
                int h=pitch-3;
                var r=Round(slot,0,0,w,h,use?C(0x175356):Strip,5);
                Icon(r,id,compact?(w-22)/2:4,(h-22)/2,22);
                if(!compact)Label(r,World.Name(id),28,0,w-32,h,12,use?Teal:Ice,TextAnchor.MiddleCenter,use);
                if(compact||World.Name(id).Length>=5)HintOn(r,World.Name(id)+(use?"   ·   点击改为自制":"   ·   点击改为外接"));
                if(use)Round(r,5,h-3,w-10,2,Teal,1);
                ActionOn(r,delegate{
                    if(!planner.External.Remove(id))planner.External.Add(id);
                    Schedule();
                    if(compact)Alert(World.Name(id)+(planner.External.Contains(id)?" 已改为外接":" 已改为自制"));
                });
            });
            return 121+pitch*rows;
        }
        Plan SpecialTheoretical(double rate){
            if(lineUi.Fractionate&&lineUi.Product==GameIds.Deuterium){
                var a=new Plan();
                double prob=0.01*(planner.Spray>0?1+planner.Acc:1);
                double perUnit=1800*prob;
                var f=new Formula{Id=115,Type=(int)ERecipeType.Fractionate,Ticks=60,In=new[]{GameIds.Hydrogen},Qty=new[]{1},Out=new[]{GameIds.Deuterium},Yield=new[]{1},Productive=false};
                var m=new Machine(GameIds.Fractionator,1,0.72);
                double eq=HasLayout&&lineUi.Displayed.Pick.IsFractionator?lineUi.Displayed.Pick.Units[GameIds.Deuterium].Count:Math.Max(1,Math.Ceiling(rate/Math.Max(1e-6,perUnit)));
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
                    double eq=net.Cycles*lf.Ticks/(3600.0*m.Speed*speed);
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
            Tile(body,20,57,1072,1,LineC);
            double goal;
            bool valid=Goal(out goal);
            var theoretical=SpecialTheoretical(valid?goal:1);
            BenchControls(theoretical);
            TabStrip(body,354,65,737,37,new[]{"图纸预览","物流与布局","配方与物料","方案对比"},(int)lineUi.Tab,k=>{
                lineUi.Tab=(PlanTab)k;lineUi.Detail=LogisticsDetail.None;
                Dirty();
            });

            bool done=HasLayout&&lineUi.Displayed.Complete;
            const int h=440;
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
            Tile(body,355,564,736,1,LineC);
            bool loop=lineUi.Tab==PlanTab.Materials&&lineUi.Materials==MaterialTab.Loop;
            string status;
            if(loop)status="点击「生成蓝图」可直接生成该循环配方的闭环图纸。";
            else if(lineUi.Tab==PlanTab.Preview)
                status="供电  "+PowerModes[lineUi.CalcGrid]+"      线内运输  "+RoutingModes[lineUi.CalcRouting];
            else if(HasLayout)
                status=World.Name(lineUi.Product)+"     预计 "+Num(Math.Round(lineUi.Displayed.Pick.Trial.Rate[lineUi.Product],2))+" 件 / 分";
            else status=lineUi.Invalid!=""?lineUi.Invalid:"等待有效的排布结果";
            Label(body,status,358,573,391,43,13,loop?Blue:Mute);
            bool enabledActions=done&&!loop;
            ButtonAt(body,"保存蓝图",766,575,132,39,enabledActions?(Action)SaveLive:null,enabledActions?1:4,14);
            ButtonAt(body,HasLayout&&!done&&!loop?"优选中…":"查看施工图  →",908,575,183,39,enabledActions?(Action)(()=>UseLive(false)):null,enabledActions?2:4,14);
        }
        void PreviewPanel(Plan theoretical,bool valid,double goal){
            var goods=SuppliesForLine();
            int top=SupplyChips(goods),height=454-top;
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
                    Center(map,"点亮上方已有原料，或降低目标后再试",36,155,664,32,13,Mute);
                    var f=planner.Get(lineUi.Product);
                    if(f!=null&&f.In.Any(k=>goods.Contains(k)&&!planner.External.Contains(k)))
                        ButtonAt(map,"接入现成的配方原料",251,199,232,38,delegate{
                            foreach(int k in f.In)if(goods.Contains(k))planner.External.Add(k);
                            Schedule();
                        },1,14);
                    if(theoretical.Steps.ContainsKey(lineUi.Product))
                        Label(body,"理论需求    "+World.Name(theoretical.Steps[lineUi.Product].Machine.Id)+" × "+Num(theoretical.Steps[lineUi.Product].Count)+"    ·    共 "+Num(theoretical.Machines)+" 台",362,474,695,40,14,Blue);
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
                    Icon(map,id,x,height-32,24);Label(map,Num(Math.Round(row.InputRates[id],1)),x+26,height-35,51,31,12,Ice);
                }
            }
            Right(map,set.Turned?(lineUi.ReverseLine?"下方进料  ·  上方出货":"上方进料  ·  下方出货"):!list?grid:set.Docks>0?(lineUi.DockSide==1?"塔进料  ·  成品留带":lineUi.DockSide==2?"带进料  ·  塔收成品":"需求进料  ·  供应出货"):lineUi.ReverseLine?"右侧进料  ·  左侧出货":set.Drug>0?"下方进药   ·   右侧出货":"左侧进料   ·   右侧出货",539,height-35,181,31,12,set.Drug>0?Gold:Teal);
        }
        void Metric(float left,string title,string value,Color color){
            Label(body,title,left,465,134,23,12,Mute);
            Label(body,value,left,487,141,30,16,color,TextAnchor.MiddleLeft,true);
        }
        void PartsMetric(float left,int[] pool,ChainSheets set,string name){
            var bill=set.Layouts.Bill;
            var matches=pool.Where(bill.ContainsKey).ToArray();
            if(matches.Length==0){Metric(left,name,"—",Mute);return;}
            int id=matches.OrderByDescending(k=>bill[k]).First();
            var c=pool==Stock.Belts?PlanDrawing.BeltColor(id):PlanDrawing.ArmColor(id);
            Label(body,name+"  "+(matches.Length==1?StepNames[Array.IndexOf(pool,id)+1]+" 级":"混用"),left,465,125,23,12,Mute);
            Icon(body,id,left-1,489,26);Label(body,"× "+matches.Sum(k=>bill[k]),left+31,486,94,31,15,c,TextAnchor.MiddleLeft,true);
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
            Label(body,note,358,519,399,39,12,r.Missing>0?Gold:Mute);
            bool limited=World.Playing&&!World.Fits(r.Parts);
            string tip=limited?"本档上限 "+World.Limit+" 件，可多选外接料":
                rate<=0?"模拟结束时还未出货，可外接中间品":
                slow?ShortStep(r):
                r.Constraints.Count>0?r.Constraints[0]:r.Reuse.Count>0?"回用 "+RatesText(r.Reuse)+"/分，留意下游堵塞":r.FeedPilers>0?"同料满带集装合流，分给下游工序":r.Pilers>0?"集装需连续进料，未提高单机产量":r.Splitters>0?"两路合计，单路堵塞时另一侧可接走":r.Drug>0?World.Name(r.Drug)+" · "+sprayNames[planner.Spray]:r.Docks>0?"塔内供需已设，需对端供货和运输工具":r.FeedSplitters>0&&total>=60?"多级分流可能等料，建成后请验收":r.Linked>0?"机间直连 "+r.Linked+" 处":r.Paired>0?"双排共用进料带":"带头标记为每分钟需求";
            Right(body,tip,766,519,322,39,12,limited||slow||r.Constraints.Count>0?Gold:Blue);
        }
    }
}
