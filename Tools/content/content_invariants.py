#!/usr/bin/env python3
"""Build-time CONTENT INVARIANTS gate — is the shipped map actually playable?

WHY THIS EXISTS, AND WHY IT IS NOT scene_durability.py
------------------------------------------------------
`Tools/forge/scene_durability.py` asks "did a re-forge EAT something?" It answers that
by counting regex line matches in the scene YAML — `spawn_alpha min 4` counts lines
matching `^  m_Name: SpawnPoint_Alpha_\\d+$`. That is the right shape for its question
and it is not being replaced here.

It is the wrong shape for a DIFFERENT question: "is the thing that survived usable?"
A name-count cannot see that a marker is deactivated, that its component is disabled,
that an ancestor is deactivated (which is what actually silences `OnEnable`), that two
markers are stacked inside each other, that a marker sits outside the terrain, or that
it was authored at the world origin — i.e. at the fallback the allocator invents when
it finds nothing. Every one of those ships a scene that passes the inventory and plays
broken.

`SmokeRunner.CheckSceneObjects` is the third check over this same content, and it is
closer: it counts real `SpawnPoint` COMPONENTS and asserts unique ordinals per team.
But it enumerates with `FindObjectsInactive.Include` and then counts on `sp.team`
alone, so a scene in which every marker is deactivated satisfies "≥4 Alpha spawn
points" while the runtime registry stays empty. Demonstrated, not assumed: deactivate
the Alpha `SpawnPoints` parent in the shipped scene and `scene_durability.py` reports
`clean` with `spawn_alpha: 4` while this gate reports 0 USABLE and names the four dead
markers. This gate's `usable` predicate deliberately mirrors
`SpawnAllocator.GatherCandidates` — `isActiveAndEnabled` through the full ancestor
chain — so it counts what the allocator counts and nothing else.

This gate resolves the scene into OBJECTS — world transforms through the full parent
chain, hierarchy-active state, component enabled flags, typed fields — and asserts the
invariants a match cannot survive without.

WHAT IT STILL CANNOT SEE (read this before trusting a green)
------------------------------------------------------------
This is a check of the shipped FILE. The failure that motivated it was in runtime
REGISTRATION: the scene on disk carried 8 valid, active, well-placed spawn markers and
the runtime registry was empty when `SpawnAllocator.GatherCandidates` asked. Markers
enter `RegistryOf<SpawnPoint>.Items` from `SpawnPoint.OnEnable`, so ANY query that runs
before the scene's enable pass — a different scene loaded, a networked scene load still
in flight, a registry cleared after the enable pass — observes `Candidates.Count == 0`
and is handed `SpawnQuality.Fallback`, which the code documents as "a content bug".
It is not always a content bug. It is indistinguishable from "you asked too early".

No static gate can close that. A live playable-state assertion can, and that is
`Tools/qa/playable_gate.py` (sibling lane). This tool exists so that when the runtime
gate goes red you can rule the content in or out in one second, and so that a genuine
content regression is caught before it ever reaches the runtime gate.

Usage:
    python3 Tools/content/content_invariants.py [--scene PATH] [--json] [--verbose]
    python3 Tools/content/content_invariants.py --self-test

Exit: 0 clean / 1 findings / 2 could-not-run. stdlib only, no Unity, no engine.
"""

import json
import math
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))

DEFAULT_SCENE = os.path.join(ROOT, "Assets", "Scenes", "TarsiegeSandbox.unity")
SCRIPTS_DIR = os.path.join(ROOT, "Assets", "Scripts")
FIXTURES = os.path.join(HERE, "fixtures", "content_invariants")
BUILD_SETTINGS = os.path.join(ROOT, "ProjectSettings", "EditorBuildSettings.asset")

# Unity YAML class ids we care about.
CLS_GAMEOBJECT = "1"
CLS_TRANSFORM = "4"
CLS_MONOBEHAVIOUR = "114"
CLS_TERRAIN = "218"

TEAM_NAMES = {0: "Neutral", 1: "Alpha", 2: "Beta"}
PLAY_TEAMS = (1, 2)

# How many usable markers a team must own. Four is the floor the forged bases author
# and the floor Tools/forge/scene-inventory.tsv already declares; stated here as the
# same number for the same reason, applied to USABLE markers rather than to name lines.
MIN_SPAWNS_PER_TEAM = 4

