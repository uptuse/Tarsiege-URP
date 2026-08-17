"""The Steam ticket adapter slot: real code, waiting on a credential rather than on design.

The launch decision (memory `launch-track-2026-08`) is **community servers and direct
download first, Steam later via pluggable identity**. "Later" is only cheap if the seam is
built now, because the expensive part of adding Steam is never the HTTP call — it is
discovering, months in, that account identity was assumed to be Steam-shaped somewhere
downstream. `docs/IDENTITY_BOUNDARY.md` §1 already forbids that: nothing past the slot
boundary sees an account at all, from any provider.

So this module implements the whole Steam path except the two things only a Steamworks
partner account can supply: a publisher Web API key, and an app id. Both are configuration.
Nothing here needs to be written when they arrive.

**What a Steam ticket actually proves, and the three ways teams get it wrong.**

  1. **`steamid` is not `ownersteamid`.** Family Sharing means the account playing may not
     be the account that owns the game. Banning `steamid` while the licence sits on
     `ownersteamid` bans the borrower and leaves the owner free to lend again. Which one an
     identity should key on is a *policy* decision, so `SteamTicketVerifier` returns both
     and `owner_subject_policy` names the choice instead of burying it.
  2. **`AuthenticateUserTicket` succeeding does not mean the player owns the game.** It
     authenticates a session. `vacbanned` and `publisherbanned` come back in the same
     response and are ignored by roughly everyone.
  3. **The ticket is replayable until it is cancelled.** It authenticates *a session*, and
     Valve expects `EndAuthSession`. A verifier that never ends sessions leaks them and
     eventually gets rate-limited, so `end_session` exists on the protocol rather than
     being left as an exercise.

**Why the HTTP transport is injected.** A verifier that builds its own `urllib` call cannot
be tested without either network egress or monkey-patching, and this package's whole test
suite runs with neither. The transport is a parameter, the tests pass a recorded response,
and the one implementation that does touch the network has to be constructed on purpose.
"""

from __future__ import annotations

import json
from dataclasses import dataclass
from typing import Callable, Protocol
from urllib.parse import urlencode


STEAM_AUTH_URL = "https://partner.steam-api.com/ISteamUserAuth/AuthenticateUserTicket/v1/"
STEAM_END_SESSION_URL = "https://partner.steam-api.com/ISteamUserAuth/EndAuthSession/v1/"

MAX_TICKET_HEX_LEN = 4096
"""A Steam auth ticket is ~1 KB. The bound is here because the ticket is attacker-supplied
and reaches an outbound HTTP call: without it, a client chooses how large a request this
service makes to Valve."""

OWNER_POLICY_PLAYER = "player"
"""Key identity on the account that is playing. Family-shared players get their own identity."""

OWNER_POLICY_OWNER = "owner"
"""Key identity on the account that owns the licence. Family-shared players inherit it."""

OWNER_POLICIES = frozenset({OWNER_POLICY_PLAYER, OWNER_POLICY_OWNER})

HTTP_TIMEOUT_S = 10


class SteamTicketError(RuntimeError):
    """A Steam ticket did not verify, or Valve could not be asked. Carries which."""

    def __init__(self, detail: str, *, transport_fault: bool = False) -> None:
        super().__init__(detail)
        self.detail = detail
        self.transport_fault = transport_fault
        """True when Valve could not be *reached*, as opposed to answering "no".

        The distinction decides the player's rejection: an unreachable Valve is the
        server's problem (`REJECT_UNAVAILABLE`), a rejected ticket is the player's
        (`REJECT_UNAUTHORIZED`). Collapsing them makes a Steam outage look like a wave of
        forged tickets in telemetry, which is how an outage gets misdiagnosed for a day.
        """


@dataclass(frozen=True)
class SteamTicketResult:
    """What a verified ticket establishes. Both ids, because the choice between them is policy."""

    steam_id: str
    owner_steam_id: str
    vac_banned: bool
    publisher_banned: bool

    def subject(self, owner_subject_policy: str = OWNER_POLICY_PLAYER) -> str:
        """The opaque account subject. `steam:<id64>` — 23 chars, inside `MAX_SUBJECT_LEN`."""
        if owner_subject_policy not in OWNER_POLICIES:
            raise SteamTicketError(f"unknown owner policy {owner_subject_policy!r}")
        chosen = self.steam_id if owner_subject_policy == OWNER_POLICY_PLAYER else self.owner_steam_id
        return f"steam:{chosen}"


HttpTransport = Callable[[str, dict[str, str]], bytes]
"""`(url, query params) -> response body`. Injected so tests need no network."""


class SteamTicketVerifier(Protocol):
    production_ready: bool

    def verify_ticket(self, ticket_hex: str, identity: str | None = None) -> SteamTicketResult: ...

    def end_session(self, steam_id: str) -> None: ...


class UrllibHttpTransport:
    """The one thing here that touches the network. Constructed on purpose, never by default."""

    def __call__(self, url: str, params: dict[str, str]) -> bytes:
        import urllib.error
        import urllib.request

        request = urllib.request.Request(
            f"{url}?{urlencode(params)}",
            headers={"User-Agent": "Tarsiege-Identity/1"},
            method="GET",
        )
        try:
            with urllib.request.urlopen(request, timeout=HTTP_TIMEOUT_S) as response:
                return response.read(1 << 20)
        except (urllib.error.URLError, OSError) as exc:
            raise SteamTicketError(f"could not reach Steam: {exc}", transport_fault=True) from None


