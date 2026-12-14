# No production files are modified. The cases below should all be rejected.
from pathlib import Path
import runpy
import sys
import tempfile
m=runpy.run_path(str(Path(__file__).resolve().parents[1]/"package-public.py"))
markers=m["signatures"]()
def reject(label,fn):
    try:
        fn()
    except ValueError:
        print("rejected",label)
        return
    raise SystemExit("fail: "+label+" was accepted")
for v in ["C:\\Users\\Example\\AppData", "index.tsv"]:
    for enc in ("utf-8","utf-16-le","utf-16-be"):
        reject("personal marker "+enc,lambda:m["scan"]("safe.md",b"b"+v.encode(enc),markers))
for name in ("stage3.log","CompassTest.dll","游戏日志节选.txt","index.tsv","DSPGAME_Data/data.assets","../../readme.md"):
    reject("file "+name,lambda:m["scan"](name,b"",markers))
index=m["ROOT"]/"build/index.tsv"
if index.is_file():
    for line in index.read_text(encoding="utf-8-sig").splitlines():
        rel=line.split("\t")[1]
        try:
            m["scan"]("safe.md",rel.encode("utf-8"),markers)
        except ValueError:
            continue
        raise SystemExit("unrecognized catalog entry")
    print("rejected all original catalog relative paths")
p,loader=m["payloads"]()
with tempfile.TemporaryDirectory(dir=m["ROOT"]/"build") as td:
    d=Path(td)
    for key,val in p.items():m["write_archive"](d/key,val)
    sums=d/m["SUMS"]
    def refresh():
        sums.write_bytes(m["checksum_file"](d,p))
    refresh()
    sums.write_bytes(sums.read_bytes().replace(b"\n",b"\r\n"))
    m["validate"](d,p,loader)
    sums.write_bytes(sums.read_bytes()+sums.read_bytes().splitlines(keepends=True)[0])
    reject("duplicate checksum",lambda:m["validate"](d,p,loader))
    store=m["STORE"]
    m["write_archive"](d/store,{**p[store],m["MODPATH"]:p[m["PLUGIN"]][m["MANUAL"]]})
    refresh()
    reject("manual DLL in Thunderstore package despite matching ZIP checksum",lambda:m["validate"](d,p,loader))
    m["write_archive"](d/store,p[store])
    victim=m["PLUGIN"]
    m["write_archive"](d/victim,{**p[victim],"log-private.txt":b"x"})
    refresh()
    reject("extra ZIP entry",lambda:m["validate"](d,p,loader))
    m["write_archive"](d/victim,{**p[victim],m["MANUAL"]:b"unexpected binary"})
    refresh()
    reject("swapped plugin",lambda:m["validate"](d,p,loader))
print("Privacy negative tests OK")