# Two markers closer than this spawn bodies inside each other. Derived below from
# SpawnAllocator.BodyRadius when that parse succeeds; this is the floor if it does not.
DEFAULT_MIN_SPAWN_SEPARATION = 1.5

# A marker this close to the allocator's fallback position is almost certainly the
# fallback baked into content rather than an authored position.
FALLBACK_PROXIMITY = 5.0

# Terrain edge margin: a marker exactly on the boundary is off the playable surface in
# practice (the collider skirt and the ski surface both end there).
TERRAIN_EDGE_MARGIN = 8.0


class ToolError(Exception):
    """Could-not-run. Always exit 2, never a silent skip."""


# ----------------------------------------------------------------- source-of-truth reads
#
# Every threshold this gate uses that ALSO exists in C# is parsed out of the C# rather
# than retyped here. A duplicated constant is a content-drift hazard (§C8) and a gate
# that drifts from the code it guards is worse than no gate.

def _read(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as fh:
            return fh.read()
    except OSError as exc:
        raise ToolError("cannot read %s: %s" % (path, exc))


def _find_source(basename, root=None):
    """Locate a .cs file by basename under Assets/Scripts. Ignores .proposed twins."""
    root = root or SCRIPTS_DIR
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in (".git", "obj", "bin")]
        if basename in filenames:
            return os.path.join(dirpath, basename)
    return None


def source_constants():
    """Pull the numbers this gate asserts against out of the C# that defines them."""
    consts = {"provenance": {}}

    terrain = _find_source("TerrainForge.cs")
    size = height = None
    if terrain:
        txt = _read(terrain)
        m = re.search(r"const\s+float\s+Size\s*=\s*([\d.]+)f", txt)
        if m:
            size = float(m.group(1))
        m = re.search(r"const\s+float\s+Height\s*=\s*([\d.]+)f", txt)
        if m:
            height = float(m.group(1))
    consts["terrain_size"] = size if size else 4096.0
    consts["terrain_height"] = height if height else 600.0
    consts["provenance"]["terrain"] = (
        "TerrainForge.cs" if size else "DEFAULT (TerrainForge.cs not parsed)")

    alloc = _find_source("SpawnAllocator.cs")
    fallback = None
    radius = None
    if alloc:
        txt = _read(alloc)
        m = re.search(r"FallbackPosition\s*=\s*new Vector3\(\s*([-\d.]+)f?,\s*"
                      r"([-\d.]+)f?,\s*([-\d.]+)f?\s*\)", txt)
        if m:
            fallback = tuple(float(g) for g in m.groups())
        m = re.search(r"const\s+float\s+BodyRadius\s*=\s*([\d.]+)f", txt)
        if m:
            radius = float(m.group(1))
    consts["fallback_position"] = fallback if fallback else (0.0, 2.0, 0.0)
    consts["min_spawn_separation"] = (
        max(DEFAULT_MIN_SPAWN_SEPARATION, radius * 2.0) if radius
        else DEFAULT_MIN_SPAWN_SEPARATION)
    consts["provenance"]["spawn_allocator"] = (
        "SpawnAllocator.cs" if fallback else "DEFAULT (SpawnAllocator.cs not parsed)")

    paths = _find_source("TarsiegePaths.cs")
    prefab_dir = None
    if paths:
        m = re.search(r'PlayerPrefabDir\s*=\s*"([^"]+)"', _read(paths))
        if m:
            prefab_dir = m.group(1)
    consts["player_prefab_dir"] = prefab_dir if prefab_dir else "Prefabs/Player/"
    consts["provenance"]["paths"] = (
        "TarsiegePaths.cs" if prefab_dir else "DEFAULT (TarsiegePaths.cs not parsed)")
    return consts


_GUID_CACHE = {}


def script_guid(class_basename):
    """Resolve a MonoBehaviour's script guid from its .cs.meta.

    Resolved rather than hardcoded on purpose. scene-inventory.tsv pins guids as
    literals and warns in a comment that changing the .meta means changing the row —
    a rule a human has to remember. Reading the meta cannot drift.
    """
    if class_basename in _GUID_CACHE:
        return _GUID_CACHE[class_basename]
    src = _find_source(class_basename + ".cs")
    guid = None
    if src and os.path.exists(src + ".meta"):
        m = re.search(r"^guid:\s*([0-9a-f]{32})\s*$", _read(src + ".meta"), re.M)
        if m:
            guid = m.group(1)
    _GUID_CACHE[class_basename] = guid
    return guid


