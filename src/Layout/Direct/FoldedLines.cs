using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        static bool UpgradesTransport(ChainSheets before,ChainSheets after,int[] tiers){
            int original=0,candidate=0;
            for(int i=tiers.Length-1;i>=0;i--){
                original+=before.BillCount(tiers[i]);
                candidate+=after.BillCount(tiers[i]);
                if(candidate>original)return true;
            }
            return false;
        }

        // Compare a finished, measured page only with new candidates built
        // from the very same graph. Never feed their scores back into recipe,
        // station or page selection.
        internal ChainSheets FoldLongLine(AutoPlan model,Stock stock,Func<bool> stop,ref int trials){
            if(!Single || Modular || SpecialLine || IntegratedMall || model.Chain==null ||
                stock.PreferHistory || stock.RowPolicy!=0 || stock.KeepOrder || stock.KeepLanes ||
                stock.Outlet!=0 || stock.Feed!=0 || stock.Inlets==null && (Docks!=0 || stock.Dock!=0 || stock.AirBridge) ||
                stock.Routing>1 || model.Stock.RowSpan!=0)return this;
            var first=Layouts.Pages[0];
            int w=first.dragBoxSize_x,h=first.dragBoxSize_y;
            int longest=Math.Max(w,h),shortest=Math.Min(w,h);
            int units=Units.Sum(x=>x.Value.Count);
            if(units<3 || shortest<1 || units>180 || Parts>3600)return this;
            if(longest*5<shortest*9 || longest<38)return this;
            foreach(var batch in Layout.FoldChoices(model.Chain,stock,w,h,first,BeltPieces(this),Coaters>0,stop)){
                var accepted=VerifyFolds(batch,model,stock,h,longest,shortest,stop,ref trials);
                if(accepted!=this)return accepted;
            }
            return this;
        }

        ChainSheets VerifyFolds(List<Layout.FoldSketch> batch,AutoPlan model,Stock stock,int h,
            int longest,int shortest,Func<bool> stop,ref int trials){
            var picks=new List<ChainSheets>();
            foreach(var input in batch){
                if(stop())throw new OperationCanceledException();
                var s=stock.Fresh();
                input.Configure(s);
                try{
                    var next=AssembleOne(model.Chain,s,false,true,null,true,null,input.Pass,Area,Parts,RowFit.Slide,input.Joint,input);
                    var bp=next.Layouts.Pages.Single();
                    int a=bp.dragBoxSize_x,b=bp.dragBoxSize_y;
                    if(b>h || Math.Max(a,b)>=longest || Math.Max(a,b)*shortest>=longest*Math.Min(a,b) ||
                        next.Area>Area || !DominantLayout(next) || !FitsPage(bp,s) ||
                        next.Units.Count!=Units.Count || next.Units.Any(x=>!Units.ContainsKey(x.Key)||x.Value.Count!=Units[x.Key].Count) ||
                        UpgradesTransport(this,next,Stock.Belts) || UpgradesTransport(this,next,Stock.Arms) ||
                        next.Couriers>Couriers || next.Drug!=Drug || Math.Abs(next.Bottles-Bottles)>1e-7 ||
                        !Layout.AccessibleEnds(bp) || !Layout.PasteClearance(bp) || !Layout.NoLargeYard(bp))continue;
                    next.Raw=Raw;
                    picks.Add(next);
                }catch(InvalidOperationException){}catch(InvalidDataException){}
            }
            if(picks.Count==0)return this;
            var feed=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>0).ToDictionary(n=>n.Id,n=>n.Import);
            if(feed.Count==0)return this;
            int key=feed.OrderByDescending(p=>p.Value).First().Key;
            var tests=new[]{0,1,2}.Select(test=>feed.ToDictionary(x=>x.Key,
                x=>x.Value*(test==2||test==1&&x.Key==key?.5:1))).ToArray();
            var reference=new FlowResult[tests.Length];
            // Compare measured, routed pages. Penalize long elevated detours
            // as well as area so a small envelope cannot win by padding the bill.
            var order=picks.OrderBy(x=>(double)x.Area/Area+(double)x.Parts/Parts+
                (double)RaisedBelts(x)/Math.Max(1,BeltPieces(this))).ThenBy(x=>x.Area).ThenBy(x=>x.Parts);
            foreach(var q in order){
                // Only a material improvement can spend up to ten seconds
                // on startup. Steady production and all feed gates still apply.
                int grace=q.Area*100L<=Area*85L && BeltPieces(q)*10L<=BeltPieces(this)*9L ? 10 : 0;
                if(stop())throw new OperationCanceledException();
                try{
                    // Cheap startup screen before the six-hour audit. Recheck
                    // the round-tripped page below even if this forecast passed.
                    if(Trial.First.ContainsKey(model.Product)){
                        var quick=q.ForecastLine(model.Chain,stock,stop,false,true);
                        trials++;
                        if(!quick.First.ContainsKey(model.Product) || quick.First[model.Product]>Trial.First[model.Product]+grace)continue;
                    }
                    if(!q.VerifyProcess(model,stock,stop,ref trials,this) || q.Trial.SideBlocked>0 ||
                       q.Trial.SteadyWaiting>Trial.SteadyWaiting ||
                        PlantBalance.At(q.Trial.Rate,model.Product)+1e-6<PlantBalance.At(Trial.Rate,model.Product))continue;
                    if(q.Trial.SteadySideBlocked>Trial.SteadySideBlocked ||
                       Trial.First.ContainsKey(model.Product) && (!q.Trial.First.ContainsKey(model.Product) ||
                       q.Trial.First[model.Product]>Trial.First[model.Product]+grace))continue;
                    bool safe=true;
                    for(int test=0;test<tests.Length;test++){
                        if(reference[test]==null){
                            reference[test]=ForecastSupply(model.Chain,stock,tests[test],stop,SupplyWindow,false,SupplyWindow/2);
                            trials++;
                        }
                        var before=reference[test];
                        var after=q.ForecastSupply(model.Chain,stock,tests[test],stop,SupplyWindow,false,SupplyWindow/2);
                        trials++;
                        // A shorter belt has less initial inventory. Compare
                        // sustained backpressure at the same *net* supply,
                        // not how long a surplus can fill an empty belt.
                        if(after.SideBlocked>before.SideBlocked || after.HasFatalStop && !before.HasFatalStop ||
                            after.Backpressure>before.Backpressure ||
                            test==0 && (!AutoPlan.Safe(after) || !after.First.ContainsKey(model.Product) || before.First.ContainsKey(model.Product)&&after.First[model.Product]>before.First[model.Product]+grace) ||
                            PlantBalance.At(after.Rate,model.Product)+1e-6<PlantBalance.At(before.Rate,model.Product)){safe=false;break;}
                    }
                    if(safe)return q;
                }catch(InvalidOperationException){}catch(InvalidDataException){}
            }
            return this;
        }
    }

    internal sealed partial class RecipeSearch {
        internal sealed partial class Front {
            readonly Dictionary<ChainSheets,ChainSheets> folds=new Dictionary<ChainSheets,ChainSheets>();
            void PrepareFolds(Stock stock,bool cached,Func<bool> stop,ref int trials){
                var seen=new HashSet<ChainSheets>();
                foreach(var w in new[]{stock.Weights}.Concat(cached?OptimizeWeights.Presets:Enumerable.Empty<OptimizeWeights>())){
                    AutoPlan m=null; AutoPlan.Result r=null;
                    if(!Select(Preview(stock,w),0,0,(a,b)=>{m=a;r=b;}) || r.AlternativePages!=null || r.Pick.IsMatrix ||
                        !seen.Add(r.Pick) || folds.ContainsValue(r.Pick) || !unfolded.Add(r.Pick))continue;
                    var q=r.Pick.FoldLongLine(m,r.Equipment,stop,ref trials);
                    if(q==r.Pick)continue;
                    folds.Add(r.Pick,q);
                    costs[q]=new ConstructionCost(q,m.Product,r.Current==null?-1:r.Current.Preset,stop);
                }
            }
            void ApplyFold(AutoPlan.Result r){
                ChainSheets page;
                if(!folds.TryGetValue(r.Pick,out page))return;
                var from=r.Current;
                r.Pick=page;r.Current=costs[page];
                if(r.Alternatives!=null && from!=null)
                    r.Alternatives=r.Alternatives.Select(a=>a==from?r.Current:a).ToList().AsReadOnly();
            }
        }
    }
}
