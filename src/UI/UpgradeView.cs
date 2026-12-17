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
            Section("替换设备档位","另存副本，原文件不动");
            if(upgrade==null||pick==null){
                Center(body,"请重新选择蓝图",26,205,852,50,16,Gold);return;
            }
            var preview=upgrade.Review();
            bool playing=World.Playing;
            Title(body,Path.GetFileNameWithoutExtension(pick.Full),26,70,396,32,16);
            var byTech=ButtonAt(body,"按科技选最高档",489,69,190,34,playing?(Action)(()=>AutoUpgrade(false)):null,playing?5:4,13);
            HintOn(byTech,"每类换成已解锁的最高档");
            var byBag=ButtonAt(body,"按背包库存选档",688,69,190,34,playing?(Action)(()=>AutoUpgrade(true)):null,playing?5:4,13);
            HintOn(byBag,"每类换成背包数量够用的最高档，不够的保留原档");
            Label(body,playing?"手选档位可包含未解锁设备。背包模式会保留整类库存不足的设备。":
                "可手动选择档位。进入存档后可按科技、背包自动选择并核对缺件。",27,109,850,26,13,Mute);

            var controls=Round(body,25,147,480,317,Panel,8);
            Title(controls,"设备类别    /    件数",14,4,280,32,14);
            ButtonAt(controls,"恢复原档",365,6,102,27,delegate{
                Array.Clear(upgrade.Targets,0,upgrade.Targets.Length);
                Top("upgrade-list");Dirty();
            },0,12);
            for(int i=0;i<BlueprintUpgrade.Groups.Length;i++){
                int group=i,need=upgrade.Count(i),y=42+i*45;
                Label(controls,UpgradeFamilies[i]+"  "+need,14,y,108,33,13,need==0?Mute:Ice);
                if(need==0){Label(controls,"本图未使用",130,y,328,33,12,Mute);continue;}
                var ids=BlueprintUpgrade.Groups[i];
                Options(controls,119,y,347,33,UpgradeTiers[i],Array.IndexOf(ids,upgrade.Targets[i])+1,k=>{
                    upgrade.Targets[group]=k==0?0:ids[k-1];
                    Top("upgrade-list");Dirty();
                },13);
            }
            var list=Round(body,517,147,361,317,Panel,8);
            Title(list,"建筑变化",12,4,132,32,14);
            Right(list,"原图  →  副本",158,4,112,32,12,Mute);
            Right(list,"缺件",276,4,55,32,12,Mute);
            var items=upgrade.Before.Keys.Union(preview.After.Keys)
                .OrderByDescending(id=>UpgradeCount(preview.After,id)!=UpgradeCount(upgrade.Before,id))
                .ThenBy(id=>id).ToArray();
            Rows(list,"upgrade-list",10,42,341,265,items.Length,30,(row,i)=>{
                int id=items[i],before=UpgradeCount(upgrade.Before,id),after=UpgradeCount(preview.After,id);
                bool locked=playing&&after>0&&!World.Item(id);
                int missing=playing?Math.Max(0,after-World.Have(id)):0;
                Icon(row,id,1,4,22);
                Label(row,World.Name(id),29,0,123,29,12,locked?Gold:Ice);
                Right(row,before+" → "+after,149,0,108,29,12,before!=after?Teal:Mute);
                Right(row,playing?missing.ToString():"—",261,0,59,29,12,missing>0?Gold:Mute);
            });
            int unavailable=playing?preview.After.Keys.Count(id=>!World.Item(id)):0;
            string amounts="替换 "+preview.Changed+" 件"+(playing?"    ·    预计缺 "+preview.Missing(World.Have)+" 件":"");
            Label(body,amounts,27,471,393,32,14,Teal);
            Right(body,(unavailable>0?unavailable+" 种设备未解锁    ·    ":"")+"保留原布局及参数，产能和用电可能改变。",
                419,471,457,32,12,unavailable>0?Gold:Mute);
            Tile(body,24,507,W-48,1,LineC);
            bool ok=preview.Changed>0;
            if(!ok)Label(body,"先选择要替换的档位",27,526,300,38,13,Ghost);
            ButtonAt(body,"复制到剪贴板",459,526,197,38,ok?(Action)(()=>ExportUpgrade(true)):null,ok?0:4,14);
            ButtonAt(body,"另存副本",666,526,212,38,ok?(Action)(()=>ExportUpgrade(false)):null,ok?2:4,14);
        }
        static int UpgradeCount(System.Collections.Generic.Dictionary<int,int> counts,int item){
            int n;return counts.TryGetValue(item,out n)?n:0;
        }
    }
}
