using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using FactoryCompass;

public static partial class ChainTests {
    static IEnumerable<Scenario> EarlyLines(int belt) {
        int cap=new[]{360,720,1800}[belt-1];
        A(ArmTransport.Belt(GameIds.Belt(belt))==cap,"belt capacity");
        // Eight starter recipes must fit the 150-piece limit. Larger and
        // bandwidth-bound cases keep basic production equipment and no towers.
        foreach(int id in new[]{1101,1104,1102,1108,1201,1202,1301,6001})
            yield return new Scenario("starter",id,id==6001||id==1201?45:90,false,0,150);
        foreach(int id in new[]{1101,1102,1301})
            foreach(int delta in new[]{-1,0,1})
                yield return new Scenario("edge",id,cap+delta,false,0,12500);
        foreach(int id in new[]{1105,1106,1109,1110,1111,1203,1204,1302,1303,6002,6003})
            yield return new Scenario("chain",id,id>=6002?15:(id==1204||id==1303?30:60),false,0,12500);
    }

    static Stock EarlyLineStock(Stock basic,int belt,int arm,int cap) {
        Stock s=basic.Fresh();
        s.Limit=cap;s.Grid=1;s.BeltTier=belt;s.ArmTier=arm;s.Tier=1;s.InGame=true;
        s.Bag=id=>12500;
        s.Unlocked=id=>basic.Unlocked(id)&&(id<2000||id>6000||id>=2001&&id<=2000+belt||
            id>=2011&&id<=2010+arm||id==2201||id==2302||id==2303||id==2308||id==2309||id==2901);
        return s;
    }

    const int LongRun=21600;

    // No alternate imports or spray in this matrix. Cumulative output may
    // never consume more of any required input than was supplied from t=0.
    static double CheckMass(Scenario sc,FactoryCompass.FlowResult run,double fraction) {
        double made=run.Made[sc.Id],budget=sc.Rate*fraction*run.Seconds/60;
        A(made>=0&&made<=budget+1e-5,"mass balance: "+made+" > "+budget);
        return made/budget;
    }

    static string SupplyNumber(double x){return x.ToString("0.########",CultureInfo.InvariantCulture);}

