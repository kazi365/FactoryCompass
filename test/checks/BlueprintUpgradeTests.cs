using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FactoryCompass;

public static partial class ChainTests {
    static BlueprintData DecodeUpgrade(string encoded){
        var result=new BlueprintData();
        A(result.FromBase64String(encoded)==BlueprintDataIOError.OK&&result.isValid,"native import after substitution");
        return result;
    }

    static void CompareUpgrade(BlueprintData source,BlueprintData result,Stock s,BlueprintUpgrade.Preview plan){
        A(source.headerStr==result.headerStr&&source.buildings.Length==result.buildings.Length,"blueprint metadata");
        int changed=0;
        foreach(var old in source.buildings){
            var b=result.buildings[old.index];
            A(!ReferenceEquals(b,old),"shared instance");
            int id;
            if(plan.Changes.TryGetValue(old.itemId,out id)){
                changed++;
                A(b.itemId==id&&b.modelIndex==s.Model(id),"prototype and model pair");
            }else A(b.itemId==old.itemId&&b.modelIndex==old.modelIndex,"unselected device changed");
            A(b.areaIndex==old.areaIndex&&b.index==old.index&&
                b.localOffset_x==old.localOffset_x&&b.localOffset_y==old.localOffset_y&&b.localOffset_z==old.localOffset_z&&
                b.localOffset_x2==old.localOffset_x2&&b.localOffset_y2==old.localOffset_y2&&b.localOffset_z2==old.localOffset_z2&&
                b.yaw==old.yaw&&b.pitch==old.pitch&&b.tilt==old.tilt&&
                b.yaw2==old.yaw2&&b.pitch2==old.pitch2&&b.tilt2==old.tilt2,"geometry");
            A(b.inputFromSlot==old.inputFromSlot&&b.inputToSlot==old.inputToSlot&&
                b.outputFromSlot==old.outputFromSlot&&b.outputToSlot==old.outputToSlot&&
                b.inputOffset==old.inputOffset&&b.outputOffset==old.outputOffset,"slots and offsets");
            A(b.inputObj==(old.inputObj==null?null:result.buildings[old.inputObj.index])&&
                b.outputObj==(old.outputObj==null?null:result.buildings[old.outputObj.index]),"object links");
            A(b.recipeId==old.recipeId&&b.filterId==old.filterId&&b.content==old.content&&
                (b.parameters??new int[0]).SequenceEqual(old.parameters??new int[0]),"recipe, filter, extra content and parameters");
        }
        A(changed==plan.Changed&&changed>0,"preview count");
        var bill=result.buildings.GroupBy(b=>(int)b.itemId).ToDictionary(g=>g.Key,g=>g.Count());
        A(bill.Count==plan.After.Count&&bill.All(p=>plan.After[p.Key]==p.Value),"inventory preview");
    }

    // A serialization fixture, not an installation sample. The actual two
    // geometry-checked pages below come from working production line exports.
    static BlueprintData UpgradeFixture(Stock s){
        var ids=BlueprintUpgrade.Groups.SelectMany(x=>x).Concat(new[]{GameIds.SmallStorage,GameIds.ILS}).ToArray();
        var page=new BlueprintData{time=new DateTime(2026,1,3),gameVersion=s.Version,
            shortDesc="升级 / 保留",desc="测试说明\n保留设备连接和参数",author="FactoryCompass",
            customVersion="1",externalFields="",layout=(EIconLayout)10,icon0=1301,
            dragBoxSize_x=100,dragBoxSize_y=4,cursorTargetArea=0,primaryAreaIdx=0,
            areas=new[]{new BlueprintArea{index=0,parentIndex=-1,areaSegments=200,width=100,height=4}},
            buildings=ids.Select((id,i)=>new BlueprintBuilding{
                index=i,itemId=(short)id,modelIndex=(short)s.Model(id),localOffset_x=i*4,localOffset_y=2,
                localOffset_x2=i*4,localOffset_y2=3,yaw=90,yaw2=90,
                recipeId=BlueprintUpgrade.Groups[2].Contains(id)?5:0,
                parameters=new[]{1},content=""}).ToArray()};
        var parts=page.buildings;
        foreach(var arm in parts.Where(b=>Stock.Arms.Contains(b.itemId))){
            arm.filterId=1101;arm.inputObj=parts[0];arm.outputObj=parts[7];
            arm.tempInputObjIdx=0;arm.tempOutputObjIdx=7;
            arm.parameters=new[]{arm.itemId-2010};
        }
        parts.First(b=>b.itemId==2011).parameters=new int[0];
        var box=parts.Single(b=>b.itemId==GameIds.SmallStorage);
        box.parameters=new[]{28,9,1101};
        var tower=parts.Single(b=>b.itemId==GameIds.ILS);
        tower.parameters=new int[2048];tower.parameters[0]=1101;tower.parameters[320]=1000000;
        return DecodeUpgrade(page.ToBase64String());
    }

