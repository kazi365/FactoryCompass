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
        // A titled strip of product shortcuts, six to a row.
        void QuickRow(string title,int[] items,int x,int y,int width,int rows){
            Title(body,title,x,y,300,30,15);
            Grid(body,"quick"+y,x,y+32,width,rows*42,items.Length,6,42,(t,n,w)=>{
                int id=items[n];
                var card=Round(t,0,0,w,38,Panel,6);
                Icon(card,id,7,7,24);
                string name=World.Name(id);
                Label(card,name,37,0,w-40,38,name.Length>=8?12:13,Ice);
                ActionOn(card,()=>ToProduct(id));
            });
        }
        // What the box on top finds, whatever page it is typed on.
        void SearchResults(){
            string query=Query;
            if(query=="")return;
            Title(body,"搜索「"+query+"」",24,8,600,42,23);
            Tile(body,20,56,WorkWidth-40,1,LineC);
            var products=planner.Recipes.Keys.Where(id=>World.Match(World.Name(id)+" "+id+" "+World.Alias(id),query))
                .OrderByDescending(id=>id.ToString()==query||World.Name(id)==query).ThenByDescending(World.Item).ThenBy(id=>id).ToList();
            var books=catalog.All.Where(e=>World.Match((e.Query??"")+" "+e.Title+" "+e.Rel,query)||products.Contains(e.Product)).ToList();
            if(products.Count+books.Count==0){
                Center(body,"没有找到「"+query+"」",24,276,WorkWidth-48,44,18,Ice,true);
                Center(body,"换个名称、简称或编号再试",24,320,WorkWidth-48,34,13,Mute);return;
            }
            int half=(WorkWidth-48-20)/2,right=24+half+20,high=CalcH-112-20;
            Title(body,"产品   "+products.Count,24,70,274,32,18);
            Title(body,"蓝图   "+books.Count,right,70,240,32,18);
            Rows(body,"home-products",24,112,half,high,products.Count,40,(row,i)=>{
                int id=products[i],w=(int)row.sizeDelta.x;
                var r=Round(row,0,0,w,37,RowTone(i),6);
                ActionOn(r,()=>ToProduct(id));Icon(r,id,8,6,25);Label(r,World.Name(id),42,0,w-282,37,13,Ice);
                if(World.Item(id)&&ShelfRestriction(id)=="")HintOn(ButtonAt(r,"加进超市",w-238,5,76,27,()=>AddShelf(id),0,12),"在一座超市里备好"+World.Name(id));
                Right(r,World.Item(id)?"规划产线  ›":"未解锁",w-154,0,82,37,12,World.Item(id)?Teal:Ghost);
                ButtonAt(r,"定位",w-62,5,56,27,()=>FindItem(id),0,12);
            });
            Rows(body,"home-books",right,112,half,high,books.Count,40,(row,i)=>{
                var e=books[i];int w=(int)row.sizeDelta.x;
                var r=Round(row,0,0,w,37,RowTone(i),6);
                ActionOn(r,()=>GoToBook(e));Label(r,e.Title,12,0,w-134,37,13,Ice);Right(r,Catalog.Group(e.Group),w-120,0,108,37,12,Mute);
            },false);
            if(products.Count==0)Center(body,"没有匹配的产品",24,250,half,60,13,Mute);
            if(books.Count==0)Center(body,"没有匹配的蓝图",right,250,half,60,13,Mute);
            else ButtonAt(body,"在蓝图库中查看  ›",right+half-140,71,140,30,delegate{SelectGroup(0);bookSearch.text=query;Go(Page.Library);},5,12);
        }
        // The line page before anything is chosen.
        void EmptyLine(int x,int w){
            Center(body,"先选要生产的东西",x,78,w,40,21,Ice,true);
            Center(body,"会自动算好设备、原料和占地，画出可以直接建造的蓝图",x,116,w,30,13,Mute);
            StarterCards(body,x,158,w);
            int y=158+StarterHeight+18;
            var recent=RecentProducts().Distinct().Take(6).ToArray();
            if(recent.Length>0){QuickRow("最近使用",recent,x,y,w,1);y+=84;}
            var common=Enumerable.Range(GameIds.BlueMatrix,6).Concat(QuickProducts.Except(recent).Take(6))
                .Where(planner.Recipes.ContainsKey).ToArray();
            QuickRow("矩阵与常用产品",common,x,y,w,2);
            ButtonAt(body,"全部产品  ›",x+w-112,y,112,30,()=>OpenProducts(),5,13);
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
                var row=Round(body,24,72+n++*44,856+Wider,40,Panel,7);
                Icon(row,id,10,7,26);Title(row,parent.name,48,0,320,40,15);
                Label(row,(parent==tech?"解锁 ":"之后解锁 ")+World.Name(id),380+Wider/3,0,320,40,13,Mute);
                bool queued=World.Playing&&GameMain.history.TechInQueue(parent.ID),open=World.Playing&&GameMain.history.PreTechUnlocked(parent.ID);
                if(World.Playing)Right(row,queued?"已在研究队列":open?"可以研究":"前置未完成",700+Wider,0,142,40,13,queued?Mute:open?Teal:Ghost);
                if(n==10)break;
            }
            if(n==0){
                MapIcon(Round(body,416+Wider/2,172,72,72,Panel,12),GameIds.MatrixLab,16,16,40);
                Center(body,"常用设备和物流科技都已解锁",45,262,814+Wider,42,21,Teal,true);
                return;
            }
            Label(body,(World.Playing?"":"还没进入存档，先按开局顺序列出。")+"按你正在规划的产品和常用设备排序。研究条件和消耗以游戏科技树为准。",24,526+Taller,856+Wider,32,12,Ghost);
        }
    }
}
