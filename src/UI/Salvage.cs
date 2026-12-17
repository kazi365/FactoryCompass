using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    public sealed partial class Assistant {

        void SalvageView(){
            Section("黑雾回收","掉落物回收");
            Label(body,"基站",24,68,54,30,13,Mute);
            Options(body,75,68,223,30,new[]{"1 站","2 站","3 站","4 站"},recoveryUi.Collectors-1,k=>{recoveryUi.Collectors=k+1;Dirty();},13);
            Options(body,315,68,243,30,new[]{"同料共线","各站独立"},recoveryUi.OwnPorts?1:0,k=>{recoveryUi.OwnPorts=k==1;Dirty();},13);
            Label(body,"预留格",583,68,82,30,13,Mute);
            var keepHint=Box(body,"Hint",583,68,80,30);
            Fill(keepHint,UnityEngine.Color.clear,true);
            HintOn(keepHint,"每种出货物品在基站里预留的格数");
            Options(body,666,68,213,30,new[]{"关","1 格","4 格"},recoveryUi.KeepSlots==4?2:recoveryUi.KeepSlots,k=>{recoveryUi.KeepSlots=k==2?4:k;Dirty();},13);
            Label(body,"出货  "+recoveryUi.SalvageGoods.Count+" / 6",24,107,106,30,13,Ice);
            var fogSix=ButtonAt(body,"黑雾六种",126,107,100,29,delegate{
                recoveryUi.SalvageGoods.Clear();recoveryUi.SalvageGoods.AddRange(Enumerable.Range(GameIds.DarkFogMatrix, GameIds.FogDropCount));Top("loot");Dirty();
            },5,13);
            HintOn(fogSix,"换成黑雾特有的 6 种掉落物");
            ButtonAt(body,"清空",233,107,65,29,delegate{recoveryUi.SalvageGoods.Clear();Top("loot");Dirty();},5,13);
            var catalogIds=Enumerable.Range(GameIds.DarkFogMatrix, GameIds.FogDropCount).Concat(LDB.items.dataArray
                .Where(x=>x!=null&&x.ID>=GameIds.IronOre&&x.ID<=1499&&x.EnemyDropCount>0&&x.EnemyDropLevel>=0)
                .OrderBy(x=>x.EnemyDropLevel).ThenBy(x=>x.ID).Select(x=>x.ID)).Distinct().ToList();
            Grid(body,"loot",24,144,274,264,catalogIds.Count,8,33,(slot,i,width)=>{
                int id=catalogIds[i],index=recoveryUi.SalvageGoods.IndexOf(id);
                bool on=index>=0;
                var card=Round(slot,0,0,width,30,on?C(0x20615f):RowTone(i/8),4);
                if(on)Tile(card,3,27,width-6,2,Teal);
                Icon(card,id,(width-22)/2,3,22);
                string name=World.Name(id);
                HintOn(card,name+(on?"   ·   点击取消":"   ·   点击加入出货"));
                ActionOn(card,delegate{
                    if(!recoveryUi.SalvageGoods.Remove(id)){
                        if(recoveryUi.SalvageGoods.Count>=6){Alert("每站最多六路，点亮的材料可取消后替换。");return;}
                        recoveryUi.SalvageGoods.Add(id);
                    }
                    Dirty();
                });
            });
            Label(body,"传送带",24,420,67,30,13,Mute);
            Options(body,91,420,207,30,new[]{"自动","I","II","III"},recoveryUi.SalvageBelt,k=>{recoveryUi.SalvageBelt=k;Dirty();},13);
            Label(body,"分拣器",24,457,67,30,13,Mute);
            Options(body,91,457,207,30,new[]{"自动","I","II","III","IV"},recoveryUi.SalvageArm,k=>{recoveryUi.SalvageArm=k;Dirty();},13);
            var map=Border(body,315,107,564,301,Ink,LineC,10);
            Label(body,recoveryUi.OwnPorts?"各站从两侧独立接出，适合单种掉落较多时使用。":"同种共用一条带，从图上沿接走。堵带时换高速带或改独立。",316,416,561,31,13,Blue);
            Label(body,"接电后开启各站自动拾取，核对范围和拾取过滤。预留格不能阻止其他物品入库。",316,453,564,32,12,Mute);
            Rule();
            if(recoveryUi.SalvageGoods.Count==0){Center(map,"点左侧材料，最多选 6 种",24,113,513,60,14,Mute);return;}
            bool known=World.Item(GameIds.AnalysisBase)&&World.Item(GameIds.TeslaTower)&&
                (recoveryUi.SalvageBelt==0?Stock.Belts.Any(World.Item):World.Item(GameIds.Belt(recoveryUi.SalvageBelt)))&&
                (recoveryUi.SalvageArm==0?Stock.Arms.Any(World.Item):World.Item(GameIds.Sorter(recoveryUi.SalvageArm)));
            var st=Snapshot(1,0);st.BeltTier=recoveryUi.SalvageBelt;st.ArmTier=recoveryUi.SalvageArm;
            if(!known){st.Unlocked=id=>true;st.InGame=false;}
            BlueprintData bp;
            try{bp=new Layout(st).Salvage(recoveryUi.SalvageGoods.ToArray(),recoveryUi.Collectors,!recoveryUi.OwnPorts,recoveryUi.KeepSlots);}
            catch(Exception ex){Center(map,ex.Message,20,118,520,54,14,Gold);return;}
            int count=recoveryUi.SalvageGoods.Count*(recoveryUi.OwnPorts?recoveryUi.Collectors:1);
            string saved=!recoveryUi.OwnPorts&&recoveryUi.Collectors>1?"（共线省 "+(recoveryUi.Collectors-1)*count+" 个）":"";
            Label(map,count+" 个出口"+saved+"    ·    "+bp.buildings.Length+" 件    ·    "+bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",13,5,441,30,13,Ice);
            ButtonAt(map,"放大",472,6,78,28,()=>OpenLarge(bp),1,13);
            Tile(map,12,40,537,1,LineC);
            Tile(map,148,48,1,240,LineC);
            Label(map,"出货顺序   ·   点选取消",12,50,133,27,12,Mute);
            for(int m=0;m<recoveryUi.SalvageGoods.Count;m++){
                int id=recoveryUi.SalvageGoods[m];
                var entry=Round(map,9,82+34*m,132,30,RowTone(m),4);
                Icon(entry,id,4,4,22);Label(entry,World.Name(id),30,0,98,30,12,Ice);
                ActionOn(entry,delegate{recoveryUi.SalvageGoods.Remove(id);Dirty();});
            }
            PaintPlan(map,bp,155,46,396,247,false);
            bool fits=!World.Playing||World.Fits(bp.buildings.Length);
            string status=!known?"设备未解锁，可存参考图":!World.Playing?"主菜单试排":!fits?"蓝图超出本档上限 "+World.Limit:st.Miss==0?"背包已备齐":"背包缺 "+st.Miss+" 件";
            Label(body,status,27,510,250,29,13,!known||!fits||st.Miss>0?Gold:Mute);
            Label(body,"传送带 "+Stock.Belts.Sum(id=>st.Used.ContainsKey(id)?st.Used[id]:0)+" 段    分拣器 "+recoveryUi.SalvageGoods.Count*recoveryUi.Collectors+" 个    电塔 "+(recoveryUi.Collectors+1)+" 座",27,538,459,29,12,Mute);
            ButtonAt(body,"保存蓝图",512,517,164,43,delegate{
                bool added=WritePage(bp,"黑雾回收",bp.shortDesc+" ");
                catalog.Scan();Alert(added?"已保存到「我的定制／黑雾回收」":"已保存过同一布局");
            },World.Playing?1:2,14);
            bool place=known&&fits&&World.Playing;
            ButtonAt(body,World.Playing?"预览放置":"进档后可放置",689,517,184,43,place?(Action)(()=>PreviewPage(bp)):null,place?2:4,14);
        }
    }
}
