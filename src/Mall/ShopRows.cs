using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    public sealed partial class ChainSheets {
        internal bool BetterShopEnvelope(ChainSheets next,Stock setup){
            var old=Layouts.Pages[0];
            var page=next.Layouts.Pages[0];
            // Guard newly combined stations and over-limit rescues. The
            // existing one-sheet pass only tightens the same footprint,
            // including the short service aisles beside a single tower.
            if(next.TowerIn && (next.Docks<Docks || !FitsPage(old,setup)) &&
               !Layout.NoLargeYard(page))return false;
            if(next.Area>=Area||page.dragBoxSize_x>old.dragBoxSize_x||page.dragBoxSize_y>old.dragBoxSize_y||
               !FitsPage(page,setup)||!DominantLayout(next)||next.Couriers>Couriers||
               next.Layouts.Bill.Any(p=>!Layouts.Bill.ContainsKey(p.Key)||Layouts.Bill[p.Key]<p.Value)||
               next.Shelf.Count!=Shelf.Count||Shelf.Any(p=>!next.Shelf.ContainsKey(p.Key)||next.Shelf[p.Key]!=p.Value))return false;
            var a=Layouts.Strips.Single();var b=next.Layouts.Strips.Single();
            if(!a.Feeds.SequenceEqual(b.Feeds)||!a.InletQuantities.SequenceEqual(b.InletQuantities)||
                Units.Any(p=>!next.Units.ContainsKey(p.Key)||next.Units[p.Key].Count!=p.Value.Count))return false;
            var copy=RoundTripModule(page,true);
            if(!TowerIn&&!Bots&&(!Layout.AccessibleEnds(copy)||!Layout.Approaches(copy).Fits(Layout.Approaches(old))))return false;
            next.Layouts.Pages[0]=copy;
            return true;
        }
        // Re-use exactly the belt and sorter grades available for this paste.
        // Construction order would otherwise spend scarce fast sorters on
        // low-volume product boxes before reaching the busiest input relays.
        void EquipShop(SupplyChain plan,Stock s){
            if(!s.InGame||s.Tier!=0)return;
            var parts=Layouts.Pages[0].buildings;
            var arms=parts.Where(b=>Stock.Arms.Contains(b.itemId)).ToList();
            var belts=parts.Where(b=>Stock.Belts.Contains(b.itemId)).ToList();
            bool mixedArms=arms.Select(a=>a.itemId).Distinct().Count()>1;
            bool mixedBelts=belts.Select(a=>a.itemId).Distinct().Count()>1;
            if(!mixedArms&&!mixedBelts)return;
            var byRecipe=plan.Steps.GroupBy(n=>n.Recipe.Id).ToDictionary(g=>g.Key,g=>g.First());
            var loads=new Dictionary<int,double>();
            foreach(var a in arms){
                Need n;
                if(byRecipe.TryGetValue(a.outputObj.recipeId,out n)){
                    int i=Array.IndexOf(n.Recipe.In,(int)a.filterId);
                    if(i>=0)loads[a.index]=Capacity[n.Id]*n.Recipe.Qty[i]/
                        (Units[n.Id].Count*n.Gain*n.Recipe.Amount(n.Id));
                }else if(byRecipe.TryGetValue(a.inputObj.recipeId,out n)){
                    loads[a.index]=Capacity[n.Id]/Units[n.Id].Count;
                }
            }
            var prev=new HashSet<int>(belts.Where(b=>b.outputObj!=null).Select(b=>b.outputObj.index));
            var paths=new List<List<BlueprintBuilding>>();
            var exit=new Dictionary<int,int>();
            foreach(var head in belts.Where(b=>!prev.Contains(b.index))){
                var path=new List<BlueprintBuilding>();
                for(var b=head;b!=null&&Stock.Belts.Contains(b.itemId)&&!exit.ContainsKey(b.index);b=b.outputObj){
                    exit.Add(b.index,paths.Count);path.Add(b);
                }
                paths.Add(path);
            }
            if(exit.Count!=belts.Count)return;
            var taps=arms.Where(a=>exit.ContainsKey(a.inputObj.index)).ToLookup(a=>exit[a.inputObj.index]);
            // Propagate full-speed demand back along each short sorter relay.
            for(int pass=0;pass<paths.Count;pass++){
                bool progress=false;
                foreach(var a in arms){
                    int path;
                    if(loads.ContainsKey(a.index)||!exit.TryGetValue(a.outputObj.index,out path))continue;
                    if(!taps[path].Any()||taps[path].Any(t=>!loads.ContainsKey(t.index)))continue;
                    loads[a.index]=taps[path].Sum(t=>loads[t.index]);progress=true;
                }
                if(!progress)break;
            }
            if(mixedArms){
                var priority=arms.OrderByDescending(a=>PlantBalance.At(loads,a.index)/
                    ArmTransport.Rate(s,GameIds.SorterI,ArmTransport.Span(a))).ToList();
                var grades=arms.OrderByDescending(a=>ArmTransport.Rate(s,a.itemId,1)).Select(a=>a.itemId).ToArray();
                for(int i=0;i<priority.Count;i++){
                    priority[i].itemId=grades[i];priority[i].modelIndex=(short)s.Model(grades[i]);
                }
            }
            if(mixedBelts){
                var priority=paths.OrderByDescending(path=>taps[exit[path[0].index]].Sum(a=>PlantBalance.At(loads,a.index)))
                    .ThenByDescending(path=>path.Count).SelectMany(path=>path).ToList();
                var grades=belts.OrderByDescending(b=>ArmTransport.Belt(b.itemId)).Select(b=>b.itemId).ToArray();
                for(int i=0;i<priority.Count;i++){
                    priority[i].itemId=grades[i];priority[i].modelIndex=(short)s.Model(grades[i]);
                }
            }
        }
    }
    internal sealed partial class Layout {
        // Distances are in equatorial grid cells. Lanes run left to right.
        // A free cross row after every pair of belts lets a sorter relay a
        // distant ingredient without a sushi belt, splitter or second inlet.
        sealed class ShopCell {
            internal Need Item;
            internal Request Job;
            internal int Side,X;
            internal BlueprintBuilding Unit;
            internal bool East,West;
            // Nothing stands here, so that the next one stays on its side.
            internal bool Empty;
            internal bool Chemical {get{return Item.Kind==3&&!Empty;}}
            internal List<ShopTap> Ports=new List<ShopTap>();
        }
        sealed class ShopTap {
            internal ShopCell Cell;
            internal int Id,Offset;
            internal int Weight=1;
            internal List<int> Relays;
            internal bool Supply;
            internal int X {get{return Cell.X+Offset;}}
        }
        sealed class ShopLane {
            internal int Id,Y;
            internal bool West;
            internal List<ShopTap> Ports=new List<ShopTap>();
            internal bool Import {get{return !Ports.Any(t=>t.Supply);}}
            internal int First {get{return Import?-1:Ports.Min(t=>t.Cell.X);}}
            internal int Last {get{return Ports.Max(t=>t.Cell.X);}}
        }
        static int Match(Need a,Need b){
            if(b==null)return 0;
            return a.Recipe.In.Intersect(b.Recipe.In).Count()*4+(a.Recipe.In.Contains(b.Id)?3:0);
        }
        // Place upstream workshops first, then pair similar end products.
        // No consumer may precede the last producer feeding its trunk.
        List<ShopCell> ShopCells(ShopBlock block){
            var cells=new List<ShopCell>();
            double twoTiles=s.RecipeIds.Count==0?double.MaxValue:ArmTransport.Rate(s,s.Fresh().Take(Stock.Arms),2);
            var pending=block.Steps.ToList();
            var prior=new Need[2];
            while(pending.Count>0){
                int side=cells.Count%2;
                var ready=pending.Where(n=>!pending.Any(p=>n.Recipe.In.Contains(p.Id)));
                var next=ready.OrderBy(n=>n.IsFinal&&n.Input<1e-7?1:0)
                    .ThenByDescending(n=>Match(n,prior[side])*2+Match(n,prior[1-side]))
                    .ThenByDescending(n=>n.Level).ThenBy(n=>n.Id).First();
                // A chosen recipe can turn a light input into the busiest one.
                // Favor the near lane when a two-tile sorter would throttle it.
                var jobs=block.Jobs(next);
                double cycles=s.RecipeIds.ContainsKey(next.Id)?
                    next.Rate*block.Share(next.Id)/(jobs.Count*next.Gain*next.Recipe.Amount(next.Id)):0;
                foreach(var job in jobs){
                    side=cells.Count%2;
                    var cell=new ShopCell{Item=next,Job=job};
                    for(int i=0;i<job.Input.Length;i++)
                        cell.Ports.Add(new ShopTap{Cell=cell,Id=job.Input[i],Weight=cycles*job.Qty[i]>twoTiles+1e-7?2:1});
                    if(next.Input>1e-7)cell.Ports.Add(new ShopTap{Cell=cell,Id=next.Id,Supply=true});
                    cells.Add(cell);prior[side]=next;
                }
                pending.Remove(next);
            }
            return cells;
        }
        // Small local search, evaluated without instantiating any buildings.
        // Prefer adjacent consumers and short runs on the same side. Swaps
        // never move a producer behind a dependent workshop.
        int ShopCost(List<ShopCell> cells){
            var lanes=ShopLanes(cells);
            int cost=shopTop*4;
            foreach(var l in lanes.Values){
                cost+=l.Last-l.First;
                foreach(var t in l.Ports){
                    int d=DistanceToLane(t,l.Y);
                    cost+=Math.Max(0,d/4)*5;
                }
            }
            return cost;
        }
        // A building made of another one stands right after it. A long belt
        // between the two holds a hundred of them, and at three a minute the
        // shelf of the first would stay empty for half an hour.
        // The first shelf along a belt takes all there is until it is full.
        // Those that need little of what the belts carry stand first, so that
        // the others do not wait long.
        List<ShopCell> ChainShop(List<ShopCell> cells){
            var groups=cells.GroupBy(c=>c.Item).ToList();
            var total=new Dictionary<int,double>();
            // One that has no shelf of its own is made for others.
            Func<Need,double> goal=null;
            goal=n=>s.Limits.ContainsKey(n.Id)?s.Limits[n.Id]:groups.Select(g=>g.Key).Where(x=>x.Recipe.In.Contains(n.Id))
                .Sum(x=>goal(x)*x.Recipe.Qty[Array.IndexOf(x.Recipe.In,n.Id)]/x.Recipe.Amount(x.Id));
            Func<Need,int,double> need=(n,i)=>n.Recipe.Qty[i]*goal(n)/n.Recipe.Amount(n.Id);
            foreach(var g in groups)for(int i=0;i<g.Key.Recipe.In.Length;i++)Plan.Add(total,g.Key.Recipe.In[i],need(g.Key,i));
            groups=groups.OrderBy(g=>Enumerable.Range(0,g.Key.Recipe.In.Length).Max(i=>need(g.Key,i)/Math.Max(1e-9,total[g.Key.Recipe.In[i]])*
                (groups.Count(x=>x.Key.Recipe.In.Contains(g.Key.Recipe.In[i]))>1?1:0))).ToList();
            var made=new HashSet<int>(groups.Select(g=>g.Key.Id));
            var done=new HashSet<int>();
            var order=new List<ShopCell>();
            Action<IGrouping<Need,ShopCell>> add=null;
            add=g=>{
                if(!done.Add(g.Key.Id))return;
                order.AddRange(g);
                foreach(var next in groups.Where(x=>x.Key.Recipe.In.Contains(g.Key.Id)&&
                        x.Key.Recipe.In.All(id=>!made.Contains(id)||done.Contains(id))).ToArray())add(next);
            };
            // What nothing else waits for keeps its place.
            foreach(var g in groups)if(g.Key.Recipe.In.All(id=>!made.Contains(id)||done.Contains(id)))add(g);
            foreach(var g in groups)add(g);
            return order;
        }
        // Better still, a sorter hands it over without any belt. Then the next
        // machine only takes what two or three rounds need, and the shelf gets
        // every other piece from the start. Every second cell stands on the
        // same side, so the chains go down the two sides next to each other.
        static List<ShopCell> WeaveChains(List<ShopCell> cells,bool gaps){
            var single=cells.GroupBy(c=>c.Item.Id).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.First());
            var uses=cells.SelectMany(c=>c.Job.Input.Distinct()).ToLookup(id=>id);
            var next=new Dictionary<ShopCell,ShopCell>();
            foreach(var c in cells.Where(c=>c.Item.Kind==0)){
                // The dearest is what the belt would hold back longest.
                var a=c.Job.Input.Where(id=>single.ContainsKey(id)&&single[id].Item.Kind==0&&uses[id].Count()==1)
                    .Select(id=>single[id]).OrderByDescending(x=>x.Item.Level).ThenBy(x=>x.Item.Id).FirstOrDefault();
                if(a!=null)next[a]=c;
            }
            if(next.Count==0)return cells;
            var rest=new List<ShopCell>(cells);
            var order=new List<ShopCell>();
            var due=new ShopCell[2];
            Func<ShopCell,bool> ready=c=>!rest.Any(p=>p!=c&&c.Job.Input.Contains(p.Item.Id));
            Func<ShopCell,int> chain=null;
            chain=c=>{ShopCell then;return c==null?0:1+(next.TryGetValue(c,out then)?chain(then):0);};
            while(rest.Count>0){
                int side=order.Count%2;
                var c=due[side];
                if(!gaps&&(c==null||!ready(c)))c=rest.FirstOrDefault(x=>x!=due[1-side]&&ready(x))??rest.First(ready);
                if(c==null||!ready(c)){
                    var other=due[1-side];
                    var open=rest.Where(x=>x!=other&&ready(x)).ToList();
                    // Something has to stand across from every link but the
                    // last. Begin the longest chain while there is enough.
                    var longest=open.OrderByDescending(chain).FirstOrDefault();
                    c=chain(longest)>1&&rest.Count-chain(longest)-chain(other)<chain(longest)?longest:open.FirstOrDefault();
                    if(c==null&&other!=null&&ready(other)){
                        order.Add(new ShopCell{Item=other.Item,Job=other.Job,Empty=true});
                        continue;
                    }
                    if(c==null)c=rest.First(ready);
                }
                order.Add(c);rest.Remove(c);
                for(int i=0;i<2;i++)if(due[i]==c)due[i]=null;
                ShopCell then;
                due[side]=next.TryGetValue(c,out then)?then:null;
            }
            return order;
        }
        void ClusterShop(List<ShopCell> cells){
            if(cells.Count>32)return;
            int score=ShopCost(cells);
            int budget=90;
            for(int pass=0;pass<2;pass++){
                bool improved=false;
                for(int i=westShop?2:0;i<cells.Count&&budget>0;i++){
                    var a=cells[i];
                    if(a.Item.Input>1e-7)continue;
                    for(int j=i+1;j<cells.Count&&budget>0;j++){
                        var b=cells[j];
                        if(b.Item.Input>1e-7||a.Item==b.Item)continue;
                        if(cells.Skip(i+1).Take(j-i-1).Any(c=>b.Job.Input.Contains(c.Item.Id)))continue;
                        cells[j]=a;cells[i]=b;budget--;
                        int next=ShopCost(cells);
                        if(next<score){score=next;improved=true;a=b;}
                        else{cells[i]=a;cells[j]=b;}
                    }
                }
                if(!improved)break;
            }
        }
        int shopTop;
        bool sideShelves;
        // Columns from a machine to a belt at its side. Two are too close
        // where the cells of a latitude are narrow.
        int flank=2;
        int DistanceToLane(ShopTap p,int y){return p.Cell.Side==0?y:shopTop-y;}
        // Reuse a corridor once the previous material's last tap has passed.
        Dictionary<int,ShopLane> ShopLanes(List<ShopCell> cells){
            // The west pair can move ahead of earlier workshops even when a
            // large shop skips ClusterShop. Always colour the current order.
            // Otherwise a trunk may share a row with an inlet it crosses.
            for(int i=0;i<cells.Count;i++){
                cells[i].Side=i%2;
                cells[i].X=i/2*5;
            }
            var lanes=cells.SelectMany(c=>c.Ports).GroupBy(t=>t.Id)
                .Select(g=>new ShopLane{Id=g.Key,Ports=g.ToList()}).ToList();
            // A material consumed only by the first workshop can terminate
            // at its west side. This frees the shared channels for real fans.
            if(westShop){
                foreach(var c in cells.Take(2)){
                    int slot=0;
                    foreach(var l in lanes.Where(l=>l.Import&&l.Ports.Count==1&&l.Ports[0].Cell==c).Take(3)){
                        l.West=true;l.Y=new[]{-2,-3,-1}[slot++];
                    }
                }
            }
            var rows=new List<List<ShopLane>>();
            foreach(var l in lanes.Where(l=>!l.West).OrderBy(l=>l.First).ThenBy(l=>l.Last)){
                var row=rows.Where(r=>r.Last().Last<l.First)
                    .OrderByDescending(r=>r.Last().Last).FirstOrDefault();
                if(row==null)rows.Add(row=new List<ShopLane>());
                row.Add(l);
            }
            // A dedicated ingredient used on just one side fits under the
            // output arm, in the gap between that row and its filtered bins.
            var outside=new List<ShopLane>[4];
            for(int edge=0;!chemicalShop&&!sideShelves&&edge<4&&rows.Count>3;edge++){
                int side=edge%2;
                var row=rows.Where(r=>r.SelectMany(l=>l.Ports).All(t=>t.Cell.Side==side))
                    .OrderByDescending(r=>r.Sum(l=>l.Ports.Count)).FirstOrDefault();
                if(row!=null){rows.Remove(row);outside[edge]=row;}
            }
            if(rows.Count>3&&rows.Count%2!=0)rows.Add(new List<ShopLane>());
            var slots=Enumerable.Range(0,rows.Count).Select(i=>rows.Count<=3?i:i+i/2*2).ToList();
            shopTop=slots.Last();
            foreach(var l in lanes.Where(l=>l.West&&l.Ports[0].Cell.Side==1))l.Y=shopTop-l.Y;
            for(int edge=0;edge<4;edge++)if(outside[edge]!=null)
                foreach(var l in outside[edge])l.Y=edge%2==0?-4-edge/2:shopTop+4+edge/2;
            // Sort by relative demand, so the materials used predominantly
            // on one side lie nearest to it. Shared lanes occupy the middle.
            int rank=0;
            // A single input that cannot sustain the requested rate at span
            // two takes priority over any number of low-volume taps. Only
            // then use the net number of taps to break ties between lanes.
            foreach(var row in rows.OrderByDescending(r=>r.Sum(l=>l.Ports.Sum(t=>t.Weight>1?(t.Cell.Side==0?1:-1):0)))
                .ThenByDescending(r=>r.Sum(l=>l.Ports.Sum(t=>t.Cell.Side==0?t.Weight:-t.Weight)))){
                foreach(var l in row)l.Y=slots[rank];
                rank++;
            }
            return lanes.ToDictionary(l=>l.Id);
        }
        // Reserve both the sorter tap and every relay cell. The other side
        // can use the same column only when the two paths are disjoint.
        bool FitPorts(List<ShopTap> ports,int index,Dictionary<int,ShopLane> lanes,HashSet<int> used){
            if(index==ports.Count)return true;
            var p=ports[index];
            int dir=p.Cell.Side==0?1:-1;
            int d=DistanceToLane(p,lanes[p.Id].Y);
            if(d<0){
                p.Offset=lanes[p.Id].West?-flank:d==-4&&!(s.ShopPattern==Stock.ThroughShelf&&p.Offset==1)?-1:1;
                return FitPorts(ports,index+1,lanes,used);
            }
            foreach(int side in p.Cell.Chemical?new[]{0,-1,1,2}:new[]{0,-1,1,-flank,flank}){
                if(side==-flank&&(p.Cell.West||p.Cell.Ports.Any(t=>lanes[t.Id].West))||side>1&&p.Cell.East)continue;
                // A sorter cannot take from upstream of the producer.
                if(ports.Take(index).Any(t=>p.Id==t.Id&&t.Supply!=p.Supply&&
                    (p.Supply?p.Cell.X+side>=t.X:p.Cell.X+side<=t.X)))continue;
                if(ports.Take(index).Any(t=>p.Cell==t.Cell&&
                    (t.Offset==side||Math.Abs(side)>1&&Math.Abs(t.Offset)>1&&Math.Sign(side)==Math.Sign(t.Offset))))continue;
                int x=p.Cell.X+side;
                // Columns at the side of a machine run on a stub of belt
                // to the middle side socket. Front sockets reach three tiles.
                var keys=new List<int>();
                for(int z=-1;z<=d;z++)keys.Add(GridKey(x,p.Cell.Side*shopTop+dir*z));
                if(keys.Any(used.Contains))continue;
                p.Offset=side;used.UnionWith(keys);
                if(FitPorts(ports,index+1,lanes,used))return true;
                used.ExceptWith(keys);
            }
            return false;
        }
        void ArrangeShop(List<ShopCell> cells,Dictionary<int,ShopLane> lanes){
            int x=chemicalShop?2:0;
            int room=1;
            for(int i=0;i<cells.Count;i+=2){
                var pair=cells.Skip(i).Take(2).ToList();
                var taps=pair.SelectMany(c=>c.Ports).OrderByDescending(t=>DistanceToLane(t,lanes[t.Id].Y)).ToList();
                if(pair.Any(c=>c.Ports.Count>5))throw new InvalidOperationException("超市单台超过五个总线接口");
                pair[0].X=x;
                int shift=0;
                for(;shift<=5;shift++){
                    if(pair.Count==2)pair[1].X=x+shift;
                    if(FitPorts(taps,0,lanes,new HashSet<int>()))break;
                }
                if(shift>5)throw new InvalidOperationException("超市分拣端口不足");
                if(flank>2&&taps.Any(t=>t.Offset==-flank)){
                    // Only a column with a belt on its west side needs more
                    // room, so the others stay as close as usual.
                    x+=room;
                    foreach(var c in pair)c.X+=room;
                }
                // Four-grid pitch when the east flank is free. The next
                // column can then use its own west tap without overlap.
                bool east=taps.Any(t=>t.Offset>1);
                int pitch=east?flank*2-(flank>2?0:-1):4;
                room=east?1:2;
                if(chemicalShop)pitch=ChemicalPitch(pair.Any(c=>c.Chemical));
                if(sideShelves&&pair.Any(c=>c.Item.IsFinal&&!c.Empty)){pitch=chemicalShop?10:8;room=1;}
                x+=shift+pitch;
            }
            if(s.FitShop&&!sideShelves&&flank==2)PackShopColumns(cells);
        }
        // From one chemical plant to the next, or to a smaller machine.
        int ChemicalPitch(bool both){
            int cells=both?7:6;
            return s.Zone==null?cells:Math.Max(cells,s.Zone.Cells(both?4.154:3.033,2.2));
        }
        // A chemical plant widens its own row only. The opposite machine
        // may be much narrower. Slide each facing pair as a unit, keeping
        // the exact tap order and a free column wherever a side stub runs.
        void PackShopColumns(List<ShopCell> cells){
            int edge=-3;
            for(int i=0;i<cells.Count;i+=2){
                var pair=cells.Skip(i).Take(2).ToArray();
                int start=pair[0].X;
                int next=i==0?0:edge+1;
                foreach(var c in pair){
                    int inset=c.X-start;
                    if(c.Chemical&&i==0)next=Math.Max(next,2-inset);
                    if(i>0){
                        var prior=cells[c.Side+i-2];
                        int pitch=c.Chemical||prior.Chemical?ChemicalPitch(c.Chemical&&prior.Chemical):
                            c.Item.Kind==1&&prior.Item.Kind==1&&!prior.East&&!c.West?3:4;
                        next=Math.Max(next,prior.X+pitch-inset);
                        foreach(var t in c.Ports)next=Math.Max(next,edge+1-inset-t.Offset);
                    }
                }
                int shift=Math.Max(0,start-next);
                foreach(var c in pair){
                    c.X-=shift;
                    edge=Math.Max(edge,c.X);
                    foreach(var t in c.Ports)edge=Math.Max(edge,t.X);
                }
            }
        }
        // Keep integral corner positions. On longer straight sections use
        // two legal 1.5-cell spans for every three cells of travel.
        BlueprintBuilding ShopRun(BlueprintBuilding tip,int x,int y,BlueprintBuilding end=null){
            float dx=x-tip.localOffset_x,dy=y-tip.localOffset_y;
            int span=(int)Math.Round(Math.Abs(dx)+Math.Abs(dy));
            if(span==0)return tip;
            for(int done=0;done<span;){
                int step=span-done>=3?3:1;
                if(step==3){
                    var mid=ShopBelt(tip.localOffset_x+Math.Sign(dx)*1.5f,tip.localOffset_y+Math.Sign(dy)*1.5f,90);
                    Wire(tip,mid);tip=mid;
                }
                done+=step;
                var next=done==span&&end!=null?end:ShopBelt(x-(span-done)*Math.Sign(dx),y-(span-done)*Math.Sign(dy),90);
                Wire(tip,next);tip=next;
            }
            return tip;
        }
        BlueprintBuilding ShopBelt(float x,float y,int yaw){
            var b=Piece(s.Take(Stock.Belts),x,y,yaw);
            b.inputToSlot=b.outputToSlot=1;
            return b;
        }
        void TapShop(ShopTap tap,BlueprintBuilding belt){
            var c=tap.Cell;
            int dir=c.Side==0?1:-1,origin=c.Side*shopTop;
            int d=DistanceToLane(tap,(int)belt.localOffset_y);
            int offset=tap.Offset,x=tap.X;
            if(d<0&&d>=-3){
                var port=new End(c.Unit,3,(d+2)*dir);
                Arm(new End(belt,x),port,tap.Id);return;
            }
            if(d<0){
                var port=new End(c.Unit,2-c.Side*2,-offset*dir);
                if(tap.Supply)Arm(port,new End(belt,port.X),tap.Id);
                else Arm(new End(belt,port.X),port,tap.Id);
                return;
            }
            bool flank=!c.Chemical&&Math.Abs(offset)>1;
            int side=flank?(offset>0?1:3):c.Side*2;
            // Chemical plants offer four real sockets on each face. Convert
            // the belt column to the same socket order as single-page lines.
            End from=c.Chemical?ChemicalPort(c.Unit,side,side==0?offset+1:offset<0?2:offset==2?3:offset):
                new End(c.Unit,side,flank?0:offset*dir);
            Action<End,End> transfer=(a,b)=>{
                if(tap.Supply)Arm(a,b,tap.Id);else Arm(b,a,tap.Id);
            };
            if(flank){
                int heading=dir*(tap.Supply?1:-1)>0?0:180;
                var a=ShopBelt(x,origin-dir*2,heading);
                var b=ShopBelt(x,origin-dir,heading);
                transfer(from,new End(a,x));
                if(tap.Supply)Wire(a,b);else Wire(b,a);
                from=new End(b,x);
            }
            if(tap.Relays==null){
                tap.Relays=new List<int>();
                for(int z=2;z<d;z+=4)tap.Relays.Add(z);
            }
            foreach(int z in tap.Relays){
                int yaw=dir*(tap.Supply?1:-1)>0?0:180;
                var a=ShopBelt(x,origin+z*dir,yaw);
                var b=ShopBelt(x,origin+(z+1)*dir,yaw);
                transfer(from,new End(a,x));
                if(tap.Supply)Wire(a,b);else Wire(b,a);
                from=new End(b,x);
            }
            transfer(from,new End(belt,from.X));
        }
        // Only reserve space for a two-cell transfer where a sorter
        // actually needs it. Short belts often end before the next tap.
        // FitPorts has already assigned disjoint pickup columns. Keeping
        // lane order preserves that separation for opposite-facing arms.
        static bool RelayPath(int distance,int taken,int from,List<int> path){
            if(distance-from<=3)return true;
            for(int z=Math.Min(from+3,distance-2);z>from;z--){
                if((taken&(3<<z))!=0)continue;
                path.Add(z);
                if(RelayPath(distance,taken,z+1,path))return true;
                path.RemoveAt(path.Count-1);
            }
            return false;
        }
        void CompressShop(Dictionary<int,ShopLane> lanes){
            if(shopTop<=2||shopTop>24)return;
            var rows=lanes.Values.Where(l=>l.Y>=0&&l.Y<=shopTop).GroupBy(l=>l.Y)
                .OrderBy(g=>g.Key).Select(g=>g.ToList()).ToArray();
            if(rows.Length>12||rows.Length==0)return;
            var taps=rows.SelectMany(r=>r).SelectMany(l=>l.Ports).ToArray();
            var ends=rows.SelectMany(r=>r).ToDictionary(l=>l.Id,l=>l.Ports.Max(p=>p.X));
            var starts=rows.SelectMany(r=>r).ToDictionary(l=>l.Id,l=>l.Import?-3:l.Ports.Min(p=>p.X));
            var laneIndex=Enumerable.Range(0,rows.Length).SelectMany(i=>rows[i].Select(l=>new{l.Id,Index=i}))
                .ToDictionary(a=>a.Id,a=>a.Index);
            var blocked=taps.Select(t=>Enumerable.Range(0,rows.Length).Where(i=>
                rows[i].Any(l=>starts[l.Id]<=t.X&&ends[l.Id]>=t.X)).ToArray()).ToArray();
            var slots=new int[rows.Length];
            var paths=taps.Select(t=>new List<int>()).ToArray();
            int budget=650;
            for(int height=rows.Length-1;height<shopTop&&budget>0;height++){
                Func<int,int,bool> place=null;
                place=(row,start)=>{
                    if(row<rows.Length){
                        for(int y=start;y<=height-(rows.Length-1-row)&&budget>0;y++){
                            slots[row]=y;
                            if(place(row+1,y+1))return true;
                        }
                        return false;
                    }
                    budget--;
                    for(int j=0;j<taps.Length;j++){
                        var t=taps[j];bool upper=t.Cell.Side==1;
                        int distance=slots[laneIndex[t.Id]];
                        if(upper)distance=height-distance;
                        // A relay gap at the end can move even the last lane
                        // one tile away. Preserve taps sized for span one.
                        if(t.Weight>1&&distance>0&&DistanceToLane(t,lanes[t.Id].Y)==0)return false;
                        paths[j].Clear();
                        if(distance<=2)continue;
                        int used=0;
                        foreach(int i in blocked[j])used|=1<<(upper?height-slots[i]:slots[i]);
                        if(!RelayPath(distance,used,-1,paths[j]))return false;
                    }
                    return true;
                };
                if(!place(0,0))continue;
                foreach(var l in lanes.Values.Where(l=>l.Y>shopTop))l.Y+=height-shopTop;
                for(int i=0;i<rows.Length;i++)foreach(var l in rows[i])l.Y=slots[i];
                for(int j=0;j<taps.Length;j++)taps[j].Relays=paths[j];
                shopTop=height;return;
            }
        }
        // The short central lane can end before the first through-tap
        // from the far side. Reuse its trailing space for those relays.
        void FoldShopLanes(Dictionary<int,ShopLane> lanes){
            if(!westShop||shopTop!=9)return;
            var middle=lanes.Values.Where(l=>l.Y>=0&&l.Y<=shopTop).ToList();
            if(middle.Any(l=>l.Y==4))return;
            var shortRun=middle.Where(l=>l.Y==5).ToArray();
            if(shortRun.Length==0)return;
            int end=shortRun.Max(l=>l.Ports.Max(t=>t.X));
            if(middle.Where(l=>l.Y<=1).SelectMany(l=>l.Ports)
                .Any(t=>t.Cell.Side==1&&t.X<=end))return;
            foreach(var l in lanes.Values){
                if(l.Y==5)l.Y=4;
                else if(l.Y>5)l.Y-=3;
            }
            shopTop=6;
        }
        bool shortShop,westShop,chemicalShop;
        // Keep the board assembler on its own smelter. Split the remaining
        // taps into two independent iron belts so one end cannot starve the other.
        void Foundry(List<Request> orders,StripInfo info){
            var ids=new[]{GameIds.SmallStorage,GameIds.ArcSmelter,GameIds.SorterI,GameIds.AssemblerI,GameIds.WindTurbine,GameIds.TeslaTower,Gear,GameIds.BeltI};
            var steps=ids.Where(id=>id==Gear||orders.Any(o=>o.Product==id))
                .Select(id=>id==Gear?s.Prep[5]:orders.Single(o=>o.Product==id)).ToList();
            bool stone=steps.Any(t=>t.Input.Contains(Brick(s)));
            bool coil=steps.Any(t=>t.Input.Contains(Coil));
            bool maker=steps.Any(o=>o.Product==GameIds.AssemblerI);
            int centre=maker?9:7;
            int left=8-steps.FindIndex(o=>o.Product==GameIds.SorterI)*4;
            var first=new Track(Iron,4);var last=new Track(Iron,4);var ore=new Track(IronOre,8);
            var boards=new Track(Board,3);var copper=new Track(CopperOre,9);
            var gears=new Track(Gear,-2);var coils=new Track(Coil,2);var bricks=new Track(Brick(s),-2);
            BlueprintBuilding wheel=null,firstCustomer=null;
            for(int i=0;i<steps.Count;i++){
                var order=steps[i];
                var m=Machine(order,left+i*4,0);
                if(i==0)firstCustomer=m;
                var iron=i<(steps.Count+1)/2?first:last;
                iron.Load(m,0);
                if(order.Product==Gear){wheel=m;continue;}
                if(order.Product==GameIds.BeltI)
                    Arm(new End(wheel,1,0),new End(m,3,0),Gear);
                else if(order.Input.Contains(Gear))gears.Load(m,2,-1);
                if(order.Input.Contains(Board))boards.Load(m,0,m.localOffset_x==8&&!maker?1:-1);
                if(order.Input.Contains(Coil))coils.Load(m,0,m.localOffset_x<centre+8?-1:1);
                if(order.Input.Contains(Brick(s)))bricks.Load(m,2,1);
                Output(m,order,2,4);
            }
            if(maker)last.Load(wheel,0,-1);
            if(gears.To.Count>0){gears.Supply(wheel,2,1);Wire(gears,(int)wheel.localOffset_x,gears.To.Min(t=>t.X));}
            if(stone){
                var kiln=Machine(s.Prep[4],left-4,0);
                var stoneLine=new Track(Stone,2);stoneLine.Load(kiln,0);
                Intake(stoneLine,left-4,false);
                Arm(new End(kiln,1,0),new End(firstCustomer,3,0),Brick(s));
                if(bricks.To.Count>1){
                    bricks.To.RemoveAt(0);bricks.Supply(kiln,2);
                    Wire(bricks,left-5,bricks.To.Max(t=>t.X));
                }
            }
            var chip=Machine(s.Prep[50],centre,6);var cu=Machine(s.Prep[3],centre+4,6);
            copper.Load(cu,0);copper.Load(cu,0,-1);Intake(copper,centre+3,false);
            Arm(new End(cu,3,0),new End(chip,1,0),Copper);
            Branch(boards,chip);
            if(coil){
                var wind=Machine(s.Prep[6],centre+8,6);var magnet=Machine(s.Prep[2],centre+12,6);
                ore.Load(magnet,0);
                Arm(new End(cu,1,0),new End(wind,3,0),Copper);
                Arm(new End(magnet,3,0),new End(wind,1,0),Magnet);
                Branch(coils,wind);
            }
            // Furnace and assembler centres need four cells for native sorter
            // clearance. A single Mk.I arm at this span moves only 45/min.
            var dedicated=Machine(s.Prep[1],centre-4,6);ore.Load(dedicated,0);
            Arm(new End(dedicated,1,0),new End(chip,3,0),Iron);
            Arm(new End(dedicated,1,1),new End(chip,3,-1),Iron);
            int x1=Math.Min(centre-7,left+2);
            int x2=Math.Max(centre+(coil?15:7),last.To.Max(t=>t.X)-(last.To.Count>2?3:-1));
            foreach(var lane in new[]{first,last}){
                // Two span-three Mk.I sorters (30/min each) per arc smelter.
                // Five iron + one magnet at most use 340 of 360 ore/min.
                int count=Math.Min(2,(lane.To.Count+1)/2);
                for(int i=0;i<count;i++){
                    var a=Machine(s.Prep[1],lane==first?x1-3*i:x2+3*i,6);
                    ore.Load(a,0,i==count-1?(lane==first?1:-1):0);lane.Supply(a,2,i>0?-1:0);
                }
                // Connect(false) trims both ends to the assigned ports.
                Wire(lane,lane==first?x1:x2,lane==first?lane.To.Max(t=>t.X):lane.To.Min(t=>t.X));
            }
            Intake(ore,ore.To.Min(t=>t.X),false);
            info.Feeds=stone?new[]{CopperOre,IronOre,Stone}:new[]{CopperOre,IronOre};
        }
        // One Mk.I assembler alone can drain eight gears per cycle. Give
        // belts their own wheel and iron run; reserve two other wheels for
        // the assembler. All five smelters share the same ore intake.
        Draft FastStarter(SupplyChain plan,ChainSheets sheets){
            if(s.Mode==2||s.Dock!=0||s.Spray!=0||!ShopPlanner.IsOre(plan))return null;
            var finals=plan.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id).ToArray();
            bool trio=finals.Select(n=>n.Id).SequenceEqual(new[]{GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI});
            if(!trio&&s.Limits.Count==0)return null;
            var products=new[]{GameIds.BeltI,GameIds.SorterI,GameIds.SmallStorage,GameIds.TeslaTower,
                GameIds.WindTurbine,GameIds.ArcSmelter,GameIds.AssemblerI};
            var recipes=new[]{84,85,86,8,7,56,45};
            if(!finals.Any(n=>n.Id==GameIds.BeltI)||!finals.Any(n=>n.Id==GameIds.SorterI))return null;
            foreach(var n in finals){
                int k=Array.IndexOf(products,n.Id);
                if(k<0||n.Machines.Count!=1||n.Recipe.Id!=recipes[k])return null;
            }
            var prep=new List<int>{1,3,5,50};
            if(finals.Any(n=>n.Recipe.In.Contains(Brick(s))))prep.Add(4);
            if(finals.Any(n=>n.Recipe.In.Contains(Coil)))prep.AddRange(new[]{2,6});
            if(!plan.Steps.Where(n=>!n.IsFinal).Select(n=>n.Recipe.Id).OrderBy(id=>id).SequenceEqual(prep.OrderBy(id=>id))||
                prep.Any(i=>!s.Prep.ContainsKey(i))||
                plan.Steps.Any(n=>n.Machines.Count>(n.Id==Iron?5:n.Id==Gear&&trio?3:1)))return null;
            foreach(var n in plan.Steps.Where(n=>!n.IsFinal)){
                var part=s.Prep[n.Recipe.Id];
                if(part.Product!=n.Id||part.Recipe!=n.Recipe.Id||part.Kind!=n.Kind||
                    !part.Input.SequenceEqual(n.Recipe.In)||!part.Qty.SequenceEqual(n.Recipe.Qty))return null;
            }
            var orders=finals.Select(n=>n.Machines.Single()).ToList();
            if(!CanSmelt(orders,s)||orders.Any(o=>!o.Input.Contains(Iron)))return null;
            var demand=new ShopDemand(plan,s.Limits);
            var row=new StripInfo{Form=demand.Batch?8:9,Orders=orders,Ore=true};
            if(trio)PriorityRow(orders,row);else Foundry(orders,row);
            shortLinks=shortShop=true;
            if(!Connect(false))throw new InvalidOperationException("开局超市分路失败");
            foreach(int id in row.Feeds){
                var belt=parts.Single(b=>Stock.Belts.Contains(b.itemId)&&b.parameters.Length>0&&b.parameters[0]==id);
                double qty=demand.Incoming[id];
                row.InletQuantities.Add(qty);
                belt.parameters[1]=(int)Math.Ceiling(qty-1e-7);
            }
            GridPower();
            var bp=Finish(orders,false);
            var draft=new Draft{Bill=s.Used,Short=s.Miss};
            draft.Pages.Add(bp);draft.Strips.Add(row);draft.Delivery.Add(false);
            sheets.Balanced=true;
            return draft;
        }
        // Keep a one-customer intermediate beside its consumer. Moving
        // these two pairs to the end frees two whole shared lanes and
        // still leaves every common producer upstream of all of its users.
        static bool PairEnds(List<ShopCell> cells,int pattern){
            var sources=new List<ShopCell>();var sinks=new List<ShopCell>();
            foreach(var a in cells){
                if(a.Item.IsFinal||a.Item.Machines.Count!=1)continue;
                var targets=cells.Where(c=>c.Job.Input.Contains(a.Item.Id)).ToList();
                if(targets.Count!=1||!targets[0].Item.IsFinal||targets[0].Item.Input>0||
                    sinks.Contains(targets[0]))continue;
                sources.Add(a);sinks.Add(targets[0]);
                if(sources.Count==2)break;
            }
            if(sources.Count!=2)return false;
            var rest=cells.Except(sources).Except(sinks).ToList();
            // Try both sides of the bus and both directions for the
            // unpaired end products, keeping complete facing rows.
            if(((pattern-1)&1)!=0){sources.Reverse();sinks.Reverse();}
            var end=rest.Where(c=>c.Item.IsFinal&&c.Item.Input==0).ToList();
            if(((pattern-1)&2)!=0)end.Reverse();
            var start=rest.Except(end).ToList();
            int split=Math.Min(2,end.Count);
            cells.Clear();cells.AddRange(start);cells.AddRange(end.Take(split));
            cells.AddRange(sources);cells.AddRange(sinks);
            cells.AddRange(end.Skip(split));return true;
        }
        // A stocked building may itself feed an upgrade. Long relay belts
        // can hoard hundreds of such buildings before the next consumer
        // gets any parts. Move complete, single-consumer chains to the tail,
        // one per side, so adjacent workshops can use direct sorters.
        static bool PairShopShelves(List<ShopCell> cells){
            var singles=cells.Where(c=>c.Item.Machines.Count==1).ToDictionary(c=>c.Item.Id);
            var uses=cells.SelectMany(c=>c.Job.Input).ToLookup(id=>id);
            var tails=new List<List<ShopCell>>();
            foreach(var sink in cells.Where(c=>c.Item.Input<=1e-7)){
                var path=new List<ShopCell>{sink};
                while(true){
                    var prior=path[0].Job.Input.Where(id=>singles.ContainsKey(id)&&uses[id].Count()==1)
                        .Select(id=>singles[id]).OrderByDescending(c=>c.Item.IsFinal)
                        .ThenByDescending(c=>c.Job.Qty.Sum()).FirstOrDefault();
                    if(prior==null)break;
                    path.Insert(0,prior);
                }
                tails.Add(path);
            }
            var rows=tails.OrderByDescending(p=>p.Count).ThenByDescending(p=>p.Sum(c=>c.Job.Qty.Sum())).ToList();
            if(rows.Count<2||rows[0].Count<2)return false;
            var left=rows[0];var right=rows[1];
            right.AddRange(rows.Skip(2).Select(p=>p.Last()).Take(left.Count-right.Count));
            if(right.Count<left.Count-1)return false;
            cells.RemoveAll(c=>left.Contains(c)||right.Contains(c));
            for(int i=0;i<left.Count;i++){
                cells.Add(left[i]);
                if(i<right.Count)cells.Add(right[i]);
            }
            return true;
        }
        // Split a two-stage branch at its consumers. Keep the other lanes
        // ordered, since a shared belt must reach both groups downstream.
        static void DivideBranches(List<ShopCell> cells,Need stage){
            if(stage==null)throw new InvalidOperationException("没有可分成两路的共享工序");
            int input=stage.Recipe.In[0];
            var upstream=cells.Where(c=>c.Item.Id==input).ToList();
            var middle=cells.Where(c=>c.Item==stage).ToList();
            var consumers=cells.Where(c=>c.Job.Input.Contains(stage.Id)).ToList();
            if(upstream.Count<2||middle.Count!=2||consumers.Count!=2||
                cells.Count(c=>c.Job.Input.Contains(input))!=2)
                throw new InvalidOperationException("分路需要两组独立的上下游工序");
            var second=upstream.Skip(upstream.Count/2).Concat(middle.Skip(1)).ToList();
            cells.RemoveAll(second.Contains);
            cells.InsertRange(cells.IndexOf(consumers[1]),second);
        }
        // Reserve the whole corridor while routing. Only split once the
        // actual tap positions are known. Never join across the first pickup.
        static IEnumerable<ShopLane> BranchSegments(IEnumerable<ShopLane> lanes,Need stage){
            foreach(var lane in lanes){
                if(lane.Id!=stage.Recipe.In[0]&&lane.Id!=stage.Id){yield return lane;continue;}
                var taps=lane.Ports.OrderBy(t=>t.X).ToList();
                int cut=taps.FindIndex(t=>!t.Supply)+1;
                if(cut<2||taps.Count-cut<2||taps[cut].X-taps[cut-1].X<2)
                    throw new InvalidOperationException("两路进料间距不足");
                yield return new ShopLane{Id=lane.Id,Y=lane.Y,Ports=taps.Take(cut).ToList()};
                yield return new ShopLane{Id=lane.Id,Y=lane.Y,Ports=taps.Skip(cut).ToList()};
            }
        }
        ShopDemand BusDemand(SupplyChain plan){
            var targets=new Dictionary<int,int>(s.Limits);
            foreach(var n in plan.Steps.Where(n=>n.IsFinal)){
                int target;
                if(targets.TryGetValue(n.Id,out target))
                    targets[n.Id]=Math.Max(n.Machines.Count*s.Stack(n.Id),target);
            }
            return new ShopDemand(plan,targets);
        }
        // The goods that share a bus, without drawing all of them together.
        internal static List<int[]> GroupShop(SupplyChain plan,Stock source){
            var s=source.Fresh();
            s.IntegratedMall=s.Suite=true;s.Feed=s.Shape=0;s.Limit=-1;
            var one=new Layout(s);
            return one.ShopBlocks(plan,one.BusDemand(plan)).Select(b=>b.Steps.Where(n=>n.IsFinal).Select(n=>n.Id).ToArray()).ToList();
        }
        internal Draft ShopBus(SupplyChain plan,ChainSheets sheets,int limit,Func<bool> stop){
            if(s.Spray!=0||plan.Steps.Any(n=>!ShopPlanner.OnBus(n)))
                throw new InvalidOperationException("超市仅支持单产物制造、熔炼和化工中间品");
            var starter=ShopStarter(plan,sheets,limit,stop);
            if(starter!=null)return starter;
            var demand=BusDemand(plan);
            var record=new StripInfo{Form=demand.Batch?8:9,Orders=new List<Request>(),Delivery=s.Mode==2,Ore=ShopPlanner.IsOre(plan)};
            var blocks=ShopBlocks(plan,demand);
            if(blocks.Count==1)DrawShop(blocks[0],plan,sheets,record);
            else JoinBlocks(blocks,plan,sheets,record);
            if(!new HashSet<int>(record.Feeds).SetEquals(demand.Incoming.Keys))
                throw new InvalidOperationException("超市总线与需求不一致");
            if(parts.Count>LayoutLimits.PageParts)
                throw new OneBusTooLong();
            record.Delivery=sheets.Bots;
            GridPower(compactEnds:s.FitShop&&s.Inlets==null);
            var bp=Finish(record.Orders,sheets.Bots);
            if(blocks.Count>1&&!ShopEnds(bp)&&!(s.ShopFold&&AccessibleEnds(bp)))throw new InvalidOperationException("超市入口受阻，请更换进料方式");
            var draft=new Draft{Bill=s.Used,Short=s.Miss};
            draft.Pages.Add(bp);draft.Strips.Add(record);draft.Delivery.Add(sheets.Bots);
            return draft;
        }
        // One bus with the machines on both sides, their shelves and inlets.
        void DrawShop(ShopBlock block,SupplyChain plan,ChainSheets sheets,StripInfo record){
            var cells=ShopCells(block);
            chemicalShop=cells.Any(c=>c.Chemical);
            flank=s.Zone!=null&&s.Zone.Narrowest<1.075?3:2;
            sideShelves=block.SideShelves;
            // A shelf beside its machine takes the place of the flank tap.
            if(sideShelves)foreach(var c in cells)c.East=c.Item.IsFinal;
            bool divided=s.ShopPattern==Stock.SplitBranches;
            var branch=divided?ShopPlanner.SharedStage(plan):null;
            if(divided)DivideBranches(cells,branch);
            westShop=!divided&&!chemicalShop&&s.ShopPattern!=Stock.StraightShop&&block.Imports>6&&cells.Count>=4;
            if(westShop){
                var visits=cells.SelectMany(c=>c.Job.Input).ToLookup(i=>i);
                var first=cells.Where(c=>c.Job.Input.All(id=>plan.Nodes[id].Recipe==null))
                    .OrderByDescending(c=>c.Job.Input.Count(id=>visits[id].Count()==1))
                    .ThenByDescending(c=>!c.Item.IsFinal).Take(2).ToList();
                if(first.Count==2&&first.Any(c=>c.Job.Input.Any(id=>visits[id].Count()==1)))
                    cells=first.Concat(cells.Except(first)).ToList();
                else westShop=false;
            }
            bool paired=!chemicalShop&&(s.ShopPattern==Stock.PairShelves?
                PairShopShelves(cells):s.ShopPattern>0&&PairEnds(cells,s.ShopPattern));
            if(!paired&&!divided)ClusterShop(cells);
            bool handOver=s.ShopPattern==Stock.HandOver;
            if(s.ShopClosed)cells=s.ShopBelts?ChainShop(cells):WeaveChains(ChainShop(cells),s.ShopGaps);
            // A small shop has nothing to stand across from the links.
            else if(handOver)cells=WeaveChains(ChainShop(cells),true);
            var lanes=ShopLanes(cells);
            // Adjacent workshops with one producer and one consumer can
            // share a direct sorter. Keep every multi-consumer trunk intact.
            var direct=new List<ShopLane>();
            bool woven=(handOver||s.ShopClosed&&!s.ShopBelts)&&!sideShelves;
            bool buffered=s.ShopPattern==Stock.ThroughShelf;
            // A shared shelf straddles the workshops. Its neighbour moves by one cell
            // to leave three cells between boxes. Use opposite corner sockets.
            var linked=new Dictionary<ShopCell,int>();
            if(westShop||paired||woven||buffered){
                foreach(var l in lanes.Values.Where(l=>!l.Import&&l.Ports.Count==2)){
                    var a=l.Ports.First(t=>t.Supply).Cell;
                    var b=l.Ports.First(t=>!t.Supply).Cell;
                    if(cells.IndexOf(b)!=cells.IndexOf(a)+2||a.East||b.West||woven&&(a.Item.Kind!=0||b.Item.Kind!=0))continue;
                    a.East=b.West=true;direct.Add(l);
                }
            }
            if(direct.Count>0){
                foreach(var l in direct)foreach(var t in l.Ports)t.Cell.Ports.Remove(t);
                lanes=ShopLanes(cells);
                if(buffered)foreach(var link in direct){
                    var a=link.Ports.First(t=>t.Supply).Cell;
                    var b=link.Ports.First(t=>!t.Supply).Cell;
                    if(linked.ContainsKey(a)||linked.ContainsKey(b)||a.Item.Kind!=0||b.Item.Kind!=0||sideShelves)
                        throw new InvalidOperationException("无法串接货架");
                    linked.Add(a,2);linked.Add(b,1);
                    // Free the inside corner for the grab from the shelf.
                    foreach(var tap in b.Ports)if(DistanceToLane(tap,lanes[tap.Id].Y)==-4)tap.Offset=1;
                    // The feeder now supplies both orders. Give its heaviest
                    // ingredient two short grabs instead of a chain of relays.
                    int id=a.Job.Input[Array.IndexOf(a.Job.Qty,a.Job.Qty.Max())];
                    var feed=a.Ports.First(t=>t.Id==id);
                    int old=lanes[id].Y;
                    if(DistanceToLane(feed,old)<2||shopTop<2)continue;
                    int near=a.Side==0?1:shopTop-1;
                    foreach(var lane in lanes.Values){
                        if(lane.Y==near)lane.Y=old;
                        else if(lane.Y==old)lane.Y=near;
                    }
                    var pickup=new ShopTap{Cell=a,Id=id};
                    a.Ports.Add(pickup);lanes[id].Ports.Add(pickup);
                }
                ArrangeShop(cells,lanes);
                Func<ShopLane,bool> apart=l=>Math.Abs(l.Ports[0].Cell.X-l.Ports[1].Cell.X)>5;
                while(direct.Any(apart)){
                    // In a shop of many chains only the ones too far apart
                    // go back to a belt.
                    foreach(var l in direct.Where(l=>!woven||apart(l)).ToArray()){
                        foreach(var t in l.Ports){
                            t.Cell.Ports.Add(t);
                            if(t.Supply)t.Cell.East=false;else t.Cell.West=false;
                        }
                        direct.Remove(l);
                    }
                    lanes=ShopLanes(cells);ArrangeShop(cells,lanes);
                }
            }else ArrangeShop(cells,lanes);
            FoldShopLanes(lanes);
            CompressShop(lanes);
            if(buffered&&(direct.Count==0||linked.Count!=2*direct.Count))throw new InvalidOperationException("无相邻货架");
            var bins=new Dictionary<BlueprintBuilding,BlueprintBuilding>();
            foreach(var c in cells.Where(c=>!c.Empty)){
                int y=c.Side==0?(c.Chemical?-3:-2):shopTop+2;
                c.Unit=Machine(c.Job,c.X,y);
                if(!c.Item.IsFinal)continue;
                record.Orders.Add(c.Job);
                if(sideShelves){
                    var shelf=Store(c.X+4,y,c.Item.Id,false,false);
                    Arm(new End(c.Unit,1,0),new End(shelf,3,0),c.Item.Id);
                    continue;
                }
                int side=c.Side==0?2:0;
                int step=lanes.Values.Any(l=>l.Y==(c.Side==0?-5:shopTop+5))?5:4;
                int shift;linked.TryGetValue(c,out shift);
                var box=Store(c.X+shift,y+(c.Side==0?-step:step),c.Item.Id,false,false);
                int east=side==0?1:-1;
                Arm(new End(c.Unit,side,shift==2?east:0),new End(box,2-side,shift>0?east:0),c.Item.Id);
                if(shift==2)bins.Add(c.Unit,box);
            }
            foreach(var l in direct){
                var a=l.Ports.First(t=>t.Supply).Cell.Unit;
                var b=l.Ports.First(t=>!t.Supply).Cell.Unit;
                if(buffered){
                    var box=bins[a];
                    if(b.localOffset_x-a.localOffset_x!=4)throw new InvalidOperationException("货架离下游太远");
                    int side=box.localOffset_y>a.localOffset_y?0:2;
                    int west=side==0?-1:1;
                    Arm(new End(box,2-side,west),new End(b,side,west),l.Id);
                }else Arm(new End(a,1,0),new End(b,3,0),l.Id);
            }
            var heads=new List<BlueprintBuilding>();
            IEnumerable<ShopLane> routed=lanes.Values;
            if(divided)routed=BranchSegments(routed,branch).ToList();
            foreach(var l in routed.Where(l=>!l.Import)){
                if(l.Ports.Where(t=>t.Supply).Max(t=>t.X)>=l.Ports.Where(t=>!t.Supply).Min(t=>t.X))
                    throw new InvalidOperationException("总线的供料端必须先于取料端");
            }
            foreach(var l in routed.OrderByDescending(l=>l.Y).ThenBy(l=>l.First)){
                int start=l.Import?(s.FitShop&&s.Inlets==null&&s.Mode!=2&&s.Dock==0&&l.Ports.Max(t=>t.X)>-2?-2:-3):l.Ports.Min(t=>t.X),end=l.Ports.Max(t=>t.X);
                var byX=l.Ports.ToLookup(t=>t.X);
                BlueprintBuilding last=null;
                for(int x=start;x<=end;x++){
                    var b=ShopBelt(x,l.Y,90);
                    if(last!=null)Wire(last,b);
                    else if(l.Import){
                        double qty=block.Incoming[l.Id];
                        b.parameters=new[]{l.Id,(int)Math.Min(int.MaxValue,Math.Ceiling(qty-1e-7))};
                        heads.Add(b);
                    }
                    foreach(var tap in byX[x])TapShop(tap,b);
                    last=b;
                    if(end-x>=3&&!byX.Contains(x+1)&&!byX.Contains(x+2)){
                        last=ShopBelt(x+1.5f,l.Y,90);
                        Wire(b,last);x+=2;
                    }
                }
            }
            record.AddInlets(heads.Select(b=>b.parameters[0]),block.Incoming);
            if(s.Inlets!=null)ShopInlets(heads,plan,sheets);
            else if(s.Dock>0)ShopStations(heads,sheets);
            else if(s.Mode==2)ShopDepots(heads,lanes);
            else shortShop=true;
            if(cells.Max(c=>c.X)>950)
                throw new OneBusTooLong();
        }
        void ShopStations(List<BlueprintBuilding> heads,ChainSheets sheets){
            int id=s.Dock==1?GameIds.PLS:GameIds.ILS;
            if(!s.Unlocked(id))throw new InvalidOperationException(s.Name(id)+" 未解锁");
            var lanes=heads.Select(b=>new TowerLane{End=b,Material=b.parameters[0],Target=(int)b.localOffset_y})
                .OrderBy(p=>p.Target).ToArray();
            // A shelf is the sink. Only bus heads consume tower slots.
            // Refit candidates may use all twelve sockets for parallel
            // lanes of one good. Keep ordinary banks if no tower is saved.
            var packs=PackTowers(lanes);
            bool prior=s.WestBank;
            if(s.FitShop && !prior && packs.Count>1){
                s.WestBank=true;
                var joint=PackTowers(lanes);
                if(joint.Count<packs.Count)packs=joint;
                else s.WestBank=prior;
            }
            if(packs.Count>s.StationLimit)
                throw new InvalidOperationException("进料超过 "+s.StationLimit+" 座塔的货槽上限。"+ShopPlanner.GroupAdvice);
            one=sheets;
            try{Mount(lanes,packs,-3,-1);}
            finally{s.WestBank=prior;}
            sheets.TowerIn=true;
        }
        // Inputs and targets are both sorted by y. Two bends may use the
        // same column unless the earlier one has to pass the other inlet.
        // Solve the two directions independently, inside to outside.
        static int[] ShopTurns(int[] from,int[] to){
            var turns=new int[from.Length];
            for(int i=0;i<from.Length;i++)if(from[i]>to[i]){
                turns[i]=1;
                for(int j=i-1;j>=0&&from[j]>=to[i];j--)turns[i]=Math.Max(turns[i],turns[j]+1);
            }
            for(int i=from.Length-1;i>=0;i--)if(from[i]<to[i]){
                turns[i]=1;
                for(int j=i+1;j<from.Length&&from[j]<=to[i];j++)turns[i]=Math.Max(turns[i],turns[j]+1);
            }
            return turns;
        }
        // A single demand box per item, with a monotone fan-in to the bus.
        // These are internal connections; there are no exposed belt inputs.
        void ShopDepots(List<BlueprintBuilding> heads,Dictionary<int,ShopLane> lanes){
            if(!s.CanDeliver||!s.Unlocked(GameIds.Dispenser))
                throw new InvalidOperationException("需要解锁物流配送器");
            int n=heads.Count;
            var inputs=heads.OrderBy(h=>h.localOffset_y).ToArray();
            var targets=inputs.Select(h=>(int)h.localOffset_y).ToArray();
            var rows=Enumerable.Range(0,n).Select(i=>shopTop/2+2*i-(n-1)).ToArray();
            // Use the three sockets of a high-fanout demand box before
            // letting a single sorter throttle several downstream workshops.
            var demand=inputs.Select(h=>lanes[h.parameters[0]].Ports.Count).ToArray();
            int high=Array.IndexOf(demand,demand.Max());
            bool fast=s.ShopPattern==Stock.ParallelDepot||s.ShopPattern==Stock.SplitBranches;
            int rear=fast?1-high%2:1;
            var boost=demand.Select(count=>fast&&count>=5).ToArray();
            // Rear belts must pass at their original y through the gap
            // between front boxes. Move their box one tile instead.
            int gap=s.Zone!=null&&s.Zone.Narrowest<1.07?4:3;
            var exits=(int[])rows.Clone();
            for(int i=0;i<n;i++)if(boost[i]){
                if(i%2==rear){rows[i]--;gap=4;}
                else exits[i]++;
            }
            var turns=ShopTurns(exits,targets);
            int front=-6-turns.Max();
            for(int i=0;i<n;i++){
                var head=inputs[i];int y=targets[i],row=exits[i];
                // Stagger two banks. Each rear outlet runs through the
                // empty channel between the two adjacent front boxes.
                int left=i%2==rear?front-gap:front;
                int bend=front+2+turns[i];
                var box=Store(left,rows[i],head.parameters[0],true,true);
                BlueprintBuilding tail=null;
                if(boost[i])for(int k=-1;k<=0;k++){
                    var stub=ShopBelt(left+2,rows[i]+k,0);
                    if(tail!=null)Wire(tail,stub);
                    Arm(new End(box,1,-k),new End(stub,left+2),head.parameters[0]);
                    tail=stub;
                }
                var tip=ShopBelt(left+2,row,90);
                if(tail!=null)Wire(tail,tip);
                Arm(new End(box,1,boost[i]?-1:0),new End(tip,left+2),head.parameters[0]);
                if(row!=y){
                    tip=ShopRun(tip,bend,row);
                    tip=ShopRun(tip,bend,y);
                }
                ShopRun(tip,-3,y,head);head.parameters=new int[0];
            }
        }
    }
}


