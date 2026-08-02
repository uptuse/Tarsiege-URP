"""Injectable time. Deliberately duplicated from `registry/registry.py`.

Discovery and identity are two services that must be separately deployable, and a shared
module between them is a coupling nobody chose — it is how one service's release schedule
becomes the other's. Twenty lines of duplication is the cheaper of the two mistakes, and
the tests for each package own their own copy.

Integer milliseconds, never floats: token expiry arithmetic that drifts by a microsecond
needs a tolerance in its test, and a tolerance is where an off-by-one hides.
"""

from __future__ import annotations

import time
from typing import Protocol


class Clock(Protocol):
    def now_ms(self) -> int: ...


class SystemClock:
    """Wall clock. The only place in this package that reads the host's time."""

    def now_ms(self) -> int:
        return int(time.time() * 1000)


class ManualClock:
    """Test clock. Time moves only when a test says so."""

    def __init__(self, now_ms: int = 0) -> None:
        self._now = int(now_ms)

    def now_ms(self) -> int:
        return self._now

    def advance(self, delta_ms: int) -> int:
        if delta_ms < 0:
            raise ValueError("ManualClock.advance is forward-only; use set() for a bad host clock")
        self._now += int(delta_ms)
        return self._now

    def set(self, now_ms: int) -> int:
        """Allows going backwards, so tests can exercise a host whose clock is wrong."""
        self._now = int(now_ms)
        return self._now
