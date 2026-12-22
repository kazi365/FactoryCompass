using System;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class Assistant {
        void OpenProduction(){
            StartWorkspace();
            if(!openedWorkspace)workspace.Add(lineUi.Product,StackFor(lineUi.Product));
            ShowTarget();
        }
        void OpenProductTarget(int item){
            StartWorkspace();
            workspace.FocusOrAdd(item,StackFor(item));ShowTarget();
        }
        void ReturnToTarget(Page prior){
            if(prior==Page.Choose&&choosingShelves){choosingShelves=false;SyncShelves();}
            if(!AtWorkspace)return;
            ProductionTarget parent;
            parentTargets.TryGetValue(trail.Count,out parent);
            parentTargets.Remove(trail.Count);
            if(parent!=null&&parent!=Target&&workspace.Targets.Contains(parent)){
                workspace.Select(parent);ShowTarget();return;
            }
            // A nested lookup can change the type of the very same row.
            if(MallGoals!=(Target!=null&&Target.Inventory)){ShowTarget();return;}
            if(Target==null)return;
            if(page==Page.Calc&&(prior!=Page.Enlarge||!HasLayout))Schedule();
            if(MallGoals&&shopSearch==null&&(shopResult==null||shopResult.Layout!=sheets))ComputePlan();
        }
        void ShopNavigation(int x,int w){
            ButtonAt(body,"定位超市",x,13,98,33,()=>LocateShelves(mallUi.Basket.Keys.OrderBy(i=>i).ToArray()),1,13);
            bool ready=World.Playing&&shopResult!=null&&sheets!=null&&shopResult.Layout==sheets&&sheets.Layouts.Pages.Count>0;
            ButtonAt(body,"找空地",x+105,13,82,33,ready?(Action)(()=>{if(TryBeginJob(false))OpenTerrain(sheets.Layouts.Pages[0]);}):null,ready?0:4,13);
            if(w>280)Right(body,World.Playing?"按存档规划":"主菜单试算",x+193,10,w-193,39,12,Mute);
        }
    }
}
