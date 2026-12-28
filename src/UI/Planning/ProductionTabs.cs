using System;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class Assistant {
        void OpenLines(){
            StartWorkspace();
            var row=LastTarget(false);
            // Someone who never picked a product starts from the recommended goals.
            if(row==null&&!openedWorkspace&&RecentProducts().Any())row=workspace.Add(lineUi.Product,StackFor(lineUi.Product));
            workspace.Select(row);area=Area.Line;ShowTarget();
        }
        void OpenShop(){
            StartWorkspace();
            workspace.Select(LastTarget(true));area=Area.Shop;ShowTarget();
        }
        // Lines and shelves share one list. Each page shows its own kind only.
        ProductionTarget LastTarget(bool shelf){
            int key=shelf?lastShelf:lastLine;
            return workspace.Targets.FirstOrDefault(t=>t.Inventory==shelf&&t.Key==key)??workspace.Targets.LastOrDefault(t=>t.Inventory==shelf);
        }
        void OpenProductTarget(int item){
            StartWorkspace();
            workspace.Add(item,StackFor(item));ShowTarget();
        }
        void AddShelf(int item){
            StartWorkspace();
            workspace.Add(item,StackFor(item),true);ShowTarget();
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
            if(Target==null)return;
            if(MallGoals!=Target.Inventory){ShowTarget();return;}
            if(page==Page.Calc&&(!Overlay(prior)||!HasLayout))Schedule();
            if(MallGoals&&shopSearch==null&&(shopResult==null||shopResult.Layout!=sheets))ComputePlan();
        }
        void ShopNavigation(int x,int y){
            bool ready=World.Playing&&shopResult!=null&&sheets!=null&&shopResult.Layout==sheets&&sheets.Layouts.Pages.Count>0;
            HintOn(ButtonAt(body,"自己选位置",x,y,96,42,ready?(Action)(()=>{if(TryBeginJob())PreviewPage(sheets.Layouts.Pages[0]);}):null,ready?0:4,14),HandTip);
        }
    }
}
