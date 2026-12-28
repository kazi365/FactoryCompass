#!/usr/bin/env python3
"""All offline tests in one command, with a page that shows them while they run.

  python test/flow/flow.py                 open the page and start runs from there
  python test/flow/flow.py quick           compile, the short checks and six orders simulated
  python test/flow/flow.py medium          a quarter of the full run, while the layout or the shops are being worked on
  python test/flow/flow.py full            every check and the large orders as well
  python test/flow/flow.py quick --ref origin/main     test a commit instead of the working tree
  python test/flow/flow.py full --only white-1000,Ui   only these jobs and what they need
  python test/flow/flow.py full --fresh    run everything again, also what has not changed since it passed
  python test/flow/flow.py release         before a release: the version numbers, everything again, and what is left to check in the game
  python test/flow/flow.py gate            what has passed for the code as it is now

Needs the game's own files, which must never be put into this repository. See README.md beside this file.
"""
import argparse, ctypes, gzip, hashlib, io, json, os, re, shutil, struct, subprocess, sys, tarfile, threading, time, urllib.error, urllib.request, webbrowser
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from types import SimpleNamespace

import gate
import plan_list as plan

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
WORK = REPO / 'build' / 'flow'
QUIET = 0x08000000 | 0x00004000  # no window, below normal priority


def fast_cores():
    """Keep this program and all it starts off the cores without the large cache. Newer laptops have two of them for the background;
    a step that lands there takes several times as long. Returns how many are left."""
    k, need = ctypes.windll.kernel32, ctypes.c_ulong(0)
    k.GetCurrentProcess.restype = ctypes.c_void_p
    k.GetLogicalProcessorInformationEx(2, None, ctypes.byref(need))  # 2: caches
    buf, at, mask = ctypes.create_string_buffer(max(1, need.value)), 0, 0
    if k.GetLogicalProcessorInformationEx(2, buf, ctypes.byref(need)):
        while at < need.value:
            size, level = struct.unpack_from('<I', buf, at + 4)[0], buf[at + 8][0]
            if level == 3:
                mask |= struct.unpack_from('<Q', buf, at + 40)[0]
            at += size
    if mask.bit_count() >= 4 and k.SetProcessAffinityMask(ctypes.c_void_p(k.GetCurrentProcess()), ctypes.c_size_t(mask)):
        return mask.bit_count()
    return os.cpu_count() or 4


CORES = fast_cores()


def begin(args, **how):
    """Start a program that may use every core. Windows takes one without a window for background work and keeps it on the economical cores: half
    of the steps then waited for eight busy ones while the six fast ones had little to do. The low priority still lets everything else go first."""
    p = subprocess.Popen([str(a) for a in args], creationflags=QUIET, **how)
    state = struct.pack('<3I', 1, 1, 0)  # version, the limit on speed, off
    ctypes.windll.kernel32.SetProcessInformation(ctypes.c_void_p(int(p._handle)), 4, state, len(state))  # 4: power throttling
    return p


PARTS = ('flow.py', 'plan_list.py', 'gate.py')


def find_game(given):
    for p in [given, os.environ.get('DSP_GAME'), REPO.parent / 'dsp-game-ref']:
        if p and (Path(p) / 'DSPGAME_Data/Managed/Assembly-CSharp.dll').exists():
            return Path(p).resolve()
    sys.exit('没有找到游戏文件：用 --game 指定含有 DSPGAME_Data/Managed 的目录，说明见 test/flow/README.md')


def find_data(game):
    for p in [os.environ.get('DSP_DATA'), game / 'GameData', game / 'GameData-v3', game / 'Sim/data']:
        if p and (Path(p) / 'Items.json').exists() and (Path(p) / 'Models.json').exists():
            return Path(p)
    sys.exit('没有找到导出的游戏数据（Items.json、Models.json 等），说明见 test/flow/README.md')


def find_pwsh():
    for p in [os.environ.get('PWSH'), shutil.which('pwsh'), REPO.parent / 'tools/pwsh7/pwsh.exe']:
        if p and Path(p).exists():
            return str(p)
    sys.exit('没有找到 PowerShell 7（pwsh），可以用环境变量 PWSH 指定')


def free_gb():
    class Status(ctypes.Structure):
        _fields_ = [('size', ctypes.c_ulong), ('load', ctypes.c_ulong)] + [(n, ctypes.c_ulonglong) for n in ('total', 'free', 'pt', 'pf', 'vt', 'vf', 'ex')]
    s = Status(); s.size = ctypes.sizeof(s)
    ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(s))
    return min(s.free, s.pf) / 2**30


def git(*args, raw=False):
    r = subprocess.run(['git', '-C', str(REPO), *args], capture_output=True, creationflags=QUIET)
    if r.returncode:
        raise RuntimeError('git ' + args[0] + ': ' + r.stderr.decode('utf-8', 'replace')[:300])
    return r.stdout if raw else r.stdout.decode('utf-8', 'replace').strip()


def put(path, data):
    """Write only what changed, so that time stamps and the virus scanner stay quiet."""
    if path.exists() and path.stat().st_size == len(data) and path.read_bytes() == data:
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    return True


def tree_files(ref):
    if ref:
        with tarfile.open(fileobj=io.BytesIO(git('archive', '--format=tar', ref, raw=True))) as t:
            return {m.name: t.extractfile(m).read() for m in t.getmembers() if m.isfile()}
    names = [n for n in git('ls-files', '-z', '-c', '-o', '--exclude-standard').split('\0') if n and not n.startswith('test/flow/')]
    return {n: (REPO / n).read_bytes() for n in names if (REPO / n).is_file()}


ONLY = ('OptimizationChecks', 'verify', 'EarlySupplyChecks')


def only_switch(text):
    """Some scripts run several groups in a row. Give the copy -Only, so the groups can run side by side."""
    text = re.sub(r'(?m)^param\(', "param([string]$Only='',", text, count=1)
    text = re.sub(r'(?m)^(\s*)(\[(\w+Tests)\]::(\w+)\([^\r\n]*\))\s*$', r"\1if(!$Only -or $Only -eq '\3.\4'){\2}", text)
    # own file names for every copy, and the same optimised code the plugin is built with
    text = text.replace("'LayoutTests.dll'", '"LayoutTests-$PID.dll"').replace('"$name.exe"', '"$name-$PID.exe"')
    return text if '/optimize+' in text else text.replace('/target:library', '/optimize+ /target:library')


def sync_tree(ref):
    tree = WORK / 'tree'
    files = tree_files(ref)
    for name in files:
        if name.startswith('test/') and name.endswith(tuple(f'/{n}.ps1' for n in ONLY)):
            files[name] = only_switch(files[name].decode('utf-8-sig')).encode('utf-8-sig')
    changed = sum(put(tree / n, d) for n, d in files.items())
    gone = 0
    for top in ('src', 'test', 'public'):
        for p in (tree / top).rglob('*'):
            if p.is_file() and p.relative_to(tree).as_posix() not in files:
                p.unlink(); gone += 1
    commit = git('rev-parse', '--short', ref or 'HEAD')
    tag = git('tag', '--points-at', ref or 'HEAD').split()
    commit = f'{tag[0]}（{commit}）' if tag else commit
    dirty = not ref and any(not line.endswith(' test/flow/') for line in git('status', '--porcelain').splitlines())
    return True, f'{commit}{" 加上未提交的改动" if dirty else ""}，{len(files)} 个文件，更新了 {changed + gone} 个'


def digest(paths):
    h = hashlib.sha256()
    for p in paths:
        h.update(p.name.encode()); h.update(p.read_bytes())
    return h.hexdigest()[:16]


def sheet_key(folder):
    """What is drawn on the sheets of a folder. Two runs differ only in the time of saving and what is summed up from it."""
    h = hashlib.sha256()
    for p in sorted(folder.glob('*.txt')):
        head, body, _ = p.read_text('utf-8').split('"')
        head = head.split(','); head[8] = ''
        rows = p.with_suffix('.rows')
        shelf = p.with_suffix('.shelf')
        if shelf.exists():
            h.update(shelf.read_bytes())
        h.update('\n'.join([p.name, ','.join(head), body, *(rows.read_text('utf-8').splitlines()[1:] if rows.exists() else [])]).encode())
    return h.hexdigest()


