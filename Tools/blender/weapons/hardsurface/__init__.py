"""Hard-surface generation library for Tarsiege weapons.

Read `core.py` first -- it carries the coordinate and unit contract that the
Unity side depends on.

The modules split by the failure mode they defeat:

    core        scene, build ledger, profile primitives (inputs only)
    proportion  non-uniform spacing            -> mode 3, 5
    bevel       the weighted bevel pass        -> mode 2, 10
    ops         panel cuts, vents, fasteners,
                cables, welds, greebles        -> mode 1, 3, 5, 6
    junction    collars, brackets, sleeves     -> mode 7
    asymmetry   mandated one-sided features    -> mode 4

Nothing in here knows about a specific weapon. Families under `families/` compose
these into archetypes.
"""

from . import asymmetry, bevel, core, junction, ops, proportion  # noqa: F401

__all__ = ["core", "proportion", "bevel", "ops", "junction", "asymmetry"]
