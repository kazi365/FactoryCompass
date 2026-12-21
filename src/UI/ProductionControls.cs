using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        void ProductionControls(Plan plan){
            var panel=Border(body,20,66,316,597,Panel,LineC,6);
            ButtonAt(panel,"＋ 添加物品",12,9,101,31,()=>OpenProducts(),1,13);
            ButtonAt(panel,"批量选建筑",117,9,90,31,OpenShelfPicker,0,13);
            Selector(panel,211,9,89,31,"清单",()=>new List<MenuEntry>{
                new MenuEntry("保存清单与公共设置",SaveWorkspace),
                new MenuEntry("读取清单 · 替换当前",System.IO.File.Exists(WorkspacePath)?(Action)ReadWorkspace:null)
            },0,208);
            if(showWeights){
                ButtonAt(panel,"‹ 返回目标清单",12,53,286,34,delegate{editingWeights=showWeights=false;Dirty();},1,13);
                Title(panel,"产线优化偏好",14,100,210,30,15);
                WeightControls();return;
            }
            TargetRows(panel);
            if(Target==null){
                Center(panel,"添加物品或批量选择建筑",12,205,286,37,13,Mute);return;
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
                Label(body,"成品箱按整格进位，满箱停产，取走就补。",36,584,284,27,12,Mute);
                Label(body,World.Playing?"按存档科技选型 · 背包只读":"主菜单试算",36,617,284,27,12,Ghost);
            }else SprayControls();
        }
        void TargetRows(RectTransform panel){
            Rows(panel,"production-targets",12,47,290,136,workspace.Targets.Count,34,(host,i)=>{
                var row=workspace.Targets[i];
                int w=(int)host.sizeDelta.x;
                bool active=row==Target;
                var cell=Round(host,0,0,w,32,active?Selected:RowTone(i),4);
                if(active)Tile(cell,0,3,3,26,Teal);
                Icon(cell,row.Item,5,5,21);
                Label(cell,World.Name(row.Item),29,0,w-207,32,12,active?Teal:Ice);
                ActionOn(cell,()=>ChooseTarget(row));
                Selector(cell,w-176,2,86,28,row.Inventory?"按库存":"按产量",delegate{
                    string reason=ShelfRestriction(row.Item);
                    return new List<MenuEntry>{
                        new MenuEntry("按产量",()=>ChangeKind(row,false),!row.Inventory),
                        new MenuEntry(reason==""?"按库存":"按库存 · "+reason,
                            reason==""?(Action)(()=>ChangeKind(row,true)):null,row.Inventory)
                    };
                },0,254);
                string value=row.Inventory?row.Shelf+"件":row.Rate+(row.Seconds?"/秒":"/分");
                string display=value;
                double rate;
                if(!row.Inventory&&value.Length>7&&Expression.Try(row.Rate,out rate))
                    display=CompactRate(rate)+(row.Seconds?"/秒":"/分");
                var amount=ButtonAt(cell,display,w-88,2,64,28,delegate{
                    if(!active){ChooseTarget(row);return;}
                    if(row.Inventory)EditShelf(cell,row.Item);
                    else{rateField.Select();rateField.ActivateInputField();}
                },active?1:5,12);
                HintOn(amount,World.Name(row.Item)+"  "+value);
                ButtonAt(cell,"×",w-23,2,22,28,()=>RemoveTarget(row),5,14);
            },false);
        }
        void ShelfControls(){
            int item=Target.Item,amount=Target.Shelf,step=StackFor(item);
            int cap=step*StorageDepth()*30;
            Label(body,"箱上限",36,257,61,39,13,Mute);
            ButtonAt(body,"−",100,260,36,33,amount>step?(Action)(()=>UpdateShelf(item,Math.Min(cap,amount-step))):null,amount>step?0:4,14);
            var value=ButtonAt(body,amount+" 件",140,260,140,33,null,1,13);
            ActionOn(value,()=>EditShelf(value,item));
            ButtonAt(body,"+",284,260,36,33,amount<cap?(Action)(()=>UpdateShelf(item,amount+step)):null,amount<cap?0:4,14);
            int actual;
            string detail=sheets!=null&&sheets.Shelf.TryGetValue(item,out actual)&&actual!=amount?"，分箱后共 "+actual+" 件":"";
            HintOn(value,"每次增减一格（"+step+" 件），点击可输入上限"+detail);
        }
        void SharedEquipment(int[] kinds,Func<int[],int> actualUse){
            Title(body,"设备等级",36,333,83,26,14);
            if(!Target.Inventory)
                ButtonAt(body,"偏好 · "+WeightTitle,119,333,112,26,delegate{showWeights=true;Dirty();},5,12);
            ButtonAt(body,"全部自动",237,333,83,26,delegate{
                workspace.Machines.Clear();workspace.Arm=workspace.Belt=0;
                ClearFamilyPins(-1);SettingsChanged();
            },5,12);
            float gap=Math.Min(39,165f/(kinds.Length+2)),y=362;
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
            ChoiceRow("分拣器",Stock.Arms,y+gap,workspace.Arm,level=>{workspace.Arm=level;SettingsChanged();},false,h,actualUse(Stock.Arms));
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
            var names=ShopLabels.Concat(new[]{"纯传送带"}).ToArray();
            Label(body,"供料预设",36,301,72,28,13,Ice);
            Selector(body,110,301,210,28,names[(int)workspace.Feed],delegate{
                var entries=new List<MenuEntry>();
                for(int i=0;i<names.Length;i++){
                    int mode=i;
                    var option=(SupplyPreset)mode;
                    bool known=mode<3||mode>5||(mode==3?CanUseBoxes():World.Item(ShopDevice(mode)));
                    string reason=!known?"未解锁":ProductionWorkspace.Unsupported(option,Target.Inventory)!=""?
                        (Target.Inventory?"仅按产量":"仅按库存"):"";
                    entries.Add(new MenuEntry(names[i],reason!=""?null:(Action)delegate{
                        ResetInlets();lineUi.DockSide=0;
                        workspace.Feed=option;SettingsChanged();
                    },workspace.Feed==option,i>=3&&i<=5?ShopDevice(i):0,reason));
                }
                if(Target.Inventory)entries.Add(new MenuEntry("保守塔距（18 / 28 格）",delegate{
                    workspace.Wide=!workspace.Wide;SettingsChanged();
                },workspace.Wide));
                return entries;
            },0,242);
        }
    }
}
