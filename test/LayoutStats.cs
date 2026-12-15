using FactoryCompass;
using System;
using System.IO;
using System.Linq;
using System.Globalization;

// Footprint statistics for the pages saved by Benchmark.ps1 -Blueprints.
// "outside" is the share of a page lying outside the bounding box of its
// production machines: side corridors, feed and exit belts, towers, power.
public static class LayoutStats {
    static string F(double v){return v.ToString("0.###",CultureInfo.InvariantCulture);}
    public static void Run(string folder,string dest){
        int pages=0,machines=0,parts=0,belts=0,raised=0;
        double area=0,block=0;
        using(var w=new StreamWriter(dest,false,new System.Text.UTF8Encoding(true))){
            w.WriteLine("page,W,H,area,parts,belts,raised,machines,blockW,blockH,outside,cellsPerMachine");
            foreach(var file in Directory.GetFiles(folder,"*.txt").OrderBy(x=>x,StringComparer.Ordinal)){
                var bp=new BlueprintData();
                string name=Path.GetFileNameWithoutExtension(file);
                if(bp.FromBase64String(File.ReadAllText(file))!=BlueprintDataIOError.OK)throw new InvalidDataException(name+": unreadable blueprint");
                var b=bp.buildings;var m=b.Where(x=>x.recipeId>0||x.itemId==GameIds.Fractionator).ToArray();
                int W=bp.dragBoxSize_x,H=bp.dragBoxSize_y;
                int lanes=b.Count(x=>Stock.Belts.Contains(x.itemId));
                int lifted=b.Count(x=>Stock.Belts.Contains(x.itemId)&&x.localOffset_z>.1f);
                double bw=0,bh=0;
                if(m.Length>0){
                    bw=m.Max(x=>x.localOffset_x)-m.Min(x=>x.localOffset_x)+3;
                    bh=m.Max(x=>x.localOffset_y)-m.Min(x=>x.localOffset_y)+3;
                }
                double outside=m.Length==0?0:1-bw*bh/(W*(double)H);
                w.WriteLine(string.Join(",",new object[]{name,W,H,W*H,b.Length,lanes,lifted,m.Length,F(bw),F(bh),F(outside),
                    m.Length==0?"":F(W*(double)H/m.Length)}));
                if(m.Length==0)continue;
                pages++;machines+=m.Length;parts+=b.Length;belts+=lanes;raised+=lifted;area+=W*(double)H;block+=bw*bh;
            }
        }
        if(pages==0)throw new InvalidOperationException("no production pages in "+folder);
        Console.WriteLine("pages {0}  machines {1}  area {2}  parts {3}",pages,machines,area,parts);
        Console.WriteLine("belts {0} ({1:P1} of parts), raised {2} ({3:P1} of belts)",belts,belts/(double)parts,raised,raised/(double)belts);
        Console.WriteLine("outside machine block {0:P1}, {1:0.0} cells and {2:0.0} belts per machine",1-block/area,area/machines,belts/(double)machines);
    }
}
