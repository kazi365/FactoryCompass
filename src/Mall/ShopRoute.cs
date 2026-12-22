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
        readonly Dictionary<int,int> shopPorts=new Dictionary<int,int>();
        Action shopUndo;
        bool ShopEdited {get{return buy.Count+shopSelf.Count+shopRecipes.Count+shopPorts.Count>0;}}
        int ShopRecipe(int id){int recipe;return shopRecipes.TryGetValue(id,out recipe)?recipe:0;}
        int shopTab,shopView,shopFocus;
        bool shopWideRoute,shopHighFirst=true;

        // The selector sets defaults. Only "恢复自动" clears material choices.
        int shopMode;
        bool wideShopTowers;
        static readonly string[] ShopLabels={"自动","原矿优先","零件总线","配送箱","行星物流塔","星际物流塔"};
        static int ShopDevice(int mode){
            return mode==3?GameIds.Dispenser:mode==4?GameIds.PLS:GameIds.ILS;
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
            shopWideRoute=false;shopHighFirst=true;
            shopTab=shopView=shopFocus=0;shopSelf.Clear();shopFolded.Clear();shopRecipes.Clear();shopPorts.Clear();shopUndo=null;shopResult=null;
            shopKinds.Clear();
            Top("shop-tree");Top("shop-feed");Top("shop-level");Top("shop-chips");Top("shop-local");Top("shop-inlets");
        }
        void SetShopFeed(int id,bool external){
            ChangeShopRoute(delegate{
                if(id==0){buy.Clear();shopSelf.Clear();shopFolded.Clear();shopRecipes.Clear();shopPorts.Clear();return;}
                SetShopSource(id,external);
            });
        }
        void SetShopSource(int id,bool external){
            if(external){shopSelf.Remove(id);buy.Add(id);}
            else{buy.Remove(id);shopSelf.Add(id);shopPorts.Remove(id);}
            shopFolded.Remove(id);
        }
        // A port override only pins a material as external while the override exists.
        // Preserve a separate explicit purchase if the player already requested one.
        void SetShopPort(int id,int kind){
            int old;
            if(id==0?shopPorts.Count==0:(shopPorts.TryGetValue(id,out old)?old:0)==kind)return;
            ChangeShopRoute(delegate{
                if(id==0)shopPorts.Clear();
                else if(kind==0)shopPorts.Remove(id);
                else{shopSelf.Remove(id);shopPorts[id]=kind;}
            });
        }
        // Apply a whole level as one route edit, including undo and rejection.
        void SetShopGroup(int[] ids,Func<int,bool> supply,bool preset){
            if(ids.Length==0)return;
            ChangeShopRoute(delegate{
                foreach(int id in ids)SetShopSource(id,supply(id));
                if(preset){shopFolded.Clear();Top("shop-tree");Top("shop-level");Top("shop-feed");}
            });
        }
        void ChooseShopRecipe(int id,int recipe){
            if(ShopRecipe(id)==recipe&&(recipe==0||!buy.Contains(id)&&!shopPorts.ContainsKey(id)))return;
            if(recipe!=0){
                var f=planner.Recipes[id].FirstOrDefault(r=>r.Id==recipe);
                if(f==null||IngredientRestriction(id,f,true)!=""){Alert("该配方当前无法在超市使用");return;}
            }
            ChangeShopRoute(delegate{
                if(recipe==0)shopRecipes.Remove(id);
                else{shopRecipes[id]=recipe;buy.Remove(id);shopPorts.Remove(id);}
                shopFolded.Remove(id);
            });
        }
        Action CaptureShopRoute(){
            var before=new HashSet<int>(buy);
            var prior=new HashSet<int>(shopSelf);
            var folded=new HashSet<int>(shopFolded);
            var recipes=new Dictionary<int,int>(shopRecipes);
            var ports=new Dictionary<int,int>(shopPorts);
            int mode=shopMode,tab=shopTab,view=shopView,focus=shopFocus;
            bool wide=wideShopTowers,expanded=shopWideRoute,descending=shopHighFirst;
            return delegate{
                shopMode=mode;wideShopTowers=wide;shopTab=tab;shopView=view;shopFocus=focus;
                shopWideRoute=expanded;shopHighFirst=descending;
                buy.Clear();buy.UnionWith(before);shopSelf.Clear();shopSelf.UnionWith(prior);
                shopFolded.Clear();shopFolded.UnionWith(folded);
                shopPorts.Clear();foreach(var pair in ports)shopPorts.Add(pair.Key,pair.Value);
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
            else if(pendingShop)deferredShopFailure=restore;
            else if(shopResult==null)restore(planIssue);
        }
        sealed class ShopLine {
            internal Need Node;
            internal int Parent,Depth,Level;
            internal double Quantity;
            internal bool Root,Shared,Branch,Last;
            internal int[] Group;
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
                if(visible)rows.Add(new ShopLine{Node=c,Depth=depth,Parent=p.Id,Shared=shared,Branch=branch,
                    Last=j==p.Recipe.In.Length-1,Quantity=qty});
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
            int w=ShopExpanded?WorkWidth-RouteExpandedLeft-20:ShopRightWidth;
            var tree=Border(body,WorkWidth-w-20,66,w,597,Panel,LineC,6);
            TabStrip(tree,6,4,w-14,33,new[]{"合成路线","本星产能"},shopView,k=>{surveySnapshot=null;shopView=k;Top("shop-local");Dirty();});
            if(shopView==1&&surveySnapshot!=null&&DrawResourceSurvey(tree))return;
            if(shopResult==null||sheets==null||chain==null){
                if(shopView==0)InletHeader(tree,w-2,-1,true);
                Center(tree,shopSearch!=null?"正在核对供料和产量…":"调整目标后重新计算用量",13,184,w-26,38,15,Mute);
                if(shopSearch==null&&ShopEdited)
                    ButtonAt(tree,"恢复自动",(w-110)/2,238,110,32,()=>SetShopFeed(0,false),1,13);
                return;
            }
            var counts=new ShopDemand(chain,sheets.Shelf);
            if(shopView==1){ShopLocal(tree,counts);return;}
            var levels=new ShopRouteLevels(chain,shopRecipes,(id,f)=>IngredientRestriction(id,f,true)=="");
            var lines=ShopLines(counts,levels);
            InletHeader(tree,w-2,counts.Incoming.Count,true);
            int y=RouteInlets(tree,w-2,"shop-chips",ShopChips(counts,levels,lines),shopFocus);
            RouteTools(tree,y,w-2,shopTab,shopHighFirst,SelectShopTab,
                ()=>{shopHighFirst=!shopHighFirst;Top("shop-level");Top("shop-feed");Dirty();},
                ()=>{shopFolded.Clear();Top("shop-tree");Dirty();},"合计",()=>SelectShopTab(shopTab==2?0:2),
                cutoff=>SetShopGroup(levels.Eligible(),id=>levels.Level(id)<=cutoff,true));
            y+=58;
            int bottom=ShopNotes(tree,w,counts);
            bottom=IndependentNotice(tree,w,bottom,chain,shopFeeds,shopSelf.Concat(shopRecipes.Keys),buy,
                levels.Editable,id=>SetShopFeed(id,true));
            Rows(tree,ShopListKey,9,y,w-20,bottom-y,lines.Count,CraftPitch,
                (host,i)=>DrawShopLine(host,lines[i],counts,levels),false);
            RouteFooter(tree,w,"图内 "+sheets.Units.Values.Sum(x=>x.Count)+" 台",
                shopFocus==0?null:(Action)(()=>{shopFocus=0;Dirty();}),
                shopUndo==null?null:(Action)(()=>ChangeShopRoute(shopUndo,true)),()=>SetShopFeed(0,false));
        }
        string ShopListKey {get{return shopTab==2?"shop-feed":shopTab==1?"shop-tree":"shop-level";}}
        void SelectShopTab(int tab){
            shopTab=tab;shopFocus=0;Top(ShopListKey);Dirty();
        }
        List<ShopLine> ShopLines(ShopDemand counts,ShopRouteLevels levels){
            var lines=new List<ShopLine>();
            if(shopTab==2){
                foreach(var pair in counts.Incoming.OrderByDescending(p=>p.Key==shopFocus)
                    .ThenBy(p=>shopHighFirst?-levels.Level(p.Key):levels.Level(p.Key)).ThenBy(p=>p.Key))
                    lines.Add(new ShopLine{Node=chain.Nodes[pair.Key],Quantity=pair.Value});
            }else if(shopTab==1){
                var seen=new HashSet<int>();var used=new Dictionary<int,double>();
                foreach(var n in chain.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id)){
                    lines.Add(new ShopLine{Node=n,Root=true,Branch=true,Quantity=counts.Goals[n.Id]});
                    ShopChildren(n,counts.Goals[n.Id],1,lines,seen,counts,used,true);
                }
            }else{
                // Level one is already represented in the direct-input band.
                var groups=chain.Active.Where(n=>counts.Total.ContainsKey(n.Id)&&levels.Level(n.Id)>1)
                    .GroupBy(n=>levels.Level(n.Id)).OrderBy(g=>shopHighFirst?-g.Key:g.Key);
                foreach(var group in groups){
                    lines.Add(new ShopLine{Level=group.Key,Group=group.Select(n=>n.Id).Where(levels.Editable).ToArray()});
                    foreach(var n in group.OrderBy(n=>n.Id))
                        lines.Add(new ShopLine{Node=n,Root=n.IsFinal,Quantity=counts.Total[n.Id]});
                }
            }
            return lines;
        }
        static bool UsesShopItem(Need node,int id){
            return node!=null&&id>0&&(node.Id==id||node.Recipe!=null&&node.Recipe.In.Contains(id));
        }
        void FocusShopMaterial(List<ShopLine> lines,int id){
            if(shopTab==2){FocusShopInlet(id);return;}
            if(shopFocus!=id){
                int index=lines.FindIndex(l=>l.Node!=null&&l.Node.Id==id);
                if(index<0)index=lines.FindIndex(l=>UsesShopItem(l.Node,id));
                if(index<0){FocusShopInlet(id);return;}
                offsets[ShopListKey]=Math.Max(0,index-1)*CraftPitch;
            }
            shopFocus=shopFocus==id?0:id;Dirty();
        }
        void ShopSource(RectTransform button,Need n){
            OpenFlyout(button,IngredientMenu(n.Id,n.Recipe==null,n.Recipe==null?0:n.Recipe.Id,ShopRecipe(n.Id),true),420);
        }
        List<RouteChip> ShopChips(ShopDemand counts,ShopRouteLevels levels,List<ShopLine> lines){
            var chips=new List<RouteChip>();
            foreach(var pair in counts.Incoming.OrderBy(p=>p.Key)){
                int id=pair.Key;
                var n=chain.Nodes[id];
                var chip=new RouteChip{Item=id,Level=levels.Level(id),
                    Quantity=CompactRate(pair.Value)+(counts.Batch?"件/批":"/m"),
                    Tip=World.Name(id)+" · L"+levels.Level(id)+" · "+Num(pair.Value)+(counts.Batch?" 件/批":" / 分")+" · 点击定位消耗方",
                    Focus=()=>FocusShopMaterial(lines,id)};
                chip.Transport=(host,x)=>ShopTransport(host,x,id,levels.Editable(id));
                if(levels.Editable(id))chip.Cancel=()=>SetShopFeed(id,false);
                else if(ShopHasRecipes(n))chip.Source=b=>ShopSource(b,n);
                chips.Add(chip);
            }
            return chips;
        }
        int ShopNotes(RectTransform tree,int w,ShopDemand counts){
            string note=sheets.TowerIn?"物流塔 × "+sheets.Docks+"，每种材料一个需求槽":
                sheets.Bots?"同星配送，每种材料一个需求箱":
                ShopPlanner.FeedName(counts.Incoming.Keys)+" · 每种材料一个带头";
            if(sheets.TowerIn&&sheets.Docks>1)
                note="物流塔 × "+sheets.Docks+" · "+(Layout.CompactTowers(sheets.Layouts.Pages[0])?Layout.EquatorAdvice:"已用保守塔距");
            if(ShopMixed)note=ShopPortSummary()+(sheets.Docks>1&&Layout.CompactTowers(sheets.Layouts.Pages[0])?" · 建议赤道铺设":"");
            if(shopResult.OrePreviewParts>0)
                note="外接 "+shopResult.External.Count+" 种零件 · 纯原矿图 "+shopResult.OrePreviewParts+" 件超限";
            int bottom=552;
            if(shopTab==2){
                Need silicon;
                if(chain.Nodes.TryGetValue(GameIds.SiliconOre,out silicon)&&silicon.Recipe!=null&&ShopHasRecipes(silicon)){
                    var source=Round(tree,12,bottom-28,w-25,28,Strip,5);
                    Label(source,"硅石  ·  石矿冶炼",8,0,w-92,27,12,Ice);
                    Action open=IngredientButton(source,w-69,silicon.Id,false,silicon.Recipe.Id,true);
                    ActionOn(source,open);
                    bottom-=30;
                }
            }
            if(shopResult.Required>0){
                bottom-=22;
                Label(tree,"需确认 "+shopResult.Required+" 种外供 · 子配方全店共用",12,bottom,w-25,22,12,Gold);
            }
            if(shopTab==2||ShopMixed||shopResult.OrePreviewParts>0||sheets.TowerIn&&sheets.Docks>1){
                bottom-=22;
                Label(tree,note,12,bottom,w-25,22,12,Blue);
            }
            return bottom;
        }
        void ShopLocal(RectTransform tree,ShopDemand counts){
            int wide=(int)tree.sizeDelta.x-276;
            if(!CapacityHeader(tree,"本星近 1 分钟",World.Playing&&canBorrow)){
                CapacityFooter(tree,"只读取当前星球的数据",null);return;
            }
            var levels=new ShopRouteLevels(chain,shopRecipes,(id,f)=>IngredientRestriction(id,f,true)=="");
            var rows=chain.Active.Where(v=>!v.IsFinal&&counts.Total.ContainsKey(v.Id))
                .OrderByDescending(v=>v.Import>0).ThenByDescending(v=>v.Input).ThenBy(v=>v.Id).ToArray();
            Rows(tree,"shop-local",10,132,257+wide,366,rows.Length,73,(host,i)=>{
                var n=rows[i];int id=n.Id;
                LocalFeed feed;
                if(!shopFeeds.TryGetValue(id,out feed))feed=new LocalFeed();
                bool external=n.Recipe==null;
                double need=external?n.Import:n.Input;
                string status=external?(levels.Level(id)==1?"直采":feed.Covers(need)?"本星":"外供"):
                    feed.Covers(need)?"可外供":feed.Available>0?"部分可接":"自制";
                var strip=CapacityRow(host,i,id,feed,need,status);
                if(levels.Editable(id))
                    ButtonAt(strip,external?"改自制":"改外供",host.sizeDelta.x-70,41,63,23,()=>SetShopFeed(id,!external),1,12);
            },false);
            if(rows.Length==0)Center(tree,"当前没有需要接入的材料",12,204,252+wide,36,13,Mute);
            int count=rows.Count(n=>n.Import>0&&shopFeeds.ContainsKey(n.Id)&&shopFeeds[n.Id].Covers(n.Import));
            Label(tree,count>0?"本星可供 "+count+" 种，需接入物流":"未找到余量充足的供料点",12,509,252+wide,34,12,count>0?Teal:Mute);
            CapacityFooter(tree,"按每分钟需求比较，非本批用量",shopUndo==null?null:(Action)(()=>ChangeShopRoute(shopUndo,true)));
        }
        bool ShopHasRecipes(Need n){
            return !n.IsFinal&&ShopPlanner.CanSelectRecipe(n.Id)&&(n.Recipe!=null||n.Import>1e-7)&&
                planner.HasIngredientChoices(n.Id);
        }
        void DrawShopLine(RectTransform host,ShopLine line,ShopDemand counts,ShopRouteLevels levels){
            if(line.Group!=null){
                RouteLevel(host,line.Level,line.Group.Length==0?null:(Action<bool>)(externalGroup=>
                    SetShopGroup(line.Group,idInGroup=>externalGroup,false)));
                return;
            }
            var n=line.Node;int id=n.Id;
            LocalFeed feed;
            if(!shopFeeds.TryGetValue(id,out feed))feed=new LocalFeed();
            bool external=n.Recipe==null&&n.Import>1e-7,localSource=external&&feed.Covers(n.Import);
            bool choose=ShopHasRecipes(n),silicon=choose&&id==GameIds.SiliconOre;
            bool toggle=levels.Editable(id);
            string status=silicon?(external?"采集":"冶炼"):line.Root?"成品":line.Shared?"共用":n.Recipe!=null?"自制":
                !external?"副产":localSource?"本星":ShopPlanner.Raw(id)?"直采":"外供";
            bool selected=line.Root&&Target!=null&&Target.Item==id;
            int level=levels.Level(id);
            string unitText=counts.Batch?"件/批":"/分";
            string caption="L"+level+"  "+CompactRate(line.Quantity)+unitText;
            bool split=line.Parent!=0&&Math.Abs(line.Quantity-counts.Total[id])>1e-7;
            if(localSource)caption+="  ·  本星";
            else if(!split&&sheets.Units.ContainsKey(id))caption+="  ·  "+sheets.Units[id].Count+" 台";
            var entry=new RouteEntry{Id=id,State=status,Caption=caption,Target=line.Root,
                Outside=external&&level>1,Highlight=UsesShopItem(n,shopFocus)||shopFocus==0&&selected,
                Focus=()=>{if(shopTab==2)FocusShopInlet(id);else{shopFocus=shopFocus==id?0:id;Dirty();}}};
            if(shopTab==1){
                entry.Depth=line.Depth;entry.Last=line.Last;entry.Folded=shopFolded.Contains(id);
                if(line.Branch)entry.Fold=delegate{if(!shopFolded.Remove(id))shopFolded.Add(id);Dirty();};
                if(split)entry.Total="(共 "+CompactRate(counts.Total[id])+")";
            }
            if(choose)entry.Source=b=>ShopSource(b,n);
            if(toggle)entry.Supply=outside=>SetShopFeed(id,outside);
            var cell=RouteRow(host,entry);
            int width=(int)host.sizeDelta.x;
            if(width>540){
                string detail=n.Recipe!=null?World.RecipeName(n.Recipe.Id):status;
                var uses=chain.Steps.Where(p=>p.Recipe.In.Contains(id)).Select(p=>World.Name(p.Id)).Take(3).ToArray();
                if(uses.Length>0)detail+="   →   "+string.Join("、",uses);
                Label(cell,detail,width/3,0,width*5/12-44,38,13,Mute);
                Right(cell,"全店共 "+CompactRate(counts.Total[id])+unitText,width*3/4-36,0,width/4-55,38,13,Ice);
            }
            DataHint(cell,delegate{
                string unit=counts.Batch?" 件":" / 分";
                var info=new HintInfo{Title=World.Name(id),Item=id,Status=status};
                if(line.Parent!=0)info.Add("本支用量",Num(line.Quantity)+unit);
                if(n.IsFinal)info.Add(counts.Batch?"成品入箱":"成品目标",Num(counts.Goals[id])+unit);
                info.Add("全部工序合计",Num(counts.Total[id])+unit);
                if(external){
                    info.Add("图外接入 · "+ShopChannel(id),Num(PlantBalance.At(counts.Incoming,id))+unit);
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
                if(toggle)info.Action="点右侧「自制 / 外供」切换，所有货架共用";
                if(choose)info.Action=silicon?"点 ⇄ 切换来源，所有货架共用":
                    external?"点 ⇄ 选配方改为自制，所有货架共用":"点 ⇄ 切换配方，所有货架共用";
                return info;
            });
        }
    }
}
