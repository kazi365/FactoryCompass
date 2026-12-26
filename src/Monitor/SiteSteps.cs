using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    internal enum SiteStepKind {Build,Power,Carriers,Feed,Output}
    internal enum SiteAct {None,Go,Load,Look}

    // Drones, vessels, warpers or bots that one tower or delivery box needs.
    internal sealed class CarrierNeed {
        internal int Entity,Item,Have,Want;
        internal int Lack {get{return Math.Max(0,Want-Have);}}
    }
    // Where goods enter from outside the plan: the head of a belt, the slot
    // of a tower or a delivery box.
    internal sealed class SiteInlet {
        internal int Part,Item,Slot=-1;
        internal double Rate;
        internal bool Fed;
    }
    // Everything SiteReader finds out about a building site.
    internal sealed class SiteState {
        internal int Parts,Sites,Pages=1,Placed=1;
        internal bool Away;
        internal readonly Dictionary<int,int> Missing=new Dictionary<int,int>();
        internal bool NeedsPower=true;
        internal int Plugged,Dark;
        internal double Served=1;
        // Metres from the new pylons to the grid when the sheet was placed.
        internal double Gap;
        internal bool NeedsCarriers;
        internal int TowersLeft;
        internal readonly List<CarrierNeed> Carriers=new List<CarrierNeed>();
        internal readonly Dictionary<int,int> Bag=new Dictionary<int,int>();
        internal readonly List<SiteInlet> Inlets=new List<SiteInlet>();
        internal bool Measures,Measured,Met,Stalled;
        internal double Rate,Target;
        // The product that lags behind if there are several, and what most
        // machines wait for.
        internal int Product,Waiting;
    }
    internal sealed class SiteStep {
        internal SiteStepKind Kind;
        // Idle: nothing to do before an earlier step is through.
        internal bool Done,Warn,Idle;
        internal string Note="";
        internal SiteAct Act;
        // What is lacking, with the pieces. Zero pieces: only the picture.
        internal readonly List<KeyValuePair<int,int>> Items=new List<KeyValuePair<int,int>>();
        internal string Name {get{return Names[(int)Kind];}}
        static readonly string[] Names={"施工","供电","运输机","接料","产量"};
    }
    // Turns the state of a site into the short list the player sees. Free of
    // game state, so that the offline checks can run it.
    internal static class SiteSteps {
        internal static List<SiteStep> Of(SiteState s){
            var steps=new List<SiteStep>{Build(s)};
            if(s.NeedsPower)steps.Add(Power(s));
            if(s.NeedsCarriers)steps.Add(Carriers(s));
            if(s.Inlets.Count>0)steps.Add(Feed(s));
            if(s.Measures)steps.Add(Output(s,steps.All(x=>x.Done)));
            return steps;
        }
        internal static bool Finished(List<SiteStep> steps){return steps.All(s=>s.Done);}
        // The step that the main button belongs to.
        internal static SiteStep Now(List<SiteStep> steps){
            return steps.FirstOrDefault(s=>!s.Done&&!s.Idle&&s.Act!=SiteAct.None);
        }
        static SiteStep Build(SiteState s){
            var step=new SiteStep{Kind=SiteStepKind.Build,Done=s.Sites==0&&s.Placed>=s.Pages};
            // Several sheets go down with one press. Say how many of them stand.
            string sheets=s.Pages>1?s.Placed+" / "+s.Pages+" 张":"";
            if(step.Done||s.Sites==0){step.Note=sheets==""?"":"已放 "+sheets;return step;}
            foreach(var m in s.Missing.Where(m=>m.Value>0).OrderByDescending(m=>m.Value).ThenBy(m=>m.Key))step.Items.Add(m);
            step.Warn=step.Items.Count>0||s.Away;
            step.Note=(sheets==""?"":sheets+"，")+(s.Away?"走近才会接着建":(s.Parts-s.Sites)+" / "+s.Parts+" 件");
            if(s.Away)step.Act=SiteAct.Go;
            return step;
        }
        static SiteStep Power(SiteState s){
            var step=new SiteStep{Kind=SiteStepKind.Power,Idle=s.Plugged==0,Done=s.Plugged>0&&s.Dark==0&&s.Served>=DiagnosticClosedLoop.GridThreshold};
            // Known before the first machine stands. After that its own state counts.
            if(step.Idle&&s.Gap>0)step.Note=s.Gap>999?"本星还没有电网":"离电网还差 "+Math.Ceiling(s.Gap)+" 米";
            if(step.Idle||step.Done)return step;
            step.Warn=true;step.Act=SiteAct.Go;
            step.Note=s.Dark>0?s.Dark+" 台没通电":"发电只够 "+Math.Floor(100*s.Served)+"%";
            return step;
        }
        static SiteStep Carriers(SiteState s){
            var step=new SiteStep{Kind=SiteStepKind.Carriers};
            var lack=s.Carriers.Where(c=>c.Lack>0).GroupBy(c=>c.Item).ToDictionary(g=>g.Key,g=>g.Sum(c=>c.Lack));
            if(lack.Count==0){
                step.Done=s.TowersLeft==0;step.Idle=!step.Done;
                return step;
            }
            foreach(var l in lack.OrderByDescending(l=>l.Value).ThenBy(l=>l.Key))step.Items.Add(l);
            step.Warn=true;
            if(lack.Keys.Any(id=>Held(s,id)>0))step.Act=SiteAct.Load;
            else step.Note="背包里没有";
            return step;
        }
        static int Held(SiteState s,int id){int n;return s.Bag.TryGetValue(id,out n)?n:0;}
        static SiteStep Feed(SiteState s){
            var open=s.Inlets.Where(i=>!i.Fed).ToList();
            var step=new SiteStep{Kind=SiteStepKind.Feed,Done=open.Count==0};
            if(step.Done)return step;
            foreach(int id in open.GroupBy(i=>i.Item).OrderByDescending(g=>g.Sum(i=>i.Rate)).ThenBy(g=>g.Key).Select(g=>g.Key))
                step.Items.Add(new KeyValuePair<int,int>(id,0));
            step.Warn=true;step.Act=SiteAct.Go;step.Note="还有 "+open.Count+" 处";
            return step;
        }
        static SiteStep Output(SiteState s,bool ready){
            var step=new SiteStep{Kind=SiteStepKind.Output,Done=s.Met,Idle=!s.Met&&!s.Measured&&!ready};
            if(step.Idle)return step;
            step.Note=s.Measured||s.Met?Amount(s.Rate,s.Target)+" / "+Amount(s.Target,s.Target)+" 每分":"正在测";
            if(s.Measured&&s.Product>0&&!s.Met)step.Items.Add(new KeyValuePair<int,int>(s.Product,0));
            if(s.Met||!s.Stalled)return step;
            step.Warn=true;step.Act=SiteAct.Look;
            if(s.Waiting>0){step.Note+="，缺";step.Items.Clear();step.Items.Add(new KeyValuePair<int,int>(s.Waiting,0));}
            return step;
        }
        static string Amount(double value,double target){
            return Math.Round(value,target<10?1:0).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture);
        }

        // Too few for all: everyone gets the same share of what they lack,
        // and at least one as long as there is one for each.
        internal static int[] Share(IList<int> lack,int stock){
            var give=new int[lack.Count];
            long all=lack.Sum(n=>(long)Math.Max(0,n));
            if(all<=0||stock<=0)return give;
            if(stock>=all){for(int i=0;i<give.Length;i++)give[i]=Math.Max(0,lack[i]);return give;}
            var order=Enumerable.Range(0,give.Length).Where(i=>lack[i]>0).OrderByDescending(i=>lack[i]).ToList();
            foreach(int i in order){if(stock==0)return give;give[i]=1;stock--;}
            all-=order.Count;
            if(all<=0||stock==0)return give;
            int left=stock;
            foreach(int i in order){int n=(int)((long)(lack[i]-1)*stock/all);give[i]+=n;left-=n;}
            foreach(int i in order){if(left==0)break;if(give[i]<lack[i]){give[i]++;left--;}}
            return give;
        }
    }
}
