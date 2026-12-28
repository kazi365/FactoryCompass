"""Keeps out of this public repository what must not get in: files of the game, code taken from it, paths and names of this computer.

  python test/tools/guard.py          the files that are about to be committed (called by .githooks/pre-commit)
  python test/tools/guard.py --all    every file of the repository, also new ones that are not ignored

Turn the hook on once per clone:  git config core.hooksPath .githooks
"""
import os, re, subprocess, sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent.parent
MOST = 1_000_000
KINDS = ('.dll', '.exe', '.pdb', '.assets', '.ress', '.resource', '.unity3d', '.bundle', '.dsv', '.log', '.zip', '.7z', '.rar')
TABLES = {'vanilla.tsv', 'index.tsv', 'items.json', 'models.json', 'recipes.json', 'techs.json', 'themes.json', 'veins.json',
          'globalgamemanagers', 'level0', 'player.log', 'logoutput.log'}
PATHS = [(re.compile(rb'(?i)(?<![a-z0-9])[a-z]:[\\/]+users[\\/]+(?!(?:example|public)\b)[^\\/\s"\'<>|]+'), '本机的用户目录'),
         (re.compile(rb'(?i)(?<![\w.])(?:/mnt)?(?:/[a-z])?/(?:home|users)/(?!(?:example|public)\b)[a-z][\w.-]+/'), '本机的用户目录'),
         # the bytes from 0x80 on begin a letter that is not English
         (re.compile(rb'(?i)(?<![a-z0-9])[d-z]:[\\/]+[a-z0-9_\x80-\xff]|(?<![\w.:/)}\]*-])/(?:mnt/)?[d-z]/[a-z0-9_]+/[a-z0-9_]'), '本机路径')]
# stand-ins of a few lines for GameMain and LDB are our own, so those two are not here
CODE = re.compile(rb'// Token: 0x0|// Assembly-CSharp, Version=|Assembly location:|\b(?:class|struct) (?:PlanetFactory|BlueprintUtils|CargoTraffic|PlanetTransport|FactorySystem|PowerSystem|BuildTool_\w+|'
                  rb'(?:Assembler|Lab|Inserter|Miner|Station|Fractionator|Ejector|Silo|Storage|Tank|Splitter|PowerGenerator|PowerExchanger|Dispenser)Component)\b')
GENERIC = {'admin', 'administrator', 'windows', 'users', 'guest', 'runner', 'default', 'owner', 'player', 'gamer', 'desktop'}


def git(*args):
    r = subprocess.run(['git', '-C', str(REPO), *args], capture_output=True)
    if r.returncode and args[0] != 'config':
        sys.exit('git ' + args[0] + ': ' + r.stderr.decode('utf-8', 'replace'))
    return r.stdout


def private():
    """Names of this computer and its user: (what it is, the text). One that is public anyway: git config guard.public "name other"."""
    fine = GENERIC | set(git('config', 'guard.public').decode('utf-8', 'replace').casefold().split())
    mail = git('config', 'user.email').decode('utf-8', 'replace').strip()
    said = [('本机用户名', os.environ.get('USERNAME', '')), ('电脑名', os.environ.get('COMPUTERNAME', '')), ('邮箱', '' if 'noreply' in mail else mail)]
    return [(what, x) for what, x in said if len(x) >= 5 and x.casefold() not in fine]


def faults(name, data, names=()):
    """Why this file must not be published. Never repeats the private text itself."""
    base, out = name.rsplit('/', 1)[-1].lower(), []
    size = len(data)
    if b'\0' in data[:400]:  # two bytes a letter: without the empty ones it reads like any other text
        data = data.replace(b'\0', b'')
    if base.endswith(KINDS) or base in TABLES or base.startswith(('assembly-csharp', 'unityengine.')):
        out.append('这种文件不能放进仓库')
    if size > MOST:
        out.append(f'文件太大（{size // 1024} KB）')
    line = lambda at: data.count(b'\n', 0, at) + 1
    for rule, what in PATHS:
        m = rule.search(data)
        if m:
            out.append(f'第 {line(m.start())} 行有{what}')
            break
    m = CODE.search(data) if name.endswith(('.cs', '.in', '.txt', '.md')) else None
    if m:
        out.append(f'第 {line(m.start())} 行像是反编译的游戏源码')
    low = (name.encode() + b'\n' + data).lower()
    for what, text in names:
        m = re.search(rb'(?<![a-z0-9])' + re.escape(text.lower().encode()) + rb'(?![a-z0-9])', low)
        if m:
            out.append(f'第 {max(1, low.count(chr(10).encode(), 0, m.start()))} 行有{what}')
    return out


def main():
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    listed = lambda *a: [x for x in git(*a).decode('utf-8').split('\0') if x]
    if '--all' in sys.argv:
        files = {n: (REPO / n).read_bytes() for n in listed('ls-files', '-z', '-c', '-o', '--exclude-standard') if (REPO / n).is_file()}
    else:
        files = {n: git('show', ':' + n) for n in listed('diff', '--cached', '--name-only', '--diff-filter=ACMR', '-z')}
    names, bad = private(), 0
    for name, data in sorted(files.items()):
        for why in faults(name, data, names):
            bad += 1
            print(f'{name}：{why}')
    if bad:
        print('这是公开仓库，上面这些不能提交。')
        return 1
    print(f'{len(files)} 个文件里没有游戏文件、本机路径和个人信息')
    return 0


if __name__ == '__main__':
    sys.exit(main())