# ------------------------------------------------------------------------ scene parsing

_DOC_RE = re.compile(r"^--- !u!(\d+) &(\d+).*$", re.M)
_VEC3_RE = r"\{x:\s*([-\d.eE+]+),\s*y:\s*([-\d.eE+]+),\s*z:\s*([-\d.eE+]+)\}"
_QUAT_RE = (r"\{x:\s*([-\d.eE+]+),\s*y:\s*([-\d.eE+]+),\s*z:\s*([-\d.eE+]+),"
            r"\s*w:\s*([-\d.eE+]+)\}")


class Scene(object):
    """A Unity scene YAML resolved into objects, transforms and components."""

    def __init__(self, path):
        self.path = path
        if not os.path.exists(path):
            raise ToolError("scene missing: " + path)
        text = _read(path)
        parts = _DOC_RE.split(text)
        if len(parts) < 4:
            raise ToolError("scene has no Unity YAML documents (not a .unity file?): " + path)
        self.docs = {}
        for i in range(1, len(parts), 3):
            cls, fid, body = parts[i], parts[i + 1], parts[i + 2]
            # Stripped-prefab duplicates share a fileID; first writer wins, which is
            # the same object Unity resolves.
            self.docs.setdefault(fid, (cls, body))
        self._transform_of = {}
        for fid, (cls, body) in self.docs.items():
            if cls in (CLS_TRANSFORM,):
                go = self._field(body, r"m_GameObject: \{fileID: (\d+)\}")
                if go:
                    self._transform_of[go] = fid

    # -- primitives

    @staticmethod
    def _field(body, pattern, group=1):
        m = re.search(pattern, body)
        return m.group(group) if m else None

    def name_of(self, go_fid):
        cls_body = self.docs.get(go_fid)
        if not cls_body:
            return None
        m = re.search(r"^  m_Name: (.*)$", cls_body[1], re.M)
        return m.group(1).strip() if m else ""

    def is_self_active(self, go_fid):
        cls_body = self.docs.get(go_fid)
        if not cls_body:
            return False
        v = self._field(cls_body[1], r"m_IsActive: (\d+)")
        return v == "1"

    def transform_of(self, go_fid):
        return self._transform_of.get(go_fid)

    def parent_transform(self, tf_fid):
        body = self.docs.get(tf_fid, (None, ""))[1]
        f = self._field(body, r"m_Father: \{fileID: (\d+)\}")
        return f if f and f != "0" else None

    def gameobject_of_transform(self, tf_fid):
        body = self.docs.get(tf_fid, (None, ""))[1]
        return self._field(body, r"m_GameObject: \{fileID: (\d+)\}")

    def active_in_hierarchy(self, go_fid):
        """Unity's real activeInHierarchy: self AND every ancestor.

        This is the check a name-count cannot express, and it is the one that decides
        whether OnEnable ever runs — i.e. whether the object ever reaches a registry.
        """
        seen = set()
        go = go_fid
        while go:
            if go in seen:
                return False  # cyclic hierarchy; treat as unusable rather than loop
            seen.add(go)
            if not self.is_self_active(go):
                return False
            tf = self.transform_of(go)
            if not tf:
                return True
            parent = self.parent_transform(tf)
            if not parent:
                return True
            go = self.gameobject_of_transform(parent)
        return True

    def local_trs(self, tf_fid):
        body = self.docs.get(tf_fid, (None, ""))[1]
        p = re.search(r"m_LocalPosition: " + _VEC3_RE, body)
        r = re.search(r"m_LocalRotation: " + _QUAT_RE, body)
        s = re.search(r"m_LocalScale: " + _VEC3_RE, body)
        pos = tuple(float(g) for g in p.groups()) if p else (0.0, 0.0, 0.0)
        rot = tuple(float(g) for g in r.groups()) if r else (0.0, 0.0, 0.0, 1.0)
        scl = tuple(float(g) for g in s.groups()) if s else (1.0, 1.0, 1.0)
        return pos, rot, scl

    def world_position(self, tf_fid):
        """Compose the full parent chain. Naive summing is wrong the moment a base
        root is rotated or scaled, and a spawn that is 'inside the map' only under a
        naive sum is exactly the bug class this gate is for."""
        pos, _, _ = self.local_trs(tf_fid)
        parent = self.parent_transform(tf_fid)
        depth = 0
        while parent:
            depth += 1
            if depth > 256:
                raise ToolError("transform parent chain exceeds 256 (cycle?) at " + tf_fid)
            ppos, prot, pscl = self.local_trs(parent)
            scaled = (pos[0] * pscl[0], pos[1] * pscl[1], pos[2] * pscl[2])
            rotated = _rotate(prot, scaled)
            pos = (ppos[0] + rotated[0], ppos[1] + rotated[1], ppos[2] + rotated[2])
            parent = self.parent_transform(parent)
        return pos

    def components_with_guid(self, guid):
        """Every MonoBehaviour document referencing this script guid."""
        out = []
        needle = "guid: " + guid
        for fid, (cls, body) in self.docs.items():
            if cls != CLS_MONOBEHAVIOUR or needle not in body:
                continue
            if not re.search(r"m_Script: \{fileID: 11500000, guid: " + guid + r", type: 3\}",
                             body):
                continue
            out.append((fid, body))
        return out

    def docs_of_class(self, cls):
        return [(fid, body) for fid, (c, body) in self.docs.items() if c == cls]


