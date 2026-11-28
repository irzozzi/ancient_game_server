#!/usr/bin/env python3
import argparse,json
from pathlib import Path
from xlsx_cells import Book,idx_to_col
p=argparse.ArgumentParser();p.add_argument('--source',type=Path,required=True);p.add_argument('--extras',type=Path,required=True);a=p.parse_args()
s=Book(a.source).sheet('Про-во осколков в цехах бож миф');recipes=[]
for level in range(1,36):
 for tier,col,unlock in [(1,2,1),(2,6,5),(3,10,10),(4,14,16),(5,18,22),(6,22,28)]:
  r=level+4;recipes.append(dict(level=level,tier=tier,unlock=unlock,amount=int(s[(r,col)]),spirit=int(s[(r,col+2)]),donation=int(s[(r,col+1)]),seconds=int(s[(r,col+3)]*60),speed=s.get((r,26),0),source=f'Про-во осколков в цехах бож миф!{idx_to_col(col)}{r}:{idx_to_col(col+3)}{r},Z{r}'))
d=json.loads(a.extras.read_text());d['specialRecipes']=recipes;a.extras.write_text(json.dumps(d,ensure_ascii=False,indent=2)+'\n')
