"""Collects time-to-beat figures from IGDB's official API into one file for RHI's Time to beat card.

    python fetch_times.py --setup         ask for the IGDB (Twitch app) key and save it outside the repo
    python fetch_times.py out.json        collect everything into out.json
    python fetch_times.py --check out.json   how many games of this PC's RHI library the file covers

The key comes from the environment (IGDB_CLIENT_ID, IGDB_CLIENT_SECRET: the GitHub job) or the file --setup
saves. IGDB allows storing the data and serving it to users (api-docs.igdb.com, Business FAQ 3); show that
it's from IGDB. Standard library only.

Output: {"version": 1, "generated": "2026-12-12", "games": [[name, main, extras, complete, submissions, [Steam AppIDs], IGDB page], ...]}
Times are in minutes, 0 = IGDB has none.
"""
import getpass
import json
import os
import re
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from datetime import date

API = "https://api.igdb.com/v4/"
BATCH = 500          # IGDB's maximum per request
PAUSE = 0.3          # at most 4 requests a second
KEY_FILE = os.path.join(os.environ.get("LOCALAPPDATA") or os.path.expanduser("~"), "RHI-dev", "igdb.json")


def load_key():
    cid, secret = os.environ.get("IGDB_CLIENT_ID"), os.environ.get("IGDB_CLIENT_SECRET")
    if cid and secret:
        return cid, secret
    try:
        with open(KEY_FILE, encoding="utf-8") as f:
            saved = json.load(f)
        return saved["client_id"], saved["client_secret"]
    except (OSError, KeyError, ValueError):
        sys.exit("No IGDB key. Run: python fetch_times.py --setup")


def get_token(cid, secret):
    body = urllib.parse.urlencode({"client_id": cid, "client_secret": secret, "grant_type": "client_credentials"}).encode()
    try:
        with urllib.request.urlopen(urllib.request.Request("https://id.twitch.tv/oauth2/token", data=body), timeout=30) as r:
            return json.load(r)["access_token"]
    except urllib.error.HTTPError as e:
        sys.exit(f"Twitch didn't accept the key (HTTP {e.code}). Check the Client ID and Client Secret.")


