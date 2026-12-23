using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
namespace FactoryCompass {
    public sealed partial class ChainSheets {
        internal void RestoreMatrixFlag() {
            if(!Single || Layouts.Pages.Count!=1 || IntegratedMall || Modular)
                throw new InvalidDataException("矩阵配置与原始分页不符");
            IsMatrix=true;
        }
    }
    public sealed partial class Assistant {
        static string Numbers(IEnumerable<int> ids){return string.Join(",",ids.Select(n=>n.ToString()).ToArray());}
        static int[] ReadIds(string list){
            if(list=="")return new int[0];
            int[] ids=list.Split(',').Select(int.Parse).ToArray();
            if(ids.Length>400||ids.Any(id=>id<=0||id>65535||LDB.items.Select(id)==null))throw new InvalidDataException("图中物品不存在");
            return ids;
        }
        static string PageList(ChainSheets set,bool old=false){
            bool extra=!old&&set.Layouts.Strips.Any(t=>t.InputRates.Count>0);
            bool quantities=extra&&set.IntegratedMall&&set.Layouts.Strips.All(t=>t.InletQuantities.Count==t.Feeds.Length);
            var rows=new List<string>{(quantities?"3|":extra?"2|":"1|")+set.Couriers+"|"+Numbers(set.Dispatch.OrderBy(n=>n))};
            if(set.Modular)rows[0]=(set.BeltCopies?"5|0||":"4|0||")+string.Join(",",set.ExternalRates.OrderBy(p=>p.Key).Select(p=>
                p.Key+"="+p.Value.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).ToArray());
            if(set.Grouped || set.Modular && set.ReducedPages)rows[0]=(set.BeltCopies?"7":"6")+rows[0].Substring(1)+(set.BeltCopies?"":"|"+set.EncodeWires());
            for(int i=0;i<set.Layouts.Pages.Count;i++){
                var row=set.Layouts.Strips[i];
                rows.Add(set.Level[i]+"|"+row.Form+"|"+Numbers(row.Feeds)+"|"+
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(set.Flights[i]))+(extra?"|"+string.Join(",",row.Feeds.Select(id=>PlantBalance.At(row.InputRates,id).ToString("R",System.Globalization.CultureInfo.InvariantCulture)).ToArray()):"")+
                    (quantities?"|"+string.Join(",",row.InletQuantities.Select(v=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).ToArray()):""));
            }
            return string.Join("\n",rows.ToArray());
        }
        void ReadOriginal(Entry e){
            string path=ConfigOf(e);string index=path+".pages";
            if(!HasSpec(e)||!File.Exists(index)||new FileInfo(path).Length>32768||new FileInfo(index).Length>1048576)
                throw new InvalidDataException("缺少原始分页配置，可以改用「整套重新规划」");
            string spec=File.ReadAllText(path);
            var p=PlanSpec.Parse(spec);
            var rows=File.ReadAllLines(index);
            if(rows.Length<2||rows.Length>LayoutLimits.Pages+1||p.Choice.Length!=rows.Length+1)throw new InvalidDataException("分页记录不完整");
            var header=rows[0].Split('|');int bots;
            bool grouped=header[0]=="6"||header[0]=="7";
            bool belts=header[0]=="5"||header[0]=="7";
            bool modules=grouped||belts||header[0]=="4";
            if(header.Length!=(header[0]=="6"?5:modules?4:3)||!modules&&header[0]!="1"&&header[0]!="2"&&header[0]!="3"||!int.TryParse(header[1],out bots)||bots<0||bots>100000)
                throw new InvalidDataException("配送记录无效");
            var set=new ChainSheets(World.ReadFacilities()){Variant=p.Variant,Bots=p.Choice[1]=='D',Balanced=p.Choice[0]=='P',Joined=p.Choice[0]!='S',Couriers=bots};
            set.Dispatch.UnionWith(ReadIds(header[2]));
            if(modules){
                if(!p.Factory||p.Choice.Skip(2).Any(c=>c!='7'))throw new InvalidDataException("产线分页记录无效");
                set.Grouped=grouped;
                foreach(var field in header[3].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)){
                    var pair=field.Split('=');
                    if(pair.Length!=2)throw new InvalidDataException("外接需求无效");
                    double rate=double.Parse(pair[1],System.Globalization.CultureInfo.InvariantCulture);
                    if(!(rate>0&&rate<1e12))throw new InvalidDataException("外接需求超出范围");
                    set.ExternalRates.Add(ReadIds(pair[0]).Single(),rate);
                }
            }
            string folder=Path.GetDirectoryName(path);
            var files=Directory.GetFiles(folder,"*.txt").ToLookup(v=>Path.GetFileName(v).Split(' ')[0]);
            for(int i=1;i<rows.Length;i++){
                var row=rows[i].Split('|');
                var matches=files[i.ToString("00")].ToList();
                if(row.Length!=(header[0]=="3"?6:header[0]=="2"||modules?5:4)||matches.Count!=1||new FileInfo(matches[0]).Length>33554432||
                   (File.GetAttributes(matches[0])&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("请核对第 "+i+" 张的文件名和内容");
                var bp=new BlueprintData();
                if(bp.LoadBlueprintData(matches[0])!=BlueprintDataIOError.OK)throw new InvalidDataException("第 "+i+" 张读取失败");
                if(!p.Factory&&rows.Length==2&&set.Joined&&(bp.shortDesc??"").StartsWith("一体超市 "))
                    set.IntegratedMall=true;
                var info=new StripInfo{Form=int.Parse(row[1]),Ore=set.Joined,Delivery=set.Bots,Feeds=ReadIds(row[2]),Orders=new List<Request>()};
                if(row.Length==6){
                    foreach(string text in row[5].Split(',')){
                        double amount=double.Parse(text,System.Globalization.CultureInfo.InvariantCulture);
                        if(!(amount>0&&amount<1e12))throw new InvalidDataException("进料用量无效");
                        info.InletQuantities.Add(amount);
                    }
                    if(info.InletQuantities.Count!=info.Feeds.Length)throw new InvalidDataException("进料种类与用量不匹配");
                }
                if(row.Length>=5&&info.Feeds.Length>0){
                    var rates=row[4].Split(',');
                    if(rates.Length!=info.Feeds.Length)throw new InvalidDataException("入口清单已改变");
                    for(int j=0;j<rates.Length;j++){
                        double v=double.Parse(rates[j],System.Globalization.CultureInfo.InvariantCulture);
                        if(!(v>=0&&v<1e12))throw new InvalidDataException("进料量超出范围");
                        info.InputRates[info.Feeds[j]]=v;
                    }
                }
                if(p.Fractionate||bp.buildings.Any(b=>b.itemId==GameIds.Fractionator)){
                    set.IsFractionator=true;
                    int fracs=bp.buildings.Count(b=>b.itemId==GameIds.Fractionator);
                    if(fracs>0){
                        var req=new Request(GameIds.Deuterium,115,0,new[]{GameIds.Hydrogen},new[]{1},GameIds.Fractionator);
                        info.Orders.Add(req);
                        set.Units[GameIds.Deuterium]=Enumerable.Repeat(req,fracs).ToList();
                    }
                }else{
                    var exports=belts?new HashSet<int>(p.Orders.Keys):modules?ChainSheets.ModuleOutputs(bp):null;
                    foreach(var b in FinalMachines(bp)){
                        var f=LDB.recipes.Select(b.recipeId);
                        if(f==null||f.Results.Length<1||f.Results.Length>2)throw new InvalidDataException("配方有变化，请用「整套重新规划」");
                        if(set.IntegratedMall){
                            int product=f.Results.FirstOrDefault(p.Orders.ContainsKey);
                            if(product>0)info.Orders.Add(new Request(product,f.ID,ProductionKind((int)f.Type),f.Items,f.ItemCounts,b.itemId));
                            continue;
                        }
                        if(modules){
                            int product=f.Results.FirstOrDefault(id=>p.Recipes.ContainsKey(id)&&p.Recipes[id]==f.ID);
                            if(product==0)product=f.Results.Contains(bp.icon0)?bp.icon0:f.Results[0];
                            var request=new Request(product,f.ID,ProductionKind((int)f.Type),f.Items,f.ItemCounts,b.itemId);
                            List<Request> units;
                            if(!set.Units.TryGetValue(product,out units))set.Units[product]=units=new List<Request>();
                            units.Add(request);
                            if(exports.Contains(product))info.Orders.Add(request);
                            continue;
                        }
                        if(info.Form==7&&!f.Results.Contains(bp.icon0))continue;
                        info.Orders.Add(new Request(f.Results.Contains(bp.icon0)?bp.icon0:f.Results[0],f.ID,ProductionKind((int)f.Type),f.Items,f.ItemCounts,b.itemId));
                    }
                    if(p.LoopRecipe>0){
                        set.LoopRecipe=p.LoopRecipe;
                        if(info.Orders.Count>0)set.Units[bp.icon0]=new List<Request>(info.Orders);
                    }
                }
                if(set.IntegratedMall&&info.Form!=7){
                    set.Docks=bp.buildings.Count(b=>Layout.Tower(b.itemId));
                    set.TowerIn=set.Docks>0;
                    info.Ore=info.Feeds.All(ShopPlanner.Raw);
                }
                if(info.Form==7){
                    set.Routing=p.Routing;
                    set.Docks+=bp.buildings.Count(b=>Layout.Tower(b.itemId));
                    if(belts){
                        if(set.Docks>0||!p.Orders.ContainsKey(bp.icon0)||info.Orders.Count==0)
                            throw new InvalidDataException("并行页与成品清单不符");
                    }else if(modules){
                        ChainSheets.ValidateModule(bp);
                        set.TowerIn=set.TowerOut=true;
                    }else set.RestorePorts(bp);
                    if(set.IntegratedMall)set.Discharge.Clear();
                }
                set.Flights.Add(Encoding.UTF8.GetString(Convert.FromBase64String(row[3])));
                set.Level.Add(int.Parse(row[0]));set.Layouts.Pages.Add(CheckCopy(bp));set.Layouts.Strips.Add(info);set.Layouts.Delivery.Add(set.Bots);
            }
            foreach(var g in set.Layouts.Pages.SelectMany(b=>b.buildings).GroupBy(b=>(int)b.itemId))set.Layouts.Bill[g.Key]=g.Count();
            if(header[0]=="6")set.RestoreWires(header[4]);
            if(bots!=0)set.Layouts.Bill[GameIds.LogisticsBot]=bots;
            if(p.Matrix)set.RestoreMatrixFlag();
            string key=Revision(set,spec);
            if(!Path.GetFileName(folder).EndsWith(" "+key,StringComparison.Ordinal)||set.Key!=p.Choice)throw new InvalidDataException("原图或说明有修改，请用「整套重新规划」");
            job=new Job{Spec=spec,Key=key,World=Location(),Inventory=InventoryFor(set),Pages=set,Session=SessionRef()};
            LoadProgress();ResumeJob();
            if(set.IntegratedMall){Alert("已打开保存的一体超市。");return;}
            Alert("保留保存时的原图和运输建议。已标记 "+marked.Count+" / "+set.Layouts.Pages.Count+" 张。");
        }
    }
}
