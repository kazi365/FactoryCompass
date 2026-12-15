using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Security.Cryptography;

namespace FactoryCompass {
    internal sealed class Entry {
        public int Id,Group,Count,Product;
        public string Rel,Title,Role,Hint,Note,Query,Digest;
        public bool Verified,Changed,Custom;
        public List<KeyValuePair<int,int>> Parts,Recipes;
        List<int[]> lines=new List<int[]>();
        public double Capacity(Planner planner) {
            if(Product==0) return 0;
            return lines.Sum(a=>planner.FinalCapacity(Product,a[0],a[1],a[2]));
        }
        public string Key { get { return Custom ? "u"+Id : Id.ToString(); } }
        public string Full { get { return Path.Combine(GameConfig.blueprintFolder,Rel.Replace('/',Path.DirectorySeparatorChar)); } }
        public string Folder { get { int n=Rel.LastIndexOf('/'); return n<0 ? "我的蓝图" : Rel.Substring(0,n).Replace("/","  /  "); } }
        public int Missing { get { return Parts.Sum(p=>Math.Max(0,p.Value-World.Have(p.Key))); } }
        public List<string> Locked() {
            var locked=new List<string>();
            if(!World.Playing) return locked;
            foreach(var p in Parts) if(!World.Item(p.Key) && World.Have(p.Key)<p.Value) locked.Add(World.Name(p.Key));
            foreach(var r in Recipes) if(!World.Known(r.Key)) locked.Add(World.RecipeName(r.Key));
            return locked.Distinct().ToList();
        }
        public string Status() {
            if(!World.Playing) return "主菜单预览";
            if(World.Limit==0) return "未解锁蓝图";
            if(Count<=0) return "点选检查";
            if(!World.Fits(Count)) return "超过上限";
            if(Locked().Count>0) return "检查科技";
            int need=Missing;
            return need==0 ? "建筑已齐" : "缺 "+need+" 件";
        }
        static List<KeyValuePair<int,int>> Pairs(string s) {
            var a=new List<KeyValuePair<int,int>>();
            foreach(string e in s.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)) {
                var p=e.Split(':'); a.Add(new KeyValuePair<int,int>(int.Parse(p[0]),int.Parse(p[1])));
            }
            return a;
        }
        public static Entry Read(string line) {
            var x=line.Split('\t');
            Entry e=new Entry {Id=int.Parse(x[0]),Rel=x[1],Group=int.Parse(x[2]),Title=x[3],Role=x[4],
                Hint=x[5],Note=x[6],Count=int.Parse(x[7]),Product=String.IsNullOrEmpty(x[8]) ? 0 : int.Parse(x[8]),Parts=Pairs(x[9]),Recipes=Pairs(x[10]),
                Query=x[1]+" "+x[3]+" "+x[4]+" "+x[5]+" "+x[6]+" "+x[11],Digest=x[14]};
            if(x.Length>15) foreach(var raw in x[15].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)) {
                int[] row=raw.Split(':').Select(s=>int.Parse(s)).ToArray();
                if(row.Length==3) e.lines.Add(row);
            }
            e.AddProduct(); return e;
        }
        void AddProduct() {
            if(Product>20000 && Product<30000) {
                var recipe=LDB.recipes.Select(Product-20000);
                Product=recipe!=null && recipe.Results!=null && recipe.Results.Length>0 ? recipe.Results[0] : 0;
            }
            if(Product>0 && LDB.items.Select(Product)!=null) Query+=" "+World.Name(Product)+" "+World.Alias(Product);
            else Product=0;
        }
        public const int LocalGroup=98, GeneratedGroup=99;
        public const string GeneratedRoot="00 工业助手定制/";
        public string FirstFolder {
            get {int slash=Rel.IndexOf('/');return slash>0?Rel.Substring(0,slash):"";}
        }
        public static Entry UserFile(string rel) {
            uint id=2166136261;
            foreach(char c in rel) id=unchecked((id^c)*16777619);
            bool generated=rel.StartsWith(GeneratedRoot,StringComparison.OrdinalIgnoreCase);
            // Custom denotes an unindexed file. Keep its stable favourite key across releases.
            return new Entry { Custom=true,Id=(int)(id&0x7fffffff),Rel=rel,Title=Path.GetFileNameWithoutExtension(rel),
                Group=generated?GeneratedGroup:LocalGroup,Role=generated?"定制":"本地",Hint="",Note="点选后读取文件中的建筑和配方。",Query=rel,Digest="",Parts=Pairs(""),Recipes=Pairs("") };
        }
        public BlueprintData Load() {
            if(!File.Exists(Full)) throw new IOException("找不到蓝图，请刷新目录。");
            if(new FileInfo(Full).Length>32*1024*1024) throw new IOException("大于 32 MB 的蓝图请使用原版蓝图库。");
            var b=new BlueprintData();
            var result=b.LoadBlueprintData(Full);
            if(result!=BlueprintDataIOError.OK || !b.isValid || b.buildings==null || b.buildings.Length==0)
                throw new IOException("游戏无法读取蓝图  "+result);
            if(!Custom) {
                using(var sha=SHA256.Create())
                using(var f=File.OpenRead(Full)) Changed=!String.Equals(BitConverter.ToString(sha.ComputeHash(f)).Replace("-",""),Digest,StringComparison.OrdinalIgnoreCase);
            }
            if(Custom || Changed) {
                Product=b.icon0;
                Title=String.IsNullOrEmpty(b.shortDesc) ? Path.GetFileNameWithoutExtension(Rel) : b.shortDesc;
                Hint=""; Note=Changed ? "该文件已更新，清单按本机蓝图重新读取。" : String.IsNullOrWhiteSpace(b.desc)?"本机新增蓝图，按实际文件读取。":b.desc;
                Query=Rel+" "+Title; AddProduct();
            }
            Count=b.buildings.Length;
            Parts=b.buildings.Where(t=>t.itemId>0).GroupBy(t=>(int)t.itemId).Select(g=>new KeyValuePair<int,int>(g.Key,g.Count())).OrderByDescending(t=>t.Value).ToList();
            Recipes=b.buildings.Where(t=>t.recipeId>0).GroupBy(t=>t.recipeId).Select(g=>new KeyValuePair<int,int>(g.Key,g.Count())).ToList();
            lines=b.buildings.Where(t=>t.recipeId>0 && t.itemId>0).GroupBy(t=>new { Recipe=t.recipeId, Machine=(int)t.itemId })
                .Select(g=>new[]{g.Key.Recipe,g.Key.Machine,g.Count()}).ToList();
            Verified=true;
            return b;
        }
    }

    internal sealed class Catalog {
        public List<Entry> All=new List<Entry>();
        public int Missing,Unreadable;
        public bool HasStages {get; private set;}
        public int DefaultGroup {get{return HasStages?-1:0;}}
        public readonly SortedDictionary<string,int> Folders=new SortedDictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        public static readonly string[] Groups={"全部蓝图","开局蓝糖","石油红糖","飞钛黄糖","星际物流","紫糖绿糖","造球取光","白糖扩产"};
        public static readonly string[] Tips={"按名称、材料或用途搜索。点选一张蓝图查看所需建筑。",
            "先供电，再做黄带黄爪。让蓝糖进箱，接到研究站。",
            "先开普通精炼。要给黄糖留油，选保留精炼油的布局。",
            "先带回钛块。有精炼油就用留油方案，已有两种材料就选只合成。",
            "先小塔，再造大塔和运输船。两颗星球要分别设置供需。",
            "先紫糖，再补重氢做绿糖。研究站集中接入五色糖。",
            "先送帆取光，再发火箭。有临界光子可直接看白糖。",
            "光子制反物质，与五色糖合成白糖，再按需扩产。"};
        public static string Group(int k) {
            if(k>=0 && k<Groups.Length) return Groups[k];
            return k==80 ? "按需补产" : k==90 ? "专项与后期" : k==Entry.GeneratedGroup ? "我的定制" : k==Entry.LocalGroup ? "本地蓝图" : k==-1 ? "阶段推荐" : "我的收藏";
        }
        void ReadIndex(string root, HashSet<string> known) {
#if !PUBLIC_RELEASE
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("FactoryCompass.Catalog")) {
                if(file==null)return;
                using(var reader=new StreamReader(file,Encoding.UTF8)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        if(string.IsNullOrWhiteSpace(line))continue;
                        var entry=Entry.Read(line);
                        if(!Path.GetFullPath(entry.Full).StartsWith(root,StringComparison.OrdinalIgnoreCase) || !File.Exists(entry.Full)){
                            ++Missing;
                            continue;
                        }
                        if(known.Add(entry.Rel))All.Add(entry);
                    }
                }
            }
