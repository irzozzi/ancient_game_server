#!/usr/bin/env python3
"""Verify web session restoration, profile, gift and storefront on a loopback demo."""
import argparse
import http.cookiejar
import json
import urllib.error
import urllib.parse
import urllib.request
from uuid import uuid4


def call(opener, method, path, body=None, token=None, expected=200):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(f"{base}/api/{path}", data=data, headers=headers, method=method)
    try:
        with opener.open(request, timeout=20) as response:
            code = response.status
            content = response.read()
    except urllib.error.HTTPError as error:
        code = error.code
        content = error.read()
    assert code == expected, f"{method} {path} returned {code}, expected {expected}"
    return json.loads(content) if code == 200 and content else None


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--base", default="http://127.0.0.1:5088")
base = parser.parse_args().base.rstrip("/")
assert urllib.parse.urlparse(base).hostname in {"127.0.0.1", "localhost"}, "Use a synthetic loopback demo"
cookies = http.cookiejar.CookieJar()
browser = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cookies))
anonymous = urllib.request.build_opener()
suffix = uuid4().hex[:10]
credentials = {"username": "web_" + suffix, "password": uuid4().hex}
legacy = call(anonymous, "POST", "auth/register", credentials)
profile = legacy["playerId"]
call(browser, "GET", "session/web", expected=401)
saved = call(browser, "POST", "session/web/remember-player", token=legacy["token"])
assert saved["game"]["playerId"] == profile and not saved["accountToken"]
restored = call(browser, "GET", "session/web")
assert restored["game"]["playerId"] == profile and not restored["accountToken"]
call(browser, "POST", "session/web/logout", expected=204)
call(browser, "GET", "session/web", expected=401)

login = {"login": credentials["username"], "password": credentials["password"], "rememberWeb": True}
signed_in = call(browser, "POST", "session/login", login)
assert signed_in["game"]["playerId"] == profile
stored = next(cookie for cookie in cookies if cookie.name == "ancient.sid")
assert stored.expires and stored.get_nonstandard_attr("samesite", stored.get_nonstandard_attr("SameSite")) == "strict"
assert any(key.lower() == "httponly" for key in stored._rest)
resumed = call(browser, "GET", "session/web")
assert resumed["game"]["playerId"] == profile
token = resumed["game"]["token"]
account = resumed["accountToken"]
cities = call(browser, "GET", "game/cities?continentId=1")
city = next(city for city in cities if city["canSettle"])
call(browser, "POST", "game/spawn", {"cityId": city["id"], "continentId": 1}, token)
info = call(browser, "GET", "profile/me", token=token)
assert info["id"] == profile and "basePower" in info
assert call(browser, "GET", "estate/guide", token=token)["steps"][0]["current"] == 0

def command(action, name, target="", expected=200):
    return call(browser, "POST", f"estate/commands/{action}", {"commandId": name, "targetId": target}, token, expected)

store = call(browser, "GET", "estate/storefront", token=token)
assert not store["dailyGift"]["claimed"] and all(pack["rubles"] > 0 for pack in store["packs"])
gift = command("store-gift", "gift")
assert gift["data"]["reward"]["zlatniki"] > 0
assert command("store-gift", "gift")["replayed"]
command("store-gift", "different-gift-id", expected=409)
assert call(browser, "GET", "estate/storefront", token=token)["dailyGift"]["claimed"]
if store["demoCheckout"]:
    order = command("store-test-buy", "test-order", store["packs"][0]["id"])
    assert order["data"]["demo"]
    assert command("store-test-buy", "test-order", store["packs"][0]["id"])["replayed"]
else:
    command("store-test-buy", "disabled", store["packs"][0]["id"], expected=403)

call(browser, "POST", "session/characters/leave", token=account, expected=204)
assert call(browser, "GET", "session/web")["game"] is None
call(browser, "POST", f"session/characters/{profile}/select", token=account)
assert call(browser, "GET", "session/web")["game"]["playerId"] == profile
token = call(browser, "GET", "session/web")["game"]["token"]
assert call(browser, "GET", "profile/me", token=token)["cityId"] == city["id"]
call(browser, "POST", "session/web/logout", expected=204)
call(browser, "GET", "session/web", expected=401)
print(json.dumps({"legacyProfilePreserved": True, "cookieRestoresSelection": True,
                  "profileAndGuide": True, "giftOnce": True,
                  "demoCheckout": store["demoCheckout"]}, ensure_ascii=False))
