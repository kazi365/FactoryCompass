"""Tries the parts of the flow that decide whether something may go on: the record of what passed, the scan of a commit and the list of steps."""
import os, re, shutil, stat, subprocess, sys, tempfile, time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE.parent / 'tools')]
import gate, guard
import plan_list as plan

done = 0


def check(ok, what):
    global done
    if not ok:
        sys.exit('FAILED ' + what)
    done += 1


def refused(call, what):
    try:
        call()
    except ValueError:
        return check(True, what)
    check(False, what)


def scan():
    slash = chr(92)
    names = [('电脑名', 'SAMPLE-PC')]
    why = lambda text, name='src/A.cs': guard.faults(name, text.encode(), names)
    for name in ('test/Assembly-CSharp.dll', 'x/vanilla.tsv', 'GameData/Items.json', 'a/resources.assets', 'save/last.dsv', 'b/Player.log'):
        check(why('', name), 'a file of the game: ' + name)
    for text in ('D:' + slash + 'games', 'C:' + slash + 'Users' + slash + 'someone' + slash + 'x', 'C:/Us' + 'ers/someone/x', '/ho' + 'me/someone/x', 'e:/' + 'repo', 'D:' + slash + '游戏' + slash + 'x', '/c/Us' + 'ers/someone/x', '/mnt/c/Us' + 'ers/someone/x', '/e/' + 'repo/x'):
        check(why('// ' + text), 'a path of this computer: ' + text)
    check(guard.faults('a.txt', ('D:' + slash + 'games').encode('utf-16'), names), 'a path in another encoding')
    check(why('// on sample-pc'), 'the name of the computer')
    check(not why('// on sample-pcs'), 'a longer word is no name')
    check(guard.faults('a.bin', 'SAMPLE-PC'.encode('utf-16-le'), names), 'the name of the computer in another encoding')
    check(all('sample' not in x.lower() for x in why('// on sample-pc')), 'the report repeats the name')
    check(why('// Tok' + 'en: 0x06000001'), 'code taken from the game')
    check(why('class Planet' + 'Factory {'), 'a class of the game')
    check(why('public struct Assembler' + 'Component {'), 'a structure of the game')
    check(why('x' * (guard.MOST + 1)), 'a large file')
    for text in ('https://example.com/a', 'C:' + slash + 'Program Files (x86)' + slash + 'Steam', 'C:' + slash + 'Users' + slash + 'Example' + slash + 'x', 'C:' + slash + 'Users' + slash + 'Public' + slash + 'x', 'static class GameMain {}', '/r:$managed'):
        check(not why(text), 'refuses what is fine: ' + text)