    static bool EarlyTest(Planner p,Stock s,Scenario sc,string folder,TextWriter log,ref int runs,ref int lateRuns) {
        int id=sc.Id;
        string key=String.Join("-",new[]{"early",id.ToString(),sc.Rate.ToString(),s.BeltTier.ToString(),s.ArmTier.ToString()});
        // Red science uses external hydrogen. All other routes start at raw resources.
        var task=new AutoPlan{Recipes=p,Product=id,PerMinute=sc.Rate,Stock=s,Family=i=>i,
            Outside=new HashSet<int>(id==6002?new[]{1120}:new int[0])};
        AutoPlan.Result result=null;
        AutoPlan model=null;
        var search=new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>());
        search.Run(()=>false,(m,r)=>{if(r.Complete){result=r;model=m;}});
        var q=result==null?null:result.Pick;
        int tests=0,ports=0,span2=0,span3=0;
        string status="",note="",inputs="",late="",partial="";
        double exact=0,peak=0,worst=0,cutoffMade=0;
        if(q==null) {
            status="no-layout";
            note=result==null?"no result":result.Problem;
        } else {
            try {
                A(q.Single&&!q.Modular&&q.Layouts.Pages.Count==1,"unexpected split");
                A(AutoPlan.Verified(q),"invalid pick");
                var bp=RoundTrip(q.Layouts.Pages.Single());
                A(ChainSheets.FitsPage(bp,s),"piece or site cap");
                Layout.ValidatePowerClearance(bp);GridCheck(bp);
                var net=model.Chain.Active.Where(n=>n.Recipe==null&&n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
                A(net.Count>0&&net.Count==q.NetInlets.Count&&TransportGraph(bp,q).SetEquals(net.Keys),"inlet mismatch");
                inputs=String.Join(" ",net.OrderBy(f=>f.Key).Select(f=>f.Key+"="+SupplyNumber(f.Value)).ToArray());
                var belts=bp.buildings.Where(b=>Stock.Belts.Contains(b.itemId)).ToArray();
                double cap=new[]{360,720,1800}[s.BeltTier-1];
                foreach(var feed in net) {
                    A(Math.Abs(q.NetInlets[feed.Key]-feed.Value)<1e-6,"recipe input mismatch");
                    var marks=belts.Where(b=>b.parameters.Length>=2&&b.parameters[0]==feed.Key).ToArray();
                    ports+=marks.Length;
                    A(marks.Length*cap>=feed.Value-1e-6,"too few inlets "+feed.Key);
                    A(marks.All(b=>b.parameters[1]>0&&b.parameters[1]<=cap),"invalid inlet marker");
                    double total=marks.Sum(b=>b.parameters[1]);
                    A(total>=feed.Value-1e-6&&total<feed.Value+marks.Length,"inlet markers disagree with recipe");
                }
                // Preview uses the same graph as the planner, without mutating
                // its trial or treating unused material on a parallel lane as fungible.
                var trial=new SupplyTrial(q,model.Chain,result.Equipment,id,sc.Rate);
                var configured=trial.Ports.Where(x=>!x.IsLane).ToDictionary(x=>x,x=>x.Demand);
                A(configured.Count==net.Count&&configured.Keys.All(x=>x.Count>0&&
                    Math.Abs(x.Demand-net[x.Item])<1e-6&&Math.Abs(x.Limit-x.Count*cap)<1e-5),
                    "all raw and externally supplied intermediate inlets");
                var saved=q.Trial;
                var full=q.ForecastSupply(model.Chain,result.Equipment,net);
                var checkedRate=trial.Measure(configured);
                A(q.Trial==saved&&checkedRate.Suggested<=sc.Rate&&
                    (checkedRate.Seconds==LongRun?Math.Abs(checkedRate.Rate-sc.Rate)<1e-5:
                    Math.Abs(checkedRate.Rate-full.Rate[id])<1e-6),
                    "preview shares physical simulation and confirms a slow warm-up");
                if(s.BeltTier==1&&s.ArmTier==1){
                    var stopPort=configured.Keys.OrderBy(x=>x.Item).First();
                    configured[stopPort]=0;
                    var stopped=trial.Measure(configured);
                    A(stopped.Rate==0&&stopped.Waiting>0&&stopped.Stage>0&&stopped.Missing==stopPort.Item,
                        "identify the first consumer of a missing external input");
                }
                peak=CheckMass(sc,full,1);
                foreach(var b in bp.buildings) {
                    A(s.Unlocked(b.itemId),"locked item "+b.itemId);
                    bool belt=Stock.Belts.Contains(b.itemId);
                    if(!belt&&!Stock.Arms.Contains(b.itemId))continue;
                    A(b.itemId==(belt?GameIds.Belt(s.BeltTier):GameIds.Sorter(s.ArmTier)),"equipment tier");
                    if(!belt) {
                        if(s.ArmTier==1)A(ArmTransport.Rate(s,b)==90.0/ArmTransport.Span(b),"Mk.I arm throughput");
                        if(ArmTransport.Span(b)==2)span2++;
                        if(ArmTransport.Span(b)==3)span3++;
                    }
                    var load=full.Load[b.index];
                    double capacity=belt?cap:ArmTransport.Rate(s,b);
                    A(load.Rate>=0&&load.Rate<=capacity+1e-6,"excess flow item "+b.itemId+" at "+b.index);
                }
                exact=full.Rate[id];
                var bad=new List<string>();
                if(!AutoPlan.Safe(full)||Math.Abs(exact-sc.Rate)>sc.Rate*1e-5) {
                    full=q.ForecastSupply(model.Chain,result.Equipment,net,null,LongRun);
                    lateRuns++;
                    late=SupplyNumber(full.Rate[id]);
                    peak=Math.Max(peak,CheckMass(sc,full,1));
                }
                if(!AutoPlan.Safe(full)||Math.Abs(full.Rate[id]-sc.Rate)>sc.Rate*1e-5)bad.Add("target");
                foreach(var feed in net.OrderBy(x=>x.Key)) {
                    var supply=new Dictionary<int,double>(net);
                    supply[feed.Key]*=.6;
                    var limited=q.ForecastSupply(model.Chain,result.Equipment,supply);
                    double ratio=limited.Rate[id]/sc.Rate;
                    partial+=feed.Key+"="+SupplyNumber(ratio);
                    peak=Math.Max(peak,CheckMass(sc,limited,.6));
                    if(Math.Abs(ratio-.6)>1e-5||limited.Starved.Count==0) {
                        // Slow arms on a shared feed empty a buffer in bursts
                        // up to two hours apart. Average three hours of them.
                        limited=q.ForecastSupply(model.Chain,result.Equipment,supply,null,LongRun,false,LongRun/2);
                        lateRuns++;
                        ratio=limited.Rate[id]/sc.Rate;
                        partial+="->"+SupplyNumber(ratio);
                        peak=Math.Max(peak,CheckMass(sc,limited,.6));
                    }
                    partial+=" ";
                    // A cold start without this input cannot use any cached stock.
                    supply[feed.Key]=0;
                    var cut=q.ForecastSupply(model.Chain,result.Equipment,supply);
                    cutoffMade=Math.Max(cutoffMade,Math.Abs(cut.Made[id]));
                    if(!(cutoffMade<1e-9)||cut.Rate[id]!=0||cut.Starved.Count==0)
                        bad.Add(feed.Key+": cutoff made="+cut.Made[id].ToString("R")+" rate="+cut.Rate[id].ToString("R")+" starved="+cut.Starved.Count);

                    worst=Math.Max(worst,ratio);
                    tests++;runs++;
                    // The last window can still drain previously filled buffers.
                    // Allow at most 0.1 percentage point, and one item in ten
                    // minutes. The cumulative budget remains strict for all runs.
                    double tolerance=limited.Seconds==LongRun?Math.Min(.001,1.0/(10*sc.Rate)):1e-5;
                    if(Math.Abs(ratio-.6)>tolerance||limited.Starved.Count==0)
                        bad.Add(feed.Key+":"+SupplyNumber(ratio)+"#"+limited.Starved.Count);
                }
                status=bad.Count>0?"failed":"ok";
                note=String.Join(";",bad.ToArray());
                if(folder!="")
                    File.WriteAllText(Path.Combine(folder,key+".txt"),bp.ToBase64String());
            } catch(Exception ex){status="invalid";note=ex.Message;}
        }
        log.WriteLine(String.Join(",",new object[]{key,sc.Name,id,s.Name(id),sc.Rate,s.BeltTier,s.ArmTier,s.Limit,
            q==null?0:q.Layouts.Pages.Count,q==null?0:q.Parts,ports,inputs,
            q==null?0:q.Trial.Rate[id],exact,late,tests,worst,partial.Trim(),peak,span2,span3,cutoffMade,status,note}.Select(Cell).ToArray()));
        if(status!="ok")Console.WriteLine(key+" "+status+" "+note);
        return status=="ok";
    }

