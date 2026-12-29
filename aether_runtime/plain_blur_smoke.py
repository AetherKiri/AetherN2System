#!/usr/bin/env python3
"""Verify SCREEN/VIDEO snapshots and passive Plain effects through the NativeAOT ABI."""
import ctypes as C
import pathlib
import shutil
import sys
import tempfile
import time

root = pathlib.Path(__file__).resolve().parent.parent
library = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else root / 'aether_runtime/build/osx-arm64/aether_n2system.dylib'
lib = C.CDLL(str(library.resolve()))

class Frame(C.Structure):
    _fields_ = [('pixels', C.POINTER(C.c_uint8)), ('width', C.c_uint32), ('height', C.c_uint32), ('stride', C.c_uint32), ('sequence', C.c_uint64)]

lib.aether_n2system_create.argtypes = [C.c_char_p, C.c_char_p, C.c_uint32, C.c_uint32, C.POINTER(C.c_void_p)]
lib.aether_n2system_last_error.argtypes = [C.c_void_p]
lib.aether_n2system_last_error.restype = C.c_char_p
lib.aether_n2system_tick.argtypes = [C.c_void_p, C.c_double]
lib.aether_n2system_frame.argtypes = [C.c_void_p, C.POINTER(Frame)]
lib.aether_n2system_event.argtypes = [C.c_void_p, C.c_uint32, C.c_int32, C.c_float, C.c_float]
lib.aether_n2system_destroy.argtypes = [C.c_void_p]