class Kept:
    """What has passed, stored under everything it depends on. The planner and the simulator give the same answer to the same input, so a step
    whose input has not changed need not run again. A failure is never kept."""
    at = WORK / 'kept'

    @staticmethod
    def key(*parts):
        return hashlib.sha256(json.dumps(parts, sort_keys=True, default=str).encode()).hexdigest()[:32]

    @classmethod
    def find(cls, key):
        r = load(cls.at / key / 'kept.json', None)
        if r is not None:
            os.utime(cls.at / key)
        return r

    @classmethod
    def put(cls, key, value, folder=None):
        at = cls.at / key
        try:
            shutil.rmtree(at, ignore_errors=True)
            at.mkdir(parents=True, exist_ok=True)
            if folder:
                shutil.copytree(folder, at / 'files', dirs_exist_ok=True)
            save(at / 'kept.json', value)  # last: without it the rest does not count
        except OSError:
            pass  # only costs the time it would have saved

    @classmethod
    def files(cls, key, folder):
        shutil.copytree(cls.at / key / 'files', folder, dirs_exist_ok=True)

    @classmethod
    def tidy(cls, days=14):
        for p in cls.at.glob('*'):
            if p.is_dir() and time.time() - p.stat().st_mtime > days * 86400:
                shutil.rmtree(p, ignore_errors=True)


class Ran:
    """Which methods of the planner a passed step ran. While those are the same, it gives the same answer, whatever else has changed in the planner."""
    at = WORK / 'kept'

    @classmethod
    def file(cls, key):
        return cls.at / key / 'ran.gz'

    @classmethod
    def lists(cls, key):
        try:
            return json.loads(gzip.decompress(cls.file(key).read_bytes()))
        except (OSError, ValueError):
            return []

    @staticmethod
    def mark(names, marks):
        return Kept.key([[n, marks.get(n, '')] for n in names])

    @classmethod
    def find(cls, key, marks):
        """The keys under which this step may have been kept."""
        return [Kept.key(key, cls.mark(names, marks)) for names in cls.lists(key)]

    @classmethod
    def put(cls, key, names, marks):
        old = [x for x in cls.lists(key) if x != names]
        try:
            cls.file(key).parent.mkdir(parents=True, exist_ok=True)
            cls.file(key).write_bytes(gzip.compress(json.dumps([names, *old][:6]).encode()))
        except OSError:
            pass
        return Kept.key(key, cls.mark(names, marks))


class Simulator:
    """A program that has read the game's tables and runs one scene after another. Reading them takes longer than most scenes."""
    MOST_GB = 1.5  # what a scene leaves behind adds up, so a program that has grown this large makes room for a new one

    def __init__(self, run, args):
        self.run, self.dead = run, False
        with open(run.dir / 'log' / 'simulators.txt', 'ab') as f:
            self.p = begin(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=f, cwd=run.dir,
                           env={**os.environ, 'DOTNET_gcConcurrent': '0', 'NO_COLOR': '1'})
        with run.lock:
            run.procs.add(self.p)
        self.ready = self.answer(120) == 'READY'

    def answer(self, limit):
        """The next line, or nothing when the program has ended or took too long."""
        late = threading.Timer(limit, kill, (self.p,))
        late.start()
        try:
            return self.p.stdout.readline().decode('utf-8', 'replace').strip()
        finally:
            late.cancel()

    def scene(self, job, call, args, env, limit):
        """Returns the exit code of the scene, None when the program did not live to give one."""
        log, before = self.run.dir / 'log' / (job.id + '.txt'), cpu_seconds(self.p)
        ask = {'call': call, 'args': [str(a) for a in args] + [''] * (3 - len(args)), 'env': env, 'log': str(log)}
        try:
            self.p.stdin.write(json.dumps(ask).encode() + b'\n'); self.p.stdin.flush()
            said = self.answer(limit)
        except OSError:
            said = ''
        job.cpu += max(0, cpu_seconds(self.p) - before)
        if not said.startswith('DONE '):
            self.dead = True
            return None
        return int(said[5:])

    def end(self):
        try:
            self.p.stdin.close(); self.p.wait(10)
        except (OSError, subprocess.TimeoutExpired):
            kill(self.p)
        self.p.stdout.close()
        with self.run.lock:
            self.run.procs.discard(self.p)


class Job:
    """One step. `work` returns (ok, note), with None for a step that has nothing to do; `needs` are the steps that must have passed before it, `after` those that only must be over.
    `solo` steps run at the very end, one at a time. An `alone` step that failed beside the others gets a second try there."""
    def __init__(self, id, group, title, work, needs=(), weight=1, alone=False, order=None, after=(), solo=False):
        self.id, self.group, self.title, self.work = id, group, title, work
        self.needs, self.after, self.weight, self.alone, self.order = list(needs), list(after), weight, alone, order
        self.status, self.note, self.begun, self.seconds = 'wait', '', None, None
        self.solo = solo
        self.slow, self.cpu = '', 0  # why it took too long, when it did, and the seconds of processor time
        self.kept = False  # the result of an earlier run, nothing in it has changed

    def view(self, now, usual):
        spent = self.seconds if self.seconds is not None else (now - self.begun if self.begun else 0)
        return {'id': self.id, 'group': self.group, 'title': self.title, 'status': self.status, 'note': self.note,
                'seconds': round(spent, 1), 'usual': usual.get(self.id), 'order': self.order, 'kept': self.kept, 'slow': self.slow}


