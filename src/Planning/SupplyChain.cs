using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Material rates in items per minute. A recipe is expanded only after all its
    // downstream customers have been visited. Rounding is for machines only.
    public sealed class PlantBalance {
        public readonly Dictionary<int,double> Make=new Dictionary<int,double>(), Use=new Dictionary<int,double>();
        public readonly HashSet<int> Confirmed=new HashSet<int>();
        public readonly Dictionary<int,int> Stores=new Dictionary<int,int>();
        public static double At(Dictionary<int,double> items,int id){double v;return items.TryGetValue(id,out v)?v:0;}
        public double Free(int id){return Math.Max(0,At(Make,id)-At(Use,id));}
        public void Count(Formula f,double speed) {
            if(f==null || f.Ticks<=0 || speed<=0)return;
            double cycles=speed*3600/f.Ticks;
            // Make is also used directly by "只补缺口". Net internal returns
            // per recipe, before aggregating unrelated machines on the planet.
            for(int i=0;i<f.In.Length;i++)if(Array.IndexOf(f.Out,f.In[i])>=0){
                foreach(var flow in f.NetFlow(1)){
                    if(flow.Value>0)Plan.Add(Make,flow.Key,cycles*flow.Value);
                    if(flow.Value<0)Plan.Add(Use,flow.Key,-cycles*flow.Value);
                }
                return;
            }
            for(int n=0;n<f.In.Length;n++)Plan.Add(Use,f.In[n],cycles*f.Qty[n]);
            for(int n=0;n<f.Out.Length;n++)Plan.Add(Make,f.Out[n],cycles*f.Yield[n]);
        }
    }
    public sealed class Need {
        public int Id,Level,MinCount,Kind;
        public Formula Recipe;
        public double Final,Input,Borrow,Reused,Rate,Capacity;
        // Extra jobs in a station module do not change the signed material bill.
        internal int InstalledMinimum;
        // What those extra machines are there to make.
        internal double Reserve;
        // Nominal machine capacity is still used for duty and power. A row
        // cannot deliver more than its finite sorter sockets can move.
        internal double SorterLimit=double.PositiveInfinity;
        internal double OriginalSorterLimit=double.PositiveInfinity;
        internal bool NearestInputs;
        public double Gain=1,Speed=1,Draw=1;
        public string Boundary="";
        public List<Request> Machines=new List<Request>();
        public bool IsFinal {get{return MinCount>0;}}
        // Made among the shelves of a shop, for a part that needs their goods.
        internal bool Kept;
        internal bool OnShelf {get{return IsFinal||Kept;}}
        public double Import {get{return Recipe==null?Math.Max(0,Input-Reused):Borrow;}}
        public double Load {get{return Capacity>0?Rate/Capacity:0;}}
    }
    internal sealed class MachineBudgetExceeded : InvalidOperationException {
        internal MachineBudgetExceeded(int limit)
            :base("仅生产设备就超过 "+limit+" 件，请拆分目标或外接中间品。") {}
    }
    public sealed class SupplyChain {
        public readonly Dictionary<int,Need> Nodes=new Dictionary<int,Need>();
        public readonly List<Need> Order=new List<Need>();
        public readonly HashSet<int> ManualSupply=new HashSet<int>();
        public readonly PlantBalance Planet;
        public double Power;
        internal bool NeedsSorterTrial;
        public int Stages;
        public readonly Planner Data;
        readonly Stock stock;
        readonly Func<int,int> category;
        readonly ISet<int> buy;
        // Only large automatic local-station chains use the extra capacity.
        // Keep small layouts, explicit transport, limited pages and spray unchanged.
        internal Dictionary<int,double> ModuleTargets { get; private set; }
        // What some stages make with a machine more, or null. Only for stages
        // whose goods leave by drone.
        internal Dictionary<int,double> Spares { get; private set; }
        internal bool Imported(int id){return buy.Contains(id)&&!requested.Contains(id);}
        readonly bool usePlanet;
        readonly HashSet<int> path=new HashSet<int>();
        readonly HashSet<int> requested;
        public IEnumerable<Need> Active {get{return Order.Where(n=>n.Input+n.Final>1e-7);}}
        public IEnumerable<Need> Steps {get{return Active.Where(n=>n.Rate>1e-7);}}
        // An automatic cut at a consumer would hide the player's decision
        // about an ingredient. Order runs from products to ingredients.
        internal void KeepConsumers(HashSet<int> keep,HashSet<int> supplied){
            for(int i=Order.Count-1;i>=0;i--){
                var n=Order[i];
                if(n.Rate>1e-7&&n.Recipe.In.Any(id=>keep.Contains(id)||supplied.Contains(id)))
                    keep.Add(n.Id);
            }
        }
        public SupplyChain(Planner p,Stock inventory,Func<int,int> kind,Dictionary<int,int> basket,double target,
            ISet<int> external,PlantBalance planet,bool useExisting)
            :this(p,inventory,kind,basket,target,external,planet,useExisting,false) { }
        internal SupplyChain(Planner p,Stock inventory,Func<int,int> kind,Dictionary<int,int> basket,double target,
            ISet<int> external,PlantBalance planet,bool useExisting,bool demandOnly,
            Dictionary<int,double> installed=null,int copies=1) {
            if(basket.Count==0||basket.Any(k=>k.Value<=0)||!(target>0&&target<=10000))throw new InvalidOperationException("请先勾选建筑并检查补货目标。");
            stock=inventory.Fresh();category=kind;buy=external;Data=p;Planet=planet;usePlanet=useExisting;
            requested=new HashSet<int>(basket.Keys);
            foreach(var kv in basket.OrderBy(v=>v.Key)) {
                var n=Visit(kv.Key);
                if(n.Recipe==null)throw new InvalidOperationException(stock.Name(kv.Key)+" 无法生产，"+n.Boundary);
                double goal;
                n.Final=stock.Rates.TryGetValue(kv.Key,out goal)?goal:kv.Value*target;
                if(!(n.Final>0 && n.Final<=10000))throw new InvalidOperationException("每种成品的目标应在 0 到 10000 之间。");
                n.MinCount=kv.Value;
            }
            Order.Reverse();
            foreach(var n in Order) {
                if(n.Recipe==null || n.Input+n.Final<1e-7)continue;
                if(usePlanet && n.Input>0 && Planet.Free(n.Id)>0) {
                    int count;bool present=Planet.Stores.TryGetValue(n.Id,out count)&&count>0;
                    if(present||Planet.Confirmed.Contains(n.Id))n.Borrow=Math.Min(n.Input,Planet.Free(n.Id));
                    else ManualSupply.Add(n.Id);
                }
                n.Rate=n.Final+n.Input-n.Borrow;
                if(n.Rate<1e-7)continue;
                var f=n.Recipe;
                n.Gain=stock.Gain(f);n.Speed=stock.Speed(f);n.Draw=stock.Draw(f);
                Stages=Math.Max(Stages,n.Level+1);
                for(int j=0;j<f.In.Length;j++){
                    var child=Nodes[f.In[j]];
                    child.Input+=n.Rate*f.Qty[j]/(f.Amount(n.Id)*n.Gain);
                    child.Level=Math.Max(child.Level,n.Level+1);
                }
            }
            if(stock.Single){
                foreach(var producer in Steps.Where(n=>n.Recipe.Out.Length==2)){
                    int side=producer.Recipe.Out.First(id=>id!=producer.Id);
                    Need sink;
                    if(!Nodes.TryGetValue(side,out sink)||sink.Recipe!=null||sink.Input<=0)continue;
                    double gross=producer.Rate*producer.Recipe.Amount(side)/producer.Recipe.Amount(producer.Id);
                    sink.Reused+=Math.Min(gross,sink.Import);
                }
            }
            // Price the graph before allocating machines. A verified supply
            // point may remove a branch that alone exceeds the machine cap.
            if(demandOnly)return;
            // A machine, including every upper lab, consumes at least one
            // blueprint part. Larger factory graphs can still be partitioned
            // from the demand-only pass without allocating every machine.
            int budget=stock.Single&&stock.Limit>0?Math.Min(LayoutLimits.PageParts,stock.Limit):LayoutLimits.PageParts;
            int allocated=0;
            // Reserve preferred equipment for final machines, then shared inputs.
            foreach(var n in Steps.OrderByDescending(x=>x.IsFinal).ThenBy(x=>x.Level).ThenBy(x=>x.Id)){
                var f=n.Recipe;
                int minimum=n.MinCount;
                if(stock.IntegratedMall&&!n.IsFinal&&stock.ShopParallel>1)
                    minimum=Math.Min(stock.ShopParallel,Steps.Count(step=>step.Recipe.In.Contains(n.Id)));
                if(stock.IntegratedMall&&n.Id==stock.ShopPairedStage)
                    minimum=Math.Max(minimum,stock.ShopPairedCount);
                double goal=n.Rate;
                if(installed!=null)goal=Math.Max(goal,PlantBalance.At(installed,n.Id)/copies);
                double deliverable=0,originalDelivery=0;
                while(deliverable+1e-7<goal || n.Machines.Count<minimum){
                    if(++allocated>budget)throw new MachineBudgetExceeded(budget);
                    int selected;
                    int machine=stock.MachineIds.TryGetValue(n.Id,out selected)&&stock.Tier==0&&Stock.Pools[n.Kind].Contains(selected)?
                        stock.Take(new[]{selected}):stock.Take(Stock.Pools[n.Kind],1,true);
                    var m=p.Machines[f.Type].FirstOrDefault(x=>x.Id==machine);
                    if(m==null || m.Speed<=0)throw new InvalidOperationException("无法读取 "+stock.Name(machine)+" 的生产速度。");
                    double capacity=n.Gain*n.Speed*m.Speed*3600*f.Amount(n.Id)/f.Ticks;
                    if(n.Machines.Count==0)n.SorterLimit=ArmTransport.RowLimit(stock,n,capacity);
                    // Price the old row only over machines the recipe would
                    // have requested before accounting for sorter limits.
                    // An extra machine needed by that old row must not mask
                    // a genuine shortfall when checking the new row.
                    if(n.Capacity+1e-7<n.Rate || n.Machines.Count<minimum)
                        originalDelivery+=Math.Min(capacity,n.OriginalSorterLimit);
                    deliverable+=Math.Min(capacity,n.SorterLimit);
                    n.Capacity+=capacity;
                    Power+=m.MW*n.Draw;
                    n.Machines.Add(new Request(n.Id,f.Id,n.Kind,f.In,f.Qty,machine));
                }
                if(goal>n.Rate+1e-7){n.InstalledMinimum=n.Machines.Count;n.Reserve=goal;}
                if(originalDelivery+1e-7<n.Rate)NeedsSorterTrial=true;
                else if(n.NearestInputs){
                    // Rounding the mechanical production count up can leave
                    // enough capacity to keep the existing socket order.
                    n.NearestInputs=false;
                    n.SorterLimit=n.OriginalSorterLimit;
                }
            }
            if(installed==null && !useExisting && stock.Factory && stock.Single &&
                !stock.IntegratedMall && stock.Inlets==null && stock.Dock==0 && stock.Spray==0 && !stock.AutoSpray &&
                (stock.Zone==null || stock.Zone.Index==0) &&
                (stock.BeltTier==0 || stock.BeltTier==Stock.Belts.Length) &&
                (stock.ArmTier==0 || stock.ArmTier==Stock.Arms.Length) &&
                (stock.Limit==0 || stock.Limit>=LayoutLimits.SheetParts) &&
                stock.SiteWidth==0 && stock.SiteHeight==0 &&
                stock.StationStack==4 && stock.StackInput==4 && stock.StackOutput==4 &&
                stock.Unlocked(GameIds.PLS) && stock.Unlocked(Stock.Belts.Last()) &&
                Steps.Any(n=>n.Rate>stock.StationStack*ArmTransport.Belt(Stock.Belts.Last())))
                ModuleTargets=SizeStationModules();
            if(installed==null && !useExisting && stock.Factory && stock.Single && !stock.IntegratedMall && ModuleTargets==null)
                Spares=Reserves();
        }

        // An ore stage that runs full never makes up for what the belts and
        // stores below it take while a line fills. The tower that loses the
        // race for the rest halts the product for minutes, at any time in the
        // first hours. One more machine settles that. Only ores behind many
        // goods need it: a short line is full before it matters.
        const int SharedBy=9,LongRow=6;
        // While a line fills, the shared stages also make what the stores below
        // them take. With a tenth to spare white matrix at 60/min made 52 for
        // more than an hour when the towers were built in the other order. With
        // a fifth it is steady after a quarter of an hour, on no more ground.
        // Three tenths made small orders a third larger.
        const double MostReserve=1.20;
        // The same race runs for every item with several consumers. One whose
        // machines are rounded up runs flat out until its own store is full and
        // takes the share of the others: white matrix at 60/min stood still for
        // four minutes that way, 50 minutes after it had reached its goal. So
        // the shared stage and all it is made of get what the rounded consumers
        // can take. Simulated with the game's own code (0.10.35).
        Dictionary<int,double> Reserves(){
            var above=new Dictionary<int,HashSet<int>>();
            var made=new Dictionary<int,double>();
            // Order runs from products to ingredients.
            foreach(var n in Steps){
                HashSet<int> goods;
                if(!above.TryGetValue(n.Id,out goods))goods=new HashSet<int>();
                foreach(int id in n.Recipe.In){
                    HashSet<int> more;
                    if(!above.TryGetValue(id,out more))above.Add(id,more=new HashSet<int>());
                    more.UnionWith(goods);more.Add(n.Id);
                }
                int count=n.Machines.Count;
                if(!n.IsFinal && n.Kind==1 && goods.Count>=SharedBy && count>=LongRow && n.Load>=.95 &&
                    n.Recipe.In.All(id=>Nodes[id].Recipe==null))made.Add(n.Id,n.Capacity*(count+1)/count);
            }
            // With more than a tower slot of one item, a stage has dozens of
            // machines and rounding is no longer worth a tenth. There the
            // reserve only made the sheet too large for one piece of ground.
            bool heavy=Steps.Any(n=>n.Rate>stock.StationStack*ArmTransport.Belt(Stock.Belts.Last()));
            // Nearer the poles the rows are few and a wider sheet is one more
            // sheet, so the reserve stays where it was measured.
            bool low=stock.Zone==null || stock.Zone.Middle;
            if(low && !heavy && above.Values.Any(g=>g.Count>=SharedBy)){
                var sized=SizeStationModules(null,MostReserve);
                var uses=Steps.SelectMany(n=>n.Recipe.In.Distinct()).ToLookup(id=>id);
                var scarce=new HashSet<int>();
                if(sized!=null)foreach(var n in Steps){
                    if(n.IsFinal || !scarce.Contains(n.Id) && uses[n.Id].Count()<2)continue;
                    scarce.UnionWith(n.Recipe.In);
                    if(sized[n.Id]>n.Capacity+1e-7)made[n.Id]=Math.Max(PlantBalance.At(made,n.Id),sized[n.Id]);
                }
            }
            if(low && !heavy && !stock.Closed)foreach(int id in FullBranches(made)){
                var n=Nodes[id];int count=n.Machines.Count;
                made[id]=Math.Max(PlantBalance.At(made,id),n.Capacity*(count+1)/count);
            }
            return made.Count==0?null:made;
        }

        // Stages in a row that all run full hand on every pause and never make
        // up for one: warpers at 180/min stayed at 120 in the game (0.10.35).
        // One with some room in it does, given time.
        // All of the branch gets a machine more. With only some of its stages
        // the others were short again. A few pieces a minute are not worth it:
        // there one machine more is a large part of the sheet.
        const int BranchLength=4;
        const double FullLoad=.97,SmallOrder=30;
        List<int> FullBranches(Dictionary<int,double> spare){
            var found=new List<int>();
            if(Steps.Any(n=>n.IsFinal && n.Final<SmallOrder))return found;
            var full=Steps.Where(n=>!n.IsFinal && n.Machines.Count>0 && n.Load>=FullLoad && !spare.ContainsKey(n.Id)).ToArray();
            var ids=new HashSet<int>(full.Select(n=>n.Id));
            // Stages of the longest full row above and below, with the stage itself.
            var up=new Dictionary<int,int>();var down=new Dictionary<int,int>();
            foreach(var n in full){
                int length;up.TryGetValue(n.Id,out length);up[n.Id]=++length;
                foreach(int id in n.Recipe.In){
                    int other;up.TryGetValue(id,out other);
                    if(ids.Contains(id))up[id]=Math.Max(other,length);
                }
            }
            foreach(var n in full.Reverse())down[n.Id]=1+n.Recipe.In.Where(ids.Contains).Select(id=>down[id]).DefaultIfEmpty(0).Max();
            found.AddRange(full.Where(n=>up[n.Id]+down[n.Id]>BranchLength).Select(n=>n.Id));
            // The last stage follows when one of its own ingredients is part of such a row.
            foreach(var n in Steps.Where(n=>n.IsFinal && n.Machines.Count>0 && n.Load>=FullLoad))
                if(n.Recipe.In.Any(found.Contains))found.Add(n.Id);
            return found;
        }

        // The same process without a machine more than the rates ask for. Goods
        // that stay on the belts of one sheet do not race for a tower.
        internal SupplyChain Lean(){
            if(Spares==null || requested.Count!=1)return null;
            int id=requested.Single();
            var lean=new SupplyChain(Data,stock,category,new Dictionary<int,int>{{id,Nodes[id].MinCount}},
                Nodes[id].Final/Nodes[id].MinCount,buy,Planet,usePlanet,false,new Dictionary<int,double>());
            return lean.Steps.Count()==Steps.Count() && lean.Steps.All(n=>Nodes.ContainsKey(n.Id) &&
                n.Recipe==Nodes[n.Id].Recipe && Math.Abs(n.Rate-Nodes[n.Id].Rate)<1e-5)?lean:null;
        }

        // Consumers precede their suppliers. Sum the input of the rounded rows
        // before sizing a shared producer. Do not compound a flat safety factor
        // down the tree, or promise the by-products of idle reserve machines.
        internal Dictionary<int,double> SizeStationModules(Dictionary<int,double> selected=null,double most=1.10){
            var demand=new Dictionary<int,double>();
            var targets=new Dictionary<int,double>();
            var uses=Steps.SelectMany(n=>n.Recipe.In.Distinct()).ToLookup(id=>id);
            if(!Steps.Any(n=>uses[n.Id].Count()>1))return null;
            foreach(var n in Steps){
                int banks=Math.Max(1,(int)Math.Ceiling(n.Rate/10000));
                double goal=n.Rate;
                if(!n.IsFinal){
                    double floor=uses[n.Id].Count()>1 ? n.Rate*1.05 : n.Rate;
                    goal=Math.Max(floor,PlantBalance.At(demand,n.Id)-n.Reused-n.Borrow);
                    // A slow recipe may be rounded to one whole machine for
                    // a trickle. Bound how far that propagates to a common feed.
                    goal=Math.Min(goal,n.Rate*most);
                }
                targets[n.Id]=goal;
                double one=Math.Min(n.SorterLimit,n.Capacity/n.Machines.Count);
                // Earlier modules already know their real copy count and
                // machine mix. A split into extra banks rounds each one up.
                double installed;
                if(selected==null || !selected.TryGetValue(n.Id,out installed))
                    installed=banks*Math.Ceiling(goal/(banks*one)-1e-7)*one;
                var f=n.Recipe;
                double cycles=installed/(n.Gain*f.Amount(n.Id));
                for(int j=0;j<f.In.Length;j++)Plan.Add(demand,f.In[j],cycles*f.Qty[j]);
            }
            return targets;
        }
        // An isolated, primed refinery row has one real stage. Only fresh
        // ingredients are infinite sources. The recycled ingredient is never
        // a supply node, even when the requested product is the coproduct.
        internal SupplyChain(Planner p,Stock s,Formula f,int product,double target,double capacity,int machine){
            Data=p;stock=s;Planet=new PlantBalance();requested=new HashSet<int>{product};
            buy=new HashSet<int>();Stages=1;
            var n=new Need{Id=product,Recipe=f,Rate=capacity,Final=target,Capacity=capacity,
                MinCount=1,Gain=s.Gain(f),Speed=s.Speed(f)*ChainSheets.LoopDuty(machine,s.Speed(f)),Draw=s.Draw(f)};
            Order.Add(n);Nodes.Add(product,n);
            foreach(var entry in Planner.Balance(f,product,capacity,n.Gain-1).Supply){
                var raw=new Need{Id=entry.Key,Input=entry.Value};
                Order.Add(raw);Nodes.Add(raw.Id,raw);
            }
        }
        public static Plan LoopBalance(Planner planner,int recipe,int product,double rate){
            Formula loop;
            if(!planner.Loops.TryGetValue(recipe,out loop))throw new InvalidOperationException("找不到循环配方");
            if(planner.Known!=null&&!planner.Known(recipe))throw new InvalidOperationException("循环配方尚未解锁");
            return Planner.Balance(loop,product,rate);
        }
        Need Visit(int id) {
            if(path.Contains(id)||path.Count>40)throw new InvalidOperationException("发现循环配方，请把 "+stock.Name(id)+" 改为外接。");
            Need n;
            if(Nodes.TryGetValue(id,out n))return n;
            n=new Need{Id=id}; Nodes.Add(id,n);
            int explicitRecipe;
            if(stock.RecipeIds.TryGetValue(id,out explicitRecipe)&&Data.Loops.ContainsKey(explicitRecipe)&&
                    (requested.Contains(id)||!buy.Contains(id)))
                throw new InvalidOperationException("循环配方仅支持净产量试算，需要启动料与回流带。请将 "+stock.Name(id)+" 设为外接。");
            List<Formula> options;
            if(!requested.Contains(id)&&(buy.Contains(id)||stock.Feed==2))n.Boundary="指定外接";
            else if(!requested.Contains(id)&&!stock.RecipeIds.ContainsKey(id)&&(id>=GameIds.Water&&id<=GameIds.LastRawResource || id==GameIds.Hydrogen || id==GameIds.Deuterium || id==GameIds.Photon))n.Boundary="采集或外供";
            else if(!Data.Recipes.TryGetValue(id,out options))n.Boundary="外部供应";
            else {
                bool supported=false;
                int pick;stock.RecipeIds.TryGetValue(id,out pick);
                foreach(var f in Data.Ranked(id,pick)){
                    int k=category(f.Type);
                    if(k<0 || k>(stock.Factory?5:1) || (f.Out.Length!=1&&(!stock.Factory||f.Out.Length!=2)) || !f.Out.Contains(id) || f.In.Length<1 || f.In.Length>6 ||
                        f.In.Contains(id)||f.In.Distinct().Count()!=f.In.Length)continue;
                    supported=true;
                    if(!stock.Unlocked(id) || (Data.Known!=null&&!Data.Known(f.Id)) || !Stock.Pools[k].Any(stock.Unlocked))continue;
                    if(f.Out.Length>1&&Nodes.Values.Any(a=>a.Recipe!=null&&a.Recipe.Id==f.Id))continue;
                    n.Kind=k;n.Recipe=f;break;
                }
                if(n.Recipe==null)n.Boundary=supported?"科技未解锁":"需专用产线";
            }
            if(n.Recipe!=null) {
                path.Add(id);
                foreach(int input in n.Recipe.In)Visit(input);
                path.Remove(id);
            }
            Order.Add(n);return n;
        }
    }
}
