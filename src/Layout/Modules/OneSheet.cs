using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // Put the blocks down with their own poles, then join the grids.
        internal BlueprintData MountGrids(Imposition plan,LatitudeBand band,int rows,int product,Func<bool> stop,out int clusters){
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
                    b.index=parts.Count;
                    b.localOffset_x+=dx;b.localOffset_x2+=dx;
                    b.localOffset_y+=dy;b.localOffset_y2+=dy;
                    parts.Add(b);
                }
            }
            int shift=StripShift(band,plan.Span);
            SpacePoles(band,shift);
            foreach(var b in parts){
                if(b.inputObj!=null)b.tempInputObjIdx=b.inputObj.index;
                if(b.outputObj!=null)b.tempOutputObjIdx=b.outputObj.index;
            }
            clusters=JoinGrids(band.Low+shift,band.High+shift,rows);
            return FinishIds(new[]{product},false,1);
        }
        // Where two blocks meet, their poles may stand closer than the 3.5 m
        // the game asks for. One of them goes. If it serves something that no
        // other pole reaches, it moves to a free cell from where it still does.
        void SpacePoles(LatitudeBand band,int shift){
            var poles=parts.Where(GridPiece).ToList();
            Func<BlueprintBuilding,double,double,bool> close=(p,x,y)=>{
                double e=(p.localOffset_x-x)*band.Cell((p.localOffset_y+y)*.5-shift),n=(p.localOffset_y-y)*Latitude.Row;
                return e*e+n*n<3.55*3.55;
            };
            var tight=new List<BlueprintBuilding[]>();
            for(int i=0;i<poles.Count;i++)for(int j=0;j<i;j++)
                if(close(poles[i],poles[j].localOffset_x,poles[j].localOffset_y))tight.Add(new[]{poles[i],poles[j]});
            if(tight.Count==0)return;
            // The game powers a sorter at the end where it picks up.
            var loads=parts.Where(b=>Stock.IsArm(b.itemId)||Tower(b.itemId)||b.recipeId>0||b.itemId==GameIds.SprayCoater||
                b.itemId==GameIds.Fractionator||b.itemId==Piler||b.itemId==GameIds.Dispenser).ToList();
            float wide=s.Zone==null?1:(float)(s.Zone.Widest/Latitude.Row);
            Func<BlueprintBuilding,double,double,int,bool> serves=(b,x,y,id)=>{
                double e=(b.localOffset_x-x)*wide,n=b.localOffset_y-y,reach=id==GameIds.TeslaTower?PoleReach:SatelliteReach;
                return e*e+n*n<=reach*reach;
            };
            HashSet<int> floor=null;
            foreach(var pair in tight){
                if(!poles.Contains(pair[0])||!poles.Contains(pair[1])||!close(pair[0],pair[1].localOffset_x,pair[1].localOffset_y))continue;
                var own=pair.Select(p=>loads.Where(b=>serves(b,p.localOffset_x,p.localOffset_y,p.itemId)&&
                    !poles.Any(q=>q!=p&&serves(b,q.localOffset_x,q.localOffset_y,q.itemId))).ToList()).ToArray();
                int k=own[0].Count<=own[1].Count?0:1;
                if(own[k].Count==0){poles.Remove(pair[k]);parts.Remove(pair[k]);continue;}
                if(floor==null)floor=FloorCells(parts);
                for(int turn=0;turn<2;turn++,k=1-k){
                    var p=pair[k];int px=(int)p.localOffset_x,py=(int)p.localOffset_y,best=Int32.MaxValue,bx=0,by=0;
                    if(p.itemId!=GameIds.TeslaTower)continue;
                    for(int x=px-6;x<=px+6;x++)for(int y=py-6;y<=py+6;y++){
                        int away=(x-px)*(x-px)+(y-py)*(y-py);
                        if(away>=best||floor.Contains(GridKey(x,y))||poles.Any(q=>q!=p&&close(q,x,y))||
                            own[k].Any(b=>!serves(b,x,y,p.itemId)))continue;
                        best=away;bx=x;by=y;
                    }
                    if(best==Int32.MaxValue)continue;
                    p.localOffset_x=p.localOffset_x2=bx;p.localOffset_y=p.localOffset_y2=by;
                    floor.Add(GridKey(bx,by));
                    break;
                }
            }
            for(int i=0;i<parts.Count;i++)parts[i].index=i;
        }
        // Every block brings its own poles. Neighbours mostly reach each
        // other. Where they do not, a pole in a free cell closes the gap. It
        // stays inside the band and does not make the sheet too high.
        int JoinGrids(int low,int high,int rows){
            var scale=new PowerScale(s.Zone,true,false);
            var nodes=parts.Where(GridPiece).Select(b=>new Site(scale){X=(int)b.localOffset_x,Y=(int)b.localOffset_y,Id=b.itemId}).ToList();
            HashSet<int> floor=null;
            for(int added=0;;added++){
                var rest=new List<Site>(nodes);var grids=new List<List<Site>>();
                while(rest.Count>0){
                    var grid=new List<Site>{rest[rest.Count-1]};rest.RemoveAt(rest.Count-1);
                    for(int k=0;k<grid.Count;k++)
                        for(int i=rest.Count-1;i>=0;i--)if(rest[i].Connected(grid[k])){grid.Add(rest[i]);rest.RemoveAt(i);}
                    grids.Add(grid);
                }
                if(grids.Count<=1||added>=40||!s.Unlocked(GameIds.TeslaTower))return grids.Count;
                if(floor==null)floor=FloorCells(parts);
                var small=grids.OrderBy(g=>g.Count).First();
                Site near=null,far=null;double gap=double.MaxValue;
                foreach(var u in small)foreach(var v in nodes){
                    double d=u.Distance(v);
                    if(d<gap&&!small.Contains(v)){gap=d;near=u;far=v;}
                }
                Site best=null;double least=gap;
                int from=Math.Max(low,(int)Math.Ceiling(parts.Max(b=>b.localOffset_y))-rows+1);
                int to=Math.Min(high,(int)Math.Floor(parts.Min(b=>b.localOffset_y))+rows-1);
                for(int x=near.X-16;x<=near.X+16;x++)for(int y=Math.Max(from,near.Y-16);y<=Math.Min(to,near.Y+16);y++){
                    if(floor.Contains(GridKey(x,y)))continue;
                    var c=new Site(scale){X=x,Y=y,Id=GameIds.TeslaTower};
                    double d=c.Distance(far);
                    if(d>=least||!c.Connected(near)||!c.ClearsAll(nodes))continue;
                    least=d;best=c;
                    if(c.Connected(far))least=Math.Min(least,1);
                }
                if(best==null)return grids.Count;
                nodes.Add(best);
                Piece(s.Take(new[]{GameIds.TeslaTower}),best.X,best.Y);
            }
        }
        static HashSet<int> FloorCells(IEnumerable<BlueprintBuilding> all){
            var floor=new HashSet<int>();
            foreach(var b in all){
                int x=(int)Math.Round(b.localOffset_x),y=(int)Math.Round(b.localOffset_y);
                if(Stock.IsBelt(b.itemId)){ReserveBelt(floor,b);continue;}
                if(Stock.IsArm(b.itemId)){
                    for(int k=0;k<=10;k++)floor.Add(GridKey((int)Math.Round(b.localOffset_x+(b.localOffset_x2-b.localOffset_x)*k/10),
                        (int)Math.Round(b.localOffset_y+(b.localOffset_y2-b.localOffset_y)*k/10)));
                    continue;
                }
                bool turn=TurnedBody(b);
                int px=BodyPadding(b,!turn),py=BodyPadding(b,turn);
                if(Stock.Pools[0].Contains(b.itemId))px=py=2;
                for(int i=x-px;i<=x+px;i++)for(int j=y-py;j<=y+py;j++)floor.Add(GridKey(i,j));
            }
            return floor;
        }

        // Slower than the skyline, but a small block may slip into a gap
        // between larger ones. For every row the block may start in, find the
        // first column where nothing is in its way.
        static Imposition FillGaps(Profile[] order,int width,int style,int longest,Func<bool> stop,int[] south,int[] north,int[] pitch){
            var plan=new Imposition(order.Length){Span=width,Style=style};
            var runs=new List<int>[width];
            for(int i=0;i<width;i++)runs[i]=new List<int>();
            var posts=new List<Pin>();
            int size=longest+order.Max(f=>f.Height)+2;
            var edge=new int[size+1];
            int minX=width,maxX=0,minY=Int32.MaxValue,maxY=0;
            for(int i=0;i<order.Length;i++){
                if(stop())throw new OperationCanceledException();
                var f=order[i];int w=f.Width,h=f.Height,half=south.Length/2;
                var best=new Landing{Face=f};
                double least=double.MaxValue;
                for(int x=0;x<=width-w;x++)for(int dir=0;dir<=1;dir++){
                    bool flip=dir!=0;
                    int index=f.Block.Index+(flip?half:0);
                    if(x<south[index]||x>north[index])continue;
                    Array.Clear(edge,0,edge.Length);
                    for(int k=0;k<w;k++){
                        int c=flip?w-1-k:k;
                        if(f.High[c]<=f.Low[c])continue;
                        int low=flip?h-f.High[c]:f.Low[c],high=flip?h-f.Low[c]:f.High[c];
                        var line=runs[x+k];
                        for(int j=0;j<line.Count;j+=2)Forbid(edge,line[j]-high+1,line[j+1]-low-1);
                    }
                    foreach(var p in f.Towers){
                        int cx=x+(flip?w-1-p.X:p.X),cy=flip?h-1-p.Y:p.Y;
                        foreach(var q in posts){
                            int need=pitch[p.Stellar||q.Stellar?1:0],d=Math.Abs(q.X-cx);
                            if(d>=need)continue;
                            int reach=(int)Math.Ceiling(Math.Sqrt(need*need-d*d))-1;
                            Forbid(edge,q.Y-cy-reach,q.Y-cy+reach);
                        }
                    }
                    int y=0;
                    for(int open=edge[0];open>0&&y<size;)open+=edge[++y];
                    if(y>=size)continue;
                    double score=(style%2==0?y+h:y)*1000.0+(style<2?Math.Min(x,width-w-x):x);
                    if(score>=least)continue;
                    least=score;best.X=x;best.Y=y;best.Flip=flip;
                }
                if(least==double.MaxValue)return null;
                plan.Slots[i]=best;
                for(int k=0;k<w;k++){
                    int c=best.Flip?w-1-k:k;
                    if(f.High[c]<=f.Low[c])continue;
                    runs[best.X+k].Add(best.Y+(best.Flip?h-f.High[c]:f.Low[c]));
                    runs[best.X+k].Add(best.Y+(best.Flip?h-f.Low[c]:f.High[c]));
                }
                foreach(var p in f.Towers)posts.Add(new Pin(best.AtX(p.X),best.AtY(p.Y),p.Stellar));
                minX=Math.Min(minX,best.AtX(best.Flip?f.Right:f.Left));
                maxX=Math.Max(maxX,best.AtX(best.Flip?f.Left:f.Right));
                minY=Math.Min(minY,best.AtY(best.Flip?f.Top:f.Bottom));
                maxY=Math.Max(maxY,best.AtY(best.Flip?f.Bottom:f.Top));
                if(maxY-minY>=longest)return null;
            }
            plan.Area=(maxX-minX+1)*(maxY-minY+1);
            plan.Height=order[0].Swap?maxX-minX+1:maxY-minY+1;
            return plan;
        }
        // Columns from a to b, both included.
        static void Forbid(int[] edge,int a,int b){
            if(b<0||a>b||a>=edge.Length-1)return;
            edge[Math.Max(0,a)]++;
            edge[Math.Min(edge.Length-1,b+1)]--;
        }
        // Blocks are packed into a strip across the middle of the band. A row
        // plus this shift is its place on a strip of that width.
        static int StripShift(LatitudeBand band,int width){
            return width/2-(int)Math.Floor((band.Low+band.High+1)*.5);
        }
        // All modules of a plan on one sheet along the equator. Each block
        // keeps to the rows where its own bodies and sorters really fit.
        internal static List<Imposition> CentreTries(BlockPrint[] blocks,LatitudeZone zone,LatitudeBand band,int[] from,int[] to,int rows,int longest,int moves,Func<bool> stop){
            var profiles=blocks.Select(b=>b.Faces[1]).ToArray();
            var options=new List<Imposition>();
            var orders=new Dictionary<Imposition,Profile[]>();
            int first=profiles.Max(f=>f.Width),most=Math.Max(rows,first)+4;
            // On a sheet as high as the band, the free cells around a block
            // may lie outside of it.
            if(rows>=band.Rows)most=Math.Max(most,rows+2*profiles.Max(f=>Math.Max(-f.X,f.X+f.Width-f.Block.SourcePage.dragBoxSize_y)));
            // The game wants 15 m between towers, 29 m next to an interstellar
            // one. Cells are narrowest in the outermost rows of the sheet.
            int half=from.Length/2;
            double cell=zone.Bands.Min(b=>{
                int middle=(int)Math.Floor((b.Low+b.High+1)*.5);
                return Math.Min(b.Cell(middle-rows/2),b.Cell(middle+(rows-1)/2));
            });
            var pitch=new[]{(int)Math.Ceiling(15.05/cell),(int)Math.Ceiling(29.05/cell)};
            Func<int,int[][]> range=width=>{
                var lo=new int[from.Length];var hi=new int[from.Length];
                foreach(var f in profiles){
                    int i=f.Block.Index,at=StripShift(band,width),turned=1-f.X-f.Width+f.Block.SourcePage.dragBoxSize_y-1;
                    lo[i]=from[i]+f.X+at;hi[i]=to[i]+f.X+at;
                    lo[i+half]=from[i+half]+turned+at;hi[i+half]=to[i+half]+turned+at;
                }
                return new[]{lo,hi};
            };
            // Where every first order is too long, start from some that are
            // not much longer. Moving blocks around may still shorten them.
            int limit=longest;
            Func<Profile[],int,int,Imposition> place=(order,width,style)=>{
                var limits=range(width);
                var a=StackBlocks(order,width,true,style,stop,limits[0],limits[1],pitch);
                return a!=null&&a.Height<=rows&&a.Area/a.Height<=limit?a:null;
            };
            var starts=new Profile[6][];
            for(int style=0;style<3;style++)for(int late=0;late<2;late++){
                // Blocks that must stay near the equator go first, or by size.
                int by=style,last=late;
                starts[2*style+late]=profiles.OrderBy(f=>last==0&&to[f.Block.Index]-from[f.Block.Index]<rows*.6?0:1)
                    .ThenByDescending(f=>by==0?f.Height:by==1?f.Width*f.Height:f.Width).ToArray();
            }
            for(int round=0;round<2&&options.Count==0;round++){
                if(round>0)limit=longest*5/4;
                var widths=Enumerable.Range(0,12).Select(step=>most-step*Math.Max(4,most/20)).Where(w=>w>=first).ToArray();
                var found=Workers.Map(widths.Length*6,i=>place(starts[i%6],widths[i/6],i%6/2));
                for(int i=0;i<found.Length;i++)if(found[i]!=null){options.Add(found[i]);orders[found[i]]=starts[i%6];}
            }
            // Swap or move single blocks in the best orders. A fixed seed
            // keeps the sheet the same from one run to the next.
            var random=new Random(blocks.Length*31+7);
            Action<Imposition[],int,Func<Profile[],int,int,Imposition>> improve=(seeds,count,pack)=>{
                // Draw the moves of all seeds first, in turn.
                var draws=seeds.Select(s=>Enumerable.Range(0,2*count).Select(k=>random.Next(profiles.Length)).ToArray()).ToArray();
                var better=Workers.Map(seeds.Length,n=>{
                    var found=new List<KeyValuePair<Imposition,Profile[]>>();
                    var best=seeds[n];var order=orders[best];
                    for(int k=0;k<count;k++){
                        if(stop())throw new OperationCanceledException();
                        int i=draws[n][2*k],j=draws[n][2*k+1];
                        if(i==j)continue;
                        var next=order.ToList();
                        var block=next[i];
                        if(k%2==0){next[i]=next[j];next[j]=block;}
                        else{next.RemoveAt(i);next.Insert(j,block);}
                        var trial=next.ToArray();
                        var a=pack(trial,best.Span,best.Style);
                        if(a==null||a.Cost>best.Cost)continue;
                        if(a.Cost<best.Cost)found.Add(new KeyValuePair<Imposition,Profile[]>(a,trial));
                        best=a;order=trial;
                    }
                    return found;
                });
                foreach(var found in better)foreach(var a in found){options.Add(a.Key);orders[a.Key]=a.Value;}
            };
            Func<int,Imposition[]> leaders=n=>options.OrderBy(a=>a.Cost).GroupBy(a=>a.Span*4+a.Style).Select(g=>g.First()).Take(n).ToArray();
            improve(leaders(4),moves/4,place);
            if(blocks.Length>2){
                Func<Profile[],int,int,Imposition> fill=(order,width,style)=>{
                    var limits=range(width);
                    var a=FillGaps(order,width,style,longest,stop,limits[0],limits[1],pitch);
                    return a!=null&&a.Height<=rows?a:null;
                };
                var tight=new List<Imposition>();
                var ahead=leaders(6);
                var filled=Workers.Map(ahead.Length*4,i=>fill(orders[ahead[i/4]],ahead[i/4].Span,i%4));
                for(int i=0;i<filled.Length;i++)if(filled[i]!=null){
                    tight.Add(filled[i]);options.Add(filled[i]);orders[filled[i]]=orders[ahead[i/4]];
                }
                improve(tight.OrderBy(a=>a.Cost).Take(3).ToArray(),moves/24,fill);
            }
            // Of plans on about the same land, the one that shuts in the least.
            // The cheapest differ by a block or two, so look at every width.
            var ranked=options.Where(a=>a.Area/a.Height<=longest).OrderBy(a=>a.Cost).ThenBy(a=>a.Area).ToList();
            var near=ranked.GroupBy(a=>a.Span).SelectMany(g=>g.Take(8)).ToArray();
            var shut=Workers.Map(near.Length,i=>ShutIn(near[i]));
            var cost=new Dictionary<Imposition,int>();
            for(int i=0;i<near.Length;i++)cost[near[i]]=near[i].Cost+shut[i];
            return near.OrderBy(a=>cost[a]).ThenBy(a=>a.Area).Concat(ranked.Where(a=>!cost.ContainsKey(a))).ToList();
        }
        // Wide bare ground between the blocks of a plan, open on no side.
        static int ShutIn(Imposition plan){
            int left=plan.Slots.Min(q=>q.X),low=plan.Slots.Min(q=>q.Y);
            int w=plan.Slots.Max(q=>q.X+q.Face.Width)-left,h=plan.Slots.Max(q=>q.Y+q.Face.Height)-low;
            var floor=new bool[w*h];
            foreach(var q in plan.Slots){
                var f=q.Face;
                for(int k=0;k<f.Width;k++){
                    int c=q.Flip?f.Width-1-k:k;
                    int from=q.Flip?f.Height-f.High[c]:f.Low[c],to=q.Flip?f.Height-f.Low[c]:f.High[c];
                    for(int y=from;y<to;y++)floor[(q.Y-low+y)*w+q.X-left+k]=true;
                }
            }
            return ShutYards(floor,w,h,WideYard)[1];
        }
        // The rows where a sheet may start, next to the middle of the band.
        // Empty when it does not fit at all.
        internal static bool Reach(LatitudeFit fit,LatitudeBand band,bool flip,out int from,out int to){
            int last=band.High+1-fit.Rows,middle=Math.Max(band.Low,(int)Math.Floor((band.Low+last)*.5));
            from=0;to=-1;
            for(int away=0;away<=band.Rows;away++)foreach(int row in new[]{middle-away,middle+away}){
                if(row<band.Low||row>last||!fit.At(band,row,flip))continue;
                from=to=row;
                while(from>band.Low&&fit.At(band,from-1,flip))from--;
                while(to<last&&fit.At(band,to+1,flip))to++;
                return true;
            }
            return false;
        }
    }
    public sealed partial class ChainSheets {
        // A sheet that holds a whole factory is far above the size of a page
        // that the planner draws by itself.
        internal static int SheetBudget(Stock stock){
            return stock.Limit>0?Math.Min(LayoutLimits.SheetParts,stock.Limit):LayoutLimits.SheetParts;
        }
        internal static LatitudeZone SheetZone(Stock stock){
            return stock.Zone??FactoryCompass.Latitude.Zones(FactoryCompass.Latitude.Stock)[0];
        }
        static int SheetRows(LatitudeZone zone,Stock stock){
            int rows=Math.Min(156,zone.Rows);
            return stock.SiteHeight>0?Math.Min(rows,stock.SiteHeight):rows;
        }
        static int SheetColumns(LatitudeZone zone,Stock stock){
            int columns=Math.Min(950,zone.Bands.Min(b=>b.Around)-10);
            return stock.SiteWidth>0?Math.Min(columns,stock.SiteWidth):columns;
        }
        internal static double SheetRoom(Stock stock){
            var zone=SheetZone(stock);
            return (double)SheetRows(zone,stock)*SheetColumns(zone,stock);
        }
        // Set all pages of a split plan side by side. A blueprint limit of the
        // player or a short way round the planet may still ask for several
        // sheets, then as few as possible.
        internal ChainSheets JoinSheets(Stock stock,int product,Func<bool> stop){
            var source=Grouped?LogicalPages:this;
            if(!Modular||BeltCopies||Level.Count<2||source==null||source.Grouped||source.BeltCopies||
                source.moduleChecks.Sum(m=>m.Copies)!=source.Level.Count)return this;
            var pages=source.Layouts.Pages;
            int cap=SheetBudget(stock);
            Layout.BlockPrint[] blocks;
            try{blocks=pages.Select((b,i)=>Print(b,i,stock,0)).ToArray();}
            catch(InvalidDataException){return this;}
            var zone=SheetZone(stock);
            double room=(double)SheetRows(zone,stock)*SheetColumns(zone,stock);
            int fewest=Math.Max((source.Parts+cap-1)/cap,(int)Math.Ceiling(blocks.Sum(b=>(double)b.Area)/room));
            if(blocks.Any(b=>b.Parts>cap)||fewest>=40)return this;
            List<List<Layout.BlockPrint>> groups=null;List<BlueprintData> prints=null;
            int tries=0;
            for(int sheets=fewest;prints==null&&sheets<Level.Count;sheets++){
                groups=InOrder(blocks,sheets,cap,room);
                // A few more sheets help when one of them was too full. After
                // that some modules do not go together, so join the others.
                if(groups!=null)prints=source.PrintSheets(groups,stock,product,++tries>5,stop);
            }
            if(prints==null||prints.Count>=Level.Count)return this;
            var next=source.GroupedCopy();
            var offsets=new int[pages.Count];
            for(int i=1;i<offsets.Length;i++)offsets[i]=offsets[i-1]+pages[i-1].buildings.Length;
            int first=0,target=0;
            for(int k=0;k<groups.Count;k++){
                var order=groups[k].Select(b=>b.Index).ToArray();
                next.AddPlacement(0,order.Length,prints[k],ref first,ref target,order,offsets,true);
            }
            next.stitchedRegions=source;
            next.DescribePlacements();
            // The way back leads to the pages before any of them were merged.
            if(source.ModulesBeforePlacement!=null)next.ModulesBeforePlacement=source.ModulesBeforePlacement;
            next.PageEquipment=source.PageEquipment;
            next.Missing=next.Layouts.Short=stock.InGame?
                next.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-stock.Bag(p.Key))):0;
            next.EstimateSite(0,0);
            return next;
        }
        // A sheet for each set of modules. A set that has none is halved, or
        // there is no result at all.
        List<BlueprintData> PrintSheets(List<List<Layout.BlockPrint>> groups,Stock stock,int product,bool halve,Func<bool> stop){
            var prints=new List<BlueprintData>();
            while(prints.Count<groups.Count){
                var set=groups[prints.Count].ToArray();
                // A module on its own stays the way it was planned.
                var sheet=set.Length==1?RoundTripModule(Layouts.Pages[set[0].Index],false,stock.Inlets):
                    stock.Closed&&moduleChecks.Count()==1?CopiesSheet(set,stock,product,stop):JoinedSheet(set,stock,product,stop);
                if(sheet==null){
                    if(!halve)return null;
                    int half=(set.Length+1)/2;
                    groups[prints.Count]=set.Take(half).ToList();
                    groups.Insert(prints.Count+1,set.Skip(half).ToList());
                    continue;
                }
                if(set.Length>1){
                    sheet.shortDesc="联合产线 "+stock.Name(product);
                    sheet.desc=(HasMixedPorts&&InletPolicy.Ports(sheet).Any(p=>p.Value!=InletKind.Station)?PortNote(stock):"")+
                        Layout.FactoryHint(sheet,stock);
                    if(sheet.desc.Length>185)sheet.desc=sheet.desc.Substring(0,184)+"…";
                }
                prints.Add(sheet);
            }
            return prints;
        }
        // Pages follow each other in supply order. Keep it over the sheets, so
        // that every sheet can run on the ones built before it, and fill all
        // of them about as far.
        static List<List<Layout.BlockPrint>> InOrder(Layout.BlockPrint[] blocks,int sheets,int cap,double room){
            Func<int,List<List<Layout.BlockPrint>>> fill=limit=>{
                var groups=new List<List<Layout.BlockPrint>>();int used=0;double ground=0;
                foreach(var b in blocks){
                    if(groups.Count==0||used+b.Parts>limit||ground+b.Area>room*limit/cap){
                        groups.Add(new List<Layout.BlockPrint>());used=0;ground=0;
                    }
                    groups[groups.Count-1].Add(b);used+=b.Parts;ground+=b.Area;
                }
                return groups;
            };
            int lo=blocks.Max(b=>b.Parts),hi=cap;
            if(lo>cap||fill(hi).Count>sheets)return null;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(fill(mid).Count<=sheets)hi=mid;else lo=mid+1;
            }
            return fill(hi);
        }
        // Copies of one long line only make a longer strip when all of them lie
        // the same way. Some or all of them may stand across it instead, so try
        // a few shares and keep the sheet with the best land and shape.
        BlueprintData CopiesSheet(Layout.BlockPrint[] set,Stock stock,int product,Func<bool> stop){
            var zone=SheetZone(stock);
            var across=set.Select(b=>b.Turned()).ToArray();
            int n=set.Length,most=LatitudeFit.Fits(across[0].SourcePage,zone)?n:0,step=(n+5)/6;
            BlueprintData best=null;int cost=0;
            for(int turned=0;turned<=most;turned=turned<most?Math.Min(most,turned+step):most+1){
                var sheet=JoinedSheet(set.Select((b,i)=>i<turned?across[i]:b).ToArray(),stock,product,stop);
                if(sheet==null)continue;
                int land=Layout.Outline(sheet.dragBoxSize_x,sheet.dragBoxSize_y);
                if(best==null||land<cost){best=sheet;cost=land;}
            }
            return best;
        }
        // Towers that stand close go north and south of each other. Not when
        // the turned module would be too high for its zone.
        static Layout.BlockPrint Print(BlueprintData page,int index,Stock stock,int spare){
            var b=new Layout.BlockPrint(page,index,true,spare);
            return b.SourcePage==page||LatitudeFit.Fits(b.SourcePage,SheetZone(stock))?b:
                new Layout.BlockPrint(page,index,true,spare,false);
        }
        // The rows of a band where each block may start, upright or on its
        // head. The second half of the lists is for blocks on their head.
        sealed class RowRanges {internal LatitudeBand Band;internal int[] From,To;}
        BlueprintData JoinedSheet(Layout.BlockPrint[] blocks,Stock stock,int product,Func<bool> stop){
            var zone=SheetZone(stock);
            int half=blocks.Max(b=>b.Index)+1,n=blocks.Length;
            int rows=SheetRows(zone,stock),longest=SheetColumns(zone,stock);
            var ranges=zone.Bands.Select(b=>new RowRanges{Band=b,From=new int[2*half],To=new int[2*half]}).ToList();
            foreach(var b in blocks){
                var fit=new LatitudeFit(b.SourcePage,false,zone.Segments);
                foreach(var r in ranges){
                    bool up=Layout.Reach(fit,r.Band,false,out r.From[b.Index],out r.To[b.Index]);
                    bool down=Layout.Reach(fit,r.Band,true,out r.From[b.Index+half],out r.To[b.Index+half]);
                    if(!up&&!down)return null;
                }
            }
            // The sheet has to fit in the middle of every band, whichever way
            // up it stands. Counted from the edge of the band, keep each block
            // to the rows that are good in all of these places. Some blocks
            // only fit near the middle, so they need to stand side by side.
            // Both ways up are the same thing on the band over the equator.
            if(!zone.Middle){
                var all=new RowRanges{Band=ranges[0].Band,From=new int[2*half],To=new int[2*half]};
                foreach(var b in blocks)for(int way=0;way<2;way++){
                    int here=b.Index+way*half,there=b.Index+(1-way)*half;
                    int free=zone.Rows-b.SourcePage.dragBoxSize_y,from=0,to=free;
                    foreach(var r in ranges){
                        int low=r.Band.Low;
                        from=Math.Max(from,Math.Max(r.From[here]-low,free-r.To[there]+low));
                        to=Math.Min(to,Math.Min(r.To[here]-low,free-r.From[there]+low));
                    }
                    all.From[here]=all.Band.Low+from;all.To[here]=all.Band.Low+to;
                }
                ranges=new List<RowRanges>{all};
            }
            // Near the equator tall joined sheets can be squeezed between
            // two separately valid modules. Keep the modules three rows
            // inside their reach (rounding, trimming and a manual offset).
            // Retry the full ranges before adding space between modules.
            RowRanges inset=null;
            if(zone.Middle){
                var r=ranges[0];
                inset=new RowRanges{Band=r.Band,From=(int[])r.From.Clone(),To=(int[])r.To.Clone()};
                foreach(var b in blocks)for(int way=0;way<2;way++){
                    int k=b.Index+way*half;
                    int keep=Math.Min(3,(r.To[k]-r.From[k])/2);
                    if(keep<1)continue;
                    inset.From[k]+=keep;inset.To[k]-=keep;
                }
            }
            BlueprintData centred=null;
            int centredTrials=0;
            int moves=Math.Max(200,Math.Min(60*n*n,40000/n));
            // Far from the equator the cells are narrow. Where no plan fits,
            // leave one more column between the modules.
            // Try a one-row buffer before filling the ring. A very tall
            // module or a full sheet can still use every available row.
            bool buffer=!zone.Middle&&rows==zone.Rows&&blocks.All(b=>b.SourcePage.dragBoxSize_y<=rows-2)
                &&blocks.Sum(b=>(double)b.Area)<=(rows-2)*longest;
            // A checked sheet, and whether it leaves a margin.
            Func<Layout.Imposition,RowRanges,KeyValuePair<BlueprintData,bool>> mount=(plan,r)=>{
                var none=new KeyValuePair<BlueprintData,bool>(null,false);
                if(stop())throw new OperationCanceledException();
                try{
                    int groups;
                    var page=new Layout(stock.Fresh()).MountGrids(plan,r.Band,rows,product,stop,out groups);
                    if(groups>1||page.buildings.Length>SheetBudget(stock)||page.dragBoxSize_y>rows)return none;
                    // The way between two modules is known only now.
                    TowerTrips.Fit(page.buildings,stock.Facilities);
                    var sheet=RoundTripModule(page,false,stock.Inlets);
                    var finalFit=new LatitudeFit(sheet,false,zone.Segments);
                    if(!finalFit.Fits(zone)||HasMixedPorts&&!InletPolicy.Reachable(sheet))return none;
                    return new KeyValuePair<BlueprintData,bool>(sheet,finalFit.HasMargin(zone));
                }catch(InvalidDataException){return none;}
                 catch(InvalidOperationException){return none;}
            };
            for(int pass=buffer||inset!=null?-1:0;pass<2;pass++){
                int spare=Math.Max(0,pass),height=pass<0&&buffer?rows-2:rows;
                var search=pass<0&&inset!=null?new List<RowRanges>{inset}:ranges;
                var set=spare==0?blocks:blocks.Select(b=>new Layout.BlockPrint(b.SourcePage,b.Index,true,spare,false)).ToArray();
                foreach(var r in search){
                    var plans=Layout.CentreTries(set,zone,r.Band,r.From,r.To,height,longest,moves,stop).Take(16).ToArray();
                    // The first one is mostly good. Only then look at several.
                    for(int done=0,many=1;done<plans.Length;done+=many,many=Workers.Helpers+1){
                        int from=done;
                        foreach(var one in Workers.Map(Math.Min(many,plans.Length-done),i=>mount(plans[from+i],r))){
                            if(one.Key==null)continue;
                            if(one.Value)return one.Key;
                            if(centred==null)centred=one.Key;
                            if(++centredTrials>=4)return centred;
                        }
                    }
                }
            }
            return centred;
        }
    }
}