class Run:
    """The jobs of one run. Starts what is ready as long as cores and memory are free."""
    def __init__(self, tools, mode, ref='', only=(), fresh=False, first=False):
        self.t, self.mode, self.ref, self.fresh, self.first = tools, mode, ref, fresh or mode == 'release', first
        self.whole, self.proves = not only and not ref, None  # the mark of the code when the run stands for all of it
        self.worry = set(load(WORK / 'failed.json', []))  # failed last time, so they go first
        self.marks, self.seen = None, None  # a mark for every method of the planner, and the recorder that lists those a step ran
        self.units = None  # the planner files of this version; without them nothing is taken from an earlier run
        self.id = time.strftime('%y%m%d-%H%M%S')
        self.dir = WORK / 'runs' / self.id
        (self.dir / 'log').mkdir(parents=True, exist_ok=True)
        (self.dir / 'out').mkdir(exist_ok=True)
        self.started, self.finished, self.version = time.time(), None, ''
        self.stop, self.lock, self.wake = False, threading.Lock(), threading.Condition()
        self.procs, self.orders, self.results = set(), {}, {}
        self.idle, self.simulator = [], []  # simulators without work, and how one is started
        self.usual, self.usual_cpu = load(WORK / 'usual.json', {}), load(WORK / 'usual-cpu.json', {})
        self.jobs = []
        build(self, mode)
        if only:
            keep = {j.id for j in self.jobs if any(j.id == o or j.order == o for o in only)}
            unknown = [o for o in only if not any(o in (j.id, j.order) for j in self.jobs)]
            if unknown:
                raise ValueError('没有这些步骤：' + ' '.join(unknown))
            by = {j.id: j for j in self.jobs}
            todo = list(keep)
            while todo:
                job = by[todo.pop()]
                for n in job.needs + job.after:
                    if n not in keep:
                        keep.add(n); todo.append(n)
            self.jobs = [j for j in self.jobs if j.id in keep]
            self.orders = {k: v for k, v in self.orders.items() if any(j.order == k for j in self.jobs)}

    def command(self, job, args, env=None, limit=900, log=''):
        """Run one program, keep its output in the log of the job. Returns (exit code, text)."""
        log = self.dir / 'log' / ((log or job.id) + '.txt')
        with open(log, 'ab') as f:
            p = begin(args, stdout=f, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                      cwd=self.dir, env={**os.environ, 'DOTNET_gcConcurrent': '0', 'NO_COLOR': '1', **(env or {})})
            with self.lock:
                self.procs.add(p)
            try:
                p.wait(limit)
                job.cpu += cpu_seconds(p)
            except subprocess.TimeoutExpired:
                kill(p)
                f.write(f'\nstopped after {limit} s\n'.encode())
            finally:
                with self.lock:
                    self.procs.discard(p)
        return p.returncode, text_of(log)

    def pwsh(self, job, script, *args, env=None, limit=900, log=''):
        return self.command(job, [self.t.pwsh, '-NoProfile', '-NonInteractive', '-File', script, *args], env, limit, log)

    def scene(self, job, call, *args, env=None, limit=900):
        """Run one scene in a simulator that has nothing else to do. Returns (exit code, text) like `command`."""
        with self.lock:
            s = self.idle.pop() if self.idle else None
        s = s or Simulator(self, self.simulator)
        code = s.scene(job, call, args, env or {}, limit) if s.ready else None
        text = text_of(self.dir / 'log' / (job.id + '.txt'))
        if code is None or self.stop or memory_gb(s.p) > s.MOST_GB or free_gb() < 3:
            s.end()
        else:
            with self.lock:
                self.idle.append(s)
        return (1, text or '模拟程序中途停了，见 log/simulators.txt') if code is None else (code, text)

    def dismiss(self):
        """End the simulators without work."""
        with self.lock:
            idle, self.idle = self.idle, []
        for s in idle:
            s.end()

    def reuse(self, job, key):
        """The kept result of this input, or None when the step has to run."""
        r = None if self.fresh or not key else Kept.find(key)
        job.kept = r is not None
        return r

    def reuse_ran(self, job, key):
        """The same for a step that runs the planner: (result, the key it was kept under)."""
        for k in Ran.find(key, self.marks) if key and self.marks and not self.fresh else []:
            r = self.reuse(job, k)
            if r is not None:
                return r, k
        return None, None

    def recorder(self, job):
        """Settings for a program that runs the planner: list its methods, and compile each once instead of twice, which takes a third less time.
        A planner that sees two cores starts no helpers. A dozen steps with five helpers each only got in each other's way and needed half as
        much processor time again. The sheets are the same, which `Parallel` checks with the helpers at work."""
        env = {'DOTNET_TieredCompilation': '0'}
        if job.id not in plan.THREADS:
            env['DOTNET_PROCESSOR_COUNT'] = '2'
        if self.marks and self.seen:
            (self.dir / 'seen').mkdir(exist_ok=True)
            env.update(DOTNET_STARTUP_HOOKS=str(self.seen), FC_SEEN=str(self.dir / 'seen' / job.id))
        return env

    def ran(self, job, key):
        """The key to keep the result of this step under, or None when nothing reliable was recorded."""
        names = {x for f in (self.dir / 'seen').glob(job.id + '.*') for x in f.read_text('utf-8').splitlines()} if key and self.marks else ()
        return Ran.put(key, sorted(names), self.marks) if len(names) > 50 else None

    def work(self, job):
        try:
            ok, note = job.work(job)
        except Exception as e:
            ok, note = False, f'{type(e).__name__}: {e}'
        with self.wake:
            if not ok and job.alone and not job.solo and not self.stop:
                job.solo, job.status, job.begun, job.note = True, 'wait', None, '和别的一起跑时没过，最后单独再跑一次'
                self.wake.notify_all()
                return
            job.seconds = time.time() - job.begun
            job.status = 'stopped' if self.stop and not ok else 'ok' if ok else 'skip' if ok is None else 'bad'
            job.note = note
            job.slow = self.too_long(job)
            self.wake.notify_all()

    def too_long(self, job):
        """Says when a step takes much longer than it did, or too long for a run that people wait for. In processor time: by the clock every
        step gets slower when the others keep the computer busy."""
        if job.status != 'ok' or job.kept or job.group in ('准备', '编译'):
            return ''
        before = self.usual_cpu.get(job.id)
        if before and job.cpu > max(before * 1.5, before + 10):
            return f'算了 {job.cpu:.0f} 秒，上次 {before:.0f} 秒'
        most = next((n for name, n in plan.QUICK_KNOWN.items() if job.id.startswith(name)), plan.QUICK_MOST)
        return f'算了 {job.cpu:.0f} 秒，快速测试里每步最多 {most} 秒' if self.mode == 'quick' and job.cpu > most else ''

    def note_gate(self):
        """Keep what a whole run proved, unless the code or this program changed under it."""
        bad = any(j.status == 'bad' for j in self.jobs)  # counts also when the run stopped there
        if self.proves and (bad or not self.stop) and self.proves == gate.state() and loaded == digest(HERE / n for n in PARTS):
            gate.record(self.proves, self.mode, {'ok': self.ok, 'seconds': round(self.finished - self.started), 'steps': len(self.jobs), 'kept': sum(j.kept for j in self.jobs),
                                                 'bad': [j.id for j in self.jobs if j.status != 'ok'], 'known': [o['id'] for o in self.orders.values() if o.get('known')],
                                                 'slow': [j.id for j in self.jobs if j.slow]})

    def go(self):
        busy = lambda: [j for j in self.jobs if j.status == 'run']
        # how long everything takes that hangs on a job, itself included: the longest chain goes first
        reach = {}
        for j in reversed(self.jobs):
            reach[j.id] = self.usual.get(j.id, 30) + max((reach.get(x.id, 0) for x in self.jobs if j.id in x.needs + x.after), default=0)
        worry = set(self.worry)
        for j in reversed(self.jobs):  # and so do the steps before them
            if j.id in worry:
                worry.update(j.needs)
        with self.wake:
            while True:
                if self.first and not self.stop and any(j.status == 'bad' for j in self.jobs):
                    threading.Thread(target=self.cancel, daemon=True).start()
                    self.stop = True
                state = {j.id: j.status for j in self.jobs}
                waiting = [j for j in self.jobs if j.status == 'wait']
                if self.stop:
                    for j in waiting:
                        j.status, j.note = 'skip', '已停止'
                    waiting = []
                for j in waiting:
                    if any(state[n] in ('bad', 'skip', 'stopped') for n in j.needs):
                        j.status, j.note = 'skip', '前一步没有通过'
                ready = [j for j in waiting if j.status == 'wait' and all(state[n] == 'ok' for n in j.needs) and not any(state[n] in ('wait', 'run') for n in j.after)]
                # second tries come at the very end, by themselves
                ready.sort(key=lambda j: (j.solo, j.group != '编译', j.id not in worry, -reach[j.id]))  # code that does not compile should show at once
                for j in ready:
                    now = busy()
                    if j.solo and (now or len(waiting) > sum(x.solo for x in waiting)) or any(x.solo for x in now):
                        continue
                    if now and sum(x.weight for x in now) + j.weight > CORES - 1 or now and free_gb() < 1.5:
                        break  # and nothing smaller goes ahead, or a step that needs several cores would wait until all others are done
                    j.status, j.begun = 'run', time.time()
                    threading.Thread(target=self.work, args=(j,), daemon=True).start()
                if not busy() and not any(j.status == 'wait' for j in self.jobs):
                    break
                self.wake.wait(1.0)
        self.finished = time.time()
        self.dismiss()
        for j in self.jobs:
            if j.status == 'ok' and not j.kept:
                self.usual[j.id], self.usual_cpu[j.id] = round(j.seconds, 1), round(j.cpu, 1)
        save(WORK / 'usual.json', self.usual); save(WORK / 'usual-cpu.json', self.usual_cpu)
        over = {j.id for j in self.jobs if j.status in ('ok', 'bad')}
        save(WORK / 'failed.json', sorted(self.worry - over | {j.id for j in self.jobs if j.status == 'bad'}))
        save(self.dir / 'summary.json', self.view())
        self.note_gate()

    def cancel(self):
        self.stop = True
        with self.lock:
            for p in list(self.procs):
                kill(p)
        with self.wake:
            self.wake.notify_all()

    @property
    def ok(self):
        return all(j.status == 'ok' for j in self.jobs)

    def view(self):
        now = self.finished or time.time()
        jobs = [j.view(now, self.usual) for j in self.jobs]
        total = sum(self.usual.get(j.id, 20) for j in self.jobs)
        done = sum(self.usual.get(j.id, 20) * (1 if j.status not in ('wait', 'run') else min(.95, (now - j.begun) / max(1, self.usual.get(j.id, 20))) if j.begun else 0) for j in self.jobs)
        return {'run': self.id, 'mode': self.mode, 'ref': self.ref, 'version': self.version, 'started': self.started, 'finished': self.finished,
                'seconds': round(now - self.started, 1), 'ok': self.ok, 'stopped': self.stop, 'progress': round(done / total, 3) if total else 1,
                'jobs': jobs, 'orders': [self.order_view(o) for o in self.orders.values()]}

    def order_view(self, o):
        base = self.t.baseline.get(o['id'])
        return {k: o.get(k) for k in ('id', 'title', 'item', 'rate', 'late', 'zone', 'minutes', 'plan', 'stand', 'result')} | {'place': plan.ZONES[o['zone']], 'drone': int(o['env'].get('SIM_CARRY', 200)), 'base': base}


def kill(p):
    subprocess.run(['taskkill', '/T', '/F', '/PID', str(p.pid)], capture_output=True, creationflags=QUIET)


