using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        // All layout work runs on a snapshot. Only the main thread may
        // replace the displayed result, and only for the same order.
        sealed class ShopSearch {
            internal WorkspaceTicket Ticket;
            internal PlanKey Key;
            internal Dictionary<int,LocalFeed> Local;
            internal Func<Func<bool>,ShopPlan> Build;
            internal Action<string> Rejected;
            internal ShopPlan Result;
            internal Exception Error;
            internal volatile bool Stopped,Done;
            internal void Run(object state){
                try{Result=Build(()=>Stopped);}
                catch(OperationCanceledException){}
                catch(Exception ex){Error=ex;}
                finally{Done=true;}
            }
        }
        ShopSearch shopSearch;
        sealed class GoalSearch {
            internal AutoPlan Factory;
            internal AutoPlan.Result Replanned;
            internal string SavedChoice;
            internal ChainSheets Source,Result;
            internal SupplyChain Chain;
            internal Stock Stock;
            internal Exception Error;
            internal volatile bool Stopped,Done;

            internal void Run(object state){
                try{
                    if(Factory==null)Result=AutoPlan.BestGoal(Chain,Stock,Source,()=>Stopped);
                    else if(Factory.Stock.Closed)new RecipeSearch(Factory,new Dictionary<int,LocalFeed>(),new HashSet<int>())
                        .Run(()=>Stopped,(m,r)=>{if(r.Complete){Factory=m;Replanned=r;}});
                    else Factory.Run(()=>Stopped,r=>{if(r.Complete)Replanned=r;});
                }
                catch(OperationCanceledException){}
                catch(Exception ex){Error=ex;}
                finally{Done=true;}
            }
        }
        GoalSearch goalSearch;
        AutoPlan.Result takenPlan;
        bool ReplanningFactory {get{return goalSearch!=null&&goalSearch.Factory!=null;}}
        string goalFailure="";

        void CancelGoalSearch(){
            pendingShop=false;deferredShopFailure=null;
            if(shopSearch!=null)shopSearch.Stopped=true;
            shopSearch=null;
            if(goalSearch!=null)goalSearch.Stopped=true;
            goalSearch=null;goalFailure="";
        }
        void AssistTick(){
            if(!AtWorkspace&&page==Page.Goals&&MallGoals&&(lastPlace!=Location()||!Here(lastSession)||
                World.Playing&&shopResult!=null&&shopResult.Stock.Limit!=World.Limit)){
                buy.Clear();ResetShopRoute();ComputePlan(true);return;
            }
            if(shopSearch!=null){
                if(page!=Page.Goals){CancelGoalSearch();return;}
                if(!shopSearch.Done)return;
                var ready=shopSearch;shopSearch=null;
                if(ready.Ticket!=null&&(!AtWorkspace||!workspace.Accepts(ready.Ticket)))return;
                if(ready.Result!=null){shopShelf.Keep(ready.Key,ready.Result,ready.Local);ShowShop(ready.Result);}
                else{
                    planIssue=ready.Error==null?"规划已取消":ready.Error.Message;
                    if(ready.Rejected!=null)ready.Rejected(planIssue);
                    else if(ready.Error!=null)Logger.LogWarning("Shop planner: "+ready.Error);
                }
                Dirty();return;
            }
            if(ViewingMonitor(MonitorTab.Acceptance)&&Time.unscaledTime>diagnosticsUi.NextSample)RefreshMonitor();
            if(goalSearch!=null&&(page!=Page.Goals||goalSearch.Source!=sheets||goalSearch.Chain!=chain))
                CancelGoalSearch();
            if(ReplanningFactory){
                if(lastPlace!=Location()||!Here(lastSession)){
                    ComputePlan(true);return;
                }
                if(!goalSearch.Done)return;
                var work=goalSearch;goalSearch=null;
                var plan=work.Replanned;
                if(plan!=null&&plan.Pick!=null){
                    ApplyPagePreference(work.Factory,plan,work.SavedChoice);
                    takenPlan=plan;
                    chain=work.Factory.Chain;sheets=plan.Pick;
                    if(plan.Repeat>1){
                        // Building and checking go by one sheet at a time.
                        mallUi.RateTargets[work.Factory.Product]=work.Factory.PerMinute;lineUi.ExpandedTarget=0;
                        Alert("一张放不下，改成每张 "+Num(work.Factory.PerMinute)+" / 分，共要 "+plan.Repeat+" 张");
                    }
                    lineUi.ActiveStock=plan.Equipment;
                    mallUi.Choices.Add(sheets);
                    alternativePageStock=plan.AlternativeEquipment;
                    if(plan.AlternativePages!=null)mallUi.Choices.Add(plan.AlternativePages);
                }else{
                    planIssue=plan!=null?plan.Problem:work.Error!=null?work.Error.Message:"规划已取消";
                }
                Dirty();return;
            }
            if(page!=Page.Goals||sheets==null||sheets.Trial!=null||chain==null||goalFailure!="")return;
            if(goalSearch==null){
                goalSearch=new GoalSearch{Source=sheets,Chain=chain,Stock=lineUi.ActiveStock};
                ThreadPool.QueueUserWorkItem(goalSearch.Run);
                return;
            }
            if(!goalSearch.Done)return;
            var finished=goalSearch;goalSearch=null;
            if(finished.Result!=null)sheets=finished.Result;
            else{
                goalFailure="无法核对产量，已保留初步布局";
                Logger.LogWarning("Goal forecast: "+finished.Error);
            }
            Dirty();
        }
    }
}
