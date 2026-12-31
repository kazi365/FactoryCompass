using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FactoryCompass {
    // A shop that takes in raw materials only. A bus that makes every part
    // for itself repeats the same furnaces beside each group of shelves: 33
    // buildings took 19,000 cells. Here every part is made once, by sections
    // like those of a closed line, and goes to the shelves on belts.
    public sealed partial class ChainSheets {
        // By-products of one filling of the shelves, and the tanks for them.
        internal Dictionary<int,double> Spill;
        internal int SpillTanks;
        // Belts with hydrogen that found no room for a tank. It stops the
        // refineries, and with them all that takes graphene, unless the
        // player leads it away.
        internal int OpenSpill;

        internal static ChainSheets ClosedShop(Planner data,Stock source,Func<int,int> family,Dictionary<int,int> orders,
                ISet<int> outside,double minutes,Func<bool> stop,Action<string> trace,out SupplyChain chain,out string why){
            var set=ClosedShop(data,source,family,orders,outside,minutes,false,stop,trace,out chain,out why);
            if(set!=null&&orders.Count>=ShopPlanner.ManyGoods&&minutes==0&&set.Trial.Seconds>=SlowShop){
                // A belt of low-tier buildings can hold several times the order.
                // Keep the original if the extra shelf inputs cannot be routed.
                var nearby=source.Fresh();nearby.ShopUpgrades=true;
                try{
                    SupplyChain other;string issue;
                    var next=ChooseSections(data,nearby,family,orders,outside,minutes,false,stop,trace,out other,out issue,true);
                    if(BetterShop(set,next,source.Limit)){chain=other;why="";return next;}
                }catch(InvalidOperationException e){if(trace!=null)trace(e.Message);}
                 catch(InvalidDataException e){if(trace!=null)trace(e.Message);}
            }
            if(set!=null||!why.StartsWith(Unfilled))return set;
            // Machines that hand on to each other stand in another order, and
            // with the first belts and 45 goods one of them never got its part.
            string first=why;
            set=ClosedShop(data,source,family,orders,outside,minutes,true,stop,trace,out chain,out why);
            if(set==null)why=first;
            return set;
        }
        const int SlowShop=45*60;
        static bool BetterShop(ChainSheets current,ChainSheets other,int limit){
            if(other==null||other.OpenSpill>current.OpenSpill||other.Trial.HasFatalStop||
                other.Trial.Fulfilment<.999999||other.Trial.First.Count!=current.Shelf.Count||
                !Layout.WithinPageBudget(current.Area,other.Area)||limit>0&&other.Parts>limit)return false;
            if(current.Trial.Fulfilment<.999999||current.Trial.HasFatalStop||limit>0&&current.Parts>limit)return true;
            return other.Trial.First.Values.Max()<=current.Trial.First.Values.Max()&&
                other.Trial.Seconds<=current.Trial.Seconds&&ShopCost(other)<ShopCost(current);
        }
        const string Unfilled="补不满 ";
        static ChainSheets ClosedShop(Planner data,Stock source,Func<int,int> family,Dictionary<int,int> orders,
                ISet<int> outside,double minutes,bool belts,Func<bool> stop,Action<string> trace,out SupplyChain chain,out string why){
            var set=ChooseSections(data,source,family,orders,outside,minutes,belts,stop,trace,out chain,out why,false);
            if(set==null||set.Trial.Fulfilment<.999999)return set;
            // Fractional parts can hide a stalled branch. Pay for a full
            // comparison of the other routes only when the winner runs short.
            set.TimeWholeBatches=true;
            set.Trial=set.Forecast(chain,source,stop,false,6*3600);
            if(set.Trial.Fulfilment>=.999999&&!set.Trial.HasFatalStop)return set;
            return ChooseSections(data,source,family,orders,outside,minutes,belts,stop,trace,out chain,out why,true);
        }
        static ChainSheets ChooseSections(Planner data,Stock source,Func<int,int> family,Dictionary<int,int> orders,
                ISet<int> outside,double minutes,bool belts,Func<bool> stop,Action<string> trace,out SupplyChain chain,out string why,bool timeBatches){
            chain=null;why="";
            var bought=new HashSet<int>(outside){GameIds.Hydrogen,GameIds.Deuterium,GameIds.Photon};
            bought.ExceptWith(orders.Keys);
            var lines=source.Fresh();
            lines.IntegratedMall=lines.Suite=false;lines.Factory=lines.Single=true;lines.Mode=1;lines.Feed=0;lines.Shape=0;
            lines.Limits=new Dictionary<int,int>();lines.Limit=0;lines.ShopFold=lines.FitShop=false;lines.ShopPattern=0;
            lines.KeepLanes=lines.PreferHistory=false;
            lines.Closed=lines.Dock>0;lines.ShopClosed=true;
            var all=new SupplyChain(data,lines,family,orders,1,bought,new PlantBalance(),false,false,new Dictionary<int,double>());
            var parts=new HashSet<int>(all.Active.Where(n=>!n.IsFinal).Select(n=>n.Id));
            // An orbital collector takes an interstellar station, and that one a
            // planetary one. When only the first and the last have a shelf, the
            // middle one is made beside them: no belt leads back from a shelf.
            var kept=new HashSet<int>();
            // Steps run from the shelves back to the mines. Move an upgrade
            // only if all its consumers already stand by the shelves.
            if(source.ShopUpgrades)foreach(var step in all.Steps){
                if(step.IsFinal||step.Id<GameIds.FirstBuilding||step.Id>=GameIds.EndFactoryBuildings||!ShopPlanner.OnBus(step))continue;
                if(all.Steps.Where(n=>n.Recipe.In.Contains(step.Id)).All(n=>n.IsFinal||kept.Contains(n.Id)))kept.Add(step.Id);
            }
            while(true){
                var more=all.Steps.FirstOrDefault(n=>!n.IsFinal&&!kept.Contains(n.Id)&&n.Recipe.In.Any(i=>orders.ContainsKey(i)||kept.Contains(i)));
                if(more==null)break;
                kept.Add(more.Id);
            }
            parts.ExceptWith(kept);
            if(!all.Steps.Any(n=>!n.IsFinal&&!kept.Contains(n.Id)))return null;
            var shop=source.Fresh();
            shop.IntegratedMall=shop.ShopClosed=true;shop.Dock=0;shop.Mode=1;shop.Inlets=null;shop.Limit=0;
            shop.KeepLanes=shop.PreferHistory=false;
            // A pile sorter gathers a dozen pieces before it moves, and later
            // puts four in a place. Between two shelves a good passes several of
            // them: of 127 stations made 100 were still under way, and of 45
            // goods some were missing after 260 minutes in the game's own code.
            // With the next grade all were there after 60. Picked by hand they
            // load belts too only if the player asks for pile sorters alone.
            int plain=Enumerable.Range(1,Stock.Arms.Length-1).LastOrDefault(t=>source.Unlocked(Stock.Arms[t-1]));
            bool pile=source.ArmTier==Stock.Arms.Length&&plain>0;
            if(pile||source.ArmTier==0&&plain>0&&source.Unlocked(GameIds.PileSorter)&&
                (!source.InGame||source.PreferShopTech||source.Bag(Stock.Arms[plain-1])>0||source.Bag(GameIds.PileSorter)<=0))
                lines.ArmTier=shop.ArmTier=plain;
            shop.ShopFold=orders.Count>=6;shop.ShopBelts=belts;
            shop.RecipeIds=new Dictionary<int,int>(source.RecipeIds);
            foreach(var n in all.Steps.Where(n=>n.IsFinal||kept.Contains(n.Id)))shop.RecipeIds[n.Id]=n.Recipe.Id;
            Func<IEnumerable<int>,SupplyChain> shelves=ids=>new SupplyChain(data,shop,family,ids.ToDictionary(i=>i,i=>orders[i]),1,
                parts,new PlantBalance(),false,false,new Dictionary<int,double>());
            // Every group stands on its own, so that all of them need not fit on
            // one sheet without the parts.
            var groups=shop.ShopFold?Layout.GroupShop(shelves(orders.Keys),shop):new List<int[]>{orders.Keys.ToArray()};
            shop.ShopFold=false;
            Func<bool,List<ChainSheets>> draw=gaps=>groups.Select(g=>{
                var own=shelves(g);
                var s=shop.Fresh();s.ShopGaps=gaps;
                s.Limits=source.Limits.Where(p=>g.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value);
                return Mall(own,s,stop);
            }).ToList();
            // Machines that hand on to each other stand together in one drawing
            // of the shelves, and beside those with the same goods in the other.
            // The first was full in half the time with 5 and 15 goods, the
            // second with 33. Only the whole sheet shows which one is better.
            var pages=draw(false);
            var sides=new List<List<ChainSheets>>{pages};
            if(!belts){
                var other=draw(true);
                if(Enumerable.Range(0,pages.Count).Any(i=>!SameSheet(pages[i],other[i])))sides.Add(other);
            }
            Func<SupplyChain> plans=()=>{
                var made=new SupplyChain(data,lines,family,orders,1,bought,new PlantBalance(),false,false,new Dictionary<int,double>());
                foreach(int id in kept)made.Nodes[id].Kept=true;
                return made;
            };
            var sizes=minutes>0?new[]{minutes}:source.ShopUpgrades?UpgradeMinutes:RefillMinutes;
            ChainSheets large=null;SupplyChain largeChain=null;double largeCells=0;
            // The forecast runs short long before the game does. A sheet on which
            // every shelf gets something still makes all parts itself, and is
            // better than one that has to be fed with them.
            ChainSheets scarce=null;SupplyChain scarceChain=null;int tried=0;
            // One section may wait for a part while the same machines stand
            // still in another. Then the last shelf takes hours, and another
            // number of sections often does better.
            ChainSheets late=null;SupplyChain lateChain=null;List<ChainSheets> latePages=null;double lateCost=0;
            foreach(double span in sizes){
                var whole=RateShelves(plans,lines,source,pages,orders.Keys,span);
                double cells=whole.Steps.Where(n=>!n.OnShelf).Sum(n=>(double)Layout.StepCells(n));
                if(cells>Math.Max(LeastGround,PartsGround*orders.Count)&&span!=sizes.Last())continue;
                // Slower is smaller. Draw it again only when it may fit.
                if(large!=null&&large.Parts*cells/largeCells>source.Limit)continue;
                foreach(var x in sides)LabelShelves(whole,x);
                int most=Math.Min(MostSections,whole.Steps.Count(n=>!n.OnShelf));
                int middle=Math.Max(2,Math.Min(6,(int)Math.Round(cells/PartsSection)));
                if(trace!=null)trace("CLOSED "+span+" min, shelves "+string.Join("+",pages.Select(p=>p.Layouts.Pages[0].dragBoxSize_x+"x"+p.Layouts.Pages[0].dragBoxSize_y).ToArray())+
                    " heads "+pages.Sum(p=>Heads(p.Layouts.Pages[0]).Count())+" parts cells "+cells+" steps "+most+" sections "+middle);
                // Large sheets take seconds each. A few are drawn together, and
                // others only when none of them can be laid. One that runs short
                // does so with any number of sections, and needs more time.
                var counts=new[]{middle,middle+1,middle-1,middle+2,middle+3}.Where(n=>n>0&&n<=most)
                    .SelectMany(n=>sides.Select(x=>new{Count=n,Pages=x})).ToArray();
                ChainSheets best=null;double least=0;bool shortfall=false;
                var good=new List<Rival>();
                for(int at=0;at<counts.Length&&best==null&&!shortfall&&late==null;at+=AtOnce){
                    if(stop!=null&&stop())throw new OperationCanceledException();
                    var some=counts.Skip(at).Take(AtOnce).ToArray();
                    var chains=some.Select(n=>plans()).ToArray();
                    var issues=new string[some.Length];
                    var sets=Workers.Map(some.Length,i=>{
                        string issue;
                        // The same sections at other places can take half as long
                        // again, by what lies on the belts between them.
                        var laid=new List<ChainSheets>();
                        // Each outside belt needs a lane to the edge. Explore
                        // shorter folds while SectionSites can still try narrow
                        // aisles. Keep the original outlines for wide corridors.
                        int sections=some[i].Count+some[i].Pages.Count;
                        var spans=lines.Dock==0&&sections<Layout.ManySections?RowSpans:FewSpans;
                        JoinSections(chains[i],lines,some[i].Count,chains[i].SizeStationModules(null,1.1),spans,new Dictionary<string,Rows>(),stop??(()=>false),out issue,some[i].Pages,laid);
                        issues[i]=issue;
                        foreach(var x in laid){
                            if(pile)Upgrade(x,source);
                            x.TimeWholeBatches=timeBatches;
                            FinishShop(x,chains[i],source,outside,some[i].Pages,stop);
                        }
                        return laid.OrderByDescending(x=>x.Trial.Fulfilment).ThenBy(ShopCost).FirstOrDefault();
                    });
                    for(int i=0;i<some.Length;i++){
                        var set=sets[i];
                        if(trace!=null)trace("CLOSED "+some[i].Count+(some[i].Pages==pages?"":" gaps")+(set==null?" none: "+issues[i]:" "+set.Layouts.Pages[0].dragBoxSize_x+"x"+set.Layouts.Pages[0].dragBoxSize_y+" parts "+set.Parts+" towers "+set.Docks+
                            " first "+set.Trial.First.Count+"/"+set.Shelf.Count+" "+set.Trial.First.Values.DefaultIfEmpty(0).Max()+" full "+set.Trial.Seconds+" "+set.Trial.Fulfilment.ToString("0.00")));
                        if(set==null){why=issues[i];continue;}
                        if(set.Trial.Fulfilment<.999999){
                            why=Unfilled+string.Join("、",set.Shelf.Where(p=>PlantBalance.At(set.Trial.Made,p.Key)<p.Value*.999999).Select(p=>source.Name(p.Key)).Take(3).ToArray());shortfall=true;
                            if(set.Trial.First.Count==set.Shelf.Count&&(source.Limit<=0||set.Parts<=source.Limit)&&
                                (scarce==null||set.Trial.Fulfilment>scarce.Trial.Fulfilment)){scarce=set;scarceChain=chains[i];}
                            continue;
                        }
                        double cost=ShopCost(set);
                        if(set.Trial.Seconds>LateBy*span*60+600||set.OpenSpill>0){
                            why="补得太慢";
                            if((source.Limit<=0||set.Parts<=source.Limit)&&(late==null||cost<lateCost)){late=set;lateChain=chains[i];latePages=some[i].Pages;lateCost=cost;}
                            continue;
                        }
                        good.Add(new Rival{Set=set,Chain=chains[i],Shelves=some[i].Pages,Cost=cost,Pile=pile});
                        if(best!=null&&cost>=least)continue;
                        best=set;chain=chains[i];least=cost;
                    }
                }
                // The second drawing is optional. Trying progressively slower
                // rates after a failed comparison can take longer than the shop.
                if(source.ShopUpgrades&&best==null)break;
                if(best==null){
                    if(late!=null||scarce!=null&&shortfall&&++tried==2)break;
                    continue;
                }
                best.Rivals=good.OrderBy(x=>x.Cost).Take(RivalsKept).ToList();
                if(source.Limit<=0||best.Parts<=source.Limit){why="";return best;}
                if(source.ShopUpgrades)return null;
                if(large==null||best.Parts<large.Parts){large=best;largeChain=chain;largeCells=cells;}
            }
            if(late!=null){
                why="";chain=lateChain;
                late.Rivals=new List<Rival>{new Rival{Set=late,Chain=lateChain,Shelves=latePages,Cost=lateCost,Pile=pile}};
                return late;
            }
            if(scarce!=null){
                var slow=scarce.Shelf.Where(p=>PlantBalance.At(scarce.Trial.Made,p.Key)<p.Value*.999999).Select(p=>source.Name(p.Key)).ToArray();
                scarce.Constraints.Insert(0,"补得慢："+string.Join("、",slow.Take(3).ToArray())+(slow.Length>3?"等 "+slow.Length+" 种":""));
                why="";chain=scarceChain;
                return scarce;
            }
            if(large==null)return null;
            why="";chain=largeChain;
            return large;
        }
        // Ground and waiting both count: half an hour as much as the ground.
        const double WaitWeight=1800;
        const int AtOnce=4;
        static double ShopCost(ChainSheets set){
            return (set.OpenSpill>0?2:1)*SectionCost(set)*(1+(set.Trial.Seconds+set.Trial.First.Values.DefaultIfEmpty(0).Max())*.5/WaitWeight);
        }
        // All sorters stand alike, and a pile sorter is never slower.
        static void Upgrade(ChainSheets set,Stock source){
            int count=0;string rest="";
            foreach(var page in set.Layouts.Pages)foreach(var b in page.buildings){
                if(!Stock.IsArm(b.itemId)||b.itemId==GameIds.PileSorter)continue;
                if(!source.OnlyPile&&b.outputObj!=null&&Stock.Belts.Contains(b.outputObj.itemId)){rest=source.Name(b.itemId);continue;}
                AddBill(set.Layouts.Bill,b.itemId,-1);AddBill(set.Layouts.Bill,GameIds.PileSorter,1);
                b.itemId=(short)GameIds.PileSorter;b.modelIndex=(short)source.Model(GameIds.PileSorter);count++;
            }
            if(source.OnlyPile){
                foreach(int id in Stock.Arms.Where(id=>set.Layouts.Bill.ContainsKey(id)&&set.Layouts.Bill[id]==0))
                    set.Layouts.Bill.Remove(id);
                set.Constraints.Add("仅用集装分拣器，攒料会拖慢首次入箱");
            }
            else if(count>0&&rest!="")set.Constraints.Add("往传送带放料用"+rest+"，其余用集装");
        }
        static void FinishShop(ChainSheets set,SupplyChain plan,Stock source,ISet<int> chosen,List<ChainSheets> pages,Func<bool> stop){
            set.IntegratedMall=true;set.HasMixedPorts=false;
            foreach(var p in pages)foreach(var x in p.Shelf)set.Shelf[x.Key]=x.Value;
            var bp=set.Layouts.Pages[0];var row=set.Layouts.Strips[0];
            var tower=bp.buildings.FirstOrDefault(b=>Layout.Tower(b.itemId));
            set.ShopDock=tower==null?0:tower.itemId==GameIds.PLS?1:2;
            set.Missing=set.Layouts.Short=!source.InGame?0:set.Layouts.Bill.Sum(p=>Math.Max(0,p.Value-source.Bag(p.Key)));
            set.Trial=set.Forecast(plan,source,stop,false,6*3600);
            // The belts of a shop tell what one filling of the shelves takes.
            row.Form=8;row.Ore=row.Feeds.All(ShopPlanner.Raw);
            var incoming=new ShopDemand(plan,set.Shelf).Incoming;
            // Where no belt takes all the hydrogen of the refineries, some goes
            // to the tanks and what the crystals lack comes in. No more than
            // they use while the shelves are filled once.
            foreach(int id in row.Feeds.Where(id=>PlantBalance.At(incoming,id)<=1e-7).ToArray())
                incoming[id]=Math.Max(1,PlantBalance.At(new ShopDemand(plan,set.Shelf).Total,id));
            row.InletQuantities.Clear();
            foreach(int id in row.Feeds)row.InletQuantities.Add(PlantBalance.At(incoming,id));
            foreach(var g in Heads(bp).GroupBy(b=>b.parameters[0]).ToArray()){
                double sum=g.Sum(b=>(double)b.parameters[1]),all=PlantBalance.At(incoming,g.Key);
                if(all>0&&sum>0)foreach(var b in g)b.parameters=new[]{g.Key,Math.Max(1,(int)Math.Ceiling(all*b.parameters[1]/sum-1e-7))};
            }
            var finals=plan.Steps.Where(n=>n.IsFinal).OrderBy(n=>n.Id).ToList();
            bp.shortDesc="一体超市 "+source.Name(finals[0].Id)+(finals.Count==1?"":"等 "+finals.Count+" 种");
            string text=Layout.TowerHint(bp,source)+ShopPlanner.FeedName(row.Feeds)+" · "+(set.TowerIn?set.ShopDock==1?"行星塔":"星际塔":"传送带")+"    "+
                string.Join("、",row.Feeds.Select(source.Name).ToArray())+"。"+
                (set.TowerIn?"设置对端供应并补充运输机。":"按带头图标接入。")+"接通电网，从成品箱取货。"+(set.TowerIn?"":"带头标本批用量。");
            bp.desc=text.Length>186?text.Substring(0,185)+"…":text;
            // One machine fills a shelf in minutes, whatever its sorters.
            var names=finals.Select(n=>source.Name(n.Id)+" ").ToArray();
            set.Constraints.RemoveAll(t=>t.Contains("分拣")&&names.Any(t.StartsWith));
            var parts=row.Feeds.Where(id=>!chosen.Contains(id)&&!ShopPlanner.Raw(id)&&id!=GameIds.Hydrogen&&id!=GameIds.Deuterium&&id!=GameIds.Photon).ToArray();
            if(parts.Length>0)set.Constraints.Add(string.Join("、",parts.Select(source.Name).ToArray())+" 图里做不了，要从外面送来");
            // What the shelves take as it comes has no section with towers.
            var loose=!set.TowerIn?new int[0]:Heads(bp).Select(b=>b.parameters[0]).Distinct().ToArray();
            if(loose.Length>0)set.Constraints.Add(string.Join("、",loose.Select(source.Name).ToArray())+" 不进塔，从带口接入");
            var spare=set.SideOutlets.Values.Distinct().ToArray();
            if(spare.Length>0)set.Constraints.Add("多出来的"+string.Join("、",spare.Select(source.Name).ToArray())+
                (set.SpillTanks>0&&set.OpenSpill==0?"存进储液罐，罐满了要清空或接走，不然会停产":"从副产带口接走，堵住会停产"));
        }
        static bool SameSheet(ChainSheets a,ChainSheets b){
            var x=a.Layouts.Pages[0].buildings;var y=b.Layouts.Pages[0].buildings;
            return x.Length==y.Length&&Enumerable.Range(0,x.Length).All(i=>x[i].itemId==y[i].itemId&&x[i].recipeId==y[i].recipeId&&
                x[i].localOffset_x==y[i].localOffset_x&&x[i].localOffset_y==y[i].localOffset_y);
        }
        // The time in which the parts for all shelves are made once. The last
        // shelf gets its first piece at about that time. One machine makes each
        // building, so that less than ten minutes gains nothing, and the full
        // set would need a planet full of furnaces. Every good is allowed so
        // much ground for the parts: 33 goods are done in ten minutes, 45 with
        // the dearest ones among them in thirty. The last steps are for the first
        // belts, which cannot carry more.
        static readonly double[] RefillMinutes={10,12,15,20,25,30,40,60,80,120,160};
        // Avoid jumping from forty minutes to an hour for a few extra furnaces.
        static readonly double[] UpgradeMinutes=RefillMinutes.Concat(new[]{45.0}).OrderBy(v=>v).ToArray();
        // A few dear goods get more: five kinds of stations, belts and sorters
        // take as much iron as twenty others, and waited 100 minutes.
        const double PartsGround=540,LeastGround=16000;
        const double PartsSection=1200,LateBy=2;
        static SupplyChain RateShelves(Func<SupplyChain> plans,Stock lines,Stock source,List<ChainSheets> pages,IEnumerable<int> ids,double minutes){
            lines.Rates=ids.ToDictionary(id=>id,id=>source.Limits[id]/minutes);
            var whole=plans();
            // An assembler stops with ten batches inside (AssemblerComponent.
            // InternalUpdate), which no shelf gets and the parts must cover.
            foreach(var n in whole.Steps.Where(n=>n.IsFinal))lines.Rates[n.Id]+=10.0*n.Recipe.Amount(n.Id)/minutes;
            whole=plans();
            // One machine makes each building. Do not ask it for more.
            for(int pass=0;pass<12;pass++){
                var slow=whole.Steps.Where(n=>n.OnShelf).Select(n=>new{Step=n,Room=pages.Sum(p=>PlantBalance.At(p.Capacity,n.Id))/n.Rate})
                    .OrderBy(x=>x.Room).First();
                if(slow.Room>=1)break;
                var users=new HashSet<int>{slow.Step.Id};
                foreach(var n in whole.Steps.Where(n=>n.OnShelf).Reverse())if(n.Recipe.In.Any(users.Contains))users.Add(n.Id);
                foreach(int id in users.Where(lines.Rates.ContainsKey))lines.Rates[id]*=slow.Room*.99;
                whole=plans();
            }
            return whole;
        }
        // The belts to the shelves say how much of a part they carry in a
        // minute, as those between the sections do.
        static void LabelShelves(SupplyChain whole,List<ChainSheets> pages){
            var use=new Dictionary<int,double>();
            foreach(var n in whole.Steps.Where(n=>n.OnShelf))
                for(int i=0;i<n.Recipe.In.Length;i++)Plan.Add(use,n.Recipe.In[i],n.Rate*n.Recipe.Qty[i]/(n.Gain*n.Recipe.Amount(n.Id)));
            foreach(var g in pages.SelectMany(p=>Heads(p.Layouts.Pages[0])).GroupBy(b=>b.parameters[0]).ToArray()){
                double sum=g.Sum(b=>(double)b.parameters[1]);
                foreach(var b in g)b.parameters=new[]{g.Key,Math.Max(1,(int)Math.Round(use[g.Key]*b.parameters[1]/sum))};
            }
        }
    }
    internal sealed partial class Layout {
        const int TankHolds=10000;
        // The belts and machines take as much again as the shelves, and more on
        // large sheets: hydrogen was made four times over in the game's own code.
        const double SpillShare=10;
        // What is used up in the end still needs room at first. Casimir crystals
        // take the hydrogen, but wait for graphene, which waits for the same
        // refineries. Without a tank they stop each other for good.
        const double StartShare=4;
        internal static Dictionary<int,double> SpillRoom(ShopDemand demand){
            return demand.Byproducts.ToDictionary(p=>p.Key,p=>Math.Max(SpillShare*PlantBalance.At(demand.Spare,p.Key),StartShare*p.Value));
        }
        static bool Stored(int id){return id==GameIds.Hydrogen||id==GameIds.Deuterium;}
        // Nobody waits at a shop for its hydrogen, and a refinery that cannot
        // get rid of it stops. Tanks take in what one filling of the shelves
        // leaves over. The last one can still be emptied by a belt.
        void StoreSpill(Dictionary<int,double> spill,Dictionary<BlueprintBuilding,int> sides,int rows){
            const int Rim=9;
            if(!s.Unlocked(Tank))return;
            // The rows of refineries end side by side. The tank of the first
            // belt walled in the next four, and five of seven rows stood still.
            var waiting=sides.Where(p=>PlantBalance.At(spill,p.Value)>0&&Stored(p.Value)).Select(p=>p.Key).ToList();
            foreach(var group in sides.Where(p=>PlantBalance.At(spill,p.Value)>0&&Stored(p.Value)).GroupBy(p=>p.Value).ToArray()){
                int item=group.Key;
                int count=Math.Max(1,(int)Math.Ceiling(spill[item]/group.Count()/TankHolds));
                foreach(var end in group.Select(p=>p.Key).ToArray()){
                    var tip=end;
                    waiting.Remove(end);
                    for(int i=0;i<count;i++){
                        ShiftParts(Rim);
                        var next=AddTank(tip,Rim,waiting,rows);
                        ShiftParts(0);
                        if(next==null)break;
                        tip=next;one.SpillTanks++;
                    }
                    if(tip==end)one.OpenSpill++;
                    sides.Remove(end);sides.Add(tip,item);
                    end.parameters=NoParameters;
                    tip.parameters=new[]{item,Math.Max(1,(int)Math.Ceiling(PlantBalance.At(one.Surplus,item)-1e-7))};
                }
            }
        }
        // Move all parts so that the lowest stand this far from the corner.
        void ShiftParts(int rim){
            int dx=rim-(int)Math.Floor(parts.Min(b=>b.localOffset_x)),dy=rim-(int)Math.Floor(parts.Min(b=>b.localOffset_y));
            foreach(var b in parts){b.localOffset_x+=dx;b.localOffset_x2+=dx;b.localOffset_y+=dy;b.localOffset_y2+=dy;}
        }
        const int NoRows=1000000;
        BlueprintBuilding AddTank(BlueprintBuilding tip,int rim,List<BlueprintBuilding> waiting,int rows){
            int w=(int)Math.Ceiling(parts.Max(b=>b.localOffset_x))+1+rim,h=(int)Math.Ceiling(parts.Max(b=>b.localOffset_y))+1+rim;
            int tx=(int)Math.Round(tip.localOffset_x),ty=(int)Math.Round(tip.localOffset_y);
            var board=SectionBoard(w,h);
            // Taken cells left of and below each cell, to test a square at once.
            var sum=new int[w+1,h+1];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int cell=board.At(x,y);
                sum[x+1,y+1]=sum[x,y+1]+sum[x+1,y]-sum[x,y]+(board.Taken(cell,false)||board.Taken(cell,true)?1:0);
            }
            Func<int,int,int,int,bool> free=(x0,y0,x1,y1)=>x0>=0&&y0>=0&&x1<w&&y1<h&&
                sum[x1+1,y1+1]-sum[x0,y1+1]-sum[x1+1,y0]+sum[x0,y0]==0;
            var spots=new List<int[]>();
            // Long inlet belts can hide a tank protruding beyond the machines.
            // A previous tank must not make another strip of empty land free.
            float left=w,right=0,low=h,high=0;
            foreach(var b in parts){
                if(Stock.IsBelt(b.itemId)||Stock.IsArm(b.itemId)||b.itemId==Tank)continue;
                left=Math.Min(left,b.localOffset_x);right=Math.Max(right,b.localOffset_x);
                low=Math.Min(low,b.localOffset_y);high=Math.Max(high,b.localOffset_y);
            }
            // Spread out. The places next to one that no belt reaches are mostly
            // cut off too.
            Func<IEnumerable<int[]>,int,List<int[]>> pick=(all,most)=>{
                var some=new List<int[]>();
                foreach(var p in all){
                    if(some.Count>=8&&some.Any(q=>Math.Abs(q[0]-p[0])<4&&Math.Abs(q[1]-p[1])<4))continue;
                    some.Add(p);
                    if(some.Count==most)break;
                }
                return some;
            };
            for(int y=3;y<h-3;y++)for(int x=3;x<w-3;x++){
                if(!free(x-3,y-3,x+3,y+3))continue;
                // A tank outside makes the whole sheet longer. All of that ground
                // counts, which is a long way to a free place inside.
                int wider=Math.Max(0,Math.Max(rim-(x-2),x+2-(w-1-rim))),longer=Math.Max(0,Math.Max(rim-(y-2),y+2-(h-1-rim)));
                int grown=wider*(h-2*rim)+longer*(w-2*rim);
                // A tank port lies two cells from its centre. A belt along
                // the outer machines already needs this strip of ground.
                const int reach=2;
                int edge=right<left?0:(int)Math.Ceiling(Math.Max(0,Math.Max(left-x,x-right)-reach)*(high-low)+
                    Math.Max(0,Math.Max(low-y,y-high)-reach)*(right-left));
                // The ground may have no more rows. Any other place comes first.
                if(longer>0&&h-2*rim+longer>rows)grown+=NoRows;
                for(int d=0;d<4;d++)spots.Add(new[]{x,y,d,
                    Math.Abs(x+reach*AxisX[d]-tx)+Math.Abs(y+reach*AxisY[d]-ty)+grown+edge,grown});
            }
            var near=spots.OrderBy(p=>p[3]).ToList();
            // Outside there is always room, and it beats no tank at all.
            foreach(var spot in pick(near,48).Concat(pick(near.Where(p=>p[4]>0),16))){
                int x=spot[0],y=spot[1],d=spot[2];
                board=SectionBoard(w,h);
                for(int i=x-2;i<=x+2;i++)for(int j=y-2;j<=y+2;j++){int cell=board.At(i,j);board.Reserve(cell);board.Roof(cell);}
                int px=x+2*AxisX[d],py=y+2*AxisY[d];
                var way=board.Join(board.At(tx,ty),board.At(px,py));
                foreach(var b in waiting)board.Join(board.At((int)Math.Round(b.localOffset_x),(int)Math.Round(b.localOffset_y)),0);
                try{board.Connect();}catch(InvalidOperationException){continue;}
                int tier=s.BeltTier;
                s.BeltTier=Array.IndexOf(Stock.Belts,(int)tip.itemId)+1;
                var last=tip;
                foreach(int cell in way.Cells)last=FeedCell(last,board.X(cell),board.Y(cell),board.Z(cell));
                last=FeedCell(last,px,py);
                var tank=JunctionAt(Tank,x,y);
                Port(tank,d,last);
                var exit=Port(tank,(d+2)%4);
                s.BeltTier=tier;
                return exit;
            }
            return null;
        }
    }
}
