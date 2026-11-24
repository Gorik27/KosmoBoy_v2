# Разбор логов стендов тикета 73: сводка по каталогу логов.
import re, sys, glob, os, io

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
ROOT = os.path.join(os.path.dirname(__file__), '..', 'logs-t73')

LINE = re.compile(r'^(?P<rt>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) \| game=(?P<game>[^|]+) \| \[(?P<sensor>[^\]]+)\] (?P<msg>.*)$')
ADV = re.compile(r'duration_ms=(?P<ms>[\d.]+) steps=(?P<steps>\d+) stop=(?P<stop>\w+)')

for stand in sorted(os.listdir(ROOT)):
    logdir = os.path.join(ROOT, stand)
    if not os.path.isdir(logdir):
        continue
    files = glob.glob(os.path.join(logdir, 'log-*.txt'))
    total_adv = total_steps = total_ms = 0.0
    max_ms = 0.0; max_line = ''
    warnings = []
    stops = {}
    durations_per_call = []
    for f in files:
        for line in io.open(f, encoding='utf-8'):
            m = LINE.match(line)
            if not m:
                continue
            sensor, msg = m.group('sensor'), m.group('msg')
            if sensor == 'advance':
                if 'WARNING' in msg:
                    warnings.append(line.strip())
                    continue
                a = ADV.match(msg)
                if not a:
                    continue
                ms = float(a.group('ms')); steps = int(a.group('steps'))
                total_adv += 1
                total_steps += steps
                total_ms += ms
                durations_per_call.append(ms)
                if ms > max_ms:
                    max_ms = ms; max_line = line.strip()
                stops[a.group('stop')] = stops.get(a.group('stop'), 0) + 1
            elif 'WARNING' in msg:
                warnings.append(line.strip())
    calls = len(durations_per_call)
    print(f"== {stand}")
    print(f"   advance_calls={calls} steps_total={int(total_steps)} sim_ms_total={total_ms:.0f} max_advance_ms={max_ms:.0f}")
    if max_line:
        print(f"   worst: {max_line}")
    if stops:
        print(f"   stops: {stops}")
    if warnings:
        print(f"   warnings={len(warnings)} first: {warnings[0]}")
    # длительность звонков AdvanceTo (консоль зовёт повторно на ранних остановках)
    if calls:
        durations_per_call.sort()
        print(f"   per-call ms: median={durations_per_call[calls//2]:.1f} p95={durations_per_call[int(calls*0.95)]:.1f} max={durations_per_call[-1]:.1f}")