def cpu_seconds(p):
    """Processor time of a program that has ended, without those it started."""
    t = [ctypes.c_ulonglong() for _ in range(4)]
    ok = ctypes.windll.kernel32.GetProcessTimes(ctypes.c_void_p(int(p._handle)), *map(ctypes.byref, t))
    return (t[2].value + t[3].value) / 1e7 if ok else 0


def memory_gb(p):
    """What a running program has claimed for itself."""
    class Counters(ctypes.Structure):
        _fields_ = [('cb', ctypes.c_ulong), ('faults', ctypes.c_ulong)] + [(n, ctypes.c_size_t) for n in ('peak', 'set', 'a', 'b', 'c', 'd', 'private', 'e')]
    c = Counters(); c.cb = ctypes.sizeof(c)
    return c.private / 2**30 if ctypes.windll.kernel32.K32GetProcessMemoryInfo(ctypes.c_void_p(int(p._handle)), ctypes.byref(c), c.cb) else 0


def text_of(path):
    data = path.read_bytes() if path.exists() else b''
    for code in ('utf-8', 'gbk'):
        try:
            return re.sub(r'\x1b\[[0-9;]*m', '', data.decode(code))
        except UnicodeDecodeError:
            pass
    return data.decode('utf-8', 'replace')


def load(path, other):
    try:
        return json.loads(Path(path).read_text('utf-8'))
    except (OSError, ValueError):
        return other


def save(path, value):
    path = Path(path); path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, indent=1), 'utf-8')


class Tools:
    def __init__(self, game=None):
        self.game = find_game(game)
        self.managed = self.game / 'DSPGAME_Data/Managed'
        self.fixture = self.game / 'vanilla.tsv'
        self.data, self.pwsh = find_data(self.game), find_pwsh()
        self.csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
        self.baseline = load(HERE / 'baseline.json', {}).get('orders', {})
        # the game a result was found with: its code, the recipes, the exported tables and the data files
        self.key = Kept.key(digest([self.fixture, self.managed / 'Assembly-CSharp.dll', self.managed / 'UnityEngine.CoreModule.dll']),
                            [(f.name, f.stat().st_size, f.stat().st_mtime_ns) for d in (self.data, self.managed.parent) for f in sorted(d.glob('*')) if f.is_file()])


