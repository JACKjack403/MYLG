"""Summarize existing Measure-Obs14.ps1 results. No programs are launched.

  python Tools/Measure-Extreme141.py PATH/results.csv [PATH2/results.csv ...]
  python Tools/Measure-Extreme141.py PATH/results.csv --out diagnostics/v141/obs

Without --out, print round and summary CSV to stdout. --out PREFIX writes
PREFIX-rounds.csv and PREFIX-summary.csv. Averages weight each run equally.
Counts (including lagged frames) and seconds are summed. CPU percentages are
machine-normalized for 16 logical processors. App = Player + Capture. Total
adds OBS. GPU totals sum Player and OBS counters only, not whole-card usage.
Missing counters remain blank. Workload PIDs and launcher costs are excluded.
"""
import argparse
import csv
import math
from pathlib import Path
import statistics
import sys


GROUP = ('Mode', 'Variant', 'Width', 'Height', 'TargetFPS', 'Replay', 'WithLoad')
COUNTS = ('Seconds', 'GPUSamples', 'Packets', 'OutputFrames', 'DrawnFrames',
          'DecodedFrames', 'VisibleSamples', 'CheckedSamples', 'RenderLag', 'EncodeLag')
RATES = ('PlayerFPS', 'VideoFPS', 'PacketHz')
MEM_CPU = ('CPUmsSec', 'WSMiB', 'PrivateMiB')
GPU = ('3DPct', 'VRAMMiB')
EXITS = ('PlayerExitCode', 'CaptureExitCode', 'OBSExitCode')
THREADS = 16


def number(row, key):
    val = float(row[key])
    if not math.isfinite(val) or val < 0:
        raise ValueError(f'invalid {key}={row[key]!r}')
    return val


def convert(row, source):
    result = {'Source': source, 'Round': int(row['Round']), 'Rounds': 1}
    for key in GROUP[:2]:
        result[key] = row[key].strip().lower()
        if not result[key]:
            raise ValueError(f'empty {key}')
    for key in ('Width', 'Height', 'TargetFPS'):
        result[key] = int(row[key])
    replay = row['Replay'].strip().lower()
    if replay not in ('true', 'false'):
        raise ValueError('unknown Replay flag')
    result['Replay'] = replay == 'true'
    result['WithLoad'] = bool(row.get('LoadPids'))
    for key in RATES + COUNTS:
        value = number(row, key)
        if key in COUNTS and key != 'Seconds':
            if not value.is_integer():
                raise ValueError(f'nonintegral count {key}')
            value = int(value)
        result[key] = value
    for metric in MEM_CPU + GPU:
        player = result['Player' + metric] = number(row, 'Player' + metric)
        obs = result['OBS' + metric] = number(row, 'OBS' + metric)
        if metric in MEM_CPU:
            capture = number(row, 'Capture' + metric) if result['Replay'] else None
            result['Capture' + metric] = capture
            result['App' + metric] = player + capture if capture is not None else None
            result['Total' + metric] = player + capture + obs if capture is not None else None
        else:
            result['Total' + metric] = player + obs
    for name in ('Player', 'Capture', 'App', 'OBS', 'Total'):
        value = result[name + 'CPUmsSec']
        result[name + 'CPUPct'] = value / (THREADS * 10) if value is not None else None
    for key in EXITS:
        code = row.get(key) or (row.get('SenderExitCode') if key == 'CaptureExitCode' else None)
        result[key] = str(int(code)) if code else 'unknown'
    return result


def collect(paths, expected):
    rounds, groups, seen = [], {}, set()
    for path in paths:
        source = path.parent.name + '/' + path.name
        with path.open(encoding='utf-8-sig', newline='') as stream:
            reader = csv.DictReader(stream)
            for record in reader:
                try:
                    row = convert(record, source)
                except (ValueError, KeyError, TypeError, AttributeError) as exc:
                    raise ValueError(f'{path}:{reader.line_num} {exc}') from exc
                group = tuple(row[k] for k in GROUP)
                key = (path, group, row['Round'])
                if key in seen:
                    raise ValueError(f'duplicate round {row["Round"]} in {path} {group}')
                seen.add(key)
                rounds.append(row)
                groups.setdefault(group, []).append(row)
            if not reader.line_num or not any(r[0] == path for r in seen):
                raise ValueError(f'empty file {path}')

    averages = []
    for group, items in sorted(groups.items()):
        if expected and len(items) != expected:
            raise ValueError(f'expected {expected} rounds, got {len(items)} for {group}')
        avg = {'Source': '|'.join(dict.fromkeys(r['Source'] for r in items)),
               'Round': 'all', 'Rounds': len(items), **dict(zip(GROUP, group))}
        for key in items[0]:
            if key in avg:
                continue
            values = [r[key] for r in items]
            if key in EXITS:
                avg[key] = '|'.join(dict.fromkeys(values))
            elif None in values:
                avg[key] = None
            elif key in COUNTS:
                avg[key] = sum(values)
            else:
                avg[key] = statistics.fmean(values)
        averages.append(avg)
    return rounds, averages


def emit(rows, stream):
    writer = csv.DictWriter(stream, fieldnames=list(rows[0]), lineterminator='\n')
    writer.writeheader()
    for row in rows:
        writer.writerow({k: round(v, 6) if isinstance(v, float) else v for k, v in row.items()})


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('files', type=Path, nargs='+')
    parser.add_argument('--out', type=Path, help='output prefix')
    parser.add_argument('--expect-rounds', type=int, help='required records per mode/variant/settings group')
    args = parser.parse_args()
    paths = [p.resolve() for p in args.files]
    try:
        rounds, summary = collect(paths, args.expect_rounds)
        if args.out:
            targets = [Path(str(args.out) + suffix) for suffix in ('-rounds.csv', '-summary.csv')]
            if any(p.resolve() in paths for p in targets):
                parser.error('output would overwrite an input file')
            args.out.parent.mkdir(parents=True, exist_ok=True)
            for path, table in zip(targets, (rounds, summary)):
                with path.open('w', encoding='utf-8-sig', newline='') as stream:
                    emit(table, stream)
                print(f'{path} ({len(table)} rows)')
        else:
            emit(rounds + summary, sys.stdout)
    except (OSError, ValueError, csv.Error) as error:
        parser.error(str(error))
    if any(r['PlayerExitCode'] == 'unknown' for r in rounds):
        print('Some source rows lack PlayerExitCode. See unknown entries.', file=sys.stderr)
    if any(r[k] not in ('0', 'unknown') for r in rounds for k in EXITS):
        print('Nonzero exit codes detected. Review individual runs.', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
