"""Independent, read-only lossless page checks for the three Gallery weather tables.

Requires NumPy. Run python verify_sky_pages.py [--bed path/to/Gallery.bin]
[--page-size 512] [--export dir]. JSON goes to stdout. No engine or project files are changed.
An explicit export writes breeze.bin, cone.bin, storm.bin, aperture.bin and storm-tail.bin
as headerless little-endian uint32 arrays. aperture.bin lists mutable receiver IDs.
All offsets are in little-endian uint32 words. High bit on a page address marks a raw page. Receivers keep their original order.
The test emits SHA-256 digests of the logical uint32 streams for comparison with
an engine readback, and of the proposed packed layout for byte-for-byte checks.
A physical storm dictionary pointer still carries the original count + 3*tag.
Resolve it as tailStart + (pointer & 0x3fffffff) - count.
"""
from pathlib import Path
import argparse
import hashlib
import json
import struct
import numpy as np

U = np.dtype("<u4")
F = np.dtype("<f4")
BLOCK = 65536


def require(ok, text):
    if not ok:
        raise ValueError(text)


def words(path, offset, count, cols=1):
    require(path.stat().st_size == offset + count * cols * 4, "Length mismatch: " + str(path))
    shape = (count,) if cols == 1 else (count, cols)
    return np.memmap(path, dtype=U, mode="r", offset=offset, shape=shape)


