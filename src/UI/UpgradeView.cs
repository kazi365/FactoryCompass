using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        BlueprintUpgrade upgrade;
        static readonly string[] UpgradeFamilies={"传送带","分拣器","制造台","熔炉","化工厂","研究站"};
        static readonly string[][] UpgradeTiers={
            new[]{"保留","一级","二级","三级"},
            new[]{"保留","一级","二级","三级","集装"},
            new[]{"保留","一级","二级","三级","重组"},
            new[]{"保留","电弧","位面","负熵"},
            new[]{"保留","普通","量子"},
            new[]{"保留","普通","自演化"}
        };
        static int UpgradeModel(int item){
            var proto=LDB.items.Select(item);
            return proto==null?0:proto.ModelIndex;
        }
        void OpenUpgrade(){
            try{
                upgrade=new BlueprintUpgrade(pick.Load(),UpgradeModel);
                Top("upgrade-list");Go(Page.Upgrade);
            }catch(Exception ex){Alert("读取蓝图失败，"+ex.Message);}
        }
        void AutoUpgrade(bool fromBag){
            if(!World.Playing){Alert("请先进入存档。");return;}
            upgrade.Choose(World.Item,fromBag?(Func<int,int>)World.Have:null);
            Top("upgrade-list");Dirty();
            Alert(fromBag?"按整类数量选择背包足够的最高已解锁档，数量不足的类别保留原样。":"已按当前科技选择最高档，可逐项调整。");
        }
        void ExportUpgrade(bool clipboard){
            try{
                if(clipboard){
                    GUIUtility.systemCopyBuffer=upgrade.Encode();
                    Alert("替换后的蓝图已复制，原文件未改动。");
                    return;
                }
                // Keep standalone copies out of generated series. Otherwise a
                // stale production spec from the parent folder could be reused.
                string folder=pick.Group==Entry.GeneratedGroup?GameConfig.blueprintFolder:Path.GetDirectoryName(pick.Full);
                string path=Path.GetFullPath(upgrade.SaveCopy(pick.Full,folder));
                var previous=pick;upgrade=null;Back();
                Refresh();
                var copy=catalog.All.FirstOrDefault(e=>string.Equals(Path.GetFullPath(e.Full),path,StringComparison.OrdinalIgnoreCase));
                GoToBook(copy??previous);
                Alert("已另存 "+Path.GetFileName(path)+"，原文件未改动。");
            }catch(Exception ex){Alert("无法导出蓝图，"+ex.Message);}
        }

        void UpgradePanel(){
            Section("批量替换设备档位");
            if(upgrade==null||pick==null){
                Center(body,"请重新选择蓝图",24,205,856,50,16,Gold);return;
            }
            var preview=upgrade.Review();
            bool playing=World.Playing;
            Title(body,Path.GetFileNameWithoutExtension(pick.Full),24,72,430,36,16);
            if(playing){
                HintOn(ButtonAt(body,"全部用最高档",596,72,138,36,()=>AutoUpgrade(false),0,13),"每类设备都换成当前科技已解锁的最高档");
                HintOn(ButtonAt(body,"按背包选档",742,72,138,36,()=>AutoUpgrade(true),0,13),"只换成背包里数量足够的档位，不够的保留原样");
            }else Right(body,"进入存档后可按科技和背包自动选档",470,72,410,36,13,Mute);

            var controls=Round(body,24,124,482,324,Panel,8);
            Title(controls,"设备类别",16,8,200,32,14);
            if(upgrade.Targets.Any(t=>t!=0))ButtonAt(controls,"恢复原档",370,9,98,30,delegate{
                Array.Clear(upgrade.Targets,0,upgrade.Targets.Length);
                Top("upgrade-list");Dirty();
            },0,13);
            for(int i=0;i<BlueprintUpgrade.Groups.Length;i++){
                int group=i,need=upgrade.Count(i),y=50+i*45;
                Label(controls,UpgradeFamilies[i],16,y,60,34,13,need==0?Ghost:Ice);
                if(need==0){Label(controls,"这张蓝图没有用到",122,y,328,34,12,Ghost);continue;}
                Right(controls,need+" 件",56,y,54,34,12,Mute);
                var ids=BlueprintUpgrade.Groups[i];
                Options(controls,122,y,346,34,UpgradeTiers[i],Array.IndexOf(ids,upgrade.Targets[i])+1,k=>{
                    upgrade.Targets[group]=k==0?0:ids[k-1];
                    Top("upgrade-list");Dirty();
                },13);
            }
            var list=Round(body,518,124,362,324,Panel,8);
            Title(list,"建筑变化",14,8,132,32,14);
            Right(list,"原来  →  换后",158,8,112,32,12,Ghost);
            if(playing)Right(list,"还缺",276,8,55,32,12,Ghost);
            var items=upgrade.Before.Keys.Union(preview.After.Keys)
                .OrderByDescending(id=>UpgradeCount(preview.After,id)!=UpgradeCount(upgrade.Before,id))
                .ThenBy(id=>id).ToArray();
            Rows(list,"upgrade-list",10,48,342,268,items.Length,32,(row,i)=>{
                int id=items[i],before=UpgradeCount(upgrade.Before,id),after=UpgradeCount(preview.After,id);
                bool locked=playing&&after>0&&!World.Item(id);
                int missing=playing?Math.Max(0,after-World.Have(id)):0;
                Icon(row,id,1,4,22);
                Label(row,World.Name(id),32,0,122,31,12,locked?Gold:Ice);
                Right(row,before==after?after.ToString():before+" → "+after,149,0,108,31,12,before!=after?Teal:Mute);
                if(missing>0)Right(row,missing.ToString(),261,0,59,31,12,Gold);
            });
            int unavailable=playing?preview.After.Keys.Count(id=>!World.Item(id)):0;
            int lack=playing?preview.Missing(World.Have):0;
            bool ok=preview.Changed>0;
            Label(body,!ok?"选好档位后，另存一份新蓝图":"替换 "+preview.Changed+" 件"+(lack>0?"  ·  还缺 "+lack+" 件":"")+(unavailable>0?"  ·  "+unavailable+" 种设备未解锁":""),
                24,460,856,28,14,!ok?Mute:lack>0||unavailable>0?Gold:Teal);
            Label(body,"原文件不会改动。布局和参数照旧，产能和用电会随档位变化。",24,522,460,42,12,Ghost);
            ButtonAt(body,"复制到剪贴板",542,522,140,42,ok?(Action)(()=>ExportUpgrade(true)):null,ok?0:4,14);
            ButtonAt(body,"另存副本",690,522,190,42,ok?(Action)(()=>ExportUpgrade(false)):null,ok?2:4,15);
        }
        static int UpgradeCount(System.Collections.Generic.Dictionary<int,int> counts,int item){
            int n;return counts.TryGetValue(item,out n)?n:0;
        }
    }
}
