using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass
{
    // For small unsprayed DAGs, place two opposing rows as a single unit.
    // Independent nets may share the ordinate but never a belt cell. Reuse
    // FloorLine for real socket geometry, inventory and final rate checks.
    internal sealed partial class FloorPlan
    {
        internal static List<FloorPlan> Facing(SupplyChain plan, Stock stock, Func<bool> stop, bool expand=false)
        {
            var result = new List<FloorPlan>();
            var stages = plan.Steps.OrderByDescending(n=>n.IsFinal).ToArray();
            if (stock.Dock!=0 || stock.Spray!=0 || stock.IntegratedMall || stock.RowSpan>0 ||
                stock.RowPolicy!=0 || stock.PreferHistory || stock.Routing>1 || stock.Outlet!=0 ||
                stages.Length<(expand?3:4) || stages.Length>(expand?18:12) || stages.Count(n=>n.IsFinal)!=1 ||
                stages.Sum(n=>n.Machines.Count)>(expand?28:15) || stages.Any(n=>n.Kind>1 || n.Kind<0 ||
                n.Machines.Count<1 || n.Gain!=1 || n.Import>0 || n.Recipe.Out.Length!=1 ||
                n.Recipe.In.Length>4 || n.Recipe.Out[0]!=n.Id)) return result;
            var trial=stock.Fresh();
            var solver=new FacingRows(stages,trial,stop,result,expand);
            solver.Solve();
            return result;
        }

        sealed class FacingRows
        {
            sealed class Net
            {
                internal int Source, Item;
                internal double Rate;
                internal int[] Users;
                internal int[] Groups;
                internal int Min, Max, Sides, Direction;
            }
            sealed class Placement
            {
                internal int[] X,Y;
                internal int Score, Order;
            }
            readonly Group[] groups;
            readonly List<Net> nets = new List<Net>();
            readonly List<Net> edges = new List<Net>();
            readonly List<FloorPlan> result;
            readonly Func<bool> stop;
            readonly int[] start, degree;
            readonly int[,] neighbours;
            readonly List<Placement> sites = new List<Placement>();
            readonly int arm;
            readonly double capacity;
            readonly Stock stock;
            readonly int total;
            int layouts, partitions, stepBudget, height, right;
            const int MaxSites=128;
            readonly List<Lane> lanes=new List<Lane>();
            readonly List<Link> links=new List<Link>();
            readonly List<Net> routes=new List<Net>();
            readonly int[,] sockets;
            readonly List<Tap> occupied=new List<Tap>();
            readonly List<int> levels=new List<int>();

            readonly bool expand;
            int nodes;
            bool Exhausted(){
                if(!expand)return false;
                if((++nodes&255)==0 && stop())throw new OperationCanceledException();
                return nodes>12000;
            }
            internal FacingRows(Need[] stages,Stock s,Func<bool> cancel,List<FloorPlan> output,bool expand)
            {
                this.expand=expand;
                result=output; stop=cancel; stock=s;
                capacity=.95*ArmTransport.Belt(s.Take(Stock.Belts));
                arm=s.Take(Stock.Arms);
                groups=stages.Select(n=>new Group{Stage=n,Count=n.Machines.Count,
                    Depth=1,Pitch=n.Kind==1?3:4,Radius=1}).ToArray();
                int count=groups.Length;
                start=new int[count]; degree=new int[count]; neighbours=new int[count,2];
                for(int i=0;i<count;i++){
                    start[i]=total; total+=groups[i].Count;
                }
                sockets=new int[total,4];
                foreach(int id in stages.Select(step=>step.Id).Concat(stages.SelectMany(step=>step.Recipe.In)).Distinct()){
                    int source=Array.FindIndex(stages,step=>step.Id==id);
                    var users=Enumerable.Range(0,count).Where(j=>stages[j].Recipe.In.Contains(id)).ToArray();
                    var n=new Net{Source=source,Item=id,Users=users,
                        Groups=source<0?users:new[]{source}.Concat(users).ToArray()};
                    n.Rate=source>=0?stages[source].Rate:users.Sum(j=>Flow(stages[j],id));
                    nets.Add(n);
                    if (Eligible(n,2)) edges.Add(n);
                }
            }
            static double Flow(Need n,int id){
                return n.Rate*n.Recipe.Qty[Array.IndexOf(n.Recipe.In,id)]/n.Recipe.Amount(n.Id);
            }
            bool Eligible(Net n,int span){
                return n.Source>=0 && n.Users.Length==1 && groups[n.Source].Count==1 &&
                    groups[n.Users[0]].Count==1 && n.Rate<=ArmTransport.Rate(stock,arm,span)+1e-7;
            }
            internal void Solve()
            {
                // Enumerate maximal paths formed by exclusive dependencies.
                // A branching output is never diverted to a direct link.
                if (nets.Any(n=>n.Rate>capacity && !Eligible(n,2))) return;
                Join(0);
                foreach(var site in sites.OrderBy(p=>p.Score).ThenBy(p=>p.Order)){
                    if(stop())throw new OperationCanceledException();
                    for(int i=0;i<groups.Length;++i)groups[i].X=site.X[i];
                    foreach(int spacing in new[]{6,5}){
                        height=spacing;right=0;
                        for(int i=0;i<groups.Length;++i){
                            groups[i].Y=site.Y[i]*height;
                            right=Math.Max(right,groups[i].X+groups[i].Width+1);
                        }
                        occupied.Clear();levels.Clear();Route();
                    }
                    if(result.Count>=6)break;
                }
                var ranked=result.OrderBy(a=>a.Cost).ToArray();
                result.Clear();result.AddRange(ranked);
            }

            void Join(int at)
            {
                if (layouts>=16000 || partitions>=40 || Exhausted()) return;
                if(at==edges.Count){
                    var used=new bool[groups.Length];
                    var chains=new List<int[]>();
                    for(int i=0;i<groups.Length;++i)if(!used[i] && degree[i]<2){
                        var chain=new List<int>();int a=i;
                        while(a>=0){
                            used[a]=true;chain.Add(a);
                            int next=-1;
                            for(int k=0;k<degree[a];k++)if(!used[neighbours[a,k]])next=neighbours[a,k];
                            a=next;
                        }
                        chains.Add(chain.ToArray());
                    }
                    if (chains.Count<2 || chains.Count>(expand?10:7) || used.Contains(false))return;
                    // Long rigid chains first. Put the final product in
                    // the first row to prune its reflected arrangements.
                    if(expand)chains=chains.OrderByDescending(c=>c.Contains(0)).ThenByDescending(c=>c.Sum(i=>groups[i].Count)).ToList();
                    partitions++;
                    Arrange(chains,0,0,0);
                    return;
                }
                var n=edges[at];int a0=n.Source,b0=n.Users[0];
                if(degree[a0]<2 && degree[b0]<2){
                    neighbours[a0,degree[a0]++]=b0;neighbours[b0,degree[b0]++]=a0;
                    Join(at+1);
                    degree[a0]--;degree[b0]--;
                }
                if(degree[a0]>=2 || degree[b0]>=2 ||
                    edges.Skip(at+1).Any(e=>e.Users[0]==b0 || e.Source==b0 || e.Users[0]==a0))
                    Join(at+1);
            }

            void Arrange(List<int[]> rows,int k,int column,int row)
            {
                if (layouts>=16000 || Exhausted())return;
                if(k==rows.Count){
                    if(row!=1 || groups[0].Y!=0)return;
                    if((++layouts & 255)==0 && stop())throw new OperationCanceledException();
                    Score();return;
                }
                int last=expand && k==0 ? 1 : rows.Count;
                for (int i=k;i<last;i++){
                    var chain=rows[i];rows[i]=rows[k];rows[k]=chain;
                    int cells=0;
                    foreach(int j in chain) cells+=groups[j].Count;
                    int slack=expand?Math.Max(1,total/6):0;
                    int limit=(total+1)/2+slack;
                    if(column+cells<=limit){
                        for(int dir=0;dir<(chain.Length==1?1:2);dir++){
                            int x=column*4+1;
                            for(int j=0;j<chain.Length;j++){
                                int a=chain[dir==0?j:chain.Length-1-j];
                                groups[a].X=x; groups[a].Y=row;
                                x+=groups[a].Count*4;
                            }
                            if(row==0 && column+cells>=total/2-slack)Arrange(rows,k+1,0,1);
                            if(column+cells<limit || row==1)Arrange(rows,k+1,column+cells,row);
                        }
                    }
                    rows[k]=rows[i];rows[i]=chain;
                }
            }

            bool Horizontal(Net n){
                if(n.Source<0 || n.Users.Length!=1)return false;
                var a=groups[n.Source];var b=groups[n.Users[0]];
                return a.Y==b.Y && Math.Abs(a.X-b.X)==4 && Eligible(n,2);
            }

            // Lower bound on run length and bus demand before socket search.
            void Score()
            {
                int estimate=0;
                foreach(var n in nets){
                    if (Horizontal(n))continue;
                    int lo=999,hi=-999,sides=0;
                    foreach(int j in n.Groups){
                        var g=groups[j];lo=Math.Min(lo,g.X);hi=Math.Max(hi,g.X+g.Width);
                        sides|=1<<g.Y;
                    }
                    if(n.Source>=0 && n.Users.Length>0){
                        var a=groups[n.Source];
                        if(lo<a.X-1 && hi>a.X+a.Width+1)return;
                    }else estimate+=Math.Min(lo,(total+1)/2*4-1-hi);
                    estimate+=hi-lo+(sides==3?2:0);
                }
                if(sites.Count==MaxSites && estimate>=sites[MaxSites-1].Score)return;
                var p=new Placement{Score=estimate,Order=layouts,
                    X=groups.Select(g=>g.X).ToArray(),Y=groups.Select(g=>g.Y).ToArray()};
                int i=sites.FindIndex(q=>q.Score>estimate);
                sites.Insert(i<0?sites.Count:i,p);
                if(sites.Count>MaxSites)sites.RemoveAt(MaxSites);
            }

            void Route()
            {
                links.Clear(); lanes.Clear(); routes.Clear();
                Array.Clear(sockets,0,sockets.Length);
                foreach(var n in nets){
                    if(n.Source>=0 && n.Users.Length==1){
                        var a=groups[n.Source];var b=groups[n.Users[0]];
                        int side=Horizontal(n) ? (a.X<b.X?1:3) :
                            height==5 && a.X==b.X && a.Y!=b.Y && Eligible(n,3) ? (a.Y<b.Y?0:2) : -1;
                        if(side>=0){
                            links.Add(new Link{From=n.Source,To=n.Users[0],Rate=n.Rate,Side=side});
                            sockets[start[n.Source],side]|=2;
                            sockets[start[n.Users[0]],(side+2)%4]|=2;
                            continue;
                        }
                    }
                    if(n.Rate>capacity)return;
                    n.Min=999;n.Max=0;n.Sides=0;n.Direction=0;
                    foreach(int j in n.Groups){
                        var g=groups[j];
                        n.Min=Math.Min(n.Min,g.X);n.Max=Math.Max(n.Max,g.X+g.Width);
                        n.Sides|=g.Y==0 ? 1:2;
                    }
                    if(n.Source>=0 && n.Users.Length>0){
                        var a=groups[n.Source];
                        n.Direction=n.Min<a.X-1 ? -1 : n.Max>a.X+a.Width+1 ? 1 : 0;
                    }
                    routes.Add(n);
                }
                routes.Sort((a,b)=>{
                    int delta=(b.Sides==3?1:0)-(a.Sides==3?1:0);
                    if(delta!=0)return delta;
                    delta=(b.Max-b.Min)-(a.Max-a.Min);
                    return delta!=0?delta:a.Item.CompareTo(b.Item);
                });
                stepBudget=480;
                Assign(0);
            }

            // Each side can reach at most three tracks. Assign a continuous
            // directed interval and reserve opposite pickup paths as well
            // as the distinct machine and belt sockets.
            bool Assign(int index)
            {
                if(index==routes.Count){
                    int l=0,r=right,b=-1,t=height+1,length=0;
                    foreach(var a in lanes){
                        l=Math.Min(l,Math.Min(a.Start,a.End));r=Math.Max(r,Math.Max(a.Start,a.End));
                        b=Math.Min(b,a.Level);t=Math.Max(t,a.Level);length+=a.Cost;
                    }
                    var map=new FloorPlan{Groups=groups.Select(g=>g.Copy()).ToArray(),
                        Links=links.ToArray(),Lanes=lanes.ToArray(),Cost=(r-l+1)*(t-b+1)+length*2};
                    result.Add(map);
                    return true;
                }
                var n=routes[index];
                bool input=n.Source<0, output=n.Users.Length==0;
                int sign=n.Sides==2?-1:1, origin=sign>0?0:height;
                int near=(n.Min+n.Max<=right)==input ? 1 : -1;
                for(int pass=0;pass<6;pass++){
                    bool inside=pass%2!=0;
                    if(n.Sides==3 && !inside)continue;
                    int level=origin+sign*(inside?1:-1)*(2+pass/2);
                    if(n.Sides==3 && level>height-2)continue;
                    for(int side=0;side<(n.Direction==0?2:1);side++){
                        int dir=n.Direction!=0?n.Direction:side==0?near:-near;
                        int lo=n.Min+1,hi=n.Max-1;
                        if(input && dir>0 || output && dir<0)lo=-99;
                        if(input && dir<0 || output && dir>0)hi=999;
                        if(Overlap(level,lo,hi))continue;
                        if(--stepBudget<0)return false;
                        var lane=new Lane{Item=n.Item,Rate=n.Rate,Level=level,Input=input,Output=output};
                        if(Taps(n,lane,dir,index,0,0,-999,999,-999))return true;
                    }
                }
                return false;
            }

            bool Overlap(int y,int lo,int hi)
            {
                foreach(var a in lanes){
                    if(a.Level!=y)continue;
                    int l=Math.Min(a.Start,a.End),r=Math.Max(a.Start,a.End);
                    if(a.Input && a.Start<a.End || a.Output && a.Start>a.End)l=-99;
                    if(a.Input && a.Start>a.End || a.Output && a.Start<a.End)r=999;
                    if(lo<=r+1 && hi>=l-1)return true;
                }
                return false;
            }
            bool Taps(Net n,Lane lane,int dir,int index,int k,int u,int last,int low,int high)
            {
                if(stepBudget<0)return false;
                if(k==n.Groups.Length){
                    if(lane.Input)low--;
                    if(lane.Output)high++;
                    if(high<=low)return false;
                    lane.Start=dir*low;lane.End=dir*high;
                    int lo=dir>0?low:-high,hi=dir>0?high:-low;
                    if(lane.Input && dir>0 || lane.Output && dir<0)lo=-99;
                    if(lane.Input && dir<0 || lane.Output && dir>0)hi=999;
                    if(Overlap(lane.Level,lo,hi))return false;
                    lanes.Add(lane);
                    if(Assign(index+1))return true;
                    lanes.RemoveAt(lanes.Count-1);
                    return false;
                }
                int j=n.Groups[k];
                var g=groups[j];int id=start[j]+u;
                bool supply=j==n.Source;
                int side=lane.Level>g.Y?0:2;
                int span=Math.Abs(lane.Level-g.Y)-1;
                double demand=(supply?n.Rate:Flow(g.Stage,n.Item))/g.Count;
                if(span<1 || span>3 || demand>ArmTransport.Rate(stock,arm,span,supply)+1e-7)return false;
                for(int turn=0;turn<3;turn++){
                    int dx=turn==0?0:(turn==1?1:-1)*dir*(supply?-1:1);
                    int x=g.At(u)+dx,pos=x*dir,bit=1<<(dx+1);
                    if(!supply && pos<=last || (sockets[id,side]&bit)!=0)continue;
                    bool hit=false;
                    for(int p=0;p<occupied.Count;p++){
                        var other=occupied[p];
                        if(other.Along!=x)continue;
                        if(lane.Level==levels[p] || other.Side!=side &&
                            (side==0 ? lane.Level>=levels[p] : lane.Level<=levels[p])){hit=true;break;}
                    }
                    if(hit)continue;
                    var tap=new Tap{Index=id,Side=side,Shift=side==0?dx:-dx,Along=x,
                        Supply=supply,Rate=demand,Ports=1};
                    sockets[id,side]|=bit;
                    lane.Taps.Add(tap);occupied.Add(tap);levels.Add(lane.Level);
                    bool more=u+1<g.Count;
                    if(Taps(n,lane,dir,index,more?k:k+1,more?u+1:0,supply?Math.Max(last,pos):last,
                            Math.Min(low,pos),Math.Max(high,pos)))return true;
                    sockets[id,side]^=bit;
                    lane.Taps.RemoveAt(lane.Taps.Count-1);
                    occupied.RemoveAt(occupied.Count-1);levels.RemoveAt(levels.Count-1);
                    if(--stepBudget<0)return false;
                }
                return false;
            }
        }
    }
}
