#!/usr/bin/env python3
"""Check staged paths and obvious credential formats; never print matched values."""
import re
import subprocess
from pathlib import Path

paths = subprocess.check_output(['git', 'diff', '--cached', '--name-only', '--diff-filter=ACMR'], text=True).splitlines()
problems=[]
patterns = [re.compile(r'pza_[A-Za-z0-9_-]{20,}'), re.compile(r'sk-(?:proj-)?[A-Za-z0-9_-]{24,}'),
            re.compile(r'gh[pousr]_[A-Za-z0-9]{25,}'), re.compile(r'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----')]
for path in paths:
    if Path(path).name == 'appsettings.json' or '/DataProtectionKeys/' in '/'+path or Path(path).suffix in {'.dump','.trx','.log'}:
        problems.append({'path':path,'reason':'local runtime artifact or configuration'})
    content=subprocess.check_output(['git','show',':'+path])
    if len(content) > 2_000_000 or b'\0' in content: continue
    text=content.decode('utf-8', errors='replace')
    if any(pattern.search(text) for pattern in patterns): problems.append({'path':path,'reason':'credential-like value'})
if problems:
    for item in problems: print(item['path']+': '+item['reason'])
    raise SystemExit(1)
print('Publish audit passed; '+str(len(paths))+' staged paths checked, no matched values printed.')
