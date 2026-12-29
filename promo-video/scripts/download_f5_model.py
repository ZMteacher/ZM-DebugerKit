#!/usr/bin/env python3
"""High-speed 16-connection HTTP Range downloader for F5TTS_v1_Base weights from ModelScope China CDN."""

import concurrent.futures
import os
import sys
import threading
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "models" / "F5TTS_v1_Base"
CKPT_OUT = OUT_DIR / "model_1250000.safetensors"
URL = "https://huggingface.co/SWivid/F5-TTS/resolve/main/F5TTS_v1_Base/model_1250000.safetensors"
EXPECTED_SIZE = 1348435761
WORKERS = 16
CHUNK_SIZE = 8 * 1024 * 1024  # 8 MiB per range task


def resolve_final_url(url: str) -> tuple[str, int]:
    req = urllib.request.Request(url, method="HEAD", headers={"User-Agent": "Mozilla/5.0"})
    with urllib.request.urlopen(req, timeout=15) as resp:
        final_url = resp.geturl()
        length = int(resp.headers.get("Content-Length", "0"))
        return final_url, length


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    if CKPT_OUT.exists() and CKPT_OUT.stat().st_size == EXPECTED_SIZE:
        print(f"[download] Already complete: {CKPT_OUT} ({EXPECTED_SIZE} bytes)")
        return

    final_url, total_size = resolve_final_url(URL)
    if total_size <= 0:
        total_size = EXPECTED_SIZE
    print(f"[download] ModelScope resolved ({total_size / (1024*1024):.1f} MiB), starting {WORKERS} parallel streams...")

    tmp_file = CKPT_OUT.with_suffix(".safetensors.part")
    with open(tmp_file, "wb") as f:
        f.truncate(total_size)

    ranges = []
    for start in range(0, total_size, CHUNK_SIZE):
        end = min(total_size - 1, start + CHUNK_SIZE - 1)
        ranges.append((start, end))

    done_bytes = 0
    lock = threading.Lock()
    t0 = time.perf_counter()
    last_print = [0.0]

    def fetch_range(rng: tuple[int, int]) -> None:
        nonlocal done_bytes
        start, end = rng
        expected = end - start + 1
        for attempt in range(4):
            try:
                req = urllib.request.Request(
                    final_url,
                    headers={
                        "User-Agent": "Mozilla/5.0",
                        "Range": f"bytes={start}-{end}",
                    },
                )
                buf = bytearray()
                with urllib.request.urlopen(req, timeout=40) as resp:
                    while True:
                        blk = resp.read(256 * 1024)
                        if not blk:
                            break
                        buf.extend(blk)
                        with lock:
                            done_bytes += len(blk)
                            now = time.perf_counter()
                            if now - last_print[0] >= 2.0:
                                elapsed = max(0.01, now - t0)
                                mb = done_bytes / (1024 * 1024)
                                tot_mb = total_size / (1024 * 1024)
                                spd = mb / elapsed
                                print(
                                    f"  {mb:6.1f} / {tot_mb:.1f} MiB ({100.0*done_bytes/total_size:5.1f}%)  speed={spd:5.2f} MiB/s",
                                    flush=True,
                                )
                                last_print[0] = now

                if len(buf) != expected:
                    raise IOError(f"Short read {len(buf)} != {expected}")

                with lock:
                    with open(tmp_file, "r+b") as wf:
                        wf.seek(start)
                        wf.write(buf)
                return
            except Exception as e:
                if attempt == 3:
                    raise RuntimeError(f"Range {start}-{end} failed: {e}") from e
                # Rollback partial count for this failed attempt
                with lock:
                    done_bytes = max(0, done_bytes - len(buf))
                time.sleep(1.5 * (attempt + 1))

    with concurrent.futures.ThreadPoolExecutor(max_workers=WORKERS) as ex:
        list(ex.map(fetch_range, ranges))

    if tmp_file.stat().st_size != total_size:
        raise RuntimeError(f"Size mismatch: {tmp_file.stat().st_size} != {total_size}")

    if CKPT_OUT.exists():
        CKPT_OUT.unlink()
    tmp_file.rename(CKPT_OUT)
    elapsed = time.perf_counter() - t0
    print(f"[DONE] Downloaded {CKPT_OUT.name} ({total_size/(1024*1024):.1f} MiB) in {elapsed:.1f}s ({(total_size/(1024*1024))/max(0.1,elapsed):.2f} MiB/s)!")


if __name__ == "__main__":
    main()