with tempfile.TemporaryDirectory(prefix='aether-mask-transition-') as cache:
    for width, height in ((320, 180),):
        handle = C.c_void_p()
        def check(result):
            if result:
                raise RuntimeError((lib.aether_n2system_last_error(handle) or b'Unknown host error').decode())
        def tick(count=1):
            for _ in range(count):
                check(lib.aether_n2system_tick(handle, 1 / 60))
        def sample(x, y):
            frame = Frame()
            check(lib.aether_n2system_frame(handle, C.byref(frame)))
            scale = min(width / 320, height / 180)
            px, py = int((width - 320 * scale) / 2 + x * scale), int((height - 180 * scale) / 2 + y * scale)
            offset = py * frame.stride + px * 4
            return tuple(C.string_at(C.addressof(frame.pixels.contents) + offset, 4))
        def near(actual, expected):
            assert all(abs(a - b) <= 2 for a, b in zip(actual, expected)), (actual, expected)
        def advance(count=30, key=40):
            check(lib.aether_n2system_event(handle, 1, key, 0, 0))
            tick()
            check(lib.aether_n2system_event(handle, 2, key, 0, 0))
            tick(count)
        def scanline():
            return [sample(x, 90) for x in range(width)]
        game = shutil.copytree(root / 'aether_runtime/fixtures/plain_blur', pathlib.Path(cache) / 'game',
                               ignore=shutil.ignore_patterns('savedata'))
        check(lib.aether_n2system_create(str(game).encode(),
            str(pathlib.Path(cache) / str(width)).encode(), width, height, C.byref(handle)))
        try:
            deadline = time.monotonic() + 5
            while True:
                tick()
                initial = [sample(x, 60)[0] for x in (100, 101, 102, 103)]
                if max(initial) - min(initial) > 150 and sample(100, 60)[1] < 20:
                    break
                if time.monotonic() >= deadline:
                    raise AssertionError('initial blur pattern did not finish loading')
                time.sleep(.01)
            before = [sample(x, 60)[0] for x in (100, 101, 102, 103)]
            assert max(before) - min(before) > 150, before
            advance()
            blurred = [sample(x, 60)[0] for x in (100, 101, 102, 103)]
            assert max(blurred) - min(blurred) < 12, blurred
            assert all(70 < value < 180 for value in blurred), blurred
            tick(10)
            assert [sample(x, 60)[0] for x in (100, 101, 102, 103)] == blurred
            advance()
            restored = [sample(x, 60)[0] for x in (100, 101, 102, 103)]
            assert restored == before, (before, restored)
            advance()
            crop = [sample(x, 60)[0] for x in (40, 41, 42, 43)]
            assert max(crop) - min(crop) > 100, crop
            assert sample(200, 60)[:3] == (0, 0, 0)
            advance()
            blurred_crop = [sample(x, 60)[0] for x in (40, 41, 42, 43)]
            assert max(blurred_crop) - min(blurred_crop) < 12, blurred_crop
            assert all(70 < value < 180 for value in blurred_crop), blurred_crop
            assert sample(200, 60)[:3] == (0, 0, 0)
            advance()
            assert [sample(x, 60)[0] for x in (40, 41, 42, 43)] == crop
            advance()
            strongest = [sample(x, 60)[0] for x in (40, 41, 42, 43)]
            assert max(strongest) - min(strongest) < 12, strongest
            # Every native box-blur pass attenuates both color and alpha.
            # The strongest 32-pass shade is visibly darker than MEDIUM.
            assert all(50 < value < 100 for value in strongest), strongest
            advance()
            assert [sample(x, 60)[0] for x in (40, 41, 42, 43)] == strongest, 'NORMAL must retain the active shade'
            advance()
            assert [sample(x, 60)[0] for x in (40, 41, 42, 43)] == crop
            original = [sample(x, 60) for x in (40, 41, 42, 43)]
            advance()
            for x, (r, g, b, a) in zip((40, 41, 42, 43), original):
                # Filtering happens on the source texels before subpixel crop sampling.
                # Black maps to (30,30,0); white maps to (255,255,253).
                assert r == g == b
                warm = round(30 + 225 * r / 255)
                near(sample(x, 60), (warm, warm, round(253 * r / 255), a))
            advance()
            for x in (40, 41, 42, 43):
                r, g, b, _ = sample(x, 60)
                assert r == g == b
            advance()
            assert [sample(x, 60) for x in (40, 41, 42, 43)] == original
            advance()
            near(sample(160, 90), (191, 127, 63, 255))
            advance()
            gray = (28 * 64 >> 8) + (151 * 128 >> 8) + (77 * 192 >> 8)
            near(sample(160, 90), (gray, gray + 20, gray + 80, 255))
            advance()
            near(sample(160, 90), (64, 128, 192, 255))
            advance()
            rain = scanline()
            tick(5)
            assert rain[:160] != scanline()[:160] and len(set(rain[160:])) == 1
            advance()
            falling = scanline()
            tick(12)
            assert falling != scanline(), 'drop texture did not move'
            advance()
            stripes = scanline()
            advance()
            lens = scanline()
            assert lens != stripes and len(set(lens)) > 2, 'lens did not refract the background'
            advance(key=62)
            advance()
            assert scanline() == stripes, 'lens persisted after deletion'
            advance(key=66)
            assert scanline() == lens, 'lens did not survive quickload'
            advance()
            advance()
            moving = scanline()
            head = next(x for x, color in enumerate(moving) if color[0] > 240)
            assert 100 < head < 200, head
            for age in range(1, 4):
                near(moving[head + 5 - age * 30], (128, 0, 0, 255))
            tick(60)
            assert all(color[0] == 0 for color in scanline()[:300]), 'trail persisted after motion ended'
            advance()
            assert not any(20 < color[0] < 230 for color in scanline()), 'SetBlur(false) left a trail'
            tick(60)
            unlocked = scanline()
            advance()
            tick(10)
            assert scanline() == unlocked, 'LockVideo must hold the last submitted frame'
            advance()
            assert sample(100, 90)[1] > 100, 'unlock must present changes made while locked'
            print(f'{width}x{height} GPU blur, motion trails, tone filters, rain, textured drops, lens and restoration passed')
        finally:
            lib.aether_n2system_destroy(handle)
