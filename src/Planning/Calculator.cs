using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {



        readonly string[] sprayNames={"不喷涂","额外产出","生产加速"};
        static string Num(double x) {
            if(x>0 && x<.001) return "<0.001";
            return x.ToString("#,0.###",CultureInfo.InvariantCulture);
        }
        void ToProduct(int id) {
            if(!planner.Recipes.ContainsKey(id)) { Alert("该物品按外接原料处理。"); return; }
            OpenProductTarget(id);
        }

        void OpenProducts(string query=""){
            lineUi.ProductFilter=0;productSearch.text=query;Top("products");Go(Page.Products);
        }
        bool UnlockedProduct(int id){
            return World.Item(id)&&(planner.Recipes[id].Any(z=>World.Known(z.Id))||
                id==GameIds.Deuterium&&World.Item(GameIds.Fractionator)&&World.Known(115)||
                planner.LoopRecipesFor(id).Any(z=>World.Known(z.Id)));
        }
        const int StarterFilter=6;
        bool MatchesType(int id){
            bool building=Placeable(id);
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
        static bool Placeable(int id){
            var item=id<GameIds.FirstBuilding?null:LDB.items.Select(id);
            return item!=null&&item.CanBuild;
        }
        static string BuildingUse(int id){
            return id<GameIds.FirstPowerBuilding?"物流":id<GameIds.FirstFactoryBuilding?"供电":id>=3000&&id<3100?"防御":"生产";
        }
        static ItemGroup Group(string name,IEnumerable<int> items){return new ItemGroup(name,items.ToArray());}
        static List<ItemGroup> ByUse(IEnumerable<int> items){
            return items.GroupBy(id=>BuildingUse(id)).OrderBy(g=>"物流生产供电防御".IndexOf(g.Key,StringComparison.Ordinal))
                .Select(g=>Group(g.Key,g)).ToList();
        }
        List<ItemGroup> ProductGroups(int[] items,bool found){
            if(found||lineUi.ProductFilter==4)return new List<ItemGroup>{Group("",items)};
            if(lineUi.ProductFilter==3)return ByUse(items);
            if(lineUi.ProductFilter==1){
                var recent=RecentProducts().Where(id=>items.Contains(id)).ToArray();
                var rest=items.Except(recent).OrderBy(id=>Placeable(id)?0:planner.UsualLevel(id)).ThenBy(id=>id).ToArray();
                return new[]{Group("最近",recent),Group("材料",rest.Where(id=>!Placeable(id))),Group("建筑",rest.Where(id=>Placeable(id)))}
                    .Where(g=>g.Items.Length>0).ToList();
            }
            return items.GroupBy(id=>planner.UsualLevel(id)).OrderBy(g=>g.Key)
                .Select(g=>Group(g.Key+"级",g.OrderBy(id=>Placeable(id)).ThenBy(id=>id))).ToList();
        }
        void Products() {
            Header("选择产品");
            Right(body,"点产品后",586+Wider,13,96,33,13,Mute);
            Options(body,690+Wider,13,190,33,new[]{"规划产线","看结构图"},lineUi.PickStructure?1:0,k=>{lineUi.PickStructure=k==1;Dirty();},13);
            string query=productSearch.text.Trim();
            var items=planner.Recipes.Keys.Where(id=>query!=""?
                World.Match(World.Name(id)+" "+World.Alias(id)+" "+id,query):MatchesType(id))
                .OrderByDescending(id=>query!=""&&(id.ToString()==query||World.Name(id)==query)).ThenBy(id=>id).ToArray();
            string[] names={"全部","常用","材料","建筑","矩阵","已解锁","推荐"};
            int[] shown=World.Playing?new[]{0,1,2,3,4,5,StarterFilter}:new[]{0,1,2,3,4,StarterFilter};
            Options(body,380,72,500,36,shown.Select(k=>names[k]).ToArray(),query==""?Array.IndexOf(shown,lineUi.ProductFilter):-1,k=>{
                productSearch.text="";lineUi.ProductFilter=shown[k];Top("products");Dirty();
            },13);
            if(query==""&&lineUi.ProductFilter==StarterFilter){StarterCards(body,24,140,856+Wider);return;}
            Grid(body,"products",24,124,856+Wider,448+Taller,ProductGroups(items,query!=""),9,37,(slot,id,w)=>{
                bool on=id==lineUi.Product;
                bool locked=World.Playing&&!UnlockedProduct(id);
                var cell=Round(slot,0,0,w,34,on?Selected:locked?C(0x132337,.6f):Panel,6);
                Icon(cell,id,5,5,24);
                string label=World.Name(id);
                Label(cell,label,33,6,w-34,22,label.Length>=8?12:13,on?Teal:locked?Ghost:Ice,TextAnchor.MiddleLeft,on);
                if(locked)HintOn(cell,label+"    ·    尚未解锁，可先试算");
                ActionOn(cell,()=>{if(lineUi.PickStructure)OpenStructure(id);else ToProduct(id);});
            });
            if(items.Length==0)Center(body,query==""?"这一类还没有产品":"没有找到「"+query+"」，换个名称或编号再试",24,257,856+Wider,79,14,Mute);
        }
        void ResetLists(){Top("steps");Top("related");Top("supply");}
        void Defaults() {
            manualLoop=0;planner.Preference=RoutePreference.Standard;ApplyGrade(3);planner.Tier=4; planner.ByType.Clear();planner.ByProduct.Clear(); planner.Spray=0; planner.Chain=true; planner.Choices.Clear(); planner.External.Clear();
            ResetInlets();lineUi.LastSources.Clear();desk.Inside.Clear();lineUi.BeltOnly=false;lineUi.Seconds=false; rateField.text="90"; ResetLists();Dirty();
        }
        void ToggleUnit() {
            double n;
            if(Expression.Try(rateField.text,out n)) rateField.text=RateInput.Show(n*(lineUi.Seconds?60:1),!lineUi.Seconds);
            lineUi.Seconds=!lineUi.Seconds; Dirty();
        }

        void Calculator(){
            if(page==Page.Products)Products();
            else if(page==Page.Calc)Workbench();
            else{StartHome();Dirty();}
        }
    }
}