def build(run, mode):
    """Fill run.jobs for the mode: quick, medium, full or release, which is a full run that takes nothing from an earlier one."""
    full = mode in ('full', 'release')
    wanted = lambda name: full or mode == 'medium' and name in plan.MEDIUM
    t, tree, engine, bins, stubs = run.t, WORK / 'tree', WORK / 'engine', WORK / 'bin', WORK / 'stubs'
    add = lambda *a, **k: run.jobs.append(Job(*a, **k))

    def sources(job):
        run.proves = gate.state() if run.whole else None
        ok, run.version = sync_tree(run.ref)
        where = next((d for d in (tree / 'test/checks', tree / 'test') if (d / 'ResolveSources.ps1').is_file()), None)
        if where:
            code, text = run.command(job, [t.pwsh, '-NoProfile', '-NonInteractive', '-Command', f". '{where / 'ResolveSources.ps1'}'; (Get-FactorySources).Units"])
            files = [Path(x.strip()) for x in text.splitlines() if x.strip()]
            if code == 0 and files and all(f.is_file() for f in files):
                # listed once, because some checks put files there for a moment
                run.near = [f for top in ('src', 'test') for f in (tree / top).rglob('*') if f.is_file()]
                run.units = files
        return ok, run.version

    def depends(script):
        """The planner files, and all files of src and test that the script names, also by way of another script."""
        if not run.units:
            return None
        near = run.near
        found, todo = {}, [script]
        while todo:
            f = todo.pop()
            if f in found:
                continue
            found[f] = True
            if f.suffix == '.ps1' and f.name != 'ResolveSources.ps1':
                words = set(re.findall(r'[\w.-]+', f.read_text('utf-8-sig')))
                words |= {w.split('.')[-1] for w in words}  # ByName.PlanningView
                todo += [x for x in near if x.name in words or x.stem in words]
        # The planner itself counts by the methods that a step ran. What the compiler may leave out is not in the marks, so such a file counts whole.
        whole = [f for f in sorted({*found, *run.units}) if f not in run.units or re.search(rb'^\s*#if', f.read_bytes(), re.M)]
        return Kept.key('ran', digest(sorted((HERE / 'seen').glob('*.*'))), [[f.name, hashlib.sha256(f.read_bytes()).hexdigest()] for f in whole])

    def simulator_key():
        return Kept.key(digest(sorted((HERE / 'sim').glob('*.*'))), (engine / 'built.txt').read_text(), t.key)

    def stand_in(job):
        """Unity without the engine: the game's own program runs on it, outside the game."""
        parts = [*sorted((HERE / 'engine').glob('*.*')), t.managed / 'Assembly-CSharp.dll', t.managed / 'UnityEngine.CoreModule.dll']
        key, mark = digest(parts), engine / 'built.txt'
        if mark.exists() and mark.read_text() == key and (engine / 'run/Assembly-CSharp.dll').exists():
            return True, '沿用上次的'
        engine.mkdir(parents=True, exist_ok=True)
        steps = [[sys.executable, '-I', '-B', HERE / 'engine/patch.py', t.managed, engine / 'ref', engine / 'none.txt'],
                 [t.pwsh, '-NoProfile', '-NonInteractive', '-File', HERE / 'engine/fake.ps1', '-Source', HERE / 'engine', '-Out', engine],
                 [sys.executable, '-I', '-B', HERE / 'engine/patch.py', t.managed, engine / 'run', engine / 'impl.txt', t.managed / 'Assembly-CSharp.dll']]
        for s in steps:
            code, text = run.command(job, s)
            if code:
                return False, tail(text)
        mark.write_text(key)
        return True, '重新生成'

    def plugin(job):
        """The whole plugin against stand-ins of BepInEx and Harmony. Only proves that it compiles; never hand this file out."""
        for name, extra in (('BepInEx', ['UnityEngine.CoreModule', 'UnityEngine']), ('Harmony', [])):
            out = stubs / ('BepInEx.dll' if name == 'BepInEx' else '0Harmony.dll')
            if out.exists() and out.stat().st_mtime > (HERE / f'stubs/{name}.cs').stat().st_mtime:
                continue
            stubs.mkdir(parents=True, exist_ok=True)
            refs = [f'/r:{t.managed}\\{n}.dll' for n in ['mscorlib', 'System', 'System.Core', 'netstandard', *extra]]
            code, text = run.command(job, [t.csc, '/nologo', '/utf8output', '/noconfig', '/nostdlib+', '/target:library', *refs, f'/out:{out}', HERE / f'stubs/{name}.cs'])
            if code:
                return False, tail(text)
        code, text = run.pwsh(job, tree / 'build.ps1', '-GameRoot', t.game, '-BepInExCore', stubs, '-Public')
        dll = tree / 'build/public/FactoryCompass.dll'
        return (True, f'{dll.stat().st_size // 1024} KB') if code == 0 and dll.exists() else (False, tail(text))

    def methods(job):
        """A mark for every method of the plugin."""
        out = run.dir / 'methods.txt'
        code, text = run.pwsh(job, HERE / 'seen/seen.ps1', '-Bin', bins, '-Managed', t.managed, '-Stubs', stubs, '-Dll', tree / 'build/public/FactoryCompass.dll', '-Out', out)
        tool = re.search(r'^TOOL (.+)$', text, re.M)
        if code or not tool or not out.exists():
            return False, tail(text)
        run.seen, run.marks = Path(tool[1].strip()), dict(x.split('\t') for x in out.read_text('utf-8').splitlines())
        return True, f'{len(run.marks)} 个方法'

    def planner(job):
        code, text = run.pwsh(job, HERE / 'plan/plan.ps1', '-Tree', tree, '-Managed', t.managed, '-Fixture', t.fixture, '-Bin', bins)
        return code == 0, '' if code == 0 else tail(text)

    # the whole path, because the program starts in the folder of the run
    run.simulator = [t.pwsh, '-NoProfile', '-NonInteractive', '-File', HERE / 'sim/sim.ps1', '-Managed', t.managed, '-Engine', engine, '-Data', t.data, '-Bin', bins, '-Call', 'Serve']

    def simulator(job):
        code, text = run.pwsh(job, HERE / 'sim/sim.ps1', '-Managed', t.managed, '-Engine', engine, '-Data', t.data, '-Bin', bins, '-Call', 'Ready')
        return code == 0, '' if code == 0 else tail(text)

    def verdict(job):
        """The rule that decides whether an order keeps its rate, tried on lines that do and lines that do not."""
        code, text = run.pwsh(job, HERE / 'sim/sim.ps1', '-Managed', t.managed, '-Engine', engine, '-Data', t.data, '-Bin', bins, '-Call', 'Verdicts')
        return code == 0, last(text) if code == 0 else tail(text)

    def check(script, args, keep=False):
        def work(job):
            at = {'out': str(run.dir / 'out'), 'game': str(t.game), 'fixture': str(t.fixture), 'data': str(t.data), 'build': str(WORK), 'scene': str(HERE / 'sim/sim.ps1')}
            where = tree / f'test/checks/{script}.ps1'
            if not where.is_file():
                where = tree / f'test/{script}.ps1'  # up to 0.4.4 they lay there
            if run.ref and not where.is_file():
                return True, '这个版本还没有这项检查'
            given = list(args)
            for name in ('-Part', '-Cases') if run.ref and where.is_file() else ():
                # a version from before these checks were split does everything in one step
                if name in given and f'${name[1:]}' not in where.read_text('utf-8-sig'):
                    i = given.index(name)
                    del given[i:i + 2]
                    first = next(j.id for j in run.jobs if getattr(j.work, 'script', None) == script and name in j.work.given)
                    if first != job.id:
                        return True, f'这个版本没有拆开，都在 {first} 里'
            files = depends(where) if keep and where.is_file() else None
            key = files and Kept.key('check', script, given, files, t.key, *([simulator_key()] if script in plan.ON_ENGINE else []))
            old, _ = run.reuse_ran(job, key)
            if old:
                return True, old['note']
            code, text = run.pwsh(job, where, *[a.format(**at) for a in given], env=run.recorder(job) if keep else None)
            key = run.ran(job, key) if code == 0 and keep else None
            if key:
                Kept.put(key, {'note': last(text)})
            return code == 0, last(text) if code == 0 else tail(text)
        work.script, work.given = script, args
        return work

    def program(*args):
        def work(job):
            code, text = run.command(job, [sys.executable, '-B', '-X', 'utf8', *args])
            return code == 0, last(text) if code == 0 else tail(text)
        return work

    def draw(job, item, rate, env, folder):
        """Plan one order. Returns its numbers, or None and what went wrong."""
        files = depends(HERE / 'plan/plan.ps1')
        key = files and Kept.key('plan', item, rate, env, plan.RINGED, files, digest([HERE / 'plan/Sheets.cs']), t.key)
        old, at = run.reuse_ran(job, key)
        if old:
            Kept.files(at, folder)
            return old['plan'], ''
        code, text = run.pwsh(job, HERE / 'plan/plan.ps1', '-Tree', tree, '-Managed', t.managed, '-Fixture', t.fixture, '-Bin', bins,
                              '-Order', f'{item},{rate}', '-Out', folder, env={**run.recorder(job), **env})
        m = re.search(r'PLAN (\d+) sheets (\S+) cells (\d+) parts (\S+) MW (\S+) s', text)
        if code or not m:
            return None, '没有排出图' if 'PLAN none' in text else tail(text)
        # a tower offering a good made here would serve every factory of the planet
        inner = re.search(r'TOWERS \d+ slots with goods made here (\d+)', text)
        if env.get('FC_CLOSED') == '1' and (not inner or int(inner[1])):
            return None, f'塔里有半成品，占了 {inner[1] if inner else "?"} 格'
        ringed = re.search(r'RINGED (\S+) (\S+)', text)
        if ringed and any(float(x) > most for x, most in zip(ringed.groups(), plan.RINGED)):
            return None, f'传送带围着大片空地：最大一块占 {ringed[1]}%，一共 {ringed[2]}%，上限 {plan.RINGED[0]}% 和 {plan.RINGED[1]}%'
        r = dict(zip(('sheets', 'cells', 'parts', 'mw', 'seconds'), map(float, m.groups())))
        again = re.search(r'PASTE (\d+) times', text)
        r['paste'] = int(again[1]) if again else 1
        if env.get('FC_CLOSED') == '1' and env.get('FC_BELT') != '1' and r['sheets'] > 1:
            return None, f"整条产线分成了 {r['sheets']:g} 张不同的图"
        key = run.ran(job, key)
        if key:
            Kept.put(key, {'plan': r}, folder)
        return r, ''

    def sheets(o):
        def work(job):
            # the planner has to know the same drones as the simulation
            r, why = draw(job, o['item'], o['rate'], o['env'], run.dir / 'sheets' / o['id'])
            if not r:
                return False, why
            if r['paste'] != o.get('paste', 1):
                return False, f"同一张图要贴 {r['paste']} 份，应该是 {o.get('paste', 1)} 份"
            o['plan'] = r
            folder = run.dir / 'sheets' / o['id']
            for n in range(1, o.get('copies', 1)):  # the same sheet pasted again on the same planet
                for p in [p for p in folder.iterdir() if p.suffix in ('.txt', '.rows') and '-copy' not in p.stem]:
                    shutil.copyfile(p, p.with_name(f'{p.stem}-copy{n}{p.suffix}'))
            return True, f"{r['sheets']:g} 张图，" + (f"贴 {r['paste']} 份，每份 " if r['paste'] > 1 else '') + f"{r['parts']:g} 件，{r['seconds']:g} 秒排好"
        return work

    def refuse(o):
        """An order that has no place here. The planner has to say why instead of drawing something else."""
        def work(job):
            files = depends(HERE / 'plan/plan.ps1')
            key = files and Kept.key('refuse', o, files, digest([HERE / 'plan/Sheets.cs']), t.key)
            old, _ = run.reuse_ran(job, key)
            if old:
                return True, old['note']
            code, text = run.pwsh(job, HERE / 'plan/plan.ps1', '-Tree', tree, '-Managed', t.managed, '-Fixture', t.fixture, '-Bin', bins,
                                  '-Order', f"{o['item']},{o['rate']}", '-Out', run.dir / 'sheets' / o['id'], env={**run.recorder(job), **o['env']})
            m = re.search(r'PLAN none \S+ s (.*)', text)
            if code or not m:
                return False, tail(text) if code else '排出了图，应该说明放不下'
            if o['says'] not in m[1]:
                return False, '提示不对：' + m[1]
            key = run.ran(job, key)
            if key:
                Kept.put(key, {'note': m[1]})
            return True, m[1]
        return work

    def speed(job):
        """Seconds to the first sheet, with nothing else running. A slower computer, or one that saves power, gets more time."""
        files = depends(HERE / 'plan/plan.ps1')
        key = files and Kept.key('speed', plan.SPEED, [o for o in plan.QUICK_ORDERS + plan.LONG_ORDERS if o['id'] in plan.SPEED], files, digest([HERE / 'plan/Sheets.cs']), t.key)
        old, _ = run.reuse_ran(job, key)
        if old:
            return True, old['note']

        def measure(name, again=''):
            o = next(x for x in plan.QUICK_ORDERS + plan.LONG_ORDERS if x['id'] == name)
            before = lap()
            code, text = run.pwsh(job, HERE / 'plan/plan.ps1', '-Tree', tree, '-Managed', t.managed, '-Fixture', t.fixture, '-Bin', bins, '-Order', f"{o['item']},{o['rate']}",
                                  '-Out', run.dir / 'speed' / name, env={**run.recorder(job), 'DOTNET_TieredCompilation': '1', **o['env']}, log=f'speed-{name}{again}')
            m = re.search(r'first_s (\S+)', text)
            slow = max(1, (before + lap()) / 2 / .54)
            return (None, slow, tail(text)) if code or not m else (float(m[1]) / slow, slow, '')

        run.dismiss()
        # Two at a time, the longest first. The computer has room for the helpers of both; one that takes too long gets it to itself.
        notes, late, worst = [], False, 1
        with ThreadPoolExecutor(2) as two:
            found = dict(zip(plan.SPEED, two.map(measure, plan.SPEED)))
        for name, most in plan.SPEED.items():
            took, slow, why = found[name]
            if took is not None and took > most and not run.stop:
                took, slow, why = measure(name, '-alone')
            if took is None:
                return False, why
            late, worst = late or took > most, max(worst, slow)
            notes.append(f'{name} {took:.1f}/{most} 秒')
        note = '，'.join(notes) + (f'（电脑慢 {worst:.1f} 倍，已折算）' if worst > 1.15 else '')
        key = None if late else run.ran(job, key)
        if key:
            Kept.put(key, {'note': note})
        return not late, note

    def one_rate(item, rate, env, sizes):
        def work(job):
            r, why = draw(job, item, rate, env, run.dir / 'sheets' / job.id)
            if not r:
                return False, why
            sizes[rate] = (r['cells'], int(r['parts']))
            return True, f"{r['cells']:g} 格，{r['parts']:g} 件"
        return work

    def sweep(sizes):
        """Neighbouring rates should cost about as much as each other. The planner weighs a part like 0.4 cells."""
        def work(job):
            cost = {r: a + .4 * n for r, (a, n) in sorted(sizes.items())}
            wrong = [f'{r}/分要 {sizes[r][0]:g} 格 {sizes[r][1]} 件，比 {more}/分的 {sizes[more][0]:g} 格 {sizes[more][1]} 件还多'
                     for r in cost for more in cost if more > r and cost[r] > 1.15 * cost[more]]
            return not wrong, '；'.join(wrong) or '，'.join(f'{r}/分 {sizes[r][0]:g} 格' for r in cost)
        return work

    def stand(o):
        """On which rows of its zone the game lets every sheet stand."""
        def work(job):
            folder = run.dir / 'sheets' / o['id']
            env = {k: v for k, v in o['env'].items() if k.startswith('SIM_')}
            key = Kept.key('stand', sheet_key(folder), env, simulator_key())
            r = run.reuse(job, key)
            if r:
                save(folder / 'place.json', r)
            else:
                code, text = run.scene(job, 'Stand', folder, env=env)
                r = load(folder / 'place.json', None)
                if code or not r:
                    return False, tail(text)
            o['stand'] = judge(r)
            if o['stand']['ok'] and not job.kept:
                Kept.put(key, r)
            return o['stand']['ok'], o['stand']['note']
        return work

    def simulate(o, up=False):
        def work(job):
            if not o.get('stand') or len(o['stand']['at']) < len(o['stand']['sheets']):
                return None, '没有能放的位置' if o.get('stand') else '前一步没有结果'
            env = {k: v for k, v in o['env'].items() if k.startswith('SIM_')}
            to = run.dir / 'sim' / (o['id'] + ('-up' if up else ''))
            if up:
                env['SIM_ORDER'] = 'up'
            if o['whole']:
                env['SIM_WHOLE'] = '1'
            key = Kept.key('sim', sheet_key(run.dir / 'sheets' / o['id']), o['stand']['at'], o['minutes'], env, simulator_key())
            code, text = 0, ''
            if run.reuse(job, key):
                Kept.files(key, to)
            else:
                code, text = run.scene(job, 'Plan', run.dir / 'sheets' / o['id'], o['minutes'], to, env=env)
            r = load(to / 'result.json', None)
            if not up:
                o['result'] = r
            if code or not r:
                return False, tail(text)
            if r.get('why'):
                return False, '放不下：' + r['why']
            note = f"每分钟 {r['steady']:g} / {r['goal']:g}" + (f"，{r['slow']}" if r.get('slow') else '')
            base = t.baseline.get(o['id'])
            if r['ok']:
                if not job.kept:
                    Kept.put(key, {'note': note}, to)
                return True, note
            if base and not up and not base.get('ok') and r['steady'] >= base['steady'] * .97:
                o['known'] = r['known'] = True
                return True, note + '，已知问题，没有变差'
            return False, note + '，没有达标'
        return work

    def fill(o):
        """A shop runs until every shelf is full, and the time the panel promises has to hold."""
        def work(job):
            env, to = {k: v for k, v in o['env'].items() if k.startswith('SIM_')}, run.dir / 'sim' / o['id']
            key = Kept.key('shop', sheet_key(run.dir / 'sheets' / o['id']), o['stand']['at'], o['minutes'], env, simulator_key())
            code, text = 0, ''
            if run.reuse(job, key):
                Kept.files(key, to)
            else:
                code, text = run.scene(job, 'Shop', run.dir / 'sheets' / o['id'], o['minutes'], to, env=env)
            r = load(to / 'result.json', None)
            if code or not r:
                return False, tail(text)
            note = r['note'] or f"{r['shelves']} 个货架 {r['minutes']:g} 分钟装满，最晚的首件 {r['last']:g} 分钟，预计 {r['forecast']:g} 分钟装满，配送机 {r['couriers']} 架"
            if r['ok'] and not job.kept:
                Kept.put(key, {'note': note}, to)
            return r['ok'], note
        return work

    add('source', '准备', '取代码', sources)
    add('engine', '准备', '模拟引擎', stand_in)
    add('plugin', '编译', '整个插件', plugin, ['source'], 2)
    add('methods', '编译', '方法指纹', methods, ['plugin'])
    add('planner', '编译', '出图程序', planner, ['source'], after=['methods'])
    add('simulator', '编译', '模拟程序', simulator, ['engine'])
    add('verdict', '检查', '产量判定', verdict, ['simulator'])
    if not run.ref:
        add('guard', '检查', plan.TITLES['guard'], program(REPO / 'test/tools/guard.py', '--all'))
        add('selftest', '检查', plan.TITLES['selftest'], program(HERE / 'selftest.py'))
    ground = lambda script: ['source', 'simulator'] if script in plan.ON_ENGINE else ['source']
    for name, script, args in plan.QUICK:
        fixed = name in plan.ALWAYS
        add(name, '检查', plan.TITLES.get(name, name), check(script, args, not fixed), ['plugin'] if name == 'UpdateFile' else ground(script), after=[] if fixed else ['methods'])
    for name, script, args in plan.LONG:
        if not wanted(name):
            continue
        add(name, '检查', plan.TITLES.get(name, name), check(script, args, True), ground(script), plan.THREADS.get(name, 1), after=['methods'])
    for o in plan.QUICK_ORDERS + [x for x in plan.LONG_ORDERS if wanted(x['id'])]:
        o = run.orders[o['id']] = dict(o)
        title = o['title'] = f"{plan.ITEMS.get(o['item'], o['item'])} {o['rate']}/分" + (f" · {plan.ZONES[o['zone']]}" if o['zone'] else '') + (f" · {o['note']}" if o['note'] else '')
        add('plan-' + o['id'], '出图', title, sheets(o), ['planner'], order=o['id'])
        add('place-' + o['id'], '落点', title, stand(o), ['plan-' + o['id'], 'simulator'], order=o['id'])
        add('sim-' + o['id'], '模拟', title, simulate(o), ['plan-' + o['id'], 'simulator'], order=o['id'], after=['place-' + o['id']])
        if o.get('both'):
            add('sim-' + o['id'] + '-up', '模拟', title + '，倒着建', simulate(o, True), ['plan-' + o['id'], 'simulator'], order=o['id'], after=['place-' + o['id']])
    for o in [x for x in plan.REFUSED if wanted(x['id'])] if not run.ref else []:
        add('refuse-' + o['id'], '出图', o['title'], refuse(o), ['planner'])
    for o in [x for x in plan.SHOPS if x.get('quick') or wanted(x['id'])] if not run.ref else []:
        o = dict(o)
        add('plan-' + o['id'], '出图', o['title'], sheets(o), ['planner'])
        add('place-' + o['id'], '落点', o['title'], stand(o), ['plan-' + o['id'], 'simulator'])
        add('sim-' + o['id'], '模拟', o['title'], fill(o), ['place-' + o['id']])
    for name, title, item, rates, env in plan.SWEEPS:
        if not wanted(name):
            continue
        sizes = {}
        for rate in rates:
            add(f'rate-{name}-{rate}', '出图', f'{plan.ITEMS.get(item, item)} {rate}/分，只比大小', one_rate(item, rate, env, sizes), ['planner'])
        add('sweep-' + name, '检查', title + ' 有没有突变', sweep(sizes), [f'rate-{name}-{rate}' for rate in rates])
    if full:
        if not run.ref:
            add('speed', '检查', plan.TITLES['speed'], speed, ['planner'], solo=True)
        for name, script, args in plan.ALONE:
            add(name, '检查', plan.TITLES.get(name, name), check(script, args, True), ['source'], alone=True, after=['methods'])


