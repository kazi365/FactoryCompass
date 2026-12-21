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
        int shopTab,shopView,shopFocus;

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
            Label(body,"供料路线",481,11,66,37,13,Mute);
            Selector(body,548,13,217,33,caption,delegate{
                var entries=new List<MenuEntry>();
                for(int i=0;i<ShopLabels.Length;i++){
                    int k=i;
                    bool enabled=i<3||!World.Playing||World.Item(ShopDevice(i))&&(i!=3||GameMain.history.dispenserUnlocked);
                    entries.Add(new MenuEntry(ShopLabels[k],!enabled?null:(Action)delegate{
                        if(shopMode!=k)ChangeShopRoute(()=>shopMode=k);
                    },shopMode==k,i>=3?ShopDevice(k):0,enabled?"":"未解锁"));
                }
                if(shopMode>=4||actual>=4||wideShopTowers)
                    entries.Add(new MenuEntry("保守塔距（18 / 28 格）",delegate{
                        ChangeShopRoute(()=>wideShopTowers=!wideShopTowers);
                    },wideShopTowers));
                return entries;
            },0,250);
            if(shopMode>=4||actual>=4||wideShopTowers)
                ButtonAt(body,wideShopTowers?"保守塔距 ✓":"保守塔距",775,13,105,33,
                    ()=>ChangeShopRoute(()=>wideShopTowers=!wideShopTowers),wideShopTowers?1:0,13);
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
            shopTab=shopView=shopFocus=0;shopSelf.Clear();shopFolded.Clear();shopRecipes.Clear();shopUndo=null;shopResult=null;
            shopKinds.Clear();
            Top("shop-tree");Top("shop-feed");Top("shop-level");Top("shop-chips");Top("shop-local");Top("shop-inlets");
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
            int mode=shopMode,tab=shopTab,view=shopView,focus=shopFocus;
            bool wide=wideShopTowers;
            return delegate{
                shopMode=mode;wideShopTowers=wide;shopTab=tab;shopView=view;shopFocus=focus;
                buy.Clear();buy.UnionWith(before);shopSelf.Clear();shopSelf.UnionWith(prior);
                shopFolded.Clear();shopFolded.UnionWith(folded);
                shopRecipes.Clear();foreach(var pair in recipes)shopRecipes.Add(pair.Key,pair.Value);
            };
        }
        void ChangeShopRoute(Action edit,bool undo=false){
            var before=shopResult!=null?CaptureShopRoute():null;
            var previous=shopUndo;
            edit();
            shopFocus=0;Top("shop-chips");Top("shop-inlets");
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
            internal int Parent,Depth,Level;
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
        void FocusShopInlet(int id){
            shopFocus=shopFocus==id?0:id;
            shopView=0;shopTab=2;
            Top("shop-feed");Dirty();
        }
        void ShopRoute(){
            int w=ShopRightWidth;
            var tree=Border(body,WorkWidth-w-20,66,w,597,Panel,LineC,6);
            TabStrip(tree,6,4,w-14,33,new[]{"合成路线","本星产能"},shopView,k=>{shopView=k;Dirty();});
            if(shopResult==null||sheets==null||chain==null){
                Center(tree,shopSearch!=null?"正在核对供料和产量…":"调整目标后重新计算用量",13,184,w-26,38,15,Mute);
                if(shopSearch==null&&ShopEdited)
                    ButtonAt(tree,"恢复自动",(w-110)/2,238,110,32,()=>SetShopFeed(0,false),1,13);
                return;
            }
            var counts=new ShopDemand(chain,sheets.Shelf);
            if(shopView==1){ShopLocal(tree,w,counts);return;}
            var inlets=counts.Incoming.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).ToArray();
            Label(tree,"外部入口  ·  "+inlets.Length,12,41,w-155,26,13,Ice,TextAnchor.MiddleLeft,true);
            Right(tree,counts.Batch?"本批用量 / 件":"需求量 / 分",w-139,41,125,26,12,Blue);
            int height=Math.Min(3,(inlets.Length+1)/2)*28;
            Grid(tree,"shop-chips",10,71,w-22,height,inlets.Length,2,28,(host,i,width)=>{
                int id=inlets[i].Key;double value=inlets[i].Value;
                bool ore=ShopPlanner.Raw(id),focused=shopFocus==id;
                var chip=Border(host,0,0,width,25,focused?Selected:ore?Strip:AmberBg,focused?Teal:ore?LineC:AmberLine,4);
                Icon(chip,id,3,3,18);
                Label(chip,World.Name(id),24,0,width-74,23,12,Ice);
                Right(chip,CompactRate(value),width-50,0,44,23,12,ore?Blue:Gold);
                ActionOn(chip,()=>FocusShopInlet(id));
                HintOn(chip,World.Name(id)+"  "+Num(value)+(counts.Batch?" 件":" / 分")+" · 点击定位进料");
            },false);
            int y=80+height;
            Options(tree,10,y,w-22,29,new[]{"按等级","配方树","进料合计"},shopTab,k=>{
                shopTab=k;shopFocus=0;Dirty();
            },12);
            bool totals=shopTab==2;
            var lines=new List<ShopLine>();
            if(totals){
                foreach(var pair in inlets.OrderByDescending(p=>p.Key==shopFocus))
                    lines.Add(new ShopLine{Node=chain.Nodes[pair.Key],Quantity=pair.Value});
            }else if(shopTab==1){
                var seen=new HashSet<int>();var used=new Dictionary<int,double>();
                foreach(var n in chain.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id)){
                    lines.Add(new ShopLine{Node=n,Root=true,Branch=true,Quantity=counts.Goals[n.Id]});
                    ShopChildren(n,counts.Goals[n.Id],1,lines,seen,counts,used,true);
                }
            }else{
                // Count each shared process once. The order is topological,
                // so each ingredient has a level before its consumers.
                var levels=new Dictionary<int,int>();
                foreach(var n in chain.Active.Reverse()){
                    int level=n.Recipe==null?1:1+n.Recipe.In.Select(id=>levels.ContainsKey(id)?levels[id]:1).DefaultIfEmpty(0).Max();
                    levels[n.Id]=level;
                    double quantity;
                    if(counts.Total.TryGetValue(n.Id,out quantity))
                        lines.Add(new ShopLine{Node=n,Root=n.IsFinal,Level=level,Quantity=quantity});
                }
                lines=lines.OrderByDescending(r=>r.Level).ThenBy(r=>r.Node.Id).ToList();
            }
            y+=37;
            Rows(tree,totals?"shop-feed":shopTab==1?"shop-tree":"shop-level",9,y,w-20,494-y,lines.Count,33,
                (host,i)=>DrawShopLine(host,lines[i],counts,totals),false);
            Tile(tree,11,501,w-24,1,LineC);
            string note=sheets.TowerIn?"物流塔 × "+sheets.Docks+"，每种材料一个需求槽":
                sheets.Bots?"同星配送，每种材料一个需求箱":
                ShopPlanner.FeedName(counts.Incoming.Keys)+" · 每种材料一个带头";
            if(sheets.TowerIn&&sheets.Docks>1)
                note="物流塔 × "+sheets.Docks+" · "+(Layout.CompactTowers(sheets.Layouts.Pages[0])?Layout.EquatorAdvice:"已用保守塔距");
            if(shopResult.OrePreviewParts>0)
                note="外接 "+shopResult.External.Count+" 种零件 · 纯原矿图 "+shopResult.OrePreviewParts+" 件超限";
            Label(tree,note,12,505,w-25,22,12,Blue);
            Need silicon;
            if(totals&&chain.Nodes.TryGetValue(GameIds.SiliconOre,out silicon)&&silicon.Recipe!=null&&ShopHasRecipes(silicon)){
                var source=Round(tree,12,528,w-25,28,Strip,5);
                Label(source,"硅石  ·  石矿冶炼",8,0,w-92,27,12,Ice);
                Action open=IngredientButton(source,w-69,silicon.Id,false,silicon.Recipe.Id,true);
                ActionOn(source,open);
            }else Label(tree,shopResult.Required>0?"需确认 "+shopResult.Required+" 种外供 · 点材料切换来源":"点材料切换自制或外供，子配方全店共用",12,529,w-25,25,12,shopResult.Required>0?Gold:Mute);
            if(shopFocus!=0)ButtonAt(tree,"取消定位",11,560,85,27,()=>FocusShopInlet(shopFocus),1,12);
            else Label(tree,"图内 "+sheets.Units.Values.Sum(x=>x.Count)+" 台",12,560,w-193,27,12,Mute);
            if(shopUndo!=null)ButtonAt(tree,"撤销",w-165,560,60,27,()=>ChangeShopRoute(shopUndo,true),1,12);
            ButtonAt(tree,"恢复自动",w-99,560,86,27,()=>SetShopFeed(0,false),0,12);
        }
        void ShopLocal(RectTransform tree,int w,ShopDemand counts){
            Label(tree,"本星近 1 分钟产耗",12,43,w-110,30,13,Blue);
            ButtonAt(tree,"刷新",w-83,43,69,29,()=>ComputePlan(true),1,12);
            if(!World.Playing||!canBorrow){
                Center(tree,"进入存档后读取本星产能",12,220,w-26,40,15,Ice,true);
                Center(tree,"可查看实际产耗、可接余量与缺口",12,258,w-26,30,12,Mute);
                return;
            }
            var rows=chain.Active.Where(v=>!v.IsFinal&&counts.Total.ContainsKey(v.Id))
                .OrderByDescending(v=>v.Import>0).ThenByDescending(v=>v.Input).ThenBy(v=>v.Id).ToArray();
            Rows(tree,"shop-local",10,84,w-22,451,rows.Length,62,(host,i)=>{
                var n=rows[i];int id=n.Id;
                LocalFeed feed;
                if(!shopFeeds.TryGetValue(id,out feed))feed=new LocalFeed();
                double demand=n.Recipe==null?n.Import:n.Input;
                double gap=feed.Gap(demand);bool external=n.Recipe==null;
                int width=(int)host.sizeDelta.x;
                var strip=Round(host,0,0,width,58,RowTone(i),6);
                Icon(strip,id,5,5,21);Label(strip,World.Name(id),31,1,width-178,27,13,Ice);
                Right(strip,"需 "+CompactRate(demand)+"/分",width-146,1,85,27,12,Mute);
                bool canEdit=ShopPlanner.Component(id)&&planner.Recipes.ContainsKey(id)&&(n.Recipe!=null||n.Import>1e-7);
                ButtonAt(strip,canEdit?(external?"外供":"自制"):external?"采集":"图内",width-57,4,52,23,
                    canEdit?(Action)(()=>SetShopFeed(id,!external)):null,canEdit?1:4,12);
                string rates=feed.Measured?"产 "+CompactRate(feed.Made)+"  耗 "+CompactRate(feed.Used):"暂无统计";
                Label(strip,rates,7,28,width-156,26,12,Mute);
                Right(strip,"可供 "+CompactRate(feed.Available)+"  缺 "+CompactRate(gap),width-145,28,137,26,12,gap>1e-7?Gold:Teal);
            },false);
            Label(tree,"按每分钟需求比较，非本批用量。只有供货箱或供应塔有库存时才计可供余量。",11,539,w-24,50,12,Mute,TextAnchor.MiddleLeft,false,true);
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
            int gap=Math.Min(line.Depth,3)*8;
            int width=(int)host.sizeDelta.x-gap;
            string status=silicon?(external?"采集":"冶炼"):line.Root?"成品":line.Shared?"共用":n.Recipe!=null?"自制":
                !external?"副产":localSource?"本星":id<=GameIds.LastRawResource?"采集":"外供";
            Color tone=line.Root||localSource?Teal:external&&id>GameIds.LastRawResource?Gold:n.Recipe!=null?Blue:Mute;
            if(gap>0){Tile(host,gap-6,0,1,16,LineC);Tile(host,gap-6,16,6,1,LineC);}
            var cell=Round(host,gap,1,width,30,line.Root||shopFocus==id?Selected:localSource?C(0x154548):Strip,5);
            Action fold=delegate{if(!shopFolded.Remove(id))shopFolded.Add(id);Dirty();};
            if(line.Branch){
                var box=Round(cell,0,0,23,30,Ink,5);
                Stroke(box,open?9:11,open?15:13,7,2,-45,Mute);
                Stroke(box,open?14:11,open?15:18,7,2,45,Mute);
                ActionOn(box,fold);
            }
            if(line.Level>0)Center(cell,"L"+line.Level,1,0,25,30,11,Blue);
            int icon=line.Branch||line.Level>0?26:4;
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
                if(line.Root&&line.Branch)ActionOn(cell,fold);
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
