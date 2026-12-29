"""Build, verify and stage the three public packages using only the standard library."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import struct
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import zlib

ROOT = Path(__file__).resolve().parent
ASSETS = ROOT / "public"
NOTICES = ASSETS / "notices"
DLL = ROOT / "build" / "public" / "FactoryCompass.dll"
STORE_DLL = ROOT / "build" / "thunderstore" / "FactoryCompass.dll"
VERSION = "0.5.1"
OUT = ROOT / "outputs" / ("对外发行包_" + VERSION)
BASE = "FactoryCompass_" + VERSION
BEGINNER = BASE + "_AllInOne_BepInEx.zip"
PLUGIN = BASE + "_PluginOnly.zip"
STORE = BASE + "_Thunderstore.zip"
SUMS = "SHA256SUMS.txt"
MODPATH = "plugins/FactoryCompass/FactoryCompass.dll"
MANUAL = "BepInEx/" + MODPATH
DEPENDENCY = "xiaoye97-BepInEx-5.4.17"
FINGERPRINT = "17D83A478CFCC7D61DD65A476FEBD110EE81E03A6F9F0EBF72AA8E1A52DACD99"
LOADER_DIGEST = "82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4"
SOURCE_DIGEST = "7f0c963104aa08bf5fefef8ff85e7fecd8306838f5af3101487d9db4e9188d63"
SOURCE_NAME = "UnityDoorstop-4.5.0.zip"
SOURCE_ENTRY = "BepInEx/third_party/" + SOURCE_NAME
LICENSE_HASHES = {
    "BepInEx": "e6e534ef6f4347b6449407ee046a3d09cb0174c6f688c996ad0bed94b74b3933",
    "BepInEx.Harmony": "feb87a2e0c305de3464cc44077da5393c52d8ca6362d37427157d04ec6f4510d",
    "Mono.Cecil": "13d58ecbed676511c0c4c4009bff107025e50007ff5e7901dc562700ec62509e",
    "MonoMod": "0b64833222e3c6a426ad29362d26334619fe02eaf2b89ea9c37805521896c920",
    "HarmonyX": "7e54ab4766ef78637a05fb3454663a66de6bb960dbd4c7088890ed76b0844f36",
    "Harmony": "a5883d0c45eb7e176d3d1631220e7f96e958e37064773d40245ae6db560bbd6d",
}

def require(condition, message):
    # Effective under python -O as well.
    if not condition:
        raise ValueError(message)

def digest(data):
    return hashlib.sha256(data).hexdigest()

def read(path):
    require(path.is_file() and not path.is_symlink(), "Missing or linked input: " + path.name)
    return path.read_bytes()

def pwsh(script, *args, capture=False):
    result = subprocess.run(["pwsh", "-NoProfile", "-File", str(ROOT / script), *map(str,args)],
                            cwd=ROOT, check=True, stdout=subprocess.PIPE if capture else None)
    return result.stdout or b""

def tested():
    """Nothing is packed that has not passed the whole test for a release."""
    import sys
    sys.path.insert(0, str(ROOT / "test" / "flow"))
    import gate
    own, wrong = gate.versions(ROOT)
    require(not wrong, "; ".join(wrong))
    run = gate.require("release", ROOT)
    print("Release test passed on", run["commit"])

def build(game):
    args = ["-GameRoot", game] if game else []
    pwsh("build.ps1", "-Public", *args)
    pwsh("build.ps1", "-Thunderstore", *args)
    test = pwsh("test/checks/verify.ps1", *args, capture=True)
    require(FINGERPRINT.encode() in test and b"80 combinations OK" in test, "Core regression mismatch")
    (ROOT/"build/public/verify.log").write_bytes(test)
    print("verify.ps1 OK. Eight normalized layouts and forecasts SHA256", FINGERPRINT)
    pwsh("test/checks/ReviewChecks.ps1", *args)
    pwsh("test/checks/UiChecks.ps1")
    pwsh("test/checks/CatalogChecks.ps1")

def clean_name(name):
    parts = PurePosixPath(name).parts
    require(parts and not name.startswith("/") and not any(x in name for x in ("\\",":","\0"))
            and ".." not in parts and "//" not in name, "Invalid archive path")
    lower = name.lower()
    require("index.tsv" not in lower and "游戏日志节选" not in lower and
            not lower.endswith((".pdb",".log",".dsv",".config",".assets",".unity3d",".bundle",".tsv")) and
            "assembly-csharp" not in lower and "unityengine." not in lower and "dspgame_data" not in lower and
            not re.search(r"(?:test|probe|check|harness)[^/]*\.dll$",lower), "Private or debug member: "+name)

def private_values():
    tokens = {"C:\\Users", "C:/Users", "index.tsv", "游戏日志节选", "stage3-final.log"}
    for key in ("USERPROFILE","USERNAME","HOME","COMPUTERNAME"):
        value = os.environ.get(key,"")
        if len(value) >= 5 and value.casefold() not in ("admin","administrator","windows","users","guest","runner","default"):
            tokens.add(value)
    # Negative signatures only. A public build also works with no private TSV.
    index=ROOT/"build/index.tsv"
    if index.is_file():
        for line in index.read_text(encoding="utf-8-sig").splitlines():
            cols=line.split("\t")
            if len(cols)<2: continue
            for value in {cols[1],cols[1].replace("/","\\"),PurePosixPath(cols[1]).name}:
                if len(value)>5: tokens.add(value)
            if len(cols)>14 and len(cols[14])>=32: tokens.add(cols[14])
    return tuple({s.lower().encode(enc) for s in tokens for enc in ("utf-8","utf-16-le","utf-16-be")})

def scan(name, data, tokens, upstream=False):
    clean_name(name)
    payload = name.encode("utf-8")+b"\0"+data
    folded = payload.lower()
    # Fast multi-string check even for an index with thousands of rows.
    pattern,lookup = tokens
    for hit in pattern.finditer(folded):
        if hit.group(1) in lookup and folded.startswith(lookup[hit.group(1)],hit.start()):
            raise ValueError("Private marker in "+name)
    for part in (payload, payload[::2], payload[1::2]):
        require(not re.search(rb"(?i)(?:[a-z]:[\\/]+(?:users|steam|documents and settings)[\\/]|/(?:users|home)/|steamapps[\\/]common[\\/]|AppData[\\/](?:Local|Roaming)[\\/])",part),
                "Profile or installation path in "+name)
    if not upstream:
        for part in (payload, payload[::2], payload[1::2]):
            require(not re.search(rb"(?i)(?<![a-z0-9])[a-z]:[\\/](?!/)[a-z0-9_. -]{2}",part),
                    "Absolute build path in "+name)

def signatures():
    from collections import defaultdict
    groups=defaultdict(list)
    for value in private_values():
        groups[value[:5]].append(value)
    prefix=sorted({k[:1] for k in groups})
    pattern=re.compile(b"(?=(["+b"".join(map(re.escape,prefix))+b"].{4}))",re.DOTALL)
    return pattern,{key:tuple(v) for key,v in groups.items()}

def verified_loader():
    archive=read(ROOT/"BepInEx_win_x64_5.4.23.5.zip")
    require(digest(archive)==LOADER_DIGEST,"Original BepInEx release checksum mismatch")
    files={}
    with ZipFile(io.BytesIO(archive)) as z:
        for name in z.namelist():
            if name not in {"winhttp.dll","doorstop_config.ini",".doorstop_version"} and not re.fullmatch(r"BepInEx/core/[^/]+\.(dll|xml)",name):
                continue
            blob=read(ROOT/"loader"/name)
            require(blob==z.read(name),"Loader differs from official archive: "+name)
            files[name]=blob
    require(len(files)==21 and files[".doorstop_version"].strip()==b"4.5.0","Loader file set changed")
    return files

def notices():
    source=read(NOTICES/SOURCE_NAME)
    require(digest(source)==SOURCE_DIGEST,"Unexpected Doorstop source archive")
    with ZipFile(io.BytesIO(source)) as z:
        license_text=z.read("UnityDoorstop-4.5.0/LICENSE").decode()
    sections=[]
    for name,expected in LICENSE_HASHES.items():
        path=ROOT/"BepInEx-LICENSE.txt" if name=="BepInEx" else NOTICES/(name+".txt")
        text=read(path)
        require(digest(text)==expected,"License checksum mismatch: "+name)
        sections.append(name+"\n\n"+text.decode("utf-8-sig").strip())
    sections.insert(1,"BepInEx 5.4.23.5\nhttps://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5")
    sections.append("UnityDoorstop 4.5.0 (winhttp.dll) — GNU LGPL 2.1\n"
                    "https://github.com/NeighTools/UnityDoorstop/tree/v4.5.0\n"
                    "Unmodified, replaceable loader. Corresponding source is included in "+SOURCE_ENTRY+
                    ". You may replace or modify the loader under its license.\n\n"+license_text)
    return {"BepInEx-LICENSE.txt":("\n\n"+"-"*64+"\n\n").join(sections).encode("utf-8"), SOURCE_ENTRY:source}

def player_text(name,features,loader_hash):
    text=read(ASSETS/name).decode("utf-8-sig").strip().format(
        version=VERSION,features=features,loader_hash=loader_hash)
    return (text+"\n").replace("\n","\r\n").encode("utf-8-sig")

def icon_bytes():
    icon=read(ASSETS/"icon.png")
    require(icon.startswith(b"\x89PNG\r\n\x1a\n") and struct.unpack(">II",icon[16:24])==(256,256),"Icon dimensions")
    pos=8
    while pos<len(icon):
        n,kind=struct.unpack(">I4s",icon[pos:pos+8])
        require(kind in (b"IHDR",b"IDAT",b"IEND",b"pHYs",b"gAMA",b"sRGB",b"cHRM"),"Unexpected PNG metadata")
        require(zlib.crc32(icon[pos+4:pos+8+n])==struct.unpack(">I",icon[pos+8+n:pos+12+n])[0],"Icon CRC")
        pos+=12+n
    require(kind==b"IEND" and pos==len(icon),"Truncated icon")
    return icon

def payloads():
    core=ROOT/"src"/"Core"
    source=read(core/"Assistant.cs").decode("utf-8-sig")
    require('"Factory Compass","'+VERSION+'"' in source, "Plugin version differs")
    require(('PluginVersion = "'+VERSION+'"') in read(core/"Updater.cs").decode("utf-8-sig"), "Updater version differs")
    for binary,channel in ((DLL,"Manual"),(STORE_DLL,"Thunderstore")):
        pwsh("public/inspect-plugin.ps1",binary,"-ExpectedVersion",VERSION,"-Channel",channel)
    plugin,store_plugin=read(DLL),read(STORE_DLL)
    require(plugin!=store_plugin,"Store must use its own build")
    loader=verified_loader()
    features=read(ASSETS/"features.txt").decode("utf-8-sig").strip()
    winhttp=digest(loader["winhttp.dll"]).upper()
    manifest={"name":"FactoryCompass","version_number":VERSION,"website_url":"https://github.com/kazi365/FactoryCompass",
              "description":"戴森球计划工业助手，按 F8 规划一体化产线、生成建筑超市与黑雾回收蓝图、浏览本地蓝图并监测工厂。Chinese production planner, blueprint generator and factory monitor.",
              "dependencies":[DEPENDENCY]}
    require(len(manifest["description"])<=250,"Description too long")
    packages={
        BEGINNER:{**loader,MANUAL:plugin,**notices(),"使用说明.txt":player_text("starter.txt",features,winhttp)},
        PLUGIN:{MANUAL:plugin,"使用说明.txt":player_text("plugin.txt",features,winhttp)},
        STORE:{"manifest.json":(json.dumps(manifest,ensure_ascii=False,indent=2)+"\n").encode(),
               "README.md":read(ASSETS/"README.md").decode("utf-8-sig").encode(),
               "icon.png":icon_bytes(),MODPATH:store_plugin}
    }
    return packages,loader

def write_archive(path,files):
    with ZipFile(path,"w") as z:
        for name,data in files.items():
            clean_name(name)
            entry=ZipInfo(name,(2026,1,1,0,0,0))
            entry.create_system=0
            entry.external_attr=0x20
            z.writestr(entry,data,compress_type=ZIP_DEFLATED,compresslevel=9)

def checksum_file(folder,packages):
    return "".join(f"{digest(read(folder/name))}  {name}\n" for name in sorted(packages)).encode("ascii")

def validate(folder,packages,loader):
    require({f.name for f in folder.iterdir()}==set(packages)|{SUMS},"Expected three archives and their checksum file")
    # Compare complete, unique entries independently of line endings or line order.
    lines=read(folder/SUMS).decode("ascii").splitlines()
    expected=checksum_file(folder,packages).decode("ascii").splitlines()
    require(sorted(lines)==sorted(expected),"Release checksum mismatch")
    markers=signatures()
    plugin_hashes={}
    for pkg,expected in packages.items():
        blob=read(folder/pkg)
        with ZipFile(io.BytesIO(blob)) as z:
            require(not z.comment and z.testzip() is None and len(z.namelist())==len(expected) and set(z.namelist())==set(expected),
                    "Unexpected archive members: "+pkg)
            for info in z.infolist():
                name=info.filename
                require(not info.extra and not info.comment and not info.is_dir(),"Unapproved ZIP metadata")
                data=z.read(name)
                require(data==expected[name],"Unexpected payload: "+name)
                if name in {MANUAL,MODPATH}:
                    plugin_hashes[pkg]=digest(data)
                if name=="使用说明.txt":
                    require(data.decode("utf-8-sig").splitlines()[0].endswith("FactoryCompass "+VERSION),
                            "Manual version mismatch: "+pkg)
                if name.lower().endswith(".dll"):
                    require(name in {MANUAL,MODPATH} or (name in loader and loader[name]==data),"Non-release binary")
                scan(name,data,markers,upstream=name in loader or name==SOURCE_ENTRY)
                if name==SOURCE_ENTRY:
                    with ZipFile(io.BytesIO(data)) as sz:
                        require(not sz.testzip(),"Doorstop archive corrupt")
                        for inner in sz.infolist():
                            require(not inner.filename.lower().endswith((".dll",".exe",".pdb",".zip",".7z",".rar",".lib",".so")),"Unexpected binary in upstream sources")
                            scan(inner.filename,sz.read(inner),markers,upstream=True)
                if name=="manifest.json":
                    m=json.loads(data.decode("utf-8"))
                    require(m["dependencies"]==[DEPENDENCY] and m["version_number"]==VERSION and m["name"]=="FactoryCompass","Manifest error")
            print(pkg,len(expected),"files,",len(blob),"bytes",digest(blob))
    manual,store=digest(read(DLL)),digest(read(STORE_DLL))
    require(manual!=store and plugin_hashes=={BEGINNER:manual,PLUGIN:manual,STORE:store},
            "Assembly does not match release channel")
    print("Manual DLL SHA256",manual)
    print("Thunderstore DLL SHA256",store)
    print("All allowlists, checksums, private markers, metadata and payloads verified.")

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root",help="DSPGAME.exe directory")
    parser.add_argument("--check-only",action="store_true",help="Recheck the existing release without recompiling")
    args=parser.parse_args()
    if not args.check_only:
        tested()
        build(args.game_root)
    packages,loader=payloads()
    if not args.check_only:
        # Keep the old release intact until all three new archives pass validation.
        OUT.mkdir(parents=True,exist_ok=True)
        require(not any(x.name not in (set(packages)|{SUMS}) or x.is_symlink() or not x.is_file() for x in OUT.iterdir()),
                "Unexpected entry in release directory. Nothing overwritten.")
        with TemporaryDirectory(prefix="fc-release-",dir=ROOT/"build") as tmp:
            staging=Path(tmp)
            for pkg,files in packages.items(): write_archive(staging/pkg,files)
            (staging/SUMS).write_bytes(checksum_file(staging,packages))
            validate(staging,packages,loader)
            for pkg in [*packages,SUMS]: os.replace(staging/pkg,OUT/pkg)
    validate(OUT,packages,loader)

if __name__=="__main__":
    main()
