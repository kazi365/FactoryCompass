using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        internal bool Modular {get{return Layouts.Strips.Count>1&&Layouts.Strips.All(row=>row.Form==7);}}
        internal int ModuleTrials,ModuleCandidates;
        internal int LargestPage {get{return Layouts.Pages.Max(bp=>bp.buildings.Length);}}
        internal readonly Dictionary<int,double> ExternalRates=new Dictionary<int,double>();
        internal Dictionary<int,double> NetInlets {get{return Modular?ExternalRates:Layouts.Strips.Single().InputRates;}}
        internal static bool MaySplit(Stock s){
            return s.Factory&&s.Single&&!s.IntegratedMall&&!s.Fractionate&&s.LoopRecipe==0&&
                (s.Dock!=2&&s.Unlocked(GameIds.PLS)||s.Dock!=1&&s.Unlocked(GameIds.ILS));
        }
        internal static bool FitsPage(BlueprintData bp,Stock s){
            return (s.Limit<=0||bp.buildings.Length<=s.Limit)&&bp.dragBoxSize_y<=156&&
                (s.SiteWidth<=0||bp.dragBoxSize_x<=s.SiteWidth)&&(s.SiteHeight<=0||bp.dragBoxSize_y<=s.SiteHeight);
        }
        // One item per stage. Each piece can be pasted, powered and tested
        // alone. A large stage can be split into parallel banks of machines.
        internal static ChainSheets Modules(SupplyChain plan,Stock original,Func<bool> stop,out Stock chosen){
            if(!MaySplit(original))throw new InvalidOperationException("拆页需要解锁物流塔");
            var s=original.Fresh();
            if(s.Dock==0)s.Dock=s.Unlocked(GameIds.PLS)?1:2;
            s.DockSide=0;
            // Network boundaries are local even on an ILS. Preserve the
            // requested trade direction for outside goods and final products.
            s.Trade=new Dictionary<int,int>(original.Trade);
            foreach(var n in plan.Steps.Where(n=>!n.IsFinal))s.Trade[n.Id]=1;
            foreach(var n in plan.Active.Where(n=>n.Reused>0))s.Trade[n.Id]=1;
            var set=new ChainSheets{TowerIn=true,TowerOut=true,Routing=s.Routing,Trial=new FlowResult{Seconds=0}};
            chosen=s;
            var final=plan.Steps.Single(n=>n.IsFinal);
            var totals=new Dictionary<int,double>();
            int pageLimit=s.Limit>0?Math.Min(s.Limit,12500):12500;
            s.Bag=id=>Math.Max(0,original.Bag(id)-set.BillCount(id));
            foreach(var n in plan.Steps.OrderByDescending(x=>x.Level).ThenBy(x=>x.Id)){
                int banks=Math.Max(1,(int)Math.Ceiling(n.Rate/10000));
                // Avoid trying an arbitrarily large number of banks. The
                // saved-series index can represent at most 400 pages.
                while(true){
                    if(stop())throw new OperationCanceledException();
                    if(set.Level.Count+banks>400)throw new InvalidOperationException("模块超过 400 张，请降低目标或外接中间品");
                    double goal=n.Rate/banks;
                    var local=s.Fresh();local.Feed=2;local.Limit=pageLimit;
                    local.Rates=new Dictionary<int,double>{{n.Id,goal}};
                    local.RecipeIds=new Dictionary<int,int>{{n.Id,n.Recipe.Id}};
                    local.MixedBelts=s.BeltTier==0;
                    if(local.BeltTier==0)local.BeltTier=Array.FindLastIndex(Stock.Belts,i=>s.Unlocked(i))+1;
                    if(local.ArmTier==0)local.ArmTier=Array.FindLastIndex(Stock.Arms,i=>s.Unlocked(i))+1;
                    string failure="";
                    ChainSheets best=null;int over=int.MaxValue;
                    var direct=new HashSet<int>(n.Recipe.In);
                    SupplyChain sub=null;
                    try {
                        sub=new SupplyChain(plan.Data,local,k=>n.Kind,new Dictionary<int,int>{{n.Id,1}},
                            goal,direct,new PlantBalance(),false);
                    }catch(InvalidOperationException ex){
                        if(!ex.Message.Contains("400 台"))throw;
                        failure=ex.Message;
                    }
                    if(sub!=null){
                        foreach(int v in new[]{0,2,3,1,4,5}){
                            if(stop())throw new OperationCanceledException();
                            var probe=local.Fresh();probe.Variant=v;
                            try{
                                var page=One(sub,probe);
                                set.ModuleCandidates++;
                                var bp=page.Layouts.Pages.Single();
                                if(!FitsPage(bp,probe)){
                                    over=Math.Min(over,page.Parts);failure="单张超出件数或场地限制";continue;
                                }
                                if(!page.TowerIn||!page.TowerOut||page.Docks<2)throw new InvalidDataException("模块缺少进出塔");
                                set.ModuleTrials++;
                                page.Trial=page.Forecast(sub,probe,stop);
                                if(best!=null&&page.Trial.Fulfilment<=best.Trial.Fulfilment+1e-7)continue;
                                ValidateModule(bp);
                                best=page;
                                if(page.Trial.Fulfilment>=.999999)break;
                            }catch(InvalidOperationException ex){failure=ex.Message;}
                             catch(InvalidDataException ex){failure=ex.Message;}
                        }
                    }
                    if(best==null){
                        if(sub!=null&&sub.Steps.Single().Machines.Count<=1)
                            throw new InvalidOperationException(s.Name(n.Id)+" 的最小塔模块仍无法放置。"+failure);
                        int next=over==int.MaxValue?banks*2:Math.Max(banks+1,(int)Math.Ceiling(banks*(double)over/pageLimit));
                        banks=next;
                        continue;
                    }
                    var paper=best.Layouts.Pages[0];
                    var record=best.Layouts.Strips[0];
                    // Keep a fast side branch from filling two full towers
                    // before another consumer of the same ingot gets its share.
                    // Never cap an outside input, final product or warper slot.
                    foreach(var t in paper.buildings.Where(b=>Layout.Tower(b.itemId))){
                        var a=t.parameters;
                        for(int slot=0;slot<(t.itemId==GameIds.PLS?4:5);slot++){
                            int id=a[slot*6];
                            Need internalStage;
                            if(!plan.Nodes.TryGetValue(id,out internalStage)||internalStage.IsFinal||internalStage.Recipe==null)continue;
                            double rate=id==n.Id?goal:PlantBalance.At(record.InputRates,id);
                            if(rate>0)a[slot*6+3]=Math.Min(a[slot*6+3],100*Math.Max(1,(int)Math.Ceiling(rate/300)));
                        }
                    }
                    string title=s.Name(n.Id)+"  "+goal.ToString("0.##")+" / 分";
                    for(int k=0;k<banks;k++){
                        if(stop())throw new OperationCanceledException();
                        var copy=RoundTripModule(paper);
                        copy.shortDesc="模块 "+(set.Level.Count+1).ToString("00")+" "+title+(banks>1?" "+(k+1)+"/"+banks:"");
                        copy.desc="需求塔接入 "+string.Join("、",record.Feeds.Select(s.Name).ToArray())+"。供应塔输出 "+title+
                            (best.Surplus.Count==0?"。":"，另有 "+string.Join("、",best.Surplus.Keys.Select(s.Name).ToArray())+"，需持续取走。")+
                            "同星接通电网，配置供需对端并补充运输机。";
                        if(copy.desc.Length>185)copy.desc=copy.desc.Substring(0,184)+"…";
                        set.Layouts.Pages.Add(copy);set.Level.Add(n.Level);
                        set.Layouts.Strips.Add(record);set.Layouts.Delivery.Add(false);set.Flights.Add("");
                        foreach(var b in copy.buildings)AddBill(set.Layouts.Bill,b.itemId,1);
                    }
                    set.Units[n.Id]=Enumerable.Range(0,banks).SelectMany(i=>best.Units[n.Id]).ToList();
                    set.Capacity[n.Id]=best.Capacity[n.Id]*banks;
                    set.Trial.Delivered[n.Id]=best.Trial.Rate[n.Id]*banks;
                    set.Trial.Nodes+=best.Trial.Nodes*banks;
                    set.Trial.Seconds=Math.Max(set.Trial.Seconds,best.Trial.Seconds);
                    set.Power+=best.Power*banks;set.Docks+=best.Docks*banks;
                    set.FeedSplitters+=best.FeedSplitters*banks;set.FeedPilers+=best.FeedPilers*banks;
                    set.Coaters+=best.Coaters*banks;
                    set.Bottles+=best.Bottles*banks;set.PlainBottles+=best.PlainBottles*banks;
                    if(best.Drug>0)set.Drug=best.Drug;
                    foreach(var p in record.InputRates)Plan.Add(totals,p.Key,p.Value*banks);
                    Plan.Add(totals,n.Id,-n.Rate);
                    foreach(var p in best.Surplus)Plan.Add(totals,p.Key,-p.Value*banks);
                    if(best.Trial.Fulfilment<.999999)set.Constraints.Add(s.Name(n.Id)+" 模块出货不足，请升级传送带或分拣器");
                    break;
                }
            }
            // Balance all station transfers exactly once. Operating all stages
            // at a common load is feasible under the ideal local-transfer
            // assumption. Never count a downstream tower as a free raw source.
            foreach(var p in totals){
                if(p.Value>1e-6)set.ExternalRates[p.Key]=p.Value;
                if(p.Value< -1e-6&&p.Key!=final.Id)set.Surplus[p.Key]=-p.Value;
            }
            foreach(var n in plan.Active){
                if(n.Reused>0)set.Reuse[n.Id]=n.Reused;
                double need=n.Import+(n.Id==set.Drug?set.Bottles:0);
                if(Math.Abs(need-PlantBalance.At(set.ExternalRates,n.Id))>1e-5)
                    throw new InvalidDataException("模块供需不平衡 "+s.Name(n.Id));
            }
            if(set.Surplus.Count!=0)set.Constraints.Add("请消耗净副产物 "+string.Join("、",set.Surplus.Keys.Select(s.Name).ToArray()));
            var bottleneck=plan.Steps.OrderBy(n=>set.Trial.Delivered[n.Id]/n.Rate).First();
            double fraction=set.Trial.Delivered[bottleneck.Id]/bottleneck.Rate;
            set.Trial.Fulfilment=Math.Min(1,fraction);
            set.Trial.Rate[final.Id]=final.Final*fraction;
            set.Trial.Upper[final.Id]=set.Capacity[final.Id];
            if(fraction<.999999)set.Trial.Worst=bottleneck.Id;
            set.Missing=set.Layouts.Short=original.InGame?set.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-original.Bag(p.Key))):0;
            s.Bag=original.Bag;
            set.EstimateSite(0,0);
            return set;
        }

        static BlueprintData RoundTripModule(BlueprintData bp){
            var copy=new BlueprintData();
            if(copy.FromBase64String(bp.ToBase64String())!=BlueprintDataIOError.OK||copy.buildings.Length!=bp.buildings.Length)
                throw new InvalidDataException("塔模块往返检查失败");
            Layout.Validate(copy);Layout.ValidatePowerClearance(copy);ValidateModule(copy);
            return copy;
        }

        // On a tower-only page every path must be rooted at a demand port
        // or an output sorter, and must end at a consumer or a supply port.
        internal static void ValidateModule(BlueprintData bp){
            var a=bp.buildings;
            var belts=a.Where(b=>Stock.Belts.Contains(b.itemId)||b.itemId==GameIds.Splitter||b.itemId==GameIds.Piler).ToList();
            var edges=belts.ToDictionary(b=>b,b=>new List<BlueprintBuilding>());
            var ins=belts.ToDictionary(b=>b,b=>0);
            var goods=belts.ToDictionary(b=>b,b=>new HashSet<int>());
            var uses=belts.ToDictionary(b=>b,b=>new HashSet<int>());
            foreach(var b in belts){
                if(b.outputObj!=null){
                    if(Layout.Tower(b.outputObj.itemId))uses[b].Add(b.parameters[0]);
                    else{edges[b].Add(b.outputObj);ins[b.outputObj]++;}
                }
                if(b.inputObj!=null){
                    if(Layout.Tower(b.inputObj.itemId))goods[b].Add(b.parameters[0]);
                    else{edges[b.inputObj].Add(b);ins[b]++;}
                }
            }
            foreach(var arm in a.Where(b=>Stock.Arms.Contains(b.itemId))){
                if(goods.ContainsKey(arm.outputObj))goods[arm.outputObj].Add(arm.filterId);
                if(uses.ContainsKey(arm.inputObj))uses[arm.inputObj].Add(arm.filterId);
            }
            var q=new Queue<BlueprintBuilding>(belts.Where(b=>ins[b]==0));
            int seen=0;
            while(q.Count>0){
                var b=q.Dequeue();seen++;
                if(goods[b].Count>1)throw new InvalidDataException("模块传送带混料");
                foreach(var next in edges[b]){
                    goods[next].UnionWith(goods[b]);uses[next].UnionWith(uses[b]);
                    if(--ins[next]==0)q.Enqueue(next);
                }
                if(edges[b].Count==0&&(goods[b].Count!=1||!goods[b].SetEquals(uses[b])&&
                    !(goods[b].Single()>=GameIds.ProliferatorI&&goods[b].Single()<=GameIds.ProliferatorIII&&uses[b].Count==0&&a.Any(x=>x.itemId==GameIds.SprayCoater))))
                    throw new InvalidDataException("模块缺少对应进出带");
            }
            if(seen!=belts.Count)throw new InvalidDataException("模块传送带意外闭环");
        }
    }
}
