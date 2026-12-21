using System;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class Assistant {
        bool lastShop;

        void OpenProduction(){
            if(lastShop)OpenShopDraft();
            else Go(Page.Calc);
        }
        void OpenShopDraft(){
            if(mallUi.Transient)RestoreBasket();
            if(mallUi.Basket.Count==0)OpenTask(Page.Choose);
            else OpenPlanning();
        }
        void PlanningTabs(int active){
            lastShop=active==1;
            TabStrip(body,112,8,224,43,new[]{"单品产线","建筑超市"},active,index=>{
                CloseFlyout();
                if(page==Page.Calc)DropPreview();
                else CancelGoalSearch();
                // Replace the whole workspace, including its picker. Back goes
                // to the original caller, even after repeated mode changes.
                while(trail.Count>0&&(trail.Peek()==Page.Choose||trail.Peek()==Page.Calc||trail.Peek()==Page.Products))
                    trail.Pop();
                page=trail.Count>0?trail.Pop():Page.Home;
                if(index==1)OpenShopDraft();
                else Go(Page.Calc);
            });
        }
        void ShopNavigation(int x,int w){
            ButtonAt(body,"定位超市",x,13,98,33,()=>LocateShelves(mallUi.Basket.Keys.OrderBy(i=>i).ToArray()),1,13);
            bool ready=World.Playing&&shopResult!=null&&sheets!=null&&shopResult.Layout==sheets&&sheets.Layouts.Pages.Count>0;
            ButtonAt(body,"找空地",x+105,13,82,33,ready?(Action)(()=>OpenTerrain(sheets.Layouts.Pages[0])):null,ready?0:4,13);
            if(w>280)Right(body,World.Playing?"按存档规划":"主菜单试算",x+193,10,w-193,39,12,Mute);
        }
    }
}
