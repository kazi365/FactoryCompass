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
        void ToProduct(int id) {
            if(!planner.Recipes.ContainsKey(id)) { Alert("该物品按外接原料处理。"); return; }
            if(desk.Return!=null)desk.Return(false);
            ClearSupplyContext();
            if(id!=lineUi.Product){manualLoop=0;planner.Choices.Clear();lineUi.Folded.Clear();Top("route");lineUi.Fractionate=false;lineUi.LoopRecipe=0;}
            ResetPlanTabs();RememberProduct(id);planner.Chain=true;lineUi.Product=id; Top("materials");Top("intakes");ResetLists(); Go(Page.Calc);
        }

        void OpenProducts(string query=""){
            lineUi.ProductFilter=0;productSearch.text=query;Top("products");Go(Page.Products);
        }
        bool UnlockedProduct(int id){
            return World.Item(id)&&(planner.Recipes[id].Any(z=>World.Known(z.Id))||
                id==GameIds.Deuterium&&World.Item(GameIds.Fractionator)&&World.Known(115)||
                planner.LoopRecipesFor(id).Any(z=>World.Known(z.Id)));
        }
        bool MatchesType(int id){
            var item=LDB.items.Select(id);
            bool building=item!=null&&item.CanBuild;
            switch(lineUi.ProductFilter){
                case 1:return Common.Contains(id)||QuickProducts.Contains(id)||RecentProducts().Contains(id);
                case 2:return !building&&id>=GameIds.Water&&id<GameIds.FirstBuilding;
                case 3:return building;
                case 4:return id>=GameIds.BlueMatrix&&id<=GameIds.WhiteMatrix;
                case 5:return UnlockedProduct(id);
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
                bool locked=World.Playing&&!UnlockedProduct(id);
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
        void Defaults() {
            manualLoop=0;planner.Preference=RoutePreference.Standard;ApplyGrade(3);planner.Tier=4; planner.ByType.Clear();planner.ByProduct.Clear(); planner.Spray=0; planner.Chain=true; planner.Choices.Clear(); planner.External.Clear();
            for(int i=GameIds.Water;i<=GameIds.LastRawResource;i++) planner.External.Add(i);
            planner.External.UnionWith(new[]{GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon}); lineUi.Seconds=false; rateField.text="90"; ResetLists();Dirty();
        }
        void ToggleUnit() {
            double n;
            if(Expression.Try(rateField.text,out n)) rateField.text=(lineUi.Seconds?n*60:n/60).ToString("0.############",CultureInfo.InvariantCulture);
            lineUi.Seconds=!lineUi.Seconds; Dirty();
        }

        void Calculator(){
            if(page==Page.Products)Products();
            else if(page==Page.Calc)Workbench();
            else{StartHome();Dirty();}
        }
    }
}
