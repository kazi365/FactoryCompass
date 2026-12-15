using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FactoryCompass {
    // Item IDs identify upgrade families. A model index always comes from
    // the live prototype table (or its read-only export in the offline tests).
    internal sealed class BlueprintUpgrade {
        internal static readonly int[][] Groups={
            new[]{GameIds.BeltI,GameIds.BeltII,GameIds.BeltIII},
            new[]{GameIds.SorterI,GameIds.SorterII,GameIds.SorterIII,GameIds.PileSorter},
            new[]{GameIds.AssemblerI,GameIds.AssemblerII,GameIds.AssemblerIII,GameIds.RecomposingAssembler},
            new[]{GameIds.ArcSmelter,GameIds.PlaneSmelter,GameIds.NegentropySmelter},
            new[]{GameIds.ChemicalPlant,GameIds.QuantumChemicalPlant},
            new[]{GameIds.MatrixLab,GameIds.SelfEvolutionLab}
        };
        readonly Func<int,int> model;
        readonly BlueprintData original;
        internal readonly Dictionary<int,int> Before;
        internal readonly int[] Targets=new int[Groups.Length]; // zero preserves mixed tiers
        internal BlueprintUpgrade(BlueprintData source,Func<int,int> modelIndex){
            if(source==null||source.buildings==null||source.buildings.Length==0)
                throw new InvalidDataException("没有可读取的建筑。");
            original=source;
            model=modelIndex;
            Before=source.buildings.Where(b=>b.itemId>0).GroupBy(b=>(int)b.itemId)
                .ToDictionary(g=>g.Key,g=>g.Count());
        }
        internal int Count(int group){
            return Groups[group].Where(Before.ContainsKey).Sum(id=>Before[id]);
        }
        internal void Choose(Func<int,bool> unlocked,Func<int,int> inventory){
            for(int group=0;group<Groups.Length;group++){
                int need=Count(group);
                Targets[group]=need==0?0:Groups[group].LastOrDefault(id=>
                    unlocked(id)&&model(id)>0&&(inventory==null||inventory(id)>=need));
            }
        }
        internal sealed class Preview {
            internal readonly Dictionary<int,int> After=new Dictionary<int,int>();
            internal readonly Dictionary<int,int> Changes=new Dictionary<int,int>();
            internal int Changed;
            internal int Missing(Func<int,int> have){
                return After.Sum(p=>Math.Max(0,p.Value-have(p.Key)));
            }
        }
        internal Preview Review(){
            var result=new Preview();
            for(int group=0;group<Groups.Length;group++){
                int target=Targets[group];
                if(target==0)continue;
                if(!Groups[group].Contains(target))throw new InvalidDataException("目标设备不属于同一类别。");
                foreach(int id in Groups[group])
                    if(id!=target&&Before.ContainsKey(id))result.Changes.Add(id,target);
            }
            foreach(var part in Before){
                int id,n;
                if(result.Changes.TryGetValue(part.Key,out id))result.Changed+=part.Value;
                else id=part.Key;
                result.After.TryGetValue(id,out n);
                result.After[id]=n+part.Value;
            }
            return result;
        }

        static BlueprintData Read(string text){
            var bp=new BlueprintData();
            if(bp.FromBase64String(text)!=BlueprintDataIOError.OK||!bp.isValid||bp.buildings==null)
                throw new InvalidDataException("游戏无法重新读取蓝图，已取消导出。");
            return bp;
        }
        static byte[] Content(BlueprintData bp){
            using(var buffer=new MemoryStream())
            using(var writer=new BinaryWriter(buffer)){
                bp.Export(writer);
                writer.Flush();
                return buffer.ToArray();
            }
        }
        internal string Encode(){
            var preview=Review();
            if(preview.Changed==0)throw new InvalidOperationException("没有需要替换的设备。");
            var models=new Dictionary<int,short>();
            foreach(int id in preview.Changes.Values.Distinct()){
                int value=model(id);
                if(value<=0||value>short.MaxValue)
                    throw new InvalidDataException("目标设备 "+id+" 缺少有效的原版模型。");
                models.Add(id,(short)value);
            }
            // Only edit a separate native round trip. Never change catalog or paste data.
            var draft=Read(original.ToBase64String());
            foreach(var b in draft.buildings){
                int next;
                if(!preview.Changes.TryGetValue(b.itemId,out next))continue;
                // In 0.10.35 BuildingParameters.CopyFromFactoryObject and
                // ApplyPrebuildParametersToEntity share the inserter filter and
                // parameters[0] span multiplier across all tiers (including 2014).
                // The prefab determines the new speed. Preserve the entire array.
                b.itemId=(short)next;
                b.modelIndex=models[next];
            }
            string text=draft.ToBase64String();
            var check=Read(text);
            if(check.buildings.Length!=original.buildings.Length)
                throw new InvalidDataException("蓝图建筑数有变化，已取消导出。");
            // Reverse just the expected ID/model pairs on the validation copy.
            // Compare the full native header and binary content, including
            // object links, sorter endpoints, recipes, filters, text and reforms.
            for(int i=0;i<check.buildings.Length;i++){
                var old=original.buildings[i];var b=check.buildings[i];
                int next;
                if(!preview.Changes.TryGetValue(old.itemId,out next))continue;
                if(b.itemId!=next||b.modelIndex!=models[next])
                    throw new InvalidDataException("设备与模型校验失败，已取消导出。");
                b.itemId=old.itemId;
                b.modelIndex=old.modelIndex;
            }
            if(check.headerStr!=original.headerStr||!Content(check).SequenceEqual(Content(original)))
                throw new InvalidDataException("蓝图信息或连接发生变化，已取消导出。");
            return text;
        }

        internal string SaveCopy(string sourceFile,string folder){
            string text=Encode();
            string stem=Path.GetFileNameWithoutExtension(sourceFile)+"_升级";
            for(int i=1;i<=10000;i++){
                string path=Path.Combine(folder,stem+(i==1?"":"_"+i)+".txt");
                FileStream output;
                try{output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);}
                catch(IOException){if(File.Exists(path)||Directory.Exists(path))continue;throw;}
                using(output)
                using(var writer=new StreamWriter(output,new UTF8Encoding(false)))writer.Write(text);
                return path;
            }
            throw new IOException("副本名称已用完，请整理蓝图库。");
        }
    }
}
