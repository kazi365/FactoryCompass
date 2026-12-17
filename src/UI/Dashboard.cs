using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using BepInEx.Configuration;
namespace FactoryCompass {
    public sealed partial class Assistant {
        ConfigEntry<string> recentItems;
        IEnumerable<int> RecentProducts(){
            foreach(string token in recentItems.Value.Split(',')){
                int id;if(int.TryParse(token,out id)&&planner.Recipes.ContainsKey(id))yield return id;
            }
        }
        void RememberProduct(int id){
            string list=string.Join(",",new[]{id}.Concat(RecentProducts()).Distinct().Take(6).Select(i=>i.ToString()).ToArray());
            if(list!=recentItems.Value)recentItems.Value=list;
        }
        // Three tasks own the home page. Everything else is a tool or a shortcut.
        void DashboardCard(int k,string name,string subtext,int id,Color accent,Action run){
            const float width=280,height=100;
            var block=Border(body,20+(width+12)*k,118,width,height,k==0?C(0x123a42):Panel,Color.Lerp(Panel,accent,k==0?.55f:.22f),10);
            ActionOn(block,run);
            Round(block,16,16,4,height-32,accent,2);
            Icon(block,id,30,26,46);
            Title(block,name,88,20,160,30,22);
            Label(block,subtext,88,52,172,26,12,Mute);
            Arrow(block,width-26,height/2,accent);
        }
        void ToolChip(int k,string name,string subtext,int id,Action run){
            const float width=281;
            var chip=Round(body,20+(width+10.5f)*k,236,width,48,Panel,8);
            ActionOn(chip,run);
            Icon(chip,id,12,10,28);
            Title(chip,name,50,0,96,48,15);
            Label(chip,subtext,140,0,width-158,48,12,Mute);
        }
        void QuickRow(int[] items,int y,int h){
            Grid(body,"quick"+y,20,y,864,h,items.Length,6,39,(t,n,w)=>{
                int id=items[n];
                var card=Round(t,0,0,w,35,RowTone(n/6),5);
                Icon(card,id,6,6,22);
                string name=World.Name(id);
                Label(card,name,32,0,w-35,35,name.Length>=8?12:13,Ice);
                ActionOn(card,()=>ToProduct(id));
            });
        }
        void Home(){
            for(int i=0;i<3;i++)Round(body,22+i*8,30-i*5,5,10+i*5,i==0?Blue:Teal,2);
            Title(body,"工业助手",58,9,174,40,23);RenderUpdateBadge();
            Right(body,World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.displayName:"主菜单试算",503,10,268,39,13,Mute);
            Tile(body,20,57,864,1,LineC);
            CompactSearch(quickFind,805,67,79,35);
            string query=quickFind.text.Trim();
            if(query!=""){
                var products=planner.Recipes.Keys.Where(id=>World.Match(World.Name(id)+" "+id+" "+World.Alias(id),query))
                    .OrderByDescending(id=>id.ToString()==query||World.Name(id)==query).ThenByDescending(World.Item).ThenBy(id=>id).ToList();
                var books=catalog.All.Where(e=>World.Match((e.Query??"")+" "+e.Title+" "+e.Rel,query)||products.Contains(e.Product)).ToList();
                Title(body,"产品   "+products.Count,20,111,274,32,18);
                Title(body,"蓝图   "+books.Count,383,111,397,32,18);
                Rows(body,"home-products",20,151,345,363,products.Count,33,(row,i)=>{
                    int id=products[i],w=(int)row.sizeDelta.x;
                    var r=Round(row,0,0,w,31,RowTone(i),5);
                    ActionOn(r,()=>ToProduct(id));Icon(r,id,6,4,23);Label(r,World.Name(id),37,0,w-123,31,13,Ice);
                    Right(r,World.Item(id)?"规划  ›":"未解锁",w-84,0,73,31,12,World.Item(id)?Teal:Gold);
                });
                Rows(body,"home-books",383,151,501,363,books.Count,33,(row,i)=>{
                    var e=books[i];int w=(int)row.sizeDelta.x;
                    var r=Round(row,0,0,w,31,RowTone(i),5);
                    ActionOn(r,()=>GoToBook(e));Label(r,e.Title,10,0,w-132,31,13,Ice);Right(r,Catalog.Group(e.Group),w-120,0,108,31,12,Blue);
                },false);
                if(products.Count==0)Center(body,"没有匹配产品",20,242,345,88,14,Mute);
                if(books.Count==0)Center(body,"没有匹配蓝图",383,242,501,88,14,Mute);
                ButtonAt(body,"打开产品列表",20,531,193,35,()=>OpenProducts(query),0,13);
                ButtonAt(body,"打开蓝图库",694,531,190,35,delegate{SelectGroup(0);bookSearch.text=query;Go(Page.Library);},0,13);
                return;
            }
            DashboardCard(0,"产线规划","上次  "+World.Name(lineUi.Product),lineUi.Product,Teal,delegate{ResetPlanTabs();Go(Page.Calc);});
            DashboardCard(1,"建筑超市","勾选建筑，一张图全做出来",GameIds.AssemblerI,Blue,delegate{OpenTask(Page.Choose);});
            DashboardCard(2,"蓝图库","本地 "+catalog.All.Count+" 张 · 收藏与换档",GameIds.ILS,C(0xb5abff),delegate{OpenTask(Page.Library);});
            ToolChip(0,"发电阵列","按功率出图",GameIds.ThermalPlant,()=>OpenPower(200));
            ToolChip(1,"工厂监测","诊断 · 供需 · 验收",GameIds.Dispenser,OpenFactoryMonitor);
            ToolChip(2,"黑雾回收","掉落物分拣",GameIds.AnalysisBase,delegate{Go(Page.Salvage);});

            // Recent picks first, then a fixed starter set. One list, one heading.
            var recent=RecentProducts().Distinct().Take(6).ToList();
            var starter=new[]{GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI,GameIds.ArcSmelter,GameIds.Dispenser,GameIds.TeslaTower};
            var shortcuts=recent.Concat(recent.Count==0?starter:new int[0]).Concat(QuickProducts).Concat(Enumerable.Range(GameIds.BlueMatrix,6))
                .Where(planner.Recipes.ContainsKey).Distinct().Take(12).ToArray();
            Tile(body,20,302,864,1,LineC);
            Title(body,recent.Count>0?"最近与常用":"开局常用",21,314,220,30,16);
            ButtonAt(body,"全部产品  ›",772,315,112,28,delegate{OpenProducts();},5,12);
            QuickRow(shortcuts,352,78);

            Tile(body,20,452,864,1,LineC);
            if(hasJob){
                var resume=Round(body,20,470,864,64,Selected,10);
                ActionOn(resume,ResumeJob);
                Icon(resume,job.Pages.IntegratedMall?GameIds.AssemblerI:job.Pages.Layouts.Pages[0].icon0,16,14,36);
                Title(resume,job.Pages.IntegratedMall?"继续建造超市":"继续建造",64,0,260,64,17);
                Label(resume,job.Pages.IntegratedMall?"回到建造步骤":"第 "+(job.Page+1)+" / "+job.Pages.Layouts.Pages.Count+" 张",230,0,420,64,13,Mute);
                Arrow(resume,836,32,Teal);
            }else Label(body,"直接输入产品名开始规划。Esc 返回上一级，"+toggle.Value+" 收起。",22,470,700,64,12,Ghost);
            if(pinPlanet!=null)ButtonAt(body,"清除星球标记",hasJob?720:772,hasJob?545:487,hasJob?164:112,30,delegate{pinPlanet=null;Dirty();},0,12);
        }
        void TechPage(){
            Section("下一步科技",World.Playing?"根据当前进度":"开局参考");
            var shown=new HashSet<int>();int n=0;
            var priorities=new[]{lineUi.Product,GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI,GameIds.ArcSmelter,GameIds.MatrixLab,GameIds.BeltII,GameIds.SorterII,GameIds.AssemblerII,GameIds.Dispenser,GameIds.LogisticsBot,GameIds.SprayCoater,GameIds.ProliferatorI,GameIds.PLS,GameIds.BeltIII,GameIds.SorterIII,GameIds.ILS,GameIds.ProliferatorII,GameIds.AssemblerIII,GameIds.ProliferatorIII,GameIds.PlaneSmelter,GameIds.SelfEvolutionLab,GameIds.RecomposingAssembler,GameIds.NegentropySmelter};
            foreach(int key in priorities){
                int id=key;
                if(World.Playing&&World.Item(id))continue;
                var tech=LDB.techs.dataArray.FirstOrDefault(t=>t!=null&&t.UnlockRecipes!=null&&t.UnlockRecipes.Any(r=>{
                    var f=LDB.recipes.Select(r);return f!=null&&f.Results.Contains(id);}));
                if(tech==null)continue;
                var parent=tech;var visited=new HashSet<int>();
                while(World.Playing&&visited.Add(parent.ID)&&!GameMain.history.PreTechUnlocked(parent.ID)){
                    var next=(parent.PreTechs??new int[0]).Concat(parent.PreTechsImplicit??new int[0]).FirstOrDefault(i=>!GameMain.history.TechUnlocked(i));
                    if(next==0||LDB.techs.Select(next)==null)break;parent=LDB.techs.Select(next);
                }
                if(!shown.Add(parent.ID))continue;
                var row=Round(body,32,77+n++*38,840,35,RowTone(n),5);
                Icon(row,id,8,5,25);Title(row,parent.name,50,0,321,35,15);
                Label(row,(parent==tech?"解锁  ":"为后续解锁  ")+World.Name(id),391,0,281,35,13,Mute);
                Right(row,!World.Playing?"开局路线":GameMain.history.TechInQueue(parent.ID)?"已排队":GameMain.history.PreTechUnlocked(parent.ID)?"可研究":"前置未齐",677,0,146,35,13,Teal);
                if(n==11)break;
            }
            if(n==0)Center(body,"常用生产设备和物流科技已齐备",40,224,824,87,19,Teal);
            Rule();Label(body,"优先列出最近选择的产品和产运升级。研究条件与消耗以游戏科技树为准。",35,514,830,53,12,Mute);
        }
    }
}
