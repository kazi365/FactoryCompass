using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // A closed line that is too long for one block of rows. Its steps are cut
    // into a few sections in the order of the process, and every section is
    // laid out like a line of its own with ports for the raw goods it needs.
    // What passes from one section to another stays on a belt between them, so
    // no intermediate ever reaches a tower.
    public sealed partial class ChainSheets {
        // A line made of sections. It is drawn anew as a whole or not at all.
        internal bool InSections;
        const int MostSections=10;
        // Rows of machines and their belts per section that fold well.
        const double SectionCells=4500;
        // Consumers rounded up to whole machines take more than their share
        // while their stores fill. Shared goods are made to match, up to this
        // factor. With a tenth green matrix at 60/min fell to 45 for some
        // minutes, in the game (0.10.35) as well. The smaller one is for lines
        // that cannot be drawn with more machines.
        static readonly double[] SectionReserve={1.3,1.1};

        internal static ChainSheets Sectioned(AutoPlan model,Stock source,Func<bool> stop,Action<string> trace=null){
            Func<SupplyChain> chain=()=>LeanChain(model,source);
            var plan=chain();
            int steps=plan.Steps.Count();
            if(steps<4)return null;
            double cells=plan.Steps.Sum(n=>(double)Layout.StepCells(n));
            int middle=Math.Min(MostSections,Math.Max(2,(int)Math.Round(cells/SectionCells)));
            if(trace!=null)trace("SECTIONS cells "+cells+" from "+middle);
            foreach(double most in SectionReserve){
                ChainSheets best=null;
                var counts=new[]{middle,middle+1,middle-1,middle+2}.Where(n=>n>=2&&n<=MostSections&&n<=steps).ToArray();
                // Every try notes its own reuse of by-products on the chain.
                var plans=new SupplyChain[counts.Length];
                var reasons=new string[counts.Length];
                var picks=Workers.Map(counts.Length,i=>{
                    if(stop())throw new OperationCanceledException();
                    plans[i]=chain();
                    var q=JoinSections(plans[i],source,counts[i],plans[i].SizeStationModules(null,most),stop,out reasons[i]);
                    if(q!=null){
                        q.Trial=q.ForecastLine(plans[i],source,stop,false,true);
                        // A long chain may still be filling when it is measured.
                        if(!AutoPlan.Verified(q)&&q.Trial.SideBlocked==0)
                            q.Trial=q.ForecastLine(plans[i],source,stop,false,true,7200);
                        if(!AutoPlan.Verified(q))reasons[i]="makes "+q.Trial.Fulfilment.ToString("0.000")+" blocked "+q.Trial.SideBlocked+" stop "+q.Trial.HasFatalStop+" s "+q.Trial.Seconds;
                    }
                    return q;
                });
                for(int i=0;i<counts.Length;i++){
                    int count=counts[i];
                    var pick=picks[i];
                    string why=reasons[i];
                    if(trace!=null)trace("SECTIONS "+count+" reserve "+most+(pick==null?" none, ":" "+pick.Layouts.Pages[0].dragBoxSize_x+"x"+
                        pick.Layouts.Pages[0].dragBoxSize_y+" towers "+pick.Docks+" parts "+pick.Parts+" ")+why);
                    if(why!="")continue;
                    if(best==null||SectionCost(pick)<SectionCost(best)){best=pick;model.Chain=plans[i];}
                }
                if(best!=null)return best;
            }
            return null;
        }
        static SupplyChain LeanChain(AutoPlan model,Stock source){
            return new SupplyChain(model.Recipes,source,model.Family,new Dictionary<int,int>{{model.Product,1}},
                model.PerMinute,model.Outside,new PlantBalance(),false,false,new Dictionary<int,double>());
        }
        // What a process will ask for, before anything is drawn.
        internal static Objective LineSize(AutoPlan model,Dictionary<int,double> feeds){
            try{
                var plan=LeanChain(model,model.Stock);
                double cells=plan.Steps.Sum(n=>(double)Layout.StepCells(n));
                return new Objective(cells,cells,plan.Power,RawValuation.Total(model.Recipes,feeds));
            }catch(InvalidOperationException){return new Objective();}
        }
        // Ground that belts and machines close in counts twice, nobody can use it.
        static double SectionCost(ChainSheets q){
            return q.Area+.4*q.Parts+55*q.Docks+Layout.RingedYards(q.Layouts.Pages[0],Layout.WideYard)[1];
        }

        static ChainSheets JoinSections(SupplyChain plan,Stock source,int count,Dictionary<int,double> reserve,Func<bool> stop,out string why){
            why="";
            int rows=SheetRows(SheetZone(source),source);
            var made=new HashSet<int>(plan.Steps.Select(n=>n.Id));
            // What the sections nearer the product take, one entry for every
            // belt that asks for it.
            var wanted=new Dictionary<int,List<double>>();
            var sections=new List<List<ChainSheets>>();
            foreach(var group in CutSteps(plan,count)){
                if(stop())throw new OperationCanceledException();
                var local=SectionStock(plan,source,group,made,wanted,rows);
                var outside=new HashSet<int>(group.SelectMany(n=>n.Recipe.In).Where(id=>group.All(n=>n.Id!=id)));
                var sub=new SupplyChain(plan.Data,local,kind=>group.First(n=>n.Recipe.Type==kind).Kind,
                    local.Rates.Keys.ToDictionary(id=>id,id=>1),local.Rates.Values.First(),outside,new PlantBalance(),false,false,reserve);
                var shapes=SectionShapes(sub,local,stop,out why);
                if(shapes.Count==0){why="step "+group[0].Id+": "+why;return null;}
                foreach(var head in Heads(shapes[0].Layouts.Pages[0]).Where(b=>made.Contains(b.parameters[0]))){
                    List<double> lanes;
                    if(!wanted.TryGetValue(head.parameters[0],out lanes))wanted[head.parameters[0]]=lanes=new List<double>();
                    lanes.Add(Math.Max(1,(int)head.parameters[1]));
                }
                sections.Add(shapes);
            }
            why="";
            // Raw goods enter on the left, the product leaves on the right.
            sections.Reverse();
            // By-products are saved in the section that makes and uses them.
            foreach(var n in plan.Active.Where(n=>n.Recipe==null&&n.Reused>0))
                n.Reused=sections.Sum(x=>PlantBalance.At(x[0].Reuse,n.Id));
            var forms=sections.Select(x=>x.Select(q=>Layout.OutlineSection(q,plan,source,made)).ToList()).ToList();
            foreach(var site in Layout.SectionSites(source,forms,made,rows,stop,out why)){
                if(stop())throw new OperationCanceledException();
                try{
                    var set=new ChainSheets(source.Facilities){Joined=true,Variant=source.Variant,InSections=true,
                        TowerIn=sections.Any(x=>x[0].TowerIn),TowerOut=sections.Any(x=>x[0].TowerOut)};
                    set.Append(new Layout(source.Fresh()).MountSections(plan,set,site,made,rows),0);
                    set.Complete(plan,source);
                    why="";
                    return set;
                }catch(InvalidOperationException ex){why=ex.Message;}
                 catch(InvalidDataException ex){why=ex.Message;}
            }
            return null;
        }

        // One section as an order of its own: it makes what the rest of the
        // line takes from it and brings in everything that it does not make.
        static Stock SectionStock(SupplyChain plan,Stock source,Need[] group,HashSet<int> made,Dictionary<int,List<double>> wanted,int rows){
            var local=source.Fresh();
            local.Outlet=0;local.ShortDock=true;local.Feed=0;
            // White matrix hands its product out of the side of the lab. Rows can
            // only be packed when that is allowed, and otherwise every step stands
            // in a column of its own with bare ground beside the short ones.
            local.FoldPorts=true;
            local.SiteHeight=rows-2;local.SiteWidth=0;
            local.RecipeIds=group.ToDictionary(n=>n.Id,n=>n.Recipe.Id);
            var rates=group.ToDictionary(n=>n.Id,n=>n.Rate);
            foreach(var n in group){
                double cycles=n.Rate/(n.Gain*n.Recipe.Amount(n.Id));
                for(int j=0;j<n.Recipe.In.Length;j++)
                    if(rates.ContainsKey(n.Recipe.In[j]))rates[n.Recipe.In[j]]-=cycles*n.Recipe.Qty[j];
            }
            local.Rates=rates.Where(p=>p.Value>1e-7).ToDictionary(p=>p.Key,p=>p.Value);
            local.BeltGoods=new HashSet<int>(local.Rates.Keys.Where(id=>!plan.Nodes[id].IsFinal));
            // An exit for every belt that waits for the goods, so that no
            // splitter has to share them out.
            local.ExitLanes=local.BeltGoods.ToDictionary(id=>id,id=>{
                double scale=local.Rates[id]/wanted[id].Sum();
                return wanted[id].Select(rate=>rate*scale).ToArray();
            });
            var choices=source.Inlets==null?new Dictionary<int,int>():new Dictionary<int,int>(source.Inlets.Choices);
            foreach(int id in group.SelectMany(n=>n.Recipe.In).Where(made.Contains))choices[id]=(int)InletKind.Belt;
            local.Inlets=new InletPolicy(choices,source.Inlets==null?30:source.Inlets.Distance);
            return local;
        }

        // Belts that wait for goods from outside the page.
        internal static IEnumerable<BlueprintBuilding> Heads(BlueprintData page){
            var fed=new HashSet<BlueprintBuilding>(page.buildings.Where(b=>b.outputObj!=null&&!Stock.IsArm(b.itemId)).Select(b=>b.outputObj));
            return page.buildings.Where(b=>Stock.IsBelt(b.itemId)&&b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!fed.Contains(b));
        }

        // The ground a section may waste to fit better beside the others.
        const double ShapeSlack=1.25;
        const int MostShapes=5;
        // The smallest drawing of a section comes first, and then others that
        // are narrower or lower and trade the same goods on as many belts.
        static List<ChainSheets> SectionShapes(SupplyChain sub,Stock local,Func<bool> stop,out string why){
            ChainSheets close=null;why="";
            var good=new List<ChainSheets>();
            double near=0;
            foreach(bool tight in new[]{false,true})for(int mode=tight?1:0;mode<=8;mode++){
                if(stop())throw new OperationCanceledException();
                var s=local.Fresh();s.Shelves=mode;s.TightShelves=tight;
                try{
                    int least=good.Count==0?int.MaxValue:good.Min(x=>x.Area);
                    var pick=AssembleOne(sub,s,false,true,null,true,maxArea:least==int.MaxValue?least:(int)(least*ShapeSlack));
                    if(pick.TransportBound<.999999||pick.Layouts.Pages[0].dragBoxSize_y>s.SiteHeight)continue;
                    if(good.Any(x=>Covers(x,pick)))continue;
                    var flow=pick.ForecastLine(sub,s,stop,false,true);
                    if(!AutoPlan.Safe(flow)){
                        // Judge by what it makes once its belts are full.
                        flow=pick.Forecast(sub,s,stop,false,7200);
                        if(flow.SideBlocked>0)continue;
                        // Open exits take all they can get, unlike the next
                        // section. The trial of the whole line decides.
                        if(flow.Fulfilment<.97&&sub.Steps.Any(n=>PlantBalance.At(flow.Delivered,n.Id)<n.Rate*.995)){
                            if(flow.Fulfilment>near+.01){near=flow.Fulfilment;close=pick;}
                            continue;
                        }
                    }
                    good.RemoveAll(x=>Covers(pick,x));
                    good.Add(pick);
                }catch(InvalidOperationException ex){why=ex.Message;}
                 catch(InvalidDataException ex){why=ex.Message;}
            }
            if(good.Count==0){if(close!=null)good.Add(close);return good;}
            good=good.OrderBy(x=>x.Area).ToList();
            var first=good[0];
            string trade=Trade(first);
            return good.Where(x=>x==first||x.Area<=first.Area*ShapeSlack&&x.Docks<=first.Docks&&Trade(x)==trade).Take(MostShapes).ToList();
        }
        static bool Covers(ChainSheets a,ChainSheets b){
            var x=a.Layouts.Pages[0];var y=b.Layouts.Pages[0];
            return x.dragBoxSize_x<=y.dragBoxSize_x&&x.dragBoxSize_y<=y.dragBoxSize_y;
        }
        // The belts of a section that wait for goods. The sections that make
        // these goods were cut to their number and measure.
        static string Trade(ChainSheets x){
            return string.Join(" ",Heads(x.Layouts.Pages[0]).Select(b=>b.parameters[0]+":"+b.parameters[1]).OrderBy(k=>k,StringComparer.Ordinal).ToArray())+
                (x.TowerIn?" in":"")+(x.TowerOut?" out":"");
        }

        // Steps that use up a by-product and the ones that make it, with all
        // that lies between them. A line has a splitter that prefers the
        // by-product to what the towers bring. Cut apart, the by-product could
        // only go by way of the towers, where every factory may take it.
        const int Never=1<<20;
        static HashSet<Need> Loop(SupplyChain plan,Need[] steps){
            var loop=new HashSet<Need>();
            foreach(var good in plan.Active.Where(x=>x.Recipe==null)){
                var makers=steps.Where(x=>x.Recipe.Out.Contains(good.Id)).ToArray();
                if(makers.Length==0)continue;
                loop.UnionWith(makers);loop.UnionWith(steps.Where(x=>x.Recipe.In.Contains(good.Id)));
            }
            var above=Reach(steps,loop,true);above.IntersectWith(Reach(steps,loop,false));
            loop.UnionWith(above);
            return loop;
        }
        // Everything that takes from these steps, directly or not, or
        // everything they take from.
        static HashSet<Need> Reach(Need[] steps,HashSet<Need> from,bool takers){
            var found=new HashSet<Need>();
            foreach(var x in takers?steps.Reverse():steps)
                if(steps.Any(o=>(from.Contains(o)||found.Contains(o))&&(takers?x.Recipe.In.Contains(o.Id):o.Recipe.In.Contains(x.Id))))found.Add(x);
            return found;
        }

        // The steps run from the product to the ores. Cut them where few goods
        // cross, into parts of similar size.
        static List<Need[]> CutSteps(SupplyChain plan,int count){
            var steps=plan.Steps.ToArray();
            int n=steps.Length;
            var loop=Loop(plan,steps);
            int first=-1,last=-1;
            if(loop.Count>0){
                // Those that take from the loop come before it, those that
                // feed it after it, and the others stay where they are.
                var after=Reach(steps,loop,true);
                int lead=Array.FindIndex(steps,loop.Contains);
                steps=steps.Select((x,i)=>new{Step=x,At=loop.Contains(x)?1:after.Contains(x)||i<lead?0:2})
                    .OrderBy(x=>x.At).Select(x=>x.Step).ToArray();
                first=Array.FindIndex(steps,loop.Contains);last=first+loop.Count;
            }
            var size=steps.Select(x=>(double)Layout.StepCells(x)).ToArray();
            double share=size.Sum()/count;
            var crossing=new int[n+1];
            for(int cut=1;cut<n;cut++)crossing[cut]=cut>first&&cut<last?Never:Enumerable.Range(cut,n-cut).Count(i=>
                steps.Take(cut).Any(x=>x.Recipe.In.Contains(steps[i].Id)));
            var cost=new double[count+1,n+1];var from=new int[count+1,n+1];
            for(int k=0;k<=count;k++)for(int i=0;i<=n;i++)cost[k,i]=k==0&&i==0?0:double.PositiveInfinity;
            for(int k=1;k<=count;k++)for(int i=k;i<=n;i++){
                double sum=0;
                for(int j=i-1;j>=k-1;j--){
                    sum+=size[j];
                    double over=Math.Max(0,sum/share-1),c=cost[k-1,j]+crossing[j]+12*over*over*count;
                    if(c<cost[k,i]){cost[k,i]=c;from[k,i]=j;}
                }
            }
            var groups=new List<Need[]>();
            for(int k=count,i=n;k>0;k--){int j=from[k,i];groups.Insert(0,steps.Skip(j).Take(i-j).ToArray());i=j;}
            return groups;
        }
    }

    internal sealed partial class Layout {
        internal static int StepCells(Need n){
            int across=n.Kind==2?Math.Max(1,n.Machines.Count/8):n.Machines.Count;
            return (Pitches[n.Kind]*across+6)*(2*PadY(n.Kind)+n.Recipe.In.Length+2);
        }

        BlueprintBuilding[] Placed(ChainSheets x,int across,int y){
            var copy=BlueprintCopy.Of(x.Layouts.Pages[0]);
            if(copy==null)throw new InvalidDataException("分段读取失败");
            foreach(var b in copy.buildings){
                b.localOffset_x+=across;b.localOffset_x2+=across;b.localOffset_y+=y;b.localOffset_y2+=y;
                b.index=parts.Count;parts.Add(b);
            }
            one.Docks+=x.Docks;one.Coaters+=x.Coaters;one.Bottles+=x.Bottles;one.PlainBottles+=x.PlainBottles;one.Couriers+=x.Couriers;
            if(x.Drug>0)one.Drug=x.Drug;
            foreach(var p in x.Surplus)Plan.Add(one.Surplus,p.Key,p.Value);
            foreach(var p in x.Reuse)Plan.Add(one.Reuse,p.Key,p.Value);
            foreach(var p in x.BoxSupplies){
                BoxSupply prior;
                if(!one.BoxSupplies.TryGetValue(p.Key,out prior)||prior.Count<p.Value.Count)one.BoxSupplies[p.Key]=p.Value;
            }
            foreach(var p in x.Layouts.Bill){int n;s.Used.TryGetValue(p.Key,out n);s.Used[p.Key]=n+p.Value;}
            return copy.buildings;
        }

        IEnumerable<BlueprintBuilding> WaitingHeads(){
            var fed=new HashSet<BlueprintBuilding>(parts.Where(b=>b.outputObj!=null&&!Stock.IsArm(b.itemId)).Select(b=>b.outputObj));
            return parts.Where(b=>Stock.IsBelt(b.itemId)&&b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!fed.Contains(b)).ToList();
        }

        PatchBoard SectionBoard(int w,int h){
            var board=new PatchBoard(w,h,false);
            var taken=MarkParts(board,0,0,w-1,h-1);
            // A stretched belt also passes over cells that hold no part.
            foreach(var b in parts){
                var next=b.outputObj;
                if(!Stock.IsBelt(b.itemId)||next==null||!Stock.IsBelt(next.itemId))continue;
                float dx=next.localOffset_x-b.localOffset_x,dy=next.localOffset_y-b.localOffset_y;
                int steps=Math.Max(1,(int)Math.Ceiling(2*Math.Max(Math.Abs(dx),Math.Abs(dy))));
                for(int k=0;k<=steps;k++){
                    float x=b.localOffset_x+dx*k/steps,y=b.localOffset_y+dy*k/steps;
                    for(int i=(int)Math.Floor(x+.01);i<=(int)Math.Ceiling(x-.01);i++)
                    for(int j=(int)Math.Floor(y+.01);j<=(int)Math.Ceiling(y-.01);j++){
                        int at=board.At(i,j);
                        if(taken.Add(at))board.Reserve(at);
                        if(b.localOffset_z!=0||next.localOffset_z!=0)board.Roof(at);
                    }
                }
            }
            return board;
        }

        Draft FinishSections(SupplyChain plan,List<ChainSheets> sections,HashSet<int> made,
            Dictionary<BlueprintBuilding,int> exits,Dictionary<BlueprintBuilding,int> sides,int rows){
            var band=ChainSheets.SheetZone(s).Bands[0];
            int shift=StripShift(band,(int)Math.Ceiling(parts.Max(b=>b.localOffset_y))+1);
            SpacePoles(band,shift);
            foreach(var b in parts){
                if(b.inputObj!=null)b.tempInputObjIdx=b.inputObj.index;
                if(b.outputObj!=null)b.tempOutputObjIdx=b.outputObj.index;
            }
            if(JoinGrids(band.Low+shift,band.High+shift,rows)>1)throw new InvalidOperationException("分段之间的电网接不上");
            foreach(var p in exits)one.Discharge[p.Key.index]=p.Value;
            foreach(var p in sides)one.SideOutlets[p.Key.index]=p.Value;
            one.RawOutlets=one.Discharge.Count;
            one.HasMixedPorts=s.Inlets!=null;
            var final=plan.Steps.First(n=>n.IsFinal);
            var record=new StripInfo{Orders=final.Machines.ToList(),Form=7};
            foreach(var x in sections)foreach(var p in x.Layouts.Strips[0].InputRates)
                if(!made.Contains(p.Key))Plan.Add(record.InputRates,p.Key,p.Value);
            record.Feeds=record.InputRates.Keys.ToArray();
            var page=FinishIds(new[]{final.Id},false,final.Machines.Count);
            string problem=ChainSheets.SiteProblem(page,s);
            if(problem!=null)throw new SiteTooSmall(problem);
            TowerTrips.Fit(page.buildings,s.Facilities);
            DescribeLine(page,final,record.Feeds.Select(id=>new Circuit{Id=id}).ToList());
            var draft=new Draft{Bill=s.Used,Short=s.Miss};
            draft.Pages.Add(page);draft.Strips.Add(record);draft.Delivery.Add(false);
            return draft;
        }
    }
}
