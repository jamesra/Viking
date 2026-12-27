# Section correction: how it works and why its parameters have their values

*The correction approach was originated by James Anderson.*

Explanation page, for anyone about to change a parameter of the section correction. It describes the method, lists each
value with the measurement behind it, and says what is still open.

The values are defined in one file,
[SectionCorrectionParameters.cs](https://github.com/jamesra/Viking/blob/dev/AnnotationVizLib/Graph/Morphology/SectionCorrectionParameters.cs).
Running the service is covered in {doc}`../deployment/corrections`.

## How it works

Registration places every section in the volume with a small error of its own. All cells crossing that section then jump
the same way at once, which real tissue doesn't do. The correction finds those shared jumps from the annotations and
removes them.

### Along Z: finding the error

![Side view of three processes crossing nine sections. Left: every process jumps to the right on section 5, and the distance of point B from the line between A and C is marked. Right: after the correction the three processes run smoothly.](section-correction/how-xz.png)

*Schematic, with exaggerated shifts. Pale points on the right are the positions before the correction.*

1. Take three annotations in a row along an unbranched process: A below, B, and C above. Measure how far B sits from the
   straight line A–C. This is the *second difference*.
2. Solve for the shifts of all sections together, so that these distances become as small as possible for all processes
   at once. Large distances count for less (a Huber weight), so one odd cell can't move a section.
3. One section, the *pin*, stays where it is.

The method can't see a slow drift that grows steadily with Z, because that looks the same as tissue that really leans.
It leaves such drift alone.

### Across XY: a lattice of shifts

![Top view of one section with a square lattice of nodes, each with an arrow for its shift. Three sample points show the three ways a point gets a shift: from four corners, from the corners present, or from nodes within the kernel radius.](section-correction/how-xy.png)

A section can be off by different amounts in different places, so each section has a square lattice of shifts instead of a
single one. Neighbouring nodes are held close to each other, and shifts stay small where there are few annotations. A
point gets its shift in one of three ways:

- **All four corners of its cell have a value:** a bilinear blend of the four.
- **Some corners have a value:** the same blend over those present.
- **No corner has a value:** an average of the nodes within the kernel radius, weighted by 1/distance². With no node in
  reach, the point isn't corrected.

### Holding structures out

15% of the structures are left out of the fit. Each volume tries several lattice pitches and smoothing weights and keeps
the combination that smooths the left-out structures best.

## Does it help?

Measured on 2026-12-22 on database backups of four volumes, with the lattice pitch at 4000 nm. A separate 20% of structures was set aside, and never used
for fitting or tuning. The error is the median second difference of their annotations. Part of it is the real shape of the
process, so it can't reach zero.

| Volume | Test annotations | Structures | Sections | No correction | Corrected | Reduction |
|---|---|---|---|---|---|---|
| RC1 | 97,074 | 3,104 | 259 | 66.1 nm | 63.2 nm | 4% |
| RC2 | 87,872 | 993 | 1,233 | 74.4 nm | 65.6 nm | 12% |
| RPC1 | 40,541 | 426 | 789 | 67.0 nm | 59.3 nm | 11% |
| InferiorMonkey | 245,399 | 1,660 | 1,702 | 113.9 nm | 57.1 nm | 50% |

The 95th percentile falls too: 346 to 337, 326 to 315, 301 to 291 and 318 to 270 nm.

## Parameters of the published correction

`JointRegistrationOptions`. The charts and the evidence compare each value with the settings of 2026-12-22, when the pitch
was 4000 nm. Ranges in brackets are 95% intervals from resampling sections.

![Six charts, one per parameter, of the change in error when that parameter varies on the four volumes](section-correction/published-settings.png)

| Parameter | Value | Verdict | Evidence |
|---|---|---|---|
| `PitchCandidatesNm` | 6, 12, 24 or 48 µm, chosen per volume (4000 nm until 2026-12-23) | changed on this evidence | 2000 is worse everywhere (+1.3 to +9.6 nm). 6000 against 4000: RC1 −0.2, RC2 −0.7 [−0.9, −0.4], RPC1 +0.2 (not distinguishable), InferiorMonkey −2.2 [−2.4, −2.0] |
| `KernelRadiusNm` | 2 × pitch | works since 2026-12-23 | See below |
| `MinSupport` | 1 | justified | 3 is about the same; 10 is 0.1 to 12 nm worse and corrects only 41–75% of annotations |
| `MaxSecondDifferenceNm` | 5000 nm | justified | 500 to 10,000 differ by at most 0.2 nm; no limit at all costs RPC1 1.1 nm |
| `HuberNm` | 150 nm | good enough | 75 is 0.2–0.5 nm better, 300 is 0.3–0.8 nm worse |
| `MaxSectionGap` | 2 | justified | 1 is 0.4–1.0 nm worse; 3 is the same |
| `MinStructureLocations` | 3 | justified | A process needs three annotations to be measured; 5 is the same, 20 slightly worse |

The last four were measured on RC1, RC2 and RPC1 only.

**Kernel radius.** Until 2026-12-23 the third way of getting a shift only worked within about 32 nm of a node, because its
weights, 1/distance² in nm, were compared with a cutoff of 0.001. Points just outside the lattice got no correction.
Sampling the same lattice with the fallback working improves InferiorMonkey by 1.2 nm [1.1, 1.3] and raises the share of
annotations that get a correction from 89% to 96%. RC1, RC2 and RPC1 don't change measurably.

**Pitch and kernel radius together.** The two changes were first measured one at a time. A second check, on a different set
of set-aside structures, compared the settings of 2026-12-22 with both changes at once:

| Volume | Test annotations | Before | After | Change | Annotations corrected |
|---|---|---|---|---|---|
| RC1 | 142,517 | 64.69 nm | 64.67 nm | −0.02 [−0.18, 0.20] | 97.1% to 99.7% |
| RC2 | 79,584 | 69.51 nm | 69.08 nm | −0.43 [−0.69, −0.21] | 88.0% to 97.6% |
| RPC1 | 33,862 | 58.62 nm | 58.52 nm | −0.10 [−0.21, 0.11] | 97.5% to 99.2% |
| InferiorMonkey | 253,365 | 58.39 nm | 55.14 nm | −3.25 [−3.54, −3.00] | 88.3% to 98.6% |

InferiorMonkey and RC2 improve. RC1 and RPC1 don't change measurably, and more of their annotations get a correction. The
95th percentile doesn't rise on any of the four. The errors differ from the table above because the structures set aside are different.

## The best pitch differs by volume

Measured on 2026-12-23 on eight volumes, from 3 to 64 µm and with one shift for the whole section. James asked whether the
pitch can follow from the density of annotations. Since 2026-12-23 each volume chooses among 6, 12, 24 and 48 µm with the
check described below, and keeps its published pitch unless another lowers the held-out error by 0.5%.

![Left: the predicted best pitch falls with the cube root of annotation density, as a band because volumes differ in noise and reach. Right: for eight volumes, the predicted pitch beside the measured best and the range within 0.5 percent of it.](section-correction/pitch-by-volume.png)

| Volume | Annotations per 10 × 10 µm | Best pitch | Error at 6 µm | Error at best | Pitch the fit's own check picks |
|---|---|---|---|---|---|
| NM | 0.15 | 64 µm | 81.61 nm | 68.57 nm | 64 µm |
| InferiorMonkey | 1.7 | 32 µm | 56.14 nm | 54.50 nm | 32 µm |
| RC2 | 2.5 | 8 µm | 69.08 nm | 68.81 nm | 8 µm |
| CPED | 3.2 | 12 µm | 66.77 nm | 65.25 nm | 12 µm |
| RPC2 | 3.6 | 4 µm (any above 4 is as good) | 54.27 nm | 54.26 nm | 6 µm |
| RC1 | 4.6 | 6 µm | 64.67 nm | 64.67 nm | 6 µm |
| TemporalMonkey | 5.6 | 8 µm | 40.81 nm | 40.74 nm | 8 µm |
| RPC1 | 5.9 | 6 µm (any above 4 is as good) | 58.52 nm | 58.52 nm | 6 µm |

**The principle.** A lattice cell of side P holds density × P² annotations, so the noise of its average falls as P grows.
But a wider cell also blurs shifts that differ inside it, and that error grows with P / L, where L is the distance over which
the shifts of neighbouring cells become unrelated. The sum is smallest near

    P = (3.8 × noise ÷ local signal × L ÷ density)^(1/3)

Noise, local signal and L come from comparing the second differences of different cells on one section, by the distance
between them. Nothing was tuned to the measured pitches.

**How well it does.** It lands within 0.5% of the lowest error on five of the eight volumes. On RC1, CPED and
TemporalMonkey it is two to three times too wide; it treats each lattice cell alone, while the fit also ties neighbouring
nodes together. The fit's own check, which already chooses the smoothing weights on set-aside structures, picked the best
pitch or one within 0.02 nm of it on all eight.

**Local jumps.** A wide pitch blurs a tear on a damaged section: in a synthetic volume, half of it stayed. A median hardly
notices such jumps, so they were measured apart on RC1: 1,883 set-aside annotations that jump over
500 nm together with their neighbours (median 1,065 nm). A pitch of 6 µm leaves 480 nm and 4 µm leaves 498 nm. Raising
`HuberNm` from 150 to 500 leaves 342 nm, but the median over all annotations rises from 65.1 to 67.6 nm.

## The older pooled field, removed

Until 2026-12-23 Hamr could also build a correction itself, without the service. For each annotation it predicted a position
from the rest of the process, and averaged the differences over a wide area. James retired it on this evidence. Hamr now
uses the published correction, or none.

![Six charts of the change in the pooled field's error as each of its parameters varies](section-correction/pooled-settings.png)

![Histogram of residual sizes: most are under 400 nm, few lie between 2.5 and 20 micrometres, and 2 to 4 percent are over 20 micrometres on RC1, RC2 and RPC1](section-correction/residual-sizes.png)

- **It made processes rougher** than no correction: RC1 66 to 80 nm, RC2 74 to 87, RPC1 67 to 77. InferiorMonkey was
  unchanged.
- **No tested setting** beat no correction on RC1 or RPC1. The settings that came closest did so by correcting less, or by
  averaging over a very wide area.

## Checked on outlines

Smoothness along a process is what the fit itself minimises, so it can't show every kind of harm. The CurveFit step was
removed in October 2026 because it made linked outlines overlap less, although it made processes smoother. A change to
the correction is therefore also judged by how well the linked outlines of a cell overlap: shared area divided by the
smaller area.

Measured on 2026-12-27 on database copies of six volumes: linked circles of a fifth of the structures, which the fit never
saw. Changes are in the mean overlap, with 95% intervals from resampling structures. "Pairs" counts linked outlines whose
overlap rises or falls by more than 0.1. The test fits damaged sections like any other and leaves out polygons.

| Volume | Pairs tested | No correction | Correction with the settings of 2026-12-22 | Change by the settings of 2026-12-23 | Pairs up / down |
|---|---|---|---|---|---|
| RC1 | 206,133 | 0.646 | +0.0063 | +0.0001 [0.0000, 0.0003] | 617 / 635 |
| RC2 | 88,309 | 0.838 | +0.0106 | +0.0005 [0.0002, 0.0007] | 295 / 306 |
| RPC1 | 36,328 | 0.637 | +0.0075 | −0.0001 [−0.0002, 0.0001] | 15 / 12 |
| RPC2 | 31,443 | 0.755 | +0.0009 | −0.0001 [−0.0002, 0.0001] | 19 / 18 |
| InferiorMonkey | 323,248 | 0.607 | +0.0571 | +0.0074 [0.0062, 0.0088] | 9,978 / 2,725 |
| CPED | 39,762 | 0.484 | +0.1262 | +0.0014 [−0.0004, 0.0031] | 891 / 681 |

The correction helps on all six. The wider lattice and the working kernel radius help InferiorMonkey, and make no
practical difference on the others.

## Proposed and not adopted

Two changes were proposed in December 2026 to correct more of the jumps that neighbouring cells share: choosing the
settings by the mean error instead of the median, and judging an outlier against the cells around it instead of by its size.
They halved what is left of such jumps on RC1 (811 to 348 nm). James Anderson asked for them to be weighed against the
history of this code, and they were withdrawn on the outline test:

| Volume | Change in mean overlap, both together | Pairs up / down |
|---|---|---|
| RC1 | +0.0011 [0.0007, 0.0015] | 3,262 / 3,016 |
| RC2 | +0.0004 [−0.0004, 0.0012] | 1,867 / 1,795 |
| RPC1 | −0.0001 [−0.0005, 0.0003] | 418 / 414 |
| RPC2 | −0.0001 [−0.0001, 0.0000] | 1 / 6 |
| InferiorMonkey | +0.0000 | 19 / 3 |
| CPED | +0.0015 [0.0008, 0.0023] | 156 / 35 |

On RC1 they move thousands of outlines and worsen nearly as many as they improve. Choosing by the mean alone lowers RC1's
overlap by 0.0014. A large jump that a whole section shares is better cured by registering that section again.

## Limits of this test

- The held-out error measures smoothness along processes, which is also what the fit aims for. It can't see a slow drift through the
  volume.
- For InferiorMonkey, and for RC1 and RC2 apart from the pitch, the smoothing weights were held at the ones chosen for the
  current values.

## Where this came from

An audit of fixed numbers in the code found that no source was recorded for these parameters. James asked for evidence that
justifies them (2026-12-22), and on 2026-12-23 decided to fix the kernel radius, use a 6000 nm pitch and retire the pooled
field.

## When you change a value

Repeat the held-out comparison and the outline check on at least RC1, RC2, RPC1 and InferiorMonkey, and update the table here in the same commit.
A new list of pitches makes the service rebuild the sets whose pitch is no longer on it. `section-correction/draw_diagrams.py` draws the two
diagrams.