#endif
        }
        public void Scan() {
            All.Clear();Folders.Clear();Missing=Unreadable=0;HasStages=false;
            string folder=GameConfig.blueprintFolder;
            if(string.IsNullOrWhiteSpace(folder))return;
            string root=Path.GetFullPath(folder).TrimEnd('\\','/')+Path.DirectorySeparatorChar;
            var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReadIndex(root,known);
            HasStages=All.Count>0;
            if(!Directory.Exists(root))return;
            var dirs=new Stack<string>(); dirs.Push(root);
            while(dirs.Count>0) {
                var d=dirs.Pop();
                try {
                    foreach(var s in Directory.GetDirectories(d))
                        if((File.GetAttributes(s)&FileAttributes.ReparsePoint)==0) dirs.Push(s);
                    foreach(var f in Directory.GetFiles(d,"*.txt").OrderBy(v=>v)) {
                        if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0) continue;
                        if(!string.Equals(Path.GetExtension(f),".txt",StringComparison.OrdinalIgnoreCase))continue;
                        string rel=f.Substring(root.Length).Replace('\\','/');
                        if(!known.Contains(rel)) {
                            var user=Entry.UserFile(rel);
                            if(user.Group==Entry.GeneratedGroup) {
                                try { user.Load(); user.Query+=" "+user.Note; } catch(Exception) { ++Unreadable; }
                            }else if(!HasStages && user.FirstFolder.Length>0){
                                int count;
                                Folders.TryGetValue(user.FirstFolder,out count);
                                Folders[user.FirstFolder]=count+1;
                            }
                            All.Add(user);
                        }
                    }
                } catch(IOException) { ++Unreadable; } catch(UnauthorizedAccessException) { ++Unreadable; }
            }
        }
        public List<Entry> Matches(int id) {
            return All.Where(e=>e.Product==id).OrderByDescending(e=>e.Recipes.Any(q=>{
                var r=LDB.recipes.Select(q.Key); return r!=null && r.Results!=null && r.Results.Contains(id);
            })).ThenBy(e=>e.Group).ToList();
        }
    }
}
