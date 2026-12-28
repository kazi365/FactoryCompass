using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        void ProductionControls(Plan plan){
            var panel=Border(body,20,66,316,597,Panel,NoEdge,8);
            if(area==Area.Shop)HintOn(ButtonAt(panel,"批量选建筑",12,6,195,28,OpenShelfPicker,0,13),"一次勾选多种建筑，排进同一张超市蓝图");
            else ButtonAt(panel,"＋ 添加物品",12,6,195,28,()=>OpenProducts(),0,13);
            Selector(panel,211,6,89,28,"清单",()=>new List<MenuEntry>{
                new MenuEntry("保存清单与公共设置",SaveWorkspace),
                new MenuEntry("读取清单 · 替换当前",System.IO.File.Exists(WorkspacePath)?(Action)ReadWorkspace:null)
            },0,208);
            TargetRows(panel);
            if(Target==null){
                Center(panel,area==Area.Shop?"还没有选建筑":"还没有目标",12,205,286,37,13,Ghost);return;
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
            bool shop=area==Area.Shop;
            var rows=workspace.Targets.Where(t=>t.Inventory==shop).ToList();
            Rows(panel,"production-targets",12,37,290,TargetViewportHeight,rows.Count,TargetPitch,(host,i)=>{
                var row=rows[i];
                int w=(int)host.sizeDelta.x;
                bool active=row==Target;
                int h=TargetPitch-2;
                var cell=Round(host,0,0,w,h,active?Selected:C(0x203650,.4f),6);
                Icon(cell,row.Item,6,7,21);
                Label(cell,World.Name(row.Item),32,0,w-192,h,12,active?Teal:Ice);
                ActionOn(cell,()=>ChooseTarget(row));
                string reason=shop?"":ShelfRestriction(row.Item);
                HintOn(ButtonAt(cell,shop?"改建产线":"放进超市",w-156,4,66,27,reason==""?(Action)(()=>ChangeKind(row,!shop)):null,reason==""?5:4,12),
                    reason!=""?"不能放进超市："+reason:shop?"移到规划产线，按每分钟产量来做":"移到建筑超市，按库存来做");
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
            Title(body,"设备等级",36,333,62,26,14);
            if(!Target.Inventory)
                WeightSelector(98,333,135,26);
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
            Selector(body,110,301,210,28,FeedName(workspace.Feed),FeedMenu,0,242);
        }
        static string FeedName(SupplyPreset mode){
            return mode==SupplyPreset.Belt?"纯传送带":ShopLabels[(int)mode];
        }
        List<MenuEntry> FeedMenu(){
            var entries=new List<MenuEntry>();
            for(int i=0;i<=(int)SupplyPreset.Belt;i++){
                var option=(SupplyPreset)i;
                bool known=i<3||i>5||(i==3?CanUseBoxes():World.Item(ShopPlanner.Device(i)));
                string reason=!known?"未解锁":ProductionWorkspace.Unsupported(option,Target.Inventory)!=""?
                    (Target.Inventory?"仅按产量":"仅按库存"):"";
                entries.Add(new MenuEntry(FeedName(option),reason!=""?null:(Action)delegate{
                    int cleared=Target.Inventory?0:lineUi.Ports.Count;
                    ResetInlets();lineUi.DockSide=0;
                    foreach(var row in workspace.Targets)row.ClearPorts();
                    workspace.Feed=option;SettingsChanged();
                    if(cleared>0)Alert("逐项指定的 "+cleared+" 种进料方式已清掉，都按「"+FeedName(option)+"」来");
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
            Label(tree,count<0?"进料":"进料 "+count+" 种",11,42,x-20,26,13,Ice,TextAnchor.MiddleLeft,true);
            if(!inventory){
                HintOn(Label(tree,LineInlet(),x-6,42,AccessWidth,26,13,Mute,TextAnchor.MiddleRight).rectTransform,"现在的进料方式，在左侧「供料预设」里改");
                HintOn(ButtonAt(tree,lineUi.WideRoute?"缩小":"放大",width-56,42,46,26,delegate{
                    lineUi.WideRoute=!lineUi.WideRoute;Top("entries");Dirty();
                },5,12),lineUi.WideRoute?"缩回右栏，显示图纸":"加宽路线，暂时盖住图纸");
                return;
            }
            // Automatic planning may choose a different inlet than the preset name.
            string kind=count<0?"进料方式":ShopMixed?"混接 "+shopPorts.Count:sheets.TowerIn?ShopTower()+" × "+sheets.Docks:
                sheets.Bots?"配送箱":"带头";
            HintOn(Label(tree,kind,x-6,42,AccessWidth,26,13,Mute,TextAnchor.MiddleRight).rectTransform,
                (count>=0&&ShopMixed?ShopPortSummary()+"    ·    ":"")+(AtWorkspace?"现在的进料方式，在左侧「供料预设」里改":""));
            HintOn(ButtonAt(tree,shopWideRoute?"缩小":"放大",width-56,42,46,26,delegate{
                shopWideRoute=!shopWideRoute;Top("shop-chips");Dirty();
            },5,12),shopWideRoute?"缩回右栏，显示图纸":"加宽路线，暂时盖住图纸");
        }
    }
}
