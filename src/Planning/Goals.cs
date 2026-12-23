using System;
using System.Linq;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        static int StackFor(int id){return Math.Max(1,LDB.items.Select(id).StackSize);}
        double TargetFor(int id,bool stock){
            int n;
            if(stock)return mallUi.ShelfTargets.TryGetValue(id,out n)?n:StackFor(id);
            double rate;return mallUi.RateTargets.TryGetValue(id,out rate)?rate:targets[goalIndex];
        }
        void EditTarget(){
            Section(mallUi.Refill?"成品箱上限":"目标产量");
            int step=StackFor(mallUi.EditingGoal),cap=mallUi.Refill?step*30*StorageDepth():10000;
            Icon(body,mallUi.EditingGoal,236,150,56);
            Title(body,World.Name(mallUi.EditingGoal),308,148,360,34,20);
            Label(body,mallUi.Refill?"箱子里最多放多少件，满了就停产":"每分钟要做多少件，会自动安排设备",308,182,360,26,13,Mute);
            Label(body,mallUi.Refill?"每格 "+step+" 件，按整格向上取整，最多 "+cap+" 件":"可以写小数或算式，例如 60 × 3，最多 10,000 件",236,312,432,28,13,Mute);
            ButtonAt(body,"应用",690,522,190,42,ApplyTarget,2,16);
        }
        void ApplyTarget(){
            int step=StackFor(mallUi.EditingGoal),cap=mallUi.Refill?step*30*StorageDepth():10000;
            double value;
            if(mallUi.Refill?(!Expression.Try(goalField.text,out value)||!(value>=1&&value<=cap)||Math.Truncate(value)!=value):!RateInput.Try(goalField.text,false,out value)){
                Alert(mallUi.Refill?"请输入 1 至 "+cap+" 的整数。":"请输入有效产量。");return;
            }
            if(mallUi.Refill)mallUi.ShelfTargets[mallUi.EditingGoal]=(int)Math.Ceiling(value/step)*step;
            else mallUi.RateTargets[mallUi.EditingGoal]=value;
            ComputePlan();Back();
        }
        Stock alternativePageStock;
        void GoalsView(){
            if(MallGoals){ShopWorkbench();return;}
            Section("高级调整");
            mallUi.Refill=false;
            var items=mallUi.Basket.OrderBy(q=>q.Key).ToArray();
            int listHeight=Math.Min(items.Length,3)*54;
            Rows(body,"goals",24,70,856,listHeight,items.Length,54,(host,i)=>{
                int id=items[i].Key;double n=TargetFor(id,false);
                float w=host.sizeDelta.x;
                var row=Round(host,0,0,w,48,Panel,8);
                Icon(row,id,14,8,32);Title(row,World.Name(id),58,0,320,48,15);
                Right(row,"目标产量",w-340,0,120,48,13,Mute);
                HintOn(ButtonAt(row,n+" / 分",w-206,7,192,34,delegate{
                    mallUi.EditingGoal=id;goalField.text=RateInput.Show(n,false);focusGoal=true;Go(Page.EditTarget);
                },0,15),"点击修改，可以写小数或算式");
            });
            FactorySettings(70+listHeight);
            bool pending=shopSearch!=null||ReplanningFactory||sheets!=null&&sheets.Trial==null&&chain!=null&&goalFailure=="";
            if(sheets!=null){
                var bar=Round(body,24,424,856,60,Panel,8);
                var bp=sheets.Layouts.Pages[0];
                int machines=sheets.Units.Values.Sum(x=>x.Count);
                var inputs=sheets.Modular?sheets.NetInlets.Keys.ToArray():sheets.Layouts.Strips.SelectMany(x=>x.Feeds).Distinct().ToArray();
                GoalMetric(bar,16,170,"占地",sheets.OnePlacement?bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格":sheets.Area+" 格");
                GoalMetric(bar,192,140,"生产设备",machines+" 台");
                GoalMetric(bar,350,180,sheets.Modular?sheets.Level.Count+" 张，最大一张":"建造用料",(sheets.Modular?sheets.LargestPage:sheets.Parts)+" 件");
                GoalMetric(bar,540,150,"总功率",Num(sheets.TotalMW)+" MW");
                GoalMetric(bar,706,140,"进料",inputs.Length+" 种");
                GoalStatus(inputs,pending);
            }else if(!pending)Center(body,planIssue,33,424,838,56,16,Gold);
            if(pending)ButtonAt(body,"计算中…",690,522,190,42,null,4,15);
            else if(sheets!=null)ButtonAt(body,"看布局",690,522,190,42,BeginJob,2,16);
            else ButtonAt(body,"重新计算",690,522,190,42,delegate{ComputePlan(true);},2,16);
        }
        void GoalMetric(RectTransform bar,int x,int w,string label,string value){
            Label(bar,label,x,5,w,20,12,Mute);
            Title(bar,value,x,25,w,28,16);
        }
        static string ShopDuration(int seconds){
            return seconds<60?seconds+" 秒":seconds/60+" 分"+(seconds%60==0?"":" "+seconds%60+" 秒");
        }
        void GoalStatus(int[] inputs,bool pending){
            string status=goalFailure;
            bool warn=status!="";
            if(World.Playing&&!World.Fits(sheets.Parts)&&sheets.OnePlacement){
                status=World.Limit==0?"批量建造未解锁":"整图要 "+sheets.Parts+" 件，超过蓝图上限 "+World.Limit+" 件";
                warn=true;
            }else if(!warn){
                var t=sheets.Trial;
                if(pending)status="正在核对产量、占地和用料";
                else if(t!=null&&t.Fulfilment<.999999){
                    status=(t.Worst>0?World.Name(t.Worst):"最低产量")+"预计只能到目标的 "+(100*t.Fulfilment).ToString("0.#")+"%";
                    warn=true;
                }else if(sheets.Constraints.Count>0){
                    status=sheets.Constraints[0];warn=true;
                }else if(World.Playing&&sheets.Missing>0){
                    status="能达到目标产量，背包还缺 "+sheets.Missing+" 件";
                }else if(t!=null)status="能达到目标产量";
            }
            string raw=string.Join("、",inputs.Take(8).Select(World.Name).ToArray());
            if(inputs.Length>8)raw+=" 等 "+inputs.Length+" 种";
            Label(body,status,28,518,640,24,14,warn?Gold:pending?Ice:Teal);
            Label(body,raw==""?"":"要送进来："+raw,28,544,640,20,12,Ghost);
        }
    }
}