class Igdb:
    def __init__(self, cid, token):
        self.headers = {"Client-ID": cid, "Authorization": "Bearer " + token, "Accept": "application/json"}
        self.requests = 0

    def query(self, endpoint, body):
        for attempt in range(6):
            time.sleep(PAUSE)
            self.requests += 1
            try:
                with urllib.request.urlopen(urllib.request.Request(API + endpoint, data=body.encode(), headers=self.headers), timeout=60) as r:
                    return json.load(r)
            except urllib.error.HTTPError as e:
                if e.code != 429 and e.code < 500:
                    sys.exit(f"IGDB {endpoint}: HTTP {e.code} {e.read()[:300]!r}")
                error = e
            except (urllib.error.URLError, TimeoutError) as e:
                error = e
            time.sleep(2 ** attempt)
        sys.exit(f"IGDB {endpoint}: gave up after 6 tries ({error})")

    def all(self, endpoint, fields, where=""):
        """Every row, in id order (an id to start from, instead of an offset that gets slow and can skip rows)."""
        last = 0
        while True:
            rows = self.query(endpoint, f"fields {fields}; where id > {last}{' & ' + where if where else ''}; sort id asc; limit {BATCH};")
            yield from rows
            if len(rows) < BATCH:
                return
            last = rows[-1]["id"]

    def by(self, endpoint, fields, field, values, where=""):
        """Every row whose <field> is one of the values."""
        values = sorted(values)
        for i in range(0, len(values), BATCH // 2):
            ids = ",".join(map(str, values[i:i + BATCH // 2]))
            yield from self.all(endpoint, fields, f"{field} = ({ids}){' & ' + where if where else ''}")


def minutes(seconds):
    return round(seconds / 60) if seconds and seconds > 0 else 0


MOST = 1000 * 60     # no average is 1,000 hours: someone typed their lifetime playtime (33,501 h for Garry's Mod)


def sane(main, extras, full):
    """Drops figures that can't be right. Many games have a few submissions, so one bad entry ruins an average:
    main story <= with extras <= 100% (give or take 10%), and the one that breaks the order goes."""
    t = [m if 0 < m <= MOST else 0 for m in (main, extras, full)]

    def broken(v):
        v = [x for x in v if x]
        return any(a > b * 1.1 for a, b in zip(v, v[1:]))

    if not broken(t):
        return t
    fixes = [f for f in ([0 if i == drop else x for i, x in enumerate(t)] for drop in range(3) if t[drop]) if not broken(f) and sum(map(bool, f)) > 1]
    if len(fixes) == 1:
        return fixes[0]
    # Can't tell which one is wrong: keep what every possible fix has in common
    return [x if fixes and all(f[i] for f in fixes) else 0 for i, x in enumerate(t)]


def collect(api):
    times = {}
    for t in api.all("game_time_to_beats", "game_id,hastily,normally,completely,count"):
        row = [*sane(minutes(t.get("hastily")), minutes(t.get("normally")), minutes(t.get("completely"))), t.get("count") or 0]
        if any(row[:3]) and t.get("game_id"):
            times[t["game_id"]] = row
    print(f"{len(times)} games with times", file=sys.stderr)

    steam = next((s["id"] for s in api.query("external_game_sources", "fields name; limit 500;") if s.get("name", "").lower() == "steam"), None)
    if steam is None:
        sys.exit("IGDB has no external game source called Steam")

    found = {g["id"]: g for g in api.by("games", "name,slug", "id", times) if g.get("name")}
    # Other editions (Game of the Year…) have their own Steam AppID and usually no times: they use the main game's
    main_of = {g["id"]: g["version_parent"] for g in api.by("games", "version_parent", "version_parent", times) if g["id"] not in times}
    apps = {}
    for own_first in (times, main_of):
        for x in api.by("external_games", "game,uid", "game", own_first, f"external_game_source = {steam}"):
            uid, game = str(x.get("uid", "")), main_of.get(x["game"], x["game"])
            if uid.isdigit() and int(uid) not in apps:
                apps[int(uid)] = game
    ids = {}
    for app, game in apps.items():
        ids.setdefault(game, []).append(app)
    return [[found[g]["name"], *times[g], sorted(ids.get(g, [])), found[g].get("slug", "")] for g in sorted(found)]


def write(path, games):
    if len(games) < 1000:
        sys.exit(f"Only {len(games)} games: something is wrong, so the file isn't replaced")
    rows = ",\n".join(json.dumps(g, ensure_ascii=False, separators=(",", ":")) for g in games)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(f'{{"version":1,"generated":"{date.today()}","source":"IGDB","games":[\n{rows}\n]}}\n')
    print(f"{len(games)} games, {sum(1 for g in games if g[5])} with a Steam AppID, {os.path.getsize(path) / 1e6:.1f} MB", file=sys.stderr)


def key(name):
    """Letters and digits only, so "ABZÛ" and "Abzu™" match."""
    name = unicodedata.normalize("NFKD", name.replace("™", "").replace("®", "").replace("©", ""))
    return re.sub(r"[^a-z0-9]", "", name.lower())


def check(path):
    """Runs on this PC only: compares names and AppIDs locally, sends nothing."""
    with open(path, encoding="utf-8") as f:
        games = json.load(f)["games"]
    by_app = {a: g for g in games for a in g[5]}
    by_name = {}
    for g in games:
        k = key(g[0])
        if k and (k not in by_name or g[4] > by_name[k][4]):
            by_name[k] = g
    rhi = os.path.join(os.environ["LOCALAPPDATA"], "RHI")
    with open(os.path.join(rhi, "game_library.json"), encoding="utf-8-sig") as f:
        library = json.load(f)["Games"]
    found = {"AppID": 0, "name": 0}
    missing = []
    for game in library:
        hit, how = by_app.get(game.get("SteamAppId")), "AppID"
        if not hit:
            hit, how = by_name.get(key(game["Name"])), "name"
        if not hit:
            missing.append(f"{game['Name']} ({game['Source']})")
            continue
        found[how] += 1
        print(f"{game['Name'][:45]:45} {how:5} {hit[1] / 60:6.1f} {hit[2] / 60:6.1f} {hit[3] / 60:6.1f} h  ({hit[4]} players)  {hit[0]}")
    print(f"\n{sum(found.values())} of {len(library)} covered ({found['AppID']} by AppID, {found['name']} by name)\nMissing: " + "; ".join(missing))


def setup():
    cid = input("Client ID: ").strip()
    secret = getpass.getpass("Client Secret (not shown while you paste): ").strip()
    get_token(cid, secret)
    os.makedirs(os.path.dirname(KEY_FILE), exist_ok=True)
    with open(KEY_FILE, "w", encoding="utf-8") as f:
        json.dump({"client_id": cid, "client_secret": secret}, f)
    print(f"The key works. Saved to {KEY_FILE}")


if __name__ == "__main__":
    args = sys.argv[1:]
    if args == ["--setup"]:
        setup()
    elif len(args) == 2 and args[0] == "--check":
        sys.stdout.reconfigure(encoding="utf-8")
        check(args[1])
    elif len(args) == 1 and not args[0].startswith("-"):
        client_id, client_secret = load_key()
        write(args[0], collect(Igdb(client_id, get_token(client_id, client_secret))))
    else:
        sys.exit(__doc__)
