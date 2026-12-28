using System;
using System.Collections.Generic;
using System.Linq;
namespace FactoryCompass {
    public sealed partial class Assistant {

        void SalvageView(){
            Section("黑雾回收",World.Playing?"":"主菜单试算");
            Label(body,"基站",24,72,40,34,13,Mute);
            Options(body,68,72,234,34,new[]{"1 站","2 站","3 站","4 站"},recoveryUi.Collectors-1,k=>{recoveryUi.Collectors=k+1;Dirty();},13);
            Label(body,"出口",320,72,40,34,13,Mute);
            Options(body,364,72,216,34,new[]{"同料共线","各站独立"},recoveryUi.OwnPorts?1:0,k=>{recoveryUi.OwnPorts=k==1;Dirty();},13);
            Label(body,"每种预留",604,72,66,34,13,Mute);
            Options(body,674,72,206,34,new[]{"不留","1 格","4 格"},recoveryUi.KeepSlots==4?2:recoveryUi.KeepSlots,k=>{recoveryUi.KeepSlots=k==2?4:k;Dirty();},13);
            Label(body,"要收的材料  "+recoveryUi.SalvageGoods.Count+" / 6",24,120,130,30,13,Ice);
            var native=Enumerable.Range(GameIds.DarkFogMatrix, GameIds.FogDropCount);
            if(!native.SequenceEqual(recoveryUi.SalvageGoods))ButtonAt(body,"黑雾特产",154,120,86,30,delegate{
                recoveryUi.SalvageGoods.Clear();recoveryUi.SalvageGoods.AddRange(native);Top("loot");Dirty();
            },0,13);
            if(recoveryUi.SalvageGoods.Count>0)ButtonAt(body,"清空",248,120,54,30,delegate{recoveryUi.SalvageGoods.Clear();Top("loot");Dirty();},5,13);
            var catalogIds=Enumerable.Range(GameIds.DarkFogMatrix, GameIds.FogDropCount).Concat(LDB.items.dataArray
                .Where(x=>x!=null&&x.ID>=GameIds.IronOre&&x.ID<=1499&&x.EnemyDropCount>0&&x.EnemyDropLevel>=0)
                .OrderBy(x=>x.EnemyDropLevel).ThenBy(x=>x.ID).Select(x=>x.ID)).Distinct().ToList();
            Grid(body,"loot",24,160,278,252+Taller,catalogIds.Count,7,40,(slot,i,width)=>{
                int id=catalogIds[i],index=recoveryUi.SalvageGoods.IndexOf(id);
                bool on=index>=0;
                var card=Round(slot,0,0,width,36,on?Selected:Panel,6);
                if(on)Tile(card,6,33,width-12,2,Teal);
                Icon(card,id,(width-24)/2,5,24);
                string name=World.Name(id);
                HintOn(card,name+(on?"  ·  点击取消":"  ·  点击加入出货"));
                ActionOn(card,delegate{
                    if(!recoveryUi.SalvageGoods.Remove(id)){
                        if(recoveryUi.SalvageGoods.Count>=6){Alert("每站最多六路，点亮的材料可取消后替换。");return;}
                        recoveryUi.SalvageGoods.Add(id);
                    }
                    Dirty();
                });
            });
            Label(body,"传送带",24,424+Taller,60,34,13,Mute);
            Options(body,84,424+Taller,218,34,new[]{"自动","I","II","III"},recoveryUi.SalvageBelt,k=>{recoveryUi.SalvageBelt=k;Dirty();},13);
            Label(body,"分拣器",24,468+Taller,60,34,13,Mute);
            Options(body,84,468+Taller,218,34,new[]{"自动","I","II","III","集装"},recoveryUi.SalvageArm,k=>{recoveryUi.SalvageArm=k;Dirty();},13);
            var map=Round(body,320,120,560+Wider,328+Taller,Ink,9);
            Label(body,recoveryUi.OwnPorts?"每个基站从两侧单独接出，适合某种掉落特别多的时候。":"同种材料共用一条传送带，从图的上沿接走。堵带时换高速带，或改成各站独立。",322,454+Taller,558+Wider,24,12,Mute);
            Label(body,"放好通电后，给每个基站打开自动拾取。预留格不能阻止其他物品入库。",322,478+Taller,558+Wider,24,12,Mute);
            if(recoveryUi.SalvageGoods.Count==0){Center(map,"点左侧的材料，最多选 6 种",24,130,512+Wider,60,14,Mute);return;}
            bool known=World.Item(GameIds.AnalysisBase)&&World.Item(GameIds.TeslaTower)&&
                (recoveryUi.SalvageBelt==0?Stock.Belts.Any(World.Item):World.Item(GameIds.Belt(recoveryUi.SalvageBelt)))&&
                (recoveryUi.SalvageArm==0?Stock.Arms.Any(World.Item):World.Item(GameIds.Sorter(recoveryUi.SalvageArm)));
            var st=Snapshot(1,0);st.BeltTier=recoveryUi.SalvageBelt;st.ArmTier=recoveryUi.SalvageArm;
            if(!known){st.Unlocked=id=>true;st.InGame=false;}
            BlueprintData bp;
            try{bp=new Layout(st).Salvage(recoveryUi.SalvageGoods.ToArray(),recoveryUi.Collectors,!recoveryUi.OwnPorts,recoveryUi.KeepSlots);}
            catch(Exception ex){Center(map,ex.Message,20,118,520+Wider,54,14,Gold);return;}
            int count=recoveryUi.SalvageGoods.Count*(recoveryUi.OwnPorts?recoveryUi.Collectors:1);
            Label(map,count+" 个出口  ·  "+bp.buildings.Length+" 件  ·  "+bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",14,5,440,32,13,Ice);
            ButtonAt(map,"放大",480+Wider,7,70,28,()=>OpenLarge(bp),0,13);
            for(int m=0;m<recoveryUi.SalvageGoods.Count;m++){
                int id=recoveryUi.SalvageGoods[m];
                var entry=Round(map,10,46+38*m,138,34,Panel,6);
                Icon(entry,id,7,6,22);Label(entry,World.Name(id),35,0,80,34,12,Ice);
                Center(entry,"×",114,0,22,34,14,Ghost);
                HintOn(entry,World.Name(id)+"  ·  点击取消");
                ActionOn(entry,delegate{recoveryUi.SalvageGoods.Remove(id);Dirty();});
            }
            PaintPlan(map,bp,156,42,394+Wider,276+Taller,false);
            bool fits=!World.Playing||World.Fits(bp.buildings.Length);
            string status=!known?"设备未解锁，可存参考图":!World.Playing?"主菜单试排":!fits?"蓝图超出本档上限 "+World.Limit:st.Miss==0?"背包已备齐":"背包缺 "+st.Miss+" 件";
            Label(body,status,24,516+Taller,300,26,14,!known||!fits||st.Miss>0?Gold:Teal);
            Label(body,"传送带 "+Stock.Belts.Sum(id=>st.Used.ContainsKey(id)?st.Used[id]:0)+"  ·  分拣器 "+recoveryUi.SalvageGoods.Count*recoveryUi.Collectors+"  ·  电力感应塔 "+(recoveryUi.Collectors+1),24,541+Taller,420,24,12,Mute);
            bool place=known&&fits&&World.Playing;
            ButtonAt(body,"保存蓝图",(World.Playing?474:690)+Wider,522+Taller,World.Playing?104:190,42,delegate{
                bool added=WritePage(bp,"黑雾回收",bp.shortDesc+" ");
                catalog.Scan();Alert(added?"已保存到「我的定制／黑雾回收」":"已保存过同一布局");
            },World.Playing?0:2,14);
            if(!World.Playing){Right(body,OnlyInGame,402+Wider,522+Taller,276,42,13,Mute);return;}
            HintOn(ButtonAt(body,"自己选位置",586+Wider,522+Taller,96,42,place?(Action)(()=>PreviewPage(bp)):null,place?0:4,14),HandTip);
            BuildButtons(690+Wider,522+Taller,"建造",place?(Action)(()=>BuildHere("黑雾回收",new[]{bp})):null,place?(Action)(()=>PickSite("黑雾回收",new[]{bp})):null,15);
        }
    }
}
