#!/usr/bin/env python3
"""Check the HTML client's new API flow against a synthetic loopback demo."""
import argparse
import json
import time
import urllib.error
import urllib.parse
import urllib.request
from uuid import uuid4


def call(method, path, body=None, token=None, status=200):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(f"{base}/api/{path}", data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(request, timeout=20) as response:
            received = response.status
            content = response.read()
    except urllib.error.HTTPError as error:
        received = error.code
        content = error.read()
    assert received == status, f"{method} {path}: received {received}, expected {status}"
    return json.loads(content) if content else None


def execute(action, command, target="", value=""):
    return call("POST", f"estate/commands/{action}", {
        "commandId": command, "targetId": target, "value": value,
    }, game)


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--base", default="http://127.0.0.1:5088")
base = parser.parse_args().base.rstrip("/")
assert urllib.parse.urlparse(base).hostname in {"127.0.0.1", "localhost"}, "Use a synthetic loopback demo"

suffix = uuid4().hex[:10]
credentials = {"login": "demo_" + suffix, "password": uuid4().hex}
account = call("POST", "session/register", credentials)["accountToken"]
assert call("GET", "session/characters", token=account)["characters"] == []
call("GET", "estate/my", token=account, status=401)
continents = call("GET", "game/continents")
assert len(continents) == 5
available = [continent for continent in continents if continent["canSpawn"]]
assert len(available) >= 2

characters = []
for index, continent in enumerate(available[:2]):
    cities = call("GET", f"game/cities?continentId={continent['id']}")
    assert len(cities) == 120
    assert all(not city["canSettle"] for city in cities if city["level"] > 1)
    city = next(city for city in cities if city["canSettle"])
    details = {"name": f"demo{index}_{suffix}", "continentId": continent["id"],
               "cityId": city["id"], "commandId": f"new-{index}"}
    if index == 0:
        inner = next(city for city in cities if city["level"] == 2)["id"]
        call("POST", "session/characters", {**details, "cityId": inner}, account, status=409)
    created = call("POST", "session/characters", details, account)
    assert call("POST", "session/characters", details, account)["playerId"] == created["playerId"]
    characters.append(created)
account = call("POST", "session/login", credentials)["accountToken"]
roster = call("GET", "session/characters", token=account)["characters"]
assert {row["id"] for row in roster} == {row["playerId"] for row in characters}
assert len({row["continentId"] for row in roster}) == 2
owner = characters[0]["playerId"]
game = call("POST", f"session/characters/{owner}/select", token=account)["token"]
call("GET", "session/characters", token=game, status=401)
call("GET", "game/player/" + characters[1]["playerId"], token=game, status=404)

profile = call("GET", "game/player/" + owner, token=game)
terrain = call("GET", "terrain/" + str(profile["cityId"]), token=game)
assert len(terrain["cities"]) == 7
home = next(city for city in terrain["cities"] if city["id"] == profile["cityId"])
assert any(site["own"] for site in home["settlements"])
assert [len(home[key]) for key in ("mines", "camps", "dungeons")] == [15, 30, 3]

catalog = call("GET", "estate/market", token=game)
assert {book["id"] for book in catalog["summons"]} == {"ordinary", "myth", "divine"}
assert execute("market-buy", "buy-test", "book-ordinary", "1")["data"]["amount"] == 1
assert execute("market-buy", "buy-test", "book-ordinary", "1")["replayed"]
inventory = call("GET", "estate/my", token=game)["data"]["inventory"]
assert any(row["item"] == "summon-book:ordinary" and row["amount"] == 1 for row in inventory)
heroes = execute("hero-starter", "heroes")["data"]["heroIds"]
squad = call("GET", "squads/my", token=game)["squads"][0]["id"]
for position, hero in enumerate(heroes, 1):
    call("PUT", f"squads/{squad}/members/{position}", {"heroId": hero}, game, status=204)
summon = execute("hero-summon", "summon-test", value="ordinary")["data"]
assert summon["remaining"] == 1
assert execute("hero-summon", "summon-test", value="ordinary")["replayed"]

stages = call("GET", "campaign", token=game)["stages"]
assert len(stages) == 55 and [row["id"] for row in stages if row["unlocked"]] == ["1-1"]
battle_request = {"squadId": squad, "commandId": "stage-test"}
call("POST", "campaign/stages/1-2/start", battle_request, game, status=409)
battle = call("POST", "campaign/stages/1-1/start", battle_request, game)
assert battle["kind"] == "campaign" and battle["active"]
endpoint = f"combat/battles/{battle['id']}"
timeline = call("GET", endpoint + "/timeline", token=game)
assert len(timeline["fighters"]) == 10
assert all(event["timeSeconds"] <= timeline["elapsedSeconds"] for event in timeline["events"])
assert not {"seed", "finalStates", "outcome"}.intersection(timeline)
deadline = time.monotonic() + 150
while time.monotonic() < deadline:
    result = call("GET", endpoint, token=game)
    if not result["active"]:
        break
    time.sleep(1)
else:
    raise AssertionError("Campaign battle exceeded its completion bound")
assert result["result"]["outcome"] in {1, 2, 3, 4}
if result["result"]["outcome"] == 1:
    assert result["reward"]["badges"] == 5
    stages = call("GET", "campaign", token=game)["stages"]
    assert stages[0]["cleared"] and stages[1]["unlocked"]
print(json.dumps({"accounts": "separate tokens, two characters", "regionCities": len(terrain["cities"]),
                  "market": "one debit and one consumed book", "campaign": {"stages": len(stages), "outcome": result["result"]["outcome"]}},
                 ensure_ascii=False))
