using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        ShopPlan shopResult;
        Dictionary<int,LocalFeed> shopFeeds=new Dictionary<int,LocalFeed>();
        readonly HashSet<int> shopSelf=new HashSet<int>(),shopFolded=new HashSet<int>();
        // Exact recipe IDs are shared by the shelves, independent of the line calculator.
        readonly Dictionary<int,int> shopRecipes=new Dictionary<int,int>();
        Action shopUndo;
        bool ShopEdited {get{return buy.Count+shopSelf.Count+shopRecipes.Count>0;}}
        int ShopRecipe(int id){int recipe;return shopRecipes.TryGetValue(id,out recipe)?recipe:0;}
        int shopTab;

        // The selector sets defaults. Only "恢复自动" clears material choices.
        int shopMode;
        bool wideShopTowers;
        static readonly string[] ShopLabels={"自动","原矿优先","零件总线","配送箱","行星物流塔","星际物流塔"};
        static int ShopDevice(int mode){
            return mode==3?GameIds.Dispenser:mode==4?GameIds.PLS:GameIds.ILS;
        }
        void ShopSelector(){
            int actual=shopResult==null?0:sheets.TowerIn?3+shopResult.Stock.Dock:sheets.Bots?3:
                shopResult.External.Count==0?1:2;
            string caption=ShopLabels[shopMode];
            if(shopMode==0&&actual>0)caption+=" · "+(actual<=2?ShopPlanner.FeedName(sheets.Layouts.Strips[0].Feeds):ShopLabels[actual]);
            else if(shopMode>0&&ShopEdited)caption+=" · 已调整";
            Selector(body,198,75,235,34,caption,delegate{
                var entries=new List<MenuEntry>();
                for(int i=0;i<ShopLabels.Length;i++){
                    int k=i;
                    if(i>=3&&World.Playing&&(!World.Item(ShopDevice(i))||i==3&&!GameMain.history.dispenserUnlocked))continue;
                    entries.Add(new MenuEntry(ShopLabels[k],delegate{
                        if(shopMode!=k)ChangeShopRoute(()=>shopMode=k);
                    },shopMode==k));
                }
                if(shopMode>=4||actual>=4||wideShopTowers)
                    entries.Add(new MenuEntry("保守塔距（18 / 28 格）",delegate{
                        ChangeShopRoute(()=>wideShopTowers=!wideShopTowers);
                    },wideShopTowers));
                return entries;
            });
        }
        IEnumerable<int> ShopModes(Stock s){
            if(shopMode!=0){yield return shopMode;yield break;}
            if(s.InGame){
                foreach(int mode in new[]{4,5,3}){
                    int id=ShopDevice(mode);
                    if(s.Unlocked(id)&&s.Bag(id)>0&&(mode!=3||s.CanDeliver))yield return mode;
                }
            }
            yield return 0;
        }
        void ResetShopRoute(){
            shopMode=0;wideShopTowers=false;
            shopTab=0;shopSelf.Clear();shopFolded.Clear();shopRecipes.Clear();shopUndo=null;shopResult=null;
            Top("shop-tree");Top("shop-feed");
        }
        void SetShopFeed(int id,bool external){
            ChangeShopRoute(delegate{
                if(id==0){buy.Clear();shopSelf.Clear();shopFolded.Clear();shopRecipes.Clear();return;}
                if(external){shopSelf.Remove(id);buy.Add(id);}
                else{buy.Remove(id);shopSelf.Add(id);}
                shopFolded.Remove(id);
            });
        }
        void ChooseShopRecipe(int id,int recipe){
            if(ShopRecipe(id)==recipe&&(recipe==0||!buy.Contains(id)))return;
            if(recipe!=0){
                var f=planner.Recipes[id].FirstOrDefault(r=>r.Id==recipe);
                if(f==null||IngredientRestriction(id,f,true)!=""){Alert("该配方当前无法在超市使用");return;}
            }
            ChangeShopRoute(delegate{
                if(recipe==0)shopRecipes.Remove(id);
                else{shopRecipes[id]=recipe;buy.Remove(id);}
                shopFolded.Remove(id);
            });
        }
        Action CaptureShopRoute(){
            var before=new HashSet<int>(buy);
            var prior=new HashSet<int>(shopSelf);
            var folded=new HashSet<int>(shopFolded);
            var recipes=new Dictionary<int,int>(shopRecipes);
            int mode=shopMode;
            bool wide=wideShopTowers;
            return delegate{
                shopMode=mode;wideShopTowers=wide;
                buy.Clear();buy.UnionWith(before);shopSelf.Clear();shopSelf.UnionWith(prior);
                shopFolded.Clear();shopFolded.UnionWith(folded);
                shopRecipes.Clear();foreach(var pair in recipes)shopRecipes.Add(pair.Key,pair.Value);
            };
        }
        void ChangeShopRoute(Action edit,bool undo=false){
            var before=shopResult!=null?CaptureShopRoute():null;
            var previous=shopUndo;
            edit();
            ComputePlan(true);
            if(before==null)return;
            shopUndo=undo?null:before;
            Action<string> restore=reason=>{
                before();shopUndo=previous;
                ComputePlan(true);
                Alert(reason+" 已保留原路线。");
            };
            if(shopSearch!=null)shopSearch.Rejected=restore;
            else if(shopResult==null)restore(planIssue);
        }
        sealed class ShopLine {
            internal Need Node;
            internal int Parent,Depth;
            internal double Quantity;
            internal bool Root,Shared,Branch;
        }
        void ShopChildren(Need p,double amount,int depth,List<ShopLine> rows,HashSet<int> seen,
            ShopDemand counts,Dictionary<int,double> used,bool visible){
            double cycles=counts.Allocate(p,amount,used);
            if(cycles<=0)return;
            visible=visible&&!shopFolded.Contains(p.Id);
            for(int j=0;j<p.Recipe.In.Length;j++){
                var c=chain.Nodes[p.Recipe.In[j]];
                double qty=cycles*p.Recipe.Qty[j];
                bool shared=c.IsFinal||c.Recipe!=null&&!seen.Add(c.Id);
                bool branch=c.Recipe!=null;
                if(visible)rows.Add(new ShopLine{Node=c,Depth=depth,Parent=p.Id,Shared=shared,Branch=branch,Quantity=qty});
                // Keep allocation stable even when the player collapses a row.
                if(branch)ShopChildren(c,qty,depth+1,rows,seen,counts,used,visible);
            }
        }
        void ShopRoute(){
            var tree=Round(body,893,70,318,545,Panel,11);
            TabStrip(tree,7,5,304,34,new[]{"合成路线","进料合计"},shopTab,k=>{shopTab=k;Dirty();});
            if(shopResult==null||sheets==null||chain==null){
                Center(tree,shopSearch!=null?"正在核对供料和产量…":"调整目标后重新计算用量",14,188,290,35,15,Mute);
                if(shopSearch==null&&ShopEdited)
                    ButtonAt(tree,"恢复自动",104,236,110,30,()=>SetShopFeed(0,false),1,13);
                return;
            }
            var counts=new ShopDemand(chain,sheets.Shelf);
            bool totals=shopTab==1;
            string basis=counts.Batch?"本批用量  ·  件":"每分钟用量";
            Label(tree,basis,14,42,116,31,13,Blue);
            if(shopUndo!=null)
                ButtonAt(tree,"撤销调整",132,44,78,27,()=>ChangeShopRoute(shopUndo,true),1,12);
            if(ShopEdited)
                ButtonAt(tree,"恢复自动",214,44,90,27,()=>SetShopFeed(0,false),5,12);
            else Right(tree,"进料 "+counts.Incoming.Count+" 种",212,42,91,31,12,Mute);
            var lines=new List<ShopLine>();
            if(totals){
                foreach(var pair in counts.Incoming.OrderByDescending(k=>k.Value).ThenBy(k=>k.Key))
                    lines.Add(new ShopLine{Node=chain.Nodes[pair.Key],Quantity=pair.Value});
            }else{
                var seen=new HashSet<int>();var used=new Dictionary<int,double>();
                foreach(var n in chain.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id)){
                    lines.Add(new ShopLine{Node=n,Root=true,Branch=true,Quantity=counts.Goals[n.Id]});
                    ShopChildren(n,counts.Goals[n.Id],1,lines,seen,counts,used,true);
                }
            }
            Rows(tree,totals?"shop-feed":"shop-tree",9,80,300,396,lines.Count,33,(host,i)=>{
                var line=lines[i];
                DrawShopLine(host,line,counts,totals);
            },false);
            Tile(tree,13,484,292,1,LineC);
            int assumed=shopResult.Required;
            string note=sheets.TowerIn?"物流塔 × "+sheets.Docks+"，每种材料一个需求槽":
                sheets.Bots?"同星配送，每种材料一个需求箱":
                ShopPlanner.FeedName(counts.Incoming.Keys)+" · 每种材料一个带头";
            if(sheets.TowerIn&&sheets.Docks>1)
                note="物流塔 × "+sheets.Docks+" · "+(Layout.CompactTowers(sheets.Layouts.Pages[0])?Layout.EquatorAdvice:"已用保守塔距");
            if(shopResult.OrePreviewParts>0)
                note="外接 "+shopResult.External.Count+" 种零件 · 纯原矿图 "+shopResult.OrePreviewParts+" 件超限";
            Label(tree,note,13,487,293,26,12,Blue);
            // Smelted silicon is no longer an inlet. Keep its source control
            // outside the totals so the stone row remains an actual stone bill.
            Need silicon;
            if(totals&&chain.Nodes.TryGetValue(GameIds.SiliconOre,out silicon)&&
                silicon.Recipe!=null&&ShopHasRecipes(silicon)){
                var source=Round(tree,13,512,122,29,Strip,5);
                Label(source,"硅石",8,0,30,29,12,Ice);
                Action open=IngredientButton(source,42,silicon.Id,false,silicon.Recipe.Id,true);
                Center(source,"冶炼",79,0,38,29,12,Teal);
                ActionOn(source,open);
                if(assumed>0)Right(tree,"确认 "+assumed+" 种外供",143,512,160,29,12,Gold);
                return;
            }
            bool recipes=lines.Any(l=>ShopHasRecipes(l.Node));
            string help=lines.Any(l=>l.Node.Id==GameIds.SiliconOre&&ShopHasRecipes(l.Node))?
                "点硅石「来源」切换采集或石矿冶炼":recipes?"配方全超市共用，点名称切换供料":"点材料名切换自制或外接";
            if(assumed>0)help+=" · 确认 "+assumed+" 种外供";
            else if(!recipes)help+="，箭头展开工序";
            Label(tree,help,13,510,293,26,12,assumed>0?Gold:Mute);
        }
        bool ShopHasRecipes(Need n){
            return !n.IsFinal&&ShopPlanner.CanSelectRecipe(n.Id)&&(n.Recipe!=null||n.Import>1e-7)&&
                planner.HasIngredientChoices(n.Id);
        }
        void DrawShopLine(RectTransform host,ShopLine line,ShopDemand counts,bool totals){
            var n=line.Node;int id=n.Id;
            bool open=!shopFolded.Contains(id);
            LocalFeed feed;
            if(!shopFeeds.TryGetValue(id,out feed))feed=new LocalFeed();
            double need=n.Import;
            bool external=n.Recipe==null&&need>1e-7,localSource=external&&feed.Covers(need);
            bool choose=ShopHasRecipes(n),silicon=choose&&id==GameIds.SiliconOre;
            bool toggle=silicon||!n.IsFinal&&ShopPlanner.Component(id)&&planner.Recipes.ContainsKey(id)&&(n.Recipe!=null||external);
            int gap=Math.Min(line.Depth,4)*9;
            int width=(int)host.sizeDelta.x-gap;
            string status=silicon?(external?"采集":"冶炼"):line.Root?"成品":line.Shared?"共用":n.Recipe!=null?"自制":
                !external?"副产":localSource?"本星":id<=GameIds.LastRawResource?"采集":"外接";
            Color tone=line.Root||localSource?Teal:external&&id>GameIds.LastRawResource?Gold:n.Recipe!=null?Blue:Mute;
            if(gap>0){Tile(host,gap-6,0,1,16,LineC);Tile(host,gap-6,16,6,1,LineC);}
            var cell=Round(host,gap,1,width,30,line.Root?Selected:localSource?C(0x154548):Strip,5);
            Action fold=delegate{if(!shopFolded.Remove(id))shopFolded.Add(id);Dirty();};
            if(line.Branch){
                var box=Round(cell,0,0,23,30,Ink,5);
                Stroke(box,open?9:11,open?15:13,7,2,-45,Mute);
                Stroke(box,open?14:11,open?15:18,7,2,45,Mute);
                ActionOn(box,fold);
            }
            int icon=line.Branch?25:4;
            Icon(cell,id,icon,5,20);
            Label(cell,World.Name(id),icon+24,0,width-icon-(choose?164:126),30,12,line.Root?Teal:Ice);
            Action openMenu=choose?IngredientButton(cell,width-138,id,external,n.Recipe==null?0:n.Recipe.Id,true):null;
            Right(cell,CompactRate(line.Quantity),width-102,0,59,30,12,Ice);
            if(toggle){
                bool manual=silicon?!external:buy.Contains(id)||shopSelf.Contains(id);
                var badge=Round(cell,width-40,3,36,24,manual?Selected:Ink,5);
                Center(badge,status,0,0,36,24,12,tone);
                ActionOn(cell,silicon?openMenu:()=>SetShopFeed(id,!external));
            }else{
                Right(cell,status,width-41,0,35,30,12,tone);
                if(line.Root)ActionOn(cell,fold);
            }
            DataHint(cell,delegate{
                string unit=counts.Batch?" 件":" / 分";
                var info=new HintInfo{Title=World.Name(id),Item=id,Status=status};
                if(line.Parent!=0)info.Add("本支用量",Num(line.Quantity)+unit);
                if(n.IsFinal)info.Add(counts.Batch?"成品入箱":"成品目标",Num(counts.Goals[id])+unit);
                info.Add("全部工序合计",Num(counts.Total[id])+unit);
                if(external){
                    info.Add("图外接入",Num(PlantBalance.At(counts.Incoming,id))+unit);
                    if(feed.Measured)info.Add("本星可供",Num(feed.Available)+" / 分");
                    var parts=sheets.Layouts.Pages[0].buildings;
                    double belt=ChainSheets.ShopLaneRate(parts,id);
                    if(belt>0)info.Add("单层带速",Num(belt/60)+" 件/秒");
                    if(counts.Batch&&ShopPlanner.Raw(id))
                        info.Add("设备满负荷进料",Num(sheets.ShopDraw(shopResult.Chain,id))+" / 分");
                    var arm=parts.Where(a=>Stock.Arms.Contains(a.itemId)&&a.filterId==id)
                        .OrderBy(a=>ArmTransport.Rate(shopResult.Stock,a)).FirstOrDefault();
                    if(arm!=null)info.Add("最慢单臂 "+ArmTransport.Span(arm)+" 格",
                        (ArmTransport.Rate(shopResult.Stock,arm)/60).ToString("0.##")+" 件/秒");
                }else if(n.Recipe!=null&&sheets.Units.ContainsKey(id)){
                    info.Add(choose?(ShopRecipe(id)>0?"指定配方":"自动配方"):"配方",World.RecipeName(n.Recipe.Id));
                    info.Add("图内设备",sheets.Units[id].Count+" 台");
                    int first;
                    if(n.IsFinal&&sheets.Trial!=null&&sheets.Trial.First.TryGetValue(id,out first))
                        info.Add("预计首件入箱",ShopDuration(first));
                }
                if(toggle)info.Action=external?"点击改为自制，所有货架共用":"点击改为外接，所有货架共用";
                if(choose)info.Action=silicon?"点「来源」切换，所有货架共用":
                    external?"选配方改为自制，所有货架共用":"点「配方」切换，所有货架共用";
                return info;
            });
        }
    }
}
