using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // Away from the equator the grid has only a few rows between two steps
    // in its width. A shop that is too tall for them stands in several
    // blocks side by side. Each block has its own belts and inlets and makes
    // its own share of the common parts, so nothing crosses between blocks.
    internal sealed partial class Layout {
        sealed class ShopBlock {
            internal readonly List<Need> Steps=new List<Need>();
            internal Dictionary<int,double> Incoming;
            internal int Imports;
            // Finished goods wait beside their machine, not north and south
            // of it. That is longer, but eight rows lower.
            internal bool SideShelves;
            // Real size of the block, once it has been drawn on trial.
            internal int Parts,Towers;
            // Why the usual form could not be drawn at all, such as a box
            // out of range. Its height is not to blame then.
            internal string Problem;
            readonly Dictionary<int,double> share=new Dictionary<int,double>();
            readonly Dictionary<int,List<Request>> jobs=new Dictionary<int,List<Request>>();

            internal double Share(int id){double v;return share.TryGetValue(id,out v)?v:1;}
            internal List<Request> Jobs(Need n){List<Request> own;return jobs.TryGetValue(n.Id,out own)?own:n.Machines;}
            internal int Machines {get{return Steps.Sum(n=>Jobs(n).Count);}}

            internal static ShopBlock Whole(SupplyChain plan,ShopDemand demand){
                var b=new ShopBlock{Incoming=demand.Incoming,Imports=plan.Active.Count(n=>n.Import>1e-7)};
                b.Steps.AddRange(plan.Steps);
                return b;
            }
            // Only these goods, with the parts they need. Whole recipe runs
            // are counted per block, as each one works for itself.
            internal static ShopBlock For(SupplyChain plan,ShopDemand demand,ICollection<int> goods){
                var b=new ShopBlock{Incoming=new Dictionary<int,double>()};
                var total=new Dictionary<int,double>();
                foreach(int id in goods)total[id]=demand.Goals[id];
                foreach(var n in plan.Steps){
                    double want=PlantBalance.At(total,n.Id);
                    if(want<=1e-9)continue;
                    b.Steps.Add(n);
                    double part=Math.Min(1,want/demand.Total[n.Id]);
                    b.share[n.Id]=part;
                    int count=Math.Max(1,(int)Math.Ceiling(n.Machines.Count*part-1e-6));
                    if(count!=n.Machines.Count)b.jobs[n.Id]=n.Machines.Take(count).ToList();
                    double cycles=want/(n.Gain*n.Recipe.Amount(n.Id));
                    if(demand.Batch)cycles=Math.Ceiling(cycles-1e-8);
                    for(int i=0;i<n.Recipe.In.Length;i++)Plan.Add(total,n.Recipe.In[i],cycles*n.Recipe.Qty[i]);
                }
                foreach(var p in demand.Incoming){
                    double want=PlantBalance.At(total,p.Key);
                    if(want>1e-9)b.Incoming[p.Key]=demand.Batch?want:p.Value*want/demand.Total[p.Key];
                }
                b.Imports=b.Incoming.Count;
                return b;
            }
        }
        // A compact ready-made sheet cannot be cut into blocks. Use it on a
        // low site only when it happens to fit there.
        Draft ShopStarter(SupplyChain plan,ChainSheets sheets,int limit,Func<bool> stop){
            if(s.FitShop||s.Inlets!=null)return null;
            if(s.SiteHeight<=0)return ShelfRows(plan,sheets,limit,stop)??FastStarter(plan,sheets);
            var trial=new Layout(s.Fresh());
            var draft=trial.ShelfRows(plan,sheets,limit,stop)??trial.FastStarter(plan,sheets);
            if(draft!=null&&draft.Pages.All(p=>ChainSheets.FitsPage(p,s)))return draft;
            sheets.ShelfAlternatives=null;
            return null;
        }
        int RowsUsed(){
            double low=double.MaxValue,high=double.MinValue;
            foreach(var b in parts){
                low=Math.Min(low,Math.Min(b.localOffset_y,b.localOffset_y2));
                high=Math.Max(high,Math.Max(b.localOffset_y,b.localOffset_y2));
            }
            return (int)Math.Ceiling(high-Math.Floor(low)-1e-6)+1;
        }
        // Draw a block on trial. It keeps its size when it is low enough.
        bool LowEnough(ShopBlock block,SupplyChain plan){
            foreach(bool side in new[]{false,true}){
                block.SideShelves=side;
                var trial=new Layout(s.Fresh());
                var sheets=new ChainSheets(s.Facilities){Joined=true,IntegratedMall=true,Bots=s.Mode==2};
                try{
                    trial.DrawShop(block,plan,sheets,new StripInfo{Orders=new List<Request>()});
                    if(trial.RowsUsed()>s.SiteHeight)continue;
                    block.Parts=trial.parts.Count;
                    block.Towers=trial.parts.Count(b=>Tower(b.itemId));
                    return true;
                }catch(InvalidOperationException ex){if(!side)block.Problem=ex.Message;}
                catch(System.IO.InvalidDataException ex){if(!side)block.Problem=ex.Message;}
            }
            return false;
        }
        // A tower is dear, and every inlet is one more thing to supply.
        const int TowerCost=40,InletCost=10;
        static int BlockCost(ShopBlock b){return b.Parts+b.Towers*TowerCost+b.Incoming.Count*InletCost;}
        // The same from the materials alone, to pick what is worth drawing.
        int BlockGuess(ShopBlock b){
            int stations=b.Incoming.Keys.Count(id=>InletPolicy.TowerFeed(s,id)),slots=s.Dock==2&&!s.DockWarper?5:4;
            return 24+7*b.Machines+(stations+slots-1)/slots*TowerCost+(InletCost+8)*b.Incoming.Count;
        }
        List<ShopBlock> ShopBlocks(SupplyChain plan,ShopDemand demand){
            var whole=ShopBlock.Whole(plan,demand);
            var one=new List<ShopBlock>{whole};
            if(s.SiteHeight<=0)return one;
            if(LowEnough(whole,plan)&&!whole.SideShelves)return one;
            if(s.ShopPattern==Stock.SplitBranches)throw new InvalidOperationException("分块超市不能再分路");
            // Goods that are made from one another stay together.
            var finals=plan.Steps.Where(n=>n.IsFinal).ToList();
            var root=finals.ToDictionary(n=>n.Id,n=>n.Id);
            Func<int,int> find=id=>{while(root[id]!=id)id=root[id];return id;};
            foreach(var n in finals)
                foreach(var step in ShopBlock.For(plan,demand,new[]{n.Id}).Steps.Where(q=>q.IsFinal))
                    root[find(step.Id)]=find(n.Id);
            var groups=finals.GroupBy(n=>find(n.Id)).Select(g=>g.Select(n=>n.Id).ToList()).ToList();
            var known=new Dictionary<string,ShopBlock>();
            var good=new Dictionary<ShopBlock,bool>();
            Func<IEnumerable<int>,ShopBlock> get=goods=>{
                var ids=goods.OrderBy(i=>i).ToArray();
                string key=string.Join(",",ids);
                ShopBlock b;
                if(!known.TryGetValue(key,out b))known[key]=b=ShopBlock.For(plan,demand,ids);
                return b;
            };
            Func<ShopBlock,bool> fits=b=>{
                bool ok;
                return good.TryGetValue(b,out ok)?ok:good[b]=LowEnough(b,plan);
            };
            foreach(var g in groups){
                if(fits(get(g)))continue;
                // Name the product at the end of the chain. The rest of the
                // group only serves it.
                var block=get(g);
                if(block.Problem!=null)throw new InvalidOperationException(block.Problem);
                int last=g.First(id=>!block.Steps.Any(n=>n.IsFinal&&n.Recipe.In.Contains(id)));
                throw new SiteTooSmall(s.Name(last)+" 的工序太多，"+(s.Zone==null?"高过场地":"放不进南北纬 "+s.Zone.Name)+"。请"+
                    (block.Incoming.Keys.All(ShopPlanner.Raw)?"改用零件进料，":"去掉它，")+"或换个纬度。");
            }
            // Join the pair that saves most, as long as it still fits. Draw
            // only the most promising ones.
            while(groups.Count>1){
                var pairs=new List<int[]>();
                for(int i=0;i<groups.Count;i++)for(int j=i+1;j<groups.Count;j++)
                    pairs.Add(new[]{BlockGuess(get(groups[i]))+BlockGuess(get(groups[j]))-BlockGuess(get(groups[i].Concat(groups[j]))),i,j});
                int[] best=null;int saved=0,drawn=0;
                foreach(var p in pairs.OrderByDescending(p=>p[0])){
                    if(drawn>=16||p[0]<=0)break;
                    var both=get(groups[p[1]].Concat(groups[p[2]]));
                    if(!fits(both))continue;
                    drawn++;
                    int v=BlockCost(get(groups[p[1]]))+BlockCost(get(groups[p[2]]))-BlockCost(both);
                    if(v>saved){saved=v;best=p;}
                }
                if(best==null)break;
                groups[best[1]].AddRange(groups[best[2]]);
                groups.RemoveAt(best[2]);
            }
            // Then move single goods to a block that already has their parts.
            for(int pass=0;pass<3;pass++){
                bool moved=false;
                foreach(var n in finals){
                    var from=groups.First(g=>g.Contains(n.Id));
                    var set=from.Where(id=>find(id)==find(n.Id)).ToList();
                    if(set[0]!=n.Id)continue;
                    var rest=from.Except(set).ToList();
                    if(rest.Count>0&&!fits(get(rest)))continue;
                    int before=BlockCost(get(from))-(rest.Count==0?0:BlockCost(get(rest)));
                    List<int> to=null;int gain=0;
                    foreach(var g in groups.Where(g=>g!=from).OrderBy(g=>BlockGuess(get(g.Concat(set)))-BlockGuess(get(g))).Take(4)){
                        var next=get(g.Concat(set));
                        if(!fits(next))continue;
                        int v=before-(BlockCost(next)-BlockCost(get(g)));
                        if(v>gain){gain=v;to=g;}
                    }
                    if(to==null)continue;
                    to.AddRange(set);from.RemoveAll(set.Contains);moved=true;
                    if(from.Count==0)groups.Remove(from);
                }
                if(!moved)break;
            }
            var blocks=groups.Select(g=>get(g)).ToList();
            return whole.Parts==0||blocks.Sum(b=>BlockCost(b))<BlockCost(whole)?blocks:one;
        }
        // Half the width of a part in the narrowest cells of the site.
        double HalfWidth(BlueprintBuilding b){
            if(Stock.IsBelt(b.itemId))return .5;
            double cell=s.Zone==null?Latitude.Row:s.Zone.Narrowest;
            return Latitude.Body(b.itemId).Select(p=>p[2]+Math.Abs(p[0])).DefaultIfEmpty(0).Max()/cell;
        }
        void JoinBlocks(List<ShopBlock> blocks,SupplyChain plan,ChainSheets sheets,StripInfo record){
            var drawn=new List<Layout>();
            foreach(var block in blocks){
                var piece=new Layout(s);
                piece.DrawShop(block,plan,sheets,record);
                drawn.Add(piece);
            }
            one=sheets;
            int tallest=drawn.Max(d=>d.RowsUsed());
            double cell=s.Zone==null?Latitude.Row:s.Zone.Narrowest;
            double edge=0;
            foreach(var piece in drawn){
                shortShop|=piece.shortShop;
                double left=piece.parts.Min(b=>Math.Min(b.localOffset_x,b.localOffset_x2)-HalfWidth(b));
                int low=(int)Math.Floor(piece.parts.Min(b=>Math.Min(b.localOffset_y,b.localOffset_y2)));
                int dy=(tallest-piece.RowsUsed())/2-low,dx=0;
                if(parts.Count>0){
                    // Belts from outside turn into the open inlets from the
                    // north and the south. Leave them a column each.
                    int open=piece.OpenHeads().Count;
                    dx=(int)Math.Ceiling(edge-left)+(open==0?1:Math.Max(3,open/2+2));
                    foreach(var a in parts.Where(b=>Tower(b.itemId)))foreach(var b in piece.parts.Where(b=>Tower(b.itemId))){
                        double gap=a.itemId==GameIds.ILS||b.itemId==GameIds.ILS?29.1:15.1;
                        double y=(b.localOffset_y+dy-a.localOffset_y)*Latitude.Row;
                        if(Math.Abs(y)<gap)dx=Math.Max(dx,(int)Math.Ceiling(a.localOffset_x-b.localOffset_x+Math.Sqrt(gap*gap-y*y)/cell));
                    }
                }
                bool first=parts.Count==0;
                foreach(var b in piece.parts){
                    b.index=parts.Count;
                    b.localOffset_x+=dx;b.localOffset_x2+=dx;
                    b.localOffset_y+=dy;b.localOffset_y2+=dy;
                    parts.Add(b);
                }
                if(!first)Approaches(piece.OpenHeads(),(int)Math.Floor(left+.5)+dx,(x,y)=>approach.Add(GridKey(x,y))||true,-2,tallest+2);
                edge=parts.Max(b=>Math.Max(b.localOffset_x,b.localOffset_x2)+HalfWidth(b));
            }
            foreach(var b in parts){
                if(b.inputObj!=null)b.tempInputObjIdx=b.inputObj.index;
                if(b.outputObj!=null)b.tempOutputObjIdx=b.outputObj.index;
            }
            if(parts.Max(b=>b.localOffset_x)-parts.Min(b=>b.localOffset_x)>950)
                throw new InvalidOperationException("一体超市过大，请减少建筑种类或调低目标。");
            sheets.TowerIn=parts.Any(b=>Tower(b.itemId));
            sheets.Bots=parts.Any(b=>b.itemId==GameIds.Dispenser);
        }
        // Cells kept free for the belts that come in from outside.
        readonly HashSet<int> approach=new HashSet<int>();
        List<BlueprintBuilding> OpenHeads(){return OpenHeads(parts);}
        static List<BlueprintBuilding> OpenHeads(IEnumerable<BlueprintBuilding> all){
            var fed=new HashSet<BlueprintBuilding>(all.Where(b=>b.outputObj!=null).Select(b=>b.outputObj));
            return all.Where(b=>Stock.IsBelt(b.itemId)&&b.parameters!=null&&b.parameters.Length>1&&b.parameters[0]>0&&
                b.outputObj!=null&&b.inputObj==null&&!fed.Contains(b)).ToList();
        }
        // The upper inlets are reached from the north, the lower ones from
        // the south. Each takes its own column west of the block, the outer
        // ones the nearest, so none has to cross another.
        static bool Approaches(List<BlueprintBuilding> heads,int west,Func<int,int,bool> free,int low,int high){
            var rows=heads.OrderByDescending(b=>b.localOffset_y).ToList();
            for(int i=0;i<rows.Count;i++){
                bool north=i<(rows.Count+1)/2;
                int x=(int)rows[i].localOffset_x,y=(int)rows[i].localOffset_y,turn=west-1-(north?i:rows.Count-1-i);
                for(int c=x-1;c>=turn;c--)if(!free(c,y))return false;
                for(int r=y;north?r<=high:r>=low;r+=north?1:-1)if(!free(turn,r))return false;
            }
            return true;
        }
        // Belts from outside reach every inlet: straight from the west, or
        // between two blocks from the north and the south.
        internal static bool ShopEnds(BlueprintData page){
            bool[] incoming;
            var blocked=Occupied(page,out incoming);
            int top=page.dragBoxSize_y-1;
            foreach(var bank in OpenHeads(page.buildings).GroupBy(b=>(int)b.localOffset_x)){
                var heads=bank.ToList();
                if(heads.All(b=>Enumerable.Range(0,bank.Key).All(x=>!blocked.Contains(GridKey(x,(int)b.localOffset_y)))))continue;
                if(!Enumerable.Range(0,20).Any(k=>Approaches(heads,bank.Key-k,(x,y)=>x<0||!blocked.Contains(GridKey(x,y)),0,top)))return false;
            }
            return true;
        }
    }
}
