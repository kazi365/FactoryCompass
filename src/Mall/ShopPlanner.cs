using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // A shop has one order per product. The recipe graph, feed boundary,
    // calculated demand and the actual one-page bill travel together.
    internal sealed class ShopPlan {
        internal SupplyChain Chain;
        internal ChainSheets Layout;
        internal Stock Stock;
        internal HashSet<int> External;
        internal int Required,OrePreviewParts;
        internal int[] Hastened=new int[0]; // parts bought only to start the shelves sooner
        internal FlowResult Service;
        // Materials the player arranged. Null when no part was left to the planet.
        internal HashSet<int> Arranged;
    }

    // Roll up shared requirements before rounding to a whole recipe cycle.
    // Shelf targets are quantities. Continuous production uses items/minute.
    internal sealed class ShopDemand {
        internal readonly Dictionary<int,double> Total=new Dictionary<int,double>();
        internal readonly Dictionary<int,double> Cycles=new Dictionary<int,double>();
        internal readonly Dictionary<int,double> Goals=new Dictionary<int,double>();
        internal readonly Dictionary<int,double> Incoming=new Dictionary<int,double>();
        // By-products that nothing on the sheet uses.
        internal readonly Dictionary<int,double> Spare=new Dictionary<int,double>();
        internal readonly Dictionary<int,double> Byproducts=new Dictionary<int,double>();
        internal readonly bool Batch;
        // Allocate complete batches across consumers once, in route order.
        // Leftovers from a previous branch reduce the next branch's input.
        internal double Allocate(Need n,double qty,Dictionary<int,double> used){
            double before=PlantBalance.At(used,n.Id);
            Plan.Add(used,n.Id,qty);
            double yield=n.Gain*n.Recipe.Amount(n.Id);
            return Batch?Math.Ceiling((before+qty)/yield-1e-8)-Math.Ceiling(before/yield-1e-8):qty/yield;
        }
        internal ShopDemand(SupplyChain chain,Dictionary<int,int> shelves){
            Batch=shelves.Count>0;
            var secondary=new Dictionary<int,double>();
            foreach(var n in chain.Steps.Where(n=>n.IsFinal)){
                int target;
                double value=Batch&&shelves.TryGetValue(n.Id,out target)?target:n.Final;
                Goals[n.Id]=Total[n.Id]=value;
            }
            foreach(var n in chain.Steps){
                var f=n.Recipe;
                double cycles=Total[n.Id]/(n.Gain*f.Amount(n.Id));
                Cycles[n.Id]=Batch?Math.Ceiling(cycles-1e-8):cycles;
                for(int i=0;i<f.In.Length;i++)
                    Plan.Add(Total,f.In[i],Cycles[n.Id]*f.Qty[i]);
                foreach(int id in f.Out.Where(id=>id!=n.Id))
                    Plan.Add(secondary,id,Cycles[n.Id]*n.Gain*f.Amount(id));
            }
            foreach(var n in chain.Active.Where(x=>x.Recipe==null)){
                double reused=n.Reused>1e-7?PlantBalance.At(secondary,n.Id):0;
                double outside=Batch?Math.Max(0,Total[n.Id]-reused):n.Import;
                if(outside>1e-7)Incoming[n.Id]=outside;
            }
            foreach(var p in secondary){
                Need n;
                bool used=chain.Nodes.TryGetValue(p.Key,out n)&&n.Reused>1e-7;
                double left=p.Value-(used?PlantBalance.At(Total,p.Key):0);
                if(left>1e-7)Spare[p.Key]=left;
                Byproducts[p.Key]=p.Value;
            }
        }
    }

    internal sealed class ShopPlanner {
        readonly Planner data;
        readonly Stock stock;
        readonly Func<int,int> kind;
        readonly Dictionary<int,int> orders;
        readonly HashSet<int> external,keep,purchased;
        readonly HashSet<int> requestedPorts=new HashSet<int>();
        readonly Dictionary<int,LocalFeed> supplies;
        readonly double speed;
        SupplyChain full;
        ShopPlan best,compact;
        string error="";
        // A layout of three or more towers cannot be offered as an oversized preview.
        // Keep this distinct from an impossible recipe or a missing port.
        internal sealed class PageLimit : InvalidOperationException {
            internal PageLimit(string message):base(message){}
        }
        PageLimit overLimit;
        // Every later try takes in more parts from outside. When none is low
        // enough for the site, the last one names what really is in the way.
        string narrow="";
        // Stations stand 12 or 24 rows apart, so six of them still fit the
        // equator band. A shop that may buy more parts makes fewer on site:
        // it is smaller and fills its first shelf in seconds, not in an hour.
        internal const int TowerLimit=6,PreviewTowers=2;
        const int RefillWindow=6*60*60,Tardy=5*60;
        // One bus never wins for this many goods. Below, both are compared.
        internal const int ManyGoods=22;
        internal const string GroupAdvice="请把共用零件的建筑分到同一组，分组生成超市。";
        internal static int FeedLimit(Stock s){
            // Every bus of a folded shop has stations of its own.
            return s.ShopFold?999:s.StationLimit*(s.Dock==2&&!s.DockWarper?5:4);
        }
        bool NeedsTowerSlot(int id){
            return InletPolicy.TowerFeed(stock,id)&&(stock.Dock!=2||!stock.DockWarper||id!=GameIds.SpaceWarper);
        }
        int TowerSlots(IEnumerable<Need> feeds){
            return feeds.Count(n=>n.Import>1e-7&&NeedsTowerSlot(n.Id));
        }

        internal ShopPlanner(Planner recipes,Stock snapshot,Func<int,int> family,
            Dictionary<int,int> selection,double rate,HashSet<int> outside,HashSet<int> inside,
            Dictionary<int,LocalFeed> local){
            data=recipes;stock=snapshot;kind=family;speed=rate;
            orders=selection.Keys.ToDictionary(i=>i,i=>1);
            purchased=new HashSet<int>(outside.Except(orders.Keys));
            external=new HashSet<int>(purchased);
            if(stock.Inlets!=null)external.UnionWith(stock.Inlets.Choices.Keys.Except(orders.Keys));
            keep=new HashSet<int>(inside);keep.UnionWith(orders.Keys);
            // An explicit process must stay on the bus, even when the planet
            // supplies a consumer. Manual imports suspend the choice.
            foreach(int id in stock.RecipeIds.Keys)
                if(CanSelectRecipe(id)&&!external.Contains(id))keep.Add(id);
            supplies=local;
        }
        SupplyChain Graph(HashSet<int> buy,bool estimate,int parallel=0,Need paired=null){
            var sizing=stock.Fresh();sizing.ShopParallel=parallel;
            if(paired!=null){
                sizing.ShopPairedStage=paired.Id;
                sizing.ShopPairedCount=paired.Machines.Count+1;
            }
            return new SupplyChain(data,sizing,kind,orders,speed,buy,new PlantBalance(),false,estimate);
        }
        bool Covered(Need n){
            LocalFeed f;
            return supplies.TryGetValue(n.Id,out f)&&f.Covers(n.Recipe==null?n.Import:n.Input);
        }
        bool Fits(ShopPlan p){
            return p!=null&&(stock.Limit<=0||p.Layout.Parts<=stock.Limit);
        }
        // One decision per material across all shelves. The preset supplies
        // the defaults for the rest of the graph.
        internal static bool Raw(int id){return id>=GameIds.Water&&id<=GameIds.LastRawResource;}
        internal static bool CanSelectRecipe(int id){return id==GameIds.SiliconOre||Component(id);}
        internal static bool Component(int id){
            return id>GameIds.LastRawResource&&id!=GameIds.Hydrogen&&id!=GameIds.Deuterium&&id!=GameIds.Photon;
        }
        internal static bool IsOre(SupplyChain plan){
            var ids=plan.Active.Where(n=>n.Import>1e-7).Select(n=>n.Id).ToArray();
            return ids.Length>0&&ids.All(Raw);
        }
        internal static string FeedName(IEnumerable<int> ids){
            return !ids.Any(Raw)?"零件总线":ids.All(Raw)?"纯原矿":"原矿 + 零件";
        }
        internal static bool OnBus(Need n){
            return OnBus(n.Recipe,n.Kind,n.IsFinal);
        }
        internal static bool OnBus(Formula recipe,int kind,bool final){
            return recipe!=null&&recipe.Out.Length==1&&
                (kind==0||kind==1||kind==3&&!final&&recipe.In.Length<=3);
        }
        // A mixed bus can spend most of its startup filling an unrelated
        // branch. Shorten the deepest optional inputs first. Keep at least
        // one ore inlet and never cross a manually selected step.
        void ShortenMixedBus(HashSet<int> edge){
            var current=Graph(edge,true);
            if(!current.Active.Any(n=>n.Import>1e-7&&Raw(n.Id)))return;
            var depth=new Dictionary<int,int>();
            var branches=new List<Need>();
            foreach(var n in current.Steps.Reverse()){
                depth[n.Id]=1+n.Recipe.In.Where(depth.ContainsKey).Select(id=>depth[id]).DefaultIfEmpty(0).Max();
                if(!keep.Contains(n.Id)&&Component(n.Id))branches.Add(n);
            }
            int trials=0;
            foreach(var n in branches.OrderByDescending(n=>depth[n.Id]).ThenByDescending(n=>n.Kind).ThenBy(n=>n.Id)){
                if(trials>=6||Fits(best)&&Prompt(best))break;
                if(!current.Nodes.ContainsKey(n.Id))continue;
                var cut=new HashSet<int>(edge){n.Id};
                var next=Graph(cut,true);
                if(!next.Active.Any(a=>a.Import>1e-7&&Raw(a.Id)))continue;
                edge=cut;current=next;trials++;
                TryLayout(edge);
            }
        }
        internal static int Device(int mode){
            return mode==3?GameIds.Dispenser:mode==4?GameIds.PLS:GameIds.ILS;
        }
        internal static Dictionary<int,LocalFeed> Unclaimed(Dictionary<int,LocalFeed> feeds,ISet<int> claimed){
            return feeds==null||claimed.Count==0?feeds:feeds.Where(f=>!claimed.Contains(f.Key)).ToDictionary(f=>f.Key,f=>f.Value);
        }
        // What the panel runs: every supply that is allowed, each at the
        // largest size that fits, until one fills its shelves at once.
        internal static ShopPlan Build(Planner planner,Stock s,Dictionary<int,int> orders,double[] speeds,
            int[] modes,bool automatic,Func<int,int> family,HashSet<int> outside,HashSet<int> inside,Dictionary<int,LocalFeed> local,Func<bool> stop){
            ShopPlan chosen=null;
            string issue="",blocked;
            int large;
            var closed=MakeAll(planner,s,orders,speeds,modes,automatic,family,outside,stop,out blocked,out large);
            if(closed!=null)return closed;
            foreach(int mode in modes){
                if(stop())throw new OperationCanceledException();
                var candidateStock=s.Fresh();
                candidateStock.Mode=mode==3?2:1;
                candidateStock.ShopBoundary=mode==0?0:mode==1?1:2;
                candidateStock.Dock=mode>=4?mode-3:0;
                candidateStock.ShopFold=orders.Count>=ManyGoods&&s.Limits.Count>0&&s.Inlets==null&&!s.KeepLanes&&!s.PreferHistory;
                for(int i=0;i<speeds.Length;i++){
                    try{
                        var candidate=new ShopPlanner(planner,candidateStock,family,orders,speeds[i],outside,inside,local).ChooseBus(stop);
                        candidate=Fold(candidate,automatic,stop);
                        if(automatic&&mode>=3){
                            var layout=candidate.Layout;
                            int needed=mode!=3?layout.Docks:layout.ShopPorts.Count==0?
                                layout.Layouts.Strips[0].Feeds.Length:layout.ShopPorts.Values.Count(k=>k==InletKind.Box);
                            if(s.Bag(Device(mode))<needed)break;
                        }
                        bool fits=s.Limit<=0||candidate.Layout.Parts<=s.Limit;
                        bool previous=chosen!=null&&(s.Limit<=0||chosen.Layout.Parts<=s.Limit);
                        if(chosen==null||fits&&!previous||fits&&previous&&CompareService(candidate,chosen)<0||
                            !fits&&!previous&&candidate.Layout.Parts<chosen.Layout.Parts)chosen=candidate;
                        if(fits)break;
                    }catch(PageLimit ex){
                        // Try the next equipment count with the same recipes and bin targets.
                        issue=ex.Message;
                        if(s.Limits.Count==0)break;
                    }catch(InvalidOperationException ex){issue=ex.Message;break;}
                }
                if(chosen!=null&&(s.Limit<=0||chosen.Layout.Parts<=s.Limit)&&
                    (Prompt(chosen)||ServedStarter(chosen)||chosen.Stock.ShopFold&&Restocked(chosen)&&chosen.Service.First.Values.Max()<=Tardy))break;
            }
            if(chosen==null)throw new InvalidOperationException(issue==""?"无法生成完整的一体超市":issue);
            if(stop())throw new OperationCanceledException();
            if(!chosen.Stock.ShopFold)chosen=Refit(chosen,stop);
            chosen.Layout.Trial=chosen.Service??chosen.Layout.Forecast(chosen.Chain,chosen.Stock,stop);
            if(chosen.Hastened.Length>0)chosen.Layout.Constraints.Add("为了早出货，外接了"+string.Join("、",chosen.Hastened.Take(3).Select(s.Name).ToArray())+
                (chosen.Hastened.Length>3?"等 "+chosen.Hastened.Length+" 种零件":"")+"，可点名称改回自制");
            if(large>0)chosen.OrePreviewParts=large;
            else if(blocked!=""&&chosen.External.Any(Component))chosen.Layout.Constraints.Insert(0,"只进原料排不下，已外接零件。原因："+blocked);
            return chosen;
        }
        // A shop takes in raw materials and makes every part itself. Parts come
        // from outside only when the player asks for it, or when no such sheet
        // fits, which is then said on the panel.
        static ShopPlan MakeAll(Planner planner,Stock s,Dictionary<int,int> orders,double[] speeds,int[] modes,bool automatic,
            Func<int,int> family,HashSet<int> outside,Func<bool> stop,out string blocked,out int large){
            blocked="";large=0;
            // The three goods of the first hour have a sheet of their own.
            if(s.Limits.Count==0||s.Inlets!=null||speeds[0]>1)return null;
            foreach(int mode in modes.Where(m=>m!=2&&m!=3)){
                if(stop())throw new OperationCanceledException();
                var own=s.Fresh();
                own.Mode=1;own.ShopBoundary=1;own.Dock=mode>=4?mode-3:0;
                SupplyChain chain=null;ChainSheets sheet=null;
                try{sheet=ChainSheets.ClosedShop(planner,own,family,orders,outside,0,stop,null,out chain,out blocked);}
                catch(InvalidOperationException ex){blocked=ex.Message;}
                catch(System.IO.InvalidDataException ex){blocked=ex.Message;}
                if(sheet==null)continue;
                if(automatic&&mode>=4&&s.Bag(Device(mode))<sheet.Docks)continue;
                if(s.Limit>0&&sheet.Parts>s.Limit){large=large==0?sheet.Parts:Math.Min(large,sheet.Parts);continue;}
                large=0;blocked="";
                // Takes seconds, so only the sheet that is handed out gets it.
                sheet=ChainSheets.DrawTogether(sheet,own,outside,automatic&&mode>=4?s.Bag(Device(mode)):int.MaxValue,stop,ref chain);
                var made=new HashSet<int>(chain.Active.Where(n=>n.Import>1e-7&&!Raw(n.Id)).Select(n=>n.Id));
                return new ShopPlan{Chain=chain,Layout=sheet,Stock=own,External=made,Service=sheet.Trial};
            }
            return null;
        }
        // The same goods on several short buses. Worth it when it takes less
        // ground and no shelf has to wait noticeably longer.
        static ShopPlan Fold(ShopPlan selected,bool automatic,Func<bool> stop){
            var stock=selected.Stock;
            if(stock.ShopFold||stock.Limits.Count==0||stock.Inlets!=null||stock.KeepLanes||stock.PreferHistory||
                selected.Chain.Steps.Count(n=>n.IsFinal)<6)return selected;
            // A station on the planet needs half the clearance and no longer
            // runs out of slots, as every bus has its own.
            foreach(int dock in automatic&&stock.Dock==2&&stock.Unlocked(GameIds.PLS)?new[]{1,2}:new[]{stock.Dock})try{
                var setup=stock.Fresh();
                setup.ShopFold=true;setup.FitShop=false;setup.Dock=dock;
                if(setup.ShopPattern==Stock.SplitBranches)setup.ShopPattern=0;
                var sheet=ChainSheets.Mall(selected.Chain,setup,stop);
                var old=selected.Layout;
                if(automatic&&sheet.Docks>old.Docks&&stock.Bag(Device(dock+3))<sheet.Docks)continue;
                if(GroundCost(sheet)>=GroundCost(old))continue;
                var before=selected.Service??old.Forecast(selected.Chain,stock,stop);
                var after=sheet.Forecast(selected.Chain,setup,stop);
                if(after.HasFatalStop||after.Fulfilment+1e-8<before.Fulfilment||after.First.Count<before.First.Count||
                    after.First.Values.DefaultIfEmpty(0).Max()>Math.Max(Tardy/2,before.First.Values.DefaultIfEmpty(0).Max()*5/4)||
                    after.Seconds>Math.Max(2*Tardy,before.Seconds*5/4))continue;
                foreach(string note in old.Constraints)if(selected.OrePreviewParts>0)sheet.Constraints.Add(note);
                selected.Layout=sheet;selected.Stock=setup;selected.Service=after;
                break;
            }catch(InvalidOperationException){}catch(System.IO.InvalidDataException){}
            return selected;
        }
        static double GroundCost(ChainSheets sheet){
            var page=sheet.Layouts.Pages[0];
            return sheet.Area*Layout.ShopShape(page.dragBoxSize_x,page.dragBoxSize_y)+.4*sheet.Parts+55*sheet.Docks;
        }
        Func<bool> canceled;
        public ShopPlan Choose(Func<bool> stop=null){
            var selected=ChooseBus(stop);
            return Refit(selected,canceled);
        }
        // Automatic mode compares several supply boundaries. Keep that
        // comparison independent of the final geometry-only pass.
        internal static ShopPlan Refit(ShopPlan selected,Func<bool> stop){
            if(selected.Stock.Limit>0&&selected.Layout.Parts>selected.Stock.Limit)return selected;
            return FitEnvelope(selected,stop);
        }
        static ShopPlan FitEnvelope(ShopPlan selected,Func<bool> stop){
            var stock=selected.Stock;
            if(stock.ShopFold)return selected;
            var options=selected.Layout.ShelfAlternatives;
            selected.Layout.ShelfAlternatives=null;
            if(stock.KeepLanes||stock.PreferHistory)return selected;
            if(!selected.Layout.Balanced)TryRefit(selected,null,stop);
            else if(options!=null)foreach(var draft in options)
                if(TryRefit(selected,draft,stop))break;
            return selected;
        }
        static bool TryRefit(ShopPlan selected,Draft draft,Func<bool> canceled){
            try{
                if(canceled())throw new OperationCanceledException();
                var setup=selected.Stock.Fresh();
                setup.FitShop=true;
                var candidate=ChainSheets.Mall(selected.Chain,setup,canceled,draft);
                var old=selected.Layout;
                if(!old.BetterShopEnvelope(candidate,setup))return false;
                var previous=selected.Service??old.Forecast(selected.Chain,selected.Stock,canceled);
                var service=candidate.Forecast(selected.Chain,setup,canceled);
                if(!ServesAtLeast(previous,service,old.Shelf))return false;
                if(old.Balanced){
                    int ore=old.Layouts.Strips[0].Feeds.OrderByDescending(id=>old.ShopDraw(selected.Chain,id)).First();
                    double speed=ChainSheets.ShopLaneRate(old.Layouts.Pages[0].buildings,ore);
                    foreach(double rate in new[]{speed/2,speed*5/6})
                        if(!ServesAtLeast(old.LimitedRefill(selected.Chain,setup,ore,rate,canceled),
                            candidate.LimitedRefill(selected.Chain,setup,ore,rate,canceled),old.Shelf))return false;
                }
                if(selected.OrePreviewParts>0){
                    candidate.Constraints.Insert(0,old.Constraints[0]);
                    candidate.Layouts.Pages[0].desc=old.Layouts.Pages[0].desc;
                }
                selected.Layout=candidate;
                selected.Service=service;
                return true;
            }catch(InvalidOperationException){}catch(System.IO.InvalidDataException){}
            return false;
        }
        // A quicker last bin must not hide a slower start on a different
        // shelf. Continuous orders instead retain each actual output rate.
        internal static bool ServesAtLeast(FlowResult old,FlowResult next,Dictionary<int,int> goals){
            if(next.Fulfilment<.999999||next.Fulfilment+1e-8<old.Fulfilment||next.HasFatalStop)return false;
            if(goals.Count==0)return old.Rate.All(p=>PlantBalance.At(next.Rate,p.Key)+1e-6>=p.Value);
            return next.Seconds<=old.Seconds&&goals.All(p=>next.First.ContainsKey(p.Key)&&
                (!old.First.ContainsKey(p.Key)||next.First[p.Key]<=old.First[p.Key])&&
                PlantBalance.At(next.Made,p.Key)+1e-6>=p.Value&&
                PlantBalance.At(next.FirstTwoMinutes,p.Key)+1e-6>=PlantBalance.At(old.FirstTwoMinutes,p.Key));
        }
        internal ShopPlan ChooseBus(Func<bool> stop){
            var selected=SelectBus(stop);
            if(stock.Limits.Count>0&&Fits(selected)&&stock.ShopBoundary==1&&!Restocked(selected)){
                selected.Service=selected.Layout.Forecast(selected.Chain,selected.Stock,canceled,false,RefillWindow);
                if(!Restocked(selected)){
                    best=selected;
                    var edge=new HashSet<int>(external);
                    edge.UnionWith(selected.External);
                    TryLayout(edge,pattern:Stock.PairShelves,verifyRefill:true);
                    selected=best;
                }
            }
            // Before the first parts lines exist, ores are all a starter shop can get.
            bool starter=stock.ShopBoundary==0&&ServedStarter(selected);
            if(stock.Limits.Count>0&&stock.Dock==0&&!starter&&!stock.ShopClosed&&Late(selected))selected=Hasten(selected);
            // Never accept a failed transport edit as a finished blueprint.
            // The route editor restores its previous choices on rejection.
            if(stock.Inlets!=null&&stock.Limits.Count>0&&Fits(selected)&&!Restocked(selected)){
                if(selected.Service==null||selected.Service.Seconds<RefillWindow)
                    selected.Service=selected.Layout.Forecast(selected.Chain,selected.Stock,canceled,false,RefillWindow);
                if(!Restocked(selected))throw new InvalidOperationException("指定入口在 6 小时内未能补齐全部货架，请调整接入或供料。");
            }
            if(Fits(selected)||stock.KeepLanes||stock.PreferHistory)return selected;
            // A full bus may exceed the paste limit before its final geometry
            // pass. Try the same order and feed boundary before reducing stock
            // targets or asking the player to split the shop. Only accept a
            // verified, in-cap replay with the existing refill guarantees.
            if(stock.Limits.Count>0&&SharedStage(selected.Chain)!=null){
                best=selected;
                best.Service=best.Layout.Forecast(best.Chain,best.Stock,canceled);
                TryBranches(selected);
                if(Fits(best) && Layout.WithinPageBudget(selected.Layout.Area,best.Layout.Area) &&
                    best.Layout.Layouts.Pages.All(Layout.NoLargeYard))return best;
            }
            return FitEnvelope(selected,canceled);
        }
        bool PreservesShopPorts(SupplyChain plan){
            return requestedPorts.Count==0||requestedPorts.IsSubsetOf(plan.Active.Where(n=>n.Import>1e-7).Select(n=>n.Id));
        }
        // If changing presets hid a requested material, retain one path
        // from a shelf to it. The graph visits consumers first.
        void KeepPath(int id){
            var cost=new Dictionary<int,int>();
            var via=new Dictionary<int,int>();
            foreach(var step in full.Steps.Where(OnBus)){
                int length=0;
                if(!step.IsFinal&&!cost.TryGetValue(step.Id,out length))continue;
                if(!keep.Contains(step.Id))length++;
                foreach(int input in step.Recipe.In){
                    int prior;
                    if(cost.TryGetValue(input,out prior)&&prior<=length)continue;
                    cost[input]=length;via[input]=step.Id;
                }
            }
            int parent;
            while(via.TryGetValue(id,out parent)&&keep.Add(parent))id=parent;
        }
        // Start from the same production boundary the preset would choose.
        // A transport-only edit should not turn a shelf into a second factory.
        // If the new ports don't fit, search again with the real slot counts.
        ShopPlan ReconnectShop(){
            var original=stock.Fresh();
            original.Inlets=null;
            ShopPlan plan;
            try{
                plan=new ShopPlanner(data,original,kind,orders,speed,purchased,keep,supplies).ChooseBus(canceled);
            }catch(InvalidOperationException){return null;}
            if(!PreservesShopPorts(plan.Chain))return null;
            try{
                plan.Stock.Inlets=stock.Inlets;
                plan.Layout=ChainSheets.Mall(plan.Chain,plan.Stock,canceled);
                if(!Fits(plan))return null;
                plan.Service=plan.Layout.Forecast(plan.Chain,plan.Stock,canceled,false,stock.Limits.Count>0?RefillWindow:0);
                if(plan.Service.HasFatalStop||plan.Service.Fulfilment<.999999)return null;
                return plan;
            }catch(InvalidOperationException ex){error=ex.Message;}
            catch(System.IO.InvalidDataException ex){error=ex.Message;}
            return null;
        }
        ShopPlan SelectBus(Func<bool> stop){
            canceled=stop??(()=>false);
            if(canceled())throw new OperationCanceledException();
            full=Graph(external,true);
            bool edited=full.Active.Any(n=>!n.IsFinal&&(keep.Contains(n.Id)||purchased.Contains(n.Id)));
            // An explicit purchase pins its consumer chain. Changing an
            // inlet only pins the end point: forcing every possible consumer
            // of a shared input would rebuild unrelated external branches.
            // A step that needs a line of its own ends the chain: the shop buys
            // its product. Only a recipe the player picked by hand is an error.
            foreach(var n in full.Active.Where(n=>keep.Contains(n.Id)&&n.Recipe!=null&&!n.IsFinal&&!OnBus(n)&&
                !stock.RecipeIds.ContainsKey(n.Id)))keep.Remove(n.Id);
            // A choice about one material needs one place where it shows. Forcing
            // every possible consumer turns a shop of 185 parts into 5600.
            foreach(var n in full.Active.Where(n=>!n.IsFinal&&(keep.Contains(n.Id)||purchased.Contains(n.Id))).ToArray())
                KeepPath(n.Id);
            if(stock.Inlets!=null)requestedPorts.UnionWith(full.Active.Where(n=>n.Import>1e-7&&
                stock.Inlets.Get(n.Id)!=InletKind.Auto).Select(n=>n.Id));
            if(requestedPorts.Count>0){
                var connected=ReconnectShop();
                if(connected!=null)return connected;
                foreach(int id in requestedPorts)KeepPath(id);
                edited=true;
            }
            foreach(var n in full.Active.Where(n=>keep.Contains(n.Id)&&!OnBus(n)))
                throw new InvalidOperationException(stock.Name(n.Id)+" 无法在超市内自制，"+
                    (n.Recipe==null?n.Boundary:"该配方需要专用产线")+"。");
            bool tower=stock.Dock>0,delivery=stock.Mode==2;
            bool local=full.Active.Any(n=>Component(n.Id)&&!keep.Contains(n.Id)&&Covered(n));
            int oreParts=0;
            bool preferOre=stock.ShopBoundary==1;
            if(!tower&&!delivery&&stock.ShopBoundary!=2&&(edited||preferOre||IsOre(full)&&full.Steps.All(n=>n.Kind<=1))){
                var edge=new HashSet<int>(external);
                // Stop at the first unsupported process on each path. A
                // required step was already checked above and cannot be cut.
                foreach(var n in full.Steps.Where(n=>!OnBus(n)))edge.Add(n.Id);
                var ore=TryLayout(edge);
                if(stock.ShopClosed&&ore!=null)return Fits(ore)?Accelerate(ore):ore;
                if(!stock.ShopClosed&&(ore==null?preferOre&&edge.Count>0:ore.External.Count>0)){
                    if(Fits(ore))ore=Accelerate(ore);
                    if(preferOre){
                        if(Fits(ore)&&Prompt(ore))return ore;
                        ShortenMixedBus(edge);
                        if(best!=null)return ore==best?ore:Accelerate(best);
                    }
                    if(Fits(ore)&&!local&&Prompt(ore))return ore;
                }
                if(ore!=null&&ore.External.Count==0&&!Fits(ore))oreParts=ore.Layout.Parts;
                // A fully served starter batch may take just over one minute
                // to start the last shelf. Keep the single ore page if it fits.
                if(Fits(ore)&&!local&&ServedStarter(ore))return ore;
                if(ore!=null&&(preferOre||Fits(ore)&&!local&&
                    (stock.Limits.Count==0?ore.Service==null||ore.Service.Fulfilment>=.999:ore.Layout.Balanced&&Prompt(ore))))return Accelerate(ore);
            }
            // All of it from ore may be more than one sheet holds.
            if(preferOre&&best==null&&stock.Limits.Count>0&&!stock.ShopClosed){
                var edge=new HashSet<int>(external);
                foreach(var n in full.Steps.Where(n=>!OnBus(n)))edge.Add(n.Id);
                var part=Hasten(new ShopPlan{Chain=Graph(edge,true),External=edge});
                if(part!=null)return part;
            }
            if(preferOre&&narrow!="")throw new SiteTooSmall(narrow);
            if(preferOre)throw new InvalidOperationException(error!=""?error:"无法按原矿优先接通这组配方，请调整外接材料。");
            // Simulate cuts at the actual recipes. Common single-step parts
            // can be made at the head of the bus to avoid extra inputs.
            var known=new HashSet<string>();
            ShopPlan lean=null;
            for(int pass=0;pass<7;pass++){
                var edge=new HashSet<int>(external);
                foreach(var n in full.Active){
                    if(keep.Contains(n.Id)||!Component(n.Id))continue;
                    bool make=n.Kind==0&&n.Recipe!=null&&n.Recipe.Out.Length==1&&
                        n.Recipe.In.All(Component)&&!Covered(n);
                    if(pass==1)make&=n.Id!=GameIds.PlasmaExciter&&n.Id!=GameIds.Prism;
                    if(pass==2)make&=n.Id==GameIds.Gear||n.Id==GameIds.CircuitBoard||n.Id==1302;
                    if(pass==3)make&=n.Id==GameIds.Gear;
                    if(pass==4)make&=n.Id==GameIds.Gear||n.Id==1302;
                    if(pass==5)make&=n.Id!=GameIds.CircuitBoard&&n.Id!=GameIds.MagneticCoil;
                    if(!make||pass==6)edge.Add(n.Id);
                }
                var demand=Graph(edge,true);
                var feeds=demand.Active.Where(n=>n.Import>1e-7).ToArray();
                // A shelf or a mandatory consumer of another shelf can
                // require ore directly, even on a component bus.
                if(!edited&&(feeds.Any(n=>!Component(n.Id)&&!demand.Steps.Any(t=>keep.Contains(t.Id)&&t.Recipe.In.Contains(n.Id)))||
                    demand.Steps.Any(n=>n.Kind!=0)))continue;
                if(tower&&TowerSlots(feeds)>FeedLimit(stock))continue;
                if(!known.Add(string.Join(",",feeds.Select(n=>n.Id))))continue;
                if(tower&&stock.Limits.Count>0&&(lean==null||Work(demand)<Work(lean.Chain)))
                    lean=new ShopPlan{Chain=demand,External=new HashSet<int>(feeds.Where(n=>!Raw(n.Id)).Select(n=>n.Id))};
                TryLayout(edge);
            }
            if(tower&&best==null&&known.Count==0&&stock.Limits.Count>0)FitTowerSlots(edited);
            // Every preset is too big for one page, but buying more may not be.
            if(best==null&&lean!=null)ShortenBus(lean);
            if(best==null&&overLimit!=null)throw overLimit;
            if(best==null&&narrow!="")throw new SiteTooSmall(narrow);
            if(best==null)throw new InvalidOperationException(error!=""?error:
                tower?stock.StationLimit+" 座塔最多接入 "+FeedLimit(stock)+" 种材料。"+GroupAdvice:"这组配方无法接通，请调整材料或恢复自动。");
            var chosen=Accelerate(best);
            // Large candidates skip per-preset simulation. Check the winner
            // before accepting a long bus of several towers on geometry alone.
            if(tower&&stock.Limits.Count>0&&Fits(chosen)){
                if(chosen.Service==null)chosen.Service=chosen.Layout.Forecast(chosen.Chain,chosen.Stock,canceled);
                // A preset that misses the station slots by one may make a dozen
                // steps more on site and fill its last shelf hours later.
                if(!Restocked(chosen)||chosen.Service.First.Values.Max()>Tardy){
                    ShortenBus(chosen);
                    chosen=best;
                }
            }
            if(oreParts>0&&chosen.External.Count>0){
                chosen.OrePreviewParts=oreParts;
                string note="本次纯原矿方案 "+oreParts+" 件，超过当前 "+stock.Limit+
                    " 件上限。此图需外接 "+chosen.External.Count+" 种零件。";
                chosen.Layout.Constraints.Insert(0,note);
                var page=chosen.Layout.Layouts.Pages.Single();
                page.desc=note+page.desc;
                if(page.desc.Length>186)page.desc=page.desc.Substring(0,185)+"…";
            }
            return chosen;
        }
        // Only when no preset fits the station slots, find a minimum vertex
        // cut in the recipe DAG. Buying an item costs one slot shared by all
        // its consumers. Belt and box inputs cost zero. Forced workshops and
        // recipe dependencies must stay connected across every feasible cut.
        void FitTowerSlots(bool edited){
            var items=full.Active.ToArray();
            if(items.Length>256)return; // bound scratch space for modded games
            var key=Enumerable.Range(0,items.Length).ToDictionary(i=>items[i].Id,i=>i*2);
            var required=new HashSet<int>(full.Steps.Where(n=>keep.Contains(n.Id)).SelectMany(n=>n.Recipe.In));
            int source=items.Length*2,sink=source+1,infinite=FeedLimit(stock)+1;
            var residual=new int[sink+1,sink+1];
            foreach(var n in items){
                if(canceled())throw new OperationCanceledException();
                int input=key[n.Id],output=input+1;
                if(n.IsFinal)residual[source,input]=infinite;
                if(keep.Contains(n.Id)||!edited&&!Component(n.Id)&&!required.Contains(n.Id))
                    residual[input,output]=infinite;
                else if(NeedsTowerSlot(n.Id))residual[input,output]=1;
                if(OnBus(n)&&(edited||n.Kind==0)&&(!Covered(n)||keep.Contains(n.Id))){
                    foreach(int id in n.Recipe.In){
                        int child;
                        if(!key.TryGetValue(id,out child))return;
                        residual[output,child]=infinite;
                    }
                }else residual[output,sink]=infinite;
            }
            // At most one augmenting path per available slot plus one.
            for(int flow=0;flow<infinite;flow++){
                if(canceled())throw new OperationCanceledException();
                var via=Enumerable.Repeat(-1,sink+1).ToArray();
                var queue=new Queue<int>();queue.Enqueue(source);via[source]=source;
                while(queue.Count>0&&via[sink]<0){
                    int from=queue.Dequeue();
                    for(int to=0;to<=sink;to++)if(residual[from,to]>0&&via[to]<0){
                        via[to]=from;queue.Enqueue(to);
                    }
                }
                if(via[sink]<0){
                    var edge=new HashSet<int>(external);
                    foreach(var n in items)if(via[key[n.Id]]>=0&&via[key[n.Id]+1]<0)edge.Add(n.Id);
                    if(TryLayout(edge,pattern:Stock.PairShelves,verifyRefill:true)==null)
                        TryLayout(edge,verifyRefill:true);
                    return;
                }
                for(int v=sink;v!=source;v=via[v]){residual[via[v],v]--;residual[v,via[v]]++;}
            }
        }
        // Machine time of one round, before speeds.
        static double Work(SupplyChain chain){
            return chain.Steps.Sum(t=>t.Rate*t.Recipe.Ticks/(t.Gain*t.Recipe.Amount(t.Id)));
        }
        static bool Restocked(ShopPlan plan){
            return plan.Service!=null&&!plan.Service.HasFatalStop&&plan.Service.Fulfilment>=.999999&&
                plan.Service.First.Count==plan.Layout.Shelf.Count;
        }
        bool Late(ShopPlan plan){
            if(plan.Service==null)plan.Service=plan.Layout.Forecast(plan.Chain,plan.Stock,canceled);
            return !Restocked(plan)||plan.Service.First.Values.Max()>Tardy;
        }
        // Every step on the bus fills its own stretch of belt and the buffers
        // of its machines before the next one starts, so a long chain keeps the
        // last shelf empty for an hour, and more machines do not help. Buy the
        // parts that cost the most machine time, and only as many as it takes.
        ShopPlan Hasten(ShopPlan selected){
            var edge=new HashSet<int>(external);
            edge.UnionWith(selected.External);
            var graph=selected.Chain;
            bool ore=stock.ShopBoundary==1;
            var cuts=new List<HashSet<int>>();
            int budget=2048;
            while(budget>0){
                var gains=new List<KeyValuePair<double,int>>();
                foreach(var n in graph.Steps.Where(n=>Component(n.Id)&&!keep.Contains(n.Id)).OrderBy(n=>n.Id)){
                    if(canceled())throw new OperationCanceledException();
                    if(budget--<=0)break;
                    var next=Graph(new HashSet<int>(edge){n.Id},true);
                    if(!PreservesShopPorts(next)||ore&&!next.Active.Any(t=>t.Import>1e-7&&Raw(t.Id)))continue;
                    gains.Add(new KeyValuePair<double,int>(Work(next),n.Id));
                }
                if(gains.Count==0)break;
                // One at a time in a small shop. A large one takes several, or
                // the search costs more than all the drawings.
                var step=gains.OrderBy(p=>p.Key).Take(1+gains.Count/8).Select(p=>p.Value).ToArray();
                var cut=new HashSet<int>(edge);cut.UnionWith(step);
                var reduced=Graph(cut,true);
                if(step.Length>1&&(!PreservesShopPorts(reduced)||ore&&!reduced.Active.Any(t=>t.Import>1e-7&&Raw(t.Id)))){
                    cut=new HashSet<int>(edge){step[0]};reduced=Graph(cut,true);
                }
                edge=cut;graph=reduced;cuts.Add(edge);
            }
            best=selected.Layout==null?null:selected;
            ShopPlan quick=null;
            for(int low=0,high=cuts.Count;low<high;){
                int middle=(low+high)/2;
                var option=TryLayout(cuts[middle],verifyRefill:true);
                if(option!=null&&!Late(option)){quick=option;high=middle;}
                else low=middle+1;
            }
            var chosen=quick??best;
            if(chosen==null)return null;
            chosen.Hastened=chosen.External.Where(id=>!selected.External.Contains(id)).OrderBy(id=>id).ToArray();
            return chosen;
        }
        // A coarse preset may leave one tower slot free while making a very
        // costly intermediate on site. Price optional cuts without laying out
        // a page. Each cut can free slots that its own inputs used to occupy.
        void ShortenBus(ShopPlan selected){
            var edge=new HashSet<int>(external);
            edge.UnionWith(selected.External);
            var graph=selected.Chain;
            int budget=1024;
            // If all slots are occupied, free one by making a component
            // whose inputs are already on this bus. Respect local supply,
            // explicit purchases and individually assigned ports.
            if(TowerSlots(graph.Active)==FeedLimit(stock)){
                foreach(var n in graph.Active.Where(n=>n.Import>1e-7&&Component(n.Id)&&!external.Contains(n.Id)&&!Covered(n))){
                    if(canceled())throw new OperationCanceledException();
                    Need make;
                    if(!full.Nodes.TryGetValue(n.Id,out make)||!OnBus(make)||make.Kind!=0||
                        !make.Recipe.In.All(graph.Nodes.ContainsKey))continue;
                    if(budget--<=0)break;
                    var freed=new HashSet<int>(edge);
                    freed.Remove(n.Id);
                    var next=Graph(freed,true);
                    if(TowerSlots(next.Active)>=FeedLimit(stock)||!PreservesShopPorts(next))continue;
                    graph=next;edge=freed;break;
                }
            }
            while(budget>0){
                SupplyChain choice=null;
                int cut=0;
                double work=double.PositiveInfinity;
                foreach(var n in graph.Steps.Where(n=>Component(n.Id)&&!keep.Contains(n.Id)).OrderBy(n=>n.Id)){
                    if(canceled())throw new OperationCanceledException();
                    if(budget--<=0)break;
                    var next=Graph(new HashSet<int>(edge){n.Id},true);
                    if(TowerSlots(next.Active)>FeedLimit(stock)||!PreservesShopPorts(next))continue;
                    double ticks=Work(next);
                    if(ticks<work){cut=n.Id;work=ticks;choice=next;}
                }
                if(choice==null)break;
                edge.Add(cut);graph=choice;
            }
            if(TryLayout(edge,pattern:Stock.PairShelves,verifyRefill:true)==null&&graph!=selected.Chain)
                TryLayout(edge,verifyRefill:true);
        }
        void PackPairs(ShopPlan option,int parallel){
            if(option==null||stock.Dock==0||stock.Limits.Count==0)return;
            var chain=option.Chain;
            var destinations=chain.Steps.Where(n=>!n.IsFinal&&n.Machines.Count==1)
                .Select(n=>chain.Steps.Where(step=>step.Recipe.In.Contains(n.Id)).ToArray())
                .Where(steps=>steps.Length==1&&steps[0].IsFinal&&steps[0].Input==0&&steps[0].Machines.Count==1);
            if(destinations.Select(steps=>steps[0].Id).Distinct().Take(2).Count()<2)return;
            for(int pattern=1;pattern<=4;pattern++)TryLayout(option.External,parallel,pattern);
        }
        ShopPlan Accelerate(ShopPlan selected){
            // A single output sorter on a shared intermediate can strand
            // several consumers. Add parallel feeds only on the inside of
            // the bus, and only if they measurably improve the same order.
            // A small base can afford more parallel production within
            // the cap. Keep it in the search even when a larger base
            // initially supplies its last customer sooner.
            var small=compact;
            Improve(selected);
            if(!Prompt(best)&&small!=null&&!small.External.SetEquals(selected.External)&&(stock.Mode==2||stock.Dock>0))
                Improve(small);
            return best;
        }
        void Improve(ShopPlan selected){
            // Several buses already part the consumers that would compete.
            if(selected.Stock.ShopFold)return;
            if(!Fits(selected)||Prompt(selected))PackPairs(selected,0);
            if(!Fits(selected)||stock.Limits.Count==0||Prompt(best)||selected.Service==null)return;
            if(stock.Mode==2&&stock.Dock==0&&selected.External.Any(id=>
                selected.Chain.Steps.Count(n=>n.Recipe.In.Contains(id))>=5))
                TryLayout(selected.External,0,Stock.ParallelDepot);
            var shared=selected.Chain.Steps.Where(n=>!n.IsFinal)
                .Select(n=>selected.Chain.Steps.Count(step=>step.Recipe.In.Contains(n.Id))).DefaultIfEmpty(0).Max();
            int maxCopies=Math.Min(4,shared);
            for(int copies=2;copies<=maxCopies;copies++){
                var candidate=TryLayout(selected.External,copies);
                if(candidate!=null&&(candidate==best||!Fits(candidate)))PackPairs(candidate,copies);
                if(Prompt(best)||candidate!=null&&!Fits(candidate)&&stock.Dock==0)break;
            }
            // If a late consumer is still starved, compare an unbroken
            // trunk before reserving the first pair for single-use items.
            if(stock.Dock>0&&!Prompt(best)&&selected.External.Count>6&&maxCopies>=2)
                TryLayout(selected.External,maxCopies,Stock.StraightShop);
            if(!Prompt(best))TryBranches(selected);
        }

        // Two consumers compete for one intermediate. Its sole input must
        // be made on site and have no other destination. Choose by the
        // amount of upstream work, independently of product or recipe ids.
        internal static Need SharedStage(SupplyChain chain){
            var stages=chain.Steps.ToArray();
            var consumers=stages.SelectMany(n=>n.Recipe.In).ToLookup(id=>id);
            return stages.Where(m=>!m.IsFinal && m.Recipe.In.Length==1 && m.Machines.Count<=2 &&
                    consumers[m.Id].Count()==2 && consumers[m.Recipe.In[0]].Count()==1)
                .Where(m=>{
                    var root=chain.Nodes[m.Recipe.In[0]];
                    return !root.IsFinal && root.Recipe!=null && root.Machines.Count>=2 && root.Recipe.Out.Length==1;
                })
                .OrderByDescending(m=>chain.Nodes[m.Recipe.In[0]].Machines.Count)
                .ThenByDescending(m=>m.Rate).FirstOrDefault();
        }
        void TryBranches(ShopPlan selected){
            var middle=SharedStage(selected.Chain);
            if(middle==null)return;
            var root=selected.Chain.Nodes[middle.Recipe.In[0]];
            TryLayout(selected.External,2,Stock.SplitBranches);
            // If an odd bank leaves one branch starved, offer one more
            // workshop. It must win the same first-item, refill and cap tests.
            if((root.Machines.Count&1)!=0)
                TryLayout(selected.External,2,Stock.SplitBranches,root);
        }
        // The shelf of a building that another one is made of stays empty until
        // the belt to the next machine is full of these. So the same shop is also
        // drawn with sorters from machine to machine. It may need more ground.
        bool upgrades;
        ShopPlan TryLayout(HashSet<int> buy,int parallel=0,int pattern=0,Need paired=null,bool verifyRefill=false){
            upgrades=false;
            var option=DrawLayout(buy,parallel,pattern,paired,verifyRefill);
            if(pattern!=0||!upgrades)return option;
            var direct=DrawLayout(buy,parallel,Stock.HandOver,paired,verifyRefill);
            var selected=option==null||direct!=null&&Better(direct,option)?direct:option;
            // If either arm can empty the source, handing the part to the shelf
            // first also lets the next workshop take it from there as needed.
            if(selected!=null&&Fits(selected)&&!Prompt(selected)&&!stock.ShopClosed&&stock.Dock==0&&
                stock.Mode==1&&stock.Inlets==null&&!stock.ShopFold&&!stock.KeepLanes&&!stock.PreferHistory&&
                selected.Chain.Steps.All(n=>n.IsFinal)&&selected.Chain.Steps.Any(n=>n.Input>1e-7)){
                var buffered=DrawLayout(buy,parallel,Stock.ThroughShelf,paired,verifyRefill);
                if(buffered!=null&&Better(buffered,selected))return buffered;
            }
            return selected;
        }
        ShopPlan DrawLayout(HashSet<int> buy,int parallel,int pattern,Need paired,bool verifyRefill){
            try{
                if(canceled())throw new OperationCanceledException();
                var plan=Graph(buy,false,parallel,paired);
                if(!PreservesShopPorts(plan)){
                    if(error=="")error="自动供料隐藏了指定入口，请将使用该材料的工序设为自制。";
                    return null;
                }
                var s=stock.Fresh();s.ShopPattern=pattern;
                var inputs=plan.Active.Where(n=>n.Import>1e-7&&!Raw(n.Id)).ToList();
                var sheet=ChainSheets.Mall(plan,s,canceled);
                var option=new ShopPlan{
                    Stock=s,Chain=plan,Layout=sheet,
                    External=new HashSet<int>(inputs.Select(n=>n.Id)),
                    Required=inputs.Count(n=>!external.Contains(n.Id)&&!Covered(n)),Arranged=external
                };
                // Check finite shelves and sustained orders separately. A
                // cheap shared upstream stage can starve its last customer.
                if(pattern==Stock.SplitBranches&&!Fits(option)){
                    FitEnvelope(option,canceled);
                    sheet=option.Layout;
                }
                // One building made of another: the wait decides, not the ground.
                upgrades=stock.Limits.Count>0&&plan.Steps.Any(n=>n.IsFinal&&n.Input>1e-7);
                if(Fits(option)&&option.Service==null&&(verifyRefill||upgrades||sheet.Units.Values.Sum(u=>u.Count)<=32))
                    option.Service=sheet.Forecast(plan,s,canceled,false,verifyRefill?RefillWindow:0);
                if(verifyRefill&&(!Fits(option)||!Restocked(option)))return null;
                if(pattern==Stock.ThroughShelf&&(!Fits(option)||!Prompt(option)||!Restocked(option)))return null;
                if(pattern==Stock.SplitBranches&&(best.Service==null||option.Service==null||option.Service.Fulfilment<.999999||
                    option.Service.First.Count!=sheet.Shelf.Count||option.Service.Seconds>best.Service.Seconds||
                    option.Service.First.Values.Max()>=best.Service.First.Values.DefaultIfEmpty(0).Max()||
                    sheet.Constraints.Count>best.Layout.Constraints.Count))return null;
                if(pattern==0&&parallel==0&&Fits(option)&&
                    (compact==null||sheet.Parts<compact.Layout.Parts))compact=option;
                if(best==null||Better(option,best))best=option;
                return option;
            }catch(PageLimit ex){overLimit=ex;}
            catch(SiteTooSmall ex){narrow=ex.Message;}
            catch(InvalidOperationException ex){if(error=="")error=ex.Message;}
            catch(System.IO.InvalidDataException ex){if(error=="")error=ex.Message;}
            return null;
        }
        internal static bool ServedStarter(ShopPlan p){
            return p.Layout.Balanced&&p.Layout.Shelf.Count>0&&p.External.Count==0&&p.Service!=null&&
                p.Service.Fulfilment>=.999999&&p.Service.First.Count==p.Layout.Shelf.Count;
        }
        internal static bool Prompt(ShopPlan p){
            return p.Service!=null&&p.Service.Fulfilment>=.999999&&
                p.Service.First.Count==p.Layout.Shelf.Count&&p.Service.First.Values.DefaultIfEmpty(0).Max()<=60;
        }
        // Compare cold starts at the LAST bin. One starving product must
        // not be hidden behind the combined throughput of faster products.
        // Coarse intervals avoid buying extra inputs for one simulation tick.
        internal static int CompareService(ShopPlan a,ShopPlan b){
            if(a.Service==null||b.Service==null)
                return (a.Service==null?1:0).CompareTo(b.Service==null?1:0);
            var x=a.Service;var y=b.Service;
            if(Math.Abs(x.Fulfilment-y.Fulfilment)>1e-6)return y.Fulfilment.CompareTo(x.Fulfilment);
            if(a.Layout.Shelf.Count==0||b.Layout.Shelf.Count==0)return 0;
            int missing=(a.Layout.Shelf.Count-x.First.Count).CompareTo(b.Layout.Shelf.Count-y.First.Count);
            if(missing!=0)return missing;
            int first=(x.First.Values.DefaultIfEmpty(0).Max()/10).CompareTo(y.First.Values.DefaultIfEmpty(0).Max()/10);
            return first!=0?first:(x.Seconds/30).CompareTo(y.Seconds/30);
        }
        bool Better(ShopPlan a,ShopPlan b){
            if(Fits(a)!=Fits(b))return Fits(a);
            if(!Fits(a))return a.Layout.Parts<b.Layout.Parts;
            // A third or later tower is useful for more inputs or a materially
            // faster refill. Avoid spending one on a single rounding interval.
            if(a.Layout.Docks!=b.Layout.Docks&&Math.Max(a.Layout.Docks,b.Layout.Docks)>PreviewTowers&&
                Prompt(a)&&Prompt(b)&&Math.Abs(a.Service.Seconds-b.Service.Seconds)<=30&&
                Math.Abs(a.Service.First.Values.DefaultIfEmpty(0).Max()-b.Service.First.Values.DefaultIfEmpty(0).Max())<10){
                var smaller=a.Layout.Docks<b.Layout.Docks?a:b;
                var larger=smaller==a?b:a;
                if(smaller.Layout.Area<=larger.Layout.Area&&smaller.Layout.Parts<=larger.Layout.Parts)
                    return smaller==a;
            }
            int service=CompareService(a,b);
            if(service!=0)return service<0;
            int localA=a.External.Count-a.Required,localB=b.External.Count-b.Required;
            if(localA!=localB)return localA>localB;
            if(a.Layout.Constraints.Count!=b.Layout.Constraints.Count)
                return a.Layout.Constraints.Count<b.Layout.Constraints.Count;
            // For comparable delivery times trade a new external connection
            // only for a meaningful saving (one 4x4 workshop pitch).
            int spaceA=a.Layout.Area+16*a.Required,spaceB=b.Layout.Area+16*b.Required;
            if(stock.Limits.Count>0&&spaceA!=spaceB)return spaceA<spaceB;
            if(a.Required!=b.Required)return a.Required<b.Required;
            return a.Layout.Parts<b.Layout.Parts;
        }
    }
}

