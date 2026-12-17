using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FactoryCompass {
    public sealed partial class Assistant {
        int group;
        string bookFolder="";
        bool slim;
        static readonly HashSet<int> Basic=new HashSet<int>{501,47,524,48,46,50,145,144,56,53,516,517,510,523};
        Entry pick;
        string error="";
        void GoToBook(Entry e) {
            pick=e;Top("parts");error="";
            try { pick.Load(); }
            catch(Exception ex) {error=ex.Message;}
            Go(Page.Details);
        }
        void SelectGroup(int k,string folder="") {
            bookFolder=folder;
            bookSearch.text="";
            slim=false;
            group=k;pick=null;Top("books");Dirty();
        }
        bool Member(Entry e,int which,int stage) {
            if(which==-3) return !e.Custom&&Basic.Contains(e.Id);
            if(which==-2) return stars.Contains(e.Key);
            if(which==0) return bookFolder==""||string.Equals(e.FirstFolder,bookFolder,StringComparison.OrdinalIgnoreCase);
            return e.Group==(which==-1?stage:which) && (!slim || Basic.Contains(e.Id));
        }
        static readonly int[] GroupsShown={-1,-3,0,1,2,3,4,5,6,7,80,90,-2,99};
        static readonly int[] LocalGroups={0,Entry.GeneratedGroup,-2};
        static string GroupName(int g){
            return g==-3?"各阶段精选":g==-1?"当前阶段":Catalog.Group(g);
        }
        void GroupButton(RectTransform host,int y,string label,int count,bool on,Action select){
            var cell=Round(host,0,y,host.sizeDelta.x,32,on?Selected:Panel,5);
            if(on)Tile(cell,0,4,3,24,Teal);
            string shortName=label.Length<=7?label:label.Substring(0,6)+"…";
            Label(cell,shortName,10,0,host.sizeDelta.x-56,32,13,on?Teal:Ice);
            Right(cell,count.ToString(),host.sizeDelta.x-44,0,38,32,12,on?Teal:Mute);
            if(shortName!=label)HintOn(cell,label);
            ActionOn(cell,select);
        }
        void LibraryFilters(int stage,bool searching){
            int[] shown=catalog.HasStages?GroupsShown:LocalGroups;
            var side=Box(body,"Categories",20,117,151,507);
            for(int j=0;j<shown.Length;j++){
                int g=shown[j],id=g==-1?stage:g;
                int count=catalog.All.Count(e=>g==-2?stars.Contains(e.Key):g==-3?!e.Custom&&Basic.Contains(e.Id):g==0||e.Group==id);
                int y=j*36+(j>=3?6:0)+(j>=12?6:0);
                GroupButton(side,y,GroupName(g),count,!searching&&bookFolder==""&&g==group,()=>SelectGroup(g));
            }
            if(catalog.HasStages||catalog.Folders.Count==0)return;
            var folders=catalog.Folders.ToArray();
            Tile(side,0,119,151,1,LineC);
            Label(side,"本地文件夹",6,128,142,28,12,Mute);
            Rows(side,"book-folders",0,161,151,346,folders.Length,36,(row,i)=>{
                string folder=folders[i].Key;
                GroupButton(row,0,folder,folders[i].Value,!searching&&bookFolder==folder,()=>SelectGroup(0,folder));
            },false);
        }
        void Book() {
            if(page==Page.Details){Details();return;}
            // A refresh can remove the last indexed file or the selected local folder.
            if((!catalog.HasStages&&!LocalGroups.Contains(group)) ||
               (bookFolder!=""&&!catalog.Folders.ContainsKey(bookFolder))){
                group=0;bookFolder="";slim=false;Top("books");
            }
            int stage=catalog.HasStages?World.Stage():0;
            string query=bookSearch.text.Trim();
            bool searching=query.Length>0;
            int current=group==-1?stage:group;
            bool stageList=!searching&&current>=1&&current<=7;
            var found=catalog.All.Where(e=>searching?World.Match(e.Query+" "+e.Title,query):Member(e,group,stage)).ToList();
            if(searching)found=found.OrderByDescending(e=>World.Match(e.Title,query)).ThenBy(e=>e.Group).ToList();
            else if(stageList)found=found.OrderByDescending(e=>Basic.Contains(e.Id)).ToList();
            Header("蓝图库",found.Count+" / "+catalog.All.Count+" 张");
            var rescan=ButtonAt(body,"刷新列表",20,69,151,33,Refresh,5,13);
            HintOn(rescan,"重新读取游戏蓝图目录");
            CompactSearch(bookSearch,661,69,68,33);
            if(stageList){
                Options(body,885,69,207,33,new[]{"精选","本阶段全部"},slim?0:1,k=>{slim=k==0;Top("books");Dirty();},13);
            }else Right(body,searching?"全部分类中搜索":bookFolder!=""?bookFolder:GroupName(group),760,69,329,33,13,Blue);
            Tile(body,182,68,1,553,LineC);
            LibraryFilters(stage,searching);
            bool intro=stageList&&found.Count<=9;
            if(intro){
                Label(body,Catalog.Group(current)+"   ·   "+Catalog.Tips[current],196,111,884,38,13,Blue);
            }
            int columns=intro?1:2,pitch=intro?51:34;
            Grid(body,"books",194,intro?156:115,898,intro?460:510,found.Count,columns,pitch,(slot,i,w)=>{
                Entry e=found[i];int h=pitch-3;
                var r=Round(slot,0,0,w,h,e==pick?Selected:RowTone(i/columns),5);
                ActionOn(r,()=>GoToBook(e));
                int icon=e.Product>0?e.Product:e.Parts.Count>0?e.Parts[0].Key:GameIds.SmallStorage;
                int size=intro?26:23;
                Icon(r,icon,6,(h-size)/2,size);
                string status=World.Playing?e.Status():e.Count>0?e.Count+" 件":"本地蓝图";
                if(intro){
                    Title(r,e.Title,43,2,w-203,23,15);
                    Label(r,string.IsNullOrWhiteSpace(e.Hint)?e.Role:e.Hint,43,24,w-203,21,12,Mute);
                }else Label(r,e.Title,35,0,w-136,h,13,stars.Contains(e.Key)?Teal:Ice);
                Right(r,status,w-(intro?164:99),0,intro?123:91,h,12,!World.Playing?Mute:status=="建筑已齐"?Teal:Gold);
                if(intro)Arrow(r,w-17,h*.5f,Blue);
            });
            if(found.Count==0){
                if(!searching&&group==0&&catalog.All.Count==0){
                    Center(body,"还没有本地蓝图",211,235,850,45,18,Ice,true);
                    Center(body,"可在产线规划中保存蓝图，或把蓝图文本放入游戏的蓝图目录后点击刷新。",211,287,850,43,14,Mute);
                    return;
                }
                string hint=group==-2&&!searching?"在蓝图详情中点「收藏」就能在这里看到。":group==99&&!searching?
                    "在产线规划或建筑超市里保存蓝图后，就能在这里找到。":"没有匹配的蓝图";
                Center(body,hint,210,247,850,69,15,Mute);
                ButtonAt(body,intro&&slim?"查看本阶段全部":"浏览全部",555,325,177,35,delegate{if(intro&&slim){slim=false;Top("books");Dirty();}else SelectGroup(0);},1,13);
            }
        }
        int ProductOf(Entry e) {
            if(e.Product>0 && planner.Recipes.ContainsKey(e.Product)) return e.Product;
            if(e.Product==0 || e.Recipes.Count!=1) return 0;
            var f=LDB.recipes.Select(e.Recipes[0].Key);
            if(f!=null && f.Results!=null && f.Results.Length>0 && planner.Recipes.ContainsKey(f.Results[0])) return f.Results[0];
            return 0;
        }
        void Details() {
            upgrade=null;
            Section("蓝图详情");
            Entry e=pick;
            if(e==null || error!="") {
                Center(body,error!=""?error:"请重新选择蓝图",32,228,840,104,18,Gold);
                ButtonAt(body,"返回",366,367,172,49,Back,2,16);return;
            }
            int icon=e.Product>0?e.Product:e.Parts.Count>0?e.Parts[0].Key:GameIds.SmallStorage;
            Icon(body,icon,28,76,34);
            Title(body,e.Title,77,65,467,31,19);
            var swap=ButtonAt(body,"替换设备档位",603,78,138,34,OpenUpgrade,5,13);
            HintOn(swap,"把传送带、分拣器和生产设备整类换档，另存副本，原文件不动");
            Label(body,e.Folder+"  /  "+System.IO.Path.GetFileName(e.Rel),77,97,467,23,12,Mute);
            ButtonAt(body,stars.Contains(e.Key)?"已收藏 ✓":"收藏",751,78,125,34,delegate{ToggleStar(e);},stars.Contains(e.Key)?1:0,13);
            var panel=Round(body,26,133,852,110,Panel,7);
            string hint=e.Hint!=""?(e.Role=="供电"?"准备    ":"接入    ")+e.Hint:"共 "+e.Count+" 件建筑，"+e.Parts.Count+" 种设备";
            Label(panel,hint,14,4,821,31,15,Teal,TextAnchor.MiddleLeft,true);
            string note=string.IsNullOrWhiteSpace(e.Note)?"放置前先在游戏预览里核对占地和接口。":e.Note;
            if(note.Length>245)note=note.Substring(0,242)+"…";
            Label(panel,note,14,38,821,67,13,Ice,TextAnchor.UpperLeft);
            var locked=e.Locked();
            int missing=World.Playing?e.Missing:0;
            double limit=e.Capacity(planner);
            string advice=!World.Playing?(limit>0?"末道理论产量   "+Num(limit)+" / 分    ·    满速不喷涂":"进入存档后可检查背包和预览放置。"):
                World.Limit==0?"尚未解锁批量建造":!World.Fits(e.Count)?"需 "+e.Count+" 件，当前上限 "+World.Limit:
                locked.Count>0?"待解锁   "+string.Join("、",locked.Take(3).ToArray())+(locked.Count>3?" 等 "+locked.Count+" 项":""):
                missing==0?"所需建筑已备齐":"还缺 "+missing+" 件建筑，清单里已把缺件排在前面。";
            Label(body,advice,30,247,843,32,13,!World.Playing?Mute:missing==0&&locked.Count==0&&World.Fits(e.Count)?Teal:Gold);
            var parts=e.Parts.OrderByDescending(x=>World.Playing?Math.Max(0,x.Value-World.Have(x.Key)):x.Value).ToList();
            Title(body,"建筑清单    "+parts.Count+" 种    "+e.Count+" 件",29,283,381,27,15);
            Right(body,World.Playing?"点建筑可直接规划    ·    背包 / 需要":"点建筑可直接规划    ·    需要数量",455,283,416,27,12,Mute);
            Grid(body,"parts",26,315,852,180,parts.Count,3,30,(slot,n,w)=>{
                int id=parts[n].Key,have=World.Have(id),need=parts[n].Value;
                var row=Round(slot,0,0,w,28,RowTone(n/3),5);
                if(planner.Recipes.ContainsKey(id))ActionOn(row,()=>ToProduct(id));
                Icon(row,id,5,3,22);Label(row,World.Name(id),32,0,w-137,28,13,Ice);
                Right(row,(World.Playing?have+" / ":"")+need,w-102,0,94,28,13,World.Playing&&have<need?Gold:Teal);
            });
            Tile(body,24,507,W-48,1,LineC);
            int target=ProductOf(e);
            bool custom=e.Custom&&e.Group==Entry.GeneratedGroup;
            bool can=PasteBlock(e)=="";
            if(custom&&HasSpec(e)){
                ButtonAt(body,"整套选型",can?388:439,526,can?121:163,38,delegate{LoadSeries(e);},1,16);
                ButtonAt(body,"继续原图",can?520:260,526,can?125:164,38,delegate{ReadOriginal(e);},1,16);
            }
            if(custom || target>0)ButtonAt(body,custom?(HasSpec(e)?"仅选此页":"重新选型"):"计算产量",can?260:666,526,can?(custom&&HasSpec(e)?118:164):206,38,delegate{
                if(custom){Reopen(e);return;}
                ToProduct(target);
                if(limit>0) {
                    lineUi.Seconds=false;rateField.text=RateInput.Show(limit,false);
                    Alert("已带入蓝图末道理论产量，设备和配方沿用当前选择。");
                }
            },can?0:2,17);
            if(can)ButtonAt(body,"预览放置",666,526,206,38,delegate{Preview(e);},2,17);
        }
    }
}
