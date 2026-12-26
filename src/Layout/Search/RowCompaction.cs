using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass
{
    internal enum RowFit { Original, Slide, ShortDock, Flush, OneLane, NarrowGaps, ShorterRows }

    public sealed partial class ChainSheets
    {
        internal bool ClosedRows { get; private set; }

        IEnumerable<RowFit> RowFits(Stock stock)
        {
            yield return RowFit.Slide;
            if (Docks>0 && !stock.ShortDock && !stock.WestBank) yield return RowFit.ShortDock;
            if (shelfMode==0 || Area<500) yield break;
            yield return RowFit.Flush;
            yield return RowFit.OneLane;
            if (Docks>0 || Parts>4800) yield break;
            if (Coaters!=0 || shelfMode<5 || tight || stock.KeepOrder) yield break;
            yield return RowFit.NarrowGaps;
            yield return RowFit.ShorterRows;
        }

        // Replay only the selected template. Never write into the preview,
        // its bill, or the layouts already held by the recipe cache.
        internal ChainSheets CloseRowGaps(AutoPlan model, Stock equipment, Func<bool> stop, ref int forecasts)
        {
            if (!replay || !Single || Modular || SpecialLine || Planar || IntegratedMall ||
                equipment.KeepLanes || equipment.PreferHistory ||
                model.Stock.RowPolicy!=0 || model.Stock.RowSpan!=0 || !AutoPlan.Verified(this)) return this;
            // For a short production chain the station approaches can be
            // longer than the entire machine row. Keep these pages eligible.
            if (Docks==0 && Area<80) return this;
            if (stop()) throw new OperationCanceledException();
            var stock=ReplayStock(equipment);
            var old=Layouts.Pages[0];
            var leads=Layout.Approaches(old);
            var choices=new List<ChainSheets>();
            foreach(var fit in RowFits(stock))
            {
                if(stop())throw new OperationCanceledException();
                try
                {
                    var trial=stock.Fresh();
                    if(fit==RowFit.ShortDock)trial.ShortDock=true;
                    // Same aspect family, but use the regular shelf gaps
                    // and re-evaluate short blocks at the ends of rows.
                    if(fit==RowFit.NarrowGaps) trial.Shelves=shelfMode%3==2 ? 2 : 3+shelfMode%3;
                    var next=AssembleOne(model.Chain,trial,false,compactGrid,null,denseGrid,null,routePass,
                        maxParts:Parts,fit:fit);
                    var bp=next.Layouts.Pages[0];
                    if (next.Area>=Area || bp.dragBoxSize_x>old.dragBoxSize_x || bp.dragBoxSize_y>old.dragBoxSize_y ||
                        !FitsPage(bp,equipment) || !DominantLayout(next) || next.Coaters!=Coaters ||
                        !Layout.Approaches(bp).Fits(leads) || next.Docks!=Docks ||
                        Docks>0 && (!SamePortLoads(old,bp) || next.Facilities.Warnings>Facilities.Warnings ||
                            Layout.CompactTowers(bp) && !Layout.CompactTowers(old))) continue;
                    if ((Docks>0 || Parts>4800 || model.Chain.Stages<3 || Area<200) &&
                        (BeltBends(bp)>BeltBends(old) || !Layout.AccessibleEnds(bp))) continue;
                    choices.Add(next);
                }
                catch (InvalidOperationException) {}
                catch (InvalidDataException) {}
            }
            int budget=2;
            var winner=TryPolish(choices,model.Chain,equipment,stop,false,model,ref forecasts,ref budget);
            if(winner!=this){
                // Preserve measured headroom as well as the requested rate
                // on the newly admitted short, large and station layouts.
                if((Docks>0 || Parts>4800 || model.Chain.Stages<3 || Area<200) &&
                    PlantBalance.At(winner.Trial.Rate,model.Product)+1e-6<
                    PlantBalance.At(Trial.Rate,model.Product))return this;
                winner.ClosedRows=true;
            }
            return winner;
        }
    }

    internal sealed partial class Layout
    {
        internal RowFit Fit;

        // Station demand, supply, reserved warper slots and their belt
        // multiplicities must survive a change of corridor or row pitch.
        internal static bool SameStationService(BlueprintData old,BlueprintData next)
        {
            var a=old.buildings.Where(b=>Tower(b.itemId)).ToArray();
            var bset=next.buildings.Where(b=>Tower(b.itemId)).ToArray();
            if(a.Length!=bset.Length)return false;
            for(int i=0;i<a.Length;i++)
                if(a[i].itemId!=bset[i].itemId ||
                    !a[i].parameters.SequenceEqual(bset[i].parameters))return false;
            return true;
        }

        // After block moves, the original tallest machine may have left
        // the row. Keep a skyline for each column and align the centres
        // of blocks on a row, allowing adjacent rows to interlock.
        void ReflowShelves(int border)
        {
            int aisle=Fit==RowFit.Flush ? 0 : 1;
            var depth=new int[boardWidth];
            foreach(var panel in racks)
            foreach(var rack in panel)
            {
                int center=0;
                foreach(var b in rack.Order)
                    for(int x=b.X;x<b.X+b.Width;x++)
                        center=Math.Max(center,depth[x]+b.Top);
                foreach(var b in rack.Order)
                {
                    b.Y=-center;
                    for(int x=b.X;x<b.X+b.Width;x++)
                        depth[x]=center+b.Bottom+1+aisle;
                }
            }
            boardTop=Math.Max(depth.Max()-aisle+2*border,2*coatCount+3);
            foreach(var panel in racks)
            foreach(var rack in panel)
            foreach(var b in rack.Order)b.Y+=boardTop-1-border;
        }

        // Work on the unit grid before stretching and power placement. Local
        // shifts let a short row close a gap even when a bend in a different
        // column prevents ContractAxis from deleting the whole strip.
        void CompactRows()
        {
            // Preserve the existing free-belt shelf comparison for splitter
            // pages. Moving the junctions during that comparison could pick
            // a smaller page with a larger bill than its previous winner.
            if(one.Docks==0 && MaxParts<=4800 && parts.Any(b=>Junction(b.itemId)))return;
            if (parts.Any(b=>!Stock.IsArm(b.itemId) && !Tower(b.itemId) && !Junction(b.itemId) &&
                !(Stock.IsBelt(b.itemId) && (Socket(b.inputObj)||Socket(b.outputObj))) &&
                (b.localOffset_x!=(int)b.localOffset_x || b.localOffset_y!=(int)b.localOffset_y ||
                 !Stock.IsBelt(b.itemId) && b.recipeId==0 && b.itemId!=GameIds.SprayCoater)))
                return;
            CompactTracks(false);
            CompactTracks(true);
        }

        static bool Socket(BlueprintBuilding b)
        {
            return b!=null && (Tower(b.itemId)||Junction(b.itemId));
        }

        // Each edge bounds the relative movement of two objects. For example,
        // a 3-cell gap permits the far object to move 3 cells more than the
        // near one. Two zero bounds make a rigid connection.
        struct ShiftLimit
        {
            internal int Target, Slack;
        }

        sealed class TrackSpace
        {
            readonly List<ShiftLimit>[] links;
            readonly int[] shift;
            readonly int[,] owner;
            readonly int low, left;
            internal readonly bool[] Fixed;
            // The first ones are whole blocks. They keep an aisle between them.
            internal int Bodies;
            internal TrackSpace(int count,int min,int max,int lo,int hi)
            {
                low=min; left=lo;
                owner=new int[max-min+1,hi-lo+1];
                Fixed=new bool[count];
                links=new List<ShiftLimit>[count+1];
                shift=new int[count+1];
                for(int i=0;i<=count;i++)
                {
                    links[i]=new List<ShiftLimit>();
                    shift[i]=max-min;
                }
            }

            internal void Limit(int from,int to,int slack)
            {
                links[from].Add(new ShiftLimit{Target=to,Slack=slack});
            }

            // A tip on either boundary must stay on that boundary. Limit
            // every local shift to the actual movement of the far edge.
            internal void Bounds(int i,int fromLow,int fromHigh)
            {
                shift[i]=Math.Min(shift[i],fromLow);
                Limit(i,Fixed.Length,fromHigh);
                Limit(Fixed.Length,i,0);
            }

            internal void Bind(int a,int b)
            {
                if(a==b)return;
                Limit(a,b,0);
                Limit(b,a,0);
            }

            internal void Cover(int i,int a,int b,int c,int d)
            {
                shift[i]=Math.Min(shift[i],a-low);
                for(int x=a-low;x<=b-low;x++)
                for(int y=c-left;y<=d-left;y++)
                {
                    int other=owner[x,y]-1;
                    if(other>=0 && other!=i)
                    {
                        // Keep crossings at different elevations together.
                        Bind(i,other);
                        Fixed[i]=Fixed[other]=true;
                    }
                    else owner[x,y]=i+1;
                }
            }

            internal int[] Solve(int[] collapse)
            {
                // Scan each projected track in order. Only a plain belt
                // interior may coincide with its own preceding neighbour.
                for(int y=0;y<owner.GetLength(1);y++)
                {
                    int prev=-1, at=-1;
                    for(int x=0;x<owner.GetLength(0);x++)
                    {
                        int i=owner[x,y]-1;
                        if(i<0)continue;
                        if(prev>=0 && prev!=i && collapse[i]!=prev)
                            Limit(prev,i,Math.Max(0,x-at-(prev<Bodies && i<Bodies?2:1)));
                        prev=i; at=x;
                    }
                }
                // Shortest distances from the lower edge give the largest
                // simultaneous translations satisfying all the bounds.
                var active=new Queue<int>();
                var queued=new bool[links.Length];
                for(int i=0;i<links.Length;i++){active.Enqueue(i);queued[i]=true;}
                while(active.Count>0)
                {
                    int i=active.Dequeue();
                    queued[i]=false;
                    foreach(var edge in links[i])
                    {
                        int j=edge.Target, cap=shift[i]+edge.Slack;
                        if(shift[j]<=cap)continue;
                        shift[j]=cap;
                        if(!queued[j]){active.Enqueue(j);queued[j]=true;}
                    }
                }
                return shift;
            }
        }

        void CompactTracks(bool horizontal)
        {
            // Project fractional station and splitter sockets to their
            // nearest track only for collision checks. Their exact offsets
            // move with the parent and are never rounded in the blueprint.
            Func<BlueprintBuilding,int> axis=b=>TrackCoordinate(b,horizontal);
            Func<BlueprintBuilding,int> lane=b=>TrackCoordinate(b,!horizontal);
            // Allow for body overhang at the edge of the blueprint.
            int min=parts.Min(axis),max=parts.Max(axis);
            // Only a repeated machine row needs its full longitudinal pitch.
            // Isolated machines can interlock with adjacent tracks, and levels
            // in the same stack must not count as neighbouring columns.
            int overhang=6;
            int[] margins=null;
            if(horizontal&&s.Zone!=null&&!s.Zone.Middle){
                margins=new int[parts.Count];
                foreach(var row in parts.Where(b=>b.recipeId>0).GroupBy(b=>new{b.itemId,b.localOffset_y})){
                    float start=row.First().localOffset_x;
                    if(!row.Any(b=>b.localOffset_x!=start))continue;
                    foreach(var b in row){
                        margins[b.index]=ColumnPadding(b,0);
                        overhang=Math.Max(overhang,margins[b.index]);
                    }
                }
            }
            var grid=new TrackSpace(parts.Count,min-overhang,max+overhang,
                parts.Min(lane)-6,parts.Max(lane)+6);
            var previous=new BlueprintBuilding[parts.Count];
            var collapse=new int[parts.Count];
            var towers=new List<BlueprintBuilding>();
            foreach(var b in parts)
            {
                int i=b.index;
                collapse[i]=-1;
                if(!Stock.IsArm(b.itemId))grid.Bounds(i,axis(b)-min,max-axis(b));
                if(Stock.IsArm(b.itemId))
                {
                    grid.Bind(i,b.inputObj.index);
                    grid.Bind(i,b.outputObj.index);
                    int a=(int)Math.Round(horizontal?b.localOffset_x:b.localOffset_y);
                    int c=(int)Math.Round(horizontal?b.localOffset_x2:b.localOffset_y2);
                    int u=(int)Math.Round(horizontal?b.localOffset_y:b.localOffset_x);
                    int v=(int)Math.Round(horizontal?b.localOffset_y2:b.localOffset_x2);
                    grid.Cover(i,Math.Min(a,c),Math.Max(a,c),Math.Min(u,v),Math.Max(u,v));
                    grid.Fixed[b.inputObj.index]=grid.Fixed[b.outputObj.index]=true;
                }
                else if(Stock.IsBelt(b.itemId))
                {
                    grid.Cover(i,axis(b),axis(b),lane(b),lane(b));
                    if(Socket(b.inputObj)){grid.Bind(i,b.inputObj.index);grid.Fixed[i]=true;}
                    if(Socket(b.outputObj)){grid.Bind(i,b.outputObj.index);grid.Fixed[i]=true;}
                    if(b.outputObj!=null)
                    {
                        int j=b.outputObj.index;
                        if(previous[j]!=null)grid.Fixed[j]=true;
                        previous[j]=b;
                    }
                }
                else
                {
                    // Preserve the native pitch of assemblers (four) and
                    // of larger machines. Smelters alone can abut at three.
                    int w=FixedPadding(b,horizontal),h=FixedPadding(b,!horizontal);
                    if(margins!=null)w=Math.Max(w,margins[i]);
                    grid.Cover(i,axis(b)-w,axis(b)+w,lane(b)-h,lane(b)+h);
                    if(Tower(b.itemId))towers.Add(b);
                }
            }
            // Preserve the original latitude class along both axes, even
            // for towers in different rows with no shared projected track.
            towers.Sort((a,b)=>axis(a).CompareTo(axis(b)));
            for(int n=1;n<towers.Count;n++){
                var a=towers[n-1];var b=towers[n];
                int pitch=TowerPitch(s.Dock==2,true);
                grid.Limit(a.index,b.index,Math.Max(0,axis(b)-axis(a)-pitch));
            }

            foreach(var p in parts)
            {
                if(!Stock.IsBelt(p.itemId) || p.outputObj==null)continue;
                var q=p.outputObj;
                var a=axis(p)<axis(q)?p:q;
                var b=a==p?q:p;
                var prior=previous[b.index];
                var next=b.outputObj;
                if(!grid.Fixed[b.index] && !grid.Fixed[a.index] && b.inputObj==null &&
                    b.parameters.Length==0 && prior!=null && next!=null &&
                    prior.itemId==b.itemId && next.itemId==b.itemId &&
                    prior.localOffset_z==b.localOffset_z && next.localOffset_z==b.localOffset_z &&
                    lane(prior)==lane(b) && lane(next)==lane(b) &&
                    axis(b)==axis(a)+1 && axis(next)-axis(b)==axis(b)-axis(prior))
                {
                    collapse[b.index]=a.index;
                    grid.Limit(a.index,b.index,1);
                    grid.Limit(b.index,a.index,0);
                }
                else grid.Bind(p.index,q.index);
            }

            var shift=grid.Solve(collapse);
            var removed=new bool[parts.Count];
            foreach(var b in parts)
            {
                int i=b.index, by=shift[i];
                if(collapse[i]>=0 && by>shift[collapse[i]])removed[i]=true;
                else if(horizontal){b.localOffset_x-=by;b.localOffset_x2-=by;}
                else {b.localOffset_y-=by;b.localOffset_y2-=by;}
            }
            if(!removed.Contains(true))return;
            foreach(var b in parts)
            {
                if(removed[b.index] || !Stock.IsBelt(b.itemId))continue;
                while(b.outputObj!=null && removed[b.outputObj.index])b.outputObj=b.outputObj.outputObj;
            }
            RemoveBeltCells(removed);
        }

        static int TrackCoordinate(BlueprintBuilding b,bool horizontal)
        {
            float x=horizontal?b.localOffset_x:b.localOffset_y;
            return Stock.IsArm(b.itemId)?(int)x:(int)Math.Round(x);
        }
    }
}
