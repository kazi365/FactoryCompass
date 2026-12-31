using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    internal sealed partial class Layout {
        // The sections of a shop are first put down as rectangles with aisles of
        // one width, and a third of the sheet is aisle. From there sections are
        // moved, alone or with all that lie beyond a line. The belts between them
        // get longer or shorter with them, only those in the way are laid again,
        // and what makes the sheet smaller stays.
        // The numbers are measured on 14 shops: batches of 12 and more rounds took
        // twice as long for one or two per cent less ground.
        const int TightRounds=80,TightBatch=6,TightPatience=28,TightAnswers=4;
        static readonly int[] TightSteps={1,2,3,5,8,12};
        // Room on the outside is only won once all sections there have moved. Until
        // then a section that goes further in is worth something by itself.
        const double Inward=.25;

        // The box of a building that the game checks, in metres.
        internal sealed class SolidBody { internal double X,Y; internal LatitudeBox Box; }
        // Cells within which two bodies can touch.
        const int BodiesReach=12;
        static IEnumerable<SolidBody> SolidBodies(BlueprintBuilding b,int dx,int dy){
            if(Stock.IsBelt(b.itemId)||Stock.IsArm(b.itemId))yield break;
            int turn=((int)Math.Round(b.yaw/90)%4+4)%4,c=turn==0?1:turn==2?-1:0,s=turn==1?1:turn==3?-1:0;
            foreach(var k in Latitude.Body(b.itemId))yield return new SolidBody{X=b.localOffset_x+dx,Y=b.localOffset_y+dy,
                Box=new LatitudeBox{E=k[0]*c+k[1]*s,N=k[1]*c-k[0]*s,W=turn%2==1?k[3]:k[2],H=turn%2==1?k[2]:k[3],Low=k[4],High=k[5]}};
        }
        // Whether two bodies so many cells apart may touch where cells are this
        // narrow. The bounds are those by which LatitudeFit picks its pairs.
        static bool Meet(SolidBody a,SolidBody b,double dx,double dy,double cell){
            var p=a.Box;var q=b.Box;
            return p.Low<q.High&&q.Low<p.High&&
                Math.Abs(dx*cell+q.E-p.E)<p.W+q.W+(p.H+q.H)*LatitudeFit.Lean(dx)+.05&&
                Math.Abs(dy*Latitude.Row+q.N-p.N)<p.H+q.H+(p.W+q.W)*LatitudeFit.Lean(dx)+LatitudeFit.Bend(dx)+.05;
        }

        // Sections may reach into each other's corners, but no cell twice.
        static bool Apart(List<List<SectionForm>> shapes,SectionPacking.Plan plan,double cell){
            var taken=new bool[plan.Across*plan.Tall];
            for(int i=0;i<shapes.Count;i++){
                var s=plan.Spots[i];
                foreach(var c in shapes[i][s.Shape].Cells){
                    int at=(s.Y+c[1])*plan.Across+s.X+c[0];
                    if(taken[at])return false;
                    taken[at]=true;
                }
            }
            for(int i=0;i<shapes.Count;i++)for(int j=0;j<i;j++){
                var s=plan.Spots[i];var t=plan.Spots[j];var f=shapes[i][s.Shape];var g=shapes[j][t.Shape];
                if(s.X>t.X+g.Wide+BodiesReach||t.X>s.X+f.Wide+BodiesReach||s.Y>t.Y+g.High+BodiesReach||t.Y>s.Y+f.High+BodiesReach)continue;
                foreach(var a in f.Solid){
                    double x=s.X+a.X-t.X,y=s.Y+a.Y-t.Y;
                    if(x<-BodiesReach||y<-BodiesReach||x>g.Wide+BodiesReach||y>g.High+BodiesReach)continue;
                    foreach(var b in g.Solid)
                        if(Math.Abs(b.X-x)<=BodiesReach&&Math.Abs(b.Y-y)<=BodiesReach&&Meet(a,b,b.X-x,b.Y-y,cell))return false;
                }
            }
            return true;
        }

        static SectionPacking.Plan FromCorner(List<List<SectionForm>> shapes,SectionPacking.Spot[] spots){
            int x=spots.Min(s=>s.X),y=spots.Min(s=>s.Y);
            var moved=spots.Select(s=>new SectionPacking.Spot{Shape=s.Shape,X=s.X-x,Y=s.Y-y}).ToArray();
            return new SectionPacking.Plan{Spots=moved,
                Across=moved.Select((s,i)=>s.X+shapes[i][s.Shape].Wide).Max(),Tall=moved.Select((s,i)=>s.Y+shapes[i][s.Shape].High).Max()};
        }

        static double Pull(List<List<SectionForm>> shapes,SectionSite site){
            double all=0,x=0,y=0;
            for(int i=0;i<shapes.Count;i++){
                var f=shapes[i][site.Plan.Spots[i].Shape];
                double ground=(double)f.Wide*f.High;
                all+=ground;x+=ground*(2*site.Plan.Spots[i].X+f.Wide);y+=ground*(2*site.Plan.Spots[i].Y+f.High);
            }
            return site.Cost+Inward*(x/all*site.Plan.Tall+y/all*site.Plan.Across);
        }

        // Sections keep their shape. Another one hands on its goods at another
        // pace, and shops with changed shapes waited twice as long.
        static SectionPacking.Spot[] Moved(List<List<SectionForm>> shapes,SectionPacking.Plan plan,Random dice){
            var spots=(SectionPacking.Spot[])plan.Spots.Clone();
            int n=spots.Length,i=dice.Next(n),step=TightSteps[dice.Next(TightSteps.Length)],kind=dice.Next(20);
            if(kind<10){
                // Everything beyond the near side of one section.
                bool across=dice.Next(2)==0;
                int from=across?spots[i].X:spots[i].Y;
                for(int j=0;j<n;j++){
                    if(across&&spots[j].X>=from)spots[j].X-=step;
                    if(!across&&spots[j].Y>=from)spots[j].Y-=step;
                }
            }else if(kind<16){
                int way=dice.Next(6);
                if(way<2)spots[i].X-=step;
                else if(way<4)spots[i].Y-=step;
                else if(way==4)spots[i].X+=step;
                else spots[i].Y+=step;
            }else if(kind<19){
                // Anywhere on the ground that is there.
                var f=shapes[i][spots[i].Shape];
                spots[i].X=dice.Next(Math.Max(1,plan.Across-f.Wide+1));
                spots[i].Y=dice.Next(Math.Max(1,plan.Tall-f.High+1));
            }else{
                int j=dice.Next(n),x=spots[i].X,y=spots[i].Y;
                spots[i].X=spots[j].X;spots[i].Y=spots[j].Y;
                spots[j].X=x;spots[j].Y=y;
            }
            return spots;
        }

        // A few steps on the way to the smallest one, which is the first.
        // The dice always fall the same, so the same shop is drawn alike.
        internal static List<SectionSite> Tighten(List<List<SectionForm>> shapes,SectionSite site,HashSet<int> made,int rows,double cell,Func<bool> stop){
            var dice=new Random(1);
            double before=site.Cost,value=Pull(shapes,site);
            var seen=new HashSet<string>();var steps=new List<SectionSite>();
            Func<SectionPacking.Plan,bool,SectionSite,SectionSite> route=(plan,patient,prior)=>{
                try{return RouteSections(shapes,plan,made,rows,patient,prior);}
                catch(InvalidOperationException){return null;}
                catch(InvalidDataException){return null;}
            };
            for(int round=0,idle=0;round<TightRounds&&idle<TightPatience;round++){
                if(stop!=null&&stop())throw new OperationCanceledException();
                var plans=new List<SectionPacking.Plan>();
                for(int tries=0;plans.Count<TightBatch&&tries<40*TightBatch;tries++){
                    var plan=FromCorner(shapes,Moved(shapes,site.Plan,dice));
                    if(plan.Tall>rows+4||(double)plan.Across*plan.Tall>1.02*site.Plan.Across*site.Plan.Tall||
                        !Apart(shapes,plan,cell)||!TowersApart(shapes,plan))continue;
                    if(seen.Add(string.Join(" ",plan.Spots.Select(s=>s.X+","+s.Y).ToArray())))plans.Add(plan);
                }
                var from=site;
                var best=Workers.Map(plans.Count,i=>route(plans[i],false,from)).Where(x=>x!=null).OrderBy(x=>Pull(shapes,x)).FirstOrDefault();
                if(best==null||Pull(shapes,best)>=value-1e-6){idle++;continue;}
                site=best;value=Pull(shapes,best);steps.Add(best);
                idle=0;seen.Clear();
            }
            if(steps.Count==0)return steps;
            // Belts that never had to move may still go round what is gone.
            var clean=route(site.Plan,true,null);
            if(clean!=null)steps.Add(clean);
            double last=steps.Min(x=>x.Cost);
            return Enumerable.Range(0,TightAnswers).Select(k=>last+(before-last)*k/TightAnswers)
                .Select(cost=>steps.OrderBy(x=>Math.Abs(x.Cost-cost)).First()).Distinct().ToList();
        }

        // Moves the end of a way by some cells along one axis: its longest straight
        // piece along that axis gets longer or shorter, the rest keeps its form.
        internal static List<float[]> StretchWay(List<float[]> way,int axis,int by){
            if(way==null||by==0)return way;
            int best=-1,end=0,most=0;
            for(int i=0;i+1<way.Count;i++){
                float step=way[i+1][axis]-way[i][axis];
                if(Math.Abs(step)!=1||way[i][2]!=way[i+1][2]||way[i][2]!=(int)way[i][2])continue;
                int j=i+1;
                while(j+1<way.Count&&way[j+1][2]==way[i][2]&&way[j+1][axis]-way[j][axis]==step)j++;
                // One straight cell stays before and after a ramp.
                bool ramps=i>0&&way[i-1][2]!=way[i][2]&&j+1<way.Count&&way[j+1][2]!=way[j][2];
                int length=j-i+(int)step*by;
                if(length>=(ramps?2:1)&&length>most){best=i;end=j;most=length;}
                i=j-1;
            }
            if(best<0)return null;
            var next=way.Take(best+1).ToList();
            float along=way[best+1][axis]-way[best][axis];
            for(int k=1;k<most;k++){var c=(float[])way[best].Clone();c[axis]+=along*k;next.Add(c);}
            foreach(var c in way.Skip(end)){var d=(float[])c.Clone();d[axis]+=by;next.Add(d);}
            return next;
        }

        // Lays the belts of an earlier drawing on the board, stretched to where
        // their sections stand now.
        static void KeepWays(SectionSite prior,SectionSite site,PatchBoard board,List<PatchBoard.Gap> paths){
            Func<SectionPort,int> name=p=>p==null?-1:p.Section*100000+p.Part;
            var old=prior.Links.ToDictionary(l=>Tuple.Create(name(l.From),name(l.To)));
            Func<int,int[]> shift=i=>new[]{
                site.RimX+site.Plan.Spots[i].X-prior.RimX-prior.Plan.Spots[i].X,site.RimY+site.Plan.Spots[i].Y-prior.RimY-prior.Plan.Spots[i].Y};
            int across=prior.Plan.Across+2*prior.RimX,tall=prior.Plan.Tall+2*prior.RimY;
            int wider=site.Plan.Across+2*site.RimX-across,taller=site.Plan.Tall+2*site.RimY-tall;
            for(int i=0;i<paths.Count;i++){
                var link=site.Links[i];SectionLink was;
                if(!old.TryGetValue(Tuple.Create(name(link.From),name(link.To)),out was)||was.Cells.Count==0)continue;
                var from=link.From==null?null:shift(link.From.Section);
                var to=link.To==null?null:shift(link.To.Section);
                if(from==null||to==null){
                    // The other end lies on the rim and goes along with it.
                    var rim=(int[])(from??to).Clone();
                    var c=from==null?was.Cells[0]:was.Cells[was.Cells.Count-1];
                    if(c[0]==0)rim[0]=0;
                    else if(c[0]==across-1)rim[0]=wider;
                    else if(c[1]==0)rim[1]=0;
                    else if(c[1]==tall-1)rim[1]=taller;
                    else continue;
                    if(from==null)from=rim;else to=rim;
                }
                var cells=was.Cells.Select(c=>new[]{c[0]+from[0],c[1]+from[1],c[2]}).ToList();
                cells=StretchWay(StretchWay(cells,0,to[0]-from[0]),1,to[1]-from[1]);
                if(cells!=null)board.Keep(paths[i],cells);
            }
        }
    }

    public sealed partial class ChainSheets {
        // The same sections once more, drawn together as far as they go.
        internal Func<Func<bool>,List<Func<ChainSheets>>> Closer;
        internal sealed class Rival {
            internal ChainSheets Set;
            internal SupplyChain Chain;
            internal List<ChainSheets> Shelves;
            internal double Cost;
            internal bool Pile;
        }
        // The best sheets of a shop as they were first drawn, best one first.
        internal List<Rival> Rivals;
        // One that was second became best in two of 14 shops.
        const int RivalsKept=2;

        // Moves the sections of the chosen sheets together and takes the best of
        // all. What gets first to a machine changes with every belt, and a shop
        // can wait half as long again after two cells. So whole sheets are judged.
        // None may ask for more towers than the player has.
        internal static ChainSheets DrawTogether(ChainSheets set,Stock source,ISet<int> outside,int docks,Func<bool> stop,ref SupplyChain chain){
            var rivals=set.Rivals;
            set.Rivals=null;
            try{return DrawTogether(set,rivals,source,outside,docks,stop,ref chain);}
            // It holds all shapes of all sections, and plans are kept for long.
            finally{set.Closer=null;}
        }
        static ChainSheets DrawTogether(ChainSheets set,List<Rival> rivals,Stock source,ISet<int> outside,int docks,Func<bool> stop,ref SupplyChain chain){
            if(rivals==null||set.Trial.Fulfilment<.999999||set.Trial.HasFatalStop)return set;
            bool whole=set.TimeWholeBatches;
            var ways=Workers.Map(rivals.Count,i=>rivals[i].Set.Closer==null?new List<Func<ChainSheets>>():rivals[i].Set.Closer(stop));
            var jobs=ways.SelectMany((list,i)=>list.Select(way=>new{Way=way,From=rivals[i]})).ToArray();
            var next=Workers.Map(jobs.Length,i=>{
                if(stop!=null&&stop())throw new OperationCanceledException();
                try{
                    var x=jobs[i].Way();
                    if(jobs[i].From.Pile)Upgrade(x,source);
                    x.TimeWholeBatches=whole;
                    FinishShop(x,jobs[i].From.Chain,source,outside,jobs[i].From.Shelves,stop);
                    return x;
                }catch(InvalidOperationException){return null;}
                 catch(InvalidDataException){return null;}
            });
            double least=ShopCost(set);
            for(int i=0;i<next.Length;i++){
                var x=next[i];
                if(x==null||x.Trial.Fulfilment<.999999||x.Trial.HasFatalStop||x.OpenSpill>set.OpenSpill||x.Docks>docks||
                    source.Limit>0&&x.Parts>source.Limit)continue;
                double cost=ShopCost(x);
                if(cost>=least)continue;
                set=x;chain=jobs[i].From.Chain;least=cost;
            }
            return set;
        }
    }
}
