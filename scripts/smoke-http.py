#!/usr/bin/env python3
"""Exercise real HTTP auth/world/estate/squad/march/combat; never print JWT/password."""
import argparse
import concurrent.futures
import json
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

parser=argparse.ArgumentParser()
parser.add_argument('--base', default='http://127.0.0.1:5088')
args=parser.parse_args()
url=urllib.parse.urlparse(args.base)
if url.hostname not in {'127.0.0.1','localhost'}: raise SystemExit('Only a local test server is allowed')
token=None

def call(method,path,body=None):
    headers={'Content-Type':'application/json'}
    if token: headers['Authorization']='Bearer '+token
    request=urllib.request.Request(args.base+path,data=None if body is None else json.dumps(body).encode(),headers=headers,method=method)
    try:
        with urllib.request.urlopen(request,timeout=15) as response:
            raw=response.read()
            if not raw: value=None
            else:
                try: value=json.loads(raw)
                except json.JSONDecodeError: value=raw.decode()
            return response.status,value
    except urllib.error.HTTPError as e:
        # Do not dump error payloads: test failures report endpoint/status only.
        raise AssertionError(method+' '+path+' returned '+str(e.code)) from None

checks=[]
for _ in range(90):
    try:
        call('GET','/health');break
    except (urllib.error.URLError, TimeoutError, ConnectionError): time.sleep(1)
else: raise AssertionError('Server did not become ready')
checks.append('health')
_,manifest=call('GET','/api/content/manifest'); assert manifest['cities']['imported']==480
username='http_'+uuid.uuid4().hex[:12]
_,auth=call('POST','/api/auth/register',{'username':username,'password':'Synthetic-test-password-2026'})
token=auth['token']; owner=auth['playerId']
_,login=call('POST','/api/auth/login',{'username':username,'password':'Synthetic-test-password-2026'})
assert login['playerId']==owner
checks.append('registration/login')
_,continents=call('GET','/api/game/continents?playerId='+owner); assert len(continents)==5
_,cities=call('GET','/api/game/cities?continentId=1'); assert len(cities)==120
assert len([c for c in cities if c['level']==1]) == 36
assert all(c['name'] and c['capacity'] == 30 and
           c['canSettle'] == (c['level']==1 and c['settlementsCount'] < c['capacity'])
           for c in cities)
for continent in continents:
    _, other_cities = call('GET', f"/api/game/cities?continentId={continent['id']}")
    assert len(other_cities) == 120
    assert all(not c['canSettle'] for c in other_cities if c['level'] > 1)

inner_city = next(c for c in cities if c['level'] > 1)['id']
try:
    call('POST', '/api/game/spawn', {'continentId': 1, 'cityId': inner_city})
except AssertionError as error:
    assert str(error).endswith('400'), error
else:
    raise AssertionError('An inner-ring city accepted a new settlement')
city = next(c for c in cities if c['canSettle'])['id']
call('POST','/api/game/spawn',{'continentId':1,'cityId':city})
_, profile = call('GET', '/api/game/player/'+owner)
assert profile['continentId'] == 1 and profile['cityId'] == city
checks.append('five maps, first-level city gate, settlement/estate grant')
_,grant=call('POST','/api/estate/commands/hero-starter',{'commandId':'http-starter'})
heroes=grant['data']['heroIds']; assert len(heroes)==5
_,replay=call('POST','/api/estate/commands/hero-starter',{'commandId':'http-starter'}); assert replay['replayed']
_,squads=call('GET','/api/squads/my'); squad=squads['squads'][0]['id']
for position,hero in enumerate(heroes,1): call('PUT',f'/api/squads/{squad}/members/{position}',{'heroId':hero})
call('GET',f'/api/heroes/{heroes[0]}/stats'); checks.append('five heroes/shared squad/stats')
_,build=call('POST','/api/estate/commands/build',{'commandId':'http-build','targetId':'platinum-workshop'})
operation=build['data']['id']
for _ in range(15):
    _,estate=call('GET','/api/estate/my')
    if any(x['id']==operation and x['status']=='ready' for x in estate['data']['operations']): break
    time.sleep(1)
else: raise AssertionError('Build did not complete')
call('POST','/api/estate/commands/claim',{'commandId':'http-claim','targetId':operation}); checks.append('timed build/claim')
_,details=call('GET',f'/api/game/cities/{city}')
assert len(details['mines'])==15 and len(details['mobCamps'])==30 and len(details['dungeons'])==3
camp=details['mobCamps'][0]['id']
_,march=call('POST','/api/marches',{'squadId':squad,'cityId':city,'kind':'camp','targetId':camp,'commandId':'http-march'})
started=time.monotonic();battle=None
while time.monotonic()-started<180:
    try:
        _,state=call('GET','/api/combat/my-state')
        if state.get('activeBattleId'): battle=state['activeBattleId']
        if not battle:
            _, journeys = call('GET', '/api/marches/my')
            battle = next((j['battleId'] for j in journeys if j['id'] == march['id']), None)
        if battle:
            _, timeline = call('GET', '/api/combat/battles/'+battle+'/timeline?cursor=0')
            assert timeline['fighters'] and timeline['cursor'] == len(timeline['events'])
            assert all(event['timeSeconds'] <= timeline['elapsedSeconds'] for event in timeline['events'])
            assert not {'seed', 'outcome', 'finalStates'}.intersection(timeline)
            _,result=call('GET','/api/combat/battles/'+battle)
            if not result['active']:
                assert result['result'] is not None and not result['isTest']
                checks.append('worker arrival/combat completion, result and replay timeline')
                break
    except (urllib.error.URLError,TimeoutError,ConnectionError): pass  # tolerates server restart
    time.sleep(.5)
else: raise AssertionError('Combat did not finish in bounded time')
_,history=call('GET','/api/marches/my'); assert any(x['id']==march['id'] for x in history)

def read(_):
    start=time.monotonic();call('GET','/api/game/cities?continentId=1');return (time.monotonic()-start)*1000
with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool: samples=sorted(pool.map(read,range(64)))
print(json.dumps({'httpChecks':checks,'boundedReadLoad':{'requests':64,'concurrency':8,'p95Milliseconds':round(samples[60],2)},'secretsPrinted':False},ensure_ascii=False))