    static void UpgradeTiersAndExport(Stock s,string scratch){
        var page=UpgradeFixture(s);
        var tool=new BlueprintUpgrade(page,s.Model);
        // Verified against the vanilla export. Never infer ModelIndex from item arithmetic.
        A(BlueprintUpgrade.Groups.SelectMany(g=>g).Select(s.Model).SequenceEqual(
            new[]{35,36,37,41,42,43,483,65,66,67,456,62,194,457,64,376,70,455}),"vanilla model table");
        string original=page.ToBase64String();
        A(tool.Review().Changed==0,"unchanged preview");
        bool rejected=false;
        try{tool.Encode();}catch(InvalidOperationException){rejected=true;}
        A(rejected,"unchanged export accepted");
        for(int i=0;i<BlueprintUpgrade.Groups.Length;i++){
            foreach(int id in BlueprintUpgrade.Groups[i]){
                tool.Targets[i]=id;
                var preview=tool.Review();
                A(preview.Changed==tool.Count(i)-1&&preview.After[id]==tool.Count(i),"category changed alone");
                CompareUpgrade(page,DecodeUpgrade(tool.Encode()),s,preview);
            }
            tool.Targets[i]=0;
        }
        tool.Choose(id=>id!=2014&&id!=2003,null);
        A(tool.Targets.SequenceEqual(new[]{2002,2013,2318,2319,2317,2902}),"highest unlocked");
        tool.Choose(id=>true,id=>id==2013?4:id==2014?3:id==2001?3:0);
        A(tool.Targets.SequenceEqual(new[]{2001,2013,0,0,0,0}),"whole-group inventory");
        Eq(3,tool.Review().Missing(id=>id==2013?1:100));
        tool.Choose(id=>true,null);
        A(tool.Targets.SequenceEqual(new[]{2003,2014,2318,2319,2317,2902}),"highest tiers");
        CompareUpgrade(page,DecodeUpgrade(tool.Encode()),s,tool.Review());
        A(original==page.ToBase64String(),"source mutated");
        string path=Path.Combine(scratch,"local.txt");
        File.WriteAllText(path,original);
        string existing=Path.Combine(scratch,"local_升级.txt");
        File.WriteAllText(existing,"preserve existing copy");
        string first=tool.SaveCopy(path,scratch),second=tool.SaveCopy(path,scratch);
        A(first!=second&&File.ReadAllText(path)==original&&File.ReadAllText(first)==File.ReadAllText(second),"exclusive new files");
        A(File.ReadAllText(existing)=="preserve existing copy","overwrote existing copy");
        CompareUpgrade(page,DecodeUpgrade(File.ReadAllText(first)),s,tool.Review());
        var unavailable=new BlueprintUpgrade(page,id=>0);
        unavailable.Targets[0]=2001;
        try{unavailable.Encode();A(false,"missing model accepted");}catch(InvalidDataException){}
        tool.Targets[0]=2011;
        try{tool.Encode();A(false,"cross-family accepted");}catch(InvalidDataException){}
        Console.WriteLine("PASS 6 equipment families, 18 model pairs, sorter 2014, full payload, unlocks, inventory, collision-safe exports");
    }

    static BlueprintData OriginalUpgradePage(Planner planner,Stock basic,bool up){
        var s=basic.Fresh();
        if(up){
            s.BeltTier=1;s.ArmTier=3;s.Routing=3;
            s.MachineIds=new Dictionary<int,int>{{1201,2304},{1101,2302}};
            return RoundTrip(ChainSheets.One(Build(planner,s,Basket(1201),600),s).Layouts.Pages.Single());
        }
        s.BeltTier=3;s.ArmTier=4;s.Tier=2;s.RowSpan=12;
        return RoundTrip(ChainSheets.One(Build(planner,s,Basket(1301),900,null,planner.Get(1301).In),s).Layouts.Pages.Single());
    }

    public static void BlueprintUpgradeChecks(string fixture,string samples,string folder,string scratch){
        Stock basic;var planner=Vanilla(fixture,out basic);
        UpgradeTiersAndExport(basic,scratch);
        foreach(bool up in new[]{true,false}){
            string name=up?"stack-1201-600":"geometry-1301-900";
            string input=Path.Combine(samples,name+".txt");
            string text=samples!=""?File.ReadAllText(input):OriginalUpgradePage(planner,basic,up).ToBase64String();
            var source=DecodeUpgrade(text);
            var tool=new BlueprintUpgrade(source,basic.Model);
            for(int i=0;i<tool.Targets.Length;i++)tool.Targets[i]=up?BlueprintUpgrade.Groups[i].Last():BlueprintUpgrade.Groups[i].First();
            var preview=tool.Review();
            string output=tool.Encode();
            var result=DecodeUpgrade(output);
            CompareUpgrade(source,result,basic,preview);
            A(source.buildings.Any(b=>b.itemId==(up?2013:2014))&&result.buildings.Any(b=>b.itemId==(up?2014:2011)),"sorter conversion");
            Layout.ValidatePowerClearance(RoundTrip(result));
            if(folder!=""){
                Directory.CreateDirectory(folder);
                string dest=Path.Combine(folder,(up?"upgrade-":"downgrade-")+name+".txt");
                if(File.Exists(dest))A(File.ReadAllText(dest)==output,"refusing to overwrite existing export");
                else using(var file=new FileStream(dest,FileMode.CreateNew,FileAccess.Write))
                     using(var writer=new StreamWriter(file))writer.Write(output);
            }
            if(samples!="")A(File.ReadAllText(input)==text,"overwrote input");
            Console.WriteLine("PASS {0} {1} changed={2}/{3}",up?"upgrade":"downgrade",name,preview.Changed,result.buildings.Length);
        }
    }
}