def aperture_bits(rows, sector):
    a = int(np.floor(sector)) % 24
    b = (a + 1) % 24
    def nibble(k):
        return ((rows[:, 1 + k // 8] >> (4 * (k % 8))) & 15).astype(F)
    left, right = nibble(a), nibble(b)
    quantized = np.rint((left + (right-left)*np.float32(sector % 1)) * np.float32(256)).astype(U)
    value = ((rows[:, 0] >> 28) * 4096 + quantized).astype(F)
    return (-np.float32(2) - value).view(U)


class Source:
    def __init__(self, base, n, name):
        self.name, self.n = name, n
        self.aperture = np.empty((0, 4), dtype=U)
        self.sites = np.empty(0, dtype=U)
        self.tail = np.empty(0, dtype=U)
        path = Path(str(base) + "." + name)
        with path.open("rb") as file:
            header = struct.unpack("<4I", file.read(16))
        if name == "breeze":
            magic, self.version, size, _ = header
            require(magic == 0x5342584A and self.version in (1, 2) and size == n, "Breeze header")
            self.src = words(path, 48, n)
            ap = Path(str(base) + ".aperture")
            with ap.open("rb") as file:
                magic, version, size, num = struct.unpack("<4I", file.read(16))
            require((magic, version, size) == (0x4146584A, 1, n), "Aperture header")
            self.aperture = words(ap, 56, num, 4)
            self.sites = self.aperture[:, 0] & 0x0FFFFFFF
            require(np.all(self.sites[1:] > self.sites[:-1]) and np.all(self.sites < n), "Aperture indices")
        elif name == "cone":
            require(header[:2] == (0x3143584A, n), "Cone header")
            self.src = words(path, 72, n)
            fabric = Path(str(base) + ".fabric")
            with fabric.open("rb") as file:
                require(struct.unpack("<2I", file.read(8)) == (0x3856584A, n), "Fabric header")
            self.roles = np.memmap(fabric, mode="r", dtype="u1", offset=64, shape=(n,))
            self.pop = np.array([bin(x).count("1") for x in range(256)], dtype=U)
        else:
            magic, version, size, self.directions = header
            require(magic == 0x5453584A and version in (1, 2) and size == n, "Storm header")
            self.src = words(path, path.stat().st_size - n*4, n)
            fine = Path(str(path) + ".fine")
            with fine.open("rb") as file:
                magic, ver, size, extra, basebit, nd, nr = struct.unpack("<7I", file.read(28))
                primary, body = file.read(32), file.read(32)
            require((magic, ver, size) == (0x5253584A, 1, n), "Storm fine header")
            require(extra <= 64 and basebit < self.directions and n + 3*nd < 1<<30, "Fine capacities")
            data = words(fine, 92, nd + nr, 3)
            with path.open("rb") as file:
                check = hashlib.sha256()
                for part in iter(lambda: file.read(1 << 20), b""):
                    check.update(part)
            require(check.digest() == primary and hashlib.sha256(data).digest() == body, "Storm fine source mismatch")
            self.tail = data[:nd].reshape(-1)
            ranges = data[nd:]
            self.starts, lengths, self.tags = ranges.T
            self.ends = self.starts + lengths
            require(np.all(lengths > 0) and np.all(self.ends <= n) and
                    np.all(self.starts[1:] >= self.ends[:-1]) and np.all(self.tags < nd), "Fine ranges")

    def get(self, start, end):
        src = self.src[start:end]
        if self.name == "breeze":
            require(not np.any(src > 0xFFFFFF), "Invalid breeze word")
            return (src | np.uint32(0xBE000000)) if self.version == 2 else src.astype(F).view(U)
        if self.name == "cone":
            r = self.roles[start:end]
            return ((src & 0xFFFFFF) | (self.pop[src >> 24] << 24) |
                    (((r >= 1) & (r <= 4)).astype(U) << 28))
        # Verbatim primary words except valid mixed references from FineStore.Encode.
        result = src.copy()
        lo = np.searchsorted(self.ends, start, side="right")
        hi = np.searchsorted(self.starts, end, side="left")
        if lo < hi:
            left = np.maximum(self.starts[lo:hi], start) - start
            right = np.minimum(self.ends[lo:hi], end) - start
            tags = self.tags[lo:hi]
            # Index only receiver positions in intersecting intervals, including cross-page spans.
            lengths = (right-left).astype(np.int64)
            pos = np.repeat(left.astype(np.int64) - (np.cumsum(lengths)-lengths), lengths)
            pos += np.arange(len(pos))
            tag = np.repeat(tags, lengths)
            require(np.array_equal(result[pos], self.tail[3*tag] | 0x80000000), "Storm mixed pattern mismatch")
            result[pos] = 0xC0000000 | (self.n + 3*tag)
        return result


def verify(source, page, export=None):
    n = source.n
    pages, m = (n+page-1)//page, (n+3)//4
    first = m + pages
    codes = np.zeros(m, dtype=U)
    lanes = codes.view("u1")
    offsets = np.empty(pages, dtype=U)
    palette = bytearray()
    largest = raw_pages = 0
    original = hashlib.sha256()
    for start in range(0, n, BLOCK):
        end = min(start + BLOCK, n)
        values = source.get(start, end)
        original.update(values)
        if export is not None:
            with (export / (source.name + '.bin')).open('wb' if start == 0 else 'ab') as out:
                out.write(values)
        keys = values.astype("<u8")
        lo, hi = np.searchsorted(source.sites, (start, end))
        # Each mutable footprint owns a distinct word, even if its initial value is shared.
        sites = source.sites[lo:hi]
        keys[sites-start] = (1 << 32) + sites.astype("<u8")
        for a in range(start, end, page):
            b = min(a+page, end)
            _, ids, inverse = np.unique(keys[a-start:b-start], return_index=True, return_inverse=True)
            count = len(ids)
            largest = max(largest, count)
            offsets[a//page] = first + len(palette)//4
            if count > 256:
                raw_pages += 1
                offsets[a//page] |= np.uint32(0x80000000)
                palette.extend(values[a-start:b-start].tobytes())
                continue
            order = np.argsort(ids)
            remap = np.empty(count, dtype="u1")
            remap[order] = np.arange(count, dtype="u1")
            lanes[a:b] = remap[inverse.reshape(-1)]
            palette.extend(values[a-start + ids[order]].tobytes())
    if export is not None and source.name == 'breeze':
        source.sites.astype(U).tofile(export / 'aperture.bin')
    if export is not None and source.name == 'storm':
        source.tail.astype(U).tofile(export / 'storm-tail.bin')
    tail_start = first + len(palette)//4
    require(tail_start < 1<<31, 'Page pointer overflow')
    packed = np.empty(tail_start + source.tail.size, dtype=U)
    packed[:m], packed[m:first] = codes, offsets
    packed[first:tail_start] = np.frombuffer(palette, dtype=U)
    packed[tail_start:] = source.tail
    del palette, lanes, codes, offsets
    require(np.array_equal(packed[tail_start:], source.tail), "Pattern tail changed")
    digest = hashlib.sha256(packed).hexdigest()

    def address(i):
        # Equivalent to the shader. Low byte is receiver 4*k.
        base = packed[m + i//page]
        code = (packed[i >> 2] >> ((i & 3)*8)) & 255
        return (base & 0x7FFFFFFF) + np.where((base >> 31) != 0, i % page, code)

    decoded = hashlib.sha256()
    writes = address(source.sites)
    require(np.unique(writes).size == writes.size, "Writable palette collision")
    sectors = [0.0, 3.375, 11.5, 23.875] if len(writes) else []
    edits = [aperture_bits(source.aperture, sector) for sector in sectors]
    for start in range(0, n, BLOCK):
        end = min(start + BLOCK, n)
        want = source.get(start, end)
        addresses = address(np.arange(start, end, dtype=U))
        have = packed[addresses]
        require(np.array_equal(want, have), "Decode mismatch at block " + str(start))
        decoded.update(have)
        if source.name == "storm":
            refs = have[(have & 0xC0000000) == 0xC0000000] & 0x3FFFFFFF
            rel = refs - n
            require(np.all(refs >= n) and np.all(rel % 3 == 0) and np.all(rel+2 < source.tail.size), "Invalid fine pointer")
            for lane in (0, 1, 2):
                require(np.array_equal(packed[tail_start + rel + lane], source.tail[rel + lane]), "Fine payload")
        if len(writes):
            lo, hi = np.searchsorted(source.sites, (start, end))
            saved = packed[writes]
            for update in edits:
                packed[writes] = update
                expected = want.copy()
                expected[source.sites[lo:hi]-start] = update[lo:hi]
                require(np.array_equal(packed[addresses], expected), "Aperture write affected another site")
            packed[writes] = saved
    require(original.digest() == decoded.digest(), "Stream digest mismatch")
    old_bytes = (n + source.tail.size)*4
    return dict(sites=n, pages=pages, max_page_codes=largest, raw_pages=raw_pages, palette_words=tail_start-first,
                mutable_sites=int(writes.size), test_sectors=sectors, tail_words=int(source.tail.size),
                tail_start=tail_start, source_sha256=original.hexdigest(), decoded_sha256=decoded.hexdigest(),
                packed_sha256=digest, equal=True, before_bytes=old_bytes, after_bytes=packed.nbytes,
                saved_bytes=old_bytes-packed.nbytes)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    default = Path(__file__).resolve().parents[1] / "R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin"
    parser.add_argument("--bed", type=Path, default=default)
    parser.add_argument("--page-size", type=int, default=512)
    parser.add_argument("--export", type=Path, help="Write the original logical words and aperture site IDs")
    args = parser.parse_args()
    if args.export is not None:
        args.export.mkdir(parents=True, exist_ok=True)
    require(args.page_size > 0 and args.page_size % 4 == 0 and BLOCK % args.page_size == 0, "Invalid page size")
    with args.bed.open("rb") as file:
        magic, count = struct.unpack("<2I", file.read(8))
    require(magic in (0x4A585303, 0x4A585304) and count > 0, "Receiver header")
    tables = {name: verify(Source(args.bed, count, name), args.page_size, args.export)
              for name in ("breeze", "cone", "storm")}
    total = sum(v["saved_bytes"] for v in tables.values())
    print(json.dumps(dict(page_size=args.page_size, tables=tables, saved_bytes=total,
                          saved_MiB=total/1048576), indent=2))


if __name__ == "__main__":
    main()
