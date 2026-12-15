using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using FactoryCompass;

public static partial class ChainTests {
    public static string SupplyCsv;
    // The full-feed benchmark remains independent. These are hard audit
    // failures; the CSV also records every strict shortfall without rounding.
    public static int SupplyErrors;
    static void MeasureSupply(Scenario sc, AutoPlan model, AutoPlan.Result r, string mode){
        var q=r.Pick;
        string kind=q.SpecialLine?"special":q.Modular?"module":"line";
        int id=sc.Id;
        var chain=model.Chain;
        string why="",budget="",waited="";
        double full=-1,half=-1,weak=-1,initial=-1,cut=-1,util=-1,baseline=q.SpecialLine?q.Capacity[id]:sc.Rate;
        int inputs=0,starved=-1,first=0,seconds=0,key=0,blocked=0,side=0;
        bool strict=false;
        double margin=-1,day=-1;
        int daySafe=-1;
        int reserveSafe=-1,oneInput=0;
        double oneRate=-1;
        try{
            var net=q.SpecialLine?q.NetInlets.Where(x=>x.Key!=q.Drug).ToDictionary(x=>x.Key,x=>x.Value):
                chain.Active.Where(n=>n.Recipe==null&&n.Import>1e-8).ToDictionary(n=>n.Id,n=>n.Import);
            inputs=net.Count;
            if(inputs==0)throw new Exception("no inputs");
            budget=String.Join(" ",net.OrderBy(x=>x.Key).Select(x=>x.Key+"="+x.Value.ToString("0.########",CultureInfo.InvariantCulture)).ToArray());
            Func<Dictionary<int,double>,int,FactoryCompass.FlowResult> test=(limits,duration)=>
                q.SpecialLine?q.ForecastSpecialSupply(r.Equipment,limits,null,duration):
                q.Modular?q.ForecastModuleSupply(chain,r.Equipment,limits,null,duration,Math.Min(10800,duration/2)):
                q.ForecastSupply(chain,r.Equipment,limits,null,duration,false,Math.Min(10800,duration/2));
            initial=test(net,0).Rate[id];
            const int durationSeconds=21600;
            var exact=test(net,durationSeconds);
            exact.First.TryGetValue(id,out first);
            seconds=exact.Seconds;
            full=exact.Rate[id];
            starved=exact.Starved==null?0:exact.Starved.Count;
            if(starved>0)waited=String.Join(" ",exact.Starved.Values.GroupBy(x=>x).Select(g=>g.Key+"x"+g.Count()).ToArray());
            blocked=exact.FatalBlocked;
            side=exact.SideBlocked;
            var reduced=test(net.ToDictionary(x=>x.Key,x=>x.Value*.5),durationSeconds);
            half=reduced.Rate[id];
            cut=test(net.ToDictionary(x=>x.Key,x=>0.0),0).Rate[id];
            if(kind=="line"){
                util=Math.Max(exact.Made[id],2*reduced.Made[id])*60/(durationSeconds*sc.Rate);
                if(util>1+1e-7)why+=" mass";
            }
            strict=AutoPlan.Safe(exact)&&full>=sc.Rate*FactoryCompass.FlowResult.Target;
            if(!strict){
                var extended=test(net,86400);
                day=extended.Rate[id];
                daySafe=AutoPlan.Safe(extended)&&day>=sc.Rate*FactoryCompass.FlowResult.Target?1:0;
                var extra=test(net.ToDictionary(x=>x.Key,x=>x.Value*1.05),durationSeconds);
                margin=extra.Rate[id];
                reserveSafe=AutoPlan.Safe(extra)&&margin>=sc.Rate*FactoryCompass.FlowResult.Target?1:0;
            }
            // More of every material can aggravate a priority merge.
            // Probe one inlet at a time without changing the original verdict.
            if(daySafe==0 && reserveSafe==0){
                foreach(var item in net.Keys.OrderBy(x=>x)){
                    var change=new Dictionary<int,double>(net);
                    change[item]*=1.05;
                    var trial=test(change,durationSeconds);
                    if(!AutoPlan.Safe(trial)||trial.Rate[id]<sc.Rate*FactoryCompass.FlowResult.Target)continue;
                    oneInput=item;
                    oneRate=trial.Rate[id];
                    break;
                }
            }
            key=net.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key).First().Key;
            net[key]*=.5;
            weak=inputs==1?half:test(net,durationSeconds).Rate[id];
            if(full<=1e-8||side>0)why+=" blocked";
            if(cut>1e-7)why+=" cutoff";
            if(half>=baseline*.999||weak>=baseline*.999)why+=" insensitive";
            if(!strict)why+=" short";
            if(daySafe==0&&reserveSafe==0&&oneInput==0)why+=" unresolved";
        }catch(Exception e){why=e.GetType().Name+" "+e.Message;}
        if(why.Trim()!=""&&why.Trim()!="short")SupplyErrors++;
        File.AppendAllText(SupplyCsv,string.Join(",",new object[]{sc.Name,id,model.Stock.Name(id),mode,kind,sc.Rate,
            q.Trial.Rate[id],full,half,weak,inputs,starved,waited,why.Trim(),budget,q.Layouts.Pages.Count,q.Parts,q.Area,q.Drug,q.Bottles,initial,first,seconds,baseline,key,blocked,side,cut,util,strict?1:0,margin,reserveSafe,day,daySafe,oneInput,oneRate}.Select(Cell).ToArray())+"\n");
    }
}
