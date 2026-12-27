using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class Job {
            public string Spec,Key,World,Inventory;
            public ChainSheets Pages;
            public int Page;
            // How often the whole set is built. Sheets count on through the
            // copies: number n is page n % Pages of copy n / Pages.
            public int Copies=1;
            public int Total {get{return Pages.Layouts.Pages.Count*Copies;}}
            public WeakReference Session;
            public readonly HashSet<int> Done=new HashSet<int>();
        }
        Job job;
        bool hasJob {get{return job!=null;}}
        HashSet<int> marked {get{return job.Done;}}
        string lastPlace="",savedRevision="";
        WeakReference lastSession;
        static WeakReference SessionRef(){return World.Playing?new WeakReference(GameMain.data):null;}
        static bool Here(WeakReference wr){return World.Playing?wr!=null&&wr.Target==GameMain.data:wr==null;}
        static string Location(){
            if(!World.Playing||GameMain.data==null)return "menu";
            var d=GameMain.data.gameDesc;
            return d.creationTime.Ticks+"-"+d.galaxySeed+"-"+(GameMain.localPlanet==null?0:GameMain.localPlanet.id);
        }
        readonly RecipeSearch.Cache planCache=new RecipeSearch.Cache();
        // Finished plans outlast a flight to another planet and a full bag.
        readonly PlanShelf planShelf=new PlanShelf();
        readonly ShopShelf shopShelf=new ShopShelf();
        PlanKey shelfKey,shopKey;
        WeakReference cacheSession;
        int cachePlanet;
        void CheckPlanSession(){
            int planet=World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.id:0;
            if(Here(cacheSession)&&cachePlanet==planet)return;
            if(!Here(cacheSession)){planShelf.Clear();shopShelf.Clear();}
            cacheSession=SessionRef();cachePlanet=planet;
            compactPageProduct=0;
            planCache.Clear();
            System.Threading.Interlocked.Increment(ref lineUi.CurrentDesign);
            referenceMetrics=null;
        }
        void CheckPlace(){
            CheckPlanSession();
            string place=Location();
            if(place!=lastPlace||!Here(lastSession)){
                mallUi.Confirmed.Clear();borrowLocal=false;local=null;
                lastPlace=place;lastSession=SessionRef();
            }
        }
        static string InventoryFor(ChainSheets set){
            if(!World.Playing)return "menu";
            var ids=set.Layouts.Bill.Keys.Concat(Stock.Belts).Concat(Stock.Arms).Concat(Stock.Pools.SelectMany(v=>v))
                .Concat(new[]{GameIds.Dispenser,GameIds.LogisticsBot,GameIds.TeslaTower,GameIds.SmallStorage,GameIds.SatelliteSubstation,GameIds.Splitter,GameIds.Piler,GameIds.StorageTank}).Distinct().OrderBy(q=>q);
            var h=GameMain.history;
            return World.Limit+"/"+h.dispenserUnlocked+"/"+h.logisticCourierSpeedModified+"/"+h.logisticCourierCarries+"/"+
                string.Join(",",ids.Select(id=>id+"="+World.Have(id)+(World.Item(id)?"Y":"N")).ToArray())+
                "/"+h.recipeUnlocked.Count;
        }
        PlanSpec CurrentSpec(){
            var extra=(sheets.Single||sheets.Modular)&&!sheets.IntegratedMall?lineUi.LineSpec:new PlanSpec();
            if(sheets.IntegratedMall)extra.Ports=new Dictionary<int,int>(shopPorts);
            var selected=new Dictionary<int,int>(lineUi.LockedRecipes);
            // Legacy shop Recipes records explicit self-supply. Keep it
            // separate from exact recipe selections, including paused ones.
            if(sheets.IntegratedMall&&shopResult!=null&&shopResult.Layout==sheets)
                selected=shopResult.Chain.Steps.Where(n=>!n.IsFinal&&shopSelf.Contains(n.Id))
                    .ToDictionary(n=>n.Id,n=>n.Recipe.Id);
            if(sheets.Modular)
                foreach(var part in sheets.Units)selected[part.Key]=part.Value.First().Recipe;
            return new PlanSpec{Matrix=sheets.IsMatrix,Ports=extra.Ports,DeliveryMetres=extra.DeliveryMetres,SenderDispatch=extra.SenderDispatch,AirBridge=extra.AirBridge,SprayRecipes=extra.SprayRecipes,KeepOrder=extra.KeepOrder,KeepLanes=extra.KeepLanes,MixedBelts=extra.MixedBelts,SelfSpray=extra.SelfSpray,Closed=extra.Closed,Narrow=sheets.IntegratedMall?wideShopTowers:extra.Narrow,Dock=sheets.IntegratedMall&&shopMode>=4?shopMode-3:extra.Dock,DockSide=extra.DockSide,DockStack=extra.DockStack,DockWarper=extra.DockWarper,Fractionate=extra.Fractionate,LoopRecipe=extra.LoopRecipe,Trade=extra.Trade,Cluster=extra.Cluster,Reverse=extra.Reverse,RowSpan=extra.RowSpan,SiteWidth=extra.SiteWidth,SiteHeight=extra.SiteHeight,Zone=ZoneIndex(lineUi.ActiveStock),
                Tier=sheets.IntegratedMall?0:mallUi.MallTier,Mode=sheets.IntegratedMall&&shopMode==3?2:mallUi.MallMode,Shape=mallUi.MallShape,Feed=sheets.IntegratedMall?Math.Min(2,shopMode):mallUi.MallFeed,Goal=goalIndex,External=mallUi.ExternalSender,
                BeltTier=sheets.IntegratedMall?shopGear.Belt:sheets.IsMatrix?MatrixTier(sheets,Stock.Belts,lineUi.LineBelt):lineUi.LineBelt,
                ArmTier=sheets.IntegratedMall?shopGear.Arm:sheets.IsMatrix?MatrixTier(sheets,Stock.Arms,lineUi.LineArm):lineUi.LineArm,Outlet=lineUi.LineOutlet,Routing=sheets.Single||sheets.Modular?sheets.Routing:lineUi.LineRouting,Grid=sheets.IntegratedMall?shopGear.Grid:lineUi.LineGrid,OnlyPile=sheets.IntegratedMall&&shopGear.OnlyPile,Factory=lineUi.FactoryMode,Variant=sheets.Variant,Height=lineUi.LabCap,Spray=lineUi.LineSpray,Grade=lineUi.LineGrade,Machines=sheets.IntegratedMall?shopGear.Saved():lineUi.LockedUnits,
                Recipes=selected,ShopRecipes=sheets.IntegratedMall?new Dictionary<int,int>(shopRecipes):new Dictionary<int,int>(),
                UsePlanet=borrowLocal&&canBorrow,Refill=mallUi.Refill,Choice=sheets.Key,Orders=mallUi.Basket,
                Limits=mallUi.Basket.Keys.ToDictionary(i=>i,i=>(int)TargetFor(i,true)),Rates=mallUi.Basket.Keys.ToDictionary(i=>i,i=>TargetFor(i,false)),
                Buy=buy,Confirmed=mallUi.Confirmed};
        }
        static string Revision(ChainSheets set,string spec){
            // Stocking and continuous orders may share the same geometry
            // but have different calculated inlet rates in the saved index.
            if(set.IntegratedMall||set.Modular)spec+="\n"+PageList(set);
            return PlanSpec.Hash(spec+"\n"+string.Join("\n",set.Layouts.Pages.Select(p=>
                p.ToBase64String().Split('"')[1]+" "+p.desc).ToArray())+"\n"+string.Join("\n",set.Flights.ToArray()));
        }
        int CopiesOf(ChainSheets set){
            foreach(var r in new[]{lineUi.Displayed,takenPlan})
                if(r!=null&&(r.Pick==set||r.AlternativePages==set))return r.Repeat;
            return 1;
        }
        // Built in every copy.
        bool PageDone(int index){
            int n=job.Pages.Layouts.Pages.Count;
            return Enumerable.Range(0,job.Copies).All(k=>marked.Contains(k*n+index));
        }
        // The next copy of a page that does not stand yet.
        int NextNumber(int index){
            int n=job.Pages.Layouts.Pages.Count;
            for(int k=0;k<job.Copies;k++)
                if(!marked.Contains(k*n+index)&&(job.Copies==1||follow==null||follow.Key!=job||!follow.Numbers.Contains(k*n+index)))return k*n+index;
            return index;
        }
        void BeginJob(){TryBeginJob();}
        bool TryBeginJob(bool show=true){
            if(sheets==null)return false;
            if(lineUi.FactoryMode&&!mallUi.Refill&&(sheets.Single||sheets.Modular)&&
                (!AutoPlan.Verified(sheets)||
                    !sheets.FitsSite(lineUi.ActiveStock))){
                Alert("产量、物流或场地检查没有通过，先不能建造。");return false;
            }
            string spec=CurrentSpec().Encode(),key=Revision(sheets,spec);
            int copies=CopiesOf(sheets);
            bool keep=hasJob&&job.Key==key&&job.Copies==copies&&job.World==Location()&&Here(job.Session);
            if(!keep){
                job=new Job{Spec=spec,Pages=sheets,Copies=copies,Key=key,World=Location(),Inventory=InventoryFor(sheets),Session=SessionRef()};
                LoadProgress();
            }
            stagePage=job.Page;
            SetBaseline();if(show)Go(Page.Stages);
            if(savedRevision!=""&&savedRevision!=key)Alert("与保存时的配置或图纸有变化，已单独记录进度。");
            else if(job.Done.Count>0)Alert("已完成 "+job.Done.Count+" / "+job.Total+" 张。");
            else if(sheets.Constraints.Count>0)Alert(sheets.Constraints[0]);
            return true;
        }
        void ResumeJob(){
            if(!hasJob)return;
            if(job.World!=Location()||!Here(job.Session)){
                RestoreIntent(PlanSpec.Parse(job.Spec),false);
                Alert("存档或星球已变化，已按当前条件试算。确认目标后再看新图。");return;
            }
            sheets=job.Pages;stagePage=job.Page;
            SetBaseline();Go(Page.Stages);
            if(InventoryFor(sheets)!=job.Inventory)
                Alert("科技或背包有变化，保留原图。可返回规划重新计算。");
        }
        string ProgressPath(){
            return ProgressFile(job.Copies>1?CopiesKey(job.World,job.Copies,job.Pages.Layouts.Pages.Count,PlanSpec.Parse(job.Spec).Rates):job.World+"|"+job.Key);
        }
        // One planet may be too small for all copies. The count goes along to
        // the next one, where the sheet can look different.
        static string CopiesKey(string world,int copies,int pages,Dictionary<int,double> rates){
            return world.Substring(0,world.LastIndexOf('-'))+"|"+copies+"x"+pages+"|"+
                string.Join(",",rates.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).ToArray());
        }
        // Sheets of a repeated plan that stand already, on any planet. The
        // planning page shows it before the plan becomes a job.
        int SheetsBuilt(int copies,int pages,int product,double rate){
            if(!World.Playing||copies<2)return 0;
            try{
                string path=ProgressFile(CopiesKey(Location(),copies,pages,new Dictionary<int,double>{{product,rate}}));
                if(!File.Exists(path)||new FileInfo(path).Length>12L*(LayoutLimits.Pages+copies+1))return 0;
                int v;
                return File.ReadAllText(path).Split(',').Skip(1).Where(x=>int.TryParse(x,out v)&&v>=0&&v<copies*pages).Distinct().Count();
            }catch(IOException){return 0;}
             catch(UnauthorizedAccessException){return 0;}
        }
        static string ProgressFile(string key){
            return Path.Combine(Path.Combine(Paths.ConfigPath,"FactoryCompass"),PlanSpec.Hash(key)+".progress");
        }
        void LoadProgress(){
            if(!World.Playing)return;
            try {
                string path=ProgressPath();if(!File.Exists(path)||new FileInfo(path).Length>12L*(LayoutLimits.Pages+job.Copies+1))return;
                int max=job.Pages.Layouts.Pages.Count;
                var values=File.ReadAllText(path).Split(',');
                for(int i=0;i<values.Length;i++){
                    int v;if(!int.TryParse(values[i],out v)||v<0||v>=(i==0?max:job.Total))continue;
                    if(i==0)job.Page=v;else job.Done.Add(v);
                }
            }catch(Exception ex){Logger.LogWarning("Read progress: "+ex.Message);}
        }
        void SetPage(int index){
            job.Page=stagePage=index;Dirty();
            if(!World.Playing||job.World!=Location()||!Here(job.Session))return;
            try{
                string path=ProgressPath();Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    File.WriteAllText(temp,index+","+string.Join(",",marked.OrderBy(n=>n).Select(n=>n.ToString()).ToArray()));
                    if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }catch(Exception ex){Logger.LogWarning("Write progress: "+ex.Message);Alert("本次会话保留页码，未能写入建造记录。");}
        }
        void MarkPage(){
            if(!World.Playing||job.World!=Location()||!Here(job.Session)){Alert("星球或存档已变化，请重新核对。");return;}
            int n=sheets.Layouts.Pages.Count;
            if(PageDone(stagePage)){for(int k=0;k<job.Copies;k++)marked.Remove(k*n+stagePage);SetPage(stagePage);return;}
            marked.Add(NextNumber(stagePage));
            int next=stagePage;
            for(int step=1;step<n;step++){int k=(stagePage+step)%n;if(!PageDone(k)){next=k;break;}}
            SetPage(next);
            Alert(marked.Count==job.Total?"整套都标记完成了，记得检查进料和供电。":"已完成 "+marked.Count+" / "+job.Total+" 张。");
        }
        const string SpecName="工厂配置.fcplan";
        static string ConfigOf(Entry e){return Path.Combine(Path.GetDirectoryName(e.Full),SpecName);}
        static bool HasSpec(Entry e){return e.Custom&&e.Rel.StartsWith("00 工业助手定制/规划 ")&&File.Exists(ConfigOf(e));}
        void SaveSeries(){
            if(!hasJob)return;
            var stored=PlanSpec.Parse(job.Spec);
            var pages=job.Pages.Layouts.Pages;
            string folder="规划 "+SafeName(World.Name(stored.Orders.Keys.Min()))+(stored.Orders.Count>1?"等":"")+" "+job.Key;
            string path=Path.Combine(Path.Combine(Path.Combine(GameConfig.blueprintFolder,"00 工业助手定制"),folder),SpecName);
            int count=0;
            try{
                for(int i=0;i<pages.Count;i++)if(WritePage(pages[i],folder,(i+1).ToString("00")+" "))count++;
                string indexPath=path+".pages";
                bool legacy=File.Exists(indexPath)&&new FileInfo(indexPath).Length<=1048576&&File.ReadAllText(indexPath).StartsWith("1|");
                PlanSpec.Save(indexPath,PageList(job.Pages,legacy));
                PlanSpec.Save(path,job.Spec);
            }finally{catalog.Scan();}
            if(job.Pages.IntegratedMall){Alert(count>0?"一体超市已存入「我的定制」。":"相同的一体超市已保存。");return;}
            Alert("已存入「我的定制」，新增 "+count+" 张，保留 "+(pages.Count-count)+" 张。");
        }
        void LoadSeries(Entry e){
            string path=ConfigOf(e);
            if(!HasSpec(e)||new FileInfo(path).Length>32768)throw new InvalidDataException("未能读取整套配置");
            var config=PlanSpec.Parse(File.ReadAllText(path));
            if(!(config.Factory?config.Orders.Keys.All(planner.Recipes.ContainsKey):config.Orders.Keys.All(IsBuilding)))throw new InvalidDataException("部分建筑已不存在，原蓝图仍保留");
            string name=Path.GetFileName(Path.GetDirectoryName(path));
            string prior=name.Substring(name.LastIndexOf(' ')+1);
            RestoreIntent(config,true);savedRevision=prior;
            if(AtWorkspace){Alert("已导入目标和设备设置，按当前存档重新规划。");return;}
            if(!config.Factory){
                if(sheets!=null)Alert("已按当前条件生成一体超市，原图仍保留。");
                return;
            }
            if(ReplanningFactory)Alert("正在按当前科技和背包重算整套，原图仍保留。");
            else if(sheets!=null&&Revision(sheets,CurrentSpec().Encode())==prior)
                Alert("已还原整套配置。点看布局可继续同一星球上的进度。");
            else Alert("已按当前科技和背包重算整套，原图仍保留。手动供料需重新确认。");
        }
        void RestoreIntent(PlanSpec config,bool same){
            compactPageProduct=0;
            if(ImportWorkspace(config))return;
            StartTemporary();CheckPlace();lineUi.LineSpec=config;
            foreach(var p in config.Orders)mallUi.Basket.Add(p.Key,config.Factory?p.Value:1);
            lineUi.LineRouting=config.Routing;lineUi.LineGrid=Stock.AvailableGrid(config.Grid,World.Item(GameIds.TeslaTower),World.Item(GameIds.SatelliteSubstation));lineUi.LineOutlet=config.Outlet;lineUi.LineBelt=config.BeltTier;lineUi.LineArm=config.ArmTier;lineUi.FactoryMode=config.Factory;lineUi.LineSpray=config.Spray;lineUi.LineGrade=config.Grade;lineUi.LabCap=config.Height;
            lineUi.PlanVariant=config.Variant;lineUi.LockedUnits=config.Machines;lineUi.LockedRecipes=config.Recipes;
            mallUi.ShelfTargets=config.Limits;mallUi.RateTargets=config.Rates;
            mallUi.MallTier=config.Tier;mallUi.MallMode=config.Mode;mallUi.MallShape=config.Shape;mallUi.MallFeed=config.Feed;goalIndex=config.Goal;
            mallUi.ExternalSender=config.External;borrowLocal=config.UsePlanet;mallUi.Refill=config.Refill;
            buy.Clear();buy.UnionWith(config.Buy);mallUi.Confirmed.Clear();
            OpenOrder(config);
            // The saved choice belongs only to this asynchronous search.
            // A subsequent edit or a different save cancels it with the job.
            if(same&&ReplanningFactory)goalSearch.SavedChoice=config.Choice;
            if(same&&mallUi.Choices.Count>0&&sheets!=null&&sheets.Trial==null){
                var option=mallUi.Choices.FirstOrDefault(v=>v.Key==config.Choice);
                if(option!=null&&option.Missing<=mallUi.Choices[0].Missing&&option.Constraints.Count<=mallUi.Choices[0].Constraints.Count)sheets=option;
            }
        }
    }
}
