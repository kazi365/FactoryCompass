// Whether a line keeps its goal, judged by whole products. At 2.25 a minute a steady line gives two or three, so single minutes say nothing.
using System;using System.Collections.Generic;using System.Linq;
static class Verdict {
    // Fifty products: one more or less from counting is two percent, so a steady line never falls below 97 and one that lacks five never reaches it.
    const int Pieces=50;
    public static int Window(double goal)=>goal>0?Math.Max(5,(int)Math.Ceiling(Pieces/goal)):5;
    // For the short look at pauses inside the window: ten products. From ten a minute on this is one minute.
    static int Stretch(double goal)=>Math.Max(1,(int)Math.Ceiling(10/goal));
    /// <summary>Enough: the whole window reaches the goal and no stretch of it falls behind. `rate` is the products of each minute.</summary>
    public static bool Settled(List<double> rate,double goal){
        int all=Window(goal),part=goal>0?Stretch(goal):1;if(goal<=0||rate.Count<=all)return false;
        double want=goal*all;if(rate.Skip(rate.Count-all).Sum()<Math.Min(want*.985,want-1))return false;
        for(int i=rate.Count-all;i+part<=rate.Count;i++)if(rate.Skip(i).Take(part).Sum()<goal*part*.9)return false;
        return true;
    }
    public static double Mean(List<double> rate,int last)=>rate.Count==0?0:rate.Skip(rate.Count-last).Average();
    public static bool Kept(double steady,double goal)=>goal<=0||steady>=goal*.97;
    /// <summary>What the player gets against what the machines make, over the same minutes. A stack of four on its way is no loss.</summary>
    public static string Lost(double made,double got,int minutes)=>(made-got)*minutes>Math.Max(4,made*minutes*.05)?$"机器每分钟做 {made:0.##}，出口只收到 {got:0.##}":null;

    /// <summary>A line that had its goal and lost it again: three minutes (or ten products) below 80 percent, from ten minutes after it got there. The end of a run says nothing about its middle.</summary>
    public static string Dip(List<double> rate,double goal){
        int from=rate.FindIndex(r=>r>=goal*.95),part=goal>0?Math.Max(3,Stretch(goal)):3;if(goal<=0||from<0)return null;
        double low=goal*.8;int at=-1;
        for(int i=from+10;i+part<=rate.Count;i++){double now=rate.Skip(i).Take(part).Average();if(now<low){low=now;at=i;}}
        return at<0?null:$"达标后又掉产，第 {at+1} 分钟起每分钟只有 {low:0.#}";
    }

    /// <summary>A line that keeps losing a little: seen over the whole time from ten minutes after it had its goal, not only at the end.</summary>
    public static string Sagged(List<double> rate,double goal){
        int from=rate.FindIndex(r=>r>=goal*.95)+10;if(goal<=0||from<10||rate.Count-from<30)return null;
        double mean=rate.Skip(from).Average();return mean>=goal*.95?null:$"达标后没有稳住，从第 {from+1} 分钟起平均每分钟只有 {mean:0.#}";
    }

    // One product every `ticks`, the first at `phase`, counted by the minute as the scene does.
    static List<double> Line(double ticks,double phase,int minutes){var r=new double[minutes];for(double t=phase;t<minutes*3600.0;t+=ticks)r[(int)(t/3600)]++;return r.ToList();}
    // The run as Scene.Plan judges it when it ends after `minutes`.
    static bool Passes(List<double> all,double goal){
        for(int n=1;n<=all.Count;n++){var r=all.GetRange(0,n);if(Settled(r,goal))return Kept(Mean(r,Window(goal)),goal);}
        return Kept(Mean(all,Math.Min(all.Count,Math.Max(all.Count/3,Window(goal)))),goal);
    }
    public static void Check(){
        int runs=0;void Is(bool ok,string what){runs++;if(!ok)throw new Exception(what);}
        // the logistics station of round 509c6fc: one every 1600 ticks, 2.25 a minute
        foreach(double ticks in new[]{1600,2400,900,640,450,370,300,60,3.6})for(int k=0;k<40;k++){
            double goal=3600/ticks,phase=ticks*k/40;int window=Window(goal);
            for(int n=window+1;n<=window+45;n+=n<window+25?1:5){
                Is(Kept(Mean(Line(ticks,phase,n),window),goal),$"steady {goal:0.##} a minute falls short after {n} minutes");
                Is(!Kept(Mean(Line(ticks/.95,phase,n),window),goal),$"five percent less than {goal:0.##} passes after {n} minutes");
            }
            Is(Settled(Line(ticks,phase,window+1),goal),$"steady {goal:0.##} a minute does not settle");
            Is(!Passes(Line(ticks/.95,phase,window+45),goal),$"five percent less than {goal:0.##} settles");
        }
        var pause=Line(1600,0,40);for(int i=30;i<36;i++)pause[i]=0;Is(!Settled(pause,2.25),"a pause of six minutes settles");
        // white matrix at 60 a minute, minutes 40 to 60 of a sheet that ran out of a shared crystal
        var lost=Enumerable.Repeat(60.0,40).Concat(new double[]{60,60,58,60,59,37,25,0,0,14,36,47,46,60,60}).Concat(Enumerable.Repeat(60.0,60)).ToList();
        Is(Dip(lost,60)!=null,"a stop in the middle passes");Is(Dip(Line(1600,0,120),2.25)==null,"a slow steady line dips");
        var once=Enumerable.Repeat(60.0,90).ToList();once[50]=30;Is(Dip(once,60)==null,"one weak minute counts as a dip");
        // white matrix at 60 a minute in the game: 52.8 over an hour without one real stop
        var weak=Enumerable.Repeat(60.0,5).Concat(Enumerable.Repeat(52.8,60)).ToList();
        Is(Dip(weak,60)==null&&Sagged(weak,60)!=null,"an hour at 88 percent passes");Is(Sagged(once,60)==null&&Sagged(Line(1600,0,120),2.25)==null,"a steady line sags");
        // large orders are judged as before: five minutes, each at 90 percent
        var random=new Random(1);
        for(int k=0;k<4000;k++){double goal=14+random.Next(1000);var r=Enumerable.Range(0,6+random.Next(6)).Select(_=>Math.Round(goal*(.86+.2*random.NextDouble()))).ToList();
            var five=r.Skip(r.Count-5);Is(Settled(r,goal)==(five.Average()>=goal*.985&&five.Min()>=goal*.9),$"another verdict at {goal}");}
        Is(Lost(60,60,5)==null&&Lost(2.25,2.1,23)==null&&Lost(60,40,5)!=null&&Lost(2.25,1.5,23)!=null,"made and received");
        Console.WriteLine("Verdict OK, "+runs+" cases");
    }
}
public static partial class Scene { public static void Verdicts(string a,string b,string c)=>Verdict.Check(); }
