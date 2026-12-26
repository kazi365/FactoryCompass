using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FactoryCompass;
class SpecTests {
    static void Main(){
        var p=new PlanSpec{Goal=1,Tier=1,Shape=2,Mode=2,Feed=2,Choice="SD222",External=true,UsePlanet=true,Refill=true};
        p.Orders[2303]=1;p.Orders[2001]=1;p.Rates[2001]=6;p.Limits[2303]=50;p.Confirmed.Add(1201);p.Buy.Add(1101);
        string raw=p.Encode();if(PlanSpec.Parse(raw).Encode()!=raw)throw new Exception("settings");
        foreach(string bad in new[]{raw.Replace("2303=1","2303=-1"),raw.Replace("SD222","../"),raw.Replace("2001=6","2001=10001"),raw+"|abc","",new string('a',32769)}){
            try{PlanSpec.Parse(bad);}catch(InvalidDataException){continue;}throw new Exception("bad settings accepted");
        }
        if(PlanSpec.Hash(raw+"8") == PlanSpec.Hash(raw+"12"))throw new Exception("metadata collision");
        var shop=new PlanSpec{Choice="JB8",Mode=1,Feed=1,Refill=true};
        shop.Orders[2305]=1;
        shop.Machines[GameIds.AssemblerI]=GameIds.AssemblerIII;
        var manualShop=PlanSpec.Parse(shop.Encode());
        if(manualShop.Machines[GameIds.AssemblerI]!=GameIds.AssemblerIII||manualShop.Encode()!=shop.Encode())
            throw new Exception("shop family grade lost without belt or sorter override");
        shop.Machines.Clear();
        shop.Buy.Add(2304);shop.Recipes[1124]=33;
        var saved=PlanSpec.Parse(shop.Encode());
        if(saved.Factory||saved.Feed!=1||!saved.Buy.SetEquals(shop.Buy)||saved.Recipes[1124]!=33)
            throw new Exception("shop supply overrides");
        if(saved.ShopRecipes.Count!=0||saved.Encode()!=shop.Encode())throw new Exception("legacy shop recipe became pinned");
        shop.ShopRecipes[1113]=62;shop.ShopRecipes[1124]=35;shop.ShopRecipes[1003]=34;
        var pinned=PlanSpec.Parse(shop.Encode());
        if(!pinned.Encode().StartsWith("FC10|")||pinned.Encode()!=shop.Encode()||pinned.Recipes[1124]!=33||
            pinned.ShopRecipes[1124]!=35||pinned.ShopRecipes[1113]!=62||pinned.ShopRecipes[1003]!=34)
            throw new Exception("shop recipe roundtrip");
        foreach(string bad in new[]{shop.Encode().Replace("1124=35","1124=0"),shop.Encode().Replace("JB8","SB1")}){
            try{PlanSpec.Parse(bad);}catch(InvalidDataException){continue;}throw new Exception("bad shop recipe accepted");
        }
        shop.Ports[1101]=1;shop.Ports[1102]=2;shop.Ports[1103]=3;
        foreach(string key in new[]{"JB8","JD8","PB8","PD9","SB9","SD9"}){
            shop.Choice=key;
            string mixed=shop.Encode();
            var loaded=PlanSpec.Parse(mixed);
            if(!mixed.StartsWith("FC13|")||loaded.Encode()!=mixed||loaded.Ports.Count!=3||loaded.Ports[1103]!=3||
                loaded.ShopRecipes.Count!=shop.ShopRecipes.Count)throw new Exception("mixed shop configuration");
            foreach(string invalid in new[]{mixed.Replace("1101=1","1101=0"),mixed.Replace("1101=1","2305=1"),
                mixed.Replace("1102=2","1102=4"),mixed.Replace(key,"JB7"),mixed.Substring(0,mixed.LastIndexOf('|')+1)}){
                try{PlanSpec.Parse(invalid);}catch(InvalidDataException){continue;}
                throw new Exception("invalid shop inlet accepted");
            }
            shop.ShopRecipes.Clear();
        }
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".fcplan");
        try{
            PlanSpec.Save(path,raw);PlanSpec.Save(path,raw);
            bool refused=false;try{PlanSpec.Save(path,raw+"a");}catch(IOException){refused=true;}
            if(!refused||File.ReadAllText(path)!=raw)throw new Exception("original modified");
        }finally{if(File.Exists(path))File.Delete(path);}
        var factory=new PlanSpec{Factory=true,Spray=2,Grade=2,Variant=19,Height=3,Choice="SB16"};
        factory.Orders[6001]=1;factory.Rates[6001]=120;factory.Recipes[6001]=9;factory.Machines[6001]=2901;
        var line=factory.Encode();var copy=PlanSpec.Parse(line);
        if(!line.StartsWith("FC2|")||copy.Encode()!=line||copy.Rates[6001]!=120||copy.Grade!=2||copy.Height!=3)throw new Exception("FC2");
        factory.BeltTier=2;factory.ArmTier=4;
        var v3=PlanSpec.Parse(factory.Encode());
        if(!v3.Encode().StartsWith("FC3|")||v3.BeltTier!=2||v3.ArmTier!=4||v3.Machines[6001]!=2901)throw new Exception("FC3");
        for(int k=1;k<=3;k++){
            factory.Outlet=k;
            var v4=PlanSpec.Parse(factory.Encode());
            if(!v4.Encode().StartsWith("FC4|")||v4.Outlet!=k||v4.Encode()!=factory.Encode())throw new Exception("FC4");
        }
        for(int mode=0;mode<=3;mode++)for(int grid=0;grid<=3;grid++){
            factory.Grid=grid;factory.Routing=mode;factory.Outlet=0;
            var v5=PlanSpec.Parse(factory.Encode());
            if(v5.Grid!=grid||v5.Routing!=mode||v5.Outlet!=0||v5.Encode()!=factory.Encode())throw new Exception("FC5");
        }
        factory.Dock=2;factory.DockSide=1;factory.Cluster=true;factory.Reverse=true;factory.SiteWidth=60;factory.SiteHeight=54;factory.RowSpan=32;factory.Trade[1101]=2;
        var v6=PlanSpec.Parse(factory.Encode());
        if(!v6.Encode().StartsWith("FC6|")||v6.Dock!=2||v6.DockSide!=1||v6.Trade[1101]!=2||!v6.Cluster||!v6.Reverse||v6.SiteWidth!=60||v6.Encode()!=factory.Encode())throw new Exception("FC6");
        factory.SelfSpray=factory.Narrow=true;
        var v7=PlanSpec.Parse(factory.Encode());
        if(!v7.Encode().StartsWith("FC7|")||!v7.Narrow||!v7.SelfSpray||v7.Encode()!=factory.Encode()||v6.Narrow||v6.SelfSpray)throw new Exception("FC7");
        factory.DockStack=4;factory.DockWarper=true;factory.Fractionate=true;factory.LoopRecipe=58;
        var v8=PlanSpec.Parse(factory.Encode());
        if(!v8.Encode().StartsWith("FC8|")||v8.DockStack!=4||!v8.DockWarper||!v8.Fractionate||v8.LoopRecipe!=58||v8.Encode()!=factory.Encode())throw new Exception("FC8");
        factory.Rates[6001]=.125;
        factory.SprayRecipes=new HashSet<int>{7,12};factory.KeepOrder=true;factory.MixedBelts=true;
        var v9=PlanSpec.Parse(factory.Encode());
        if(v9.Rates[6001]!=.125||!v9.SprayRecipes.SetEquals(factory.SprayRecipes)||!v9.KeepOrder||!v9.MixedBelts||
           v9.Encode()!=factory.Encode())throw new Exception("FC9");
        bool refusedGrade=false;try{PlanSpec.Parse(line.Replace("|2|2|19|3|","|2|5|19|3|"));}catch(InvalidDataException){refusedGrade=true;}
        if(!refusedGrade)throw new Exception("invalid grade");
        var matrix=new PlanSpec{Factory=true,Matrix=true,Choice="JB7",Grid=3,DeliveryMetres=64};
        matrix.Orders[6001]=1;matrix.Rates[6001]=90;
        for(int mode=0;mode<=3;mode++){
            if(mode>0)matrix.Ports[1101]=mode;
            var encodedMatrix=matrix.Encode();var round=PlanSpec.Parse(encodedMatrix);
            if(!encodedMatrix.StartsWith("FC12|")||round.Encode()!=encodedMatrix||!round.Matrix||round.Grid!=3||
                round.DeliveryMetres!=64||round.Ports.Count!=matrix.Ports.Count)throw new Exception("FC12");
            foreach(string invalid in new[]{encodedMatrix+"|0",encodedMatrix.Replace("JB7","JB8"),encodedMatrix.Substring(0,encodedMatrix.Length-1)+"6"}){
                try{PlanSpec.Parse(invalid);}catch(InvalidDataException){continue;}
                throw new Exception("FC12 invalid option");
            }
        }
        // A plan made for one latitude names it in front of its usual text.
        foreach(var plain in new[]{shop,factory,matrix}){
            string body=plain.Encode();plain.Zone=2;
            string placed=plain.Encode();var back=PlanSpec.Parse(placed);plain.Zone=0;
            if(placed!="FC14|2|"+body||back.Zone!=2||back.Encode()!=placed||PlanSpec.Parse(body).Zone!=0||plain.Encode()!=body)
                throw new Exception("FC14");
            foreach(string invalid in new[]{"FC14|","FC14|2","FC14|0|"+body,"FC14|-1|"+body,"FC14|10|"+body,"FC14|x|"+body,"FC14|2|"+placed,"FC14|2||"+body}){
                try{PlanSpec.Parse(invalid);}catch(InvalidDataException){continue;}
                throw new Exception("FC14 accepted "+invalid.Substring(0,Math.Min(20,invalid.Length)));
            }
        }
        // The top bar names the range the player typed, not the band inside it that the plan is drawn for.
        foreach(var range in new[]{new[]{20,40},new[]{0,90},new[]{0,20},new[]{5,40}})
            if(SiteRange.Title(SiteRange.Code(range[0],range[1]),true,"29–40°")!=range[0]+"–"+range[1]+"°")throw new Exception("typed range "+range[0]);
        foreach(int place in new[]{0,1,2,100})if(SiteRange.Title(place,true,"29–47°")!="29–47°")throw new Exception("zone name "+place);
        if(SiteRange.Title(SiteRange.Code(10,14),false,"0–29°")!="0–29°")throw new Exception("range without room");
        // The same for a range of latitudes.
        foreach(var plain in new[]{shop,factory,matrix}){
            string body=plain.Encode();plain.Zone=SiteRange.Code(5,40);
            string placed=plain.Encode();var back=PlanSpec.Parse(placed);plain.Zone=0;
            if(placed!="FC15|5-40|"+body||back.Zone!=SiteRange.Code(5,40)||back.Encode()!=placed)throw new Exception("FC15");
            foreach(string invalid in new[]{"FC15|","FC15|5-40","FC15|40-5|"+body,"FC15|5-91|"+body,"FC15|5|"+body,"FC15|-5-40|"+body,"FC15|5-40|"+placed,"FC15|5-40|FC14|2|"+body,"FC14|2|"+placed}){
                try{PlanSpec.Parse(invalid);}catch(InvalidDataException){continue;}
                throw new Exception("FC15 accepted "+invalid.Substring(0,Math.Min(20,invalid.Length)));
            }
        }
        // New plans start closed, but a spec that does not say so never is.
        if(new PlanSpec().Closed||new[]{shop,factory,matrix}.Any(some=>PlanSpec.Parse(some.Encode()).Closed))throw new Exception("closed by default");
        // A line whose intermediates stay on its belts, alone or with a latitude.
        foreach(var plain in new[]{factory,matrix})foreach(int zone in new[]{0,2,SiteRange.Code(5,40)}){
            plain.Zone=zone;string body=plain.Encode();plain.Closed=true;
            string closed=plain.Encode();var back=PlanSpec.Parse(closed);plain.Closed=false;plain.Zone=0;
            if(closed!="FC16|"+body||!back.Closed||back.Zone!=zone||back.Encode()!=closed||PlanSpec.Parse(body).Closed)throw new Exception("FC16");
            foreach(string invalid in new[]{"FC16|","FC16|"+closed,"FC14|2|"+closed,"FC15|5-40|"+closed,"FC16|"+shop.Encode()}){
                try{PlanSpec.Parse(invalid);}catch(InvalidDataException){continue;}
                throw new Exception("FC16 accepted "+invalid.Substring(0,Math.Min(20,invalid.Length)));
            }
        }
        Console.WriteLine("Settings roundtrip, matrix mode, latitude, bounds, signature and non-overwrite checks OK");
    }
}
