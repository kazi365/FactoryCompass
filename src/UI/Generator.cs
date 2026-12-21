using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Security.Cryptography;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {


        static readonly int[][] PresetItems={new[]{GameIds.BeltI,GameIds.SorterI,GameIds.SmallStorage,GameIds.TeslaTower},new[]{GameIds.BeltI,GameIds.SorterI,GameIds.SmallStorage,GameIds.TeslaTower,GameIds.WindTurbine,GameIds.AssemblerI,GameIds.ArcSmelter},
            new[]{GameIds.MiningMachine,GameIds.ArcSmelter,GameIds.AssemblerI,GameIds.MatrixLab,GameIds.WindTurbine},new[]{GameIds.BeltIII,GameIds.SorterIII,GameIds.Dispenser,GameIds.PLS,GameIds.ILS},new[]{GameIds.BeltI,GameIds.SorterI},new[]{GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI}};
        void StartTemporary() {
            if(!mallUi.Transient) {
                parkedShopGear=shopGear;shopGear=new ShopGear();
                parkedShopRoute=CaptureShopRoute();
                ResetShopRoute();
                mallUi.Parked=new Dictionary<int,int>(mallUi.Basket);
                mallUi.ParkedGoal=goalIndex;mallUi.ParkedRefill=mallUi.Refill;mallUi.ParkedBorrow=borrowLocal;
                mallUi.ParkedShelf=new Dictionary<int,int>(mallUi.ShelfTargets);mallUi.ParkedRates=new Dictionary<int,double>(mallUi.RateTargets);
                mallUi.ParkedBuy=new HashSet<int>(buy);mallUi.ParkedConfirmed=new HashSet<int>(mallUi.Confirmed);
                mallUi.ParkedPlace=Location();mallUi.ParkedSession=SessionRef();
                mallUi.ParkedExternal=mallUi.ExternalSender;mallUi.ParkedShape=mallUi.MallShape;mallUi.ParkedFeed=mallUi.MallFeed;mallUi.ParkedMode=mallUi.MallMode;mallUi.ParkedTier=mallUi.MallTier;
            }
            ResetFactory();mallUi.Transient=true;mallUi.ExternalSender=false;ClearBasket();
            goalIndex=0;mallUi.Refill=true;borrowLocal=false;mallUi.ShelfTargets.Clear();mallUi.RateTargets.Clear();buy.Clear();mallUi.Confirmed.Clear();
            mallUi.MallMode=mallUi.MallTier=mallUi.MallFeed=mallUi.MallShape=0;
        }
        void RestoreBasket() {
            ClearBasket();
            shopGear=parkedShopGear;parkedShopGear=null;
            if(parkedShopRoute!=null){parkedShopRoute();parkedShopRoute=null;}
            shopUndo=null;shopResult=null;
            foreach(var pair in mallUi.Parked)mallUi.Basket.Add(pair.Key,pair.Value);
            mallUi.ExternalSender=mallUi.ParkedExternal;mallUi.MallShape=mallUi.ParkedShape;mallUi.MallFeed=mallUi.ParkedFeed;mallUi.MallMode=mallUi.ParkedMode;mallUi.MallTier=mallUi.ParkedTier;
            goalIndex=mallUi.ParkedGoal;mallUi.Refill=mallUi.ParkedRefill;mallUi.ShelfTargets=mallUi.ParkedShelf;mallUi.RateTargets=mallUi.ParkedRates;
            buy.Clear();buy.UnionWith(mallUi.ParkedBuy);mallUi.Confirmed.Clear();borrowLocal=false;
            if(mallUi.ParkedPlace==Location()&&Here(mallUi.ParkedSession)){mallUi.Confirmed.UnionWith(mallUi.ParkedConfirmed);borrowLocal=mallUi.ParkedBorrow;}
            ResetFactory();mallUi.Parked=null;mallUi.Transient=false;
        }

        BlueprintData pendingLayout;
        static readonly int[] Common={GameIds.BeltI,GameIds.SorterI,GameIds.SmallStorage,GameIds.TeslaTower,GameIds.WindTurbine,GameIds.AssemblerI,GameIds.ArcSmelter,GameIds.MiningMachine,GameIds.MatrixLab,GameIds.BeltII,GameIds.SorterII,GameIds.WaterPump,GameIds.OilExtractor,GameIds.Refinery,GameIds.ChemicalPlant,GameIds.Dispenser,GameIds.PLS,GameIds.ILS,GameIds.BeltIII,GameIds.SorterIII,GameIds.PileSorter,GameIds.AssemblerII,GameIds.AssemblerIII,GameIds.PlaneSmelter,GameIds.QuantumChemicalPlant,GameIds.WirelessTower,GameIds.SatelliteSubstation,GameIds.ThermalPlant,GameIds.SolarPanel,GameIds.Accumulator,GameIds.FullAccumulator,GameIds.RayReceiver,GameIds.EnergyExchanger,GameIds.SprayCoater};
        static int ProductionKind(int type) {
            return type==(int)ERecipeType.Chemical?3:type==(int)ERecipeType.Particle?4:type==(int)ERecipeType.Refine?5:Family(type);
        }
        static int Family(int type) {
            return type==(int)ERecipeType.Assemble?0:type==(int)ERecipeType.Smelt?1:type==(int)ERecipeType.Research?2:-1;
        }
        bool Supported(Formula f,int id) {
            return f!=null && Family(f.Type)>=0 && f.Out.Length==1 && f.Out[0]==id && f.In.Length>0 && f.In.Length<=6;
        }
        Formula RecipeFor(int id) {
            List<Formula> fs;
            if(!planner.Recipes.TryGetValue(id,out fs)) return null;
            if(id==mallUi.LineProduct && mallUi.LineRecipe!=0) return fs.FirstOrDefault(x=>x.Id==mallUi.LineRecipe);
            return planner.Ranked(id).FirstOrDefault(x=>Supported(x,id));
        }
        bool Available(int id) {
            var f=RecipeFor(id);
            return f!=null && World.Known(f.Id) && World.Item(id);
        }
        bool IsBuilding(int id) {
            if(id<GameIds.FirstBuilding || id>=GameIds.EndFactoryBuildings) return false;
            var p=LDB.items.Select(id);
            return p!=null && p.CanBuild && RecipeFor(id)!=null;
        }
        void Replan() { mallUi.MallDirty=true; mallUi.DraftPage=0;Top("bill");Top("feed"); Dirty(); }
        void ClearBasket() { mallUi.Basket.Clear(); mallUi.LineMachine=mallUi.LineProduct=mallUi.LineRecipe=0;  Replan(); }
        void PickSet(int k) {
            int[] pool=PresetItems[k];
            int[] choices=pool.Where(id=>IsBuilding(id) && Available(id)).ToArray();
            if(choices.Length==0) {if(visible)Alert("这个组合还没解锁，已保留原来的勾选。");return;}
            ClearBasket();mallUi.ShelfTargets.Clear();mallUi.RateTargets.Clear();
            foreach(int id in choices)mallUi.Basket[id]=1;
        }
        void ToggleBuilding(int id) {
            if(mallUi.Basket.Remove(id)){
                mallUi.ShelfTargets.Remove(id);mallUi.RateTargets.Remove(id);
            }else{
                if(!Available(id)){Alert(World.Name(id)+" 的生产配方尚未解锁。");return;}
                mallUi.Basket.Add(id,1);
            }
            Replan();
        }
        void SendLine(Line line) {
            if(!Supported(line.Formula,line.Product)) {Alert("目前可生成制造台、熔炉和研究站的单产物产线。");return;}
            if(!World.Known(line.Formula.Id) || !World.Item(line.Machine.Id)) {Alert("请先选已解锁的生产设备和配方。");return;}
            if(line.Count>160) {Alert("本次超过 160 台，请调小目标分批生成。");return;}
            StartTemporary();
            mallUi.MallFeed=2;mallUi.LineProduct=line.Product;mallUi.LineRecipe=line.Formula.Id;mallUi.LineMachine=line.Machine.Id;
            mallUi.Basket[mallUi.LineProduct]=(int)line.Count;
            Go(Page.LayoutMap);
            if(planner.Spray>0) Alert("已采用喷涂后的设备数量。请另接喷涂机与增产剂。");
        }
        Stock Snapshot(int mode,int tier) {
            var known=new Dictionary<int,bool>();var bag=new Dictionary<int,int>();
            var stock=new Stock {InGame=World.Playing,
                PreferShopTech=World.Playing&&(GameMain.sandboxToolsEnabled||World.Stage()>=4),
                StackInput=World.Playing?GameMain.history.inserterStackInput:2,
                StackOutput=World.Playing?GameMain.history.inserterStackOutput:1,
                LegacyStack=World.Playing?GameMain.history.inserterStackCountObsolete:1,
                Bidirectional=World.Playing&&GameMain.history.inserterBidirectional,Mode=mode,Tier=tier,
                CanDeliver=!World.Playing || GameMain.history.dispenserUnlocked,
                CourierSpeed=World.Playing?GameMain.history.logisticCourierSpeedModified:6,
                Carry=World.Playing?GameMain.history.logisticCourierCarries:8,
                Facilities=World.ReadFacilities(),
                Limit=World.Playing?World.Limit:0,Version=GameConfig.gameVersion.ToFullString(),
                Unlocked=delegate(int id){bool v;if(!known.TryGetValue(id,out v))known[id]=v=LDB.items.Select(id)!=null && World.Item(id);return v;},
                Bag=delegate(int id){int n;if(!bag.TryGetValue(id,out n))bag[id]=n=World.Have(id);return n;},
                ExternalSender=mallUi.ExternalSender,Stack=id=>Math.Max(1,LDB.items.Select(id).StackSize),
                Name=World.Name,Model=delegate(int id){return LDB.items.Select(id).ModelIndex;} };
            foreach(var r in new[]{1,2,3,4,5,6,50}) {
                var f=LDB.recipes.Select(r);
                if(f==null || f.Results.Length!=1 || Family((int)f.Type)<0 || !World.Known(r) || !World.Item(f.Results[0]))continue;
                stock.Prep[r]=new Request(f.Results[0],r,Family((int)f.Type),f.Items,f.ItemCounts);
            }
            return stock;
        }
        List<Request> Jobs(IEnumerable<KeyValuePair<int,int>> items) {
            var jobs=new List<Request>(); var locked=new List<string>();
            foreach(var pair in items) {
                int id=pair.Key;var f=RecipeFor(id);
                if(!Supported(f,id) || !Available(id)) {locked.Add(World.Name(id));continue;}
                for(int k=0;k<pair.Value;++k) jobs.Add(new Request(id,f.Id,Family(f.Type),f.In,f.Qty,id==mallUi.LineProduct?mallUi.LineMachine:0));
            }
            if(locked.Count>0) throw new InvalidOperationException("请移除未解锁项   "+string.Join("、",locked.Take(3).ToArray()));
            return jobs;
        }
        void SolveBasket() {
            mallUi.MallError="";mallUi.MallDirty=false;mallUi.Draft=null;
            if(mallUi.Basket.Count==0) return;
            try {
                var orders=Jobs(mallUi.Basket);
                var stock=Snapshot(mallUi.MallMode,mallUi.MallTier);
                stock.Compact=mallUi.LineProduct==0;
                stock.Feed=mallUi.MallFeed;stock.Shape=mallUi.MallShape;
                mallUi.Draft=Draft.Solve(orders,stock);
                mallUi.DraftPage=Mathf.Clamp(mallUi.DraftPage,0,mallUi.Draft.Pages.Count-1);
            } catch(Exception ex) {
                mallUi.MallError=ex.Message;
                if(!(ex is InvalidOperationException)) Logger.LogWarning(ex);
            }
        }
        static BlueprintData CheckCopy(BlueprintData bp) {
            var copy=new BlueprintData();
            if(copy.FromBase64String(bp.ToBase64String())!=BlueprintDataIOError.OK || copy.buildings.Length!=bp.buildings.Length)
                throw new InvalidDataException("游戏读取图纸失败");
            Layout.Validate(copy);
            foreach(var b in copy.buildings) {
                var a=bp.buildings[b.index];
                if(b.itemId!=a.itemId||b.modelIndex!=a.modelIndex||b.recipeId!=a.recipeId||b.filterId!=a.filterId||
                    (b.inputObj==null?-1:b.inputObj.index)!=(a.inputObj==null?-1:a.inputObj.index)||
                    (b.outputObj==null?-1:b.outputObj.index)!=(a.outputObj==null?-1:a.outputObj.index)||
                    !b.parameters.SequenceEqual(a.parameters)) throw new InvalidDataException("读回图纸后连接不一致");
            }
            return copy;
        }
        void CheckGenerator() {
            try {
                var all=planner.Recipes.Keys.Where(IsBuilding).OrderBy(k=>k).ToList();
                int count=0;
                foreach(int mode in new[]{1,2}) foreach(int tier in new[]{1,2,3,4}) {
                    var test=Snapshot(mode,tier); test.InGame=false; test.Limit=60; test.CanDeliver=true; test.Unlocked=i=>true;
                    var jobs=Jobs(all.Concat(new[]{GameIds.IronIngot,GameIds.YellowMatrix,GameIds.WhiteMatrix}).Select(i=>new KeyValuePair<int,int>(i,1)));
                    var result=Draft.Solve(jobs,test); int units=0;
                    foreach(var bp in result.Pages) {
                        var bp2=CheckCopy(bp); units+=bp2.buildings.Count(b=>b.recipeId>0);
                        if(bp2.buildings.Length>60) throw new Exception("Page overflow");
                        count++;
                    }
                    if(units!=jobs.Count) throw new Exception("Lost modules");
                }
                Logger.LogInfo("Generator OK: "+all.Count+" building types, "+count+" pages reloaded at cap 60, 2 feeds x 4 tiers. Basket: "+mallUi.Basket.Count+" / "+mallUi.MallError);
                foreach(var id in new[]{GameIds.AssemblerI,GameIds.RecomposingAssembler,GameIds.ArcSmelter,GameIds.MatrixLab,GameIds.SelfEvolutionLab,GameIds.SmallStorage,GameIds.TeslaTower}) {
                    var p=LDB.items.Select(id).prefabDesc;
                    Logger.LogInfo("Geometry "+id+" power "+p.powerCoverRadius+"/"+p.powerConnectDistance+" slots "+
                        string.Join(" ",p.slotPoses.Select(z=>z.position.ToString("F2")).ToArray()));
                }
            } catch(Exception ex) {Logger.LogWarning("Generator test: "+ex);}
        }
        static IEnumerable<BlueprintBuilding> FinalMachines(BlueprintData bp) {
            if((bp.shortDesc??"").StartsWith("一体超市 ")){
                var goods=new HashSet<int>(bp.buildings.Where(a=>Stock.Arms.Contains(a.itemId)&&
                    a.outputObj!=null&&a.outputObj.itemId==GameIds.SmallStorage).Select(a=>(int)a.filterId));
                return bp.buildings.Where(b=>b.recipeId>0&&LDB.recipes.Select(b.recipeId)!=null&&
                    LDB.recipes.Select(b.recipeId).Results.Any(goods.Contains));
            }
            var final=bp.buildings.Where(x=>Stock.Arms.Contains((int)x.itemId) && x.outputObj!=null && x.outputObj.itemId==GameIds.SmallStorage &&
                x.inputObj!=null && x.inputObj.recipeId>0).Select(x=>x.inputObj).Distinct().ToList();
            if(final.Count>0)return final.Concat(bp.buildings.Where(t=>t.recipeId>0&&t.localOffset_z>1)).Distinct();
            return bp.buildings.Where(x=>x.recipeId>0);
        }
        void VerifyRows() {
            if(World.Playing)return;
            try {
                var orders=Jobs(PresetItems[1].Select(x=>new KeyValuePair<int,int>(x,1)));
                var stock=Snapshot(1,0);stock.Compact=true;
                Logger.LogInfo("Row recipe map "+string.Join(" ",orders.Concat(stock.Prep.Values).Select(q=>q.Recipe+">"+q.Product+"("+string.Join(",",q.Input.Select(x=>x.ToString()).ToArray())+")").ToArray()));
                foreach(int f in new[]{1,2,3,4}) {
                    stock.Feed=f==1?1:2;stock.Shape=f==3?1:f==4?3:0;var test=Draft.Solve(orders,stock);
                    var bp=CheckCopy(test.Pages.Single());
                    if(FinalMachines(bp).Count()!=orders.Count)throw new InvalidOperationException("Final machines lost");
                    Logger.LogInfo("Row OK "+f+": "+bp.dragBoxSize_x+"x"+bp.dragBoxSize_y+" "+bp.buildings.Length+" parts, inputs "+string.Join(" ",test.Strips[0].Feeds.Select(World.Name).ToArray()));
                }
            } catch(Exception ex) {Logger.LogWarning("Row test: "+ex);}
        }
        void Reopen(Entry entry) {
            var bp=entry.Load();
            if((bp.shortDesc??"").StartsWith("一体超市 ")&&HasSpec(entry)){LoadSeries(entry);return;}
            var work=FinalMachines(bp).Select(t=>LDB.recipes.Select(t.recipeId)).Where(f=>f!=null && f.Results.Length==1).ToList();
            if(work.Any(f=>Family((int)f.Type)<0)){
                var target=work.Last().Results[0];
                ToProduct(target);Alert("已识别专用设备，请核对目标后生成全链。");return;
            }
            if(work.Count==0 || work.Count>160) {Alert("未能还原此图的生产设备。");return;}
            StartTemporary();
            string text=bp.desc??"";
            if(text.StartsWith("续接时")){mallUi.MallShape=3;mallUi.MallFeed=2;mallUi.MallMode=1;}
            else if(text.StartsWith("双排共线")){mallUi.MallShape=2;mallUi.MallFeed=2;}
            else if(text.StartsWith("单排共线")){mallUi.MallShape=1;mallUi.MallFeed=2;}
            else if(text.StartsWith("原矿共线"))mallUi.MallFeed=1;
            foreach(var pair in work.GroupBy(f=>f.Results[0])) {
                mallUi.Basket[pair.Key]=pair.Count();
                if(!IsBuilding(pair.Key)) {mallUi.LineProduct=pair.Key;mallUi.LineRecipe=pair.First().ID;}
            }
            if(mallUi.LineProduct==0){
                ImportWorkspace(new PlanSpec{Refill=true,Orders=new Dictionary<int,int>(mallUi.Basket),Feed=mallUi.MallFeed});
                return;
            }
            Go(Page.LayoutMap);
            Alert("已恢复本页产品和机器数量，按当前科技与背包重新选型。");
        }
        void SavePage(BlueprintData source) {
            bool written=WritePage(source,"","定制 ");
            if(written)catalog.Scan();
            Alert(written?"已保存。下次在「本地蓝图库」的「我的定制」里打开。":"相同布局已在「00 工业助手定制」中，保留原文件。");
        }
        bool WritePage(BlueprintData source,string group,string prefix) {
            var bp=CheckCopy(source);
            string folder=Path.Combine(Path.Combine(GameConfig.blueprintFolder,"00 工业助手定制"),group);
            Directory.CreateDirectory(folder);
            string raw=bp.ToBase64String();
            string code;
            using(var sha=SHA256.Create()) code=BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(raw.Split('"')[1]))).Replace("-","").Substring(0,10);
            string sd=bp.shortDesc??"";
            string productName=(sd.StartsWith("一体 ")||sd.StartsWith("分馏")||sd.StartsWith("循环 "))?World.Name(bp.icon0):string.Join("·",FinalMachines(bp).Select(t=>World.Name(LDB.recipes.Select(t.recipeId).Results[0])).Distinct().Take(2).ToArray());
            if(string.IsNullOrEmpty(productName))productName=World.Name(bp.icon0);
            string filename=prefix+productName.Replace("/","-").Replace("\\","-")+" "+code+".txt";
            string file=Path.Combine(folder,filename);
            if(File.Exists(file)) {
                var prior=new BlueprintData();
                if(prior.LoadBlueprintData(file)==BlueprintDataIOError.OK && prior.ToBase64String().Split('"')[1]==raw.Split('"')[1]) {
                    return false;
                }
                throw new IOException("已有同名文件，请先在原版蓝图库中更名。");
            }
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                byte[] bytes=Encoding.ASCII.GetBytes(raw);stream.Write(bytes,0,bytes.Length);
            }
            var read=new BlueprintData();
            if(read.LoadBlueprintData(file)!=BlueprintDataIOError.OK || read.buildings.Length!=bp.buildings.Length)
                throw new IOException("保存后未通过游戏读取检查");
            return true;
        }
        void PreviewPage(BlueprintData source) {
            string reason=PasteBlock(new Entry{Count=source.buildings.Length});
            if(reason!="") {Alert(reason);return;}
            pendingShelves=null;
            if(sheets!=null&&sheets.IntegratedMall&&sheets.Layouts.Pages.Contains(source)){
                // Restored page sets carry the original order, but do not
                // recreate the planner's temporary shelf capacity table.
                pendingShelves=sheets.Shelf.Keys.ToArray();
                if(pendingShelves.Length==0&&hasJob&&job.Pages==sheets)
                    pendingShelves=PlanSpec.Parse(job.Spec).Orders.Keys.ToArray();
            }
            rotating=0;pendingLayout=CheckCopy(source);pendingFrame=Time.frameCount+2;Hide();
        }
        void BeginLayout(BlueprintData bp) {
            if(!World.Playing) return;
            try {
                string block=PasteBlock(new Entry{Count=bp.buildings.Length});
                if(block!="") {Show();Alert(block);return;}
                if(bp.buildings.Any(z=>!World.Item(z.itemId) || z.recipeId>0 && !World.Known(z.recipeId))) {Show(); Alert("科技有变化，请返回并重新选型。");return;}
                GameMain.mainPlayer.controller.OpenBlueprintPasteMode(bp,"",true);
                WatchPlacement(pendingShelves);
                if(rotating!=0)GameMain.mainPlayer.controller.actionBuild.blueprintPasteTool.yaw=rotating;rotating=0;
            } catch(Exception ex) {Show();Alert("预览未能打开  "+ex.Message);Logger.LogWarning(ex);}
        }
    }
}
