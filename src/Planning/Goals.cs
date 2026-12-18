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
            Section(mallUi.Refill?"设置成品箱上限":"设置每分钟产量");
            Icon(body,mallUi.EditingGoal,237,131,77);
            Title(body,World.Name(mallUi.EditingGoal),338,132,396,77,23);
            int step=StackFor(mallUi.EditingGoal),cap=mallUi.Refill?step*30*StorageDepth():10000;
            string tip=mallUi.Refill?"每格 "+step+" 件，按整格向上取整。满箱停产，取走就补。":"按该建筑每分钟的总产量自动安排设备。";
            Center(body,tip,72,325,760,54,16,Mute);
            Center(body,mallUi.Refill?"可输入 1 至 "+cap+" 的整数，也可以输入算式。":"支持小数和算式，目标不超过 10,000 件 / 分。",76,378,752,41,15,Blue);
            Rule();
            ButtonAt(body,"取消",32,519,144,46,Back,0,16);
            ButtonAt(body,"应用",662,516,210,52,delegate{
                double value;
                if(mallUi.Refill?(!Expression.Try(goalField.text,out value)||!(value>=1&&value<=cap)||Math.Truncate(value)!=value):!RateInput.Try(goalField.text,false,out value)){
                    Alert(mallUi.Refill?"请输入范围内的整数。":"请输入有效产量。");return;
                }
                if(mallUi.Refill)mallUi.ShelfTargets[mallUi.EditingGoal]=(int)Math.Ceiling(value/step)*step;
                else mallUi.RateTargets[mallUi.EditingGoal]=value;
                ComputePlan();Back();
            },2,18);
        }
        Stock alternativePageStock;
        void GoalsView(){
            Section(lineUi.FactoryMode?"一体工厂":"建筑超市",lineUi.FactoryMode?"按科技和背包试排":"第 2 步    设箱子上限");
            if(lineUi.FactoryMode){
                mallUi.Refill=false;FactorySettings();
                Label(body,"点产量修改目标，支持输入算式",34,75,414,34,14,Mute);
                var other=mallUi.Choices.FirstOrDefault(q=>q!=sheets &&
                    (q.ModulesBeforePlacement==sheets || sheets!=null&&sheets.ModulesBeforePlacement==q));
                if(sheets!=null && other!=null){
                    string diff=(other.Area-sheets.Area).ToString("+0;-0;0");
                    ButtonAt(body,(other.ReducedPages?"合并铺设":"原紧凑方案")+" · "+other.Level.Count+" 张 · "+diff+" 格",564,74,308,35,
                        ()=>{
                            if(!CanSelectPages(other,lineUi.ActiveStock))return;
                            int product=mallUi.Basket.Keys.First();
                            RememberPages(product,TargetFor(product,false),other);
                            if(alternativePageStock!=null){
                                var prior=lineUi.ActiveStock;
                                lineUi.ActiveStock=alternativePageStock;
                                alternativePageStock=prior;
                            }
                            sheets=other;stagePage=0;Dirty();
                        },1,14);
                }
            }else{
                ShopRoute();ShopSelector();
                Title(body,"成品箱上限",32,75,162,34,17);
                Right(body,"点件数设上限，满箱停产，取走就补",522,75,350,34,14,Mute);
            }
            var items=mallUi.Basket.OrderBy(q=>q.Key).ToArray();
            Rows(body,"goals",32,123,840,lineUi.FactoryMode?80:320,items.Length,37,(host,i)=>{
                int id=items[i].Key;
                int actual;double n=TargetFor(id,mallUi.Refill);
                var row=Round(host,0,0,host.sizeDelta.x,34,RowTone(i),5);
                Icon(row,id,8,5,24);Label(row,World.Name(id),41,0,233,34,13,Ice);
                string detail=mallUi.Refill?"每格 "+StackFor(id)+" 件":"总目标";
                if(mallUi.Refill&&sheets!=null&&sheets.Shelf.TryGetValue(id,out actual)&&actual!=n)detail="分箱后共 "+actual+" 件";
                Label(row,detail,281,0,190,34,13,Mute);
                ButtonAt(row,n+(mallUi.Refill?" 件":" / 分")+"    ›",633,2,180,30,delegate{
                    mallUi.EditingGoal=id;goalField.text=RateInput.Show(n,false);Go(Page.EditTarget);
                },1,15);
            });
            bool pending=shopSearch!=null||ReplanningFactory||sheets!=null&&sheets.Trial==null&&chain!=null&&goalFailure=="";
            if(sheets!=null){
                var bar=Round(body,32,MallGoals?455:425,840,61,Selected,9);
                var bp=sheets.Layouts.Pages[0];
                string size=sheets.OnePlacement?bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格":sheets.Area+" 格";
                int machines=sheets.Units.Values.Sum(x=>x.Count);
                var inputs=sheets.Modular?sheets.NetInlets.Keys.ToArray():sheets.Layouts.Strips.SelectMany(x=>x.Feeds).Distinct().ToArray();
                GoalMetric(bar,17,214,"占地",size);
                GoalMetric(bar,247,147,"进料",inputs.Length+" 种");
                GoalMetric(bar,425,178,"生产设备",machines+" 台");
                int limit=MallGoals?lineUi.ActiveStock.Limit:0;
                GoalMetric(bar,634,184,sheets.Modular?sheets.Level.Count+" 张 · 单页最多":"建造用料",(sheets.Modular?sheets.LargestPage:sheets.Parts)+(limit>0?" / "+limit:"")+" 件");
                GoalStatus(inputs,pending);
            }else if(!pending)Center(body,planIssue,33,424,838,56,16,Gold);
            int actionY=MallGoals?557:515;
            if(MallGoals)Tile(body,32,536,840,1,LineC);else Rule();
            if(pending)Right(body,"正在计算…",652,actionY,218,52,15,Blue);
            else if(sheets!=null)ButtonAt(body,lineUi.FactoryMode?"看布局  →":"看一体图  →",649,actionY,223,53,BeginJob,2,18);
            else ButtonAt(body,"重新计算",649,actionY,223,53,delegate{ComputePlan(true);},2,18);
        }
        void GoalMetric(RectTransform bar,int x,int w,string label,string value){
            Label(bar,label,x,3,w,22,12,Mute);
            Title(bar,value,x,24,w,31,16);
        }
        static string ShopDuration(int seconds){
            return seconds<60?seconds+" 秒":seconds/60+" 分"+(seconds%60==0?"":seconds%60+" 秒");
        }
        void GoalStatus(int[] inputs,bool pending){
            string status=goalFailure;
            bool warn=status!="";
            if(World.Playing&&!World.Fits(sheets.Parts)&&sheets.OnePlacement){
                status=World.Limit==0?"批量建造未解锁":"整图需要 "+sheets.Parts+" 件，蓝图上限 "+World.Limit+" 件";
                warn=true;
            }else if(!warn){
                var t=sheets.Trial;
                if(pending)status="正在核对产量、占地和用料";
                else if(t!=null&&t.Fulfilment<.999999){
                    status=(t.Worst>0?World.Name(t.Worst):"最低产量")+
                        (mallUi.Refill?" 预计备齐 ":" 预计达标 ")+(100*t.Fulfilment).ToString("0.#")+"%";
                    if(mallUi.Refill)status+="（"+t.Seconds/60+" 分钟内）";
                    warn=true;
                }else if(sheets.Constraints.Count>0){
                    status=sheets.Constraints[0];warn=true;
                }else if(t!=null&&mallUi.Refill){
                    int first=t.First.Values.DefaultIfEmpty(0).Max();
                    bool ore=MallGoals&&inputs.Any(ShopPlanner.Raw);
                    status=(MallGoals&&first>0?(ore?"供料充足时约 ":"预计 ")+ShopDuration(first)+" 全品出货    ·    ":"预计 ")+(t.Seconds>=60?t.Seconds/60+" 分 ":"")+(t.Seconds%60>0?t.Seconds%60+" 秒":"")+"备齐";
                }else if(t!=null)status="预计达到目标产量";
                if(World.Playing&&sheets.Missing>0){
                    status="背包缺 "+sheets.Missing+" 件"+(status==""?"":"    ·    "+status);
                    warn=true;
                }
            }
            string raw=string.Join("、",inputs.Take(5).Select(World.Name).ToArray());
            if(inputs.Length>5)raw+=" 等 "+inputs.Length+" 种";
            string summary=raw==""?"":"进料    "+raw;
            if(MallGoals&&shopResult!=null){
                string kind=sheets.TowerIn?"物流塔 × "+sheets.Docks:sheets.Bots?"配送箱 × "+inputs.Length:
                    ShopPlanner.FeedName(inputs)+" · "+inputs.Length+" 个带头";
                summary=kind+"    "+raw;
            }
            Label(body,summary,34,MallGoals?554:512,593,26,13,Mute);
            Label(body,status,34,MallGoals?581:539,593,26,14,warn?Gold:Blue);
        }
    }
}
