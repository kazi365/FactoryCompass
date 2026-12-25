using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        // A physical paste can host several separate tower networks. Keep
        // the tested logistics graph for flow simulation and the mapping to
        // actual blueprint indices for wiring, starvation and construction.
        internal bool Grouped;
        internal ChainSheets ModulesBeforePlacement;
        ChainSheets stitchedRegions;
        int[] pasteOf,priorTowers,buildingIndex;

        ChainSheets GroupedCopy(){
            var next=new ChainSheets(facilityProfile){
                ModulesBeforePlacement=this,Grouped=true,
                pasteOf=new int[Level.Count],priorTowers=new int[Level.Count],buildingIndex=new int[Parts],
                Raw=Raw,Power=Power,TransportBound=TransportBound,Trial=Trial,PackedSupply=PackedSupply,
                Paired=Paired,Linked=Linked,Routing=Routing,Docks=Docks,TowerIn=TowerIn,TowerOut=TowerOut,
                Splitters=Splitters,Pilers=Pilers,FeedSplitters=FeedSplitters,FeedPilers=FeedPilers,
                Coaters=Coaters,Drug=Drug,Bottles=Bottles,PlainBottles=PlainBottles,
                HasMixedPorts=HasMixedPorts,Couriers=Couriers,
                ModuleTrials=ModuleTrials,ModuleCandidates=ModuleCandidates
            };
            next.moduleChecks.AddRange(moduleChecks);
            next.Constraints.AddRange(Constraints);
            foreach(var p in ExternalRates)next.ExternalRates.Add(p.Key,p.Value);
            foreach(var p in Reuse)next.Reuse.Add(p.Key,p.Value);
            foreach(var p in Surplus)next.Surplus.Add(p.Key,p.Value);
            foreach(var p in Capacity)next.Capacity.Add(p.Key,p.Value);
            foreach(var p in Units)next.Units.Add(p.Key,p.Value);
            foreach(var p in BoxSupplies)next.BoxSupplies.Add(p.Key,p.Value);
            // The drawings do not hold the bots of the delivery boxes.
            if(Couriers>0)AddBill(next.Layouts.Bill,GameIds.LogisticsBot,Couriers);
            return next;
        }

        void AddPlacement(int first,int end,BlueprintData page,ref int sourceIndex,ref int targetIndex,
            int[] order=null,int[] offsets=null,bool poles=false){
            var old=ModulesBeforePlacement;
            var record=new StripInfo{Form=7,Orders=new List<Request>()};
            int next=targetIndex,towers=0;
            int level=int.MaxValue;
            for(int k=first;k<end;k++){
                int i=order==null?k:order[k];
                if(offsets!=null)sourceIndex=offsets[i];
                level=Math.Min(level,old.Level[i]);
                pasteOf[i]=Level.Count+1;priorTowers[i]=towers;
                var row=old.Layouts.Strips[i];
                if(row.Orders!=null)record.Orders.AddRange(row.Orders);
                if(BeltCopies)foreach(var p in row.InputRates)Plan.Add(record.InputRates,p.Key,p.Value);
                foreach(var b in old.Layouts.Pages[i].buildings){
                    if(Layout.Tower(b.itemId))towers++;
                    buildingIndex[sourceIndex++]=next;
                    if(poles || end==first+1 || !Layout.GridPiece(b))next++;
                }
            }
            targetIndex+=page.buildings.Length;
            foreach(var b in page.buildings)AddBill(Layouts.Bill,b.itemId,1);
            record.Feeds=record.InputRates.Keys.ToArray();
            Layouts.Pages.Add(page);Layouts.Strips.Add(record);Layouts.Delivery.Add(false);
            Flights.Add("");Level.Add(level);
        }

        void DescribePlacements(){
            // The per-port table still includes transfers within a page.
            // A construction page only needs its external and cross-page
            // deliveries. Count each link once, at the receiving end.
            if(!BeltCopies){
                foreach(var wire in ModuleWires(0))
                    if(wire.To!=null && (wire.From==null || wire.From.Page!=wire.To.Page))
                        Plan.Add(Layouts.Strips[wire.To.Page-1].InputRates,wire.Item,wire.Rate);
            }
            for(int i=0;i<Level.Count;i++){
                var row=Layouts.Strips[i];
                row.Feeds=row.InputRates.Keys.ToArray();
                var page=Layouts.Pages[i];
                // One sheet holds the whole factory and needs no number.
                page.shortDesc=(Level.Count>1?(BeltCopies?"并行 ":"模块 ")+(i+1).ToString("00")+" ":"")+PlainTitle(page.shortDesc);
            }
        }
        // The title of a page without the number that a set gave it.
        static string PlainTitle(string title){
            title=title??"";
            int end=title.StartsWith("模块 ")||title.StartsWith("并行 ")?title.IndexOf(' ',3):-1;
            return end<0?title:title.Substring(end+1);
        }

        // The live technology limit and the generator's own ceiling are
        // independent. A zero limit means offline planning.
        internal static int PasteBudget(Stock stock){
            return stock.Limit>0?Math.Min(LayoutLimits.PageParts,stock.Limit):LayoutLimits.PageParts;
        }

        // Keep a contiguous range of the original supply order. No extra
        // items, connections or new flight endpoints buy a page reduction.
        BlueprintData PackRange(Layout.BlockPrint[] blocks,Stock stock,int product,Func<bool> stop,bool region=false){
            int parts=blocks.Sum(b=>b.SourcePage.buildings.Length);
            int cap=PasteBudget(stock);
            if(blocks.Sum(b=>b.Parts)>=cap)return null;
            var shapes=Layout.Placements(blocks,stock,stop);
            int trials=region?3:blocks.Length==Level.Count?16:5;
            var candidates=shapes.GroupBy(a=>new{a.Area,a.Height}).Select(g=>g.First()).ToList();
            // If the tightest rectangles crowd the outer latitudes, also
            // test flatter ones before giving up a full paste.
            var attempts=candidates.Take(trials).Union(candidates.OrderBy(a=>a.Height).Take(4));
            if(blocks.Length==Level.Count)
                attempts=attempts.Concat(Layout.CenteredPlacements(blocks,stock,stop));
            if(BeltCopies && blocks.Length<=4)
                attempts=attempts.Concat(Layout.OpenPlacements(blocks,stock));
            foreach(var plan in attempts){
                if(stop())throw new OperationCanceledException();
                try{
                    var page=new Layout(stock.Fresh()).Mount(plan,product,stop);
                    if(page.buildings.Length>parts || !FitsPage(page,stock) ||
                        page.dragBoxSize_x>950 || !Layout.PasteClearance(page))continue;
                    if(!Layout.AccessibleEnds(page)||!Layout.NoLargeYard(page)||
                        !Layout.WithinPageBudget(blocks.Sum(b=>b.Area),page.dragBoxSize_x*page.dragBoxSize_y))continue;
                    page.shortDesc="联合产线 "+stock.Name(product);
                    page.desc=BeltCopies?"并行产线。按各带首标注分别供料、接电和取货。":Layout.FactoryHint(page,stock);
                    return RoundTripModule(page,BeltCopies);
                }catch(InvalidDataException){}
                 catch(InvalidOperationException){}
            }
            return null;
        }

        // Once a lower-tower partition has passed its supply checks, join
        // small physical regions on the same sheet without changing a port.
        // The graph may have a different order from the pasted regions.
        // Track that correspondence for saved wires and machine indices.
        ChainSheets PlaceRegions(Stock stock,int product,Func<bool> stop,int oldArea){
            int count=Level.Count,cap=PasteBudget(stock);
            if(count<5 || count>12 || Parts<=cap || BeltCopies || HasMixedPorts ||
                Grouped || !PackedSupply || !TowerIn || !TowerOut)return this;
            var blocks=Layouts.Pages.Select((b,i)=>new Layout.BlockPrint(b,i)).ToArray();
            int size=1<<count;
            var prints=new BlueprintData[size];
            var offsets=new int[count];
            var choices=Enumerable.Range(0,count).Select(i=>new List<int>()).ToArray();
            for(int i=1;i<count;i++)offsets[i]=offsets[i-1]+Layouts.Pages[i-1].buildings.Length;
            // At most O(n^3) physical probes. Reject an impossible set
            // before running the contour and power-grid placement.
            for(int mask=1;mask<size;mask++){
                if(stop())throw new OperationCanceledException();
                var group=blocks.Where(b=>(mask&(1<<b.Index))!=0).ToArray();
                if(group.Length>3 || group.Sum(b=>b.Parts)>=cap)continue;
                var bp=group[0].SourcePage;
                if(group.Length>1){
                    int min=group.Max(b=>b.SourcePage.dragBoxSize_x)*group.Max(b=>b.SourcePage.dragBoxSize_y);
                    if(!Layout.WithinPageBudget(group.Sum(b=>b.Area),min))continue;
                    bp=PackRange(group,stock,product,stop,true);
                    if(bp==null)continue;
                }
                prints[mask]=bp;
                choices[group[0].Index].Add(mask);
            }
            // Exact cover by increasing page count. For each subset keep
            // its minimum area and predecessor, subject to the original
            // whole-chain allowance, not a compounded page allowance.
            var cost=new int[size];
            var steps=new List<int[]>();
            for(int pages=1;pages<count;pages++){
                var best=new int[size];
                var take=new int[size];
                steps.Add(take);
                for(int used=0;used<size-1;used++){
                    if(pages>1?cost[used]==0:used!=0)continue;
                    int first=0;
                    while((used&(1<<first))!=0)first++;
                    foreach(int mask in choices[first]){
                        if((mask&used)!=0)continue;
                        var bp=prints[mask];
                        int area=cost[used]+bp.dragBoxSize_x*bp.dragBoxSize_y;
                        int key=mask|used;
                        if(!Layout.WithinPageBudget(oldArea,area) || best[key]>0 && best[key]<=area)continue;
                        best[key]=area;take[key]=mask;
                    }
                }
                cost=best;
                if(cost[size-1]==0)continue;
                var sets=new int[pages];
                int left=size-1;
                for(int i=pages-1;i>=0;i--){
                    sets[i]=steps[i][left];left^=sets[i];
                }
                var next=GroupedCopy();
                int source=0,target=0;
                foreach(int mask in sets){
                    var order=blocks.Where(b=>(mask&(1<<b.Index))!=0).Select(b=>b.Index).ToArray();
                    next.AddPlacement(0,order.Length,RoundTripModule(prints[mask],false),
                        ref source,ref target,order,offsets);
                }
                next.stitchedRegions=this;
                next.DescribePlacements();
                next.Missing=next.Layouts.Short=stock.InGame?
                    next.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-stock.Bag(p.Key))):0;
                next.EstimateSite(0,0);
                if(next.TotalMW<=TotalMW+1e-7 && next.Parts<=Parts)return next;
            }
            return this;
        }

        internal ChainSheets PlaceModules(Stock stock,int product,Func<bool> stop){
            // Only independent, tower-free repeats may share a physical
            // paste. A station network must be rebuilt from its demand graph.
            if(Grouped || !BeltCopies || moduleChecks.Sum(m=>m.Copies)!=Level.Count ||
                !AutoPlan.Verified(this))return this;
            if(stop())throw new OperationCanceledException();
            int cap=PasteBudget(stock);
            var next=GroupedCopy();
            var blocks=Layouts.Pages.Select((page,index)=>new Layout.BlockPrint(page,index)).ToArray();
            int source=0,target=0;
            for(int first=0;first<blocks.Length;){
                if(stop())throw new OperationCanceledException();
                int end=first,count=0;
                while(end<blocks.Length && count+blocks[end].Parts<cap){
                    count+=blocks[end].Parts;end++;
                }
                BlueprintData page=null;
                for(int attempt=0;end>first+1;attempt++){
                    var group=blocks.Skip(first).Take(end-first).ToArray();
                    page=PackRange(group,stock,end==blocks.Length?product:blocks[end-1].SourcePage.icon0,stop);
                    if(page!=null)break;
                    // Avoid a quadratic scan of every prefix on an unusually
                    // large or site-constrained factory.
                    end-=attempt<2?1:Math.Max(1,(end-first)/5);
                }
                if(page==null){
                    page=RoundTripModule(Layouts.Pages[first],BeltCopies);
                    page.shortDesc=PlainTitle(page.shortDesc);
                    end=first+1;
                }
                next.AddPlacement(first,end,page,ref source,ref target);
                first=end;
            }
            if(next.Level.Count>=Level.Count)return this;
            next.DescribePlacements();
            next.Missing=next.Layouts.Short=stock.InGame?next.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-stock.Bag(p.Key))):0;
            next.EstimateSite(BeltCopies?Layouts.Strips.Sum(r=>r.Feeds.Length):0,0);
            if(next.Missing>Missing || next.TotalMW>TotalMW+1e-7 || next.Parts>Parts ||
                !Layout.WithinPageBudget(Area,next.Area))return this;
            return next;
        }
    }
    internal sealed partial class Layout {
        // Native paste can reject an otherwise legal rigid module after it
        // moves towards the outside of a large sheet. Check the final axes,
        // including the power grid's contribution to the bounding box.
        internal static bool PasteClearance(BlueprintData page){
            if(page.dragBoxSize_y<70)return true;
            double mid=(page.dragBoxSize_y-1)*.5;
            var plants=new HashSet<int>();
            foreach(var b in page.buildings){
                if(b.itemId!=GameIds.ParticleCollider && b.itemId!=GameIds.ChemicalPlant &&
                    b.itemId!=GameIds.QuantumChemicalPlant)continue;
                double latitude=Math.Abs(b.localOffset_y-mid);
                if(b.itemId==GameIds.ParticleCollider){
                    // At 45 cells from the centre a raised belt midway
                    // between two colliders ten cells apart can clip both.
                    if(latitude>=36 && !TurnedBody(b))return false;
                }else if(latitude>=44){
                    // Seven-cell chemical plant rows failed at 56 cells.
                    int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                    if(plants.Contains(GridKey(x-7,y)) || plants.Contains(GridKey(x+7,y)))return false;
                    plants.Add(GridKey(x,y));
                }
            }
            return true;
        }
        static bool TurnedBody(BlueprintBuilding b){
            return (((int)Math.Round(b.yaw/90)&1)!=0) != (b.itemId==GameIds.Refinery);
        }
        // Longitude cells shrink away from the equator. A minimum-pitch
        // station pair or a collider aisle with raised belts must keep its
        // narrow clearance on the north/south axis of the final sheet.
        static bool? LatitudeTurn(BlueprintData page){
            var docks=page.buildings.Where(b=>Tower(b.itemId)).ToArray();
            for(int i=0;i<docks.Length;i++)for(int j=0;j<i;j++){
                var a=docks[i];var b=docks[j];
                int gap=TowerPitch(a.itemId==GameIds.ILS||b.itemId==GameIds.ILS,false);
                double x=Math.Abs(a.localOffset_x-b.localOffset_x),y=Math.Abs(a.localOffset_y-b.localOffset_y);
                if(x*x+y*y<=gap*gap+1)return x>y;
            }
            var collider=page.buildings.FirstOrDefault(b=>b.itemId==GameIds.ParticleCollider);
            return collider==null?(bool?)null:TurnedBody(collider);
        }
        // A logistics module is a rigid routed component. Its tower slots,
        // sorters and belt graph stay intact. The grid belongs to the final
        // placement, not the individual modules that were trialled on it.
        internal sealed class BlockPrint {
            internal readonly int Index, Parts, Area;
            internal readonly Profile[] Faces;
            internal readonly BlueprintData SourcePage;
            internal readonly bool KeepAxis;
            internal readonly List<OpenEnd> Ends=new List<OpenEnd>();
            internal BlockPrint(BlueprintData page,int index,bool grid=false,int spare=0,bool mayTurn=true){
                var rotation=LatitudeTurn(page);
                KeepAxis=rotation.HasValue;
                if(rotation==true&&mayTurn){
                    var rotated=BlueprintCopy.Of(page);
                    if(rotated==null)throw new InvalidDataException("物流模块读取失败");
                    TurnLine(rotated);
                    page=rotated;
                }
                SourcePage=page;Index=index;Area=page.dragBoxSize_x*page.dragBoxSize_y;
                var floor=new HashSet<int>();
                var towers=new List<Pin>();
                var fed=new HashSet<int>(page.buildings.Where(b=>b.outputObj!=null).Select(b=>b.outputObj.index));
                int left=Int32.MaxValue,right=Int32.MinValue,bottom=left,top=right;
                foreach(var b in page.buildings){
                    if(!grid&&GridPiece(b))continue;
                    Parts++;
                    int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                    left=Math.Min(left,(int)Math.Floor(b.localOffset_x));
                    right=Math.Max(right,(int)Math.Ceiling(b.localOffset_x));
                    bottom=Math.Min(bottom,(int)Math.Floor(b.localOffset_y));
                    top=Math.Max(top,(int)Math.Ceiling(b.localOffset_y));
                    if(Stock.IsBelt(b.itemId)){
                        ReserveBelt(floor,b);
                        if(grid&&b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]>0&&
                            (b.outputObj==null||b.inputObj==null&&!fed.Contains(b.index)))
                            Ends.Add(new OpenEnd{X=x,Y=y,Way=((int)Math.Round(b.yaw/90)+(b.outputObj==null?0:2))&3});
                        continue;
                    }
                    if(Stock.IsArm(b.itemId)){
                        for(int k=0;k<=10;++k)
                            floor.Add(GridKey((int)Math.Round(b.localOffset_x+(b.localOffset_x2-b.localOffset_x)*k/10),
                                (int)Math.Round(b.localOffset_y+(b.localOffset_y2-b.localOffset_y)*k/10)));
                        continue;
                    }
                    bool turn=TurnedBody(b);
                    int px=BodyPadding(b,!turn),py=BodyPadding(b,turn);
                    if(Stock.Pools[0].Contains(b.itemId))px=py=2;
                    // The canopy of a satellite station is wider than its foot.
                    if(b.itemId==GameIds.SatelliteSubstation)px=py=3;
                    px+=spare;
                    if(Tower(b.itemId))towers.Add(new Pin(x,y,b.itemId==GameIds.ILS));
                    for(int a=x-px;a<=x+px;a++)
                        for(int c=y-py;c<=y+py;c++)floor.Add(GridKey(a,c));
                }
                var cells=floor.Select(k=>{
                    int x=(k+1024)>>11;
                    return new Pin(x,k-x*2048,false);
                }).ToArray();
                Faces=new[]{new Profile(this,cells,towers,left,right,bottom,top,false),
                    new Profile(this,cells,towers,bottom,top,left,right,true)};
            }
            // The same block a quarter turn round, for a sheet with its grid.
            internal BlockPrint Turned(){
                var page=BlueprintCopy.Of(SourcePage);
                if(page==null)throw new InvalidDataException("物流模块读取失败");
                TurnLine(page);
                return new BlockPrint(page,Index,true,0,false);
            }
        }

        // A belt that the player connects, and the way out from it.
        internal struct OpenEnd {internal int X,Y,Way;}
        internal struct Pin {
            internal readonly int X,Y;
            internal readonly bool Stellar;
            internal Pin(int x,int y,bool stellar){X=x;Y=y;Stellar=stellar;}
        }

        internal sealed class Profile {
            internal readonly BlockPrint Block;
            internal readonly int[] Low,High;
            internal readonly int X,Y,Width,Height,Left,Right,Bottom,Top;
            internal readonly Pin[] Towers;
            internal readonly bool Swap;
            internal Profile(BlockPrint block,Pin[] cells,List<Pin> towers,int l,int r,int b,int t,bool swap){
                Block=block;Swap=swap;
                X=cells.Min(p=>swap?p.Y:p.X);Y=cells.Min(p=>swap?p.X:p.Y);
                Width=cells.Max(p=>swap?p.Y:p.X)-X+1;
                Height=cells.Max(p=>swap?p.X:p.Y)-Y+1;
                Left=l-X;Right=r-X;Bottom=b-Y;Top=t-Y;
                Low=Enumerable.Repeat(Height,Width).ToArray();High=new int[Width];
                foreach(var p in cells){
                    int x=(swap?p.Y:p.X)-X,y=(swap?p.X:p.Y)-Y;
                    Low[x]=Math.Min(Low[x],y);High[x]=Math.Max(High[x],y+1);
                }
                Towers=towers.Select(p=>new Pin((swap?p.Y:p.X)-X,(swap?p.X:p.Y)-Y,p.Stellar)).ToArray();
            }
        }

        internal struct Landing {
            internal Profile Face;
            internal int X,Y;
            internal bool Flip;
            internal int AtX(int x){return X+(Flip?Face.Width-1-x:x);}
            internal int AtY(int y){return Y+(Flip?Face.Height-1-y:y);}
        }

        // The land of a sheet, and a third of its cells beyond three to two on
        // top. Of two sheets on about the same land the squarer one is chosen.
        internal static int Outline(int width,int height){
            int shortSide=Math.Min(width,height);
            return width*height+Math.Max(0,2*Math.Max(width,height)-3*shortSide)*shortSide/6;
        }
        internal sealed class Imposition {
            internal readonly Landing[] Slots;
            internal int Area,Height,Span,Style;
            int shut=-1;
            // Hard site limits are checked separately. A plan that leaves the
            // open belts a way out comes before every plan that does not.
            internal int Cost {get{
                if(shut<0)shut=Shut();
                return Outline(Area/Height,Height)+Math.Min(1000,shut)*1000000;
            }}
            internal Imposition(int count){Slots=new Landing[count];}
            // Open belts with another block on their straight way out. The
            // contour of a block is a little larger than what stands in it.
            int Shut(){
                int count=0;
                for(int i=0;i<Slots.Length;i++){
                    var own=Slots[i];var f=own.Face;
                    foreach(var end in f.Block.Ends){
                        int x=own.AtX((f.Swap?end.Y:end.X)-f.X),y=own.AtY((f.Swap?end.X:end.Y)-f.Y);
                        int dx=(f.Swap?AxisY:AxisX)[end.Way],dy=(f.Swap?AxisX:AxisY)[end.Way];
                        if(own.Flip){dx=-dx;dy=-dy;}
                        for(int j=0;j<Slots.Length;j++)if(j!=i&&InWay(Slots[j],x,y,dx,dy)){count++;break;}
                    }
                }
                return count;
            }
            static bool InWay(Landing s,int x,int y,int dx,int dy){
                var f=s.Face;
                int first=dx==0?x-s.X:0,last=dx==0?first:f.Width-1;
                if(dx==0?first<0||first>=f.Width:y<s.Y||y>=s.Y+f.Height)return false;
                for(int k=first;k<=last;k++){
                    if(dx!=0&&(s.X+k-x)*dx<=0)continue;
                    int c=s.Flip?f.Width-1-k:k;
                    if(f.High[c]<=f.Low[c])continue;
                    int low=s.Y+(s.Flip?f.Height-f.High[c]:f.Low[c]),high=s.Y+(s.Flip?f.Height-f.Low[c]:f.High[c]);
                    if(dx!=0?y>=low&&y<high:dy>0?high>y:low<=y)return true;
                }
                return false;
            }
        }

        // Scan a short list of widths in both directions. The column
        // envelopes include the complete projected belt spans and arm paths.
        // A second contour enforces the two native station separation radii.
        static Imposition StackBlocks(Profile[] order,int width,bool wide,int style,Func<bool> stop,
            int[] south=null,int[] north=null,int[] pitch=null){
            var apart=pitch??new[]{TowerPitch(false,wide),TowerPitch(true,wide)};
            var roof=new int[width];var local=new int[width];var stellar=new int[width];
            var plan=new Imposition(order.Length){Span=width,Style=style};
            int minX=width,maxX=0,minY=Int32.MaxValue,maxY=0;
            for(int i=0;i<order.Length;i++){
                if(stop())throw new OperationCanceledException();
                var f=order[i];int w=f.Width,h=f.Height;
                var best=new Landing{Face=f};
                int bestScore=Int32.MaxValue;
                for(int x=0;x<=width-w;x++)for(int dir=0;dir<=1;dir++){
                    bool flip=dir!=0;
                    if(south!=null){
                        // One range for both ways round, or one for each.
                        bool both=pitch==null;
                        int offset=flip&&both?width-w-x:x;
                        int index=f.Block.Index+(flip&&!both?south.Length/2:0);
                        if(offset<south[index] || offset>north[index])continue;
                    }
                    int y=0,fill=0;
                    foreach(var p in f.Towers){
                        int cx=x+(flip?w-1-p.X:p.X),cy=flip?h-1-p.Y:p.Y;
                        y=Math.Max(y,(p.Stellar?stellar:local)[cx]-cy);
                    }
                    for(int k=0;k<w;k++){
                        int gap=roof[x+k]-(flip?h-f.High[w-1-k]:f.Low[k]);
                        y=Math.Max(y,gap);fill+=gap;
                    }
                    int score=(y*w-fill)*(style==1?5:2)+y*w*2;
                    if(x>0 && roof[x-1]==0)score+=w;
                    if(x+w<width && roof[x+w]==0)score+=w;
                    if(score>=bestScore)continue;
                    bestScore=score;best.X=x;best.Y=y;best.Flip=flip;
                }
                if(bestScore==Int32.MaxValue)return null;
                plan.Slots[i]=best;
                for(int k=0;k<w;k++)
                    roof[best.X+k]=best.Y+(best.Flip?h-f.Low[w-1-k]:f.High[k]);
                foreach(var p in f.Towers){
                    int cx=best.AtX(p.X),cy=best.AtY(p.Y);
                    ExcludeTower(local,cx,cy,apart[p.Stellar?1:0]);
                    ExcludeTower(stellar,cx,cy,apart[1]);
                }
                minX=Math.Min(minX,best.AtX(best.Flip?f.Right:f.Left));
                maxX=Math.Max(maxX,best.AtX(best.Flip?f.Left:f.Right));
                minY=Math.Min(minY,best.AtY(best.Flip?f.Top:f.Bottom));
                maxY=Math.Max(maxY,best.AtY(best.Flip?f.Bottom:f.Top));
            }
            plan.Area=(maxX-minX+1)*(maxY-minY+1);
            plan.Height=order[0].Swap?maxX-minX+1:maxY-minY+1;
            return plan;
        }

        static void ExcludeTower(int[] edge,int x,int y,int radius){
            for(int i=Math.Max(0,x-radius+1);i<Math.Min(edge.Length,x+radius);i++){
                int d=i-x;
                edge[i]=Math.Max(edge[i],y+(int)Math.Ceiling(Math.Sqrt(radius*radius-d*d)));
            }
        }

        // Parallel lines can have inlets on all four sides. Stagger two
        // adjacent faces just enough to clear their facing port rays. The
        // final straight approach check still covers every other neighbour.
        static List<int> SidePorts(Profile face,bool flip,int side){
            var page=face.Block.SourcePage;
            var incoming=new HashSet<int>(page.buildings.Where(b=>Stock.IsBelt(b.itemId)&&b.outputObj!=null)
                .Select(b=>b.outputObj.index));
            var rows=new List<int>();
            foreach(var b in page.buildings){
                if(!Stock.IsBelt(b.itemId)||b.parameters==null||b.parameters.Length<2||b.parameters[0]<=0)continue;
                bool exit=b.outputObj==null;
                if(!exit && (b.inputObj!=null||incoming.Contains(b.index)))continue;
                int dir=((int)Math.Round(b.yaw/90)+(exit?0:2)+(flip?2:0))&3;
                if((face.Swap?AxisY:AxisX)[dir]!=side)continue;
                int v=(int)Math.Round(face.Swap?b.localOffset_x:b.localOffset_y)-face.Y;
                rows.Add(flip?face.Height-1-v:v);
            }
            return rows;
        }
        internal static IEnumerable<Imposition> OpenPlacements(BlockPrint[] blocks,Stock stock){
            var plans=new List<Imposition>();
            for(int axis=0;axis<2;axis++){
                var order=blocks.Select(b=>b.Faces[axis]).ToArray();
                var left=order.Select(f=>new[]{SidePorts(f,false,-1),SidePorts(f,true,-1)}).ToArray();
                var right=order.Select(f=>new[]{SidePorts(f,false,1),SidePorts(f,true,1)}).ToArray();
                for(int bits=0;bits<(1<<order.Length);bits++){
                    var plan=new Imposition(order.Length);
                    int x=0,y=0,h=0;
                    for(int i=0;i<order.Length;i++){
                        var f=order[i];int flip=(bits>>i)&1;
                        if(i>0){
                            var prev=plan.Slots[i-1];
                            int dy=right[i-1][prev.Flip?1:0].DefaultIfEmpty(-1).Max()+1;
                            int back=left[i][flip].DefaultIfEmpty(prev.Face.Height).Min();
                            y+=Math.Max(dy,prev.Face.Height-back);
                        }
                        plan.Slots[i]=new Landing{Face=f,X=x,Y=y,Flip=flip==1};
                        x+=f.Width;h=Math.Max(h,y+f.Height);
                    }
                    plan.Height=axis==0?h:x;plan.Area=x*h;
                    if(Room(stock,x-4,h-4)||Room(stock,h-4,x-4))plans.Add(plan);
                }
            }
            return plans.OrderBy(a=>a.Area).Take(8);
        }

        // Last resort for a full sheet only. Stack eastward and constrain
        // the latitude of the tight rows before scoring each landing. The
        // ordinary contour packer remains first and all final checks apply.
        internal static IEnumerable<Imposition> CenteredPlacements(BlockPrint[] blocks,Stock stock,Func<bool> stop){
            var profiles=blocks.Select(b=>b.Faces[1]).ToArray();
            var south=new int[blocks.Length];var north=new int[blocks.Length];
            foreach(var f in profiles){
                var page=f.Block.SourcePage;
                int index=f.Block.Index;
                south[index]=-1000;north[index]=1000;
                var plants=new HashSet<int>();
                foreach(var b in page.buildings){
                    int radius;
                    if(b.itemId==GameIds.ParticleCollider)radius=32;
                    else if(b.itemId==GameIds.ChemicalPlant||b.itemId==GameIds.QuantumChemicalPlant){
                        int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                        plants.Add(GridKey(x,y));
                        if(!plants.Contains(GridKey(x-7,y))&&!plants.Contains(GridKey(x+7,y)))continue;
                        radius=40;
                    }else continue;
                    int row=(int)Math.Round(b.localOffset_y)-f.X;
                    south[index]=Math.Max(south[index],-radius-row);
                    north[index]=Math.Min(north[index],radius-row);
                }
            }
            if(south.All(v=>v==-1000))yield break;
            var options=new List<Imposition>();
            int limit=stock.SiteHeight>0?Math.Min(stock.SiteHeight+6,162):162;
            int first=profiles.Max(f=>f.Width);
            for(int width=first;width<=limit;width+=Math.Max(1,(limit-first)/12)){
                var lo=south.Select(v=>v+width/2).ToArray();
                var hi=north.Select(v=>v+width/2).ToArray();
                for(int style=0;style<3;style++){
                    var order=profiles.OrderByDescending(f=>style==0?f.Width:style==1?f.Width*f.Height:f.Height).ToArray();
                    var a=StackBlocks(order,width,true,style,stop,lo,hi);
                    if(a!=null && Room(stock,a.Area/a.Height,a.Height))options.Add(a);
                }
            }
            foreach(var a in options.OrderBy(a=>a.Cost).Take(8))yield return a;
        }
        internal static List<Imposition> Placements(BlockPrint[] blocks,Stock s,Func<bool> stop){
            int area=blocks.Sum(p=>p.Area);
            bool keepAxis=blocks.Any(p=>p.KeepAxis);
            var options=new List<Imposition>();
            // A shared page should not impose a new equator-only restriction.
            bool wide=true;
            for(int axis=0;axis<2;axis++){
                var faces=blocks.Select(b=>b.Faces[axis]).ToArray();
                int first=faces.Max(f=>f.Width),last=Math.Min(faces.Sum(f=>f.Width),
                    Math.Max(first,(int)(2.5*Math.Sqrt(area))));
                for(int style=0;style<3;style++){
                    var order=faces.OrderByDescending(f=>style==0?f.Width:style==1?f.Width*f.Height:f.Height)
                        .ThenByDescending(f=>f.Width*f.Height).ToArray();
                    for(int w=first;w<=last;w+=Math.Max(1,(last-first)/24)){
                        var a=StackBlocks(order,w,wide,style,stop);
                        int h=a.Height,x=a.Area/h;
                        if(!Room(s,x,h)&&(keepAxis||!Room(s,h,x)))continue;
                        options.Add(a);
                    }
                }
            }
            // A gap reserved for an ILS can often host the next workshop
            // instead. Reorder physical slots only. Supply order and all
            // conveyor endpoints are frozen, including in rejected trials.
            foreach(var seed in options.OrderBy(a=>a.Cost).ThenBy(a=>a.Area)
                .GroupBy(a=>a.Area).Select(g=>g.First()).Take(3).ToArray()){
                var order=seed.Slots.Select(k=>k.Face).ToArray();
                int best=seed.Area;
                for(int i=0;i<Math.Min(order.Length,24);i++){
                    int j=(i+1)%order.Length;
                    var temp=order[i];order[i]=order[j];order[j]=temp;
                    var trial=StackBlocks(order,seed.Span,wide,seed.Style,stop);
                    int h=trial.Height,w=trial.Area/h;
                    if(trial.Area<best && (Room(s,w,h)||!keepAxis&&Room(s,h,w))){
                        options.Add(trial);
                        best=trial.Area;
                    }else{order[j]=order[i];order[i]=temp;}
                }
            }
            return options.OrderBy(a=>a.Cost).ThenBy(a=>a.Area).ToList();
        }

        static bool Room(Stock stock,int width,int height){
            return width<=950 && height<=156 && (stock.SiteHeight<=0||height<=stock.SiteHeight) &&
                (stock.SiteWidth<=0||width<=stock.SiteWidth);
        }

        // Rebuild one independent draft in the original construction order.
        // Only power pieces are replaced. In particular, the second point of
        // every arm and both native object indices follow the same transform.
        internal BlueprintData Mount(Imposition plan,int product,Func<bool> stop){
            foreach(var slot in plan.Slots.OrderBy(b=>b.Face.Block.Index)){
                if(stop())throw new OperationCanceledException();
                var f=slot.Face;
                var copy=BlueprintCopy.Of(f.Block.SourcePage);
                if(copy==null)throw new InvalidDataException("物流模块读取失败");
                if(slot.Flip)ReverseLine(copy);
                int u=slot.AtX(0)+(slot.Flip?f.X+1-(f.Swap?copy.dragBoxSize_y:copy.dragBoxSize_x):-f.X);
                int v=slot.AtY(0)+(slot.Flip?f.Y+1-(f.Swap?copy.dragBoxSize_x:copy.dragBoxSize_y):-f.Y);
                int dx=f.Swap?v:u,dy=f.Swap?u:v;
                foreach(var b in copy.buildings){
                    if(GridPiece(b))continue;
                    b.index=parts.Count;
                    b.localOffset_x+=dx;b.localOffset_x2+=dx;
                    b.localOffset_y+=dy;b.localOffset_y2+=dy;
                    parts.Add(b);
                }
            }
            foreach(var b in parts){
                if(b.inputObj!=null)b.tempInputObjIdx=b.inputObj.index;
                if(b.outputObj!=null)b.tempOutputObjIdx=b.outputObj.index;
            }
            Fit=RowFit.Flush;
            GridPower(compactEnds:true,turnedBody:TurnedBody);
            var paper=FinishIds(new[]{product},false,1);
            int w=paper.dragBoxSize_x,h=paper.dragBoxSize_y;
            if((h>w || !Room(s,w,h)) && Room(s,h,w) && !plan.Slots.Any(k=>k.Face.Block.KeepAxis))TurnLine(paper);
            return paper;
        }
        internal static bool GridPiece(BlueprintBuilding b){
            return b.itemId==GameIds.TeslaTower || b.itemId==GameIds.SatelliteSubstation;
        }
    }
}
