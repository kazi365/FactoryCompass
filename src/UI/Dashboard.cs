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
        void DashboardCard(int k,string name,string subtext,int id,Color accent,Action run){
            var block=Border(body,20+218*k,121,210,76,k==0?C(0x11363e):Panel,Color.Lerp(Panel,accent,.30f),7);
            ActionOn(block,run);
            Icon(block,id,10,22,30);
            Arrow(block,186,37,accent);
            Title(block,name,49,12,126,25,20);
            Label(block,subtext,49,39,150,24,12,Mute);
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
                    ActionOn(r,()=>ToProduct(id));Icon(r,id,6,4,23);Label(r,World.Name(id),37,0,w-158,31,13,Ice);
                    Right(r,World.Item(id)?"规划  ›":"未解锁",w-119,0,56,31,12,World.Item(id)?Teal:Gold);
                    ButtonAt(r,"定位",w-55,2,52,27,()=>FindItem(id),1,12);
                });
                Rows(body,"home-books",383,151,501,363,books.Count,33,(row,i)=>{
                    var e=books[i];int w=(int)row.sizeDelta.x;
                    var r=Round(row,0,0,w,31,RowTone(i),5);
                    ActionOn(r,()=>GoToBook(e));Label(r,e.Title,10,0,w-132,31,13,Ice);Right(r,Catalog.Group(e.Group),w-120,0,108,31,12,Blue);
                },false);
                if(products.Count==0)Center(body,"没有匹配产品",20,242,345,88,14,Mute);
                if(books.Count==0)Center(body,"没有匹配蓝图",383,242,501,88,14,Mute);
                ButtonAt(body,"打开产品列表",20,531,193,35,()=>OpenProducts(query),0,13);
                ButtonAt(body,"查生产 / 库存",227,531,138,35,()=>OpenLocator(query),1,13);
                ButtonAt(body,"打开蓝图库",694,531,190,35,delegate{SelectGroup(0);bookSearch.text=query;Go(Page.Library);},0,13);
                return;
            }
            DashboardCard(0,"生产规划","按产量  /  按库存",Target==null?lineUi.Product:Target.Item,Teal,OpenProduction);
            DashboardCard(1,"工厂诊断","优先处理的三件事",GameIds.Dispenser,Gold,OpenFactoryMonitor);
            DashboardCard(2,"查找物品","查产线、找库存   [ / ]",GameIds.SmallStorage,Blue,()=>OpenLocator(""));
            DashboardCard(3,"本地蓝图库","共 "+catalog.All.Count+" 张蓝图",GameIds.ILS,C(0xb5abff),delegate{OpenTask(Page.Library);});

            var recent=RecentProducts().Distinct().Take(6).ToArray();
            Title(body,recent.Length>0?"最近使用":"开局常用",21,218,220,31,18);
            ButtonAt(body,"黑雾回收  ›",490,218,130,30,()=>Go(Page.Salvage),0,13);
            ButtonAt(body,"发电阵列  ›",632,218,130,30,()=>OpenPower(200),1,13);
            ButtonAt(body,"全部产品  ›",772,218,112,30,delegate{OpenProducts();},5,13);
            if(recent.Length==0)recent=new[]{GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI,GameIds.ArcSmelter,GameIds.Dispenser,GameIds.TeslaTower};
            QuickRow(recent,258,39);
            Title(body,"常用精选",21,316,220,31,18);
            var common=QuickProducts.Concat(Enumerable.Range(GameIds.BlueMatrix,6))
                .Where(planner.Recipes.ContainsKey).Except(recent).Take(12).ToArray();
            QuickRow(common,357,78);

            Tile(body,20,462,864,1,LineC);
            bool markedSite=pinPlanet!=null||travelTarget!=null;
            int width=864-(hasJob?206:0)-(markedSite?122:0);
            var monitor=Round(body,20,488,width,70,Panel,8);
            Title(monitor,"更多工具",19,0,99,70,17);
            int unit=(width-134)/3;
            string[] tools={"星球供需","施工验收","科技建议"};
            for(int i=0;i<tools.Length;i++){
                int index=i+1;
                ButtonAt(monitor,tools[i],115+i*unit,16,unit-6,38,()=>SwitchMonitor(index),0,14);
            }
            if(markedSite)ButtonAt(body,"清除标记",32+width,501,110,44,ClearLocation,0,13);
            if(hasJob)ButtonAt(body,job.Pages.IntegratedMall?"继续建造超市":"继续建造    "+(job.Page+1)+" / "+job.Pages.Layouts.Pages.Count,690,501,194,44,ResumeJob,1,13);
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
            Rule();Label(body,"优先最近选择的产品和产运升级。研究条件与消耗以游戏科技树为准。",35,514,830,53,15,Mute);
        }
    }
}
