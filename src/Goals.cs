using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {

        static int StackFor(int id){return Math.Max(1,LDB.items.Select(id).StackSize);}
        int TargetFor(int id,bool stock){
            int n;
            if(stock)return mallUi.ShelfTargets.TryGetValue(id,out n)?n:StackFor(id)*mallUi.Basket[id];
            return mallUi.RateTargets.TryGetValue(id,out n)?n:targets[goalIndex]*mallUi.Basket[id];
        }
        void Nudge(int id,int amount){
            var dict=mallUi.Refill?mallUi.ShelfTargets:mallUi.RateTargets;
            int step=mallUi.Refill?StackFor(id):1;
            int cap=mallUi.Refill?step*30*StorageDepth()*mallUi.Basket[id]:10000;
            dict[id]=Math.Max(step,Math.Min(cap,TargetFor(id,mallUi.Refill)+amount*step));ComputePlan();
        }

        void EditTarget(){
            Section(mallUi.Refill?"设置备货数量":"设置每分钟产量");
            Icon(body,mallUi.EditingGoal,237,131,77);
            Title(body,World.Name(mallUi.EditingGoal),338,132,396,77,23);
            int step=StackFor(mallUi.EditingGoal),cap=mallUi.Refill?step*30*StorageDepth()*mallUi.Basket[mallUi.EditingGoal]:10000;
            string tip=mallUi.Refill?"每格 "+step+" 件，向上取整。分箱时每箱至少留一格。":"按该建筑所有生产机合计。目标只用于规划。";
            Center(body,tip,72,325,760,54,16,Mute);
            Center(body,"可输入 1 至 "+cap+" 的整数，也可以输入算式。",76,378,752,41,15,Blue);
            Rule();
            ButtonAt(body,"取消",32,519,144,46,Back,0,16);
            ButtonAt(body,"应用",662,516,210,52,delegate{
                double value;
                if(!Expression.Try(goalField.text,out value)||!(value>=1&&value<=cap)||Math.Truncate(value)!=value){
                    Alert("请输入范围内的整数。");return;
                }
                if(mallUi.Refill)mallUi.ShelfTargets[mallUi.EditingGoal]=(int)Math.Ceiling(value/step)*step;
                else mallUi.RateTargets[mallUi.EditingGoal]=(int)value;
                ComputePlan();Back();
            },2,18);
        }
        void GoalsView(){
            Section(lineUi.FactoryMode?"一体工厂":"想备多少货？",lineUi.FactoryMode?"按科技和背包试排":"第 2 步    定目标");
            if(lineUi.FactoryMode){mallUi.Refill=false;FactorySettings();}
            else
            Options(body,32,75,319,34,new[]{"补库存","持续生产"},mallUi.Refill?0:1,delegate(int k){mallUi.Refill=k==0;ComputePlan();},17);
            if(mallUi.Refill)Right(body,"点数字可输入。按整格补货，取走再补。",364,75,504,34,16,Mute);
            else {
                Right(body,"批量设置每台",371,75,171,34,15,Mute);
                Options(body,554,75,318,34,new[]{"2 / 分","6 / 分","12 / 分"},mallUi.RateTargets.Count>0?-1:goalIndex,
                    delegate(int k){goalIndex=k;mallUi.RateTargets.Clear();ComputePlan();},15);
            }
            var items=mallUi.Basket.OrderBy(q=>q.Key).ToArray();
            Rows(body,"goals",32,123,840,lineUi.FactoryMode?80:296,items.Length,37,(host,i)=>{
                int id=items[i].Key;
                int n=TargetFor(id,mallUi.Refill),actual;
                var row=Round(host,0,0,host.sizeDelta.x,34,RowTone(i),5);
                Icon(row,id,8,5,24);Label(row,World.Name(id),41,0,233,34,13,Ice);
                string detail=mallUi.Refill?"每格 "+StackFor(id)+" 件":"总目标";
                if(mallUi.Refill&&sheets!=null&&sheets.Shelf.TryGetValue(id,out actual)&&actual!=n)detail="分箱后共 "+actual+" 件";
                Label(row,detail,281,0,190,34,13,Mute);
                ButtonAt(row,"−",491,3,46,28,delegate{Nudge(id,-1);},0,21);
                ButtonAt(row,n+(mallUi.Refill?" 件":" / 分"),544,3,137,28,delegate{mallUi.EditingGoal=id;goalField.text=n.ToString();Go(Page.EditTarget);},1,17);
                ButtonAt(row,"+",688,3,49,28,delegate{Nudge(id,1);},0,21);
                ButtonAt(row,mallUi.Refill?"+5":"+10",744,3,68,28,delegate{Nudge(id,mallUi.Refill?5:10);},0,15);
            });
            if(sheets!=null){
                var bar=Round(body,32,428,840,53,Selected,9);
                string counts=sheets.Layouts.Pages.Count+" 张图    "+sheets.Parts+" 件"+(sheets.Bots?"    "+sheets.Couriers+" 架运输机":"");
                Label(bar,sheets.Title,17,0,274,53,17,Teal);
                Label(bar,counts,300,0,305,53,16,Ice);
                string status=!World.Playing?"主菜单试排":sheets.Missing>0?"清单缺 "+sheets.Missing+" 件":"图内已备齐";
                if(sheets.Constraints.Count>0)status+="  ·  "+sheets.Constraints.Count+" 项提醒";
                Right(bar,status,586,0,238,53,15,sheets.Missing>0||sheets.Constraints.Count>0?Gold:Blue);
            }else Center(body,planIssue,33,424,838,56,16,Gold);
            Rule();
            ButtonAt(body,lineUi.FactoryMode?"返回选料":"设备与供料",32,518,149,47,delegate{if(lineUi.FactoryMode)Back();else Go(Page.Equipment);},0,16);
            ButtonAt(body,"工序与检查",192,518,148,47,delegate{planTab=0;Top("plan");Go(Page.Planning);},0,16);
            if(sheets!=null){
                ButtonAt(body,"比较方案  "+mallUi.Choices.Count,351,518,157,47,delegate{Top("choices");Go(Page.ComparePlans);},1,16);
                ButtonAt(body,"试运行",519,518,118,47,OpenTrial,1,16);
                ButtonAt(body,"看布局  →",649,515,223,53,BeginJob,2,18);
            }else ButtonAt(body,"重新计算",649,515,223,53,delegate{ComputePlan(true);},2,18);
        }
        void ChoicesView(){
            Section("比较方案","按现有条件试排");
            Options(body,32,74,302,34,new[]{"图内","含外接估算"},mallUi.SiteCost?1:0,delegate(int i){mallUi.SiteCost=i==1;Dirty();},15);
            if(chain!=null)ButtonAt(body,"深度优选",352,74,148,34,OpenOptimise,1,15);
            else Center(body,"单级循环方案",352,74,148,34,14,Mute);
            ButtonAt(body,"历史参考",511,74,158,34,OpenExamples,0,15);
            ButtonAt(body,"刷新背包与科技",687,74,185,34,delegate{ComputePlan(true);if(sheets==null)Back();},0,15);
            Rows(body,"choices",32,121,840,322,mallUi.Choices.Count,46,(host,i)=>{
                var v=mallUi.Choices[i];bool active=v==sheets;
                var row=Round(host,0,0,host.sizeDelta.x,43,active?Selected:RowTone(i),5);
                ActionOn(row,delegate{sheets=v;Back();});
                Title(row,v.Title,11,0,264,22,15);
                string cost=v.Layouts.Pages.Count+" 张    "+(mallUi.SiteCost?v.ServiceArea:v.Area)+" 格    "+(mallUi.SiteCost?v.Installed:v.Parts)+" 件"+(v.Bots?"    "+v.Couriers+" 架运输机":"");
                Label(row,cost,287,0,380,22,13,Ice);
                var note=v.Constraints.FirstOrDefault()??(v.Balanced?"制造台独立供齿轮":v.Layouts.Pages.Count==1?"整张放置":v.Bots?"段间由配送器运输":"需手动连接各段");
                if(v.Trial!=null&&!mallUi.Refill)note=(v.SpecialLine?"预计达标 ":"模拟达标 ")+(100*v.Trial.Fulfilment).ToString("0.#")+"%   "+note;
                if(mallUi.Refill&&v.FillMinutes>0&&v.Constraints.Count==0)note+="    理想补满至少 "+Math.Floor(v.FillMinutes*10)/10+" 分钟";
                Label(row,(World.Playing?(v.Missing>0?"缺 "+v.Missing+" 件":"清单齐全"):"试排")+"    ·    "+note,11,21,707,21,12,v.Missing>0||v.Constraints.Count>0?Gold:Mute);
                Right(row,active?"已选":v==mallUi.Choices[0]?"推荐  ›":"选用  ›",704,0,109,43,13,active?Teal:Blue);
            });
            Label(body,mallUi.SiteCost?"每图四周留 1 格，每个带口接 6 格带。配送另计供货箱、配送器和电塔，未计电源和地基。":"占地按各张外框相加。补满时间按生产设备满速估算，未计等待和运输。",34,453,834,35,15,Mute);
            Rule();ButtonAt(body,"返回目标",32,518,167,46,Back,0,16);
            if(sheets!=null)ButtonAt(body,"看选中布局",661,516,211,52,BeginJob,2,17);
        }
    }
}
