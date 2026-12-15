// Test-only component. Install only in the isolated preflight sandbox.
// An explicit power.once ticket requests a read-only prototype dump at the menu.
using System;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEngine;
using BepInEx;

[BepInPlugin("local.factorycompass.powerfixture","FactoryCompass power fixture","1.0.0")]
public sealed class ExportPower : BaseUnityPlugin {
    string dir;
    bool armed;
    void Awake(){
        dir=Paths.GameRootPath;
        if(!File.Exists(Path.Combine(dir,"power.once")))return;
        GameConfig.pathFilename=Path.Combine(dir,"path.txt");
        GameConfig.InitOverrideDocumentFolder();
        if(!Path.GetFullPath(GameConfig.gameDocumentFolder).StartsWith(Path.Combine(dir,"Documents")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return;
        File.Delete(Path.Combine(dir,"power.once"));
        armed=true;
        Application.runInBackground=true;
    }
    static string N(float v){return v.ToString("R",CultureInfo.InvariantCulture);}
    static string V(Vector3 v){return N(v.x)+","+N(v.y)+","+N(v.z);}
    static string P(Pose[] poses){
        return poses==null?"":string.Join(";",poses.Select(p=>V(p.position)+","+N(p.rotation.eulerAngles.y)).ToArray());
    }
    void Update(){
        if(!armed||!VFPreload.done||!DSPGame.MenuDemoLoaded||!DSPGame.IsMenuDemo)return;
        armed=false;
        using(var w=new StreamWriter(Path.Combine(dir,"power-prototypes.tsv"))){
            w.WriteLine("V|"+GameConfig.gameVersion.ToFullString());
            foreach(var i in LDB.items.dataArray.Where(i=>i!=null).OrderBy(i=>i.ID)){
                var d=i.prefabDesc;
                if(i.HeatValue>0||i.CatalystType>0)w.WriteLine("F|{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    i.ID,i.name,i.HeatValue,i.FuelType,i.CatalystType,i.Productive,i.ID<ItemProto.catalystAbilityById.Length?N(ItemProto.catalystAbilityById[i.ID]):"-");
                if(d==null||!d.isPowerGen&&!d.isPowerNode&&!d.isInserter&&!d.isAssembler&&!d.isLab)continue;
                w.WriteLine("G|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14}|{15}|{16}|{17}",
                    i.ID,i.name,i.ModelIndex,d.genEnergyPerTick,d.useFuelPerTick,d.fuelMask,d.powerCatalystId,d.powerProductId,
                    d.powerProductHeat,N(d.roughRadius),V(d.buildCollider.pos),V(d.buildCollider.ext),N(d.powerConnectDistance),
                    N(d.powerCoverRadius),P(d.slotPoses),P(d.portPoses),string.Join(";",(d.buildColliders??new ColliderData[0]).Select(c=>V(c.pos)+","+V(c.ext)).ToArray()),d.inserterSTT);
            }
        }
        DSPGame.ExitProgram();
    }
}
