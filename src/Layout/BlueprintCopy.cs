using System;
using System.IO;
using System.IO.Compression;

namespace FactoryCompass {
    // The game signs blueprint text with a hash that it keeps in static
    // fields, and signs metadata and achievements through the same fields.
    // Planning runs on worker threads. Asking for that hash there spoils any
    // other signature in progress, so plans are copied without one.
    internal static class BlueprintCopy {
        // Through the game's own header and binary form, which share nothing.
        internal static BlueprintData Of(BlueprintData source){
            var copy=new BlueprintData();
            if(copy.HeaderFromBase64String(source.headerStr)!=BlueprintDataIOError.OK)return null;
            using(var data=new MemoryStream()){
                source.Export(new BinaryWriter(data));
                data.Position=0;
                copy.Import(new BinaryReader(data));
            }
            return copy.buildings.Length==source.buildings.Length?copy:null;
        }
        // The text the game puts between the quotes, to tell pages apart.
        internal static string Body(BlueprintData source){
            using(var data=new MemoryStream())
            using(var packed=new MemoryStream()){
                source.Export(new BinaryWriter(data));
                data.Position=0;
                using(var zip=new GZipStream(packed,CompressionMode.Compress))data.CopyTo(zip);
                return Convert.ToBase64String(packed.ToArray());
            }
        }
    }
}
