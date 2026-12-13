#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Validate the SmartAccount requirement-ID registry against protocol/NEO_SmartAccount_Protocol.md.

Standard library only; runnable from the repository root:

    python scripts/check_requirement_ids.py
"""
import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REGISTRY = ROOT / 'protocol' / 'requirements.json'
SPEC = ROOT / 'protocol' / 'NEO_SmartAccount_Protocol.md'

ID_PATTERN = re.compile(r'^REQ-SA-([A-Z]{2,8})-(\d{3})$')
STATUS_VALUES = ('active', 'deferred', 'retired')


def use_utf8_streams():
    for stream in (sys.stdout, sys.stderr):
        reconfigure = getattr(stream, 'reconfigure', None)
        if reconfigure is not None:
            try:
                reconfigure(encoding='utf-8', errors='replace')
            except (ValueError, OSError):
                pass


class Report:
    def __init__(self):
        self.blocking = []
        self.warnings = []

    def block(self, category, detail):
        self.blocking.append((category, detail))

    def warn(self, category, detail):
        self.warnings.append((category, detail))


def read_spec(path):
    return path.read_text(encoding='utf-8').replace('\r\n', '\n')


def line_of(text, offset):
    return text.count('\n', 0, offset) + 1


def anchor_hits(text, anchor):
    hits = []
    index = text.find(anchor)
    while index >= 0:
        hits.append(line_of(text, index))
        index = text.find(anchor, index + 1)
    return hits


def check(registry_path, spec_path, report):
    try:
        registry = json.loads(registry_path.read_text(encoding='utf-8'))
    except (OSError, ValueError) as exc:
        report.block('registry', 'unreadable or invalid JSON: {}'.format(exc))
        return None

    try:
        spec = read_spec(spec_path)
    except OSError as exc:
        report.block('spec', 'unreadable: {}'.format(exc))
        return None

    requirements = registry.get('requirements')
    domains = registry.get('domains')
    if not isinstance(requirements, list) or not isinstance(domains, list):
        report.block('registry', '`requirements` and `domains` must both be arrays')
        return None

    declared = [d.get('code') if isinstance(d, dict) else d for d in domains]
    print('registry : {} ({} requirements / {} domains)'.format(
        registry_path.relative_to(ROOT).as_posix(), len(requirements), len(declared)))
    print('spec     : {} ({} LF)'.format(spec_path.relative_to(ROOT).as_posix(), spec.count('\n')))

    # Duplicate ID check
    seen = {}
    for req in requirements:
        rid = req.get('id')
        seen[rid] = seen.get(rid, 0) + 1
    for rid, count in sorted(seen.items()):
        if count > 1:
            report.block('duplicate-id', '{} appears {} times'.format(rid, count))

    # ID format & domain alignment check
    numbers = {}
    for req in requirements:
        rid = str(req.get('id'))
        match = ID_PATTERN.match(rid)
        if not match:
            report.block('id-format', '{} does not match REQ-SA-[A-Z]{{2,8}}-\\d{{3}}'.format(rid))
            continue
        domain = req.get('domain')
        if domain not in declared:
            report.block('domain', '{} uses undeclared domain {}'.format(rid, domain))
        elif match.group(1) != domain:
            report.block('domain', '{} domain segment {} != domain field {}'.format(rid, match.group(1), domain))
        numbers.setdefault(domain, []).append(int(match.group(2)))

    # Contiguous 001..N per domain check
    for code in declared:
        present = sorted(numbers.get(code, []))
        expected = list(range(1, len(present) + 1))
        if present != expected:
            report.block('numbering', 'domain {} numbering is not contiguous 001..{}: {}'.format(
                code, len(present), present))

    # specAnchor resolution check
    for req in requirements:
        rid = str(req.get('id'))
        anchor = req.get('specAnchor')
        if not anchor:
            report.warn('specAnchor', '{}: no specAnchor recorded'.format(rid))
            continue
        hits = anchor_hits(spec, anchor)
        if not hits:
            report.block('specAnchor', '{}: specAnchor {!r} not found in {}'.format(
                rid, anchor, spec_path.name))
        elif len(hits) > 1 and not ID_PATTERN.match(anchor):
            report.block('specAnchor', '{}: non-ID specAnchor resolved {} times'.format(rid, len(hits)))
        else:
            print('  {:<18} OK ({} hit{}: L{})'.format(
                rid, len(hits), '' if len(hits) == 1 else 's', ','.join(str(h) for h in hits)))

    return requirements


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--registry', type=Path, default=REGISTRY)
    parser.add_argument('--spec', type=Path, default=SPEC)
    args = parser.parse_args()

    use_utf8_streams()
    report = Report()
    entries = check(args.registry, args.spec, report)
    if report.warnings:
        for cat, detail in report.warnings:
            print('WARN [{}]: {}'.format(cat, detail))
    if entries is None or report.blocking:
        for cat, detail in report.blocking:
            print('BLOCKING [{}]: {}'.format(cat, detail), file=sys.stderr)
        return 1
    print('OK: {} requirements validated'.format(len(entries)))
    return 0


if __name__ == '__main__':
    sys.exit(main())