def judge(r):
    """The verdict on where the sheets of an order may stand: on the rows the plan recommends, on every row the planner allows, and all of them on one planet."""
    many, wrong = len(r['sheets']) > 1, []
    for n, s in enumerate(r['sheets'], 1):
        who = f'第 {n} 张图' if many else ''
        if not s['rows']:
            wrong.append(who + '比这段纬度还高')
        elif s['refused']:
            wrong.append(who + ('在建议位置放不下' if s['good'] or s['turned'] else '哪一行都放不下'))
        elif s['over']:
            wrong.append(who + f"有 {len(s['over'])} 处插件说能放，游戏不让放")
    if not wrong and len(r['at']) < len(r['sheets']):
        wrong.append('几张图摆不到一起')
    worst = min(r['sheets'], key=lambda s: len(s['good']) / max(1, len(s['rows'])))
    good, rows = len(worst['good']), len(worst['rows'])
    return {**r, 'good': good, 'rows': rows, 'ok': not wrong, 'note': '，'.join(([f"{'最少的一张 ' if many else ''}{rows} 行里能放 {good} 行"] if rows else []) + wrong)}


def lap():
    """Seconds for a fixed piece of work, .54 on the computer the time limits were set with."""
    began, x = time.perf_counter(), 0
    for i in range(6000000):
        x += i * i % 7
    return time.perf_counter() - began


