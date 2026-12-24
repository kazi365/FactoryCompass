// Local test tool: checks what is read from the game's files against a table that was exported from the running game.
using System;using System.Collections;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using System.Reflection;using System.Text.Json;using UnityEngine;
public static partial class Scene {
    static string Show(object o){
        if(o==null)return "null";var t=o.GetType();if(o is string s)return "\""+s+"\"";if(t.IsPrimitive||t.IsEnum)return Convert.ToString(o,System.Globalization.CultureInfo.InvariantCulture);
        if(o is IEnumerable l){var all=l.Cast<object>().ToArray();return "["+string.Join(",",all.Take(8).Select(Show))+(all.Length>8?",…"+all.Length:"")+"]";}
        if(o is Vector2 a)return $"({a.x},{a.y})";if(o is Vector3 b)return $"({b.x},{b.y},{b.z})";if(o is Quaternion q)return $"({q.x},{q.y},{q.z},{q.w})";if(o is Pose p)return Show(p.position)+Show(p.rotation);return t.Name;
    }
    static bool Same(object a,object b){
        if(a==null||b==null)return a==b||(a??b) is Array z&&z.Length==0||(a??b) is string s&&s=="";
        if(a is string||a is bool||a.GetType().IsEnum)return a.Equals(b);
        if(a is Vector2 u)return ((Vector2)b-u).magnitude<2e-4;if(a is Vector3 v)return ((Vector3)b-v).magnitude<2e-4;if(a is Quaternion q)return Math.Abs(Quaternion.Dot(q,(Quaternion)b))>.99999f;if(a is Pose p)return Same(p.position,((Pose)b).position)&&Same(p.rotation,((Pose)b).rotation);
        if(a is Array x){var y=(Array)b;if(x.Length!=y.Length)return false;for(int i=0;i<x.Length;i++)if(!Same(x.GetValue(i),y.GetValue(i)))return false;return true;}
        if(a.GetType().IsPrimitive){double m=Convert.ToDouble(a),n=Convert.ToDouble(b);return Math.Abs(m-n)<=1e-5*Math.Max(1,Math.Max(Math.Abs(m),Math.Abs(n)));}
        return a.GetType().GetFields().All(f=>f.IsStatic||Same(f.GetValue(a),f.GetValue(b)));
    }
    public static void Tables(string a,string b,string c){
        var t=Stopwatch.StartNew();string d=Environment.GetEnvironmentVariable("SIM_DATA");Load.Protos(d);
        Console.WriteLine($"read in {t.ElapsedMilliseconds} ms: items {LDB.items.dataArray.Length}, recipes {LDB.recipes.dataArray.Length}, models {LDB.models.dataArray.Length}, themes {LDB.themes.dataArray.Length}, plants {LDB.veges.dataArray.Length}, enemies {LDB.enemies.dataArray.Length}");
        foreach(var o in Load.Odd.Take(12))Console.WriteLine("odd "+o);Console.WriteLine("odd in all "+Load.Odd.Count);
        void Check(string file,Func<int,object> own,JsonElement rows){
            long fields=0,bad=0;int n=0;var by=new Dictionary<string,(int n,string eg)>();
            foreach(var r in rows.EnumerateArray()){
                int id=r.TryGetProperty("modelIndex",out var x)||r.TryGetProperty("id",out x)?x.GetInt32():0;var o=own(id);if(o==null){Console.WriteLine(file+": no "+id);continue;}n++;
                foreach(var p in r.EnumerateObject()){
                    var f=o.GetType().GetField(p.Name);if(f==null||p.Name=="id"||p.Name=="name")continue;object v;try{v=Load.To(p.Value,f.FieldType);}catch{continue;}
                    fields++;var mine=f.GetValue(o);if(Same(v,mine))continue;bad++;by.TryGetValue(p.Name,out var e);by[p.Name]=(e.n+1,e.eg??id+": game "+Show(v)+", file "+Show(mine));
                }
            }
            Console.WriteLine($"{file}: {n} rows, {fields} values, {bad} differ");foreach(var e in by.OrderByDescending(e=>e.Value.n).Take(8))Console.WriteLine("   "+e.Key+" x"+e.Value.n+"  "+e.Value.eg);
        }
        Func<int,object> model=i=>LDB.models.modelArray[i]?.prefabDesc;
        foreach(var n in new[]{"Buildings","Models","Details","Production","Logistics","Power","Ports","Colliders","OtherColliders"})Check(n,model,Load.Json(d+"/"+n+".json"));
        Check("Belts",model,Load.Json(d+"/Belts.json").GetProperty("belts"));Check("Sorters",model,Load.Json(d+"/Sorters.json").GetProperty("sorters"));
        Check("Items",i=>LDB.items.Select(i),Load.Json(d+"/Items.json"));Check("Recipes",i=>LDB.recipes.Select(i),Load.Json(d+"/Recipes.json"));Check("Techs",i=>LDB.techs.Select(i),Load.Json(d+"/Techs.json"));Check("Veins",i=>LDB.veins.Select(i),Load.Json(d+"/Veins.json"));
    }
}
