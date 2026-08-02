"""Non-uniform spacing and proportion.

Counter-measure for failure mode 3 (uniform spacing) and part of mode 5
(uniform detail density).

A generator that places eight vents at `i / 8` produces the single loudest
"procedurally generated" signal there is -- the human eye reads perfectly even
spacing as machine output almost instantly, because real hardware is spaced by
what is *behind* the panel, not by division. Every array in this pipeline goes
through one of these generators, and AR-2 measures the spacing entropy of what
comes out.

None of these are random-for-the-sake-of-it. Each encodes a different real
reason spacing ends up uneven:

  golden      -- a run subdivided by eye rather than by arithmetic
  clustered   -- fasteners grouped around the loads they actually carry
  tapered     -- ribs that get closer where the section is thinner
  jittered    -- a nominally regular row with manufacturing slop
  interrupted -- a regular row with something in the way
"""

from __future__ import annotations

import math
import random

PHI = (1.0 + 5.0 ** 0.5) / 2.0


def _normalise(vals: list[float]) -> list[float]:
    lo, hi = min(vals), max(vals)
    if hi - lo < 1e-9:
        return [0.5 for _ in vals]
    return [(v - lo) / (hi - lo) for v in vals]


def golden(count: int, start: float = 0.0, end: float = 1.0) -> list[float]:
    """Successive golden-section cuts. Reads 'designed', never 'divided'."""
    if count <= 1:
        return [(start + end) * 0.5]
    raw = [((i * PHI) % 1.0) for i in range(count)]
    raw.sort()
    return [start + (end - start) * v for v in _normalise(raw)]


def clustered(count: int, anchors: list[float], spread: float,
              rng: random.Random, start: float = 0.0, end: float = 1.0
              ) -> list[float]:
    """Group positions around structural anchors.

    Use for fastener fields: bolts belong where a bracket transfers load, not
    spread evenly down a panel.
    """
    if not anchors:
        return golden(count, start, end)
    out: list[float] = []
    for i in range(count):
        anchor = anchors[i % len(anchors)]
        out.append(anchor + rng.gauss(0.0, spread))
    out = [min(max(v, 0.0), 1.0) for v in out]
    out.sort()
    return [start + (end - start) * v for v in out]


def tapered(count: int, bias: float = 1.7, start: float = 0.0,
            end: float = 1.0) -> list[float]:
    """Monotonically tightening run. `bias` > 1 crowds toward `end`."""
    if count <= 1:
        return [start]
    return [start + (end - start) * ((i / (count - 1)) ** bias) for i in range(count)]


def jittered(count: int, rng: random.Random, amount: float = 0.22,
             start: float = 0.0, end: float = 1.0) -> list[float]:
    """Nominally regular with slop. `amount` is a fraction of the nominal pitch."""
    if count <= 1:
        return [(start + end) * 0.5]
    pitch = (end - start) / (count - 1)
    return [start + i * pitch + rng.uniform(-amount, amount) * pitch
            for i in range(count)]


def interrupted(count: int, rng: random.Random, gaps: int = 1,
                start: float = 0.0, end: float = 1.0) -> list[float]:
    """A regular row with `gaps` slots removed -- something is mounted there.

    Cheapest possible way to make a vent bank stop reading as a texture.
    """
    slots = count + gaps
    pitch = (end - start) / max(slots - 1, 1)
    idx = list(range(slots))
    for _ in range(gaps):
        if len(idx) > 2:
            idx.pop(rng.randrange(1, len(idx) - 1))
    return [start + i * pitch for i in idx[:count]]


# AR-2 fails any detail array whose gap coefficient-of-variation falls below
# 0.12. Generating "usually uneven" is not good enough -- golden() in particular
# can land on a near-even run for some counts, and a single even vent bank is all
# it takes to fail the model. So `pick` re-rolls until it clears a margin above
# the gate, and falls back to an explicitly lumpy run if it somehow cannot.
MIN_VARIATION = 0.18


def pick(rng: random.Random, count: int, start: float = 0.0, end: float = 1.0,
         anchors: list[float] | None = None) -> list[float]:
    """Choose a spacing strategy at random. Guaranteed non-uniform."""
    strategies = ["golden", "tapered", "jittered", "interrupted"]
    if anchors:
        strategies.append("clustered")

    best: list[float] = []
    best_score = -1.0
    for _ in range(12):
        choice = rng.choice(strategies)
        if choice == "golden":
            out = golden(count, start, end)
        elif choice == "tapered":
            out = tapered(count, rng.uniform(1.45, 2.3), start, end)
        elif choice == "jittered":
            out = jittered(count, rng, rng.uniform(0.24, 0.38), start, end)
        elif choice == "interrupted":
            out = interrupted(count, rng, rng.randint(1, 2), start, end)
        else:
            out = clustered(count, anchors or [], rng.uniform(0.03, 0.07), rng,
                            start, end)
        score = uniformity(out)
        if score > best_score:
            best, best_score = out, score
        if score >= MIN_VARIATION:
            return out

    if count >= 3:
        # Deterministic fallback: a clearly lumpy run built from golden splits.
        spans = golden_split(end - start, count - 1)
        run, acc = [start], start
        for s in spans:
            acc += s
            run.append(acc)
        return run[:count]
    return best


def spacing_entropy(positions: list[float]) -> float:
    """Normalised Shannon entropy of the gap distribution, 0..1.

    A perfectly uniform run scores 0. AR-2 fails an array below ~0.35. This is
    the metric, so it lives next to the generators that have to satisfy it.
    """
    if len(positions) < 3:
        return 1.0
    ordered = sorted(positions)
    gaps = [b - a for a, b in zip(ordered, ordered[1:])]
    total = sum(gaps)
    if total < 1e-12:
        return 0.0
    probs = [g / total for g in gaps if g > 1e-12]
    if len(probs) < 2:
        return 0.0
    h = -sum(p * math.log(p) for p in probs)
    h_max = math.log(len(probs))
    if h_max < 1e-12:
        return 0.0
    # Uniform gaps -> h == h_max. Invert so "even" scores 0 and "varied" scores 1.
    return max(0.0, min(1.0, 1.0 - h / h_max))


def uniformity(positions: list[float]) -> float:
    """Coefficient of variation of gaps. 0 == perfectly uniform.

    Simpler and more discriminating than entropy for short runs, which is what
    weapon detail arrays actually are. AR-2 uses this one.
    """
    if len(positions) < 3:
        return 1.0
    ordered = sorted(positions)
    gaps = [b - a for a, b in zip(ordered, ordered[1:])]
    mean = sum(gaps) / len(gaps)
    if abs(mean) < 1e-12:
        return 0.0
    var = sum((g - mean) ** 2 for g in gaps) / len(gaps)
    return (var ** 0.5) / abs(mean)


def golden_split(length: float, parts: int) -> list[float]:
    """Split a length into `parts` non-equal spans summing to `length`.

    For mass proportioning -- a receiver whose sections are 0.38/0.24/0.38 of
    its length reads designed; 0.33/0.33/0.33 reads generated.
    """
    if parts <= 1:
        return [length]
    weights = [PHI ** (-((i * 2) % parts)) for i in range(parts)]
    total = sum(weights)
    return [length * w / total for w in weights]
