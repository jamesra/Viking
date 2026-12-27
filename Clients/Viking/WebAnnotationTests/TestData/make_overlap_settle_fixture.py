"""Writes TestData/RC1_z251_1446930_3483_settle.txt for OverlapSettleFixtureTests from one SETTLE_DUMP of the overlap-settling
prototype (D:/src/git/VikingSlackUsersAI/Automatic Improvement Reports/Client/overlap-settling-prototype/settle_overlaps.py, the
rule James approved in batch overlap-settling-2026-12-23a).

Run the prototype on the pair with the dump on, then this script:

    SETTLE_ONLY=1446930 SETTLE_DUMP=<dir>/pair.npz uv run --no-project --python 3.12 --with shapely --with grpcio
        --with protobuf --with numpy --with scipy --with pillow --with matplotlib --with contourpy
        --with opencv-python-headless python settle_overlaps.py --volumes RC1 --out <dir>/out
    uv run --no-project --python 3.12 --with numpy --with shapely python make_overlap_settle_fixture.py <dir>/pair.npz

The file holds, one per line: A0 and B0 (the drawn outlines, clipped to a box that reaches past every distance the settle
reads), the overlap I, Python's settled A and B clipped to the same box and thinned by SIMPLIFY, then the logit lattice: x centres, y centres, and the
smoothed logits of the A run and the B run (row-major, rows along y). Mosaic coordinates at downsample 1.
"""
import sys
from pathlib import Path

import numpy as np
import shapely.geometry as sg
import shapely.wkt as sw

# Python's settled outlines are sampled every 0.5 px; thinning them by a tenth of the test's 1 px tolerance keeps the file small.
SIMPLIFY = 0.1
# Past the crop (64 px pad) plus the signed-distance reach (2 x 40 + 2 x 4 px): clipped edges never reach the settle.
CLIP_PAD = 400
OUT = Path(__file__).with_name("RC1_z251_1446930_3483_settle.txt")


def main(dump: str) -> None:
    d = np.load(dump)
    A0, B0, I, _I_pad, I_all, A_new, B_new = [sw.loads(line) for line in
                                              Path(dump + ".wkt").read_text(encoding="utf-8").splitlines()]
    x0, y0, x1, y1 = I_all.bounds
    box = sg.box(x0 - CLIP_PAD, y0 - CLIP_PAD, x1 + CLIP_PAD, y1 + CLIP_PAD)

    def wkt(g, simplify: float = 0) -> str:
        return sw.dumps(g.intersection(box).simplify(simplify), rounding_precision=4)

    def row(values) -> str:
        return " ".join(f"{v:.4f}" for v in np.asarray(values, dtype=float).ravel())

    lines = [wkt(A0), wkt(B0), sw.dumps(I, rounding_precision=4), wkt(A_new, SIMPLIFY), wkt(B_new, SIMPLIFY),
             row(d["xs"]), row(d["ys"]), row(d["LA"]), row(d["LB"])]
    OUT.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {OUT} ({OUT.stat().st_size} bytes)")


if __name__ == "__main__":
    main(sys.argv[1])