def _rotate(q, v):
    """Rotate v by quaternion q = (x, y, z, w)."""
    x, y, z, w = q
    # t = 2 * cross(q.xyz, v); v' = v + w*t + cross(q.xyz, t)
    tx = 2.0 * (y * v[2] - z * v[1])
    ty = 2.0 * (z * v[0] - x * v[2])
    tz = 2.0 * (x * v[1] - y * v[0])
    return (v[0] + w * tx + (y * tz - z * ty),
            v[1] + w * ty + (z * tx - x * tz),
            v[2] + w * tz + (x * ty - y * tx))


def _dist(a, b):
    return math.sqrt(sum((a[i] - b[i]) ** 2 for i in range(3)))


# ------------------------------------------------------------------------------- markers

class Marker(object):
    def __init__(self, name, team, ordinal, position, active, enabled):
        self.name = name
        self.team = team
        self.ordinal = ordinal
        self.position = position
        self.active = active
        self.enabled = enabled

    @property
    def usable(self):
        """What SpawnAllocator.GatherCandidates will actually accept.

        It skips `!p.isActiveAndEnabled`, which is activeInHierarchy AND the component's
        own enabled flag. Mirroring that predicate exactly is the point: a gate that
        counts markers the allocator would reject reports a green the game disagrees with.
        """
        return self.active and self.enabled


def collect_spawn_markers(scene):
    guid = script_guid("SpawnPoint")
    if not guid:
        raise ToolError("cannot resolve SpawnPoint.cs.meta guid under Assets/Scripts — "
                        "the gate cannot identify spawn markers without it")
    markers = []
    for fid, body in scene.components_with_guid(guid):
        go = Scene._field(body, r"m_GameObject: \{fileID: (\d+)\}")
        if not go:
            continue
        team = Scene._field(body, r"\n  team: (\d+)")
        ordinal = Scene._field(body, r"\n  ordinal: (-?\d+)")
        enabled = Scene._field(body, r"m_Enabled: (\d+)") == "1"
        tf = scene.transform_of(go)
        pos = scene.world_position(tf) if tf else (0.0, 0.0, 0.0)
        markers.append(Marker(
            name=scene.name_of(go) or "<unnamed>",
            team=int(team) if team is not None else 0,
            ordinal=int(ordinal) if ordinal is not None else 0,
            position=pos,
            active=scene.active_in_hierarchy(go),
            enabled=enabled))
    return markers


