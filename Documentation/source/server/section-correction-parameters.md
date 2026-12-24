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

15% of the structures are left out of the fit. Each volume tries several smoothing weights and keeps the pair that
smooths the left-out structures best.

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
| `PitchNm` | 6000 nm (4000 until 2026-12-23) | changed on this evidence | 2000 is worse everywhere (+1.3 to +9.6 nm). 6000 against 4000: RC1 −0.2, RC2 −0.7 [−0.9, −0.4], RPC1 +0.2 (not distinguishable), InferiorMonkey −2.2 [−2.4, −2.0] |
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

## Limits of this test

- It measures smoothness along processes, which is also what the fit aims for. It can't see a slow drift through the
  volume.
- For InferiorMonkey, and for RC1 and RC2 apart from the pitch, the smoothing weights were held at the ones chosen for the
  current values.

## Where this came from

An audit of fixed numbers in the code found that no source was recorded for these parameters. James asked for evidence that
justifies them (2026-12-22), and on 2026-12-23 decided to fix the kernel radius, use a 6000 nm pitch and retire the pooled
field.

## When you change a value

Repeat the held-out comparison on at least RC1, RC2, RPC1 and InferiorMonkey, and update the table here in the same commit.
A new pitch makes the service rebuild every published set once. `section-correction/draw_diagrams.py` draws the two
diagrams.
