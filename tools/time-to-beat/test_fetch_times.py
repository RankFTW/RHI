"""python test_fetch_times.py: the collecting logic against a small fake IGDB."""
import re
import unittest

import fetch_times as ft

ROWS = {
    "game_time_to_beats": [{"id": i, "game_id": 100 + i, "hastily": 36000, "normally": 72000, "completely": 0, "count": i} for i in range(1, 1202)]
                          + [{"id": 5000, "game_id": 9999, "count": 3}],
    "external_game_sources": [{"id": 5, "name": "GOG"}, {"id": 1, "name": "Steam"}],
    "games": [{"id": 100 + i, "name": f"Game {i}", "slug": f"game-{i}"} for i in range(1, 1202)] + [{"id": 7000, "name": "Game 1 GOTY", "version_parent": 101}],
    "external_games": [{"id": 1, "game": 101, "uid": "10", "external_game_source": 1}, {"id": 2, "game": 7000, "uid": "11", "external_game_source": 1},
                       {"id": 3, "game": 102, "uid": "not-a-number", "external_game_source": 1}, {"id": 4, "game": 102, "uid": "12", "external_game_source": 5}],
}


class Fake(ft.Igdb):
    def __init__(self):
        pass

    def query(self, endpoint, body):
        rows = ROWS[endpoint]
        if m := re.search(r"id > (\d+)", body):
            rows = [r for r in rows if r["id"] > int(m[1])]
        for field, ids in re.findall(r"(\w+) = \(([\d,]+)\)", body):
            rows = [r for r in rows if r.get(field) in set(map(int, ids.split(",")))]
        if m := re.search(r"external_game_source = (\d+)", body):
            rows = [r for r in rows if r["external_game_source"] == int(m[1])]
        return sorted(rows, key=lambda r: r["id"])[:int(re.search(r"limit (\d+)", body)[1])]


class Tests(unittest.TestCase):
    def test_collect(self):
        games = ft.collect(Fake())
        self.assertEqual(1201, len(games))  # more than two pages; the game without times is left out
        self.assertEqual(["Game 1", 600, 1200, 0, 1, [10, 11], "game-1"], games[0])  # its GOTY edition's AppID too
        self.assertEqual([], games[1][5])  # neither a bad id nor another store's counts as a Steam AppID

    def test_figures_that_cant_be_right(self):
        h = 60
        self.assertEqual([10 * h, 20 * h, 30 * h], ft.sane(10 * h, 20 * h, 30 * h))
        self.assertEqual([0, 33 * h, 71 * h], ft.sane(1018 * h, 33 * h, 71 * h))  # over 1,000 hours
        self.assertEqual([0, 33 * h, 71 * h], ft.sane(600 * h, 33 * h, 71 * h))  # main story longer than both others
        self.assertEqual([4 * h, 0, 0], ft.sane(4 * h, 48 * h, 8 * h))  # extras or 100%: can't tell
        self.assertEqual([0, 0, 0], ft.sane(50 * h, 10 * h, 0))
        self.assertEqual([10 * h, 0, 0], ft.sane(10 * h, 0, 0))
        self.assertEqual([21 * h, 20 * h, 0], ft.sane(21 * h, 20 * h, 0))  # close enough

    def test_names(self):
        self.assertEqual(ft.key("ABZÛ"), ft.key("Abzu™"))


if __name__ == "__main__":
    unittest.main()