    // The same item may enter through a recipe inlet and an independent
    // coater inlet. Only the first one can limit this simulated recipe.
    static void DualUseFeed(Planner p,Stock basic){
        const int product=GameIds.ProliferatorII,ingredient=GameIds.ProliferatorI;
        foreach(int dock in new[]{0,1,2}){
            var s=basic.Fresh();
            s.Spray=1;s.Grade=1;s.Bonus=.125;s.Dock=dock;s.Doses=12;s.BeltTier=3;s.ArmTier=3;
            var chain=Build(p,s,Basket(product),60,null,ingredient);
            var q=ChainSheets.One(chain,s);
            var trial=new SupplyTrial(q,chain,s,product,60);
            var inlet=trial.Ports.Single(x=>x.Item==ingredient);
            A(inlet.Count==1&&inlet.Head>=0&&q.Bottles>0&&
                Math.Abs(inlet.Demand+q.Bottles-q.NetInlets[ingredient])<1e-6,"separate spray consumption");
            var result=trial.Measure(new Dictionary<SupplyTrial.Port,double>{{inlet,inlet.Demand/2}});
            A(result.Suggested==30&&result.Missing==ingredient&&result.Stage==product&&
                Math.Abs(result.Shortfall-inlet.Demand/2)<1e-6,"recipe feed distinct from spray belt");
            double rate;
            A(RateInput.Try(RateInput.Show(result.Suggested,true),true,out rate)&&rate==30,"replan in seconds");
        }
    }

    public static void EarlySupplyChecks(string file,string csv,string folder) {
        var buffered=new SupplyTrial.Estimate{Target=50,Rate=50.001,FeedLimit=49.999};
        A(!buffered.Met&&buffered.Suggested==49.999&&buffered.Rate==50.001,"do not replan above the sustainable supply");
        buffered.Rate=47.3;
        A(buffered.Suggested==47.3,"a feed ceiling must never hide measured underproduction");
        Stock basic;
        var p=Vanilla(file,out basic);
        DualUseFeed(p,basic);
        if(folder!="")Directory.CreateDirectory(folder);
        // Keep expected lockouts separate from failures on feasible lines.
        foreach(int locked in new[]{2001,2011,2302}) {
            var s=EarlyLineStock(basic,1,1,150);
            var available=s.Unlocked;
            s.Unlocked=id=>id!=locked&&available(id);
            var task=new AutoPlan{Recipes=p,Product=1101,PerMinute=90,Stock=s,Family=i=>i,Outside=new HashSet<int>()};
            AutoPlan.Result outcome=null;
            new RecipeSearch(task,new Dictionary<int,LocalFeed>(),new HashSet<int>()).Run(
                ()=>false,(m,r)=>{if(r.Complete)outcome=r;});
            A(outcome!=null&&outcome.Pick==null&&!String.IsNullOrEmpty(outcome.Problem),"expected lockout "+locked);
            Console.WriteLine("Locked "+locked+" rejected");
        }
        int lines=0,runs=0,lateRuns=0,failed=0;
        using(var log=String.IsNullOrEmpty(csv)?TextWriter.Null:new StreamWriter(csv,false,new System.Text.UTF8Encoding(true))) {
            log.WriteLine("case,group,id,product,goal,belt,arm,cap,pages,parts,ports,inputs,trial,exact,longExact,shortages,highestRatio,shortRatios,peakBudgetUsed,armsSpan2,armsSpan3,maxCutoffMade,status,note");
            foreach(int belt in new[]{1,2,3})foreach(int arm in new[]{1,2,3,4}) {
                foreach(var sc in EarlyLines(belt)){
                    lines++;
                    if(!EarlyTest(p,EarlyLineStock(basic,belt,arm,sc.Cap),sc,folder,log,ref runs,ref lateRuns))failed++;
                }
                log.Flush();
                Console.WriteLine("Done belt "+belt+" arm "+arm);
            }
        }
        Console.WriteLine("Early lines "+lines+", single-input shortages and cutoffs each "+runs+", late checks "+lateRuns+", failed "+failed);
        A(lines==336&&runs>=lines&&failed==0,"supply regression");
    }
}
