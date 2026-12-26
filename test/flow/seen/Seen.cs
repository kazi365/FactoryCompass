// Which methods of the planner a check really runs, and a mark for every
// method that changes with its code. A step whose methods all kept their
// marks gives the same answer again.
using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// .NET calls this at the start of every program that has DOTNET_STARTUP_HOOKS set.
internal class StartupHook
{
    public static void Initialize()
    {
        if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FC_SEEN")))Seen.On();
    }
}

public sealed class Seen : EventListener
{
    static readonly HashSet<string> all=new HashSet<string>();
    static int events;
    static Seen one;

    internal static void On()
    {
        one=new Seen();
        AppDomain.CurrentDomain.ProcessExit+=(s,e)=>Save();
    }
    protected override void OnEventSourceCreated(EventSource s)
    {
        // Compiled methods, and those that were compiled into their caller.
        if(s.Name=="Microsoft-Windows-DotNETRuntime")EnableEvents(s,EventLevel.Verbose,(EventKeywords)(0x10|0x1000));
    }
    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        Interlocked.Increment(ref events);
        if(e.EventName==null||!e.EventName.StartsWith("MethodLoadVerbose")&&!e.EventName.StartsWith("MethodJitInliningSucceeded"))return;
        var a=e.Payload[6] as string;
        if(a==null||!a.StartsWith("FactoryCompass"))return;
        string name=Marks.Plain(a)+"|"+Marks.Plain(e.Payload[7] as string);
        lock(all)all.Add(name);
    }
    static void Save()
    {
        // The events arrive a moment late.
        for(int last=-1,quiet=0,n=0;quiet<4&&n<60;n++){quiet=events==last?quiet+1:0;last=events;Thread.Sleep(100);}
        lock(all)File.WriteAllLines(Environment.GetEnvironmentVariable("FC_SEEN")+"."+Environment.ProcessId,all.OrderBy(x=>x,StringComparer.Ordinal));
    }
}

public static class Marks
{
    const BindingFlags Any=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly;
    static readonly OpCode[] one=new OpCode[256],two=new OpCode[256];

    // The compiler numbers its own classes and methods through a whole class,
    // so that one more lambda renames all behind it.
    internal static string Plain(string name)
    {
        return name==null?"":Regex.Replace(name,@"\{[0-9A-Fa-f-]{36}\}|(DisplayClass|AnonymousType|locals|Delegate|[bd]__|>[0-9a-z]__|method0x|-)[0-9a-f]+","$1");
    }
    static string Name(Type t){return t==null?"":Plain(t.ToString());}
    static string Key(MethodBase m){return Plain(m.DeclaringType.FullName)+"|"+Plain(m.Name);}

    sealed class Code { public string Text; public int Length; public List<string> Calls=new List<string>(); }

