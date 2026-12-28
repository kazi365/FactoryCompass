using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // A shop owns its pins across picker visits. A temporary order from
        // the library or the calculator parks the entire selection separately.
        sealed class ShopGear {
            internal int Arm,Belt,Grid;
            internal bool OnlyPile;
            internal readonly Dictionary<int,int> Machines=new Dictionary<int,int>();
            internal bool Manual {get{return Arm!=0||Belt!=0||Grid!=0||Machines.Count>0;}}
            // PlanSpec requires positive keys. A shop selects whole families;
            // the first machine in each family is its stable item key.
            internal Dictionary<int,int> Saved(){
                return Machines.ToDictionary(x=>Stock.Pools[x.Key][0],x=>x.Value);
            }
            internal static ShopGear Restore(PlanSpec p){
                var gear=new ShopGear{Belt=p.BeltTier,Arm=p.ArmTier,Grid=p.Grid,OnlyPile=p.OnlyPile};
                for(int kind=0;kind<WorkTypes.Length;kind++){
                    int[] pool=Stock.Pools[kind];int machine;
                    if(p.Machines.TryGetValue(pool[0],out machine)&&pool.Contains(machine))gear.Machines[kind]=machine;
                    else if(p.Tier>0)gear.Machines[kind]=pool[Math.Min(pool.Length,p.Tier)-1];
                }
                if(gear.Belt==0)gear.Belt=Math.Min(Stock.Belts.Length,p.Tier);
                if(gear.Arm==0)gear.Arm=Math.Min(Stock.Arms.Length,p.Tier);
                return gear;
            }
        }
        ShopGear shopGear=new ShopGear(),parkedShopGear;
        Action parkedShopRoute;
        HashSet<int> shopKinds=new HashSet<int>();
        int ShopRightWidth {get{return WorkWidth-RouteLeft-20;}}
        bool ShopExpanded {get{return shopWideRoute&&shopView==0;}}
        int ShopCenterWidth {get{return WorkWidth-354-16-ShopRightWidth-20;}}

        void ShopWorkbench(){
            Header("建筑超市");
            LatitudeSelector(body,354,13,176,33);
            HintOn(ButtonAt(body,"刷新",WorkWidth-94,13,74,33,RefreshProduction,0,13),"按现在的背包、科技和本星存货重新规划");
            ShopShelves();
            if(!ShopExpanded)ShopPreview();
            ShopRoute();
        }
        void UpdateShelf(int id,int amount){
            int step=StackFor(id),cap=step*30*StorageDepth();
            if(amount<1||amount>cap){Alert("上限应为 1 至 "+cap+" 件");return;}
            int rounded=(amount+step-1)/step*step;
            if((int)TargetFor(id,true)==rounded)return;
            mallUi.ShelfTargets[id]=rounded;
            ComputePlan();
        }
        void EditShelf(RectTransform anchor,int id){
            CloseFlyout();ClearHint();
            flyout=Box(window,"Shelf target",0,0,window.rect.width,window.rect.height);
            Fill(flyout,C(0,0),true);ActionOn(flyout,()=>CloseFlyout());
            var layer=Box(flyout,"Edit",0,0,305,128);
            PlaceNear(anchor,layer,false);
            var panel=FloatCard(layer,305,128);
            Icon(panel,id,10,9,23);
            Label(panel,World.Name(id),40,6,166,26,13,Ice,TextAnchor.MiddleLeft,true);
            Right(panel,"成品箱上限",208,6,80,26,12,Mute);
            int step=StackFor(id),cap=step*30*StorageDepth();
            Label(panel,"每格 "+step+" 件，按整格向上取整，最多 "+cap+" 件",13,34,276,24,12,Blue);
            var field=InputBox(14,66,181,33,"输入件数或算式",TargetFor(id,true).ToString("0"),28,delegate{},panel);
            var tip=Label(panel,"支持算式，回车确认",13,100,277,23,12,Mute);
            Action apply=delegate{
                double n;
                if(!Expression.Try(field.text,out n)||!(n>=1&&n<=cap)||Math.Truncate(n)!=n){
                    tip.color=Gold;tip.text="请输入 1 至 "+cap+" 的整数或算式";return;
                }
                CloseFlyout();UpdateShelf(id,(int)n);
            };
            ButtonAt(panel,"应用",204,65,85,35,apply,2,14);
            field.onEndEdit.AddListener(delegate(string text){
                if(flyout&&field&&field.gameObject.activeInHierarchy&&
                    (Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)))apply();
            });
            field.Select();field.ActivateInputField();
        }
        void ShopShelves(){ProductionControls(null);}

        void SaveShop(){
            // Saving a preview must not replace the active construction job.
            var prior=job;
            try{
                string spec=CurrentSpec().Encode();
                job=new Job{Spec=spec,Pages=sheets,Key=Revision(sheets,spec)};
                SaveSeries();
            }finally{job=prior;}
        }
        void ShopPreview(){
            const int x=354;
            int w=ShopCenterWidth;
            bool ready=shopResult!=null&&sheets!=null&&shopResult.Layout==sheets&&chain!=null;
            bool busy=shopSearch!=null;
            if(!ready){
                var blank=Border(body,x,66,w,597,Ink,LineC,6);
                ShopNotice(blank,16,16,w-34);
                if(!busy&&mallUi.Basket.Count==0){
                    Center(blank,"选好要备货的建筑，会排成一张超市图",26,172,w-54,100,16,Ice,true);
                    ButtonAt(blank,"批量选建筑",w/2-80,284,160,42,OpenShelfPicker,2,14);
                    return;
                }
                Center(blank,busy?"正在规划超市…":planIssue==""?"目标改过了，重新计算后出图":planIssue,26,172,w-54,100,16,busy||planIssue==""?Ice:Gold,true);
                string research=busy||planIssue==""?"":ResearchFirst(0);
                var lower=busy||research!=""?null:NextZone(planIssue);
                if(research!="")Center(blank,research,26,284,w-54,39,13,Mute);
                else if(lower!=null)ButtonAt(blank,"改按 "+lower.Name+" 出图",w/2-90,284,180,39,()=>ChooseSite(lower.Index+1),2,14);
                else if(!busy)ButtonAt(blank,"重新计算",w/2-68,284,136,39,()=>ComputePlan(true),2,14);
                return;
            }
            var bp=sheets.Layouts.Pages[0];
            var details=Border(body,x,66,w,430,Ink,LineC,6);
            Title(details,"一体图预览",14,6,150,34,15);
            ButtonAt(details,"进料明细",w-388,8,80,29,()=>{Top("ports");Go(Page.Ports);},0,13);
            ButtonAt(details,"材料明细",w-300,8,80,29,()=>{Top("bill");Go(Page.SuiteBill);},0,13);
            ButtonAt(details,"功耗与配船",w-212,8,100,29,()=>{Top("facility");Go(Page.Facilities);},0,13);
            ButtonAt(details,"放大查看",w-104,8,88,29,()=>OpenLarge(bp),0,13);
            Tile(details,12,43,w-26,1,LineC);
            // The route column already lists every inlet with its amount.
            bool noted=ShopNotice(details,12,390,w-26);
            PaintPlan(details,bp,9,48,w-20,noted?336:374,false);

            int limit=shopResult.Stock.Limit;
            var trial=sheets.Trial;
            bool allArrived=trial!=null&&mallUi.Basket.Keys.All(trial.First.ContainsKey);
            int first=allArrived?mallUi.Basket.Keys.Select(id=>trial.First[id]).DefaultIfEmpty(0).Max():0;
            bool stocked=trial!=null&&trial.Fulfilment>=.999999;
            bool limited=World.Playing&&limit>0&&bp.buildings.Length>limit;
            Metric(0,"占地",bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",Ice);
            Metric(1,"建造用料",sheets.Parts+" 件",limited?Gold:Ice);
            HintOn(Metric(2,"总功率",Num(sheets.TotalMW)+" MW",Ice),FacilityPower(sheets,false));
            HintOn(Metric(3,"每样都有货",first>0?"约 "+ShopDuration(first):trial==null?"还没算出":"出不齐",first>0?Ice:Gold),"从空箱开始，每种成品都至少出一件要多久。按满供料、满供电估算");
            HintOn(Metric(4,"预计备齐",stocked?"约 "+ShopDuration(trial.Seconds):trial==null?"还没算出":"备不齐",stocked?Teal:Gold),"从空箱开始，全部补到箱上限要多久。按满供料、满供电估算");
            string block=World.Playing?PasteBlock(new Entry{Count=bp.buildings.Length}):"";
            if(limited)block="整图超出蓝图上限 "+(bp.buildings.Length-limit)+" 件，可以外供一些零件";
            bool warn=block!=""||!stocked;
            string detail=block!=""?block:!stocked?"按现在的供料备不齐，请调整供料或目标":
                sheets.Constraints.FirstOrDefault()??string.Join("  ·  ",new[]{ReachText(sheets.Layouts.Pages),"接好进料和供电就能用"}.Where(t=>t!="").ToArray());
            BuildStatus(sheets,x+4,614,320);
            Label(body,detail,x+4,638,322,20,12,warn?Gold:Ghost);
            ButtonAt(body,"保存蓝图",x+331,617,104,42,SaveShop,0,14);
            ShopNavigation(x+443,617);
            bool canBuild=World.Playing&&block=="";
            bool choose=SiteBlock(bp.buildings.Length)=="";
            BuildButtons(x+547,617,"建造",canBuild?(Action)(()=>{
                if(TryBeginJob())BuildJob();
            }):null,choose?(Action)(()=>{if(TryBeginJob())BuildJob(true);}):null,15);
        }
    }
}
