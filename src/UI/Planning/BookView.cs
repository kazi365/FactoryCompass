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
        void GroupButton(RectTransform host,int y,string label,int count,bool on,Action select,int tall=32){
            var cell=Round(host,0,y,host.sizeDelta.x,tall,on?Selected:C(0x203650,.22f),6);
            string shortName=label.Length<=7?label:label.Substring(0,6)+"…";
            Label(cell,shortName,12,0,host.sizeDelta.x-58,tall,13,on?Teal:Ice);
            Right(cell,count.ToString(),host.sizeDelta.x-48,0,38,tall,12,on?Teal:Ghost);
            if(shortName!=label)HintOn(cell,label);
            ActionOn(cell,select);
        }
        void LibraryFilters(int stage,bool searching){
            int[] shown=catalog.HasStages?GroupsShown:LocalGroups;
            var side=Box(body,"Categories",24,72,151,500+Taller);
            for(int j=0;j<shown.Length;j++){
                int g=shown[j],id=g==-1?stage:g;
                int count=catalog.All.Count(e=>g==-2?stars.Contains(e.Key):g==-3?!e.Custom&&Basic.Contains(e.Id):g==0||e.Group==id);
                int y=j*32+(j>=3?6:0)+(j>=12?6:0);
                GroupButton(side,y,GroupName(g),count,!searching&&bookFolder==""&&g==group,()=>SelectGroup(g),29);
            }
            if(catalog.HasStages||catalog.Folders.Count==0)return;
            var folders=catalog.Folders.ToArray();
            Label(side,"本地文件夹",12,108,138,28,12,Ghost);
            Rows(side,"book-folders",0,138,151,360+Taller,folders.Length,36,(row,i)=>{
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
            Header("蓝图库");
            ButtonAt(body,"刷新",808+Wider,72,72,36,Refresh,5,13);
            if(stageList){
                Options(body,660+Wider,72,140,36,new[]{"精选","全部"},slim?0:1,k=>{slim=k==0;Top("books");Dirty();},13);
            }else if(searching)Right(body,"找到 "+found.Count+" 张",660+Wider,72,136,36,13,Mute);
            LibraryFilters(stage,searching);
            bool intro=stageList&&found.Count<=9;
            if(intro){
                Label(body,Catalog.Group(current)+"  ·  "+Catalog.Tips[current],196,114,684+Wider,34,13,Mute);
            }
            int columns=intro?1:3,pitch=intro?51:42;
            Grid(body,"books",196,intro?154:122,684+Wider,(intro?417:450)+Taller,found.Count,columns,pitch,(slot,i,w)=>{
                Entry e=found[i];int h=pitch-4;
                var r=Round(slot,0,0,w,h,e==pick?Selected:Panel,6);
                ActionOn(r,()=>GoToBook(e));
                int icon=e.Product>0?e.Product:e.Parts.Count>0?e.Parts[0].Key:GameIds.SmallStorage;
                int size=intro?26:24;
                Icon(r,icon,8,(h-size)/2,size);
                // Files are read when opened. Until then there is nothing to report.
                string status=e.Count<=0?"":World.Playing?e.Status():e.Count+" 件";
                if(intro){
                    Title(r,e.Title,43,2,w-203,23,15);
                    Label(r,string.IsNullOrWhiteSpace(e.Hint)?e.Role:e.Hint,43,24,w-203,21,12,Mute);
                }else Label(r,e.Title,40,0,w-132,h,13,stars.Contains(e.Key)?Teal:Ice);
                Right(r,status,w-(intro?164:92),0,intro?150:82,h,12,!World.Playing?Mute:status=="建筑已齐"?Teal:Gold);
            });
            if(found.Count==0){
                if(!searching&&group==0&&catalog.All.Count==0){
                    Icon(body,GameIds.ILS,512+Wider/2,196,56);
                    Center(body,"还没有本地蓝图",196,262,684+Wider,40,18,Ice,true);
                    Center(body,"在「规划产线」里保存蓝图，或把蓝图文件放进游戏的蓝图目录再点「刷新」",196,302,684+Wider,34,13,Mute);
                    ButtonAt(body,"去规划产线",458+Wider/2,352,160,40,OpenLines,2,14);
                    return;
                }
                string hint=group==-2&&!searching?"在蓝图详情中点「收藏」就能在这里看到。":group==99&&!searching?
                    "在产线规划或建筑超市里保存蓝图后，就能在这里找到。":"没有匹配的蓝图";
                Center(body,hint,196,227,684+Wider,69,14,Mute);
                ButtonAt(body,intro&&slim?"查看本阶段全部":"浏览全部",458+Wider/2,305,160,36,delegate{if(intro&&slim){slim=false;Top("books");Dirty();}else SelectGroup(0);},0,13);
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
                Center(body,error!=""?error:"请重新选择蓝图",24,238,856,84,16,Gold);return;
            }
            int icon=e.Product>0?e.Product:e.Parts.Count>0?e.Parts[0].Key:GameIds.SmallStorage;
            MapIcon(Round(body,24,72,46,46,Panel,9),icon,8,8,30);
            Title(body,e.Title,82,70,510,28,18);
            Label(body,e.Folder+"  /  "+System.IO.Path.GetFileName(e.Rel),82,97,510,22,12,Ghost);
            ButtonAt(body,"批量替换设备档位",620,78,160,34,OpenUpgrade,0,13);
            ButtonAt(body,stars.Contains(e.Key)?"已收藏":"收藏",790,78,90,34,delegate{ToggleStar(e);},stars.Contains(e.Key)?1:0,13);
            var locked=e.Locked();
            int missing=World.Playing?e.Missing:0;
            double limit=e.Capacity(planner);
            string advice=!World.Playing?(limit>0?"满速时每分钟产 "+Num(limit):"进入存档后可以建造"):
                World.Limit==0?"还没有解锁蓝图科技":!World.Fits(e.Count)?"共 "+e.Count+" 件，超过当前蓝图上限 "+World.Limit:
                locked.Count>0?"还没解锁："+string.Join("、",locked.Take(3).ToArray())+(locked.Count>3?" 等 "+locked.Count+" 项":""):
                missing==0?"建筑已备齐，可以放置":"还缺 "+missing+" 件建筑";
            // Status first, then how to connect it, then the author's own note.
            var panel=Round(body,24,130,856,112,Panel,8);
            Label(panel,advice,14,7,828,26,15,!World.Playing?Ice:missing==0&&locked.Count==0&&World.Fits(e.Count)?Teal:Gold,TextAnchor.MiddleLeft,true);
            string note=string.IsNullOrWhiteSpace(e.Note)?"没有备注。建造前先看清进料口和朝向。":e.Note;
            if(note.Length>245)note=note.Substring(0,242)+"…";
            if(e.Hint!="")Label(panel,(e.Role=="供电"?"准备：":"接入：")+e.Hint,14,34,828,22,13,Ice);
            Label(panel,note,14,e.Hint!=""?58:36,828,e.Hint!=""?48:70,13,Mute,TextAnchor.UpperLeft);
            var parts=e.Parts.OrderByDescending(x=>World.Playing?Math.Max(0,x.Value-World.Have(x.Key)):x.Value).ToList();
            Title(body,"建筑清单",24,250,90,28,15);
            Label(body,parts.Count+" 种  ·  "+e.Count+" 件",118,250,240,28,13,Mute);
            Right(body,World.Playing?"背包 / 需要":"需要数量",560,250,320,28,12,Ghost);
            Grid(body,"parts",24,282,856,222,parts.Count,3,37,(slot,n,w)=>{
                int id=parts[n].Key,have=World.Have(id),need=parts[n].Value;
                var row=Round(slot,0,0,w,33,Panel,6);
                if(planner.Recipes.ContainsKey(id)){ActionOn(row,()=>ToProduct(id));HintOn(row,World.Name(id)+"  ·  点击规划产线");}
                Icon(row,id,8,5,23);Label(row,World.Name(id),39,0,w-148,33,13,Ice);
                Right(row,(World.Playing?have+" / ":"")+need,w-106,0,96,33,13,World.Playing&&have<need?Gold:Mute);
            });
            int target=ProductOf(e);
            bool custom=e.Custom&&e.Group==Entry.GeneratedGroup;
            bool can=PasteBlock(e)=="";
            int at=24;
            Action<string,int,string,Action> more=(caption,w,tip,act)=>{
                HintOn(ButtonAt(body,caption,at,522,w,42,act,0,14),tip);at+=w+8;
            };
            if(custom&&HasSpec(e)){
                more("继续原图",110,"按保存时的图样和进度继续建造",delegate{ReadOriginal(e);});
                more("整套重新规划",140,"按现在的科技和背包，把整套产线重新算一遍",delegate{LoadSeries(e);});
            }
            if(custom || target>0)more(custom?(HasSpec(e)?"只重算这张":"重新规划"):"规划产线",120,custom?"按现在的科技和背包，只重算这一张":"用这张图的产品和产量打开规划产线",delegate{
                if(custom){Reopen(e);return;}
                ToProduct(target);
                if(page==Page.Calc&&limit>0) {
                    lineUi.Seconds=false;rateField.text=RateInput.Show(limit,false);
                    Alert("已带入这张蓝图的满速产量，设备和配方沿用当前选择。");
                }
            });
            if(!can){
                if(!World.Playing||SiteBlock(e.Count)!="")return;
                HintOn(ButtonAt(body,"选位置",690,522,190,42,delegate{BuildEntry(e,true);},0,15),PickTip);
                return;
            }
            HintOn(ButtonAt(body,"自己选位置",586,522,96,42,delegate{Preview(e);},0,14),HandTip);
            BuildButtons(690,522,"建造",delegate{BuildEntry(e);},delegate{BuildEntry(e,true);});
        }
    }
}
