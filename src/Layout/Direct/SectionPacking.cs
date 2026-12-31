using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // Puts the sections of a closed line on the ground. A section can have
    // several shapes. All ways to cut a rectangle in two, again and again, are
    // compared, so that no short section stands alone beside a tall one.
    internal sealed class SectionPacking {
        internal struct Spot { internal int Shape,X,Y; }

        sealed class Cut {
            internal int Wide,High,Section,Shape;
            internal double Wire;
            internal bool Stacked;
            internal Cut First,Second;
            internal double Cost { get { return (double)Wide*High+Wire; } }
        }
        internal sealed class Plan { internal Spot[] Spots; internal int Across,Tall; }
        // Enough to keep both flat and tall blocks of the same sections.
        int Kept { get { return wide.Length>7?6:14; } }
        readonly int[][] wide,high;
        readonly int[,] links;
        readonly int gap,rows;
        Func<Spot[],double> travel;

        SectionPacking(int[][] w,int[][] h,int[,] ties,int space,int limit){wide=w;high=h;links=ties;gap=space;rows=limit;}

        // The best ways to put them within this many rows, none when there is
        // no way.
        internal static List<Plan> Place(int[][] wide,int[][] high,int[,] links,int gap,int rows,Func<Spot[],double> travel=null){
            var p=new SectionPacking(wide,high,links,gap,rows){travel=travel};
            return p.Fronts().Select(whole=>{
                var spots=new Spot[wide.Length];
                p.Turn(whole,whole,spots);
                if(travel!=null)p.Turn(whole,whole,spots);
                p.Put(whole,0,0,spots);
                return new Plan{Spots=spots,Across=whole.Wide-gap,Tall=whole.High-gap};
            }).ToList();
        }

        // Every way to cut a set in two is tried, three times as many for each
        // section more. Shelves take from others but feed none. When there are
        // too many sections, shelves of similar height are packed first.
        const int MostUnits=11;
        IEnumerable<Cut> Fronts(){
            int n=wide.Length;
            var units=Enumerable.Range(0,n).Select(i=>new[]{i}).ToList();
            var seeds=units.Select(u=>{
                var one=new List<Cut>();
                for(int k=0;k<wide[u[0]].Length;k++)
                    if(high[u[0]][k]<=rows)Offer(one,new Cut{Wide=wide[u[0]][k]+gap,High=high[u[0]][k]+gap,Section=u[0],Shape=k});
                return one;
            }).ToList();
            if(n>MostUnits){
                var shelves=Enumerable.Range(0,n).Where(i=>Enumerable.Range(0,n).All(j=>links[j,i]==0)).OrderBy(i=>high[i][0]).ThenBy(i=>i).ToArray();
                int bins=Math.Max(1,MostUnits-(n-shelves.Length));
                if(shelves.Length>bins){
                    var packs=Enumerable.Range(0,bins).Select(k=>shelves.Skip(k*shelves.Length/bins).Take((k+1)*shelves.Length/bins-k*shelves.Length/bins).ToArray()).ToArray();
                    var fronts=packs.Select(x=>Combine(x.Select(i=>new[]{i}).ToList(),x.Select(i=>seeds[i]).ToList())).ToArray();
                    var others=Enumerable.Range(0,n).Except(shelves).ToArray();
                    units=others.Select(i=>new[]{i}).Concat(packs).ToList();
                    seeds=others.Select(i=>seeds[i]).Concat(fronts).ToList();
                }
            }
            return Combine(units,seeds).OrderBy(c=>c.Cost);
        }
        List<Cut> Combine(List<int[]> units,List<List<Cut>> seeds){
            int n=units.Count;
            var fronts=new List<Cut>[1<<n];
            for(int set=1;set<fronts.Length;set++){
                var found=new List<Cut>();
                if((set&(set-1))==0){
                    int i=0;while(set>>i!=1)i++;
                    found=seeds[i];
                }else{
                    int lowest=set&-set;
                    for(int half=(set-1)&set;half>0;half=(half-1)&set){
                        if((half&lowest)==0)continue;
                        int rest=set^half,ties=0;
                        for(int a=0;a<n;a++)if((half>>a&1)!=0)
                            for(int b=0;b<n;b++)if((rest>>b&1)!=0)
                                foreach(int i in units[a])foreach(int j in units[b])ties+=links[i,j]+links[j,i];
                        foreach(var x in fronts[half])foreach(var y in fronts[rest]){
                            double wire=x.Wire+y.Wire;
                            Offer(found,new Cut{Wide=x.Wide+y.Wide,High=Math.Max(x.High,y.High),First=x,Second=y,
                                Wire=wire+ties*.5*(x.Wide+y.Wide)});
                            if(x.High+y.High-gap<=rows)
                                Offer(found,new Cut{Wide=Math.Max(x.Wide,y.Wide),High=x.High+y.High,First=x,Second=y,Stacked=true,
                                    Wire=wire+ties*.5*(x.High+y.High)});
                        }
                    }
                }
                fronts[set]=found;
            }
            return fronts[fronts.Length-1];
        }

        void Offer(List<Cut> front,Cut next){
            foreach(var c in front)if(c.Wide<=next.Wide&&c.High<=next.High&&c.Wire<=next.Wire)return;
            front.RemoveAll(c=>next.Wide<=c.Wide&&next.High<=c.High&&next.Wire<=c.Wire);
            front.Add(next);
            if(front.Count<=Kept)return;
            int worst=0;
            for(int i=1;i<front.Count;i++)if(front[i].Cost>front[worst].Cost)worst=i;
            front.RemoveAt(worst);
        }

        void Put(Cut c,int x,int y,Spot[] spots){
            if(c.First==null){spots[c.Section]=new Spot{Shape=c.Shape,X=x,Y=y};return;}
            Put(c.First,x,y,spots);
            if(c.Stacked)Put(c.Second,x,y+c.First.High,spots);
            else Put(c.Second,x+c.First.Wide,y,spots);
        }

        // Either half may come first. Keep the order with the shorter ways.
        void Turn(Cut c,Cut whole,Spot[] spots){
            if(c.First==null)return;
            double before=Ways(whole,spots);
            Swap(c);
            if(Ways(whole,spots)>=before)Swap(c);
            Turn(c.First,whole,spots);Turn(c.Second,whole,spots);
        }
        static void Swap(Cut c){var a=c.First;c.First=c.Second;c.Second=a;}

        double Ways(Cut whole,Spot[] spots){
            Put(whole,0,0,spots);
            if(travel!=null)return travel(spots);
            double sum=0;
            for(int a=0;a<spots.Length;a++)for(int b=0;b<spots.Length;b++)
                if(links[a,b]!=0)sum+=links[a,b]*(
                    Math.Abs(spots[a].X+wide[a][spots[a].Shape]*.5-spots[b].X-wide[b][spots[b].Shape]*.5)+
                    Math.Abs(spots[a].Y+high[a][spots[a].Shape]*.5-spots[b].Y-high[b][spots[b].Shape]*.5));
            return sum;
        }
    }

    internal sealed partial class Layout {
        // The outline of a drawn section: the cells that it covers, and the
        // belts by which it takes and gives goods.
        internal sealed class SectionForm {
            internal ChainSheets Sheet;
            internal int Wide,High;
            // A page is measured between the middles of its buildings, and the
            // bodies stand out of it. This is where the page starts and ends.
            internal int Left,Low,Top;
            internal readonly List<int[]> Cells=new List<int[]>(),Towers=new List<int[]>();
            internal readonly List<SolidBody> Solid=new List<SolidBody>();
            internal readonly List<SectionPort> Heads=new List<SectionPort>(),Tails=new List<SectionPort>(),Ends=new List<SectionPort>();
        }
        internal sealed class SectionPort { internal int Section,Part,Id,Rate,X,Y; }
        internal sealed class SectionLink { internal SectionPort From,To; internal List<float[]> Cells; }
        internal sealed class SectionSite {
            internal SectionForm[] Forms;
            internal SectionPacking.Plan Plan;
            internal List<SectionLink> Links;
            internal int RimX,RimY;
            internal double Cost;
        }
        // Belts may also run around the outside of the sections.
        const int SectionRim=4;

        internal static SectionForm OutlineSection(ChainSheets x,SupplyChain plan,Stock stock,HashSet<int> made){
            var page=x.Layouts.Pages[0];
            var form=new SectionForm{Sheet=x};
            var g=new Layout(stock.Fresh()){one=new ChainSheets(stock.Facilities)};
            const int Margin=5;
            var all=g.Placed(x,Margin,Margin);
            int w=page.dragBoxSize_x+2*Margin,h=page.dragBoxSize_y+2*Margin;
            var board=g.SectionBoard(w,h);
            for(int j=0;j<h;j++)for(int i=0;i<w;i++){
                int cell=board.At(i,j);
                bool up=board.Taken(cell,true);
                if(up||board.Taken(cell,false))form.Cells.Add(new[]{i,j,board.Taken(cell,false)?1:0,up?1:0});
            }
            int left=form.Cells.Min(c=>c[0]),low=form.Cells.Min(c=>c[1]);
            foreach(var c in form.Cells){c[0]-=left;c[1]-=low;}
            form.Wide=form.Cells.Max(c=>c[0])+1;form.High=form.Cells.Max(c=>c[1])+1;
            form.Left=Margin-left;form.Low=Margin-low;form.Top=form.Low+page.dragBoxSize_y-1;
            Func<BlueprintBuilding,SectionPort> port=b=>new SectionPort{Part=b.index,Id=b.parameters[0],Rate=(int)b.parameters[1],
                X=(int)Math.Round(b.localOffset_x)-left,Y=(int)Math.Round(b.localOffset_y)-low};
            form.Heads.AddRange(g.WaitingHeads().Select(port));
            var ends=new HashSet<int>(x.Discharge.Where(p=>plan.Nodes[p.Value].IsFinal).Select(p=>p.Key).Concat(x.SideOutlets.Keys));
            foreach(var b in all){
                form.Solid.AddRange(SolidBodies(b,-left,-low));
                if(Tower(b.itemId))form.Towers.Add(new[]{(int)Math.Round(b.localOffset_x)-left,(int)Math.Round(b.localOffset_y)-low,b.itemId});
                if(b.outputObj!=null||!Stock.IsBelt(b.itemId))continue;
                if(ends.Contains(b.index))form.Ends.Add(new SectionPort{Part=b.index,
                    X=(int)Math.Round(b.localOffset_x)-left,Y=(int)Math.Round(b.localOffset_y)-low});
                else if(b.parameters!=null&&b.parameters.Length>1&&made.Contains(b.parameters[0]))form.Tails.Add(port(b));
            }
            return form;
        }

        // A belt end that its own section walls in cannot be joined to another
        // section, wherever that stands.
        internal static bool Reachable(SectionForm form){
            foreach(var p in form.Heads.Concat(form.Tails).Concat(form.Ends)){
                var board=new PatchBoard(form.Wide+4,form.High+4,false);
                foreach(var c in form.Cells){
                    int cell=board.At(2+c[0],2+c[1]);
                    if(c[2]!=0)board.Reserve(cell);
                    if(c[3]!=0)board.Roof(cell);
                }
                int at=board.At(2+p.X,2+p.Y);
                bool head=form.Heads.Contains(p);
                board.Join(head?0:at,head?at:0);
                try{board.Connect();}
                catch(InvalidOperationException){return false;}
            }
            return true;
        }
        // Routing outlines takes milliseconds. Try many ways to put the sections
        // with aisles of any width, and rank them by the ground they need.
        internal static List<SectionSite> SectionSites(Stock stock,List<List<SectionForm>> shapes,HashSet<int> made,int rows,Func<bool> stop,out string why){
            why="";
            int n=shapes.Count;
            var links=new int[n,n];
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)if(i!=j)
                links[i,j]=shapes[i][0].Heads.Select(h=>h.Id).Distinct().Count(id=>shapes[j][0].Tails.Any(p=>p.Id==id));
            var wide=shapes.Select(x=>x.Select(q=>q.Wide).ToArray()).ToArray();
            var high=shapes.Select(x=>x.Select(q=>q.High).ToArray()).ToArray();
            // The bus ports can lie at the far end of a long row of shelves.
            // Count the ways between the ports paired by RouteSections.
            Func<SectionPacking.Spot[],double> travel=null;
            if(stock.ShopUpgrades)travel=spots=>{
                var forms=shapes.Select((group,i)=>group[spots[i].Shape]).ToArray();
                Func<int,SectionPort,SectionPort> move=(i,p)=>new SectionPort{
                    Id=p.Id,Rate=p.Rate,X=p.X+spots[i].X,Y=p.Y+spots[i].Y};
                var tails=forms.SelectMany((f,i)=>f.Tails.Select(t=>move(i,t))).ToLookup(t=>t.Id);
                var heads=forms.SelectMany((f,i)=>f.Heads.Select(t=>move(i,t))).ToLookup(t=>t.Id);
                double sum=0;
                foreach(var group in tails){
                    var from=group.OrderByDescending(p=>p.Rate).ToArray();
                    var into=heads[group.Key].OrderByDescending(p=>p.Rate).ToArray();
                    if(from.Length!=into.Length)return double.PositiveInfinity;
                    for(int i=0;i<from.Length;i++)sum+=Math.Abs(from[i].X-into[i].X)+Math.Abs(from[i].Y-into[i].Y);
                }
                return sum;
            };
            var found=new List<SectionSite>();
            Func<SectionPacking.Plan,bool> hopeless=plan=>found.Count>=MostSites&&(double)plan.Across*plan.Tall>=found[MostSites-1].Cost;
            // The more belts there are, the wider the aisles they need. What is
            // left over closes up afterwards, when the sections are pushed together.
            int belts=shapes.Sum(x=>x[0].Heads.Count+x[0].Ends.Count);
            var gaps=stock.ShopUpgrades?new[]{8,12,18,26}:stock.ShopClosed&&n>=ManySections?
                new[]{4,8,12,18,26}.Where(g=>g*BeltsPerAisle>=belts||g==26).ToArray():new[]{2,3,4,6,8,12,18,26};
            foreach(int gap in gaps){
                // Wider aisles only make a shop larger.
                if(stock.ShopClosed&&found.Count>=EnoughSites)break;
                var plans=SectionPacking.Place(wide,high,links,gap,rows+4,travel).Where(plan=>TowersApart(shapes,plan)).ToArray();
                // A few at a time, side by side. They are judged in their own
                // order, so the choice is the same as one after the other.
                for(int from=0;from<plans.Length;from+=SiteBatch){
                    var batch=plans.Skip(from).Take(SiteBatch).Where(plan=>!hopeless(plan)).ToArray();
                    var faults=new string[batch.Length];
                    var routed=Workers.Map(batch.Length,i=>{
                        if(stop())throw new OperationCanceledException();
                        try{return RouteSections(shapes,batch[i],made,rows,stock.ShopClosed);}
                        catch(InvalidOperationException ex){faults[i]=ex.Message;}
                        catch(InvalidDataException ex){faults[i]=ex.Message;}
                        return null;
                    });
                    for(int i=0;i<batch.Length;i++){
                        if(hopeless(batch[i]))continue;
                        if(routed[i]==null){why="gap "+gap+": "+faults[i];continue;}
                        found.Add(routed[i]);
                        found=found.OrderBy(x=>x.Cost).Take(MostSites).ToList();
                    }
                }
            }
            return found;
        }
        static bool TowersApart(List<List<SectionForm>> shapes,SectionPacking.Plan plan){
            for(int i=0;i<shapes.Count;i++)for(int j=0;j<i;j++){
                var a=plan.Spots[i];var b=plan.Spots[j];
                foreach(var p in shapes[i][a.Shape].Towers)foreach(var q in shapes[j][b.Shape].Towers){
                    int dx=a.X+p[0]-b.X-q[0],dy=a.Y+p[1]-b.Y-q[1],pitch=TowerPitch(p[2]==GameIds.ILS||q[2]==GameIds.ILS,true);
                    if(dx*dx+dy*dy<pitch*pitch)return false;
                }
            }
            return true;
        }
        // Power or the site can still rule out a way when it is drawn in full.
        const int BeltsPerAisle=11;
        const int MostSites=4,SiteBatch=6,EnoughSites=2;
        internal const int ManySections=8;

        static SectionSite RouteSections(List<List<SectionForm>> shapes,SectionPacking.Plan plan,HashSet<int> made,int rows,bool patient,SectionSite prior=null){
            var site=new SectionSite{Plan=plan,Links=new List<SectionLink>(),RimX=SectionRim,RimY=Math.Max(0,Math.Min(SectionRim,(rows-plan.Tall)/2)),
                Forms=shapes.Select((x,i)=>x[plan.Spots[i].Shape]).ToArray()};
            var board=new PatchBoard(plan.Across+2*site.RimX,plan.Tall+2*site.RimY,false){Hug=true,Patient=patient,Settled=prior!=null};
            var heads=new List<SectionPort>();var tails=new List<SectionPort>();var ends=new List<SectionPort>();
            for(int i=0;i<site.Forms.Length;i++){
                var form=site.Forms[i];
                int x=site.RimX+plan.Spots[i].X,y=site.RimY+plan.Spots[i].Y;
                foreach(var c in form.Cells){
                    int cell=board.At(x+c[0],y+c[1]);
                    if(c[2]!=0)board.Reserve(cell);
                    if(c[3]!=0)board.Roof(cell);
                }
                Func<SectionPort,SectionPort> move=p=>new SectionPort{Section=i,Part=p.Part,Id=p.Id,Rate=p.Rate,X=x+p.X,Y=y+p.Y};
                heads.AddRange(form.Heads.Select(move).ToArray());tails.AddRange(form.Tails.Select(move).ToArray());
                ends.AddRange(form.Ends.Select(move).ToArray());
            }
            var paths=new List<PatchBoard.Gap>();
            Action<SectionPort,SectionPort> join=(a,b)=>{
                site.Links.Add(new SectionLink{From=a,To=b});
                paths.Add(board.Join(a==null?0:board.At(a.X,a.Y),b==null?0:board.At(b.X,b.Y)));
            };
            foreach(var group in heads.ToLookup(p=>p.Id)){
                if(!made.Contains(group.Key)){foreach(var head in group)join(null,head);continue;}
                // The exits were made to the measure of these belts.
                var into=group.OrderByDescending(p=>p.Rate).ToArray();
                var from=tails.Where(p=>p.Id==group.Key).OrderByDescending(p=>p.Rate).ToArray();
                if(from.Length!=into.Length)throw new InvalidDataException("分段接口数量不符");
                for(int i=0;i<into.Length;i++)join(from[i],into[i]);
            }
            foreach(var end in ends)join(end,null);
            if(prior!=null)KeepWays(prior,site,board,paths);
            board.Connect();
            int left=site.RimX,right=site.RimX+plan.Across-1,belts=0;
            int low=site.RimY+site.Forms.Select((f,i)=>plan.Spots[i].Y+f.Low).Min(),top=site.RimY+site.Forms.Select((f,i)=>plan.Spots[i].Y+f.Top).Max();
            for(int i=0;i<paths.Count;i++){
                var link=site.Links[i];
                int from=link.From==null?-1:board.At(link.From.X,link.From.Y),to=link.To==null?-1:board.At(link.To.X,link.To.Y);
                link.Cells=new List<float[]>();
                foreach(int c in paths[i].Cells){
                    if(c==from||c==to)continue;
                    int x=board.X(c),y=board.Y(c);
                    link.Cells.Add(new[]{x,y,board.Z(c)});belts++;
                    left=Math.Min(left,x);right=Math.Max(right,x);low=Math.Min(low,y);top=Math.Max(top,y);
                }
            }
            if(top-low>=rows)throw new InvalidOperationException("各段放不进场地高度");
            site.Cost=(right-left+1.0)*(top-low+1)*StripFactor(right-left+1,top-low+1)+.4*belts;
            return site;
        }

        // Only what one section hands to another, or what enters and leaves on
        // a belt, is routed between them.
        internal Draft MountSections(SupplyChain plan,ChainSheets set,SectionSite site,HashSet<int> made,int rows){
            one=set;SelectLineBelt();
            var sections=site.Forms.Select(f=>f.Sheet).ToList();
            var exits=new Dictionary<BlueprintBuilding,int>();var sides=new Dictionary<BlueprintBuilding,int>();
            var owner=new List<int>();
            var pages=new List<BlueprintBuilding[]>();
            for(int i=0;i<sections.Count;i++){
                var x=sections[i];
                var page=Placed(x,site.RimX+site.Plan.Spots[i].X+site.Forms[i].Left,site.RimY+site.Plan.Spots[i].Y+site.Forms[i].Low);
                foreach(var b in page)owner.Add(i);
                foreach(var p in x.Discharge)if(plan.Nodes[p.Value].IsFinal)exits.Add(page[p.Key],p.Value);
                foreach(var p in x.SideOutlets)sides.Add(page[p.Key],p.Value);
                pages.Add(page);
            }
            int main=s.BeltTier;
            foreach(var link in site.Links){
                var from=link.From==null?null:pages[link.From.Section][link.From.Part];
                var to=link.To==null?null:pages[link.To.Section][link.To.Part];
                s.BeltTier=Array.IndexOf(Stock.Belts,(int)(to??from).itemId)+1;
                BlueprintBuilding tip=from,first=null;
                foreach(var c in link.Cells){
                    tip=FeedCell(tip,(int)c[0],(int)c[1],c[2]);
                    if(first==null)first=tip;
                }
                if(to==null){
                    // The label and the outlet move to the new end.
                    if(tip==from)continue;
                    tip.parameters=from.parameters;from.parameters=NoParameters;
                    foreach(var map in new[]{exits,sides}){
                        int id;
                        if(!map.TryGetValue(from,out id))continue;
                        map.Remove(from);map.Add(tip,id);
                    }
                    continue;
                }
                if(tip==null)continue;
                Wire(tip,to);
                if(from!=null)from.parameters=NoParameters;
                else first.parameters=to.parameters;
                to.parameters=NoParameters;
            }
            s.BeltTier=main;
            while(owner.Count<parts.Count)owner.Add(-1);
            // Outlets are kept by building here, their numbers change.
            SqueezeSections(owner.ToArray(),sections.Count);
            if(set.Spill!=null)StoreSpill(set.Spill,sides,rows);
            return FinishSections(plan,sections,made,exits,sides,rows);
        }

        // The aisles are made wide enough for any belts. Once those are drawn,
        // push the sections together as far as belts and towers allow. Every
        // section moves as one piece, and only plain belts between them shrink.
        void SqueezeSections(int[] section,int sections){
            for(int pass=0;pass<4;pass++)section=SqueezeSections(section,sections,pass%2!=0);
        }

        int[] SqueezeSections(int[] section,int sections,bool horizontal){
            Func<BlueprintBuilding,int> axis=b=>TrackCoordinate(b,horizontal);
            Func<BlueprintBuilding,int> lane=b=>TrackCoordinate(b,!horizontal);
            // One body per section, and one for every belt cell between them.
            var body=new int[parts.Count];
            int count=sections;
            for(int i=0;i<parts.Count;i++)body[i]=section[i]>=0?section[i]:count++;
            var cells=new List<int[]>();
            var ground=new HashSet<long>();
            Action<int,int,int> mark=(i,a,c)=>{
                if(ground.Add(((long)i<<32)+(a+500)*4000L+c+500))cells.Add(new[]{i,a,c});
            };
            foreach(var b in parts){
                int i=body[b.index];
                if(Stock.IsArm(b.itemId))continue;
                if(!Stock.IsBelt(b.itemId)){
                    int w=Tower(b.itemId)?3:FixedPadding(b,horizontal),h=Tower(b.itemId)?3:FixedPadding(b,!horizontal);
                    for(int a=axis(b)-w;a<=axis(b)+w;a++)for(int c=lane(b)-h;c<=lane(b)+h;c++)mark(i,a,c);
                    continue;
                }
                mark(i,axis(b),lane(b));
                var next=b.outputObj;
                if(section[b.index]<0||next==null||!Stock.IsBelt(next.itemId)||section[next.index]<0)continue;
                // A stretched belt also passes over cells that hold no part.
                float dx=next.localOffset_x-b.localOffset_x,dy=next.localOffset_y-b.localOffset_y;
                int steps=Math.Max(1,(int)Math.Ceiling(2*Math.Max(Math.Abs(dx),Math.Abs(dy))));
                for(int k=0;k<=steps;k++){
                    float x=b.localOffset_x+dx*k/steps,y=b.localOffset_y+dy*k/steps;
                    for(int p=(int)Math.Floor(x+.01);p<=(int)Math.Ceiling(x-.01);p++)
                    for(int q=(int)Math.Floor(y+.01);q<=(int)Math.Ceiling(y-.01);q++)
                        mark(i,horizontal?p:q,horizontal?q:p);
                }
            }
            int min=cells.Min(c=>c[1]),max=cells.Max(c=>c[1]);
            var grid=new TrackSpace(count,min,max,cells.Min(c=>c[2]),cells.Max(c=>c[2])){Bodies=sections};
            var low=new int[count];var high=new int[count];
            for(int i=0;i<count;i++){low[i]=int.MaxValue;high[i]=int.MinValue;}
            foreach(var c in cells){low[c[0]]=Math.Min(low[c[0]],c[1]);high[c[0]]=Math.Max(high[c[0]],c[1]);}
            for(int i=0;i<count;i++)if(low[i]<=high[i])grid.Bounds(i,low[i]-min,max-high[i]);
            for(int i=0;i<sections;i++)grid.Fixed[i]=true;
            foreach(var c in cells)grid.Cover(c[0],c[1],c[1],c[2],c[2]);

            var towers=parts.Where(b=>Tower(b.itemId)).ToArray();
            foreach(var a in towers)foreach(var b in towers){
                if(section[a.index]==section[b.index]||axis(a)>axis(b))continue;
                int pitch=TowerPitch(a.itemId==GameIds.ILS||b.itemId==GameIds.ILS,true),beside=Math.Abs(lane(a)-lane(b));
                if(beside>=pitch)continue;
                int least=(int)Math.Ceiling(Math.Sqrt(pitch*pitch-beside*beside));
                grid.Limit(body[a.index],body[b.index],Math.Max(0,axis(b)-axis(a)-least));
            }

            // Other bodies can be wider than their cells too. That only shows in
            // shops, where sections are moved close before.
            double cell=ChainSheets.SheetZone(s).Narrowest;
            var solid=!s.ShopClosed?new KeyValuePair<int,SolidBody>[0]:parts.Where(b=>section[b.index]>=0)
                .SelectMany(b=>SolidBodies(b,0,0).Select(x=>new KeyValuePair<int,SolidBody>(section[b.index],x))).ToArray();
            var slack=new Dictionary<int,int>();
            foreach(var a in solid)foreach(var b in solid){
                if(a.Key==b.Key)continue;
                double x=b.Value.X-a.Value.X,y=b.Value.Y-a.Value.Y,lies=horizontal?x:y,beside=horizontal?y:x;
                if(lies<0||Math.Abs(beside)>BodiesReach)continue;
                int least=BodiesReach;
                while(least>=0&&!Meet(a.Value,b.Value,horizontal?least:beside,horizontal?beside:least,cell))least--;
                if(least<0)continue;
                int pair=a.Key*sections+b.Key,room=Math.Max(0,(int)Math.Floor(lies+.01)-least-1),known;
                if(!slack.TryGetValue(pair,out known)||room<known)slack[pair]=room;
            }
            foreach(var p in slack)grid.Limit(p.Key/sections,p.Key%sections,p.Value);

            var previous=new BlueprintBuilding[parts.Count];
            foreach(var b in parts)
                if(b.outputObj!=null&&Stock.IsBelt(b.itemId)){
                    if(previous[b.outputObj.index]!=null)grid.Fixed[body[b.outputObj.index]]=true;
                    previous[b.outputObj.index]=b;
                }
            var collapse=new int[count];
            for(int i=0;i<count;i++)collapse[i]=-1;
            foreach(var p in parts){
                var q=p.outputObj;
                if(!Stock.IsBelt(p.itemId)||q==null||section[p.index]>=0&&section[q.index]>=0)continue;
                var a=axis(p)<axis(q)?p:q;
                var b=a==p?q:p;
                var prior=previous[b.index];
                var next=b.outputObj;
                if(!grid.Fixed[body[b.index]]&&!grid.Fixed[body[a.index]]&&b.inputObj==null&&b.parameters.Length==0&&
                    prior!=null&&next!=null&&prior.itemId==b.itemId&&next.itemId==b.itemId&&
                    prior.localOffset_z==b.localOffset_z&&next.localOffset_z==b.localOffset_z&&
                    lane(prior)==lane(b)&&lane(next)==lane(b)&&
                    axis(b)==axis(a)+1&&axis(next)-axis(b)==axis(b)-axis(prior)){
                    collapse[body[b.index]]=body[a.index];
                    grid.Limit(body[a.index],body[b.index],1);
                    grid.Limit(body[b.index],body[a.index],0);
                }
                else grid.Bind(body[p.index],body[q.index]);
            }

            var shift=grid.Solve(collapse);
            var removed=new bool[parts.Count];
            foreach(var b in parts){
                int i=body[b.index],by=shift[i];
                if(collapse[i]>=0&&by>shift[collapse[i]])removed[b.index]=true;
                else if(horizontal){b.localOffset_x-=by;b.localOffset_x2-=by;}
                else{b.localOffset_y-=by;b.localOffset_y2-=by;}
            }
            if(!removed.Contains(true))return section;
            foreach(var b in parts){
                if(removed[b.index]||!Stock.IsBelt(b.itemId))continue;
                while(b.outputObj!=null&&removed[b.outputObj.index])b.outputObj=b.outputObj.outputObj;
            }
            var left=section.Where((x,i)=>!removed[i]).ToArray();
            RemoveBeltCells(removed);
            return left;
        }
    }
}