def record():
    at = Path(tempfile.mkdtemp(prefix='fc-gate-'))
    git = lambda *a: subprocess.run(['git', '-C', str(at), '-c', 'user.name=t', '-c', 'user.email=t@localhost', '-c', 'commit.gpgsign=false', '-c', 'core.hooksPath=none', *a], check=True, capture_output=True)
    put = lambda name, text: ((at / name).parent.mkdir(parents=True, exist_ok=True), (at / name).write_text(text, 'utf-8'))
    commit = lambda text: (git('add', '-A'), git('commit', '-q', '-m', text))
    file = at / 'build/gates.json'
    try:
        git('init', '-q')
        put('.gitignore', 'build/\n'); put('src/A.cs', '1'); put('README.md', 'a'); put('test/README.md', 'a'); commit('one')
        key = gate.state(at)
        check(key and not gate.passed('quick', at, file), 'nothing has passed yet')
        refused(lambda: gate.require('full', at, file), 'packs without a run')
        gate.record(key, 'medium', {'ok': True}, at, file)
        check(gate.passed('quick', at, file) and not gate.passed('full', at, file), 'a medium run covers the quick one and no full one')
        gate.record(key, 'full', {'ok': True}, at, file)
        check(gate.passed('medium', at, file) and gate.passed('quick', at, file) and gate.passed('full', at, file) and not gate.passed('release', at, file), 'a full run covers the quick one and no release')
        put('README.md', 'b'); put('test/README.md', 'b')
        check(gate.passed('full', at, file), 'open changes in a document')
        commit('two')
        check(gate.passed('full', at, file), 'a commit that changes documents alone')
        put('src/A.cs', '2')
        check(gate.state(at) is None and not gate.passed('full', at, file), 'code that is not committed')
        refused(lambda: gate.require('full', at, file), 'packs code that is not committed')
        commit('three')
        check(not gate.passed('full', at, file), 'other code')
        put('src/A.cs', '1'); commit('four')
        check(gate.passed('full', at, file), 'the same code again')
        put('src/B.cs', '1')
        check(gate.loose(at) == ['src/B.cs'], 'a new file')
        (at / 'src/B.cs').unlink()
        git('mv', 'src/A.cs', 'src/A.md')
        check(gate.state(at) is None, 'code renamed to a document')
        git('reset', '-q', '--hard')
        put('test/flow/baseline.json', '{}'); commit('five')
        check(gate.passed('full', at, file), 'the numbers to compare with are no code')
        gate.record(key, 'release', {'ok': True}, at, file)
        check(gate.passed('release', at, file), 'a release run')
        gate.record(key, 'quick', {'ok': False}, at, file, now=time.time() + 5)
        check(not gate.passed('release', at, file) and not gate.passed('quick', at, file), 'a later failure of any run')
        gate.record(key, 'quick', {'ok': True}, at, file, now=time.time() + 9)
        check(gate.passed('release', at, file), 'the failed run passed again')
        gate.record(key, 'release', {'ok': False}, at, file)
        check(not gate.passed('release', at, file), 'a release run that failed')
        refused(lambda: gate.require('release', at, file), 'packs after a release run that failed')
    finally:
        def free(call, path, _):
            os.chmod(path, stat.S_IWRITE); call(path)
        shutil.rmtree(at, onerror=free)


def steps():
    names = [n for n, _, _ in plan.QUICK + plan.LONG + plan.ALONE]
    check(len(names) == len(set(names)), 'two steps of one name')
    every = names + [kind + o['id'] for o in plan.QUICK_ORDERS + plan.SHOPS for kind in ('plan-', 'place-', 'sim-')]
    check(plan.ALWAYS <= set(names) and all(any(x.startswith(k) for x in every) for k in plan.QUICK_KNOWN), 'a name that is no step')
    ids = [n for n, _, _ in plan.LONG] + [o['id'] for o in plan.LONG_ORDERS + plan.REFUSED + plan.SHOPS] + [x[0] for x in plan.SWEEPS]
    check(len(ids) == len(set(ids)) and plan.MEDIUM <= set(ids), 'a name in the medium run that is no step of the full one')
    code = (HERE.parent / 'checks/DualTargetTests.cs').read_text('utf-8-sig')
    listed = {a[-1] for _, s, a in plan.QUICK + plan.LONG if s == 'DualTargetChecks'}
    check('verify-core' in plan.ALWAYS, 'the program that verify.ps1 starts is not seen by the recorder, so it runs every time')
    check(listed == set(re.findall(r'DualPart\("([\w-]+)"', code)), 'a part of DualTargetTests.cs that no run does')
    cases = re.search(r'var cases=new\[\]\{(.*?)\n        \};', (HERE.parent / 'checks/OddTechTests.cs').read_text('utf-8-sig').replace('\r', ''), re.S)[1].count('new{Item=')
    picked = sorted(int(i) for _, _, a in plan.QUICK if '-Odd' in a for i in a[a.index('-Cases') + 1].split(','))
    check(picked == list(range(cases)), 'a case of OddTechTests.cs that no run does')
    script = {p.stem for p in (HERE.parent / 'checks').glob('*.ps1')}
    check({s for _, s, _ in plan.QUICK + plan.LONG + plan.ALONE} <= script, 'a script that is not there')


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    scan(); record(); steps()
    print(f'Flow self test: {done} checks passed.')
