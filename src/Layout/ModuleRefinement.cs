using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // These limits apply only to the optional pass on an already chosen
        // factory. The original construction search remains free to explore.
        static bool CheaperBank(ChainSheets next,ModulePage[] old){
            return next.Area<=old.Sum(p=>p.Pick.Area) && next.Parts<=old.Sum(p=>p.Pick.Parts) &&
                BeltPieces(next)<=old.Sum(p=>BeltPieces(p.Pick)) &&
                RaisedBelts(next)<=old.Sum(p=>RaisedBelts(p.Pick)) &&
                next.TotalMW<=old.Sum(p=>p.Pick.TotalMW)+1e-9;
        }

        sealed class LinkChoice {
            internal ModulePage Earlier,Later;
            internal double Transfer,Shared;
        }

        // Weight a cut by the part of a real export used across it. Two
        // otherwise independent branches can also share a demand slot.
        static double Overlap(Dictionary<int,double> source,Dictionary<int,double> demand){
            double sum=0;
            foreach(var p in source)sum+=Math.Min(p.Value,PlantBalance.At(demand,p.Key));
            return sum;
        }

        static IEnumerable<LinkChoice> Links(List<ModulePage> pages,Func<bool> stop){
            // Enumerate up to 4096 pairs. On exceptionally large graphs,
            // keep a local window at every position, not only at the head.
            const int pairLimit=4096;
            int window=pages.Count*(pages.Count-1)/2<=pairLimit ? pages.Count : Math.Min(24,pairLimit/pages.Count);
            for(int i=0;i<pages.Count;i++){
                if(stop())throw new OperationCanceledException();
                var a=pages[i];
                if(a.Copies!=1)continue;
                for(int j=i+1;j<pages.Count&&j<=i+window;j++){
                    var b=pages[j];
                    if(b.Copies!=1)continue;
                    double transfer=Overlap(a.Exports,b.Pick.NetInlets)+Overlap(a.Pick.Surplus,b.Pick.NetInlets);
                    double shared=Overlap(a.Pick.NetInlets,b.Pick.NetInlets);
                    if(transfer>0 || shared>0)
                        yield return new LinkChoice{Earlier=a,Later=b,Transfer=transfer,Shared=shared};
                }
            }
        }

        // Move the consumer towards its source only as far as its last
        // prerequisite. The source must remain before every other customer.
        // A path through a third page therefore vetoes contraction.
        static int JointIndex(List<ModulePage> pages,int i,int j){
            int first=i,last=j-1;
            for(int k=i+1;k<j;k++){
                if(Overlap(pages[k].Exports,pages[j].Pick.NetInlets)>0||
                    Overlap(pages[k].Pick.Surplus,pages[j].Pick.NetInlets)>0)first=k;
                if(Overlap(pages[i].Exports,pages[k].Pick.NetInlets)>0||
                    Overlap(pages[i].Pick.Surplus,pages[k].Pick.NetInlets)>0)last=Math.Min(last,k-1);
            }
            return first<=last ? first : -1;
        }

        // A recovered co-product can go back to an earlier page. Test both
        // directions for an indirect path: contracting its endpoints would
        // close a new cycle. A pre-existing loop elsewhere is independent.
        static bool Indirect(ModulePage start,ModulePage end,ILookup<int,ModulePage> users){
            var seen=new HashSet<ModulePage>{start};
            var open=new Stack<ModulePage>();
            open.Push(start);
            while(open.Count>0){
                var p=open.Pop();
                foreach(int item in p.Exports.Keys.Concat(p.Pick.Surplus.Keys))
                foreach(var next in users[item]){
                    if(next==end){
                        if(p!=start)return true;
                    }else if(seen.Add(next))open.Push(next);
                }
            }
            return false;
        }

        static bool SlotsFit(ModulePage a,ModulePage b,Need[] group,Stock setup){
            HashSet<int> external;
            var exports=ModuleRates(group,1,out external);
            if(exports.Count==0)return false;
            int lanes=setup.Dock==1 || setup.DockWarper?4:5;
            if(group.Any(n=>setup.Applies(n.Recipe)))external.Add(GameIds.Proliferator(setup.Grade));
            int towers=Math.Min(2,a.Pick.Docks+b.Pick.Docks);
            return external.Count+exports.Count<=lanes*towers;
        }

        // The initial transfer-ordered pass supplies the historical floor.
        // Repack the surviving small pages only after all process decisions.
        void JoinBanks(AutoPlan model,List<ModulePage> pages,Func<bool> stop,ref int forecasts,bool pack,ModuleSamples samples){
            if(pages.Count<3)return;
            var setup=ModuleStock(model.Chain,model.Stock,false);
            setup.Limit=LargestPage;
            var trials=new ChainSheets();
            int budget=pack?Math.Max(8,Layouts.Pages.Count):8;
            var tried=new HashSet<Tuple<ModulePage,ModulePage>>();
            bool repeat;
            do{
                repeat=false;
                var links=Links(pages,stop);
                var ordered=pack?links.OrderBy(e=>Math.Min(e.Earlier.Pick.Parts,e.Later.Pick.Parts))
                    .ThenByDescending(e=>e.Transfer>0).ThenByDescending(e=>e.Transfer+e.Shared)
                    .ThenBy(e=>e.Earlier.Pick.Parts+e.Later.Pick.Parts):
                    links.OrderByDescending(e=>e.Transfer).ThenByDescending(e=>e.Shared);
                var users=pages.SelectMany(p=>p.Pick.NetInlets.Keys,(p,id)=>new{id,p}).ToLookup(x=>x.id,x=>x.p);
                foreach(var link in ordered){
                    if(stop())throw new OperationCanceledException();
                    if(pages.Count<3||budget==0)break;
                    if(pack && tried.Contains(Tuple.Create(link.Earlier,link.Later)))continue;
                    int i=pages.IndexOf(link.Earlier),j=pages.IndexOf(link.Later);
                    if(i<0||j<0)continue;
                    if(pages[i].Pick.Parts+pages[j].Pick.Parts>(pack?1:1.5)*setup.Limit)continue;
                    int target=JointIndex(pages,i,j);
                    if(target<0)continue;
                    if(!pack)budget--;
                    var pair=new[]{pages[j],pages[i]};
                    var group=pair.SelectMany(p=>p.Group).ToArray();
                    if(pack && !SlotsFit(pages[i],pages[j],group,setup))continue;
                    if(Indirect(pages[i],pages[j],users)||Indirect(pages[j],pages[i],users))continue;
                    if(pack){
                        tried.Add(Tuple.Create(pages[i],pages[j]));
                        budget--;
                    }
                    int over=int.MaxValue,fewer;
                    string failure="";
                    ModulePage merged;
                    try{
                        merged=TryModule(model.Chain,setup,group,1,trials,stop,true,ref over,ref failure,
                            out fewer,pair,true,pack,samples);
                    }catch(InvalidOperationException){continue;}
                     catch(InvalidDataException){continue;}
                    if(merged==null)continue;
                    pages.RemoveAt(j);
                    pages.RemoveAt(i);
                    pages.Insert(target,merged);
                    if(pack){repeat=true;break;}
                    users=pages.SelectMany(p=>p.Pick.NetInlets.Keys,(p,id)=>new{id,p}).ToLookup(x=>x.id,x=>x.p);
                }
            }while(repeat && pages.Count>=3 && budget>0);
            forecasts+=trials.ModuleTrials;
        }

        // A module can have several exports and can itself be repeated.
        // Polish one template, then let the assembly pass recreate its copies.
        static void PolishBanks(List<ModulePage> pages,Func<bool> stop,ref int forecasts,bool shared,ModuleSamples samples){
            foreach(var p in pages.Where(p=>p.Pick.Parts<=2500 && (!shared || p.Pick.Coaters>0))
                .OrderByDescending(p=>BeltPieces(p.Pick)*p.Copies).Take(shared?pages.Count:5).ToArray()){
                if(stop())throw new OperationCanceledException();
                // Reuse only the frozen template with its own setup and
                // demand graph. Reassembly still validates actual transfers.
                var key=Tuple.Create(p,shared);
                ChainSheets q;
                if(samples==null || !samples.Polished.TryGetValue(key,out q)){
                    q=p.Pick.PolishPage(p.Sub,p.Setup,stop,true,ref forecasts,null,shared);
                    if(samples!=null && samples.Polished.Count<256)samples.Polished.Add(key,q);
                }
                if(q==p.Pick||!AutoPlan.Verified(q)||!q.TowerIn||!q.TowerOut||
                    !ModuleOutputs(q.Layouts.Pages.Single()).SetEquals(p.Exports.Keys.Concat(q.Surplus.Keys))||
                    p.Group.Any(n=>PlantBalance.At(q.Trial.Delivered,n.Id)*p.Copies<n.Rate*FlowResult.Target))continue;
                pages[pages.IndexOf(p)]=new ModulePage{Pick=q,Setup=p.Setup,Sub=p.Sub,Exports=p.Exports,
                    Copies=p.Copies,Group=p.Group,Missing=q.Missing};
            }
        }

        internal enum ModulePass { Initial, SharedCoating, SmallPages }
        internal ChainSheets RefineModules(AutoPlan model,Func<bool> stop,ref int forecasts,ModuleSamples samples=null,
            ModulePass pass=ModulePass.Initial){
            if(stop())throw new OperationCanceledException();
            var stock=model.Stock;
            if(!Modular||BeltCopies||moduleChecks.Count==0||model.Chain==null||
                stock.Feed!=0||stock.DockSide!=0||stock.Outlet!=0||stock.KeepOrder||stock.KeepLanes)return this;
            var pages=new List<ModulePage>(moduleChecks);
            try{
                if(pass!=ModulePass.SharedCoating)JoinBanks(model,pages,stop,ref forecasts,pass==ModulePass.SmallPages,samples);
                if(pass!=ModulePass.SmallPages)PolishBanks(pages,stop,ref forecasts,pass==ModulePass.SharedCoating,samples);
                if(pages.SequenceEqual(moduleChecks))return this;
                Stock chosen;
                var next=AssembleModules(model.Chain,stock,stop,out chosen,true,this,false,null,null,pages);
                if(!AutoPlan.Verified(next)||!DominantLayout(next)||
                    next.Layouts.Pages.Any(bp=>!FitsPage(bp,stock)))return this;
                next.Raw=RawValuation.Total(model.Recipes,next.NetInlets);
                if(next.Raw>Raw+1e-9)return this;
                var feed=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>1e-8)
                    .ToDictionary(n=>n.Id,n=>n.Import);
                forecasts++;
                var sample=next.ForecastModuleSupply(model.Chain,chosen,feed,stop,SupplyWindow,SupplyWindow/2,null,samples);
                if(!AutoPlan.Safe(sample)||PlantBalance.At(sample.Rate,model.Product)<model.PerMinute*FlowResult.Target)
                    return this;
                next.PackedSupply=true;
                return next;
            }catch(InvalidDataException){return this;}
             catch(InvalidOperationException){return this;}
        }

        internal sealed class ModulePort {
            internal int Page,Tower,Slot,Port,Item;
            internal bool Demand;
            internal double Rate;
            public override string ToString(){
                return Page+"页 "+Tower+"塔 "+Slot+"槽 "+Port+"口";
            }
        }

        internal sealed class ModuleWire {
            internal ModulePort From,To;
            internal int Item;
            internal double Rate;
        }

        // Inspect one serialized copy of each repeated group. Port labels
        // are rounded up, so use them only as relative shares of the exact
        // strip demand or net export, never as another source of material.
        static IEnumerable<ModulePort> ModulePorts(BlueprintData bp,ModulePage page,int first){
            var towers=bp.buildings.Where(b=>Layout.Tower(b.itemId)).ToList();
            var ports=new List<ModulePort>();
            foreach(var belt in bp.buildings){
                if(!Stock.Belts.Contains(belt.itemId))continue;
                bool demand=belt.inputObj!=null&&Layout.Tower(belt.inputObj.itemId);
                var t=demand?belt.inputObj:belt.outputObj;
                if(t==null||!Layout.Tower(t.itemId))continue;
                int port=demand?belt.inputFromSlot:belt.outputToSlot;
                int slot=t.parameters[193+4*port];
                ports.Add(new ModulePort{Tower=towers.IndexOf(t)+1,Slot=slot,Port=port+1,
                    Item=t.parameters[6*(slot-1)],Demand=demand,
                    Rate=belt.parameters.Length>1?Math.Max(1,belt.parameters[1]):1});
            }
            foreach(var group in ports.GroupBy(p=>new{p.Item,p.Demand})){
                int item=group.Key.Item;
                double rate=group.Key.Demand ? PlantBalance.At(page.Pick.NetInlets,item) :
                    PlantBalance.At(page.Exports,item)+PlantBalance.At(page.Pick.Surplus,item);
                double weight=group.Sum(p=>p.Rate);
                for(int i=0;i<page.Copies;i++)
                foreach(var p in group)
                    yield return new ModulePort{Page=first+i,Tower=p.Tower,Slot=p.Slot,Port=p.Port,
                        Item=item,Demand=p.Demand,Rate=rate*p.Rate/weight};
            }
        }

        // A sparse allocation in construction order, not a promise about
        // which drone will dispatch. Match internal supplies first, leaving
        // only the true external balance and surplus at the open ends.
        internal List<ModuleWire> ModuleWires(int pageNumber){
            // Saved index v4 records imports but not the unrounded exports.
            if(!Modular||BeltCopies||moduleChecks.Sum(p=>p.Copies)!=Layouts.Pages.Count)return null;
            var ports=new List<ModulePort>();
            int first=1;
            foreach(var p in moduleChecks){
                ports.AddRange(ModulePorts(Layouts.Pages[first-1],p,first));
                first+=p.Copies;
            }
            var result=new List<ModuleWire>();
            foreach(var item in ports.GroupBy(p=>p.Item)){
                var sources=new Queue<ModulePort>(item.Where(p=>!p.Demand));
                var sinks=new Queue<ModulePort>(item.Where(p=>p.Demand));
                while(sources.Count>0||sinks.Count>0){
                    var a=sources.Count>0?sources.Peek():null;
                    var b=sinks.Count>0?sinks.Peek():null;
                    double rate=a==null?b.Rate:b==null?a.Rate:Math.Min(a.Rate,b.Rate);
                    if(!(rate>=0)||double.IsInfinity(rate))return null;
                    if(rate>1e-8&&(a!=null&&a.Page==pageNumber||b!=null&&b.Page==pageNumber))
                        result.Add(new ModuleWire{Item=item.Key,From=a,To=b,Rate=rate});
                    if(a!=null&&(a.Rate-=rate)<=1e-8)sources.Dequeue();
                    if(b!=null&&(b.Rate-=rate)<=1e-8)sinks.Dequeue();
                }
            }
            return result;
        }
    }
}