    static Code Read(MethodBase m)
    {
        var c=new Code();var t=new StringBuilder(m.ToString().Length+64);
        t.Append(Plain(m.ToString())).Append(m.Attributes);
        var body=m.GetMethodBody();
        if(body==null){c.Text=t.ToString();return c;}
        foreach(var v in body.LocalVariables)t.Append(Name(v.LocalType)).Append(',');
        foreach(var x in body.ExceptionHandlingClauses){
            t.Append(x.Flags).Append(x.TryOffset).Append(',').Append(x.TryLength).Append(',').Append(x.HandlerOffset).Append(',').Append(x.HandlerLength);
            if(x.Flags==ExceptionHandlingClauseOptions.Clause)t.Append(Name(x.CatchType));
        }
        var il=body.GetILAsByteArray();c.Length=il.Length;
        var ofType=m.DeclaringType.IsGenericType?m.DeclaringType.GetGenericArguments():null;
        var ofMethod=m.IsGenericMethod?m.GetGenericArguments():null;
        for(int i=0;i<il.Length;){
            var op=il[i]==0xFE?two[il[++i]]:one[il[i]];i++;
            t.Append(op.Name).Append(' ');
            int size=0;
            switch(op.OperandType){
                case OperandType.InlineNone:break;
                case OperandType.ShortInlineBrTarget:case OperandType.ShortInlineI:case OperandType.ShortInlineVar:size=1;break;
                case OperandType.InlineVar:size=2;break;
                case OperandType.InlineI8:case OperandType.InlineR:size=8;break;
                case OperandType.InlineSwitch:size=4+4*BitConverter.ToInt32(il,i);break;
                case OperandType.InlineString:t.Append(m.Module.ResolveString(BitConverter.ToInt32(il,i)));i+=4;break;
                case OperandType.InlineField:case OperandType.InlineMethod:case OperandType.InlineType:case OperandType.InlineTok:{
                    var to=m.Module.ResolveMember(BitConverter.ToInt32(il,i),ofType,ofMethod);i+=4;
                    t.Append(Name(to.DeclaringType)).Append('.').Append(Plain(to.ToString()));
                    var f=to as FieldInfo;
                    if(f!=null&&(f.Attributes&FieldAttributes.HasFieldRVA)!=0)t.Append(Convert.ToBase64String(Data(f)));
                    var call=to as MethodBase;
                    if(call!=null&&call.DeclaringType!=null&&call.Module==m.Module)c.Calls.Add(Key(call));
                    break;}
                default:size=4;break;
            }
            for(;size>0;size--)t.Append(il[i++].ToString("x2"));
            t.Append('\n');
        }
        c.Text=t.ToString();return c;
    }
    // The numbers of an array that is written out in the source.
    static byte[] Data(FieldInfo f)
    {
        var value=f.GetValue(null);int n=Marshal.SizeOf(value);var bytes=new byte[n];
        var h=GCHandle.Alloc(value,GCHandleType.Pinned);
        try{Marshal.Copy(h.AddrOfPinnedObject(),bytes,0,n);}finally{h.Free();}
        return bytes;
    }
    static string Hash(string s){return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).Substring(0,16);}

    // One line for every name: overloads and lambdas of one method share it.
    public static void Write(string dll,string to)
    {
        foreach(var f in typeof(OpCodes).GetFields(BindingFlags.Public|BindingFlags.Static)){
            var op=(OpCode)f.GetValue(null);int v=(ushort)op.Value;
            if(v<256)one[v]=op;else if(v>>8==0xFE)two[v&255]=op;
        }
        var code=new Dictionary<string,List<Code>>();
        foreach(var type in Assembly.LoadFrom(dll).GetTypes().OrderBy(t=>t.MetadataToken))
        foreach(var m in type.GetMethods(Any).Cast<MethodBase>().Concat(type.GetConstructors(Any)).OrderBy(m=>m.MetadataToken)){
            // Closures have empty constructors, and their number says nothing.
            if(type.Name.Contains("DisplayClass")&&m.IsConstructor)continue;
            List<Code> same;
            if(!code.TryGetValue(Key(m),out same))code.Add(Key(m),same=new List<Code>());
            same.Add(Read(m));
        }
        var own=code.ToDictionary(x=>x.Key,x=>Hash(string.Join("\n\n",x.Value.Select(c=>c.Text))));
        // The runtime does not report every tiny method it builds into its
        // caller, so the caller answers for those.
        Func<string,int,IEnumerable<string>> small=null;
        small=(name,deep)=>code[name].SelectMany(c=>c.Calls).Distinct().Where(n=>code.ContainsKey(n)&&code[n].All(c=>c.Length<=64))
            .SelectMany(n=>deep==0?new[]{n}:new[]{n}.Concat(small(n,deep-1)));
        File.WriteAllLines(to,code.Keys.OrderBy(x=>x,StringComparer.Ordinal).Select(n=>
            n+"\t"+Hash(own[n]+string.Join(",",small(n,2).Distinct().OrderBy(x=>x,StringComparer.Ordinal).Select(x=>own[x])))));
    }
}
