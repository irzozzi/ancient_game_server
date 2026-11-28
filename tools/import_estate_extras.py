#!/usr/bin/env python3
import argparse
import hashlib
import json
import re
from pathlib import Path
from xlsx_cells import Book,idx_to_col
p=argparse.ArgumentParser();p.add_argument('--buffs',type=Path,required=True);p.add_argument('--economy',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
b=Book(a.buffs);e=Book(a.economy)
capital=b.sheet('Капище');guild=b.sheet('Гильдия');garrison=b.sheet('Гарнизон');shards=e.sheet('Про-во осколков в цехах')
levels=[];recipes=[]
for level in range(1,36):
 row=level+3
 cap=int(re.search(r'\d+',str(capital[(row,5)])).group())
 squads=int(re.search(r'\d+',str(capital[(row,4)])).group())
 # Some buff sheets stop at level30. Freeze the last specified level for31-35,
 # and explicitly label the extension instead of pretending it came from a cell.
 buffrow=min(level,30)+1
 t=str(guild[(buffrow,2)])
 minutes=re.search(r'(\d+)м',t);seconds=re.search(r'(\d+)с',t)
 duration=(int(minutes.group(1)) if minutes else 0)*60+(int(seconds.group(1)) if seconds else 0)
 levels.append(dict(level=level,heroLevelLimit=min(250,cap),squads=squads,
   helpSeconds=duration,helpLimit=int(guild[(buffrow,3)]),garrisonAttack=garrison[(buffrow,2)],garrisonHealth=garrison[(buffrow,3)],
   garrisonWaves=int(garrison[(buffrow,4)]),provisionalExtension=level>30,source=f'Капище!D{row}:E{row};Гильдия!B{buffrow}:C{buffrow};Гарнизон!B{buffrow}:D{buffrow}'))
 for tier,col,unlock in [(1,2,1),(2,6,5),(3,10,10),(4,14,16),(5,18,22),(6,22,28)]:
  r=level+4
  recipes.append(dict(level=level,tier=tier,unlock=unlock,amount=int(shards[(r,col)]),
   spirit=int(shards[(r,col+2)]),donation=int(shards[(r,col+1)]),seconds=int(shards[(r,col+3)]*60),
   speed=shards.get((r,26),0),source=f'Про-во осколков в цехах!{idx_to_col(col)}{r}:{idx_to_col(col+3)}{r},Z{r}'))
a.output.write_text(json.dumps(dict(version='estate-extras.v1',levels=levels,recipes=recipes,sources=[dict(file=x.name,sha256=hashlib.sha256(x.read_bytes()).hexdigest()) for x in [a.buffs,a.economy]]),ensure_ascii=False,indent=2)+'\n')
