using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEngine;

namespace FactoryCompass {
    public sealed partial class Assistant {
        string testPath;
        static string SiteRoot;
        readonly List<string> messages=new List<string>();
        int siteWarnings;
        bool brokenLogger;
        void SiteInfo(string msg){messages.Add(msg);}
        void SiteWarning(string msg){
            siteWarnings++;messages.Add(msg);
            if(brokenLogger)throw new Exception("logger unavailable");
        }
        int frame,copy;
        int SiteFrame {get{return frame;}}
        int PasteCopy(PrebuildData data,ref int cursor){cursor++;return copy;}
        static bool injectSiteErrors;
        int siteErrors;
        void LogSiteEvent(Exception ex){siteErrors++;throw new Exception("logger unavailable",ex);}
        void ValidateLoaded(){
            EnsureSiteSession();
            while(!ScanBudget.Step(ref validatingSites,ScanBudget.Deadline())){}
        }
        void ReadSlot(string slot){
            AfterGameLoad(slot,true);ValidateLoaded();
        }
        void Reopen(string path){
            if(siteSession==null||!Here(siteSession))OpenSiteSession(path);
            while(!ScanBudget.Step(ref validatingSites,ScanBudget.Deadline())){}
        }
        void SaveSlotChecks(PlanetFactory f,Action<bool,string> check){
            StopWatchingBuild();
            File.Delete(testPath);
            string root=SiteRoot;
            Func<string,string> hash=PlanSpec.Hash;
            Func<string,string> slot=name=>ShopArchive.Slot(root,10,11,name,hash);
            Func<string,string> source=name=>ShopArchive.Source(root,10,11,name,hash);
            string a=slot("A"),b=slot("B"),auto=slot(GameSave.AutoSave0);
            Func<int,ShopSite> site=id=>{
                var e=f.entityPool[id];
                var s=new ShopSite{Planet=f.planet.id,Id=id,Products=pendingShelves};
                s.Members.Add(id,new SiteMember{Entity=id,Position=e.pos,Proto=e.protoId,Site=s});
                return s;
            };
            ShopArchive.Save(ShopArchive.Slot(root,10,22,"Other",hash),new[]{site(5)});
            ShopArchive.Save(ShopArchive.Slot(root,9,11,"Earlier",hash),new[]{site(5)});
            string world=hash(ShopArchive.Identity(10,11,""));
            File.WriteAllText(Path.Combine(root,world+".other.shops"),"unrelated file");
            File.WriteAllText(Path.Combine(root,world+".auto4.shops"),"not a game slot");
            ReadSlot("B");
            check(shops.Count==0&&!siteReadFailed&&messages.Last().Contains("source=empty"),
                "only numbered or named snapshots for the same world are eligible");
            ShopArchive.Save(a,new[]{site(3)});ShopArchive.Save(b,new[]{site(4)});
            File.SetLastWriteTimeUtc(a,DateTime.UtcNow.AddMinutes(-2));
            File.SetLastWriteTimeUtc(b,DateTime.UtcNow.AddMinutes(-3));
            check(source("B")==b&&source(GameSave.AutoSave0)==a,"own slot then newest matching creation time and seed");
            ReadSlot(GameSave.AutoSave0);
            check(shops.Count==1&&shops.ContainsKey(3)&&!File.Exists(auto),"fallback validated in memory only");
            File.Delete(b);ReadSlot("B");AfterGameSave("A",true);
            check(ShopArchive.Load(a).Single().Members.ContainsKey(3)&&!File.Exists(b),"save as A after B inherited A");

            // The embedded name deliberately remains A throughout this timeline.
            GameMain.data.gameName="A";
            ReadSlot("A");
            byte[] main=File.ReadAllBytes(a);
            AfterGameSave(GameSave.AutoSaveTmp,true);
            check(File.Exists(slot(GameSave.AutoSaveTmp))&&!File.Exists(auto)&&source("other")==a,
                "temporary autosave is staged, not eligible for fallback");
            AfterAutoSave(true);
            check(ShopArchive.Load(auto).Single().Members.ContainsKey(3)&&main.SequenceEqual(File.ReadAllBytes(a)),
                "A's autosave commits to slot zero and does not touch A");
            // Simulate constructing another shop after the autosave, then saving A.
            f.prebuildPool[2]=new PrebuildData{id=2,protoId=f.entityPool[4].protoId,pos=f.entityPool[4].pos};
            WatchPlacement(pendingShelves);frame++;f.NotifyPrebuildChange(2,1);f.OnBuildEntity(4,2);StopWatchingPaste();
            check(shops.Count==2&&main.SequenceEqual(File.ReadAllBytes(a)),"build events only change live records");
            AfterGameSave("A",true);
            check(ShopArchive.Load(a).Count==2&&ShopArchive.Load(auto).Count==1,"manual save captures later build");
            main=File.ReadAllBytes(a);
            byte[] savedAuto=File.ReadAllBytes(auto);
            ReadSlot(GameSave.AutoSave0);
            check(GameMain.gameName=="A"&&shops.Count==1&&shops.ContainsKey(3)&&
                messages.Any(m=>m.Contains("loaded saveName="+GameSave.AutoSave0))&&
                messages.Any(m=>m.Contains("restored saveName="+GameSave.AutoSave0+" source=exact")),
                "load argument wins despite stale embedded name, logged with actual slot");
            AfterGameLoad("A",false);
            check(shops.Count==1&&loadedSlot==GameSave.AutoSave0,"failed load leaves current session alone");
            f.OnDismantleObject(3);AfterGameSave("A",false);
            check(shops.Count==0&&main.SequenceEqual(File.ReadAllBytes(a))&&savedAuto.SequenceEqual(File.ReadAllBytes(auto)),
                "failed save and dismantle do not touch either snapshot");
            StopWatchingBuild();ReadSlot(GameSave.AutoSave0);
            check(shops.ContainsKey(3)&&main.SequenceEqual(File.ReadAllBytes(a)),"unsaved dismantle is rolled back after exit");
            var original=f.entityPool[3];f.entityPool[3].pos.x+=5;
            ReadSlot(GameSave.AutoSave0);
            check(shops.Count==0&&savedAuto.SequenceEqual(File.ReadAllBytes(auto))&&main.SequenceEqual(File.ReadAllBytes(a)),
                "load validation prunes only in memory");
            f.entityPool[3]=original;ReadSlot("A");
            f.OnKillObject(0,4);
            AfterGameSave(GameSave.LastExit,true);AfterGameSave(GameSave.AutoSaveErrored,true);
            check(ShopArchive.Load(slot(GameSave.LastExit)).Count==1&&ShopArchive.Load(slot(GameSave.AutoSaveErrored)).Count==1&&
                main.SequenceEqual(File.ReadAllBytes(a)),"exit and error saves keep separate snapshots");
            AfterGameSave("B",true);ReadSlot("B");
            check(shops.Count==1&&shops.ContainsKey(3),"save as B without changing A");
            f.OnDismantleObject(3);AfterGameSave("B",true);ReadSlot("B");
            check(shops.Count==0&&ShopArchive.Load(b).Count==0,"explicit empty snapshot overrides world fallback");

            string otherAuto=ShopArchive.Slot(root,10,22,GameSave.AutoSave1,hash);
            ShopArchive.Save(otherAuto,new[]{site(5)});
            AfterGameSave(GameSave.AutoSaveTmp,true);AfterAutoSave(true);
            check(ShopArchive.Load(auto).Count==0&&ShopArchive.Load(slot(GameSave.AutoSave1)).Count==1&&
                ShopArchive.Load(ShopArchive.Slot(root,10,22,GameSave.AutoSave2,hash)).Single().Id==5,
                "numbered autosaves rotate globally while world keys remain isolated");
            ReadSlot("A");
            for(int n=0;n<3;n++){AfterGameSave(GameSave.AutoSaveTmp,true);AfterAutoSave(true);}
            check(ShopArchive.Load(slot(GameSave.AutoSave3)).Count==0&&ShopArchive.Load(auto).Count==2&&
                !File.Exists(ShopArchive.Slot(root,10,22,GameSave.AutoSave3,hash)),"oldest autosave retired after four rotations");
            AfterGameSave(GameSave.AutoSaveTmp,true);AfterAutoSave(false);
            check(ShopArchive.Load(slot(GameSave.AutoSave3)).Count==0,"failed outer autosave does not rotate");
            int warnings=siteWarnings;
            // A regular file in place of the destination directory forces a real IO error.
            SiteRoot=a;brokenLogger=true;
            try{AfterGameSave("A",true);}finally{SiteRoot=root;brokenLogger=false;}
            check(siteWarnings==warnings+1&&main.SequenceEqual(File.ReadAllBytes(a))&&shops.Count==2,
                "save and logger failure cannot escape the postfix or change a game result");
            AfterGameSave("B",true);check(ShopArchive.Load(b).Count==2,"next successful save can write again");
            RecoveryChecks(f,site,check);
            var prior=GameMain.data;
            GameMain.data=(GameData)FormatterServices.GetUninitializedObject(typeof(GameData));
            GameMain.data.gameDesc=prior.gameDesc;
            EnsureSiteSession();check(shops.Count==0,"a new game cannot reuse the last loaded slot");
            GameMain.data=prior;StopWatchingBuild();
        }
        void RecoveryChecks(PlanetFactory f,Func<int,ShopSite> site,Action<bool,string> check){
            string parent=SiteRoot;
            string folder=Path.Combine(parent,"rotation");
            SiteRoot=folder;
            Func<string,string> slot=name=>ShopArchive.Slot(folder,10,11,name,PlanSpec.Hash);
            try{
                ShopArchive.Save(slot("MiXeD"),new[]{site(3)});
                ShopArchive.Save(slot("B"),new[]{site(4)});
                ReadSlot("MiXeD");
                check(shops.ContainsKey(3),"mixed-case manual slot is readable");
                ReadSlot("B");AfterGameSave("mixed",true);
                if(Path.DirectorySeparatorChar=='\\'){
                    ReadSlot("MiXeD");
                    check(shops.ContainsKey(4)&&slot("mixed")==slot("MiXeD"),"Windows case-only overwrite updates the same snapshot");
                }
                // A partial rotation left two copies and an abandoned temp file.
                string zero=slot(GameSave.AutoSave0),one=slot(GameSave.AutoSave1),two=slot(GameSave.AutoSave2);
                ShopArchive.Save(zero,new[]{site(3)});ShopArchive.Save(one,new[]{site(5)});
                ShopArchive.ReplaceSlot(zero,one);
                check(!File.Exists(zero)&&ShopArchive.Load(one).Single().Id==3,"move replaces a pre-existing destination");
                File.Copy(one,zero);
                ShopArchive.Save(slot(GameSave.AutoSaveTmp),new[]{site(5)});
                ReadSlot("B");AfterGameSave(GameSave.AutoSaveTmp,true);AfterAutoSave(true);
                check(ShopArchive.Load(zero).Single().Id==4&&ShopArchive.Load(one).Single().Id==3&&
                    ShopArchive.Load(two).Single().Id==3,"interrupted rotation with duplicate snapshots can advance");
                ReadSlot("B");int warnings=siteWarnings;
                // Keep the game successful while the plugin's temporary archive fails.
                SiteRoot=zero;
                try{AfterGameSave(GameSave.AutoSaveTmp,true);}finally{SiteRoot=folder;}
                AfterAutoSave(true);
                check(siteWarnings>warnings&&!File.Exists(zero)&&ShopArchive.Load(one).Single().Id==4&&
                    ShopArchive.Load(two).Single().Id==3,"failed stage still moves existing slots");
                File.SetLastWriteTimeUtc(two,DateTime.UtcNow.AddMinutes(5));
                byte[] latest=File.ReadAllBytes(two);
                ReadSlot(GameSave.AutoSave0);
                check(shops.ContainsKey(3)&&!siteReadFailed&&!File.Exists(zero)&&messages.Last().Contains("source=fallback"),
                    "failed slot falls back to the newest same-world snapshot without writing");
                var original=f.entityPool[3];f.entityPool[3].pos.x+=5;
                try{
                    ReadSlot(GameSave.AutoSave0);
                    check(shops.Count==0&&latest.SequenceEqual(File.ReadAllBytes(two))&&!File.Exists(zero),
                        "fallback validates coordinates and prunes stale members only in memory");
                }finally{f.entityPool[3]=original;}
                ReadSlot("B");AfterGameSave(GameSave.AutoSaveTmp,true);AfterAutoSave(true);
                ReadSlot(GameSave.AutoSave2);
                check(shops.ContainsKey(4)&&messages.Last().Contains("source=exact"),"successful save after a write failure preserves slot alignment");
                ReadSlot(GameSave.AutoSave1);
                check(!File.Exists(one)&&shops.ContainsKey(3)&&messages.Last().Contains("source=fallback"),
                    "a gap shifted to slot one still uses the newest same-world snapshot");
                ReadSlot(GameSave.AutoSave0);
                check(shops.ContainsKey(4)&&!siteReadFailed,"healthy current slot readable after a failed write");
            }finally{
                StopWatchingBuild();
                SiteRoot=parent;
                DropFolder(folder);
            }
        }
        static ShopCard Contents(ShopSite site,PlanetFactory f){
            var result=new ShopCard();
            foreach(var step in result.Read(site,f)){}
            return result;
        }
        void SiteRoundTrip(PlanetFactory f,Action<bool,string> check){
            string key=ShopArchive.Identity(100,12,"A");
            check(key!=ShopArchive.Identity(100,12,"B")&&key!=ShopArchive.Identity(100,13,"A")&&
                key!=ShopArchive.Identity(101,12,"A"),"save identity includes slot, seed and creation time");
            int item=GameIds.Hydrogen;
            var grids=f.factoryStorage.storagePool[1].grids;
            f.prebuildPool[1].parameters=new int[11];f.prebuildPool[1].paramCount=11;
            f.prebuildPool[1].parameters[10]=item;
            f.prebuildPool[2]=new PrebuildData{id=2,protoId=f.entityPool[1].protoId,pos=f.entityPool[1].pos,recipeId=1};
            WatchPlacement(pendingShelves);
            check(!File.Exists(testPath),"opening a session does not write files");
            frame++;f.NotifyPrebuildChange(1,1);f.NotifyPrebuildChange(2,1);
            StopWatchingPaste();f.OnBuildEntity(3,1);
            AfterGameSave("A",true);
            var site=shops.Values.Single();
            check(site.Count==1&&site.Members[3].Shelf==item&&site.Members.ContainsKey(-2),"only completed members define footprint");
            StopWatchingBuild();OpenSiteSession(testPath);
            check(queuedSites.Count==1&&builtSites.Count==1,"construction may span save and reload");
            f.OnBuildEntity(1,2);Reopen(testPath);AfterGameSave("A",true);
            site=shops.Values.Single();
            check(site.Count==2&&site.Radius>0&&site.Center.y>190,"center and extent after pending machine completes");
            var card=Contents(site,f);
            var shelf=card.Shelves.Single(s=>s.Item==item);
            check(card.Facilities.Count==2&&card.Shelves.Count==2&&card.Shelves.All(s=>s.Amount==0)&&
                shelf.Boxes.Single().Entity==3&&FactoryLocations.Current(shelf.Boxes[0]),"empty shelf still locatable, exclude nearby tower");
            grids[2].filter=GameIds.Gear;
            check(!FactoryLocations.Current(shelf.Boxes[0])&&Contents(site,f).Shelves.All(s=>s.Boxes.Count==0),
                "reconfigured bin cannot silently replace a finished goods shelf");
            grids[2].filter=item;
            StopWatchingBuild();GameMain.data.factoryCount=0;Reopen(testPath);
            check(deferredSites.Count==1&&shops.Count==1&&builtSites.Count==2,
                "unloaded factory does not erase site");
            GameMain.data.factoryCount=1;RecheckDeferred(long.MaxValue);
            check(deferredSites.Count==0&&shops.Values.Single().Count==2,"recheck after planet loads");
            site=shops.Values.Single();
            grids[0].count=20;grids[1].count=7;
            check(Contents(site,f).Shelves.Single(s=>s.Item==item).Amount==27,"shelf scope and grid sum");
            var upper=(StorageComponent)FormatterServices.GetUninitializedObject(typeof(StorageComponent));
            upper.id=2;upper.entityId=5;upper.size=1;upper.grids=new StorageComponent.GRID[1];
            upper.grids[0].filter=upper.grids[0].itemId=item;upper.grids[0].count=40;
            f.entityPool[5].storageId=2;f.factoryStorage.storageCursor=3;
            f.factoryStorage.storagePool=new[]{null,f.factoryStorage.storagePool[1],upper};
            check(Contents(site,f).Shelves.Single(s=>s.Item==item).Amount==27,"same-item box next to the shop is excluded");
            var snapshot=ShopArchive.Load(testPath).Single();
            snapshot.Members.Add(5,new SiteMember{Site=snapshot,Proto=f.entityPool[5].protoId,Entity=5,
                Position=f.entityPool[5].pos,Shelf=item});
            var stacked=Contents(snapshot,f).Shelves.Single(s=>s.Item==item);
            check(stacked.Amount==67&&stacked.Boxes.Count==2&&stacked.Boxes[0].Entity==5,
                "aggregate multiple shelves, offer the fuller box first");
            upper.grids[0].count=0;
            var alt=testPath+".other";
            ShopArchive.Save(alt,shops.Values);
            check(ShopArchive.Load(alt).Single().Count==2&&ShopArchive.Load(testPath).Single().Count==2,
                "save as preserves previous site file");
            File.Delete(alt);
            check(FactoryLocations.Current(card.Center)&&card.Center.Kind==PlaceKind.Center,"navigate to site centroid");
            var later=GameMain.data;
            GameMain.data=(GameData)FormatterServices.GetUninitializedObject(typeof(GameData));
            GameMain.data.factories=new[]{f};GameMain.data.factoryCount=1;
            Reopen(testPath+".other");
            check(shops.Count==0&&builtSites.Count==0,"different save with identical entity IDs must have no shops");
            GameMain.data=later;Reopen(testPath);
            var first=shops.Values.Single();
            check(first.Id==site.Id&&first.Products.SequenceEqual(site.Products)&&first.Radius==site.Radius&&
                first.Members[3].Shelf==item,"restore catalog, coordinates and shelf assignment");
            f.prebuildPool[2]=new PrebuildData{id=2,protoId=f.entityPool[4].protoId,pos=f.entityPool[4].pos};
            WatchPlacement(pendingShelves);
            frame++;f.NotifyPrebuildChange(2,1);f.OnBuildEntity(4,2);
            copy=1;
            f.prebuildPool[2]=new PrebuildData{id=2,protoId=f.entityPool[5].protoId,pos=f.entityPool[5].pos};
            f.NotifyPrebuildChange(2,1);f.OnBuildEntity(5,2);StopWatchingPaste();
            check(shops.Count==3&&shops.Values.Count(s=>s.Members.Count==1)==2,"distinct copies in one paste frame");
            AfterGameSave("A",true);StopWatchingBuild();Reopen(testPath);
            check(shops.Count==3&&shops.Values.Count(s=>Contents(s,f).Shelves.Any(b=>b.Amount>0))==1,
                "multiple sites restored and stock kept separate");
            f.OnBuildEntity(5,0);
            check(shops.Count==2&&!builtSites.ContainsKey(SiteKey(f.planet.id,5)),"new entity reuses id without dismantle event");
            f.OnKillObject(0,4);
            check(shops.Count==1&&shops.ContainsKey(first.Id),"destroyed shop invalidated");
            AfterGameSave("A",true);StopWatchingBuild();
            f.entityPool[1].pos.x+=4;Reopen(testPath);
            check(shops.Values.Single().Count==1&&!builtSites.ContainsKey(SiteKey(f.planet.id,1)),
                "identical prototype at a different position removed on reload");
            StopWatchingBuild();f.entityPool[3].protoId++;
            Reopen(testPath);
            check(shops.Count==0&&!FactoryLocations.Current(card.Center),"changed prototype invalidates last member and navigation");
            AfterGameSave("A",true);check(ShopArchive.Load(testPath).Count==0,"successful manual save replaces the pruned snapshot");
            StopWatchingBuild();
            RebuildAfterAttack(f,check);
            File.WriteAllBytes(testPath,new byte[]{0,1,2,3});
            bool refused=false;
            try{ShopArchive.Load(testPath);}catch(InvalidDataException){refused=true;}
            check(refused,"invalid site archive refused");
        }
    }
    public sealed partial class Assistant {
        // PlanetFactory.KillEntityFinally leaves a prebuild in place of what the
        // Dark Fog destroyed and names it in the event. Drones then rebuild it.
        void RebuildAfterAttack(PlanetFactory f,Action<bool,string> check){
            var old=f.entityPool[4];
            f.prebuildPool[1]=new PrebuildData{id=1,protoId=old.protoId,pos=old.pos,recipeId=7};
            f.prebuildPool[2]=new PrebuildData{id=2,protoId=f.entityPool[5].protoId,pos=f.entityPool[5].pos,recipeId=7};
            OpenSiteSession(null);WatchPlacement(pendingShelves);
            frame++;copy=0;f.NotifyPrebuildChange(1,1);f.NotifyPrebuildChange(2,1);StopWatchingPaste();
            f.OnBuildEntity(4,1);f.OnBuildEntity(5,2);
            var site=shops.Values.Single();site.Recalculate();
            check(site.Count==2,"two machines stand");
            f.prebuildPool[2]=new PrebuildData{id=2,protoId=old.protoId,pos=old.pos,recipeId=9};
            f.OnKillObject(2,4);site.Recalculate();
            check(shops.Count==1&&site.Count==1&&site.Members.ContainsKey(-2)&&!builtSites.ContainsKey(SiteKey(f.planet.id,4)),
                "what the enemy destroyed waits to be rebuilt");
            AfterGameSave("A",true);StopWatchingBuild();Reopen(testPath);
            check(shops.Values.Single().Members.ContainsKey(-2),"also across a save");
            f.OnBuildEntity(4,2);
            site=shops.Values.Single();site.Recalculate();
            check(site.Count==2&&site.Members[4].Recipe==9,"the rebuilt machine is part of the shop again");
            f.prebuildPool[2].pos.x+=3;f.OnKillObject(2,4);
            check(shops.Values.Single().Members.Count==1,"a prebuild elsewhere is another building");
            StopWatchingBuild();
        }
    }
    public static partial class DiagnosticClosedLoopTests {
        static FactoryPlace Machine(int id,float x,int recipe=1,int planet=1){
            return new FactoryPlace{Planet=planet,Entity=id,Proto=20,Recipe=recipe,Item=5,Kind=PlaceKind.Producer,
                Running=id%2==0,Position=new Vector3(x,200,0),Rate=10,Counter=true,Seconds=60};
        }
        static List<LocationGroup> Group(List<FactoryPlace> hits){
            var result=new List<LocationGroup>();
            var job=LocationGroups.Build(hits,result).GetEnumerator();
            Check(!ScanBudget.Step(ref job,0)&&result.Count==0,"expired budget defers work");
            while(!ScanBudget.Step(ref job,ScanBudget.Deadline())){}
            return result;
        }
        static void Clustering(){
            var hits=Enumerable.Range(1,48).Select(i=>Machine(i,-120+i*5)).ToList();
            hits.Add(Machine(49,170));hits.Add(Machine(50,221));
            hits.Add(Machine(51,0,2));hits.Add(Machine(52,0,1,2));
            hits.Add(Machine(53,0));hits.Last().Item=6;
            var result=Group(hits);
            var line=result.Single(g=>g.Units.Count>1);
            Check(result.Count==5&&line.Units.Count==49&&line.Running==24&&line.Rate==490,
                "48 machines in one chain, include exact 50 m boundary, isolate 51 m, planet, recipe and item");
            Check(line.Center.Entity<0&&line.Center.Position.y>190&&line.Center.Position.x<10,"surface center, not first device");
            Check(LocationGroup.Ordered(result,1,Vector3.zero,false).First()==line,"actual rate orders lines");
            var stock=new List<FactoryPlace>();
            foreach(var kind in new[]{PlaceKind.Demand,PlaceKind.Box,PlaceKind.Box,PlaceKind.Supply,PlaceKind.Supply,PlaceKind.Tank})
                stock.Add(new FactoryPlace{Kind=kind,Planet=1,Entity=1+stock.Count,Item=5,Position=new Vector3(stock.Count,200,1),Amount=11});
            stock.Add(new FactoryPlace{Kind=PlaceKind.Box,Planet=2,Entity=7,Item=5,Position=new Vector3(0,200,1),Amount=90});
            var locations=LocationGroup.Ordered(Group(stock),1,Vector3.zero,true).ToArray();
            Check(locations.Length==6&&locations[0].Amount==22&&locations[0].Units.Count==2&&
                locations.Last().Head.Kind==PlaceKind.Demand,"cluster boxes only, keep each tower distinct, put demand last");
            var history=new OutputHistory();
            var one=Machine(1,0);one.Tick=100;one.Output=500;history.Sample(one);
            Check(one.Seconds==0&&one.Rate==0,"no historical rate invented");
            var next=Machine(1,0);next.Tick=1300;next.Output=520;history.Sample(next);
            Check(next.Seconds==20&&next.Rate==60,"warmup seconds");
            var final=Machine(1,0);final.Tick=4300;final.Output=590;history.Sample(final);
            Check(final.Seconds==60&&final.Rate==80,"rolling minute interpolates first partial interval");
            var reset=Machine(1,0);reset.Tick=4500;reset.Output=1;history.Sample(reset);
            Check(reset.Seconds==0,"counter rollback starts a new window");
            var moved=Machine(1,60);moved.Tick=4800;moved.Output=2;history.Sample(moved);
            Check(moved.Seconds==0,"reused id cannot inherit rate");
            var idle=Machine(1,60);idle.Tick=8400;idle.Output=2;history.Sample(idle);
            Check(idle.Seconds==60&&idle.Rate==0,"actual zero over an observed minute");
            var resumed=Machine(1,60);resumed.Tick=12001;resumed.Output=500;history.Sample(resumed);
            Check(resumed.Seconds==0,"unobserved interval never masquerades as measured production");
            var r=LDB.recipes.Select(1);
            Check(FactoryLocations.RecipeOutput(r,GameIds.Hydrogen,5,2)==14,"extra cycles included");
            r.Items[0]=GameIds.Hydrogen;
            Check(FactoryLocations.RecipeOutput(r,GameIds.Hydrogen,5,2)==9,"net co-product excludes recycled input");
        }
        static void Impact(){
            var counts=new Dictionary<int,int>{{7,2}};
            var rows=new List<Observation>{
                new Observation{Item=7,Kind=Fault.Blocked,Hits=3,Entity=1,Lost=100},
                new Observation{Item=7,Kind=Fault.Blocked,Hits=2,Entity=2,Lost=20}};
            Func<List<FocusIssue>> rank=()=>DiagnosticPriority.Rank(rows,counts,false,i=>false);
            Check(rank().Count==0,"one transient producer withholds blockage");
            rows[1].Hits=3;
            Check(rank().Single().Kind==Fault.Blocked&&rank().Single().Lost==120,"all outputs blocked, impact summed");
            rows.Add(new Observation{Kind=Fault.Input,Item=7,Product=6,Hits=1,Entity=3});
            Check(rank().Count==0,"even newly waiting consumer withholds blockage");
            rows[2].Kind=Fault.Matrix;
            Check(rank().Count==0,"research consumer also prevents blockage");
            rows[2].Hits=3;
            rows[0].Kind=rows[1].Kind=Fault.Input;rows[0].Product=rows[1].Product=7;rows[0].Item=rows[1].Item=8;
            var root=rank().Single();
            Check(root.Item==8&&root.Downstream==7&&root.Affected==3&&root.Lost==120,"upstream impact includes downstream");
            rows.Add(new Observation{Kind=Fault.Delivery,Item=8,Entity=4,Hits=3});
            Check(rank().Single().Affected==4&&rank().Single().Lost==120,"merge logistics and machine impact without duplication");
            rows.Add(new Observation{Kind=Fault.Input,Item=9,Entity=5,Lost=4000,Hits=3});
            rows.Add(new Observation{Kind=Fault.Input,Item=10,Entity=6,Lost=15,Hits=3});
            Check(rank().Last().Item==10&&rank().Single(i=>i.Item==9).Lost==4000,"larger nominal loss outranks smaller symptoms");
            rows.Add(new Observation{Kind=Fault.Range,Item=15,Entity=7,Lost=50000,Hits=3});
            rows.Add(new Observation{Kind=Fault.Unpowered,Item=0,Entity=8,Hits=3});
            Check(rank()[0].Kind==Fault.Unpowered,"very large transport alert cannot outrank power");
            var r=Recipe();
            Check(FactoryScan.OutputRate(r,2,0,GameIds.Hydrogen)==144&&FactoryScan.OutputRate(null,1,0,1)==0,
                "speed and co-product estimate, avoid invented rates");
        }
    }
}
