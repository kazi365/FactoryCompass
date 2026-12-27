using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        void ProductionControls(Plan plan){
            var panel=Border(body,20,66,316,597,Panel,NoEdge,8);
            ButtonAt(panel,"＋ 添加物品",12,6,101,28,()=>OpenProducts(),0,13);
            HintOn(ButtonAt(panel,"批量选建筑",117,6,90,28,OpenShelfPicker,0,13),"一次勾选多种建筑，排进同一张超市蓝图");
            Selector(panel,211,6,89,28,"清单",()=>new List<MenuEntry>{
                new MenuEntry("保存清单与公共设置",SaveWorkspace),
                new MenuEntry("读取清单 · 替换当前",System.IO.File.Exists(WorkspacePath)?(Action)ReadWorkspace:null)
            },0,208);
            if(showWeights){
                ButtonAt(panel,"返回目标清单",9,44,110,28,delegate{editingWeights=showWeights=false;Dirty();},5,13);
                WeightControls();return;
            }
            TargetRows(panel);
            if(Target==null){
                Center(panel,"还没有目标",12,205,286,37,13,Ghost);return;
            }
            if(Target.Inventory)ShelfControls();
            else{
                Options(body,196,257,124,39,new[]{"件/分","件/秒"},lineUi.Seconds?1:0,delegate(int i){
                    if(lineUi.Seconds!=(i==1)){ToggleUnit();Schedule();}
                },13);
            }
            SharedFeed();
            var kinds=Enumerable.Range(0,WorkTypes.Length).Where(k=>plan==null?
                shopKinds.Contains(k)||shopKinds.Count==0&&k==0:
                plan.Steps.Values.Any(l=>l.Formula.Type==WorkTypes[k])).ToArray();
            var bill=plan==null&&shopResult!=null?sheets.Layouts.Bill:null;
            SharedEquipment(kinds,pool=>{
                if(bill==null)return 0;
                var used=pool.Where(id=>bill.ContainsKey(id)&&bill[id]>0).ToArray();
                return used.Length==0?0:used.Length==1?used[0]:-1;
            });
            if(Target.Inventory){
                Tile(body,36,536,284,1,LineC);
                Label(body,"增产剂",36,546,72,31,13,Mute);
                Label(body,"仅用于按产量目标",110,546,210,31,13,Ghost);
                Label(body,"成品箱满了就停产，取走后自动补齐。",36,584,284,27,12,Mute);
            }else SprayControls();
        }
        // Keep the same four row positions when adding or removing the last rate target.
        const int TargetPitch=37;
        int TargetViewportHeight {get{return 4*TargetPitch;}}
        void TargetRows(RectTransform panel){
            var paired=new HashSet<int>(workspace.Targets.GroupBy(t=>t.Item).Where(g=>g.Count()>1).Select(g=>g.Key));
            Rows(panel,"production-targets",12,37,290,TargetViewportHeight,workspace.Targets.Count,TargetPitch,(host,i)=>{
                var row=workspace.Targets[i];
                int w=(int)host.sizeDelta.x;
                bool active=row==Target,dual=paired.Contains(row.Item);
                int h=TargetPitch-2;
                var cell=Round(host,0,0,w,h,active?Selected:C(0x203650,.4f),6);
                Icon(cell,row.Item,6,7,21);
                // Two rows of one product build two plants. Say so under the name.
                Label(cell,World.Name(row.Item),32,dual?1:0,w-206,dual?17:h,12,active?Teal:Ice);
                if(dual)Label(cell,"独立生产",32,18,w-206,15,12,Mute);
                ActionOn(cell,()=>ChooseTarget(row));
                string reason=ShelfRestriction(row.Item);
                Selector(cell,w-172,4,84,27,row.Inventory?"按库存":"按产量",delegate{
                    var kinds=new List<MenuEntry>{
                        new MenuEntry("按产量",()=>ChangeKind(row,false),!row.Inventory),
                        new MenuEntry(reason==""?"按库存":"按库存 · "+reason,
                            reason==""?(Action)(()=>ChangeKind(row,true)):null,row.Inventory)
                    };
                    if(!row.Inventory&&!dual&&reason=="")kinds.Add(new MenuEntry("产线和超市各建一套",()=>JoinShop(row)));
                    return kinds;
                },0,254);
                string value=row.Inventory?row.Shelf+"件":row.Rate+(row.Seconds?"/秒":"/分");
                string display=value;
                double rate;
                if(!row.Inventory&&value.Length>7&&Expression.Try(row.Rate,out rate))
                    display=CompactRate(rate)+(row.Seconds?"/秒":"/分");
                var amount=ButtonAt(cell,display,w-86,4,62,27,delegate{
                    if(!active){ChooseTarget(row);return;}
                    if(row.Inventory)EditShelf(cell,row.Item);
                    else{rateField.Select();rateField.ActivateInputField();}
                },5,12);
                HintOn(amount,World.Name(row.Item)+"  "+value);
                HintOn(ButtonAt(cell,"×",w-23,4,20,27,()=>RemoveTarget(row),3,14),"移除"+World.Name(row.Item));
            },false);
        }
        void ShelfControls(){
            int item=Target.Item,amount=Target.Shelf,step=StackFor(item);
            int cap=step*StorageDepth()*30;
            Label(body,"箱上限",36,257,61,39,13,Mute);
            ButtonAt(body,"−",100,260,36,33,amount>step?(Action)(()=>UpdateShelf(item,Math.Min(cap,amount-step))):null,amount>step?0:4,14);
            var value=ButtonAt(body,amount+" 件",140,260,140,33,null,0,13);
            ActionOn(value,()=>EditShelf(value,item));
            ButtonAt(body,"+",284,260,36,33,amount<cap?(Action)(()=>UpdateShelf(item,amount+step)):null,amount<cap?0:4,14);
            int actual;
            string detail=sheets!=null&&sheets.Shelf.TryGetValue(item,out actual)&&actual!=amount?"，分箱后共 "+actual+" 件":"";
            HintOn(value,"每次增减一格（"+step+" 件），点击可输入上限"+detail);
        }
        void SharedEquipment(int[] kinds,Func<int[],int> actualUse){
            Title(body,"设备等级",36,333,83,26,14);
            if(!Target.Inventory)
                HintOn(ButtonAt(body,"偏好 · "+WeightTitle,119,333,112,26,OpenWeights,5,12),"优先省地、省电、省原矿，还是好施工");
            ButtonAt(body,"全部自动",237,333,83,26,delegate{
                workspace.Machines.Clear();workspace.Arm=workspace.Belt=0;workspace.OnlyPile=false;
                if(Target.Inventory)workspace.ShopGrid=0;else lineUi.CalcGrid=0;
                ClearFamilyPins(-1);SettingsChanged();
            },5,12);
            float gap=Math.Min(39,165f/(kinds.Length+3)),y=362;
            float h=Math.Min(31,gap-3);
            foreach(int k in kinds){
                int kind=k,machine;
                int[] pool=Stock.Pools[kind];
                int chosen=workspace.Machines.TryGetValue(kind,out machine)?Array.IndexOf(pool,machine)+1:0;
                ChoiceRow(WorkFamilies[kind],pool,y,chosen,level=>{
                    if(level==0)workspace.Machines.Remove(kind);
                    else workspace.Machines[kind]=pool[level-1];
                    ClearFamilyPins(kind);SettingsChanged();
                },false,h,actualUse(pool));
                y+=gap;
            }
            ChoiceRow("传送带",Stock.Belts,y,workspace.Belt,level=>{workspace.Belt=level;SettingsChanged();},false,h,actualUse(Stock.Belts));
            ChoiceRow("分拣器",Stock.Arms,y+gap,workspace.Arm,level=>{
                workspace.Arm=level;
                if(!Target.Inventory||level!=Stock.Arms.Length)workspace.OnlyPile=false;
                SettingsChanged();
            },false,h,actualUse(Stock.Arms));
            PowerRow(y+2*gap,h,Target.Inventory);
        }
        void ClearFamilyPins(int kind){
            // A shared choice also supersedes old per-product settings on hidden rows.
            foreach(var pins in workspace.Targets.Select(t=>t.MachinePins).Concat(new[]{planner.ByProduct})){
                if(kind<0){pins.Clear();continue;}
                foreach(int id in pins.Where(p=>Stock.Pools[kind].Contains(p.Value)).Select(p=>p.Key).ToArray())
                    pins.Remove(id);
            }
        }
        void SharedFeed(){
            Label(body,"供料预设",36,301,72,28,13,Ice);
            Selector(body,110,301,210,28,FeedName(workspace.Feed),()=>FeedMenu(false),0,242);
        }
        static string FeedName(SupplyPreset mode){
            return mode==SupplyPreset.Belt?"纯传送带":ShopLabels[(int)mode];
        }
        List<MenuEntry> FeedMenu(bool fromShop){
            var entries=new List<MenuEntry>();
            if(fromShop)entries.Add(new MenuEntry("与左侧供料预设同步，点材料旁的按钮可单选",null));
            for(int i=0;i<=(int)SupplyPreset.Belt;i++){
                var option=(SupplyPreset)i;
                bool known=i<3||i>5||(i==3?CanUseBoxes():World.Item(ShopPlanner.Device(i)));
                string reason=!known?"未解锁":ProductionWorkspace.Unsupported(option,Target.Inventory)!=""?
                    (Target.Inventory?"仅按产量":"仅按库存"):"";
                entries.Add(new MenuEntry(FeedName(option),reason!=""?null:(Action)delegate{
                    ResetInlets();lineUi.DockSide=0;
                    foreach(var row in workspace.Targets)row.ClearPorts();
                    workspace.Feed=option;SettingsChanged();
                },workspace.Feed==option,i>=3&&i<=5?ShopPlanner.Device(i):0,reason));
            }
            if(Target.Inventory&&shopPorts.Count>0)entries.Add(new MenuEntry("清除逐项接入（"+shopPorts.Count+"）",()=>SetShopPort(0,0)));
            if(Target.Inventory)entries.Add(new MenuEntry("保守塔距（18 / 28 格）",delegate{
                workspace.Wide=!workspace.Wide;SettingsChanged();
            },workspace.Wide));
            return entries;
        }
        // Use the inner width of the route panel in both workbenches.
        const int AccessWidth=118;
        void InletHeader(Transform tree,int width,int count,bool inventory){
            int x=width-60-AccessWidth;
            Label(tree,count<0?"进料":"进料 "+count+" 种",11,42,x-14,26,13,Ice,TextAnchor.MiddleLeft,true);
            if(!inventory){
                TransportSelector(tree,x,42,AccessWidth,26,false);
                HintOn(ButtonAt(tree,lineUi.WideRoute?"缩小":"放大",width-56,42,46,26,delegate{
                    lineUi.WideRoute=!lineUi.WideRoute;Top("entries");Dirty();
                },5,12),lineUi.WideRoute?"缩回右栏，显示图纸":"加宽路线，暂时盖住图纸");
                return;
            }
            // Automatic planning may choose a different inlet than the preset name.
            string kind=count<0?"进料方式":ShopMixed?"混接 "+shopPorts.Count:sheets.TowerIn?ShopTower()+" × "+sheets.Docks:
                sheets.Bots?"配送箱":"带头";
            if(AtWorkspace&&Target!=null){
                var access=Selector(tree,x,42,AccessWidth,26,kind,()=>FeedMenu(true),0,350);
                HintOn(access,(count>=0&&ShopMixed?ShopPortSummary()+"    ·    ":"")+"原料怎么送进来。点材料旁的按钮可单独选");
            }else Right(tree,kind,x,42,AccessWidth,26,13,Ice);
            HintOn(ButtonAt(tree,shopWideRoute?"缩小":"放大",width-56,42,46,26,delegate{
                shopWideRoute=!shopWideRoute;Top("shop-chips");Dirty();
            },5,12),shopWideRoute?"缩回右栏，显示图纸":"加宽路线，暂时盖住图纸");
        }
    }
}
