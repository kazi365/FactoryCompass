using System;
using System.Collections.Generic;
using System.Linq;

namespace FactoryCompass {
    // The game pairs the towers of one planet by item alone. A tower that
    // offers an intermediate serves every factory asking for it, and one that
    // asks for it takes from every factory. A closed line keeps what it makes
    // on its own belts. When one line cannot carry the order, the whole line
    // is repeated and every copy brings in its own ore.
    internal sealed partial class RecipeSearch {
        internal const int MostCopies=20;
        static readonly int[] CopySteps={2,3,5,7,10,14,MostCopies};
        sealed class Copy {
            internal int Count;
            internal AutoPlan Model;
            internal AutoPlan.Result Result;
            // The same weight for pieces and towers as in SheetCost.
            internal double Cost {get{var q=Result.Pick;return Count*(q.Area+.4*q.Parts+55*q.Docks);}}
        }
        bool Repeats {get{var s=root.Stock;return s.Closed&&s.Factory&&s.Single&&!s.IntegratedMall&&!s.Fractionate&&s.LoopRecipe==0;}}

        // Cells of machines and their belts. White matrix at 60 per minute
        // needs 10 thousand, purple at 1000 needs 30 thousand.
        const double WideLine=20000;
        void RunClosed(Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
            Copy best=null;string problem="";
            bool settled=false,held=false;
            // A short line is the answer. Only then does the search go on to
            // prepare the sliders, like that of any other line.
            RunLine(()=>stop()||held,(m,r)=>{
                if(!r.Complete)return;
                if(r.Pick==null||!string.IsNullOrEmpty(r.Problem)){problem=r.Problem;held=true;return;}
                if(!AutoPlan.LargeLine(r.Pick)){settled=true;publish(m,r);return;}
                held=true;r.Preparing=false;
                best=new Copy{Count=1,Model=m,Result=r};
            });
            if(settled||stop())return;
            // The shortest line decides whether the order can be done at all.
            Copy least=null,open=null;
            // Many rows of the same machines gain nothing from sections, and
            // drawing them takes longest. Such an order tries copies first.
            bool wide=best==null&&ChainSheets.LineSize(root,new Dictionary<int,double>()).Area>WideLine;
            if(best==null&&!wide)best=Sections(1,stop);
            if(stop())return;
            if(best==null){
                int cut=LongestBranch();
                // A recipe that cannot be made at all gains nothing from copies.
                if(cut<0){publish(root,new AutoPlan.Result{Complete=true,Problem=problem});return;}
                least=LineOf(MostCopies,stop);
                if(stop())return;
                open=Stages(stop);
                if(stop())return;
                if(least==null&&open!=null){publish(open.Model,open.Result);return;}
                for(int k=wide?-1:0;least==null&&best==null&&k<3;k++){best=Sections(k<0?1:CopySteps[k],stop);if(stop())return;}
                least=least??best;
                if(least==null){publish(root,new AutoPlan.Result{Complete=true,Problem=Oversized(problem,cut)});return;}
            }
            // Copies of a line in sections gain nothing over fewer and longer
            // ones. Only a line that fits into a single block may.
            bool folded=best!=null&&best.Result.Pick.InSections;
            if(folded&&least==null)least=LineOf(MostCopies,stop);
            if(stop())return;
            // One count on its own seldom settles it, so two are drawn at a time.
            var pair=new Copy[2];
            for(int k=folded&&(least==null||least.Result.Pick.InSections)?CopySteps.Length:0;k<CopySteps.Length;k++){
                int n=CopySteps[k],from=k;
                if(k%2==0)pair=Workers.Map(Math.Min(2,CopySteps.Length-k),i=>
                    CopySteps[from+i]==MostCopies&&least!=null?least:LineOf(CopySteps[from+i],stop));
                var next=pair[k%2];
                if(stop())return;
                if(root.Trace!=null)root.Trace("COPIES "+n+(next==null?" none":" of "+next.Result.Pick.Area+" cells"));
                if(next==null)continue;
                bool better=best==null||next.Cost<best.Cost*.97;
                // One size of line can be awkward to lay out, so look one
                // step further before settling.
                if(better)best=next;
                else if(best.Count>1||n>2)break;
            }
            if(open!=null&&open.Cost<=best.Cost)best=open;
            if(best.Count==1){
                if(best.Result.Pick.InSections)best.Model.PublishChecked(best.Result,r=>publish(best.Model,r),stop);
                else publish(best.Model,best.Result);
                return;
            }
            PublishCopies(best,stop,publish);
        }
        // Without towers no other factory can reach the goods, so repeating
        // single stages is as safe as repeating the line.
        Copy Stages(Func<bool> stop){
            var s=root.Stock.Fresh();s.Closed=false;
            if(!ChainSheets.MayRepeat(s))return null;
            var model=new AutoPlan{Product=root.Product,PerMinute=root.PerMinute,Recipes=root.Recipes,Family=root.Family,
                Stock=s,Outside=new HashSet<int>(root.Outside),Trace=root.Trace};
            Copy found=null;
            new RecipeSearch(model,local,inside).RunLine(()=>stop()||found!=null,(m,r)=>{
                if(r.Complete&&r.Pick!=null&&string.IsNullOrEmpty(r.Problem)){r.Preparing=false;found=new Copy{Count=1,Model=m,Result=r};}
            });
            return found;
        }
        Copy LineOf(int n,Func<bool> stop){
            var s=root.Stock.Fresh();
            var bag=s.Bag;s.Bag=id=>bag(id)/n;
            // Copies stand side by side, so all of them use towers both ways.
            s.DockSide=0;
            var model=new AutoPlan{Product=root.Product,PerMinute=root.PerMinute/n,Recipes=root.Recipes,Family=root.Family,
                Stock=s,Outside=new HashSet<int>(root.Outside),Trace=root.Trace};
            // Measured local supplies belong to the whole order, not to each copy.
            var run=new RecipeSearch(model,new Dictionary<int,LocalFeed>(),inside);
            Copy found=null;
            run.RunLine(stop,(m,r)=>{
                if(r.Complete&&r.Pick!=null&&string.IsNullOrEmpty(r.Problem)&&r.Pick.Single)
                    found=new Copy{Count=n,Model=m,Result=r};
            });
            return found;
        }
        // A line that is too long for one block of rows, cut into sections
        // that hand their goods on by belt.
        Copy Sections(int n,Func<bool> stop){
            if(stop())return null;
            var plain=root.Stock.Fresh();
            var bag=plain.Bag;plain.Bag=id=>bag(id)/n;
            if(n>1)plain.DockSide=0;
            // Long belts are shared by many goods, so the best ones it is.
            if(plain.BeltTier==0)plain.BeltTier=1+Array.FindLastIndex(Stock.Belts,id=>plain.Unlocked(id));
            if(plain.ArmTier==0)plain.ArmTier=1+Array.FindLastIndex(Stock.Arms,id=>plain.Unlocked(id));
            try{
                // Of the processes worth drawing, the one that suits the
                // weights best. A line this long has no time for more.
                var run=new RecipeSearch(new AutoPlan{Product=root.Product,PerMinute=root.PerMinute/n,Recipes=root.Recipes,Family=root.Family,
                    Stock=plain,Outside=new HashSet<int>(root.Outside)},n==1?local:new Dictionary<int,LocalFeed>(),inside);
                run.Generate(stop);
                var ways=run.options.Count==0?null:run.Frontier(stop).Concat(run.options.Take(1)).Where(o=>o.Demand!=null&&!o.Model.Stock.Fractionate&&o.Model.Stock.LoopRecipe==0)
                    .Select(o=>new{Option=o,Size=ChainSheets.LineSize(o.Model,o.Feeds)}).Where(o=>o.Size.Area>0).ToList();
                if(ways==null||ways.Count==0)return null;
                var floor=Objective.Min(ways.Select(o=>o.Size));
                var way=ways.OrderBy(o=>o.Size.Score(plain.Weights,floor)).First().Option;
                var model=way.Model;var s=model.Stock;model.Trace=root.Trace;
                ChainSheets pick;
                using(Layout.BeginRouting())pick=ChainSheets.Sectioned(model,s,stop,root.Trace);
                return pick==null?null:new Copy{Count=n,Model=model,
                    Result=new AutoPlan.Result{Pick=pick,Equipment=s,Complete=true,Tested=1,Forecasts=1,AutomaticFeeds=way.Auto}};
            }catch(InvalidOperationException){return null;}
             catch(OperationCanceledException){return null;}
        }
        void PublishCopies(Copy line,Func<bool> stop,Action<AutoPlan,AutoPlan.Result> publish){
            var s=line.Model.Stock.Fresh();s.Bag=root.Stock.Bag;
            var model=new AutoPlan{Product=root.Product,PerMinute=root.PerMinute,Recipes=root.Recipes,Family=root.Family,
                Stock=s,Outside=new HashSet<int>(line.Model.Outside),Trace=root.Trace};
            model.Chain=new SupplyChain(root.Recipes,s,root.Family,order,root.PerMinute,model.Outside,new PlantBalance(),false,true);
            Stock gear;
            var set=ChainSheets.Repeated(model.Chain,line.Model.Chain,line.Result,line.Count,stop,out gear);
            gear.Bag=root.Stock.Bag;
            var result=new AutoPlan.Result{Pick=set,Equipment=gear,Complete=true,SplitReason="一条产线放不下",
                Tested=line.Result.Tested,Forecasts=line.Result.Forecasts};
            var sheet=set.BeltCopies?set.PlaceModules(gear,model.Product,stop):set.JoinSheets(gear,model.Product,stop);
            if(sheet!=set){
                result.AlternativePages=sheet;result.AlternativeEquipment=gear;
                result.SwitchPages();
            }
            if(stop())return;
            model.PublishChecked(result,r=>publish(model,r),stop);
        }
        string Oversized(string problem,int cut){
            var s=root.Stock;
            string advice=(cut>0?"把「"+s.Name(cut)+"」改成外接":"多外接几样半成品")+
                (s.Dock==0?"，或改用物流塔。":"，或允许半成品进塔。");
            return string.IsNullOrEmpty(problem)||problem.StartsWith("产线过宽")?
                s.Name(root.Product)+" 工序太多，整条放不进一张图。请"+advice:problem.TrimEnd('。')+"。可以"+advice;
        }
        // The intermediate that takes the most stages with it when it comes
        // from outside instead, or -1 when the order cannot be made.
        int LongestBranch(){
            try{
                var plain=Demand(Fork(root.Stock.RecipeIds,root.Outside));
                return plain.Steps.Where(n=>!n.IsFinal&&!inside.Contains(n.Id)).Select(n=>new{n.Id,
                    Left=Demand(Fork(root.Stock.RecipeIds,new HashSet<int>(root.Outside){n.Id})).Steps.Count()})
                    .OrderBy(x=>x.Left).ThenBy(x=>x.Id).Select(x=>x.Id).FirstOrDefault();
            }catch(InvalidOperationException){return -1;}
        }
    }
}
