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
        // Two rows of four.
        void DashboardCard(int k,string name,string subtext,int id,Color accent,Action run){
            const int w=208;
            var block=Round(body,24+216*(k%4),k<4?126:204,w,70,k==0?Selected:Panel,9);
            ActionOn(block,run);
            MapIcon(Round(block,12,13,44,44,Color.Lerp(Ink,accent,.16f),8),id,7,7,30);
            Title(block,name,70,11,w-76,26,18);
            Label(block,subtext,70,36,w-74,23,12,k==0?Ice:Mute);
        }
        // A titled strip of product shortcuts, six to a row.
        void QuickRow(string title,int[] items,int y,int rows){
            Title(body,title,24,y,300,30,18);
            Grid(body,"quick"+y,24,y+34,856,rows*42,items.Length,6,42,(t,n,w)=>{
                int id=items[n];
                var card=Round(t,0,0,w,38,Panel,6);
                Icon(card,id,7,7,24);
                string name=World.Name(id);
                Label(card,name,37,0,w-40,38,name.Length>=8?12:13,Ice);
                ActionOn(card,()=>ToProduct(id));
            });
        }
        void Home(){
            for(int i=0;i<3;i++)Round(body,26+i*8,30-i*5,5,10+i*5,i==0?Blue:Teal,2);
            Title(body,"工业助手",62,9,174,40,23);
            Right(body,World.Playing&&GameMain.localPlanet!=null?GameMain.localPlanet.displayName:"主菜单试算",363,10,408,39,13,Mute);
            string query=quickFind.text.Trim();
            if(query!=""){
                var products=planner.Recipes.Keys.Where(id=>World.Match(World.Name(id)+" "+id+" "+World.Alias(id),query))
                    .OrderByDescending(id=>id.ToString()==query||World.Name(id)==query).ThenByDescending(World.Item).ThenBy(id=>id).ToList();
                var books=catalog.All.Where(e=>World.Match((e.Query??"")+" "+e.Title+" "+e.Rel,query)||products.Contains(e.Product)).ToList();
                if(products.Count+books.Count==0){
                    Center(body,"没有找到「"+query+"」",24,236,856,44,18,Ice,true);
                    Center(body,"换个名称、简称或编号再试",24,280,856,34,13,Mute);return;
                }
                Title(body,"产品   "+products.Count,24,126,274,32,18);
                Title(body,"蓝图   "+books.Count,452,126,240,32,18);
                Rows(body,"home-products",24,164,412,400,products.Count,40,(row,i)=>{
                    int id=products[i],w=(int)row.sizeDelta.x;
                    var r=Round(row,0,0,w,37,RowTone(i),6);
                    ActionOn(r,()=>ToProduct(id));Icon(r,id,8,6,25);Label(r,World.Name(id),42,0,w-192,37,13,Ice);
                    Right(r,World.Item(id)?"规划产线  ›":"未解锁",w-154,0,82,37,12,World.Item(id)?Teal:Ghost);
                    ButtonAt(r,"定位",w-62,5,56,27,()=>FindItem(id),0,12);
                });
                Rows(body,"home-books",452,164,428,400,books.Count,40,(row,i)=>{
                    var e=books[i];int w=(int)row.sizeDelta.x;
                    var r=Round(row,0,0,w,37,RowTone(i),6);
                    ActionOn(r,()=>GoToBook(e));Label(r,e.Title,12,0,w-134,37,13,Ice);Right(r,Catalog.Group(e.Group),w-120,0,108,37,12,Mute);
                },false);
                if(products.Count==0)Center(body,"没有匹配的产品",24,250,412,60,13,Mute);
                if(books.Count==0)Center(body,"没有匹配的蓝图",452,250,428,60,13,Mute);
                else ButtonAt(body,"在蓝图库中查看  ›",744,127,136,30,delegate{SelectGroup(0);bookSearch.text=query;Go(Page.Library);},5,12);
                return;
            }
            DashboardCard(0,"生产规划","算好用料，直接生成蓝图",Target==null?lineUi.Product:Target.Item,Teal,OpenProduction);
            DashboardCard(1,"工厂诊断","找出停机和缺料的原因",GameIds.Dispenser,Gold,OpenFactoryMonitor);
            DashboardCard(2,"查找物品","哪里有货，哪里在生产",GameIds.SmallStorage,Blue,()=>OpenLocator(""));
            DashboardCard(3,"我的超市",ShopOverview(),GameIds.AssemblerI,Teal,()=>LocateShelves(new int[0]));
            DashboardCard(4,"本地蓝图库",catalog.All.Count==0?"保存和管理蓝图":"共 "+catalog.All.Count+" 张蓝图",GameIds.ILS,C(0xb5abff),delegate{OpenTask(Page.Library);});
            DashboardCard(5,"发电阵列","按功率出供电蓝图",GameIds.TeslaTower,Gold,()=>OpenPower(200));
            DashboardCard(6,"黑雾回收","收集并分拣战场掉落物",GameIds.DarkFogMatrix,C(0xb5abff),()=>Go(Page.Salvage));
            DashboardCard(7,"矿区规划","摆好采矿机并接上电",GameIds.LargeMiner,Gold,()=>OpenMine());

            var recent=RecentProducts().Distinct().Take(6).ToArray();
            string caption=recent.Length>0?"最近使用":"开局常用";
            if(recent.Length==0)recent=new[]{GameIds.BeltI,GameIds.SorterI,GameIds.AssemblerI,GameIds.ArcSmelter,GameIds.Dispenser,GameIds.TeslaTower};
            QuickRow(caption,recent,292,1);
            ButtonAt(body,"全部产品  ›",768,292,112,30,delegate{OpenProducts();},5,13);
            var common=Enumerable.Range(GameIds.BlueMatrix,6).Concat(QuickProducts.Except(recent).Take(6))
                .Where(planner.Recipes.ContainsKey).ToArray();
            QuickRow("矩阵与常用产品",common,382,2);

            RenderUpdateBadge();
            if(hasJob)ButtonAt(body,job.Pages.IntegratedMall?"继续建造超市":"继续建造   "+(job.Copies>1?job.Done.Count+" / "+job.Total:(job.Page+1)+" / "+job.Pages.Layouts.Pages.Count),690,522,190,42,ResumeJob,2,14);
            if(pinPlanet!=null||travelTarget!=null)ButtonAt(body,"清除地图标记",hasJob?562:760,522,120,42,ClearLocation,0,13);
        }
        void TechPage(){
            Section("科技建议");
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
                var row=Round(body,24,72+n++*44,856,40,Panel,7);
                Icon(row,id,10,7,26);Title(row,parent.name,48,0,320,40,15);
                Label(row,(parent==tech?"解锁 ":"之后解锁 ")+World.Name(id),380,0,320,40,13,Mute);
                bool queued=World.Playing&&GameMain.history.TechInQueue(parent.ID),open=World.Playing&&GameMain.history.PreTechUnlocked(parent.ID);
                if(World.Playing)Right(row,queued?"已在研究队列":open?"可以研究":"前置未完成",700,0,142,40,13,queued?Mute:open?Teal:Ghost);
                if(n==10)break;
            }
            if(n==0){
                MapIcon(Round(body,416,172,72,72,Panel,12),GameIds.MatrixLab,16,16,40);
                Center(body,"常用设备和物流科技都已解锁",45,262,814,42,21,Teal,true);
                return;
            }
            Label(body,(World.Playing?"":"还没进入存档，先按开局顺序列出。")+"按你正在规划的产品和常用设备排序。研究条件和消耗以游戏科技树为准。",24,526,856,32,12,Ghost);
        }
    }
}
