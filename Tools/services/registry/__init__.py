"""Let Gravity Wait server registry — the G1 discovery service core.

`docs/MULTIPLAYER_E_G_EXECUTION_MAP.md` §6/G1 and §14/N3. This package is the
provider-independent, Unity-free half of discovery: heartbeat ingest, TTL eviction,
protocol and content compatibility filtering (§C8), and a stable JSON contract.

What this package deliberately is NOT:

  * It is not a deployment. `service.py` binds loopback for manual local use; it has no
    TLS, no authentication of the caller, and no persistence. See `docs/DISCOVERY_PROTOCOL.md`
    §"Not implemented".
  * It does not verify reachability. A registry that lists servers a client cannot
    actually reach is the failure mode of the whole feature, and loopback never
    reproduces NAT, firewall or PMTU behaviour. Every listing therefore carries
    `reachability: "unverified"` rather than implying otherwise by omission.

The wire contract is `docs/DISCOVERY_PROTOCOL.md`. This code is that document's
executable half; if they disagree, the tests decide.
"""

from .protocol import (
    DISCOVERY_SCHEMA_VERSION,
    DiscoveryError,
    ServerAdvertisement,
    ListQuery,
    REASON_CODES,
    canonical_json,
)
from .registry import RegistryPolicy, ServerRegistry, ManualClock, SystemClock

__all__ = [
    "DISCOVERY_SCHEMA_VERSION",
    "DiscoveryError",
    "ServerAdvertisement",
    "ListQuery",
    "REASON_CODES",
    "canonical_json",
    "RegistryPolicy",
    "ServerRegistry",
    "ManualClock",
    "SystemClock",
]
