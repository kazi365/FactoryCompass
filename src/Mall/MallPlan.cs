using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;

namespace FactoryCompass {
    // The solver operates on a snapshot. No calls in this file withdraw inventory or change the factory.
    public sealed class Request {
        public int Product,Recipe,FixedMachine,Kind; // 0 assembler, 1 smelter, 2 laboratory
        public int[] Input,Qty;
        public Request(int product,int recipe,int kind,int[] input,int[] qty,int machine=0) {
            if(input==null || input.Length==0 || input.Length>6 || input.Length!=qty.Length || input.Distinct().Count()!=input.Length)
                throw new ArgumentException("该配方的进料口不能自动布置");
            Product=product; Recipe=recipe; Input=input; Qty=qty; Kind=kind; FixedMachine=machine;
        }
    }
    public sealed class Stock {
        public bool InGame,CanDeliver,Compact,SupplyOutputs,BeltOutputs;
        public HashSet<int> Intermediate;
        public bool Suite,ExternalSender,Balanced,Factory,AirBridge;
        // New-game defaults are also used for menu previews.
        public int StackInput=2,StackOutput=1,LegacyStack=1;
        public bool Bidirectional;
        public int Dock,DockSide,StationStack=1,LoopRecipe,RowPolicy,RowSpan,SiteWidth,SiteHeight;
        public bool Cluster,Reverse,PreferHistory,SelfSpray,Narrow,DockWarper,Fractionate;
        internal bool MixedBelts,ShortDock;
        // Private placement probes, never set on the caller's stock.
        internal bool WestBank, TightShelves, NarrowCoating;
        internal int Shelves;
        // Restore the unoptimized template independently of the transport grades.
        internal bool KeepOrder, KeepLanes;
        public int RefRun,RefPitch,RefCount;
        public double RefBelts,RefForks,RefPiles,RefDirect,RefArea;
        public Dictionary<int,int> Trade=new Dictionary<int,int>();
        public int Variant,LabDepth=1,BoxDepth=1,Spray;
        internal OptimizeWeights Weights=OptimizeWeights.Balanced;
        internal bool AutoSpray=false;
        // null means the manual all-productive setting. An explicit set
        // travels with the chosen recipes when a page is split or replayed.
        internal HashSet<int> SprayRecipes;
        internal bool Applies(Formula f){
            return Spray==2||Spray==1&&f.Productive&&(SprayRecipes==null||SprayRecipes.Contains(f.Id));
        }
        internal int NetDoses {get{return Math.Max(1,Doses+(SelfSpray?(int)(Doses*Bonus+.1)-1:0));}}
        public double Bonus=.25,Acc=1,Power=2.5;
        public Dictionary<int,int> MachineIds=new Dictionary<int,int>(),RecipeIds=new Dictionary<int,int>();
        public Func<int,int> Pattern=id=>0;
        public double Gain(Formula f){return Spray==1&&Applies(f)?1+Bonus:1;}
        public double Speed(Formula f){return Spray==2?1+Acc:1;}
        public double Draw(Formula f){return Applies(f)?Power:1;}
        public Dictionary<int,int> Limits=new Dictionary<int,int>();
        public Dictionary<int,double> Rates=new Dictionary<int,double>();
        public Func<int,int> Stack=id=>100;
        public int Startup(bool send){return Math.Min(10,Math.Max(1,(int)Math.Ceiling((send?3:4)*48.0/(Math.Max(.1,CourierSpeed)*Math.Max(1,Carry)))));}
        public double CourierSpeed=6;
        internal double CourierMaxAngle=0;
        internal FacilityProfile Facilities=FacilityProfile.Preview;
        public int Carry=8;
        public int Shape; // automatic, one row, facing rows, expandable
        public int Feed; // 0 auto, 1 ore processing, 2 direct components
        public Dictionary<int,Request> Prep=new Dictionary<int,Request>();
        public int BeltTier,ArmTier,Grade=3,Doses=60;
        public bool Single,IntegratedMall;
        internal const int ParallelDepot=-1,StraightShop=-2,SplitSilicon=-3;
        internal int ShopPattern; // 0 clustered, 1..4 facing pairs
        internal int ShopParallel; // spare parallel workshops for shared intermediates
        internal int ShopBoundary=0; // 0 automatic, 1 ores, 2 components
        public int Grid; // 0 automatic, 1 towers only, 2 prefer satellites, 3 satellites only
        public static int AvailableGrid(int requested,bool towers,bool satellites){
            if(requested==1&&towers)return requested;
            if((requested==2||requested==3)&&satellites)return requested;
            return 0;
        }
        public int Routing; // 0 auto, 1 serial, 2 branch, 3 branch + stack
        public int Outlet; // 0 direct, 1 divide, 2 pile and merge, 3 pair full lanes when available
        public int Limit,Mode,Tier; // mode 0 automatic, 1 lanes, 2 depot. tier 0 automatic, 1..4 explicit.
        public string Version;
        public Func<int,bool> Unlocked;
        public Func<int,int> Bag,Model;
        public Func<int,string> Name;
        public static readonly int[][] Pools={
            new[]{GameIds.AssemblerI,GameIds.AssemblerII,GameIds.AssemblerIII,GameIds.RecomposingAssembler},
            new[]{GameIds.ArcSmelter,GameIds.PlaneSmelter,GameIds.NegentropySmelter},
            new[]{GameIds.MatrixLab,GameIds.SelfEvolutionLab},
            new[]{GameIds.ChemicalPlant,GameIds.QuantumChemicalPlant},
            new[]{GameIds.ParticleCollider},
            new[]{GameIds.Refinery}
        };
        public static readonly int[] Belts={GameIds.BeltI,GameIds.BeltII,GameIds.BeltIII},Arms={GameIds.SorterI,GameIds.SorterII,GameIds.SorterIII,GameIds.PileSorter};
        internal static bool IsBelt(int id) { return id==Belts[0] || id==Belts[1] || id==Belts[2]; }
        internal static bool IsArm(int id) { return id==Arms[0] || id==Arms[1] || id==Arms[2] || id==Arms[3]; }
        public Dictionary<int,int> Used=new Dictionary<int,int>();
        public Stock Fresh() { var t=(Stock)MemberwiseClone(); t.Used=new Dictionary<int,int>(); return t; }
        public int Left(int id) { int n; Used.TryGetValue(id,out n); return Bag(id)-n; }
        public int Take(int[] ids,int n=1,bool strict=false) {
            int forced=ids==Belts?BeltTier:ids==Arms?ArmTier:0;
            if(forced>0){
                if(forced>ids.Length)throw new InvalidOperationException("设备档位超出范围");
                int picked=ids[forced-1];
                if(!Unlocked(picked))throw new InvalidOperationException(Name(picked)+" 还未解锁，请选自动");
                int count;Used.TryGetValue(picked,out count);Used[picked]=count+n;return picked;
            }
            // A fixed piece or the default preview takes the first unlocked
            // grade. Keep inventory and explicit-tier selection separate.
            if(ids.Length==1 || !InGame && Tier<=0){
                foreach(int id in ids){
                    if(!Unlocked(id))continue;
                    int count;Used.TryGetValue(id,out count);Used[id]=count+n;return id;
                }
                throw new InvalidOperationException("尚未解锁 "+Name(ids[0]));
            }
            return TakeAvailable(ids,n,strict);
        }
        int TakeAvailable(int[] ids,int n,bool strict){
            var all=ids.Where(i=>Unlocked(i)).ToList();
            if(all.Count==0) throw new InvalidOperationException("尚未解锁 "+Name(ids[0]));
            int chosen=all[0];
            if(Tier>0 && ids.Length>1) {
                int ix=Math.Min(Tier,ids.Length)-1;
                if(strict && !Unlocked(ids[ix])) throw new InvalidOperationException(Name(ids[ix])+" 还未解锁，请切回自动");
                chosen=all.LastOrDefault(a=>Array.IndexOf(ids,a)<=ix);
                if(chosen==0) chosen=all[0];
            } else if(InGame) {
                int i=all.LastOrDefault(a=>Left(a)>=n);
                if(i!=0) chosen=i;
                else if(n>1) chosen=all.OrderByDescending(a=>Left(a)>0?Left(a):0).First();
            }
            int have; Used.TryGetValue(chosen,out have); Used[chosen]=have+n;
            return chosen;
        }
        public int Miss { get { return !InGame ? 0 : Used.Sum(x=>Math.Max(0,x.Value-Bag(x.Key))); } }
    }
    public sealed partial class Draft {
        public List<BlueprintData> Pages=new List<BlueprintData>();
        public List<bool> Delivery=new List<bool>();
        public Dictionary<int,int> Bill;
        public int Short;
        public string Reason;
        void CountFleet(Stock s){
            if(s.Suite || !Delivery.Any(x=>x))return;
            int total=0;
            foreach(var bp in Pages){
                var ports=bp.buildings.Where(x=>x.itemId==GameIds.Dispenser&&x.parameters[1]==2).ToArray();
                if(ports.Length==0)continue;
                int n=s.ExternalSender?0:s.Startup(false);
                foreach(var x in ports)x.parameters[3]=0;
                total+=ports.Length*n;
                bp.desc=(s.ExternalSender?"图外供货端派机。":"每个需求箱建议放 "+n+" 架运输机。")+"\n"+bp.desc;
            }
            if(total>0)s.Take(new[]{GameIds.LogisticsBot},total);
        }
        public static Draft Solve(List<Request> jobs,Stock stock) {
            if(jobs.Count==0) return null;
            if(jobs.Count>160) throw new InvalidOperationException("一次最多安排 160 台，请分批生成");
            if(stock.Compact && jobs.All(q=>q.Kind==0))return CompactPlan(jobs,stock);
            bool delivery=stock.CanDeliver && stock.Unlocked(GameIds.Dispenser) && stock.Unlocked(GameIds.LogisticsBot);
            if(stock.Mode==2 && !delivery) throw new InvalidOperationException("尚未解锁配送器，请改用传送带");
            if(stock.Mode==1 || !delivery) {
                var common=Build(jobs,stock.Fresh(),0);
                var separate=Build(jobs,stock.Fresh(),3);
                return separate.Short<common.Short || separate.Short==common.Short && separate.Pages.Count<common.Pages.Count ? separate:common;
            }
            if(stock.Mode==2 || !stock.InGame) return Build(jobs,stock.Fresh(),1);
            var variants=new List<Draft>();
            foreach(int kind in new[]{1,2,0,3}) {
                try { variants.Add(Build(jobs,stock.Fresh(),kind)); } catch(InvalidOperationException) { }
            }
            if(variants.Count==0) return Build(jobs,stock.Fresh(),0);
            // Prefer zero missing construction items. At equal shortage, prefer delivery and fewer separate pages.
            return variants.OrderBy(z=>z.Short).ThenByDescending(z=>z.Delivery.Count(v=>v)>0)
                .ThenBy(z=>z.Pages.Count).ThenBy(z=>z.Bill.Values.Sum()).First();
        }
        static Draft Build(List<Request> jobs,Stock s,int kind) {
            var d=new Draft();
            int limit=s.Limit>0?s.Limit:100000;
            var remaining=jobs.ToList();
            int available=s.Bag(GameIds.Dispenser),extra=s.Bag(GameIds.SmallStorage)-jobs.Count;
            var drone=new List<Request>();
            foreach(var job in jobs.OrderBy(z=>z.Input.Length)) {
                if(kind==1 || kind==2 && available>=job.Input.Length+1 && extra>=job.Input.Length) {
                    drone.Add(job); remaining.Remove(job); extra-=job.Input.Length; available-=job.Input.Length+1;
                }
            }
            foreach(bool bots in new[]{true,false}) {
                var list=bots?drone:remaining;
                var segments=new List<Run>();
                while(list.Count>0) {
                    var first=list.OrderByDescending(z=>z.Input.Length).First();
                    var r=new Run(first,bots);
                    list.Remove(first);
                    if(r.Size>limit) throw new InvalidOperationException("单个模块就超过本档蓝图上限，请减少进料或切换供料方式");
                    while(list.Count>0 && kind!=3) {
                        var fit=list.Where(z=>r.CanAdd(z,limit)).OrderBy(z=>z.Input.Except(r.Lanes).Count()).ThenByDescending(z=>z.Input.Length).FirstOrDefault();
                        if(fit==null) break;
                        r.Put(fit); list.Remove(fit);
                    }
                    segments.Add(r);
                }
                var page=new List<Run>(); int count=0,depth=0;
                foreach(var row in segments) {
                    if(page.Count>0 && (count+row.Size>limit || depth+row.Height>52)) {
                        d.PutPage(s,page,bots); page=new List<Run>(); count=depth=0;
                    }
                    page.Add(row); count+=row.Size; depth+=row.Height;
                }
                if(page.Count>0) d.PutPage(s,page,bots);
            }
            d.CountFleet(s);d.Bill=s.Used; d.Short=s.Miss;
            string feed=d.Delivery.All(v=>v)?"配送箱":d.Delivery.Any(v=>v)?"配送箱 + 带":"传送带";
            d.Reason=feed+"  ·  "+(!s.InGame?"主菜单试排": d.Short>0?"还缺 "+d.Short+" 件":"背包够用");
            return d;
        }
        void PutPage(Stock s,List<Run> rows,bool bots) {
            var a=new Layout(s);
            int top=0;
            foreach(var row in rows){a.Place(row,top); top+=row.Height;}
            var bp=a.Finish(rows.SelectMany(x=>x.Items).ToList(),bots);
            if(bp.buildings.Length!=rows.Sum(r=>r.Size)) throw new InvalidDataException("布局计数不一致");
            Pages.Add(bp); Delivery.Add(bots);
        }
    }
    internal sealed class Run {
        public List<Request> Items=new List<Request>();
        public List<int> Lanes=new List<int>();
        public bool Bots,Lab,Wide;
        public Run(Request job,bool bots) { Bots=bots; Lab=job.Kind==2; Wide=job.Input.Length>3; Put(job); }
        public int Pitch { get {return Bots?(Lab?13:11):(Wide? (Lab?9:7) : (Lab?6:4));} }
        public int Height { get { return Bots?(Lab?13:11):(Wide? (Lab?13:11) : (Lab?12:10)); } }
        public int Size {
            get {
                if(Bots) return Items.Sum(q=>3*(q.Input.Length+1)+(Lab?3:2));
                return Items.Sum(q=>q.Input.Length+4)+((Items.Count-1)*Pitch+3)*Lanes.Count;
            }
        }
        public void Put(Request z) {
            Items.Add(z);
            foreach(int p in z.Input) if(!Lanes.Contains(p)) Lanes.Add(p);
        }
        public bool CanAdd(Request z,int cap) {
            if(Lab!=(z.Kind==2) || Items.Count*Pitch+Pitch>54) return false;
            if(Bots) return Size+3*(z.Input.Length+1)+(Lab?3:2)<=cap;
            int next=Lanes.Union(z.Input).Count();
            if(next>(Wide?6:3) || (z.Input.Length>3)!=Wide) return false;
            if(z.Input.Intersect(Lanes).Count()==0 || next>Math.Max(Lanes.Count,z.Input.Length)+1) return false;
            return Size+z.Input.Length+4+next*(Items.Count*Pitch+3)-Lanes.Count*((Items.Count-1)*Pitch+3)<=cap;
        }
    }
}
