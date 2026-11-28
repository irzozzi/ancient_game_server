#!/usr/bin/env python3
"""Read-only city content import; stable source ordinal avoids transliteration collisions."""
import argparse
import hashlib
import json
import re
from pathlib import Path
from xlsx_cells import Book, idx_to_col

parser=argparse.ArgumentParser()
parser.add_argument('--source', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
args=parser.parse_args()
sheet=Book(args.source).sheet('Города версия 2')
items=[]
for row in range(3,123):
    source_id=int(sheet[(row,20)])
    level=int(re.search(r'\d+',sheet[(row,19)]).group())
    for continent, column in enumerate(range(21,25),1):
        name=str(sheet[(row,column)]).strip()
        items.append(dict(id=f'cities.city.c{continent}-r{source_id:03}',sourceId=source_id,
            continentId=continent,level=level,name=name,buff=str(sheet[(row,25)]).strip(),
            sourceCell=f'Города версия 2!{idx_to_col(column)}{row},Y{row}'))
if len(items)!=480 or len({x['id'] for x in items})!=480: raise ValueError('Invalid city coverage')
result=dict(version='world-cities.v1',source=args.source.name,sha256=hashlib.sha256(args.source.read_bytes()).hexdigest(),items=items)
args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n')
