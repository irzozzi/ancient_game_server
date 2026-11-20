#!/usr/bin/env python3
"""CODEX E: deterministic, read-only XLSX import; no external dependencies.

Usage: python3 tools/import_estate_content.py --buffs <book> --economy <book> --output <json>
Unlabelled currencies are explicitly provisional, not inferred from adjacent columns.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path
from xlsx_cells import Book, idx_to_col


def seconds(value):
    if isinstance(value, (int, float)):
        return int(value * 60)
    parts = re.findall(r"(\d+(?:[.,]\d+)?)\s*(д|ч|мин|м|сек|с)", value.lower())
    if not parts:
        raise ValueError(f"Unknown duration: {value!r}")
    units = {"д": 86400, "ч": 3600, "мин": 60, "м": 60, "сек": 1, "с": 1}
    return int(sum(float(number.replace(",", ".")) * units[unit] for number, unit in parts))


def import_content(buffs, economy):
    book = Book(buffs)
    cells = book.sheet("Стройка стоимость")
    buildings = []
    columns = [("kapishche", 2, 4, 1), ("spirit-workshop", 9, 14, 1),
               ("platinum-workshop", 10, 14, 1), ("storage", 11, 14, 1),
               ("shard-workshop", 18, 22, 1), ("hospital", 35, 37, 1),
               ("guild-hall", 27, 31, 3), ("garrison", 28, 31, 8), ("forge", 29, 31, 10)]
    for kind, cost_column, time_column, unlock in columns:
        for level in range(1, 36):
            row = level + 3
            cost, time = cells.get((row, cost_column)), cells.get((row, time_column))
            if cost is None or time is None:  # includes already-built capital level 1
                continue
            requirements = []
            if kind == "kapishche":
                text = cells.get((row, 6), "")
                for name, required_kind in [("Хранилище", "storage"), ("Госпиталь", "hospital"),
                                             ("Гильдия", "guild-hall"), ("зал гильдии", "guild-hall"),
                                             ("Гарнизон", "garrison")]:
                    match = re.search(name + r"\s+(\d+)", text, re.I)
                    if match:
                        requirements.append(dict(kind=required_kind, level=int(match.group(1))))
            if kind == "storage":
                requirements = [dict(kind=k, level=level) for k in ["platinum-workshop", "spirit-workshop"]]
            buildings.append(dict(kind=kind, level=level, platinum=int(cost), seconds=seconds(time), unlock=unlock,
                source=f"Стройка стоимость!{idx_to_col(cost_column)}{row},{idx_to_col(time_column)}{row}",
                provisionalCurrency=kind not in ["kapishche", "guild-hall", "garrison", "forge"], requirements=requirements))
    workshops = book.sheet("Про-во в мастерских  и хранение")
    hospital = book.sheet("Госпиталь")
    levels = [dict(level=lv, productionPerHour=workshops[(lv + 3, 2)], storage=int(workshops[(lv + 3, 9)]),
        hospitalSlots=int(hospital[(lv + 1, 3)]), healSpeed=hospital[(lv + 1, 2)],
        source=f"Про-во в мастерских  и хранение!B{lv+3},I{lv+3};Госпиталь!B{lv+1},C{lv+1}") for lv in range(1, 36)]
    second = Book(economy)
    research_cells = second.sheet("исследования (2)")
    research = []
    for node, parent, column, row, effect in [("gathering-1", None, 16, 3, "gathering-speed"),
        ("construction-1", "gathering-1", 12, 10, "build-speed"),
        ("platinum-1", "gathering-1", 16, 10, "platinum-rate"), ("spirit-1", "gathering-1", 20, 10, "spirit-rate")]:
        research.append(dict(id=node, predecessorId=parent, effect=effect,
            bonuses=[research_cells[(row+i, column)] for i in range(5)],
            pointsPerLevel=[int(research_cells[(row+i, column+1)]) for i in range(5)],
            source=f"исследования (2)!{idx_to_col(column)}{row}:{idx_to_col(column+1)}{row+4}"))
    shard_cells = second.sheet("Про-во осколков в цехах")
    shards = []
    for level in range(1, 36):
        row = level + 4
        shards.append(dict(level=level, amount=int(shard_cells[(row, 2)]), spirit=int(shard_cells[(row, 4)]),
            seconds=int(shard_cells[(row, 5)]*60), speed=shard_cells.get((row, 26), 0),
            source=f"Про-во осколков в цехах!B{row},D{row},E{row},Z{row}"))
    return dict(version="estate.v1", sources=[dict(file=p.name, sha256=hashlib.sha256(p.read_bytes()).hexdigest())
        for p in [buffs, economy]], buildings=buildings, levels=levels, research=research, shards=shards)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--buffs", type=Path, required=True)
    parser.add_argument("--economy", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = import_content(args.buffs, args.economy)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
