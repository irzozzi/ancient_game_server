#!/usr/bin/env python3
"""Bounded restore drill on an explicitly marked isolated test database only."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile
import uuid

parser = argparse.ArgumentParser()
parser.add_argument('--database', default='ancient_game_test')
parser.add_argument('--port', type=int, default=55432)
args = parser.parse_args()
if args.port == 5432 or not args.database.startswith('ancient_game_test') or not args.database.replace('_', '').isalnum():
    raise SystemExit('Refusing non-test database')
env = dict(os.environ, PGHOST='127.0.0.1', PGPORT=str(args.port), PGUSER='ancient_test')

def run(command):
    return subprocess.check_output(command, env=env, text=True, stderr=subprocess.PIPE).strip()

def query(db, sql):
    return run(['psql', '-X', '-At', '-v', 'ON_ERROR_STOP=1', '-d', db, '-c', sql])

marker = query(args.database, "SELECT shobj_description(oid,'pg_database') FROM pg_database WHERE datname=current_database()")
if 'Ancient Game isolated integration test database' not in marker:
    raise SystemExit('Missing external test marker')
restored = 'ancient_game_test_restore_' + uuid.uuid4().hex[:10]
created = False
try:
    with tempfile.TemporaryDirectory(prefix='ancient-test-restore-') as directory:
        dump = str(Path(directory) / 'test.dump')
        subprocess.run(['pg_dump', '-Fc', '--no-owner', '-d', args.database, '-f', dump], env=env, check=True, capture_output=True)
        run(['createdb', restored]); created = True
        subprocess.run(['pg_restore', '--no-owner', '--exit-on-error', '-d', restored, dump], env=env, check=True, capture_output=True)
        tables = query(args.database, "SELECT tablename FROM pg_tables WHERE schemaname='public' ORDER BY tablename").splitlines()
        counts = {}
        for table in tables:
            quoted = '"' + table.replace('"', '""') + '"'
            sql = 'SELECT COUNT(*) FROM ' + quoted
            before, after = int(query(args.database, sql)), int(query(restored, sql))
            if before != after: raise RuntimeError('Restored row count mismatch: ' + table)
            checksum_sql = "SELECT md5(COALESCE(string_agg(row_to_json(t)::text, E'\\n' ORDER BY row_to_json(t)::text COLLATE \"C\"),'')) FROM " + quoted + " AS t"
            if query(args.database, checksum_sql) != query(restored, checksum_sql):
                raise RuntimeError('Restored data checksum mismatch: ' + table)
            counts[table] = after
        print(json.dumps({'restoreVerified': True, 'tables': counts, 'scope': 'isolated synthetic test data'}, ensure_ascii=False))
finally:
    if created: run(['dropdb', restored])
