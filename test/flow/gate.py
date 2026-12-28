"""What the runs prove about a state of the code, and what must be there before a package is made.

A run counts for the files it was given and not for a commit: a change in the documents alone keeps what has passed.
"""
import hashlib, json, os, re, subprocess, time
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent.parent
FILE = REPO / 'build' / 'flow' / 'gates.json'
CODE = ('src', 'test', 'public', 'build.ps1')
# a longer run proves what a shorter one does
COVERS = {'quick': ('release', 'full', 'medium', 'quick'), 'medium': ('release', 'full', 'medium'), 'full': ('release', 'full'), 'release': ('release',)}
NAMES = {'quick': '快速测试', 'medium': '中等测试', 'full': '完整测试', 'release': '发版测试'}


def git(root, *args):
    r = subprocess.run(['git', '-C', str(root), '-c', 'core.quotepath=false', *args], capture_output=True, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
    if r.returncode:
        raise RuntimeError('git ' + args[0] + ': ' + r.stderr.decode('utf-8', 'replace')[:300])
    return r.stdout.decode('utf-8', 'replace')


def counts(name):
    """Documents, the page that shows a run and the numbers of the last version change no result."""
    return not name.endswith('.md') and not name.startswith('test/flow/page/') and name != 'test/flow/baseline.json'


def code_key(root=REPO, commit='HEAD'):
    """A mark for all code of a commit."""
    rows = [x for x in git(root, 'ls-tree', '-r', commit, '--', *CODE).splitlines() if counts(x.split('\t', 1)[1])]
    return hashlib.sha256('\n'.join(rows).encode()).hexdigest()[:20]


def loose(root=REPO):
    """Files of the code that differ from the commit. What such a run finds belongs to no commit."""
    names = [x[3:].strip('"') for x in git(root, 'status', '--porcelain', '-uall', '--no-renames', '--', *CODE).splitlines()]
    return [n for n in names if counts(n)]


def state(root=REPO):
    """The mark of the code as it is now, or None while something is not committed."""
    return None if loose(root) else code_key(root)


def load(file=FILE):
    try:
        return json.loads(file.read_text('utf-8'))
    except (OSError, ValueError):
        return {}


def record(key, mode, result, root=REPO, file=FILE, keep=60, now=None):
    """Note the outcome of a whole run. The last one of its kind counts, also when it failed."""
    all_ = load(file)
    all_.setdefault(key, {})[mode] = {'commit': git(root, 'rev-parse', '--short', 'HEAD').strip(), 'at': now or time.time(), **result}
    newest = sorted(all_, key=lambda k: max(r['at'] for r in all_[k].values()))[-keep:]
    file.parent.mkdir(parents=True, exist_ok=True)
    part = file.with_suffix('.part')  # a program that is killed here must not take the older records with it
    part.write_text(json.dumps({k: all_[k] for k in newest}, ensure_ascii=False, indent=1), 'utf-8')
    os.replace(part, file)


def passed(mode, root=REPO, file=FILE):
    """The newest run that proves this much about the current code, or None. A later failure of any run takes it back, until that run has passed."""
    key = state(root)
    runs = load(file).get(key, {}) if key else {}
    good = max((runs[m] for m in COVERS[mode] if m in runs and runs[m]['ok']), key=lambda r: r['at'], default=None)
    return good if good and not any(r['at'] > good['at'] and not r['ok'] for r in runs.values()) else None


def require(mode, root=REPO, file=FILE):
    """Stop unless the current code has passed."""
    left = loose(root)
    if left:
        raise ValueError(f'有 {len(left)} 个代码文件没有提交，不知道测的是哪一份：' + '、'.join(left[:5]))
    r = passed(mode, root, file)
    if not r:
        raise ValueError(f'当前代码没有通过的{NAMES[mode]}记录，先跑 python test/flow/flow.py {mode}。在别的电脑上跑过的，把那里的 build/flow/gates.json 复制过来')
    return r


def versions(root=REPO):
    """What does not agree about the version, ready to read. The first item is the version itself."""
    text = lambda n: (root / n).read_text('utf-8-sig')
    own = re.search(r'^VERSION = "([\d.]+)"', text('package-public.py'), re.M)[1]
    said = [(f'Assistant.cs 的 {name}', x) for name, x in re.findall(r'(Assembly\w*Version)\("([\d.]+)"\)', text('src/Core/Assistant.cs'))]
    said += [('Assistant.cs 的插件版本', x) for x in re.findall(r'BepInPlugin\("[^"]*","[^"]*","([\d.]+)"\)', text('src/Core/Assistant.cs'))]
    said += [('Updater.cs', x) for x in re.findall(r'PluginVersion = "([\d.]+)"', text('src/Core/Updater.cs'))]
    wrong = [f'{who} 是 {x}，打包脚本是 {own}' for who, x in said if x not in (own, own + '.0')]
    if len(said) != 5:
        wrong.append(f'源码里应该有 5 处版本号，找到 {len(said)} 处')
    for name in ('README.md', 'public/README.md'):
        first = re.search(r'^## (\d+\.\d+\.\d+)', text(name), re.M)
        if not first or first[1] != own:
            wrong.append(f'{name} 最上面的更新说明是 {first[1] if first else "空的"}，不是 {own}')
    tags = [t for t in git(root, 'tag', '--list', 'v*', '--sort=-v:refname').split()]
    if 'v' + own in tags and git(root, 'rev-list', '-n1', 'v' + own).strip() != git(root, 'rev-parse', 'HEAD').strip():
        wrong.append(f'{own} 已经发过了，要换一个新的版本号')
    before = next((t for t in tags if t != 'v' + own), None)
    if before and not git(root, 'diff', '--name-only', before, '--', 'public/features.txt').strip():
        wrong.append(f'public/features.txt 从 {before} 起没有改过')
    return own, wrong


def in_game(root=REPO):
    """The checks in the game that have not passed, from the table in docs/InGame.md: (what, result)."""
    rows = [[c.strip() for c in x.strip().strip('|').split('|')] for x in (root / 'docs/InGame.md').read_text('utf-8-sig').splitlines() if x.startswith('|')]
    at = next((i for i, r in enumerate(rows) if '结果' in r and '要看到什么' in r), None)
    if at is None:
        raise ValueError('docs/InGame.md 里没有清单')
    what, result = rows[at].index('要看到什么'), rows[at].index('结果')
    return [(r[what], r[result]) for r in rows[at + 1:] if len(r) > result and not set(r[0]) <= set('-: ') and r[result] != '通过']
