using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        bool Category(int id) {
            if(mallSearch.text.Trim().Length>0) return World.Match(World.Name(id)+" "+id+" "+World.Alias(id),mallSearch.text);
            if(mallUi.MallGroup==0) return Common.Contains(id);
            if(mallUi.MallGroup==1) return id<GameIds.FirstPowerBuilding;
            if(mallUi.MallGroup==2) return id>=GameIds.FirstFactoryBuilding;
            if(mallUi.MallGroup==3) return id>=GameIds.FirstPowerBuilding && id<GameIds.FirstFactoryBuilding;
            if(mallUi.MallGroup==5)return mallUi.Basket.ContainsKey(id);
            return true;
        }
        void Mall() {
            switch(page) {
                case Page.Choose: Choose();break;
                case Page.Goals: GoalsView();break;
                case Page.EditTarget: EditTarget();break;
                case Page.Stages: StageView();break;
                case Page.SuiteBill: case Page.Bill: case Page.Feed: ListBasket();break;
                case Page.Equipment: Setup();break;
                default: LayoutView();break;
            }
        }
        // The mall's three pages share one step indicator in the title band.
        void MallSteps(int current,float right){
            string[] names={"选建筑","设上限","建造"};
            float x=right-276;
            for(int i=0;i<names.Length;i++){
                bool now=i==current,done=i<current;
                var dot=Round(body,x,18,21,21,now?Teal:done?Selected:Strip,10);
                Center(dot,(i+1).ToString(),0,0,21,21,12,now?Ink:done?Teal:Ghost,true);
                Label(body,names[i],x+27,13,50,31,13,now?Ice:done?Mute:Ghost,TextAnchor.MiddleLeft,now);
                if(i+1<names.Length)Center(body,"›",x+74,13,16,31,14,Ghost);
                x+=96;
            }
        }
        void Choose() {
            Header("建筑超市");
            MallSteps(0,BenchW-124);
            bool query=mallSearch.text.Trim().Length!=0;
            CompactSearch(mallSearch,307,68,60,33);
            Options(body,382,68,710,33,new[]{"常用","物流","生产","供电","全部","已选 "+mallUi.Basket.Count},query?-1:mallUi.MallGroup,
                delegate(int k){mallSearch.text="";mallUi.MallGroup=k;Top("choose");Dirty();},13);
            string[] titles={"开局四件","共线七件","基础工厂","物流升级","黄带与分拣器","开局三件"};
            Label(body,"快捷组合",21,111,100,51,13,Mute);
            var setsHint=Box(body,"Hint",21,111,96,51);
            Fill(setsHint,Color.clear,true);
            HintOn(setsHint,"点一组会替换当前勾选");
            int at=0;
            foreach(int ix in new[]{4,5,0,1,2,3}){
                int k=ix;int[] set=PresetItems[k];
                bool possible=set.Any(id=>IsBuilding(id)&&Available(id));
                var cell=Round(body,126+162*at++,111,156,51,possible?Strip:Ink,6);
                Label(cell,titles[k],9,1,137,24,13,possible?Ice:Ghost);
                for(int j=0;j<set.Length;j++)Icon(cell,set[j],7+j*20,25,20);
                HintOn(cell,string.Join("、",set.Select(id=>World.Name(id)).ToArray()));
                if(possible)ActionOn(cell,delegate{
                    PickSet(k);mallSearch.text="";mallUi.MallGroup=4;Top("choose");Dirty();
                });
            }
            var all=Common.Concat(planner.Recipes.Keys.OrderBy(x=>x)).Distinct()
                .Where(x=>IsBuilding(x)&&Category(x)).OrderByDescending(x=>Available(x)).ToList();
            int cols=all.Count>60?6:5;
            Grid(body,"choose",20,174,1072,396,all.Count,cols,33,(slot,i,w)=>{
                int id=all[i];bool on=mallUi.Basket.ContainsKey(id),can=Available(id);
                var card=Round(slot,0,0,w,31,on?Selected:can?RowTone(i/cols):Ink,5);
                ActionOn(card,delegate{ToggleBuilding(id);});
                Icon(card,id,5,4,23);
                if(on){
                    Tile(card,0,4,3,23,Teal);
                    Tick(card,w-22,15,Teal);
                }else if(can)Border(card,w-25,8,15,15,Side,C(0x62839b),4);
                else Right(card,"未解锁",w-58,0,51,31,12,Ghost);
                string name=World.Name(id);
                Label(card,name,30,0,w-(on||can?60:92),31,name.Length>=10?12:13,on?Teal:can?Ice:Ghost,TextAnchor.MiddleLeft,on);
            });
            if(all.Count==0)Center(body,mallUi.MallGroup==5&&!query?"暂未勾选建筑，可切换到「全部」选择":"没找到建筑，换个名字试试",30,279,1052,89,16,Mute);
            Tile(body,20,578,1072,1,LineC);
            // What is in the basket stays visible next to the one way forward.
            int picked=mallUi.Basket.Count;
            if(picked==0){
                Label(body,"勾选要生产的建筑，每种勾一次。设备和传送带在下一步自动安排。",22,591,760,34,13,Mute);
                ButtonAt(body,"下一步：设上限  →",905,590,187,36,null,4,14);
                return;
            }
            ButtonAt(body,"清空",20,591,64,34,delegate{ClearBasket();mallUi.ShelfTargets.Clear();mallUi.RateTargets.Clear();Dirty();},5,13);
            int shown=0;
            foreach(int id in mallUi.Basket.Keys.OrderBy(x=>x)){
                if(shown==16)break;
                Icon(body,id,96+31*shown++,594,28);
            }
            float after=96+31*shown+8;
            Label(body,(picked>16?"等 ":"")+"已选 "+picked+" 种",after,591,180,34,13,Ice);
            var next=ButtonAt(body,"下一步：设上限  →",905,590,187,36,OpenPlanning,2,14);
            HintOn(next,"一张图生产所选建筑，内部传送带自动接好");
        }
        void Setup() {
            Section("调整设备与供料");
            bool mall=mallUi.LineProduct==0;
            if(mall) {
                Title(body,"怎么排列？",37,86,200,35);
                Options(body,480,87,390,33,new[]{"自动进料","尽量自制","外接零件"},mallUi.MallFeed,delegate(int k){
                    if(k!=2&&mallUi.MallShape>=2)mallUi.MallShape=0;
                    mallUi.MallFeed=k;Replan();
                },14);
                Options(body,34,125,836,45,new[]{"优选","单排","双排","续接"},mallUi.MallShape,delegate(int k){
                    mallUi.MallShape=k;
                    if(k>=2)mallUi.MallFeed=2;
                    if(k==3)mallUi.MallMode=1;
                    Replan();
                });
                string[] notes={"优先背包够用的，再比较分页和占地。","成品箱沿一侧排齐，支持原矿或零件。","两排共用中间的零件带，向外出货。放不下时改用单排。","基础五带从左到右贯通。将新图最左一列叠到旧图最右一列。"};
                Label(body,notes[mallUi.MallShape],37,174,832,34,15,Mute);
            }
            int y=mall?214:115;
            Title(body,"原料怎么送？",37,y,368,35);
            if(mallUi.MallMode!=1&&(!mall||mallUi.MallShape!=3))Options(body,480,y,390,33,new[]{"需求箱取货","由图外派机"},mallUi.ExternalSender?1:0,
                delegate(int k){mallUi.ExternalSender=k==1;Replan();},14);
            if(mall && mallUi.MallShape==3){
                Label(body,"固定使用传送带  ·  电路板、齿轮、铁块、磁线圈、石材",38,y+40,825,45,17,Teal);
                Label(body,"只支持以上五种零件能做的建筑。预留不用的带，之后可继续扩建。",38,y+89,827,34,15,Mute);
            } else {
                Options(body,34,y+40,836,45,new[]{"随科技","传送带","物流配送器"},mallUi.MallMode,delegate(int k){mallUi.MallMode=k;Replan();});
                Label(body,mallUi.ExternalSender&&mallUi.MallMode!=1?"外部供货端需自备运输机。图内跨段配送仍计入清单。":mallUi.MallMode==0?"缺件相同时，优先使用已解锁的配送器。":mallUi.MallMode==1?"从左侧按带头图标进料。":"请给入口箱配好运输机和外部供货。",38,y+89,827,34,15,Mute);
            }
            y=mall?346:289;
            Title(body,"用几级设备？",37,y,812,35);
            Options(body,34,y+40,836,45,new[]{"自动","I 级","II 级","III 级","IV 级"},mallUi.MallTier,delegate(int k){mallUi.MallTier=k;mallUi.LineMachine=0;Replan();});
            string choice=mallUi.MallTier==0?(mallUi.LineMachine>0?"沿用计算器选定的"+World.Name(mallUi.LineMachine):World.Playing?"优先用已解锁且背包够用的设备，必要时混用等级。":"主菜单用基础设备试排，进存档后核对科技和背包。"):"同类设备档位不足时使用最高档。传送带和分拣器随档位调整。";
            Label(body,choice,38,y+89,827,35,15,Mute);
            Rule();
            ButtonAt(body,"应用设置",661,516,211,52,delegate{Replan(); Back();},2,17);
        }
        void LayoutView() {
            if(mallUi.MallDirty) SolveBasket();
            Section(mallUi.LineProduct>0?"产线布局":"超市布局",mallUi.LineProduct>0?"只生成最后一道工序":(World.Playing?"第 2 步    看布局":"第 2 步    主菜单试排"));
            if(mallUi.Draft==null) {
                Center(body,mallUi.MallError==""?"请先选择建筑":mallUi.MallError,62,155,W-124,88,20,Gold);
                if(mallUi.LineProduct==0&&mallUi.Basket.Count>0)ButtonAt(body,"生产规划",345,385,216,48,OpenPlanning,1,17);
                if(mallUi.MallFeed==1)ButtonAt(body,"改用统一零件",236,315,210,50,delegate{mallUi.MallFeed=2;Replan();},0,17);
                else ButtonAt(body,"调整设备与供料",236,315,210,50,delegate{Go(Page.Equipment);},0,17);
                ButtonAt(body,mallUi.Transient?"返回":"重新选建筑",462,315,206,50,Back,2,17);
                return;
            }
            var bp=mallUi.Draft.Pages[mallUi.DraftPage];
            bool bots=mallUi.Draft.Delivery[mallUi.DraftPage];
            StripInfo strip=mallUi.Draft.Strips.Count>0?mallUi.Draft.Strips[mallUi.DraftPage]:null;
            var producers=FinalMachines(bp).ToArray();
            var models=producers.Select(b=>(int)b.itemId).Distinct().ToList();
            string desc=models.Count>1?"混合机型":World.Name(models[0]);
            bool changeFeed=strip!=null && (mallUi.MallFeed!=0 || strip.Ore || Layout.CanSmelt(mallUi.Draft.Strips.SelectMany(t=>t.Orders),Snapshot(mallUi.MallMode,mallUi.MallTier)));
            if(changeFeed)Options(body,32,96,255,41,new[]{"自动","原矿","零件"},mallUi.MallFeed,delegate(int k){if(k!=2&&mallUi.MallShape>=2)mallUi.MallShape=0;mallUi.MallFeed=k;Replan();},16);
            else Title(body,desc+"  × "+producers.Length,33,94,261,46,19);
            string mode=strip!=null?(strip.Form==5?"双侧直连":strip.Ore?"原矿共线":strip.Form==3?"五带续接":strip.Form==2?"双排共线":"单排共线"):(bots?"配送器":"传送带")+"供料";
            Label(body,mode+"    ·    "+bp.buildings.Length+" 件    ·    "+bp.dragBoxSize_x+" × "+bp.dragBoxSize_y+" 格",310,94,359,46,16,Ice);
            if(mallUi.Draft.Pages.Count>1) Pager(body,mallUi.DraftPage,mallUi.Draft.Pages.Count,679,99,193,delegate(int k){mallUi.DraftPage=k;Top("bill");Top("feed");Dirty();});
            else if(strip!=null && !strip.Ore && strip.Form!=3 && producers.Length>1) {
                Options(body,653,96,220,41,new[]{"优选","单排","双排"},mallUi.MallShape,delegate(int k){mallUi.MallShape=k;mallUi.MallFeed=2;Replan();},15);
            }
            else Right(body,strip==null?(World.Playing?"共 1 张蓝图":"主菜单试排"):producers.Length+" 台成品"+(strip.Upstream>0?"  +  "+strip.Upstream+" 台上游":""),653,97,217,40,15,Blue);
            DrawMap(bp);
            string hint=bots?"外接供货箱和配送运输机，再接通电网。":"原料从左往右送入，接通电网后成品自动入箱。";
            if(strip!=null)hint=(bots?"集中配送":"左端进料")+"（从上到下）   "+string.Join("、",strip.Feeds.Select(World.Name).ToArray());
            Label(body,hint,34,401,624,41,17,Ice);
            string status=!World.Playing?"进入存档后可核对科技和背包，预览放置位置。":mallUi.Draft.Short>0?"整批还缺 "+mallUi.Draft.Short+" 件，点「建筑清单」查看。":"图内清单已备齐";
            if(strip!=null && (!World.Playing||mallUi.Draft.Short==0)){
                string take=strip.Form==5?"从右侧取货。":strip.Form==2?"从上下两侧取货。":"从下方取货。";
                status=strip.Form==3?"续接时将新图左端五条带叠到前一段的最后一格。":bots?(mallUi.ExternalSender?"从图外供货端派机。":"每个需求箱建议放 "+Snapshot(mallUi.MallMode,mallUi.MallTier).Startup(false)+" 架运输机。")+take:desc+"   ·   接通电网，"+take;
                if(mallUi.MallShape==2&&strip.Form==1)status="这组材料无法双排共用，已改成单排。";
            }
            if(mallUi.Draft.Pages.Count>1 && mallUi.Draft.Short==0)status="原料种类、行长或建筑上限需要分成 "+mallUi.Draft.Pages.Count+" 张，箭头切换。";
            Label(body,status,34,440,615,34,15,mallUi.Draft.Short>0?Gold:Mute);
            ButtonAt(body,"调整设备与供料",681,415,191,46,delegate{Go(Page.Equipment);},0,16);
            Rule();
            ButtonAt(body,"建筑清单",32,519,127,46,delegate{Top("bill");Go(Page.Bill);},0,16);
            ButtonAt(body,"需要的原料",171,519,143,46,delegate{Top("feed");Go(Page.Feed);},0,16);
            if(mallUi.LineProduct==0)ButtonAt(body,"生产规划",326,519,145,46,OpenPlanning,1,16);
            string block=PasteBlock(new Entry{Count=bp.buildings.Length});
            string save=mallUi.Draft.Pages.Count>1?"保存这张":"保存蓝图";
            if(block=="") {
                ButtonAt(body,save,508,519,142,46,delegate{SavePage(bp);},0,16);
                ButtonAt(body,"预览放置",662,516,210,52,delegate{PreviewPage(bp);},2,18);
            } else {
                if(World.Playing) Right(body,block,mallUi.LineProduct==0?476:349,517,mallUi.LineProduct==0?178:289,50,15,Gold);
                ButtonAt(body,save,662,516,210,52,delegate{SavePage(bp);},2,18);
            }
        }
        void DrawMap(BlueprintData bp) {
            DrawMap(bp,mallUi.Draft.Delivery[mallUi.DraftPage],mallUi.Draft.Strips.Count>0);
        }
        void DrawMap(BlueprintData bp,bool bots,bool strips) {
            var map=Border(body,32,148,840,240,Ink,LineC,12);
            for(int k=1;k<=26;k++)Tile(map,k*31,8,1,222,C(0x172b40));
            for(int k=1;k<=7;k++)Tile(map,8,k*30,822,1,C(0x172b40));
            float scale=Mathf.Min(807f/(bp.dragBoxSize_x+3),215f/(bp.dragBoxSize_y+2));
            float x0=419-(bp.dragBoxSize_x-1)*scale/2,y0=119+(bp.dragBoxSize_y-1)*scale/2;
            foreach(var b in bp.buildings) {
                float x=x0+b.localOffset_x*scale,y=y0-b.localOffset_y*scale;
                if(Stock.Arms.Contains((int)b.itemId)) {
                    float x2=x0+b.localOffset_x2*scale,y2=y0-b.localOffset_y2*scale;
                    Stroke(map,(x+x2)*.5f,(y+y2)*.5f,Mathf.Sqrt((x2-x)*(x2-x)+(y2-y)*(y2-y)),
                        Mathf.Clamp(scale*.18f,1.4f,4),Mathf.Atan2(y-y2,x2-x)*Mathf.Rad2Deg,Gold);
                    continue;
                }
                if(b.localOffset_z>.9f&&(b.recipeId>0||b.itemId==GameIds.SmallStorage))continue;
                bool belt=Stock.Belts.Contains((int)b.itemId),machine=b.recipeId>0,depot=b.itemId==GameIds.Dispenser;
                float size=scale*(machine?2.78f:b.itemId==GameIds.SmallStorage?2.14f:depot?1.92f:belt?.94f:.63f);
                float left=x-size/2,top=y-size/2;
                if(machine) {
                    Border(map,left,top,size,size,Selected,Teal,6);
                    MapIcon(map,LDB.recipes.Select(b.recipeId).Results[0],x-size*.455f,y-size*.455f,size*.91f);
                } else if(depot) {
                    Round(map,left,top,size,size,C(0x275779),5);
                    MapIcon(map,b.filterId,left,top,size);
                } else if(belt) {
                    Tile(map,left,top,size,size,C(0x387fa6));
                    if(b.parameters.Length>0 && b.parameters[0]>0 && !bots)MapIcon(map,b.parameters[0],x-1.65f*scale,y-.5f*scale,scale);
                } else if(b.itemId==GameIds.SmallStorage) {
                    Round(map,left,top,size,size,LineC,5);
                    if(!bots || strips)MapIcon(map,GameIds.SmallStorage,left,top,size);
                } else Round(map,left,top,size,size,Gold,3);
                if(machine||b.itemId==GameIds.SmallStorage){
                    int height=bp.buildings.Count(upper=>upper.itemId==b.itemId&&Math.Abs(upper.localOffset_x-b.localOffset_x)<.05&&Math.Abs(upper.localOffset_y-b.localOffset_y)<.05);
                    if(height>1)Center(Round(map,x+size*.17f,y-size*.6f,33,20,Selected,6),"×"+height,0,0,33,20,13,Teal,true);
                }
            }
        }
        void ListBasket() {
            bool parts=page==Page.Bill||page==Page.SuiteBill;
            Section(parts?"建筑清单":"需要的原料",parts?(page==Page.SuiteBill?(sheets.Bots?"含建议运输机":"整套蓝图"):mallUi.Draft.Bill.ContainsKey(GameIds.LogisticsBot)?"含建议运输机":"整批蓝图"):"第 "+(mallUi.DraftPage+1)+" 张");
            List<KeyValuePair<int,int>> rows;
            if(parts)rows=(page==Page.SuiteBill?sheets.Layouts:mallUi.Draft).Bill.OrderByDescending(p=>World.Playing?Math.Max(0,p.Value-World.Have(p.Key)):p.Value).ToList();
            else if(mallUi.Draft.Strips.Count>0)rows=mallUi.Draft.Strips[mallUi.DraftPage].Feeds.Select((id,index)=>new KeyValuePair<int,int>(id,index+1)).ToList();
            else {
                var inputs=mallUi.Draft.Pages[mallUi.DraftPage].buildings.Where(b=>b.recipeId>0).Select(b=>LDB.recipes.Select(b.recipeId));
                rows=inputs.SelectMany(q=>q.Items).GroupBy(id=>id).Select(x=>new KeyValuePair<int,int>(x.Key,x.Count())).OrderByDescending(p=>p.Value).ToList();
            }
            string left=parts?"建造所需设备":"接入原料";
            string right=parts?(World.Playing?"背包   /   需要":"需要"):mallUi.Draft!=null&&mallUi.Draft.Strips.Count>0?"从上到下":"使用台数";
            for(int j=0;j<2;j++){
                Label(body,left,32+j*430,67,187,29,13,Mute);
                Right(body,right,245+j*430,67,172,29,13,Mute);
            }
            string key=parts?"bill":"feed";
            Grid(body,key,26,102,852,407,rows.Count,2,37,(slot,i,w)=>{
                int id=rows[i].Key,n=rows[i].Value;
                var row=Round(slot,0,0,w,35,RowTone(i/2),5);
                Icon(row,id,7,5,25);
                Label(row,World.Name(id),40,0,w-187,35,13,Ice);
                if(parts){
                    int have=World.Have(id);
                    Right(row,(World.Playing?have+"   /   ":"")+n,w-154,0,140,35,13,World.Playing&&have<n?Gold:Teal,true);
                }else Right(row,mallUi.Draft.Strips.Count>0?"入口 "+n:n+" 台",w-145,0,131,35,13,Teal);
            });
            if(rows.Count==0)Center(body,"还没选建筑，返回后点选要生产的建筑",32,245,W-64,66,15,Mute);
            Tile(body,24,518,W-48,1,LineC);
            Label(body,"共 "+rows.Count+" 种",28,533,205,35,13,Mute);
            ButtonAt(body,"返回布局",715,533,163,35,Back,2,14);
        }
    }
}
