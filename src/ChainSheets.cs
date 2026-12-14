using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class Draft {
        internal static Draft Layer(List<Request> jobs,Stock s,bool bots) {
            return StripsFor(jobs,s.Fresh(),false,bots);
        }
    }
    public sealed partial class ChainSheets {
        public readonly Draft Layouts=new Draft{Bill=new Dictionary<int,int>()};
        public readonly List<int> Level=new List<int>();
        public bool Joined,Bots;
        public int Couriers,Missing;
        public readonly List<string> Flights=new List<string>();
        public string Issue="";
        public double Power;
        public readonly Dictionary<int,List<Request>> Units=new Dictionary<int,List<Request>>();
        public readonly Dictionary<int,double> Capacity=new Dictionary<int,double>();
        public readonly List<string> Constraints=new List<string>();
        static void AddBill(Dictionary<int,int> counts,int id,int value) {
            int before; counts.TryGetValue(id,out before);counts[id]=before+value;
        }
        public static ChainSheets Make(SupplyChain plan, Stock s){
            return Compare(plan,s).First();
        }
        static ChainSheets Compact(SupplyChain plan,Stock source,bool bots) {
            if(source.Spray>0||plan.Active.Any(n=>n.Borrow>0 || n.IsFinal && n.Input>0 || n.Recipe==null && n.Id!=GameIds.IronOre && n.Id!=GameIds.CopperOre && n.Id!=GameIds.Stone))return null;
            var jobs=plan.Steps.Where(n=>n.IsFinal).SelectMany(n=>n.Machines).ToList();
            if(jobs.Count>15 || !Layout.CanSmelt(jobs,source))return null;
            var s=source.Fresh();s.Mode=bots?2:1;s.Feed=1;s.Shape=source.Shape;s.Compact=true;
            try {
                var line=Draft.Solve(jobs,s);
                if(line.Pages.Count!=1)return null;
                if(source.Balanced && line.Pages[0].buildings.Count(b=>b.recipeId==5)!=3)return null;
                var candidate=new ChainSheets{Joined=true,Bots=bots,Balanced=source.Balanced};
                candidate.Append(line,0);
                candidate.ReadUnits(plan);
                if(plan.Steps.Any(n=>PlantBalance.At(candidate.Capacity,n.Id)+1e-7<n.Rate))return null;
                return candidate;
            }catch(InvalidOperationException){return null;}
        }
        static ChainSheets Stages(SupplyChain plan,Stock source,bool bots) {
            var result=new ChainSheets{Bots=bots};
            foreach(var g in plan.Steps.GroupBy(n=>n.Level).OrderByDescending(g=>g.Key)) {
                var tasks=g.OrderBy(n=>n.Id).SelectMany(n=>n.Machines).ToList();
                var s=source.Fresh();s.Mode=bots?2:1;s.Feed=2;s.Compact=true;
                s.Shape=g.Key==0?source.Shape:0;
                if(s.Variant>=10&&source.Shape!=3)s.Shape=source.Shape;
                s.Intermediate=new HashSet<int>(plan.Steps.Where(q=>q.Input-q.Borrow>1e-7).Select(q=>q.Id));
                s.SupplyOutputs=bots && g.Key>0;
                s.BeltOutputs=!bots && g.Key>0;
                s.Bag=delegate(int id){int used;result.Layouts.Bill.TryGetValue(id,out used);return Math.Max(0,source.Bag(id)-used);};
                var regular=tasks.Where(t=>t.Kind<2&&plan.Nodes[t.Product].Recipe.Out.Length==1).ToList();
                if(s.Variant>=16&&source.Shape==0)s.Shape=1;
                if(regular.Count>0)result.Append(Draft.Layer(regular,s,bots),g.Key);
                foreach(var group in tasks.Except(regular).GroupBy(t=>t.Product)){
                    var n=plan.Nodes[group.Key];
                    int secondary=n.Recipe.Out.FirstOrDefault(item=>item!=n.Id);
                    result.Append(Layout.Process(group.ToList(),s,bots,secondary),g.Key);
                    if(secondary>0)result.Warn(result.Level.Count-1,"请持续取走副产物 "+s.Name(secondary)+"，防止堵塞");
                }
            }
            result.ReadUnits(plan);
            if(plan.Steps.Any(n=>PlantBalance.At(result.Capacity,n.Id)+1e-7<n.Rate))
                throw new InvalidOperationException("布局产能低于补货目标，请重新选择设备。");
            return result;
        }
        void Append(Draft d,int level){
            foreach(var p in d.Pages)Level.Add(level);
            Layouts.Pages.AddRange(d.Pages);Layouts.Strips.AddRange(d.Strips);Layouts.Delivery.AddRange(d.Delivery);
            foreach(var k in d.Bill)AddBill(Layouts.Bill,k.Key,k.Value);
        }
        void ReadUnits(SupplyChain plan) {
            var recipes=plan.Steps.GroupBy(n=>n.Recipe.Id).ToDictionary(g=>g.Key,g=>g.First());
            foreach(var page in Layouts.Pages)foreach(var b in page.buildings.Where(v=>v.recipeId>0)){
                Need n;
                if(!recipes.TryGetValue(b.recipeId,out n))throw new InvalidOperationException("布局中出现额外工序。");
                var f=n.Recipe;
                var m=plan.Data.Machines[f.Type].First(q=>q.Id==b.itemId);
                if(!Units.ContainsKey(n.Id))Units[n.Id]=new List<Request>();
                Units[n.Id].Add(new Request(n.Id,f.Id,n.Kind,f.In,f.Qty,b.itemId));
                Power+=m.MW*n.Draw;
                Plan.Add(Capacity,n.Id,n.Speed*n.Gain*m.Speed*3600*f.Amount(n.Id)/f.Ticks);
            }
        }
        // A scarce intermediate pulled from two stages can be drained by one of
        // them indefinitely. Put the fleet on the producing side for that item.
        public readonly HashSet<int> Dispatch=new HashSet<int>();
        int Fleet(int k,int material,double rate,bool push,Stock s) {
            const double oneWay=30.0;
            double capacity=Math.Max(.1,s.CourierSpeed)*Math.Max(1,s.Carry);
            double load=rate*2*oneWay/(60*capacity);
            // Start-up reserve for partial loads and filling the belts.
            double initial=(push?3:4)*6.0*8.0/capacity;
            int count=Math.Max(1,(int)Math.Ceiling(Math.Max(initial,load)));
            if(count>10)Warn(k,s.Name(material)+" 运力不足，缩短配送距离或拆分产线");
            return Math.Min(10,count);
        }
        internal void Audit(SupplyChain plan,Stock s){
            if(Single){
                foreach(var warning in transportWarnings)Constraints.Remove(warning);
                transportWarnings.Clear();
            }
            if(Bots)foreach(var n in plan.Steps.Where(n=>n.Input>0 && n.Borrow<=1e-7))
                if(Layouts.Strips.Count(t=>t.Feeds.Contains(n.Id))>1)Dispatch.Add(n.Id);
            var recipes=plan.Steps.GroupBy(n=>n.Recipe.Id).ToDictionary(g=>g.Key,g=>g.First());
            for(int k=0;k<Layouts.Pages.Count;k++){
                var bp=Layouts.Pages[k];var row=Layouts.Strips[k];
                var pieces=bp.buildings;
                var arms=pieces.Where(a=>Stock.Arms.Contains(a.itemId)).ToList();
                foreach(var arm in arms)if(arm.inputObj==null||arm.outputObj==null)throw new InvalidOperationException("分拣器缺少端点。");
                var imports=AuditTransfers(k,pieces,arms,plan,recipes,s);
                if(Single)return;
                int belt=pieces.Where(b=>Stock.Belts.Contains(b.itemId)).Select(b=>(int)b.itemId).DefaultIfEmpty(GameIds.BeltIII).Min();
                double max=belt==GameIds.BeltI?360:belt==GameIds.BeltII?720:1800;
                var advice=new List<string>();var senders=new List<string>();
                foreach(int material in row.Feeds){
                    double needed=PlantBalance.At(imports,material);
                    if(Joined&&plan.Nodes.ContainsKey(material))needed=plan.Nodes[material].Import;
                    row.InputRates[material]=needed;
                    if(needed>max+1e-7)Warn(k,s.Name(material)+" 可能超过单条带的运量");
                    if(!Bots)continue;
                    var port=pieces.FirstOrDefault(b=>b.itemId==GameIds.Dispenser&&b.filterId==material&&b.parameters[1]==2);
                    if(port==null)throw new InvalidOperationException("缺少 "+s.Name(material)+" 的需求箱。");
                    var chest=port.inputObj;
                    if(arms.Where(a=>a.inputObj==chest).Sum(a=>ArmTransport.Rate(s,a))+1e-7<needed)Warn(k,s.Name(material)+" 需求箱出料较慢");
                    if(s.ExternalSender && !Units.ContainsKey(material)){
                        advice.Add(s.Name(material)+"由图外送");
                    }else if(Dispatch.Contains(material)){
                        advice.Add(s.Name(material)+"×0");
                    }else{
                        int take=Fleet(k,material,needed,false,s);
                        advice.Add(s.Name(material)+"×"+take);
                        Couriers+=take;
                    }
                }
                if(Bots){
                    var devices=pieces.Where(b=>b.itemId==GameIds.Dispenser).ToArray();
                    foreach(var depot in devices)depot.parameters[3]=0; // keep the unassigned side empty
                    foreach(var group in devices.Where(b=>b.parameters[1]==1&&Dispatch.Contains(b.filterId)).GroupBy(b=>b.filterId)) {
                        int id=group.Key;
                        double perPort=plan.Nodes[id].Rate/Units[id].Count;
                        int send=Fleet(k,id,perPort,true,s);
                        senders.Add(s.Name(id)+(group.Count()==1?"×":"各×")+send);
                        Couriers+=send*group.Count();
                    }
                }
                Flights.Add(!Bots?"":"需求箱  "+string.Join("  ",advice.ToArray())+
                    (senders.Count>0?"    供货箱  "+string.Join("  ",senders.ToArray()):""));
                string goods=string.Join("、",row.Orders.Select(q=>q.Product).Distinct().Select(s.Name).ToArray());
                string prefix=(Balanced?"分路供铁  ":"")+"第 "+(k+1)+" / "+Layouts.Pages.Count+" 张";
                string note=Bots?"运输机建议（单程 30 米） "+Flights.Last()+"。×0 由上游送，未列出的箱子不放机。":
                    Joined?"左端接入原矿。":"手动按图标接入下游带头。侧出料的箱子请另配分拣器。";
                string message=prefix+"   "+goods+"\n进料从上到下  "+string.Join("、",row.Feeds.Select(s.Name).ToArray())+"\n"+note;
                bp.desc=message.Length<=190?message:message.Substring(0,189)+"…";
                bp.shortDesc="规划 "+(k+1).ToString("00")+" "+s.Name(row.Orders.First().Product)+(row.Orders.Select(q=>q.Product).Distinct().Count()>1?"等":"");
            }
            // Both iron consumers can share one outbound depot group. Basic
            // sorters cannot guarantee fairness despite nominal recipe capacity.
            Need final;
            if(!Joined && Bots && Dispatch.Contains(GameIds.IronIngot) && plan.Nodes.TryGetValue(GameIds.AssemblerI,out final) &&
               final.Final>=4 && Units.ContainsKey(GameIds.BeltI)&&Units.ContainsKey(GameIds.SorterI)&&
               Layouts.Bill.ContainsKey(GameIds.SorterI)&&!Layouts.Bill.Keys.Any(id=>id>=GameIds.SorterII&&id<=GameIds.PileSorter))
                Warn(Layouts.Pages.Count-1,"铁块多处分流，制造台可能等齿轮。优先选分路供铁");
            if(s.Spray!=0&&!Single)Warn(0,"另接喷涂机和增产剂，否则产能低于规划");
            ConfigureStores(plan,s);
            if(Couriers>0)AddBill(Layouts.Bill,GameIds.LogisticsBot,Couriers);
            Missing=Layouts.Short=!s.InGame?0:Layouts.Bill.Sum(p=>Math.Max(0,p.Value-s.Bag(p.Key)));
        }
        void Warn(int k,string msg) {
            string str="第 "+(k+1)+" 张   "+msg;
            if(!Constraints.Contains(str))Constraints.Add(str);
        }
    }
}
