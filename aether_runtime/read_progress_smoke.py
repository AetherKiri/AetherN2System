#!/usr/bin/env python3
"""Verify Conquest persistence and unread skip cancellation across fresh hosts."""
from pathlib import Path
import shutil
import sys
import tempfile

from save_load_smoke import BLUE, YELLOW, Host


def main(library):
    fixture = Path(__file__).parent / "fixtures" / "read_progress"
    with tempfile.TemporaryDirectory() as temp:
        game = shutil.copytree(fixture, Path(temp) / "game", ignore=shutil.ignore_patterns("savedata"))
        # First run marks a page and skips it. The next clears it and must
        # stop on the unread page. Reopening verifies that the clear persisted.
        for expected in (BLUE, YELLOW, BLUE):
            host = Host(library, Path(temp) / "cache", game)
            try:
                host.tick(70)
                actual = host.pixel(host.frame(), 10, 10)
                assert actual == expected, (expected, actual)
            finally:
                host.destroy()
    print("Conquest read, clear, restart and skip cancellation passed")


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve())
