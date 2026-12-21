using System;
using HarmonyLib;

namespace FactoryCompass {
    public sealed partial class Assistant {
        Harmony sitePatches;

        void InstallSiteHooks(){
            try{
                sitePatches=new Harmony("local.dsp.factorycompass.shop-saves");
                siteOwner=this;
                PatchSiteSave("LoadCurrentGame",new[]{typeof(string)},"AfterGameLoad");
                PatchSiteSave("SaveCurrentGame",new[]{typeof(string)},"AfterGameSave");
                PatchSiteSave("AutoSave",Type.EmptyTypes,"AfterAutoSave");
                TraceSlot("GameSave hooks installed");
            }catch(Exception ex){
                SiteError(ex);RemoveSiteHooks();
            }
        }
        void PatchSiteSave(string method,Type[] args,string callback){
            var original=AccessTools.DeclaredMethod(typeof(GameSave),method,args);
            if(original==null||!original.IsStatic||original.ReturnType!=typeof(bool))
                throw new MissingMethodException(typeof(GameSave).Name,method);
            var handler=AccessTools.DeclaredMethod(typeof(Assistant),callback);
            if(handler==null)throw new MissingMethodException(typeof(Assistant).Name,callback);
            sitePatches.Patch(original,postfix:new HarmonyMethod(handler));
        }
        void RemoveSiteHooks(){
            if(ReferenceEquals(siteOwner,this))siteOwner=null;
            try{if(sitePatches!=null)sitePatches.UnpatchSelf();}
            catch(Exception ex){SiteError(ex);}
            sitePatches=null;
        }
    }
}
