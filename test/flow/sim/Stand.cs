// Where the sheets of an order may stand, by the game's own last check (Paste.cs). Writes place.json for the simulation and the page.
using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using System.Text.Json;using UnityEngine;
public static partial class Scene {
    static string Sum(IEnumerable<EBuildCondition> c)=>string.Join(", ",c.Where(x=>!Paste.Fine(x)).GroupBy(x=>x).OrderByDescending(g=>g.Count()).Select(g=>g.Key+" "+g.Count()));
    // the rows between two tropics, where every row has the same number of cells
    static IEnumerable<(int low,int high)> Bands(int low,int high){
        for(int a=low;a<=high;){int n=BlueprintUtils.GetLongitudeSegmentCount(a,200),b=a;while(b<high&&BlueprintUtils.GetLongitudeSegmentCount(b+1,200)==n)b++;yield return(a,b);a=b+1;}
    }
    class Spot { public string file{get;set;}public int row{get;set;}public int column{get;set;}public bool turned{get;set;} }
    // the pairs that stand in each other, most frequent kinds first
    static object[] Kinds(World w,Paste p)=>p.Pairs.GroupBy(q=>string.CompareOrdinal(Name(w.Bp[q.Key.a].item.ID),Name(w.Bp[q.Key.b].item.ID))<=0?(Name(w.Bp[q.Key.a].item.ID),Name(w.Bp[q.Key.b].item.ID)):(Name(w.Bp[q.Key.b].item.ID),Name(w.Bp[q.Key.a].item.ID)))
        .OrderByDescending(g=>g.Count()).Take(4).Select(g=>new object[]{g.Key.Item1,g.Key.Item2,g.Count(),Math.Round(g.Max(q=>q.Value)*1000,1)}).ToArray();
    static object Wrong(World w,Paste p,EBuildCondition[] got,int row,bool turned)=>new{row,turned,sum=(got??new EBuildCondition[0]).Where(x=>!Paste.Fine(x)).GroupBy(x=>x).OrderByDescending(g=>g.Count()).Select(g=>new object[]{g.Key.ToString(),g.Count()}),pairs=got==null?new object[0]:Kinds(w,p)};
    // One sheet on every row of its zone. South of the equator everything is mirrored: what stands upright on a row there stands turned on the northern one.
    class Tried {
        public string file,text;public int wide,high,parts;public List<int> rows=new(),good=new(),turned=new(),centre=new();public List<object> refused=new();public object bad;public int claimed;public List<object> over=new();public List<(int row,bool flip,int off)> free=new();
        public bool Allows(int row,bool flip,bool middle){if(middle?flip:row<0){row=-row-high+1;flip=!flip;}return (flip?turned:good).Contains(row);}
    }
    /// <summary>Every sheet of a folder on every row of the zone SIM_ROW to SIM_ROWTOP. Then a place for each, side by side, for the simulation.</summary>
    public static void Stand(string sheets,string b,string c){Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));Spots(sheets);}
    static Spot[] Spots(string sheets){
        var w=new World(200,78.4f/8f,4);var paste=new Paste(w);var t=Stopwatch.StartNew();int low=(int)Env("SIM_ROW",-80),top=(int)Env("SIM_ROWTOP",80);bool middle=low<0;var all=new List<Tried>();
        foreach(var f in Directory.GetFiles(sheets,"*.txt").OrderBy(f=>f,StringComparer.Ordinal)){
            var s=new Tried{file=Path.GetFileName(f),text=File.ReadAllText(f).Trim()};var bp=BlueprintData.CreateNew(s.text);s.wide=bp.dragBoxSize_x;s.high=bp.dragBoxSize_y;s.parts=bp.buildings.Length;all.Add(s);int least=int.MaxValue;
            foreach(var band in Bands(low,top)){
                int spare=band.high-band.low+1-s.high;if(spare<0)continue;
                // where the plan tells the player to put it: the middle, whichever way half a row is rounded, and the rows beside it
                int from=band.low+spare/2,to=band.low+(spare+1)/2;if(from==to&&spare>=2){from--;to++;}s.centre.AddRange(Enumerable.Range(from,to-from+1));
                for(int r=band.low;r<=band.low+spare;r++)foreach(bool flip in middle?new[]{false}:new[]{false,true}){ // around the equator a turned sheet is the mirror of another row
                    if(!flip)s.rows.Add(r);var got=paste.Look(s.text,r,flip);int wrong=got==null?int.MaxValue-1:got.Count(x=>!Paste.Fine(x)),off=Math.Abs(2*(r-band.low)-spare);
                    if(wrong==0){(flip?s.turned:s.good).Add(r);s.free.Add((r,flip,off));if(!middle)s.free.Add((-r-s.high+1,!flip,off));continue;}
                    if(r>=from&&r<=to)s.refused.Add(Wrong(w,paste,got,r,flip));
                    if(!flip&&wrong<least){least=wrong;s.bad=Wrong(w,paste,got,r,flip);}
                }
            }
            // the planner's own list for this sheet: whatever it allows, the game has to allow as well
            var own=Path.ChangeExtension(f,".rows");
            if(File.Exists(own)){
                var lines=File.ReadAllLines(own);if(lines[0]!=s.text[(s.text.LastIndexOf('"')+1)..])throw new Exception("rows of another sheet: "+s.file);
                foreach(var v in lines.Skip(1).Select(l=>l.Split(':'))){int r=int.Parse(v[0]);bool flip=v[1]=="180";s.claimed++;if(!s.Allows(r,flip,middle))s.over.Add(new{row=r,turned=flip});}
            }
            Console.WriteLine($"{s.file}: {s.good.Count} of {s.rows.Count} rows, {Runs(s.good)}"+(middle?"":$"; turned {Runs(s.turned)}")+$"; centre {Runs(s.centre)}{(s.refused.Count>0?" refused "+s.refused.Count+" times":" fine")}; planner allows {s.claimed}, wrongly {s.over.Count}");
        }
        // all of them on one planet, as near to the middle of their bands as they go together
        var used=new List<(int r,int c,int w,int h,Paste.Ground ground)>();var at=new Spot[all.Count];int looks=0;
        bool Fit(int i){
            if(i==all.Count)return true;var s=all[i];
            foreach(var (r,flip,_) in s.free.OrderBy(x=>x.off).ThenBy(x=>x.row<0).ThenBy(x=>x.flip)){
                int ring=BlueprintUtils.GetLongitudeSegmentCount(r,200)*5;var side=used.Where(u=>u.r<r+s.high&&r<u.r+u.h).ToList();
                int column=side.Count==0?10:side.Max(u=>u.c+u.w)+3;if(column+s.wide-(side.Count==0?column:side.Min(u=>u.c))>ring-3)continue;
                if(++looks>200)return false;if(paste.Look(s.text,r,flip,column)?.All(Paste.Fine)!=true)continue;
                var ground=paste.Last;if(used.Any(u=>!ground.Clears(u.ground)))continue;
                used.Add((r,column,s.wide,s.high,ground));at[i]=new Spot{file=s.file,row=r,column=column,turned=flip};if(Fit(i+1))return true;used.RemoveAt(i);
            }
            return false;
        }
        if(!Fit(0)){at=new Spot[0];Console.WriteLine("no place for all of them on one planet");}
        foreach(var x in at)Console.WriteLine($"{x.file} is simulated on row {x.row}{(x.turned?", turned":"")}");
        Save(Path.Combine(sheets,"place.json"),new{low,top,sheets=all.Select(s=>new{s.file,s.wide,s.high,s.parts,s.rows,s.good,turned=middle?null:s.turned,s.centre,s.refused,s.claimed,s.over,s.bad}),at,seconds=Math.Round(t.ElapsedMilliseconds/1000.0,1)});
        return at;
    }
    static string Runs(List<int> r){var o=new List<string>();for(int i=0;i<r.Count;){int j=i;while(j+1<r.Count&&r[j+1]==r[j]+1)j++;o.Add(i==j?r[i]+"":r[i]+" to "+r[j]);i=j+1;}return o.Count==0?"none":string.Join(", ",o);}
    /// <summary>The verdicts recorded in the game, part by part. Run it by hand after the game or this check has changed. The folder is the exported game data.</summary>
    public static void Known(string data,string b,string c){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));var w=new World(200,78.4f/8f,4);var paste=new Paste(w);
        var lines=File.ReadAllLines(data+"/Replay/White1000.csv");var head=lines[0].TrimStart('\uFEFF').Split(',');var cells=lines.Skip(1).Select(l=>l.Split(',')).ToArray();
        var sheet=File.ReadAllText(data+"/TestCases/blueprints/white-1000.txt").Trim();long all=0,same=0;
        foreach(var (name,row) in new[]{("R6",-76),("R7",-75),("R8",-77),("R9",-73),("R10",-79)}){
            var t=Stopwatch.StartNew();var got=paste.Look(sheet,row);int k=Array.IndexOf(head,name),good=0;var other=new Dictionary<string,int>();
            for(int i=0;i<got.Length;i++)if(cells[i][k]==got[i].ToString())good++;else{var s=w.Bp[i].item.ID+" game "+cells[i][k]+", here "+got[i];other.TryGetValue(s,out int q);other[s]=q+1;}
            all+=got.Length;same+=good;Console.WriteLine($"{name} row {row}: same as the game {good}/{got.Length} | {Sum(got)} | {t.ElapsedMilliseconds} ms");
            foreach(var o in other.OrderByDescending(o=>o.Value).Take(6))Console.WriteLine("     "+o.Value+" x "+o.Key);
        }
        Console.WriteLine($"in all {same}/{all}");
    }
    /// <summary>One sheet on the rows from:to, upright, or turned when the last argument is not empty.</summary>
    public static void Rows(string file,string rows,string turned){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));var w=new World(200,78.4f/8f,4);var paste=new Paste(w);var text=File.ReadAllText(file).Trim();var r=rows.Split(':').Select(int.Parse).ToArray();
        for(int row=r[0];row<=r[^1];row++){
            var t=Stopwatch.StartNew();var got=paste.Look(text,row,turned!="");if(got==null){Console.WriteLine($"row {row}: cannot be laid out");continue;}
            Console.WriteLine($"row {row}: {(got.All(Paste.Fine)?"all "+got.Length+" fine":Sum(got)+" of "+got.Length)} | {t.ElapsedMilliseconds} ms");
            foreach(var q in paste.Pairs.OrderBy(q=>q.Key).Take(12))Console.WriteLine($"     {q.Key.a} {Name(w.Bp[q.Key.a].item.ID)} and {q.Key.b} {Name(w.Bp[q.Key.b].item.ID)}, {q.Value*1000:0.0} mm deep");
        }
    }
}
