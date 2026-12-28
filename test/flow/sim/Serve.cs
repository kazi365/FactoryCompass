// Reading the game's tables takes longer than most scenes. One program reads them once and then runs scene after scene, each on a new planet.
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using System.Text.Json;
public static partial class Scene {
    /// <summary>One line of JSON per scene on the input: call, args, env and the file for its output. Answers READY once, and DONE with 0 or 1 after each scene.</summary>
    public static void Serve(string a,string b,string c){
        Load.Protos(Environment.GetEnvironmentVariable("SIM_DATA"));var answer=Console.Out;var given=new List<string>();
        answer.WriteLine("READY");answer.Flush();
        for(string line;(line=Console.In.ReadLine())!=null;){
            var ask=JsonDocument.Parse(line).RootElement;int code=0;
            foreach(var n in given)Environment.SetEnvironmentVariable(n,null);given.Clear();
            foreach(var p in ask.GetProperty("env").EnumerateObject()){Environment.SetEnvironmentVariable(p.Name,p.Value.GetString());given.Add(p.Name);}
            using(var log=new StreamWriter(ask.GetProperty("log").GetString(),true,new UTF8Encoding(false)){AutoFlush=true}){
                Console.SetOut(log);
                try{Fresh();var x=ask.GetProperty("args").EnumerateArray().Select(v=>v.GetString()).ToArray();Run(ask.GetProperty("call").GetString(),x[0],x[1],x[2]);}
                catch(Exception e){code=1;while(e.InnerException!=null)e=e.InnerException;log.WriteLine("FAILED "+e.GetType().Name+" "+e.Message);foreach(var s in (e.StackTrace??"").Split('\n').Take(16))log.WriteLine(s.TrimEnd());}
                finally{Console.SetOut(answer);}
            }
            answer.WriteLine("DONE "+code);answer.Flush();
        }
    }
    static void Run(string call,string a,string b,string c){
        switch(call){case "Stand":Stand(a,b,c);break;case "Plan":Plan(a,b,c);break;case "Shop":Shop(a,b,c);break;default:throw new ArgumentException("no scene "+call);}
    }
    // What a scene leaves behind outside its planet. The rest of the game's state hangs on the GameData that every World makes anew.
    static void Fresh(){Wide=1;Seam=-Math.PI;Crowd.Clear();Crowd.Ground=0;}
}