def terrain_bounds(scene, consts):
    """Playable bounds from the Terrain object's world position plus the forged size.

    TerrainData itself (Assets/Settings/TarsiegeTerrain.asset, 179 MB) is gitignored and
    regenerated, so its size is read from the forge constant that writes it rather than
    from the asset — which also means this gate works on a fresh clone.
    """
    terrains = scene.docs_of_class(CLS_TERRAIN)
    size = consts["terrain_size"]
    height = consts["terrain_height"]
    if not terrains:
        return None
    fid, body = terrains[0]
    go = Scene._field(body, r"m_GameObject: \{fileID: (\d+)\}")
    tf = scene.transform_of(go) if go else None
    origin = scene.world_position(tf) if tf else (0.0, 0.0, 0.0)
    return {
        "origin": origin,
        "min": (origin[0], origin[1], origin[2]),
        "max": (origin[0] + size, origin[1] + height, origin[2] + size),
        "count": len(terrains),
    }


# --------------------------------------------------------------------------------- rules

def finding(rule, detail, blast):
    return {"rule": rule, "detail": detail, "blast": blast}


def rule_spawn_markers(scene, consts, findings, facts):
    markers = collect_spawn_markers(scene)
    facts["spawn_markers_total"] = len(markers)
    bounds = terrain_bounds(scene, consts)
    facts["terrain_bounds"] = bounds

    by_team = {}
    for m in markers:
        by_team.setdefault(m.team, []).append(m)

    for team in PLAY_TEAMS:
        team_name = TEAM_NAMES[team]
        team_markers = by_team.get(team, [])
        usable = [m for m in team_markers if m.usable]
        facts["spawn_%s_declared" % team_name.lower()] = len(team_markers)
        facts["spawn_%s_usable" % team_name.lower()] = len(usable)

        if len(usable) < MIN_SPAWNS_PER_TEAM:
            unusable = [m.name for m in team_markers if not m.usable]
            extra = ""
            if unusable:
                extra = (" %d marker(s) exist but are deactivated or disabled and will "
                         "never register: %s." % (len(unusable), ", ".join(sorted(unusable))))
            findings.append(finding(
                "spawn_markers_per_team",
                "%s has %d USABLE spawn marker(s), needs at least %d.%s Below this, "
                "SpawnAllocator.TryAllocate returns SpawnQuality.Fallback and every "
                "%s player is placed at %s — outside the base, and for a team with no "
                "markers at all, at the world origin."
                % (team_name, len(usable), MIN_SPAWNS_PER_TEAM, extra, team_name,
                   consts["fallback_position"]),
                blast="match-ending"))

        # Fallback-position proximity: content that was authored AT the fallback is
        # indistinguishable in play from content that is missing.
        fb = consts["fallback_position"]
        for m in usable:
            if _dist(m.position, fb) <= FALLBACK_PROXIMITY:
                findings.append(finding(
                    "spawn_at_fallback_position",
                    "%s sits at %s, within %.1fm of SpawnAllocator.FallbackPosition %s. "
                    "This is the position the allocator invents when it finds NO markers; "
                    "a marker authored there hides a missing-content bug behind a "
                    "'successful' allocation."
                    % (m.name, _fmt(m.position), FALLBACK_PROXIMITY, fb),
                    blast="match-ending"))

        # Bounds.
        if bounds:
            for m in usable:
                if not _within(m.position, bounds, TERRAIN_EDGE_MARGIN):
                    findings.append(finding(
                        "spawn_outside_terrain",
                        "%s is at %s, outside the terrain bounds %s..%s (margin %.0fm). "
                        "A player spawned here falls out of the world or stands on "
                        "nothing; the session still connects and still exchanges "
                        "messages, so no network check will notice."
                        % (m.name, _fmt(m.position), _fmt(bounds["min"]),
                           _fmt(bounds["max"]), TERRAIN_EDGE_MARGIN),
                        blast="match-ending"))

        # Stacking.
        sep = consts["min_spawn_separation"]
        for i in range(len(usable)):
            for j in range(i + 1, len(usable)):
                d = _dist(usable[i].position, usable[j].position)
                if d < sep:
                    findings.append(finding(
                        "spawn_markers_stacked",
                        "%s and %s are %.2fm apart, closer than the %.2fm body diameter. "
                        "Simultaneous spawns interpenetrate and the allocator's "
                        "without-replacement guarantee buys nothing."
                        % (usable[i].name, usable[j].name, d, sep),
                        blast="playable-but-degraded"))

        # Canonical ordering (§C6): duplicate non-zero ordinals make two processes
        # disagree about which marker is "first".
        ordinals = [m.ordinal for m in usable if m.ordinal != 0]
        dupes = sorted({o for o in ordinals if ordinals.count(o) > 1})
        if dupes:
            findings.append(finding(
                "spawn_ordinals_not_unique",
                "%s has duplicate spawn ordinals %s. SpawnAllocator sorts candidates by "
                "ordinal to give two processes the same canonical order (§C6); duplicates "
                "make that order depend on the tie-break and risk divergent spawn "
                "sequences between server and client."
                % (team_name, dupes),
                blast="desync-risk"))

    # Team separation: both teams' clusters landing in one base is a mirror-authoring
    # bug that leaves one half of the map unreachable.
    centres = {}
    for team in PLAY_TEAMS:
        usable = [m for m in by_team.get(team, []) if m.usable]
        if usable:
            centres[team] = tuple(
                sum(m.position[k] for m in usable) / len(usable) for k in range(3))
    if len(centres) == 2:
        d = _dist(centres[PLAY_TEAMS[0]], centres[PLAY_TEAMS[1]])
        facts["team_spawn_separation_m"] = round(d, 1)
        floor = consts["terrain_size"] * 0.1
        if d < floor:
            findings.append(finding(
                "team_spawns_not_separated",
                "Alpha and Beta spawn clusters are only %.0fm apart (floor %.0fm, 10%% of "
                "the %.0fm terrain). Both teams are spawning in effectively one base."
                % (d, floor, consts["terrain_size"]),
                blast="match-ending"))


