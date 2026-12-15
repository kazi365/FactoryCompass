// Test-only BepInEx plugin for an isolated copy of DSP. Create export.once
// next to DSPGAME.exe and path.txt pointing at that copy's Documents directory.
// Never shipped in any release. No save, no game creation, no network calls.
using System;
using System.IO;
using System.Globalization;
using System.Linq;
using BepInEx;
using UnityEngine;
[BepInPlugin("local.factorycompass.vanillafixture","FC test fixture","1.0.0")]
public class VanillaFixture : BaseUnityPlugin {
    string dir;
    bool armed;
    void Awake(){
        dir=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        if(!File.Exists(Path.Combine(dir,"export.once")))return;
        GameConfig.pathFilename=Path.Combine(dir,"path.txt");
        GameConfig.InitOverrideDocumentFolder();
        if(!Path.GetFullPath(GameConfig.gameDocumentFolder).StartsWith(Path.Combine(dir,"Documents")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return;
        File.Delete(Path.Combine(dir,"export.once"));
        armed=true;
        Application.runInBackground=true;
    }
    static int Kind(ERecipeType t){
        return Array.IndexOf(new[]{ERecipeType.Assemble,ERecipeType.Smelt,ERecipeType.Research,ERecipeType.Chemical,ERecipeType.Particle,ERecipeType.Refine},t);
    }
    static string Csv(int[] v){return string.Join(",",v.Select(x=>x.ToString()).ToArray());}
    void Update(){
        if(!armed||!VFPreload.done||!DSPGame.IsMenuDemo||!DSPGame.MenuDemoLoaded)return;
        armed=false;
        using(var w=new StreamWriter(Path.Combine(dir,"vanilla.tsv"))){
            w.WriteLine("V|"+GameConfig.gameVersion.ToFullString());
            foreach(var p in LDB.items.dataArray.Where(i=>i!=null)){
                w.WriteLine("I|{0}|{1}|{2}|{3}",p.ID,p.name,p.StackSize,p.ModelIndex);
                var d=p.prefabDesc;
                if(d==null||!d.isAssembler&&!d.isLab)continue;
                int k=Kind(d.isLab?ERecipeType.Research:d.assemblerRecipeType);
                if(k>=0)w.WriteLine(string.Format(CultureInfo.InvariantCulture,"M|{0}|{1}|{2}|{3}",k,p.ID,
                    (d.isLab?d.labAssembleSpeed:d.assemblerSpeed)/10000.0,d.workEnergyPerTick*60.0/1000000));
            }
            foreach(var r in LDB.recipes.dataArray.Where(x=>x!=null&&Kind(x.Type)>=0).OrderBy(x=>x.ID))
                w.WriteLine("R|"+Kind(r.Type)+"|"+r.ID+"|"+r.TimeSpend+"|"+Csv(r.Items)+"|"+Csv(r.ItemCounts)+"|"+Csv(r.Results)+"|"+Csv(r.ResultCounts)+"|"+(r.productive?1:0));
        }
        DSPGame.ExitProgram();
    }
}
