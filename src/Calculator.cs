using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {

        readonly string[] matrixNames={"蓝糖","红糖","黄糖","紫糖","绿糖","白糖"};

        readonly string[] sprayNames={"不喷涂","额外产出","生产加速"};
        static string Num(double x) {
            if(x>0 && x<.001) return "<0.001";
            return x.ToString("#,0.###",CultureInfo.InvariantCulture);
        }
        string Amount(double x) { return Num(lineUi.Seconds ? x/60 : x); }
        string Unit { get { return lineUi.Seconds ? "/ 秒" : "/ 分"; } }
        void ToProduct(int id) {
            if(!planner.Recipes.ContainsKey(id)) { Alert("该物品按外接原料处理。"); return; }
            if(desk.Return!=null)desk.Return(false);
            ClearSupplyContext();
            if(id!=lineUi.Product){lineUi.Folded.Clear();Top("route");lineUi.Fractionate=false;lineUi.LoopRecipe=0;}
            ResetPlanTabs();RememberProduct(id);planner.Chain=true;lineUi.Product=id; Top("materials");Top("intakes");ResetLists(); Go(Page.Calc);
        }

        void OpenProducts(string query=""){
            lineUi.ProductFilter=0;productSearch.text=query;Top("products");Go(Page.Products);
        }
        bool MatchesType(int id){
            var item=LDB.items.Select(id);
            bool building=item!=null&&item.CanBuild;
            switch(lineUi.ProductFilter){
                case 1:return Common.Contains(id)||QuickProducts.Contains(id)||RecentProducts().Contains(id);
                case 2:return !building&&id>=GameIds.Water&&id<GameIds.FirstBuilding;
                case 3:return building;
                case 4:return id>=GameIds.BlueMatrix&&id<=GameIds.WhiteMatrix;
                case 5:return World.Item(id)&&planner.Recipes[id].Any(z=>World.Known(z.Id));
                default:return true;
            }
        }
        static readonly int[] QuickProducts={GameIds.Turbine,GameIds.Motor,GameIds.Processor,GameIds.MagneticRing,GameIds.QuantumChip,GameIds.Graphene,GameIds.FrameMaterial,GameIds.OrganicCrystal,GameIds.ProliferatorIII,GameIds.SpaceWarper,GameIds.SmallRocket,GameIds.ILS,GameIds.BeltIII,GameIds.AntimatterRod,GameIds.IronIngot,GameIds.CopperIngot,GameIds.MagneticCoil,GameIds.CircuitBoard};
        void Products() {
            Header("选择产品");
            string query=productSearch.text.Trim();
            var items=planner.Recipes.Keys.Where(id=>query!=""?
                World.Match(World.Name(id)+" "+World.Alias(id)+" "+id,query):MatchesType(id))
                .OrderByDescending(id=>query!=""&&(id.ToString()==query||World.Name(id)==query)).ThenBy(id=>id).ToArray();
            Label(body,items.Length+" / "+planner.Recipes.Count+" 种",225,11,148,37,13,Mute);
            string[] categories=World.Playing?new[]{"全部","常用","材料","建筑","矩阵","已解锁"}:new[]{"全部","常用","材料","建筑","矩阵"};
            Options(body,398,13,586,33,categories,query==""?lineUi.ProductFilter:-1,k=>{
                productSearch.text="";lineUi.ProductFilter=k;Top("products");Dirty();
            },13);
            CompactSearch(productSearch,370,68,61,33);
            for(int i=0;i<6;i++){
                int id=GameIds.BlueMatrix+i;bool on=id==lineUi.Product;
                var chip=Round(body,447+108*i,68,103,33,on?Selected:Strip,5);
                Icon(chip,id,12,5,23);
                Label(chip,matrixNames[i],42,0,59,33,13,on?Teal:Ice);
                ActionOn(chip,()=>ToProduct(id));
            }
            Grid(body,"products",20,113,1072,513,items.Length,8,27,(slot,n,w)=>{
                int id=items[n];bool on=id==lineUi.Product;
                bool locked=World.Playing&&!planner.Recipes[id].Any(f=>World.Known(f.Id));
                var cell=Round(slot,0,0,w,25,on?Selected:RowTone(n/8),4);
                if(on)Tile(cell,0,3,3,19,Teal);
                Icon(cell,id,5,2,21);
                string label=World.Name(id);
                Label(cell,label,28,0,w-30,25,label.Length>=8?12:13,on?Teal:locked?Ghost:Ice,TextAnchor.MiddleLeft,on);
                ActionOn(cell,()=>ToProduct(id));
            });
            if(items.Length==0)Center(body,"没找到产品，可换个名称或清除筛选",20,257,1072,79,14,Mute);
        }
        void ResetLists(){Top("steps");Top("related");Top("supply");}
        void Cycle(int id) {
            var options=planner.Recipes[id]; int i=options.IndexOf(planner.Get(id));
            planner.Choices[id]=(i+1)%options.Count; Schedule();
        }
        void Defaults() {
            ApplyGrade(3);planner.Tier=4; planner.ByType.Clear();planner.ByProduct.Clear(); planner.Spray=0; planner.Chain=true; planner.Choices.Clear(); planner.External.Clear();
            for(int i=GameIds.Water;i<=GameIds.LastRawResource;i++) planner.External.Add(i);
            planner.External.UnionWith(new[]{GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon}); lineUi.Seconds=false; rateField.text="90"; ResetLists();Dirty();
        }
        void ToggleUnit() {
            double n;
            if(Expression.Try(rateField.text,out n)) rateField.text=(lineUi.Seconds?n*60:n/60).ToString("0.############",CultureInfo.InvariantCulture);
            lineUi.Seconds=!lineUi.Seconds; Dirty();
        }

        void PickMachine(int type,int id) {
            lineUi.PickerType=type;lineUi.PickerProduct=id;Go(Page.Machines);
        }
        void Calculator() {
            if(page==Page.Products) {Products();return;}
            if(page==Page.Calc){Workbench();return;}
            if(page!=Page.Machines){StartHome();Dirty();return;}
            double val;
            if(!Expression.Try(rateField.text,out val)||val<=0||val*(lineUi.Seconds?60:1)>1e9) {
                Section("请先设置产量");
                Center(body,"输入大于零的目标产量，或试试 (30 + 15) × 2",32,284,W-64,58,19,Gold);
                ButtonAt(body,"恢复每分钟 90 件",328,365,248,48,delegate{lineUi.Seconds=false;rateField.text="90";Go(Page.Calc);},0,16);
                return;
            }
            var plan=planner.Calculate(lineUi.Product,val*(lineUi.Seconds?60:1));
            MachinePicker(plan);
        }
        void MachinePicker(Plan plan) {
            Section(lineUi.PickerProduct>0?World.Name(lineUi.PickerProduct)+"的生产设备":"同类设备的默认型号");
            Label(body,lineUi.PickerProduct>0?"点击型号，只替换这道工序的设备。":"点击型号，已单独设置的工序会保留原来的设备。",34,95,835,37,16,Mute);
            var lines=plan.Steps.Values.Where(z=>z.Formula.Type==lineUi.PickerType && (lineUi.PickerProduct>0?z.Product==lineUi.PickerProduct:!planner.ByProduct.ContainsKey(z.Product))).ToList();
            var current=planner.GetMachine(lineUi.PickerType,lineUi.PickerProduct);
            Label(body,"型号",51,147,222,35,15,Mute);
            Right(body,"速度",270,147,104,35,15,Mute);
            Right(body,"所需台数",393,147,118,35,15,Mute);
            Right(body,lines.Count>0?"总功率":"单台功率",533,147,143,35,15,Mute);
            Right(body,World.Playing?"背包  /  状态":"状态",692,147,155,35,15,Mute);
            int i=0;
            foreach(var data in planner.Machines[lineUi.PickerType]) {
                Machine machine=data;bool chosen=current.Id==machine.Id;
                var row=Round(body,32,187+i++*73,840,65,chosen?Selected:Panel,10);
                ActionOn(row,delegate{
                    if(lineUi.PickerProduct>0)planner.ByProduct[lineUi.PickerProduct]=machine.Id;
                    else planner.ByType[lineUi.PickerType]=machine.Id;
                    Back();
                });
                Icon(row,machine.Id,13,9,47);
                Label(row,World.Name(machine.Id),73,0,191,65,17,chosen?Teal:Ice,TextAnchor.MiddleLeft,true);
                double units=0,mw=0;
                foreach(var z in lines) {
                    double n=Math.Max(1,Math.Ceiling(z.Equivalent*z.Machine.Speed/machine.Speed-1e-8));
                    units+=n;mw+=n*machine.MW*z.Factor;
                }
                Right(row,"× "+Num(machine.Speed),266,0,76,65,17,Ice);
                Right(row,lines.Count==0?"—":Num(units)+" 台",355,0,124,65,18,Teal,true);
                Right(row,Num(lines.Count==0?machine.MW:mw)+" MW",493,0,151,65,16,Ice);
                Right(row,!World.Item(machine.Id)?(chosen?"已选 · 未解锁":"未解锁 · 试算"):(World.Playing?World.Have(machine.Id)+"  /  ":"")+(chosen?"已选":"选用"),657,0,158,65,16,!World.Item(machine.Id)?Gold:chosen?Teal:Blue);
            }
            Rule();
            Label(body,lines.Count>0?"结果按当前目标和增产剂设置计算。":"当前产线未用到这类设备，可先指定默认型号。",34,516,515,52,15,Mute);
            ButtonAt(body,lineUi.PickerProduct>0?"跟随同类设备":"恢复自动选择",655,518,217,48,delegate{
                if(lineUi.PickerProduct>0)planner.ByProduct.Remove(lineUi.PickerProduct); else planner.ByType.Remove(lineUi.PickerType);
                Back();
            },1,16);
        }
        void MaterialsPanel(RectTransform host,int h,Plan plan,bool valid){
            Options(host,16,12,704,32,new[]{"工序配方","物料与蓝图","增产对比","循环净算"},(int)lineUi.Materials,k=>{
                lineUi.Materials=(MaterialTab)k;
                Dirty();
            },13);
            if(!valid || !plan.Steps.ContainsKey(lineUi.Product)){
                Center(host,"先在左侧填写有效的目标产量",16,170,704,60,14,Gold);
                return;
            }
            var last=plan.Steps[lineUi.Product];
            switch(lineUi.Materials){
                case MaterialTab.Steps: StepTable(host,plan,last);break;
                case MaterialTab.Inputs: MaterialTable(host,plan,last);break;
                case MaterialTab.Spray: SprayPanel(host);break;
                case MaterialTab.Loop: LoopPanel(host,h);break;
            }
        }
        void StepTable(RectTransform host,Plan plan,Line last) {
            int locked=plan.Steps.Values.Count(q=>!World.Item(q.Machine.Id)||!World.Known(q.Formula.Id));
            Title(host,plan.Order.Count+" 道工序",21,52,115,31,16);
            Label(host,"理论用量    "+Num(plan.Machines)+" 台    ·    "+Num(plan.MW)+" MW",140,52,354,31,13,Mute);
            Right(host,plan.Loop?"循环按外接计":locked>0?locked+" 项未解锁":Amount(last.Rate)+" "+Unit,501,52,208,31,14,plan.Loop||locked>0?Gold:Teal);
            Label(host,"产物",28,84,146,27,12,Mute);
            Right(host,"件 "+Unit,167,84,81,27,12,Mute);
            Label(host,"点击设备换型号",267,84,155,27,12,Mute);
            Right(host,"台数",408,84,65,27,12,Mute);
            Center(host,"配方 / 秒",483,84,123,27,12,Mute);
            Center(host,"来源",611,84,73,27,12,Mute);
            Rows(host,"steps",20,112,700,256,plan.Order.Count,32,(r,i)=>{
                int id=plan.Order[i];var line=plan.Steps[id];
                var t=Round(r,0,0,r.sizeDelta.x,30,RowTone(i),5);
                var item=Round(t,0,0,151,30,id==lineUi.Product?Selected:RowTone(i),5);
                ActionOn(item,()=>ToProduct(id));
                Icon(item,id,5,4,22);
                Label(item,World.Name(id),32,0,117,30,13,World.Known(line.Formula.Id)?Ice:Gold);
                Right(t,Amount(line.Rate),151,0,77,30,13,Teal);
                var m=Round(t,239,2,151,26,planner.ByProduct.ContainsKey(id)?Selected:Strip,4);
                bool canPick=planner.Machines.ContainsKey(line.Formula.Type);
                if(canPick)ActionOn(m,()=>PickMachine(line.Formula.Type,id));
                Icon(m,line.Machine.Id,4,3,20);
                Label(m,World.Name(line.Machine.Id)+(canPick?" ›":""),28,0,121,26,12,World.Item(line.Machine.Id)?Ice:Gold);
                Right(t,Num(line.Count),392,0,60,30,13,Ice,true);
                bool isSpecial=lineUi.Fractionate&&id==GameIds.Deuterium||lineUi.LoopRecipe>0&&line.Formula.Id==lineUi.LoopRecipe;
                if(!isSpecial&&planner.Recipes.ContainsKey(id)&&planner.Recipes[id].Count>1)ButtonAt(t,World.RecipeName(line.Formula.Id)+" ›",463,2,123,26,()=>Cycle(id),0,12);
                else Center(t,isSpecial?(lineUi.Fractionate?"分馏循环":World.RecipeName(line.Formula.Id)):Num(line.Formula.Ticks/60.0)+" 秒",463,0,123,30,12,isSpecial?Teal:Mute);
                if(id!=lineUi.Product)ButtonAt(t,"外接",594,2,72,26,delegate{planner.External.Add(id);Schedule();},0,13);
                else Center(t,"目标",594,0,72,30,13,Teal);
            });
            Tile(host,16,379,704,1,LineC);
            Label(host,"同类设备默认型号",20,391,162,32,13,Mute);
            for(int i=0;i<WorkTypes.Length;i++){
                int type=WorkTypes[i];var machine=planner.GetMachine(type);
                if(machine==null)continue;
                var button=ButtonAt(host,WorkFamilies[i]+"  ›",186+i*134,391,126,32,()=>PickMachine(type,0),5,13);
                HintOn(button,World.Name(machine.Id)+"    ·    对比并指定同类设备，保留单独指定的工序");
            }
        }
        void MaterialTable(RectTransform host,Plan plan,Line last){
            var list=plan.Supply.OrderByDescending(p=>p.Value).Select(x=>new { id=x.Key, amount=x.Value, extra=false })
                .Concat(plan.Extra.OrderByDescending(p=>p.Value).Select(x=>new { id=x.Key, amount=x.Value, extra=true })).ToList();
            var matches=catalog.Matches(lineUi.Product);
            Title(host,"原料与副产    "+list.Count,379,54,322,31,17);
            Label(body,"物料",736,198,111,27,12,Mute);
            Right(body,"每分",850,198,73,27,12,Mute);
            Right(body,"每秒",925,198,71,27,12,Mute);
            Center(body,"来源",1002,198,72,27,12,Mute);
            Rows(body,"supply",732,228,354,256,list.Count,32,(r,i)=>{
                var v=list[i];int id=v.id;
                var t=Round(r,0,0,r.sizeDelta.x,30,RowTone(i),5);
                Icon(t,id,4,4,22);Label(t,World.Name(id),29,0,98,30,12,v.extra?Gold:Ice);
                Right(t,Num(v.amount),126,0,66,30,13,Teal);
                Right(t,Num(v.amount/60),195,0,70,30,12,Ice);
                if(!v.extra&&!lineUi.Fractionate&&lineUi.LoopRecipe==0&&planner.Recipes.ContainsKey(id)&&planner.External.Contains(id))
                    ButtonAt(t,"改自制",269,2,66,26,delegate{planner.External.Remove(id);Schedule();},1,12);
                else Center(t,v.extra?"副产":"外供",271,0,68,30,12,v.extra?Gold:Mute);
            });
            Tile(host,363,56,1,320,LineC);
            Title(host,"相关蓝图    "+matches.Count,18,54,329,31,17);
            Label(host,"按末道满速、不喷涂估算",18,86,322,27,12,Mute);
            if(matches.Count==0)Center(host,"本地暂无同产品蓝图",18,166,324,68,13,Ghost);
            else{
                Rows(host,"related",16,116,340,252,matches.Count,42,(r,i)=>{
                    Entry e=matches[i];float w=r.sizeDelta.x;
                    var t=Round(r,0,0,w,36,RowTone(i),5);ActionOn(t,()=>GoToBook(e));
                    Label(t,e.Title,8,0,w-170,36,12,Ice);
                    double top=e.Capacity(planner);
                    Right(t,top>0?Amount(top)+Unit+"  ·  "+Num(Math.Max(1,Math.Ceiling(last.Rate/top-1e-8)))+" 套":Catalog.Group(e.Group)+"  ·  "+e.Count+" 件",w-162,0,153,36,12,top>0?Teal:Mute);
                },false);
            }
            Label(host,"外接会移除相应上游。副产物优先抵扣图内需求，表中显示净余量。",18,386,698,40,13,Mute);
        }
    }
}