def _within(pos, bounds, margin):
    lo, hi = bounds["min"], bounds["max"]
    return (lo[0] + margin <= pos[0] <= hi[0] - margin and
            lo[2] + margin <= pos[2] <= hi[2] - margin and
            lo[1] - margin <= pos[1] <= hi[1] + margin)


def _fmt(p):
    return "(%.1f, %.1f, %.1f)" % p


def rule_player_prefab(scene, consts, findings, facts):
    """The player prefab must resolve at the Resources path the code loads it from.

    RespawnManager.Spawn does Resources.Load(PlayerPrefabDir + "Player") and logs an
    error on null. An error in a shipped player's log is not a failure anyone sees.
    """
    rel = os.path.join("Assets", "Resources",
                       consts["player_prefab_dir"].replace("/", os.sep), "Player.prefab")
    path = os.path.join(ROOT, rel)
    facts["player_prefab_path"] = rel
    if not os.path.exists(path):
        findings.append(finding(
            "player_prefab_missing",
            "No player prefab at %s. Resources.Load(\"%sPlayer\") returns null, "
            "RespawnManager logs an error and RETURNS — the match runs with no local "
            "avatar at all." % (rel, consts["player_prefab_dir"]),
            blast="match-ending"))


def rule_singletons(scene, consts, findings, facts):
    """Components that must be present EXACTLY once.

    Both directions are failures and they fail differently. Zero MatchDirectors and
    nothing arbitrates the match; two and both arbitrate it, which is a duplicated
    authority — the harder bug to find, and the one a `min` rule cannot express.
    """
    required = [
        ("MatchDirector", 1, 1,
         "the only thing allowed to mutate match state (gated on MatchAuthority)"),
        ("GameBootstrap", 1, 1, "starts play; RespawnManager waits on its PlayStarted"),
    ]
    for cls_name, lo, hi, why in required:
        guid = script_guid(cls_name)
        if not guid:
            findings.append(finding(
                "singleton_unresolvable",
                "Cannot resolve %s.cs.meta guid, so its presence in the scene is "
                "unverifiable. Treated as a failure rather than a skip." % cls_name,
                blast="gate-blind"))
            continue
        comps = scene.components_with_guid(guid)
        live = 0
        for fid, body in comps:
            go = Scene._field(body, r"m_GameObject: \{fileID: (\d+)\}")
            if go and scene.active_in_hierarchy(go) and \
                    Scene._field(body, r"m_Enabled: (\d+)") == "1":
                live += 1
        facts["singleton_" + cls_name] = live
        if live < lo or live > hi:
            findings.append(finding(
                "scene_singleton_count",
                "%s: found %d active+enabled instance(s), expected exactly %d — %s."
                % (cls_name, live, lo, why),
                blast="match-ending"))

    terrains = scene.docs_of_class(CLS_TERRAIN)
    facts["terrain_count"] = len(terrains)
    if len(terrains) != 1:
        findings.append(finding(
            "terrain_count",
            "Found %d Terrain component(s), expected exactly 1. Bounds checking and the "
            "ski surface both assume a single terrain." % len(terrains),
            blast="match-ending"))