loaded = digest(HERE / n for n in PARTS)  # what this program was started from; the page may stay open for days


def last(text):
    lines = [x.strip() for x in text.splitlines() if x.strip()]
    return lines[-1][:160] if lines else ''


def tail(text, n=6):
    lines = [x.rstrip() for x in text.splitlines() if x.strip() and 'warning CS' not in x]
    hot = [x for x in lines if re.search(r'error|exception|FAILED|expected|assert', x, re.I)]
    return '\n'.join((hot or lines)[-n:])[:700]


class Site:
    """The page on this computer only. Holds the current run and starts new ones."""
    def __init__(self, tools):
        self.t, self.run, self.lock = tools, None, threading.Lock()

    def start(self, mode, ref='', only=(), fresh=False, first=False):
        with self.lock:
            if self.run and not self.run.finished:
                raise RuntimeError('已经有一次测试在跑')
            self.run = run = Run(self.t, mode, ref, only, fresh, first)
        def work():
            run.go()
            write_report(run)
            drop_old()
            Kept.tidy()
        self.thread = threading.Thread(target=work, daemon=True)
        self.thread.start()
        return run

    def close(self):
        """Wait until the report and the record of the run are written."""
        self.thread.join()

    def last_state(self):
        if self.run:
            return self.run.view()
        done = sorted((WORK / 'runs').glob('*/summary.json'))
        return load(done[-1], None) if done else None


def lines_of(run_dir, order, start=0):
    p = run_dir / 'sim' / order / 'live.jsonl'
    if not p.exists():
        return []
    rows = p.read_text('utf-8').split('\n')[:-1]  # the last piece may still be being written
    return [json.loads(x) for x in rows[start:]]


def page_text():
    """The page as one file, so that a saved report can be sent and opened anywhere."""
    part = lambda n: (HERE / 'page' / n).read_text('utf-8')
    return part('index.html').replace('/*STYLE*/', part('style.css'), 1).replace('/*PAGE*/', '\n'.join(map(part, ('page.js', 'factory.js', 'place.js', 'detail.js'))), 1)


def drop_old(keep=10):
    """Only the last runs stay on the disk."""
    old = sorted(p for p in (WORK / 'runs').glob('*') if p.is_dir() and re.fullmatch(r'\d{4,6}-\d{6}', p.name))[:-keep]
    for p in old:
        shutil.rmtree(p, ignore_errors=True)


def recent(n=8):
    """One line for each of the last runs."""
    out = []
    for p in sorted((WORK / 'runs').glob('*/summary.json'))[-n:][::-1]:
        s = load(p, None)
        if s:
            out.append({k: s[k] for k in ('run', 'mode', 'started', 'seconds', 'stopped')} | {
                'version': s['version'].split('，')[0], 'jobs': len(s['jobs']), 'bad': sum(j['status'] == 'bad' for j in s['jobs']),
                'known': sum(bool(o['result'] and o['result'].get('known')) for o in s['orders']), 'report': (p.parent / 'report.html').exists()})
    return out


def write_report(run):
    """One file with everything in it, to look at later or to send."""
    state = run.view()
    maps = {o: load(run.dir / 'sim' / o / 'map.json', None) for o in run.orders}
    # the whole curve, but the state of the machines only at the end
    live = {}
    for o in run.orders:
        rows = lines_of(run.dir, o)
        live[o] = [r if i == len(rows) - 1 else {'t': r['t'], 'rate': r['rate'], 'made': r['made'], 'fly': r['fly']} for i, r in enumerate(rows)]
    saved = json.dumps({'state': state, 'maps': maps, 'live': live}, ensure_ascii=False, separators=(',', ':')).replace('</', '<\\/')
    page = page_text().replace('/*SAVED*/null', saved, 1)
    (run.dir / 'report.html').write_text(page, 'utf-8')
    shutil.copyfile(run.dir / 'report.html', WORK / 'report.html')


def serve(site, port):
    from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
    from urllib.parse import parse_qs, urlparse

    class Page(BaseHTTPRequestHandler):
        def log_message(self, *a):
            pass

        def send(self, data, kind='application/json; charset=utf-8', code=200):
            if not isinstance(data, bytes):
                data = json.dumps(data, ensure_ascii=False, separators=(',', ':')).encode()
            self.send_response(code)
            self.send_header('Content-Type', kind); self.send_header('Content-Length', str(len(data))); self.send_header('Cache-Control', 'no-store')
            self.end_headers(); self.wfile.write(data)

        def local(self):
            return self.headers.get('Host', '').split(':')[0] in ('localhost', '127.0.0.1')

        def do_GET(self):
            if not self.local():
                return self.send({'error': 'local only'}, code=403)
            u = urlparse(self.path); q = {k: v[0] for k, v in parse_qs(u.query).items()}
            state = site.last_state()
            where = WORK / 'runs' / state['run'] if state else None
            safe = lambda s: re.fullmatch(r'[\w.-]+', s or '') and '..' not in s
            if u.path == '/':
                return self.send(page_text().encode(), 'text/html; charset=utf-8')
            if u.path == '/state':
                return self.send(state)
            if u.path == '/runs':
                return self.send(recent())
            if u.path == '/report' and safe(q.get('run')) and (WORK / 'runs' / q['run'] / 'report.html').is_file():
                return self.send((WORK / 'runs' / q['run'] / 'report.html').read_bytes(), 'text/html; charset=utf-8')
            if u.path == '/map' and where and safe(q.get('order')):
                return self.send(load(where / 'sim' / q['order'] / 'map.json', None))
            if u.path == '/live' and where and safe(q.get('order')):
                return self.send(lines_of(where, q['order'], int(q.get('from', 0))))
            if u.path == '/log' and where and safe(q.get('job')):
                return self.send(text_of(where / 'log' / (q['job'] + '.txt'))[-60000:].encode(), 'text/plain; charset=utf-8')
            self.send({'error': 'not found'}, code=404)

        def do_POST(self):
            # another web page cannot send this header without being asked first, so it cannot start anything here
            if not self.local() or self.headers.get('X-Flow') != '1':
                return self.send({'error': 'local only'}, code=403)
            try:
                body = json.loads(self.rfile.read(int(self.headers.get('Content-Length', 0))) or b'{}')
                if self.path == '/run':
                    run = site.start(body['mode'] if body.get('mode') in gate.NAMES else 'quick', str(body.get('ref') or ''), [str(x) for x in body.get('only') or ()], bool(body.get('fresh')), bool(body.get('first')))
                    return self.send({'run': run.id})
                if self.path == '/stop':
                    if site.run and not site.run.finished:
                        site.run.cancel()
                    return self.send({})
                self.send({'error': 'not found'}, code=404)
            except Exception as e:
                self.send({'error': str(e)}, code=409)

    class Server(ThreadingHTTPServer):
        allow_reuse_address = os.name != 'nt'  # on Windows this would let a second server take the same port
    server = Server(('127.0.0.1', port), Page)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


class Shared:
    """A run carried out by the page that is already open, so that two runs never write the same files. Has what follow() reads."""
    def __init__(self, port):
        self.at, self.open = f'http://127.0.0.1:{port}', urllib.request.build_opener(urllib.request.ProxyHandler({})).open

    def ask(self, path, body=None):
        q = urllib.request.Request(self.at + path, None if body is None else json.dumps(body).encode(), {'X-Flow': '1'})
        with self.open(q, timeout=20) as r:
            return json.loads(r.read())

    def there(self):
        try:
            return isinstance(self.ask('/runs'), list)
        except (OSError, ValueError):
            return False

    def start(self, mode, ref='', only=(), fresh=False, first=False):
        try:
            self.ask('/run', {'mode': mode, 'ref': ref, 'only': list(only), 'fresh': fresh, 'first': first})
        except urllib.error.HTTPError as e:
            sys.exit(json.loads(e.read())['error'])
        self.mode, self.ref = mode, ref
        self.finished
        if self.ask('/state')['mode'] != mode:
            self.ask('/stop', {})
            sys.exit('开着的网页是旧版的测试台，先关掉它再试')
        return self

    def close(self):
        time.sleep(3)  # the other program writes them

    @property
    def finished(self):
        try:
            s = self.ask('/state')
        except OSError:
            sys.exit('网页已经关掉，这次测试也停了')
        self.jobs, self.started, self.stop = [SimpleNamespace(**{'slow': '', **j}) for j in s['jobs']], s['started'], s['stopped']
        return s['finished']


