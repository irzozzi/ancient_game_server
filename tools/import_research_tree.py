#!/usr/bin/env python3
"""Import every numerical node; inferred edges are marked, never presented as workbook facts."""
import argparse
import json
from pathlib import Path
from xlsx_cells import Book,idx_to_col
p=argparse.ArgumentParser();p.add_argument('--source',type=Path,required=True);p.add_argument('--extras',type=Path,required=True);a=p.parse_args()
s=Book(a.source).sheet('исследования (2)')
nodes=[('gathering-1',None,16,2,'gathering-speed')]
rows=[(9,['build-speed','platinum-rate','spirit-rate']),
(16,['shard-speed','myth-shard-speed','divine-shard-speed']),
(23,['shard-amount','myth-shard-amount','divine-shard-amount']),
(38,['march-speed','camp-energy-rate','heal-speed']),
(45,['garrison-attack','dungeon-energy-rate','guild-help-speed']),
(52,['storage-protection','platinum-storage','spirit-storage']),
(67,['build-discount','shard-discount','myth-shard-discount']),
(74,['divine-shard-discount','garrison-defense','faith-growth']),
(81,['forge-discount','all-shard-discount','mine-yield']),
(96,['build-speed','platinum-rate','spirit-rate'])]
prior={}
for row,effects in rows:
 if row==38:nodes.append(('members-1',prior[16],16,31,'guild-members'));root='members-1'
 elif row==67:nodes.append(('territory-1',prior[16],16,60,'guild-territory'));root='territory-1'
 elif row==96:nodes.append(('gathering-2',prior[16],16,89,'gathering-speed'));root='gathering-2'
 else:root='gathering-1'
 current={}
 for col,effect in zip([12,16,20],effects):
  id = {12:'construction-1',16:'platinum-1',20:'spirit-1'}[col] if row==9 else f'research-{idx_to_col(col).lower()}{row}'
  parent = root if row in [9,38,67,96] else prior[col]
  nodes.append((id,parent,col,row,effect));current[col]=id
 prior=current
result=[]
for id,parent,col,row,effect in nodes:
 result.append(dict(id=id,predecessorId=parent,effect=effect,bonuses=[s[(row+1+i,col)] for i in range(5)],
  pointsPerLevel=[int(s[(row+1+i,col+1)]) for i in range(5)],name=s[(row,col)],
  source=f'исследования (2)!{idx_to_col(col)}{row}:{idx_to_col(col+1)}{row+5}',
  provisionalDependency=row not in [2,9],enabled=effect not in ['storage-protection']))
d=json.loads(a.extras.read_text());d['research']=result;a.extras.write_text(json.dumps(d,ensure_ascii=False,indent=2)+'\n')
print('Imported',len(result),'research nodes')
