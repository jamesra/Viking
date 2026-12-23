"""Draws how-xz.png and how-xy.png, the schematic diagrams of section-correction-parameters.md.

Schematic: made-up positions, exaggerated shifts. Run from this folder: python draw_diagrams.py
"""
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

BLUE, ORANGE, GREEN, GREY = "#0072B2", "#D55E00", "#009E73", "#777777"
plt.rcParams.update({"font.size": 12})
rng = np.random.default_rng(3)


def xz():
    """Side view: three processes crossing nine sections, before and after the shifts are removed."""
    z = np.arange(9)
    shift = np.array([0.0, 0.25, -0.2, 0.1, 0.0, 0.75, -0.1, 0.2, 0.0])  # each section's own registration error
    paths = [2 + 0.25 * z, 5 + 0.6 * np.sin(z / 3), 8.6 - 0.12 * z]
    fig, (a, b) = plt.subplots(1, 2, figsize=(12.5, 6.2), sharey=True)
    for ax in (a, b):
        for k in z:
            ax.axhline(k, color="#dddddd", lw=5, zorder=0)
        ax.set_xlabel("X in the volume")
        ax.set_xlim(0.8, 10.6)
        ax.set_xticks([])
    a.set_ylabel("Z (section)")
    a.set_yticks(z)
    for p in paths:
        a.plot(p + shift, z, "-o", color=BLUE, lw=1.8, ms=7)
        b.plot(p + shift, z, "o", color=BLUE, alpha=0.25, ms=7)
        b.plot(p + shift * 0.08, z, "-o", color=GREEN, lw=1.8, ms=7)
    x = paths[1] + shift
    a.plot([x[4], x[6]], [4, 6], "--", color=ORANGE, lw=2)
    mid = (x[4] + x[6]) / 2
    a.annotate("", (x[5], 5), (mid, 5), arrowprops=dict(arrowstyle="->", color=ORANGE, lw=2.5))
    for i, name in ((4, "A"), (5, "B"), (6, "C")):
        a.text(x[i] + (0.22 if name == "B" else -0.45), i + 0.12, name, color=ORANGE, weight="bold")
    b.annotate("pin section:\nshift fixed at 0", (paths[2][4], 4), (8.35, 3.35), fontsize=10.5, ha="left", color=GREY, arrowprops=dict(arrowstyle="-", color=GREY))
    a.set_ylim(-0.6, 8.6)
    a.set_title("1. Measure how far each B sits from its line A–C")
    b.set_title("2. Solve for the shifts that straighten every process")
    fig.savefig("how-xz.png", dpi=110, bbox_inches="tight")


def xy():
    """Top view of one section: the lattice of shifts, and how a point gets its own shift."""
    fig, ax = plt.subplots(figsize=(10.5, 7.2))
    nodes = {(gx, gy): (0.32 + 0.05 * gx - 0.03 * gy, 0.10 + 0.07 * gy) for gx in range(5) for gy in range(4)}
    for missing in ((4, 0), (4, 1), (4, 3), (0, 3)):
        del nodes[missing]
    for g in range(8):
        ax.axvline(g, color="#e4e4e4", lw=1, zorder=0)
        ax.axhline(g, color="#e4e4e4", lw=1, zorder=0)
    pts = rng.uniform([0.1, 0.1], [3.9, 2.9], (55, 2))
    ax.plot(*pts.T, ".", color="#bbbbbb", ms=6, label="annotations used in the fit")
    for (gx, gy), (dx, dy) in nodes.items():
        ax.annotate("", (gx + dx, gy + dy), (gx, gy), arrowprops=dict(arrowstyle="->", color=BLUE, lw=2))
    ax.plot(*zip(*nodes), "s", color=BLUE, ms=8, label="lattice node and its fitted shift")

    def sample(p, used, colour, label, at):
        for g in used:
            ax.plot(*zip(p, g), ":", color=colour, lw=2)
        ax.plot(*p, "o", color=colour, ms=11, zorder=5)
        ax.annotate(label, p, at, fontsize=11, color=colour, va="center", arrowprops=dict(arrowstyle="-", color=colour, lw=0.8))

    sample((1.55, 1.45), [(1, 1), (2, 1), (1, 2), (2, 2)], ORANGE, "Inside a cell with 4 nodes:\nblend of the 4 (bilinear)", (4.45, 1.2))
    sample((3.45, 0.4), [(3, 0), (3, 1)], GREEN, "Some corners missing:\nblend of those present", (4.45, 0.35))
    p = (5.2, 2.55)
    near = [n for n in nodes if (n[0] - p[0]) ** 2 + (n[1] - p[1]) ** 2 <= 4]
    ax.add_patch(plt.Circle(p, 2, fill=False, color="#AA4499", ls="--", lw=1.5))
    sample(p, near, "#AA4499", "No corner present:\nnodes within the kernel\nradius, nearest weigh most", (4.6, 3.6))
    ax.annotate("", (1, -0.25), (0, -0.25), arrowprops=dict(arrowstyle="<->", color=GREY))
    ax.text(0.5, -0.42, "pitch", ha="center", va="top", color=GREY)
    ax.set(xlim=(-0.4, 7.4), ylim=(-0.8, 4.8), aspect="equal", xticks=[], yticks=[], xlabel="X", ylabel="Y", title="One section seen from above: its lattice of shifts")
    ax.legend(loc="upper left", fontsize=11, framealpha=1)
    fig.savefig("how-xy.png", dpi=110, bbox_inches="tight")


xz()
xy()
