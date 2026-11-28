#!/usr/bin/env python3
import argparse
import json
import re
from pathlib import Path
from xlsx_cells import Book
parser=argparse.ArgumentParser()
parser.add_argument('--source',type=Path,required=True)
parser.add_argument('--templates',type=Path,required=True)
args=parser.parse_args()
cells=Book(args.source).sheet('Лист XLSX')
items=json.loads(args.templates.read_text())
for hero in items:
    row=hero['SourceRow']
    if hero['Name'] not in str(cells[(row,2)]): raise ValueError('Hero source row does not match template')
    hero['Kind']=str(cells[(row,6)]).strip()
    hero['Season']=int(re.search(r'\d+',str(cells[(row,7)])).group())
args.templates.write_text(json.dumps(items,ensure_ascii=False,indent=2)+'\n')
