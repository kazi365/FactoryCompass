using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Low bits preserve face orientation and tie order from MatrixPack.
        internal const int FlowFold=22,FlowOuter=23,FlowRecycle=24,FlowFanout=27;
        internal Draft MatrixLine(SupplyChain plan,ChainSheets set,int width,int variant,HashSet<string> shapes){
            one=set;
            s.WestBank=false;s.Shelves=1;
            if(s.Dock>0 && s.Outlet==3)s.Outlet=0;
            matrixRows=new List<MatrixRow>();
            matrixNet=new Dictionary<Route,Circuit>();
            ribbons=new List<Ribbon>();
            lateralExits=new List<Route>();
            matrixRail=new Dictionary<Route,Ribbon>();
            matrixTracks=new List<BusTrack>();
            circuits=new List<RibbonPath>();
            MatrixDemand(plan,width,variant);
            MatrixPack(width,variant);
            if(shapes!=null && !shapes.Add(MatrixShape(variant)))return null;
            if(variant>=FlowFold && (variant&2)!=0)ContourOrder(variant);
            else if(variant>=12 && variant<20)CoverFaces();else if(variant>=3)BalanceCuts();
            MatrixChannels(variant);
            MatrixBus(variant);
            MatrixMachines();
            MatrixTaps(variant);
            MatrixBelts(variant);
            one.Routing=s.Routing;
            Outlets();
            MatrixPorts(doseCount);
            StretchLines();
            if(parts.Count>LayoutLimits.PageParts)throw new InvalidOperationException("矩阵超过蓝图件数限制");
            if(variant>=10 && s.Grid==0 && s.Unlocked(GameIds.SatelliteSubstation) && s.Left(GameIds.TeslaTower)<=0)
                s.Grid=2;
            GridPower(compactEnds:true);
            var final=plan.Steps.First(t=>t.IsFinal);
            var jobs=rows.Where(t=>t.N.IsFinal).SelectMany(t=>t.Jobs).ToList();
            if(variant>=FlowFold && matrixRows.Count>0 && matrixRows.Last().Bands[0].Y>44)s.Narrow=true;
            var page=FinishLine(jobs,final,paths.Where(c=>c.External).ToList());
            page.Pages[0].shortDesc="紧凑矩阵 "+page.Pages[0].shortDesc;
            return page;
        }

    }
    public sealed partial class ChainSheets {
        public bool IsMatrix {get;private set;}
        internal static ChainSheets MatrixBuild(SupplyChain chain,Stock setup,int width,int variant,HashSet<string> shapes=null){
            var stock=setup.Fresh();
            var q=new ChainSheets(stock.Facilities){IsMatrix=true,Joined=true,Planar=true};
            var line=new Layout(stock);
            var draft=line.MatrixLine(chain,q,width,variant,shapes);
            if(draft==null)return null;
            var page=draft.Pages.Single();
            if(variant>=12 && page.buildings.Any(t=>t.itemId==GameIds.Refinery && Math.Abs(2*t.localOffset_y-page.dragBoxSize_y+1)>56))
                throw new InvalidOperationException("紧排精炼厂超出赤道带");
            Layout.ValidatePowerClearance(page);
            if(!FitsPage(page,stock) || !Layout.PasteClearance(page) || !Layout.AccessibleEnds(page))
                throw new InvalidOperationException("矩阵端口或粘贴净空不足");
            q.Append(draft,0);q.ReadUnits(chain);q.Flights.Add("");
            q.Missing=q.Layouts.Short=stock.Miss;
            q.Audit(chain,stock);q.Estimate(chain);
            if(stock.Inlets!=null)q.CheckInlets(stock);
            if(q.TransportBound<.999999 || chain.Steps.Any(n=>PlantBalance.At(q.Capacity,n.Id)+1e-6<n.Rate))
                throw new InvalidOperationException(q.TransferProblem??"矩阵工序产能不足");
            return q;
        }
        sealed class MatrixCost {
            internal readonly ChainSheets Candidate;
            internal readonly int Belts,Raised,Bends,Ramps,Area,Remote;
            internal readonly double Void,Fill;
            internal readonly double Score;
            internal MatrixCost(ChainSheets q){
                Candidate=q;Area=q.Area;
                var bp=q.Layouts.Pages[0];
                Void=Layout.EmptyYard(bp)/(double)Area;
                Fill=1-Layout.MatrixOpen(bp,0)/(double)Area;
                Remote=Layout.MatrixOpen(bp,3);
                foreach(var b in bp.buildings){
                    if(!Stock.IsBelt(b.itemId))continue;
                    Belts++;
                    if(b.localOffset_z>0)Raised++;
                    var next=b.outputObj;
                    if(next==null || !Stock.IsBelt(next.itemId))continue;
                    if(next.localOffset_z!=b.localOffset_z)Ramps++;
                    var end=next.outputObj;
                    if(end!=null && Stock.IsBelt(end.itemId) &&
                        (next.localOffset_x-b.localOffset_x)*(end.localOffset_y-next.localOffset_y)!=
                        (next.localOffset_y-b.localOffset_y)*(end.localOffset_x-next.localOffset_x))Bends++;
                }
                Score=Area*(1+3*Void-.25*Fill)+Remote*1.25+Belts+q.Parts*.4+Raised+Ramps+3*Bends+
                    Math.Max(0,bp.dragBoxSize_y-44)*2+Math.Max(0,bp.dragBoxSize_y-76)*20;
            }
            internal bool MoreCompact(MatrixCost old){
                return Area<old.Area && Belts<old.Belts && Candidate.Parts<=old.Candidate.Parts &&
                    Raised<=old.Raised && Ramps<=old.Ramps && Bends<=old.Bends &&
                    Void<=old.Void+1e-9 && Remote<=old.Remote && Fill+1e-9>=old.Fill && Score<old.Score;
            }
            internal bool Beats(MatrixCost old){
                var q=Candidate;var prior=old.Candidate;
                return q.Linked>=prior.Linked && MoreCompact(old) && q.Missing<=prior.Missing && q.Docks<=prior.Docks && q.Coaters<=prior.Coaters &&
                    q.Power<=prior.Power+1e-7 && q.TotalMW<=prior.TotalMW+1e-7 &&
                    q.Couriers<=prior.Couriers && q.Constraints.Count<=prior.Constraints.Count &&
                    q.Drug==prior.Drug && q.Bottles<=prior.Bottles+1e-7 &&
                    q.NetInlets.Count==prior.NetInlets.Count && q.NetInlets.All(p=>prior.NetInlets.ContainsKey(p.Key) &&
                        Math.Abs(p.Value-prior.NetInlets[p.Key])<1e-7);
            }
        }

        // The legacy simulator reports half supply against the *full*
        // order. A main buffer waiting for a missing ingredient is therefore
        // tested against the attainable rate. Side stops are always fatal.
        bool MatrixTrial(AutoPlan model,Stock stock,ChainSheets previous,int grace,Func<bool> stop,ref int trials,
            FlowResult[] baseline){
            var plan=model.Chain;int id=model.Product;
            var bp=RoundTripModule(Layouts.Pages[0],true);
            Layouts.Pages[0]=bp;
            if(!Layout.AccessibleEnds(bp) || !Layout.PasteClearance(bp))return false;
            if(stock.Inlets!=null)CheckInlets(stock);
            Trial=ForecastLine(plan,stock,stop,false,true);trials++;
            if(!AutoPlan.Verified(this) || !Trial.First.ContainsKey(id) ||
                PlantBalance.At(Trial.Rate,id)+1e-6<model.PerMinute ||
                previous!=null && (PlantBalance.At(Trial.Rate,id)+1e-6<PlantBalance.At(previous.Trial.Rate,id) ||
                   previous.Trial.First.ContainsKey(id) && Trial.First[id]>previous.Trial.First[id]+grace))return false;
            var imports=plan.Active.Where(n=>n.Recipe==null && n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            if(imports.Count==0)return false;
            int main=imports.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key).First().Key;
            for(int i=0;i<4;i++){
                if(stop())throw new OperationCanceledException();
                var feed=i==3?new Dictionary<int,double>():imports.ToDictionary(p=>p.Key,p=>p.Value*(i==2 || i==1 && p.Key==main?.5:1));
                var sample=SimulateFlow(plan,stock,stop,true,SupplyWindow,false,feed,false,SupplyWindow/2,omitLoads:true);
                trials++;
                double rate=PlantBalance.At(sample.Rate,id);
                bool limited=i==1 || i==2;
                if(sample.Seconds!=SupplyWindow || sample.SideBlocked!=0 || !sample.First.ContainsKey(id) || !limited && !AutoPlan.Safe(sample) ||
                    rate+1e-6<model.PerMinute*(limited?.5:1))return false;
                if(previous==null)continue;
                if(baseline[i]==null){
                    baseline[i]=previous.SimulateFlow(plan,stock,stop,true,SupplyWindow,false,feed,false,SupplyWindow/2,omitLoads:true);
                    trials++;
                }
                var before=baseline[i];
                if(rate+1e-6<PlantBalance.At(before.Rate,id) || sample.FatalBlocked>before.FatalBlocked ||
                    sample.Backpressure>before.Backpressure ||
                    before.First.ContainsKey(id) && sample.First[id]>before.First[id]+grace)return false;
            }
            PackedSupply=true;
            return true;
        }
        internal ChainSheets MatrixBid(AutoPlan m,Stock stock,Func<bool> stop,ref int forecasts,bool requested=false){
            bool forced=requested || m.Stock.RowPolicy==5;
            if(!Single || Layouts.Pages.Count!=1 || Modular || SpecialLine || IntegratedMall || m.Chain==null || !AutoPlan.Verified(this) ||
                !forced && (m.Stock.RowPolicy!=0 || m.Stock.RowSpan!=0 || m.Stock.PreferHistory ||
                m.Stock.KeepLanes || m.Stock.KeepOrder || m.Stock.Routing!=0 || Parts>4000) ||
                stock.Dock!=0 && (stock.Outlet==1 || stock.Outlet==2) || stock.AirBridge && Couriers>0)return this;
            var old=new MatrixCost(this);var pool=new List<MatrixCost>();
            var seen=new HashSet<string>();
            var baseline=new FlowResult[4];
            var widths=Layout.MatrixWidths(m.Chain,stock).ToArray();
            var shapes=new HashSet<string>();
            var fast=stock.Fresh();
            if(forced){
                if(m.Stock.BeltTier==0)fast.BeltTier=Array.FindLastIndex(Stock.Belts,t=>stock.Unlocked(t))+1;
                if(m.Stock.ArmTier==0)fast.ArmTier=Array.FindLastIndex(Stock.Arms,t=>stock.Unlocked(t))+1;
            }
            // Six basic face orders. Additional interval colorings are useful
            // on branched graphs. Wide stacks can also expose the longest
            // bands to the perimeter for satellite and pole coverage.
            var variants=new List<int>{0,1,2,3,4,5};
            if(forced)variants.AddRange(new[]{6,7,10,11});
            if(forced || m.Chain.Stages>=3)variants.AddRange(new[]{8,9});
            if(widths.Max()>14 && m.Chain.Stages>1){
                variants.AddRange(new[]{12,13,16,19,20});
                if(forced)variants.AddRange(new[]{14,15,17,18,21});
            }
            bool sparse=m.Chain.Stages>=5 && old.Remote*3>old.Area &&
                Math.Max(Layouts.Pages[0].dragBoxSize_x,Layouts.Pages[0].dragBoxSize_y)>44;
            int[] folds=null;
            if(sparse){
                folds=Layout.FoldWidths(m.Chain,widths);
                variants.AddRange(new[]{Layout.FlowFold,Layout.FlowOuter,Layout.FlowRecycle,Layout.FlowFanout});
            }
            foreach(int variant in variants){
                bool folded=variant>=Layout.FlowFold;
                foreach(var width in folded?folds:widths){
                    if(variant>=12 && !folded && width<14)continue;
                    if(stop())throw new OperationCanceledException();
                    try{
                        var q=MatrixBuild(m.Chain,forced && !folded && variant>=4?fast:stock,width,variant,shapes);
                        if(q==null)continue;
                        q.Raw=Raw;
                        var cost=new MatrixCost(q);
                        if(forced && (!cost.MoreCompact(old) || q.Coaters>Coaters || q.Docks>Docks || q.Missing>Missing))continue;
                        if(!forced && (!cost.Beats(old) || UpgradesTransport(this,q,Stock.Arms) || UpgradesTransport(this,q,Stock.Belts)))continue;
                        if(!seen.Add(q.Area+"/"+q.Parts+"/"+cost.Bends+"/"+cost.Raised+"/"+variant))continue;
                        pool.Add(cost);
                    }catch(InvalidOperationException ex){if(m.Trace!=null)m.Trace("Matrix "+ex.Message);}
                     catch(InvalidDataException ex){if(m.Trace!=null)m.Trace("Matrix "+ex.Message);}
                }
            }
            foreach(var cost in pool.OrderBy(p=>p.Score).Take(forced?10:3)){
                int grace=cost.Area*100L<=old.Area*85L && cost.Belts*10L<=old.Belts*9L?10:0;
                try{
                    if(cost.Candidate.MatrixTrial(m,stock,this,grace,stop,ref forecasts,baseline))
                        return cost.Candidate;
                }catch(InvalidOperationException ex){if(m.Trace!=null)m.Trace("Matrix trial "+ex.Message);}
                 catch(InvalidDataException ex){if(m.Trace!=null)m.Trace("Matrix trial "+ex.Message);}
            }
            return SeamBid(m,stock,stop,ref forecasts);
        }
    }
    internal sealed partial class RecipeSearch {
        internal sealed partial class Front {
            readonly Dictionary<ChainSheets,ChainSheets> matrices=new Dictionary<ChainSheets,ChainSheets>();
            void PrepareMatrices(Stock stock,bool cached,Func<bool> stop,ref int forecasts){
                if(stock.RowPolicy!=0 && stock.RowPolicy!=5)return;
                var seen=new HashSet<ChainSheets>();
                foreach(var weights in new[]{stock.Weights}.Concat(cached?OptimizeWeights.Presets:Enumerable.Empty<OptimizeWeights>())){
                    AutoPlan m=null;AutoPlan.Result r=null;
                    if(!Select(Preview(stock,weights),0,0,(a,b)=>{m=a;r=b;}) || stock.RowPolicy!=5 && r.AlternativePages!=null ||
                        !r.Pick.Single || r.Pick.IsMatrix || r.Pick.IsSeam || !seen.Add(r.Pick) || !plain.Add(r.Pick))continue;
                    var page=r.Pick.MatrixBid(m,r.Equipment,stop,ref forecasts,stock.RowPolicy==5);
                    if(page==r.Pick)continue;
                    matrices.Add(r.Pick,page);
                    costs[page]=new ConstructionCost(page,m.Product,r.Current==null?-1:r.Current.Preset,stop);
                }
            }
            void ApplyMatrix(AutoPlan.Result r){
                ChainSheets page;
                if(!matrices.TryGetValue(r.Pick,out page))return;
                var old=r.Current;
                r.Pick=page;r.Current=costs[page];
                if(r.Alternatives!=null && old!=null)
                    r.Alternatives=r.Alternatives.Select(a=>a==old?r.Current:a).ToList().AsReadOnly();
            }
        }
    }
}
