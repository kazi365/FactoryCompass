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
                var drawn=counts.Select(n=>new Dictionary<string,Rows>()).ToArray();
                Func<int,double[],ChainSheets> draw=(i,spans)=>{
                    if(stop())throw new OperationCanceledException();
                    plans[i]=chain();
                    var q=JoinSections(plans[i],source,counts[i],plans[i].SizeStationModules(null,most),spans,drawn[i],stop,out reasons[i]);
                    if(q!=null){
                        q.Trial=q.ForecastLine(plans[i],source,stop,false,true);
                        // A long chain may still be filling when it is measured.
                        if(!AutoPlan.Verified(q)&&q.Trial.SideBlocked==0)
                            q.Trial=q.ForecastLine(plans[i],source,stop,false,true,7200);
                        if(!AutoPlan.Verified(q))reasons[i]="makes "+q.Trial.Fulfilment.ToString("0.000")+" blocked "+q.Trial.SideBlocked+" stop "+q.Trial.HasFatalStop+" s "+q.Trial.Seconds;
                    }
                    return q;
                };
                int found=-1;
                Action<int,ChainSheets> judge=(i,pick)=>{
                    int count=counts[i];
                    string why=reasons[i];
                    if(trace!=null)trace("SECTIONS "+count+" reserve "+most+(pick==null?" none, ":" "+pick.Layouts.Pages[0].dragBoxSize_x+"x"+
                        pick.Layouts.Pages[0].dragBoxSize_y+" towers "+pick.Docks+" parts "+pick.Parts+" ")+why);
                    if(why!=""||best!=null&&SectionCost(pick)>=SectionCost(best))return;
                    best=pick;model.Chain=plans[i];found=i;
                };
                bool big=cells>BigLine;
                var picks=Workers.Map(counts.Length,i=>draw(i,big?FewSpans:RowSpans));
                for(int i=0;i<counts.Length;i++)judge(i,picks[i]);
                // Look closer at the number of sections that did best.
                if(found>=0&&!big){int i=found;judge(i,draw(i,FineSpans));}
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
            var page=q.Layouts.Pages[0];
            return q.Area*Layout.StripFactor(page.dragBoxSize_x,page.dragBoxSize_y)+.4*q.Parts+55*q.Docks+Layout.RingedYards(page,Layout.WideYard)[1];
        }

        static ChainSheets JoinSections(SupplyChain plan,Stock source,int count,Dictionary<int,double> reserve,double[] spans,Dictionary<string,Rows> drawn,Func<bool> stop,out string why,
                List<ChainSheets> shelves=null,List<ChainSheets> all=null){
            why="";
            int rows=SheetRows(SheetZone(source),source);
            var made=new HashSet<int>(plan.Steps.Select(n=>n.Id));
            // What the sections nearer the product take, one entry for every
            // belt that asks for it.
            var wanted=new Dictionary<int,List<double>>();
            var peaks=new Dictionary<int,List<double>>();
            var sections=new List<List<ChainSheets>>();
            // The shelves of a shop are drawn already. What they take is made
            // by the sections after them.
            if(shelves!=null)foreach(var x in shelves){
                NoteHeads(x,made,wanted);
                ShelfPeaks(x,plan,made,peaks);
                sections.Add(new List<ChainSheets>{x});
            }
            foreach(var group in CutSteps(plan,count,shelves!=null)){
                if(stop())throw new OperationCanceledException();
                var local=SectionStock(plan,source,group,made,wanted,rows);
                if(peaks.Count>0)local.ShelfPeaks=peaks;
                local.FoldLongRows=shelves!=null;
                var outside=new HashSet<int>(group.SelectMany(n=>n.Recipe.In).Where(id=>group.All(n=>n.Id!=id)));
                Func<SupplyChain> sub=()=>new SupplyChain(plan.Data,local,kind=>group.First(n=>n.Recipe.Type==kind).Kind,
                    local.Rates.Keys.ToDictionary(id=>id,id=>1),local.Rates.Values.First(),outside,new PlantBalance(),false,false,reserve);
                Rows rough;string key=string.Join(" ",group.Select(n=>n.Id.ToString()).Concat(local.ExitLanes.SelectMany(p=>
                    new[]{p.Key+":"}.Concat(p.Value.Select(x=>x.ToString("R"))))).ToArray());
                if(!drawn.TryGetValue(key,out rough))drawn[key]=rough=new Rows();
                var shapes=SectionShapes(sub,local,spans,rough,stop,out why);
                if(shapes.Count==0){why="step "+group[0].Id+": "+why;return null;}
                NoteHeads(shapes[0],made,wanted);
                sections.Add(shapes);
            }
            why="";
            // Raw goods enter on the left, the product leaves on the right.
            sections.Reverse();
            // By-products are saved in the section that makes and uses them.
            foreach(var n in plan.Active.Where(n=>n.Recipe==null&&n.Reused>0))
                n.Reused=sections.Sum(x=>PlantBalance.At(x[0].Reuse,n.Id));
            var forms=sections.Select(x=>x.Select(q=>Layout.OutlineSection(q,plan,source,made)).ToList()).ToList();
            // A pole or a neighbour may stand before a belt end of a shape.
            if(shelves!=null)for(int i=0;i<forms.Count;i++){
                var open=forms[i].Where(Layout.Reachable).ToList();
                if(open.Count>0)forms[i]=open;
            }
            // The estimate does not know how far the sections can be pushed
            // together afterwards. Draw the best few and measure them.
            string problem="";
            var sites=Layout.SectionSites(source,forms,made,rows,stop,out why).ToArray();
            Func<Layout.SectionSite,ChainSheets> mount=site=>{
                var set=new ChainSheets(source.Facilities){Joined=true,Variant=source.Variant,InSections=true,
                    TowerIn=sections.Any(x=>x[0].TowerIn),TowerOut=sections.Any(x=>x[0].TowerOut)};
                if(shelves!=null)set.Spill=Layout.SpillRoom(new ShopDemand(plan,shelves.SelectMany(x=>x.Shelf).ToDictionary(p=>p.Key,p=>p.Value)));
                set.Append(new Layout(source.Fresh()).MountSections(plan,set,site,made,rows),0);
                set.Complete(plan,source);
                return set;
            };
            var faults=new string[sites.Length];
            var sets=Workers.Map(sites.Length,i=>{
                if(stop())throw new OperationCanceledException();
                var site=sites[i];
                try{
                    var set=mount(site);
                    if(shelves!=null)set.Closer=halt=>Layout.Tighten(forms,site,made,rows,SheetZone(source).Narrowest,halt)
                        .Select(x=>new Func<ChainSheets>(()=>mount(x))).ToList();
                    return set;
                }catch(InvalidOperationException ex){faults[i]=ex.Message;}
                 catch(InvalidDataException ex){faults[i]=ex.Message;}
                return null;
            });
            problem=faults.LastOrDefault(x=>x!=null)??"";
            var laid=sets.Where(x=>x!=null).OrderBy(SectionCost).ToList();
            if(all!=null)all.AddRange(laid);
            var best=laid.FirstOrDefault();
            if(best!=null)why="";
            else if(problem!="")why=problem;
            return best;
        }

        internal static IEnumerable<BlueprintBuilding> ShelfTargets(BlueprintBuilding head,ILookup<BlueprintBuilding,BlueprintBuilding> taps){
            var seen=new HashSet<BlueprintBuilding>();
            var next=new Queue<BlueprintBuilding>();
            next.Enqueue(head);
            while(next.Count>0){
                var b=next.Dequeue();
                if(!seen.Add(b))continue;
                if(b.recipeId>0){yield return b;continue;}
                if(!Stock.IsBelt(b.itemId))continue;
                if(b.outputObj!=null)next.Enqueue(b.outputObj);
                foreach(var target in taps[b])next.Enqueue(target);
            }
        }
        // Shelf inlets are first in the same per-item order as NoteHeads.
        // Reserve output for simultaneous draws, not for a single idle tap.
        static void ShelfPeaks(ChainSheets x,SupplyChain plan,HashSet<int> made,Dictionary<int,List<double>> peaks){
            var page=x.Layouts.Pages[0];
            var taps=page.buildings.Where(b=>Stock.IsArm(b.itemId)&&b.inputObj!=null&&b.outputObj!=null)
                .ToLookup(b=>b.inputObj,b=>b.outputObj);
            var recipes=plan.Steps.Where(n=>n.OnShelf).ToLookup(n=>n.Recipe.Id);
            foreach(var head in Heads(page).Where(b=>made.Contains(b.parameters[0]))){
                int id=head.parameters[0];
                int targets=0;
                double rate=0;
                foreach(var target in ShelfTargets(head,taps)){
                    var n=recipes[target.recipeId].FirstOrDefault();
                    if(n==null)continue;
                    int index=Array.IndexOf(n.Recipe.In,id);
                    if(index<0)continue;
                    targets++;
                    rate+=Math.Min(n.SorterLimit,n.Capacity/n.Machines.Count)*n.Recipe.Qty[index]/(n.Gain*n.Recipe.Amount(n.Id));
                }
                List<double> lanes;
                if(!peaks.TryGetValue(id,out lanes))peaks[id]=lanes=new List<double>();
                lanes.Add(targets>1?rate:0);
            }
        }

        static void NoteHeads(ChainSheets x,HashSet<int> made,Dictionary<int,List<double>> wanted){
            foreach(var head in Heads(x.Layouts.Pages[0]).Where(b=>made.Contains(b.parameters[0]))){
                List<double> lanes;
                if(!wanted.TryGetValue(head.parameters[0],out lanes))wanted[head.parameters[0]]=lanes=new List<double>();
                lanes.Add(Math.Max(1,(int)head.parameters[1]));
            }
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
            local.BeltGoods=new HashSet<int>(local.Rates.Keys.Where(id=>!plan.Nodes[id].OnShelf));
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
        // How the rows of a section are laid out: the way of filling them, how
        // close they stand, how long they are against a square block, and how
        // they are drawn together afterwards.
        struct RowTry { internal int Mode; internal bool Tight; internal double Span; internal RowFit Fit; }
        // A row that is only half full leaves the ground beside it bare. Which
        // length fills the last one shows only when the rows are drawn.
        static readonly double[] FewSpans={1.5,1.9,.9,1.2},RowSpans={1.5,1.9,.9,1.2,.8,1.35,1.1,1.7},
            FineSpans=RowSpans.Concat(new[]{.7,.85,.95,1.05,1.15,1.27,1.42,1.6,1.8,2.1,2.4}).ToArray();
        // A line of this many cells takes long to draw as it is, and gains the
        // least from more rows to choose from.
        const double BigLine=15000;
        static readonly int[] TightModes={1,2,3,4},LooseModes={1,2};
        static readonly RowFit[] SectionFits={RowFit.Original,RowFit.Flush,RowFit.OneLane,RowFit.ShorterRows};
        const int BestTries=4,TryBatch=10;
        // What the first look at a section found. The closer look goes on from
        // there instead of drawing the same rows again.
        sealed class Rows { internal int Spans; internal bool Ended; internal List<Shaped> Good; internal Shaped Close; internal string Last; }
        sealed class Shaped { internal RowTry Try; internal ChainSheets Sheet; internal double Makes=1; internal string Why=""; }

        // The smallest drawing of a section comes first, and then others that
        // are narrower or lower and trade the same goods on as many belts.
        static List<ChainSheets> SectionShapes(Func<SupplyChain> chain,Stock local,double[] spans,Rows rough,Func<bool> stop,out string why){
            bool more=rough.Good!=null;
            Shaped close=rough.Close;string last=rough.Last??"";
            var good=more?new List<Shaped>(rough.Good):new List<Shaped>();
            Action<IEnumerable<RowTry>> run=all=>{
                var list=all.ToArray();
                // Later batches know the smallest one so far. The size of a
                // batch is fixed, so the sheet is the same on every computer.
                for(int from=0;from<list.Length;from+=TryBatch){
                    if(stop())throw new OperationCanceledException();
                    int most=good.Count==0?int.MaxValue:(int)(good.Min(x=>x.Sheet.Area)*ShapeSlack);
                    foreach(var x in Workers.Map(Math.Min(TryBatch,list.Length-from),i=>DrawShape(chain(),local,list[from+i],most,good,stop))){
                        if(x.Why!="")last=x.Why;
                        if(x.Sheet==null)continue;
                        if(x.Makes<1){if(close==null||x.Makes>close.Makes+.01)close=x;continue;}
                        if(good.Any(y=>Covers(y.Sheet,x.Sheet)))continue;
                        good.RemoveAll(y=>Covers(x.Sheet,y.Sheet));
                        good.Add(x);
                    }
                }
            };
            if(!more)run(new[]{false,true}.SelectMany(tight=>Enumerable.Range(tight?1:0,tight?8:9).Select(mode=>new RowTry{Mode=mode,Tight=tight,Span=1,Fit=RowFit.Slide})));
            bool ended=rough.Ended;
            foreach(double span in spans.Skip(rough.Spans)){
                // Low ground needs long rows. When those fail as well, it is
                // the belts that find no way, and shorter rows will not help.
                if(ended|=good.Count==0&&span<1)break;
                run(new[]{true,false}.SelectMany(tight=>(tight?TightModes:LooseModes).Select(mode=>new RowTry{Mode=mode,Tight=tight,Span=span,Fit=RowFit.Slide})));
            }
            rough.Spans=spans.Length;rough.Ended=ended;rough.Good=new List<Shaped>(good);rough.Close=close;rough.Last=last;
            run(good.OrderBy(x=>x.Sheet.Area).Take(BestTries).ToArray().SelectMany(x=>SectionFits.Select(fit=>{var t=x.Try;t.Fit=fit;return t;})));
            why=last;
            if(good.Count==0)return close==null?new List<ChainSheets>():new List<ChainSheets>{close.Sheet};
            var sheets=good.Select(x=>x.Sheet).OrderBy(x=>x.Area).ToList();
            var first=sheets[0];
            string trade=Trade(first);
            return sheets.Where(x=>x==first||x.Area<=first.Area*ShapeSlack&&x.Docks<=first.Docks&&Trade(x)==trade).Take(MostShapes).ToList();
        }
        static Shaped DrawShape(SupplyChain sub,Stock local,RowTry t,int most,List<Shaped> good,Func<bool> stop){
            var x=new Shaped{Try=t};
            if(stop())return x;
            var s=local.Fresh();s.Shelves=t.Mode;s.TightShelves=t.Tight;s.RowScale=t.Span;
            try{
                var pick=AssembleOne(sub,s,false,true,null,true,maxArea:most,fit:t.Fit);
                if(pick.TransportBound<.999999||pick.Layouts.Pages[0].dragBoxSize_y>s.SiteHeight||good.Any(y=>Covers(y.Sheet,pick)))return x;
                var flow=pick.ForecastLine(sub,s,stop,false,true);
                if(!AutoPlan.Safe(flow)){
                    // Judge by what it makes once its belts are full.
                    // The shelves stop taking once their belts are full. With exits
                    // that never do, the first one emptied the section and all its
                    // close rows seemed to make nothing.
                    flow=local.FoldLongRows?pick.SimulateFlow(sub,s,stop,false,7200,false,null,true):pick.Forecast(sub,s,stop,false,7200);
                    if(flow.SideBlocked>0)return x;
                    // Open exits take all they can get, unlike the next
                    // section. The trial of the whole line decides.
                    if(flow.Fulfilment<.97&&sub.Steps.Any(n=>PlantBalance.At(flow.Delivered,n.Id)<n.Rate*.995))x.Makes=Math.Min(.999,flow.Fulfilment);
                }
                x.Sheet=pick;
            }catch(InvalidOperationException ex){x.Why=ex.Message;}
             catch(InvalidDataException ex){x.Why=ex.Message;}
            return x;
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
        static List<Need[]> CutSteps(SupplyChain plan,int count,bool parts=false){
            var steps=plan.Steps.Where(x=>!parts||!x.OnShelf).ToArray();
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
        // A long strip is hard to find room for and to walk along. Up to twice
        // as long as wide costs nothing.
        internal static double StripFactor(int wide,int high){
            return 1+.05*Math.Max(0,(double)Math.Max(wide,high)/Math.Max(1,Math.Min(wide,high))-2);
        }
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