def rule_objectives(scene, consts, findings, facts):
    """CTF cannot be played without one stand and one flag per team.

    A match with a missing flag still starts, still runs its clock and still ends 0-0.
    That is the shape of failure this whole gate is aimed at.
    """
    for cls_name, label in (("FlagStand", "flag stand"), ("CarryableFlag", "flag")):
        guid = script_guid(cls_name)
        if not guid:
            findings.append(finding(
                "objective_unresolvable",
                "Cannot resolve %s.cs.meta guid; objective presence is unverifiable."
                % cls_name,
                blast="gate-blind"))
            continue
        per_team = {}
        for fid, body in scene.components_with_guid(guid):
            go = Scene._field(body, r"m_GameObject: \{fileID: (\d+)\}")
            if not go or not scene.active_in_hierarchy(go):
                continue
            if Scene._field(body, r"m_Enabled: (\d+)") != "1":
                continue
            team = Scene._field(body, r"\n  team: (\d+)")
            per_team.setdefault(int(team) if team is not None else 0, []).append(go)
        for team in PLAY_TEAMS:
            n = len(per_team.get(team, []))
            facts["%s_%s" % (cls_name.lower(), TEAM_NAMES[team].lower())] = n
            if n != 1:
                findings.append(finding(
                    "objective_missing",
                    "%s has %d active %s(s), expected exactly 1. CTF has no win "
                    "condition for that team; the match still starts, still runs its "
                    "clock and still ends 0-0."
                    % (TEAM_NAMES[team], n, label),
                    blast="match-ending"))

    # Team base roots. Named objects rather than components: the bases are forged
    # hierarchies, and their roots are what everything else parents under.
    for base in ("AlphaBase", "BetaBase"):
        hits = [fid for fid, (cls, body) in scene.docs.items()
                if cls == CLS_GAMEOBJECT and scene.name_of(fid) == base]
        live = [f for f in hits if scene.active_in_hierarchy(f)]
        facts["base_" + base] = len(live)
        if len(live) != 1:
            findings.append(finding(
                "team_base_missing",
                "Found %d active GameObject(s) named %r, expected exactly 1."
                % (len(live), base),
                blast="match-ending"))


def rule_build_list(scene, consts, findings, facts):
    """The scene we just validated must be a scene the player actually ships.

    Validating a scene that is not in the build list is the purest false green
    available: every check passes on a file the executable never loads.
    """
    if not os.path.exists(BUILD_SETTINGS):
        facts["build_list"] = "unreadable"
        return
    txt = _read(BUILD_SETTINGS)
    entries = re.findall(r"- enabled: (\d+)\s*\n\s*path: (\S+)", txt)
    facts["build_list"] = [{"enabled": e == "1", "path": p} for e, p in entries]
    rel = os.path.relpath(os.path.abspath(scene.path), ROOT).replace(os.sep, "/")
    enabled = [p for e, p in entries if e == "1"]
    if not enabled:
        findings.append(finding(
            "build_list_empty",
            "EditorBuildSettings has no enabled scenes; the player has nothing to load.",
            blast="match-ending"))
    elif rel not in enabled:
        findings.append(finding(
            "scene_not_in_build",
            "%s is not an enabled scene in EditorBuildSettings (enabled: %s). Every "
            "invariant above was asserted against a file the shipped executable does "
            "not load." % (rel, ", ".join(enabled)),
            blast="gate-blind"))


RULES = (rule_spawn_markers, rule_player_prefab, rule_singletons,
         rule_objectives, rule_build_list)


def run(scene_path):
    consts = source_constants()
    scene = Scene(scene_path)
    findings = []
    facts = {"constants": consts}
    for rule in RULES:
        rule(scene, consts, findings, facts)
    return findings, facts


# ----------------------------------------------------------------------------- self-test