SIGN = {'ok': ('✓', 32), 'known': ('!', 33), 'bad': ('✕', 31), 'skip': ('–', 90), 'stopped': ('–', 90)}


def paint(text, code):
    """Colour for a terminal, plain text for a file or another program."""
    return f'\x1b[{code}m{text}\x1b[0m' if sys.stdout.isatty() else text


def wide(text, n):
    """Padded to n columns; Chinese characters take two."""
    return text + ' ' * max(0, n - sum(2 if ord(c) > 0x2e7f else 1 for c in text))


def say(text=''):
    print(text, flush=True)


def follow(run):
    """Print each step as it ends. Returns what did not pass."""
    say(f"\n{paint(gate.NAMES[run.mode], 1)}  {run.ref or '当前文件'}，共 {len(run.jobs)} 步")
    told = set()
    while True:
        end = run.finished
        for j in run.jobs:
            if j.status in SIGN and j.id not in told:
                told.add(j.id)
                known = j.status == 'ok' and '已知问题' in j.note
                sign, code = SIGN['known' if known else j.status]
                note = j.note.splitlines()[0] if j.note and (j.order or j.status != 'ok') else ''
                if j.slow:
                    note = paint('慢：' + j.slow, 33) + ('，' + note if note else '')
                if j.kept:
                    note = '没变，沿用上次的' + ('：' + note if note else '')
                say(f"{time.time() - run.started:4.0f} 秒  {paint(sign, code)} {j.group}  {wide(j.title, 28)} {paint(f'{j.seconds or 0:4.0f} 秒', 90)}  {note}")
        if end:
            break
        time.sleep(.3)
    bad = [j for j in run.jobs if j.status == 'bad']
    for j in bad:
        say(f"\n{paint('✕ ' + j.group + ' ' + j.title, 31)}（{j.id}）\n{j.note}")
    head = paint(f'{len(bad)} 项没过', 31) if bad else paint('已停止', 90) if run.stop else paint('全部通过', 32)
    kept = sum(j.kept for j in run.jobs)
    if kept:
        head += f'，其中 {kept} 项没变，沿用上次通过的结果'
    slow = [j for j in run.jobs if j.slow]
    if slow:
        say(f"\n{paint(f'{len(slow)} 项变慢或超时', 33)}：" + '、'.join(f'{j.title}（{j.id}）{j.slow}' for j in slow))
    say(f"\n{head}，用时 {run.finished - run.started:.0f} 秒。报告：{(WORK / 'report.html').as_posix()}")
    return [j for j in run.jobs if j.status != 'ok']


def main():
    a = argparse.ArgumentParser(description='FactoryCompass 离线测试', formatter_class=argparse.RawDescriptionHelpFormatter, epilog=__doc__)
    a.add_argument('mode', nargs='?', choices=['serve', 'quick', 'medium', 'full', 'release', 'gate', 'baseline'], default='serve')
    a.add_argument('--ref', default='', help='测试某个提交或分支，而不是当前文件')
    a.add_argument('--only', default='', help='只跑这些步骤或订单，用逗号分开')
    a.add_argument('--fresh', action='store_true', help='全部重新跑，不沿用上次通过的结果')
    a.add_argument('--first', action='store_true', help='有一项没过就停下')
    a.add_argument('--game', default=None, help='含有 DSPGAME_Data/Managed 的目录')
    a.add_argument('--port', type=int, default=8787)
    a.add_argument('--keep', action='store_true', help='跑完后网页继续开着')
    a.add_argument('--no-open', action='store_true', help='不自动打开浏览器')
    o = a.parse_args()
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    if o.mode == 'baseline':
        return keep_baseline()
    if o.mode == 'gate':
        return show_gate()
    if o.mode == 'release':
        ready_for_release(o)
    site = Site(Tools(o.game))
    if sys.stdout.isatty():
        os.system('')  # switches the colours of an old Windows console on
    url = f'http://localhost:{o.port}'
    try:
        serve(site, o.port)
    except OSError:
        site = Shared(o.port)
        if not site.there():
            sys.exit(f'端口 {o.port} 被别的程序占用，换一个再试：--port {o.port + 1}')
        if o.mode == 'serve':
            say(f'网页已经开着：{url}')
            return None if o.no_open else webbrowser.open(url)
    if o.mode == 'serve':
        say(f"{paint('FactoryCompass 测试台', '1;36')}\n网页：{paint(url, 36)}\n在网页上点「快速测试」「中等测试」或「完整测试」。关掉这个窗口，网页也会停。")
        if not o.no_open:
            webbrowser.open(url)
        seen = None
        while True:
            if site.run and site.run is not seen:
                seen = site.run
                follow(seen)
            time.sleep(1)
    say(f'网页：{url}')
    left = follow(site.start(o.mode, o.ref, [x for x in o.only.split(',') if x], o.fresh, o.first))
    if o.mode == 'release':
        still_to_do()
    while o.keep:
        time.sleep(3600)
    site.close()
    sys.exit(1 if left else 0)


def ready_for_release(o):
    """What can be seen at once should not come up after twenty minutes."""
    if o.ref or o.only:
        sys.exit('发版测试要测全部当前代码，不能带 --ref 或 --only')
    own, wrong = gate.versions()
    left = gate.loose()
    if left:
        wrong.append(f'{len(left)} 个代码文件没有提交：' + '、'.join(left[:5]))
    if wrong:
        sys.exit(f'还不能测 {own} 的发版：\n' + '\n'.join('· ' + x for x in wrong))
    say(f'{own}：版本号和更新说明一致')


def still_to_do():
    open_ = gate.in_game()
    say('\n实机清单全部通过' if not open_ else f'\n实机还有 {len(open_)} 项没通过：\n' + '\n'.join(f'· {what}（{result or "没测"}）' for what, result in open_))
    say('存档钩子检查要在装了 BepInEx 的电脑上单独跑：test/checks/ShopSaveHookChecks.ps1')


def show_gate():
    left = gate.loose()
    if left:
        say(f'有 {len(left)} 个代码文件没有提交，提交以后的测试才算数：' + '、'.join(left[:8]))
    for mode, name in gate.NAMES.items():
        r = gate.passed(mode)
        say(f'{SIGN["ok"][0] if r else SIGN["skip"][0]} {name}  ' + (f"{time.strftime('%Y-%m-%d %H:%M', time.localtime(r['at']))} 在 {r['commit']} 上通过，{r['steps']} 步，沿用 {r['kept']} 项，{r['seconds']} 秒" if r else '当前代码没有通过的记录'))
    still_to_do()


def keep_baseline():
    """Keep the orders of the newest version as the ones later runs are compared with. Where an order ran twice, the last one counts."""
    done = [s for s in (load(p, None) for p in sorted((WORK / 'runs').glob('*/summary.json'))) if s and s['mode'] in gate.COVERS['full'] and not s['stopped']]
    if not done:
        sys.exit('还没有跑完的完整测试')
    s, old = done[-1], load(HERE / 'baseline.json', {})
    orders = dict(old.get('orders', {}))
    for o in (o for x in done if x['version'].split('，')[0] == s['version'].split('，')[0] for o in x['orders']):
        if o['result'] and o['plan']:
            r, p = o['result'], o.get('stand')
            orders[o['id']] = {'ok': r['ok'], 'steady': r['steady'], 'goal': r['goal'], 'reach': r.get('reach'), 'towers': r.get('towers'), 'mw': r.get('mw'), **{k: o['plan'][k] for k in ('sheets', 'cells', 'parts')}, **({'stand': {k: p[k] for k in ('good', 'rows')}} if p else {})}
    save(HERE / 'baseline.json', {'version': s['version'].split('，')[0], 'orders': orders})
    print(f"已把 {s['version'].split('，')[0]} 存为对比基准，共 {len(orders)} 张单")


if __name__ == '__main__':
    main()
