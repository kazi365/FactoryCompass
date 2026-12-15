using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
namespace FactoryCompass {
    public sealed partial class Assistant {
        sealed class Pattern {
            public Entry Source;
            public int Area,Machines,Direct,Stacked,Belts,Forks,Piles,Run,Pitch;
            public double Density;
            public List<int> Sequence=new List<int>();
        }
        List<Pattern> patterns=new List<Pattern>();
        int historyIndex,historySkipped;
        bool historyPending;
        readonly Dictionary<int,int> ranks=new Dictionary<int,int>();
        int PatternRank(int id){int k;return ranks.TryGetValue(id,out k)?k:10000+id;}
        void ReadPattern(Entry e){
            var file=new FileInfo(e.Full);
            if(!file.Exists||file.Length>33554432||(file.Attributes&FileAttributes.ReparsePoint)!=0){historySkipped++;return;}
            var bp=new BlueprintData();if(bp.LoadBlueprintData(e.Full)!=BlueprintDataIOError.OK||!bp.isValid){historySkipped++;return;}
            var p=new Pattern{Source=e,Area=bp.dragBoxSize_x*bp.dragBoxSize_y};
            var machines=bp.buildings.Where(x=>x!=null&&x.recipeId>0).ToList();
            p.Machines=machines.Count;p.Stacked=machines.Count(x=>x.localOffset_z>1);
            p.Direct=bp.buildings.Count(x=>x!=null&&Stock.Arms.Contains(x.itemId)&&x.inputObj!=null&&x.outputObj!=null&&x.inputObj.recipeId>0&&x.outputObj.recipeId>0);
            p.Belts=bp.buildings.Count(b=>b!=null&&Stock.Belts.Contains(b.itemId));
            p.Forks=bp.buildings.Count(b=>b!=null&&b.itemId==GameIds.Splitter);
            p.Piles=bp.buildings.Count(b=>b!=null&&b.itemId==GameIds.Piler);
            p.Density=p.Area/(double)Math.Max(1,p.Machines);
            var gaps=new List<int>();
            for(int axis=0;axis<2;axis++){
                foreach(var g in machines.GroupBy(b=>new{b.recipeId,z=(int)Math.Round(b.localOffset_z),row=(int)Math.Round(axis==0?b.localOffset_y:b.localOffset_x)})){
                    var line=g.Select(b=>axis==0?b.localOffset_x:b.localOffset_y).OrderBy(v=>v).ToList();
                    int run=1;
                    for(int i=1;i<line.Count;i++){
                        int gap=(int)Math.Round(line[i]-line[i-1]);
                        if(gap>=3&&gap<=10){gaps.Add(gap);run++;p.Run=Math.Max(run,p.Run);}else run=1;
                    }
                }
            }
            p.Pitch=gaps.GroupBy(x=>x).OrderByDescending(g=>g.Count()).Select(g=>g.Key).FirstOrDefault();
            var seen=new HashSet<int>();
            foreach(var b in machines.OrderBy(x=>x.localOffset_x).ThenBy(x=>x.localOffset_y)){
                var f=LDB.recipes.Select(b.recipeId);if(f==null||f.Results==null)continue;
                foreach(int id in f.Results)if(seen.Add(id))p.Sequence.Add(id);
            }
            patterns.Add(p);
        }
        void ReadHistory(){
            int count=catalog.All.Count;
            for(int i=0;historyIndex<count&&i<(page==Page.Calc?1:2);i++){
                try{ReadPattern(catalog.All[historyIndex]);}catch{historySkipped++;}
                historyIndex++;
            }
            if(historyIndex>=count){
                historyPending=false;BuildRanks();if(visible){if(page==Page.Calc&&lineUi.LikeHistory&&(!HasLayout||lineUi.Displayed.Pick.Changes.Count==0))Schedule();else Dirty();}
            }else if(historyIndex%40==0&&visible&&page==Page.Calc&&lineUi.Tab==PlanTab.Logistics)Dirty();
        }
        IEnumerable<Pattern> Similar(){
            return patterns.Where(p=>p.Sequence.Any(mallUi.Basket.ContainsKey))
                .OrderByDescending(p=>stars.Contains(p.Source.Key)).ThenByDescending(p=>p.Sequence.Count(mallUi.Basket.ContainsKey)).ThenBy(p=>p.Area/(double)Math.Max(1,p.Machines)).ThenByDescending(p=>p.Direct);
        }
        void BuildRanks(){
            ranks.Clear();var p=Similar().FirstOrDefault();if(p==null)return;
            for(int i=0;i<p.Sequence.Count;i++)ranks[p.Sequence[i]]=i;
        }
    }
}
