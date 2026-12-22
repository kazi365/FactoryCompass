using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // A shop owns its pins across picker visits. A temporary order from
        // the library or the calculator parks the entire selection separately.
        sealed class ShopGear {
            internal int Arm,Belt;
            internal readonly Dictionary<int,int> Machines=new Dictionary<int,int>();
            internal bool Manual {get{return Arm!=0||Belt!=0||Machines.Count>0;}}
            // PlanSpec requires positive keys. A shop selects whole families;
            // the first machine in each family is its stable item key.
            internal Dictionary<int,int> Saved(){
                return Machines.ToDictionary(x=>Stock.Pools[x.Key][0],x=>x.Value);
            }
            internal static ShopGear Restore(PlanSpec p){
                var gear=new ShopGear{Belt=p.BeltTier,Arm=p.ArmTier};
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
            Label(body,workspace.HasPair?"超市 · 一体图":"一体图预览",354,10,125,39,16,Ice,TextAnchor.MiddleLeft,true);
            int right=Math.Min(354+ShopCenterWidth,WorkWidth-328);
            ShopSelection(right);
            ButtonAt(body,"刷新",right-73,13,73,33,RefreshProduction,0,13);
            ShopNavigation(right+15,WorkWidth-right-141);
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
        void ShopSelection(int right){
            if(Target==null)return;
            Icon(body,Target.Item,483,16,27);
            Label(body,World.Name(Target.Item)+"  ·  "+Target.Shelf+" 件",519,10,right-611,39,14,Teal);
        }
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
                Center(blank,busy?"正在规划一体超市…":planIssue==""?"请先选择建筑":planIssue,26,172,w-54,100,16,busy?Blue:Gold,true);
                if(!busy)ButtonAt(blank,"重新计算",w/2-68,284,136,39,()=>ComputePlan(true),2,14);
                return;
            }
            var bp=sheets.Layouts.Pages[0];var row=sheets.Layouts.Strips[0];
            var details=Border(body,x,66,w,431,Ink,LineC,6);
            Title(details,bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",12,6,143,34,15);
            ButtonAt(details,"放大查看",w-385,7,80,31,()=>OpenLarge(bp),1,13);
            ButtonAt(details,"进料明细",w-298,7,80,31,()=>{Top("ports");Go(Page.Ports);},0,13);
            ButtonAt(details,"功耗与配船",w-211,7,105,31,()=>{Top("facility");Go(Page.Facilities);},0,13);
            ButtonAt(details,"材料明细",w-99,7,85,31,()=>{Top("bill");Go(Page.SuiteBill);},0,13);
            PaintPlan(details,bp,9,45,w-20,273,false);
            Tile(details,12,326,w-26,1,LineC);
            bool mixed=ShopMixed;
            string channel=mixed?"混合":sheets.TowerIn?"物流塔需求槽":sheets.Bots?"配送箱":"带头";
            Label(details,channel+"进料   ·   "+row.Feeds.Length+" 种",13,329,w-221,26,13,Blue);
            Right(details,row.Form==8?"本批用量 / 件":"需求量 / 分",w-193,329,178,26,12,Mute);
            Grid(details,"shop-inlets",11,357,w-24,64,row.Feeds.Length,w>=720?4:3,31,(host,i,width)=>{
                int id=row.Feeds[i];
                double amount=row.InletQuantities.Count==row.Feeds.Length?row.InletQuantities[i]:PlantBalance.At(row.InputRates,id);
                var chip=Round(host,0,0,width,28,Strip,5);
                Icon(chip,id,4,4,20);
                if(mixed)Label(chip,PortShort(sheets.ShopPorts[id]),26,0,16,28,12,Blue);
                Label(chip,World.Name(id),mixed?43:29,0,width-(mixed?103:89),28,12,Ice);
                Right(chip,CompactRate(amount),width-58,0,52,28,12,Teal);
                ActionOn(chip,()=>FocusShopInlet(id));
                HintOn(chip,(mixed?ShopChannel(id):channel+" "+(i+1))+" · "+World.Name(id)+"  "+Num(amount)+(row.Form==8?" 件":" / 分")+" · 点击定位");
            },false);

            var bar=Round(body,x,508,w,59,Selected,6);
            int quarter=w/4,limit=shopResult.Stock.Limit;
            GoalMetric(bar,13,quarter-14,"占地",sheets.Area+" 格");
            GoalMetric(bar,quarter+5,quarter-9,"建造用料",sheets.Parts+(limit>0?" / "+limit:"")+" 件");
            var trial=sheets.Trial;
            bool allArrived=trial!=null&&mallUi.Basket.Keys.All(trial.First.ContainsKey);
            int first=allArrived?mallUi.Basket.Keys.Select(id=>trial.First[id]).DefaultIfEmpty(0).Max():0;
            bool stocked=trial!=null&&trial.Fulfilment>=.999999;
            GoalMetric(bar,2*quarter+5,quarter-9,"预计全品出货",first>0?ShopDuration(first):trial==null?"待核对":"未全出货");
            GoalMetric(bar,3*quarter+5,quarter-9,"预计备齐",stocked?ShopDuration(trial.Seconds):trial==null?"待核对":"未达目标");
            string info=World.Playing?(sheets.Missing>0?"背包缺 "+sheets.Missing+" 件":"建造用料已备齐"):"主菜单预览，进入存档后可建造";
            string block=World.Playing?PasteBlock(new Entry{Count=bp.buildings.Length}):"主菜单";
            bool limited=World.Playing&&limit>0&&bp.buildings.Length>limit;
            if(limited)block="整图超出蓝图上限 "+(bp.buildings.Length-limit)+" 件";
            string detail=block!=""&&World.Playing?block:!stocked?"请核对供料与目标":sheets.Constraints.FirstOrDefault()??"接好进料和电网后，从成品箱取货";
            Label(body,info,x+3,582,w-290,32,14,World.Playing&&sheets.Missing>0?Gold:Ice);
            Label(body,detail,x+3,614,w-290,33,13,block!=""&&World.Playing||!stocked?Gold:Mute);
            ButtonAt(body,"保存蓝图",x+w-272,591,121,50,SaveShop,1,15);
            bool canBuild=World.Playing&&block=="";
            ButtonAt(body,"建造",x+w-142,591,142,50,canBuild?(Action)(()=>{
                if(TryBeginJob(false))PreviewPage(bp);
            }):null,canBuild?2:4,17);
        }
    }
}