# Each fixture plants exactly one defect and names the rule that must fire. A gate is
# not trusted green until it has been seen red on every rule it claims to own.
EXPECTED_FIXTURES = (
    ("no-spawn-markers.unity", "spawn_markers_per_team"),
    ("spawns-deactivated-parent.unity", "spawn_markers_per_team"),
    ("spawn-outside-terrain.unity", "spawn_outside_terrain"),
    ("spawns-stacked.unity", "spawn_markers_stacked"),
    ("spawn-at-fallback.unity", "spawn_at_fallback_position"),
    ("duplicate-ordinals.unity", "spawn_ordinals_not_unique"),
    ("missing-flag.unity", "objective_missing"),
    ("duplicate-matchdirector.unity", "scene_singleton_count"),
)


def self_test():
    if not os.path.isdir(FIXTURES):
        print(json.dumps({"verdict": "tool-error",
                          "message": "fixture directory missing: " + FIXTURES}))
        return 2

    # A clean fixture must be CLEAN, or every red below is meaningless.
    results = []
    ok = True
    clean_path = os.path.join(FIXTURES, "clean.unity")
    if not os.path.exists(clean_path):
        print(json.dumps({"verdict": "tool-error",
                          "message": "control fixture missing: " + clean_path}))
        return 2
    try:
        clean_findings, _ = run(clean_path)
    except ToolError as exc:
        print(json.dumps({"verdict": "tool-error",
                          "message": "control fixture could not run: %s" % exc}))
        return 2
    # The control is a synthetic scene, so build-list and prefab rules (which read the
    # real repo) are not part of its contract; only scene-shaped rules are.
    scene_rules = {f["rule"] for f in clean_findings} - {
        "scene_not_in_build", "player_prefab_missing", "build_list_empty"}
    if scene_rules:
        ok = False
    results.append({"fixture": "clean.unity", "expected": "no scene findings",
                    "fired": sorted(scene_rules),
                    "ok": not scene_rules})

    for fixture, expected_rule in EXPECTED_FIXTURES:
        path = os.path.join(FIXTURES, fixture)
        if not os.path.exists(path):
            results.append({"fixture": fixture, "expected": expected_rule,
                            "fired": [], "ok": False, "note": "fixture missing"})
            ok = False
            continue
        try:
            findings, _ = run(path)
        except ToolError as exc:
            results.append({"fixture": fixture, "expected": expected_rule,
                            "fired": [], "ok": False, "note": "tool-error: %s" % exc})
            ok = False
            continue
        fired = sorted({f["rule"] for f in findings})
        hit = expected_rule in fired
        if not hit:
            ok = False
        results.append({"fixture": fixture, "expected": expected_rule,
                        "fired": fired, "ok": hit})

    print(json.dumps({"verdict": "pass" if ok else "fail",
                      "fixtures": len(results),
                      "results": results}, indent=2))
    return 0 if ok else 2


# ---------------------------------------------------------------------------------- main

def main(argv):
    args = argv[1:]
    if "--self-test" in args:
        return self_test()
    scene = DEFAULT_SCENE
    if "--scene" in args:
        i = args.index("--scene")
        if i + 1 >= len(args):
            print(json.dumps({"verdict": "tool-error", "message": "--scene needs a path"}))
            return 2
        scene = args[i + 1]
    verbose = "--verbose" in args
    try:
        findings, facts = run(scene)
    except ToolError as exc:
        print(json.dumps({"verdict": "tool-error", "message": str(exc)}))
        return 2
    except Exception as exc:  # noqa: BLE001 - a gate must never fail opaquely
        print(json.dumps({"verdict": "tool-error",
                          "message": "%s: %s" % (type(exc).__name__, exc)}))
        return 2

    out = {
        "verdict": "clean" if not findings else "findings",
        "scene": os.path.relpath(os.path.abspath(scene), ROOT),
        "count": len(findings),
        "findings": findings,
        "static_only": ("This gate reads the shipped FILE. It cannot see runtime "
                        "registration: SpawnPoint enters RegistryOf<SpawnPoint> from "
                        "OnEnable, so a query that runs before the scene's enable pass "
                        "sees an empty registry and is handed the same "
                        "SpawnQuality.Fallback as a scene with no markers. "
                        "Tools/qa/playable_gate.py owns that assertion."),
    }
    if verbose:
        out["facts"] = facts
    print(json.dumps(out, indent=2))
    return 0 if not findings else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
