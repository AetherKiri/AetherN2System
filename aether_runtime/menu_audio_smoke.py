#!/usr/bin/env python3
"""Check audio passage time during a native menu, using a generated silent track."""
from pathlib import Path
import shutil
import sys
import tempfile
import time
import wave

from save_load_smoke import BLUE, FIXTURE, RED, Host


SCRIPT = """
chapter main {
    CreateColor("bg", 1, 0, 0, 800, 600, RED);
    CreateSound("music", BGM, "silence.wav");
    Request("music", Play);
    Request("music", CompulsorySuspend);
    WaitKey();
    $before = PassageTime("music");
    WaitKey();
    $after = PassageTime("music");
    if ($before > 100 && $after - $before < 450) {
        CreateColor("held", 2, 0, 0, 800, 600, BLUE);
    }
    Request("music", EntrustSuspend);
    WaitKey();
    $before = PassageTime("music");
    WaitKey();
    $after = PassageTime("music");
    if ($after - $before > 500) {
        CreateColor("playing", 3, 0, 0, 800, 600, WHITE);
    }
    Request("music", CompulsorySuspend);
    Request("music", Pause);
    WaitKey();
    $before = PassageTime("music");
    WaitKey();
    $after = PassageTime("music");
    if ($after - $before < 100) {
        CreateColor("paused", 4, 0, 0, 800, 600, RED);
    }
    WaitKey();
}
"""


def main(library):
    with tempfile.TemporaryDirectory() as temp:
        game = shutil.copytree(FIXTURE, Path(temp) / "game", ignore=shutil.ignore_patterns("savedata"))
        with wave.open(str(game / "silence.wav"), "wb") as out:
            out.setparams((2, 2, 48000, 0, "NONE", "not compressed"))
            out.writeframes(bytes(48000 * 4 * 14))
        (game / "nss" / "boot.nss").write_text(SCRIPT, encoding="utf-8")
        host = Host(library, Path(temp) / "cache", game)
        try:
            host.tick(28)
            time.sleep(.32)
            host.key(62)  # F5/F9 must preserve the requested policy.
            host.key(66)
            host.tick(22)
            time.sleep(.35)
            for expected in (BLUE, (255, 255, 255, 255), RED):
                host.key(40)
                host.key(41)
                host.tick(9)
                time.sleep(.9)
                host.key(41)
                host.tick(12)
                time.sleep(.2)
                host.key(40)
                host.tick(4)
                actual = host.pixel(host.frame(), 10, 10)
                assert actual == expected, (expected, actual)
        finally:
            host.destroy()
    print("Music suspension, default policy, explicit pause and save restore passed")


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve())