class SteamWebApiTicketVerifier:
    """`ISteamUserAuth/AuthenticateUserTicket`, fully implemented.

    Production-ready as *code*. Whether it is production-ready as a *deployment* depends on
    the publisher key being real, which this class cannot check and does not pretend to —
    it reports `production_ready` from whether it was given credentials, so a
    misconfiguration is caught at construction rather than at the first player's join.
    """

    def __init__(
        self,
        publisher_api_key: str,
        app_id: int,
        transport: HttpTransport,
        reject_vac_banned: bool = True,
        reject_publisher_banned: bool = True,
    ) -> None:
        if not isinstance(publisher_api_key, str) or len(publisher_api_key) < 16:
            raise SteamTicketError(
                "a Steamworks *publisher* Web API key is required (32 hex chars). A user-level key "
                "will not authenticate tickets."
            )
        if not isinstance(app_id, int) or isinstance(app_id, bool) or app_id <= 0:
            raise SteamTicketError("app_id must be the positive Steam app id for this game")
        self._key = publisher_api_key
        self.app_id = app_id
        self._transport = transport
        self.reject_vac_banned = reject_vac_banned
        self.reject_publisher_banned = reject_publisher_banned

    production_ready = True

    def verify_ticket(self, ticket_hex: str, identity: str | None = None) -> SteamTicketResult:
        """Verify a ticket with Valve. `identity` must match what the client passed to Steam.

        The `identity` string binds a ticket to a purpose. Without it, a ticket obtained by
        any other service using the same app id is replayable here — the classic
        confused-deputy against Steam auth.
        """
        if not isinstance(ticket_hex, str) or not ticket_hex:
            raise SteamTicketError("ticket must be a non-empty hex string")
        if len(ticket_hex) > MAX_TICKET_HEX_LEN:
            raise SteamTicketError(f"ticket exceeds {MAX_TICKET_HEX_LEN} hex characters")
        try:
            bytes.fromhex(ticket_hex)
        except ValueError:
            raise SteamTicketError("ticket is not hex") from None

        params = {"key": self._key, "appid": str(self.app_id), "ticket": ticket_hex}
        if identity is not None:
            params["identity"] = identity
        return self._parse(self._transport(STEAM_AUTH_URL, params))

    def _parse(self, body: bytes) -> SteamTicketResult:
        try:
            payload = json.loads(body.decode("utf-8"))["response"]
        except (UnicodeDecodeError, json.JSONDecodeError, KeyError, TypeError):
            # Valve answering with something unparseable is Valve being unwell, not the
            # player presenting a bad ticket. Fail as a transport fault so the player is
            # told "try later" rather than "you are not authorized".
            raise SteamTicketError("Steam returned an unparseable response", transport_fault=True) from None

        if "error" in payload:
            error = payload["error"]
            raise SteamTicketError(
                f"Steam rejected the ticket: {error.get('errordesc', 'unknown')} "
                f"(errorcode {error.get('errorcode', '?')})"
            )
        params = payload.get("params")
        if not isinstance(params, dict) or params.get("result") != "OK":
            raise SteamTicketError(f"Steam did not return result OK: {params!r}")

        steam_id = str(params.get("steamid", ""))
        owner_id = str(params.get("ownersteamid", "") or steam_id)
        if not steam_id.isdigit() or not owner_id.isdigit():
            raise SteamTicketError("Steam returned a non-numeric account id", transport_fault=True)

        result = SteamTicketResult(
            steam_id=steam_id,
            owner_steam_id=owner_id,
            vac_banned=bool(params.get("vacbanned", False)),
            publisher_banned=bool(params.get("publisherbanned", False)),
        )
        # Checked here rather than left to the caller, because the failure mode of leaving
        # it to the caller is that everyone forgets: the ticket verified, so it looks fine.
        if self.reject_vac_banned and result.vac_banned:
            raise SteamTicketError("account is VAC banned")
        if self.reject_publisher_banned and result.publisher_banned:
            raise SteamTicketError("account is publisher banned")
        return result

    def end_session(self, steam_id: str) -> None:
        """Tell Valve the session is over. Skipping this leaks sessions until rate-limited."""
        if not steam_id.isdigit():
            raise SteamTicketError("steam_id must be numeric")
        self._transport(
            STEAM_END_SESSION_URL,
            {"key": self._key, "appid": str(self.app_id), "steamid": steam_id},
        )


class UnconfiguredSteamTicketVerifier:
    """The slot with nothing in it. Refuses, naming the credential — never quietly allows.

    This is what `SteamworksProviderAdapter` gets when no publisher key is configured. It
    exists so "Steam is not set up" is a loud, specific failure at the first join rather
    than a silent fallback to trusting whatever the client claimed.
    """

    production_ready = False

    def verify_ticket(self, ticket_hex: str, identity: str | None = None) -> SteamTicketResult:
        raise SteamTicketError(
            "Steam identity is not configured. Everything except the credential is implemented: "
            "supply a Steamworks *publisher* Web API key and the app id to "
            "SteamWebApiTicketVerifier. Obtaining them needs a Steamworks partner account — "
            "company entity, US $100 app fee, bank and tax details — which is weeks to months. "
            "See docs/IDENTITY_BOUNDARY.md §10."
        )

    def end_session(self, steam_id: str) -> None:
        raise SteamTicketError("Steam identity is not configured")
