# Protocol-v12 A/B native build orchestration

This operator sequence creates the immutable inputs consumed by
Tools/session/v12-native-matrix.py. It does not authorize a build by itself.
Unity MCP owns every Unity inspection, build, import, and Heavy mutation.
Tools/session/v12-build-prep.py owns only outside-checkout paths, digest capture,
report copying, plain-tar sealing, manifest assembly, and Linux staging.

## Fixed layout

The reviewed example uses:

~~~text
input parent   /Users/koshy/Tarsiege-v12-inputs
result parent  /Users/koshy/Tarsiege-v12-results
run id         v12-dd180cfd-20260815t001105z
~~~

Create only those parents, then initialize:

~~~sh
python3 Tools/session/v12-build-prep.py init \
  --repo /Users/koshy/Tarsiege-URP \
  --input-root /Users/koshy/Tarsiege-v12-inputs \
  --result-root /Users/koshy/Tarsiege-v12-results \
  --run-id v12-dd180cfd-20260815t001105z
~~~

The helper refuses repository-contained, linked, nested, reused, or overlapping
roots. It creates metadata parents only. All four player output roots remain
nonexistent. The resulting plan.json is authoritative for every path below.

Before family A, pin Tarsiege-URP@47449e40 and require compile settled, Console
errors zero, Heavy exactly mass 130, finalized-v12 A2/E1 green, and the D9
trace/client-report tests green. Record pre-build SHA-256 values for
GraphicsSettings, AudioManager, ProjectSettings, and Heavy.asset. The three
ProjectSettings hashes must be restored after every build.

## Capture one content identity

At each A, B, and restored point, run this read-only body with Unity MCP
execute_code:

~~~csharp
var manifest = Tarsiege.CanonicalManifestSource.Build();
var payload = Tarsiege.Networking.ConnectionApprovalGate.BuildLocalPayload(manifest.Hash);
return "format=" + manifest.FormatVersion
    + ";entries=" + manifest.Entries.Count
    + ";hash=" + manifest.Hash.ToString()
    + ";payload=" + System.BitConverter.ToString(payload)
        .Replace("-", "").ToLowerInvariant();
~~~

The response must have format 1, a positive unchanged entry count, a 64-digit
hash, and the exact 34-byte payload. The payload is **not** `0c00` followed by the
display hash. `ContentHash256.ToString()` prints four 16-hex-digit `ulong` words;
the wire format is `0c00` followed by each of those four words encoded as eight
little-endian bytes, preserving A/B/C/D word order. For example, display hash
`5f1722914d7dabd265a5c18b18bf72bab1338674dfdc4b9bc6b864ecd8a109f0`
has payload
`0c00d2ab7d4d9122175fba72bf188bc1a5659b4bdcdf748633b1f009a1d8ec64b8c6`.
Seal family A with the exact MCP-captured payload:

~~~sh
python3 Tools/session/v12-build-prep.py capture-identity \
  --repo /Users/koshy/Tarsiege-URP --family A \
  --heavy /Users/koshy/Tarsiege-URP/Assets/Resources/Data/Armors/Heavy.asset \
  --mass 130 --manifest-format-version 1 --manifest-entry-count ENTRY_COUNT \
  --content-hash CONTENT_HASH_A --payload-hex EXACT_MCP_PAYLOAD_A \
  --out /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/identity.json
~~~

Use family B, mass 131, and B paths/values for the mutant. After restoration use
family restored, mass 130, and
/Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/restored-identity.json.
Every receipt is create-once.

## Build and seal one target

> ⚠ **CORRECTED 2026-08-15 — do NOT build the dedicated server with MCP `manage_build`.**
> It skips `ManagedStrippingLevel.High` and the fail-closed prune (179 managed assemblies
> against 86), and it does not restore the subtarget — leaving the editor stranded in Server
> mode, where ~40 Presentation types fail to compile and the *next* launch blocks on an
> unclickable Safe Mode modal. Recorded in `docs/MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md` and
> `docs/HANDOFF_2026-08-15_LINUX_EVIDENCE.md`.
>
> Use the editor-safe entry points instead, via MCP `execute_menu_item`:
> `Tarsiege/Build/Linux Dedicated Server (MCP)` and `Tarsiege/Build/Linux Client (MCP)`.
> Both run the full `PlayerBuilder.Build` path with `exitEditor: false`, and both queue
> through `EditorApplication.delayCall` because the MCP transport times out before a clean
> player build finishes — so the call acknowledges immediately and the build continues.
> Poll `tarsiege_compile_settle` / the build log rather than the MCP job.
>
> They build to `DefaultLinuxServerPath` / `DefaultLinuxClientPath`, not to the per-family
> paths below, so `capture-target` must be pointed at the default output and its
> `--archive-out` / `--record-out` at the family directory. Also expect `execute_code` to
> break after any server build until a successful recompile — `refresh_unity` fixes it.
>
> The MCP `manage_build` arguments below are retained for the CLIENT only, and for provenance.

Use Unity MCP manage_build, not a shell Unity process. Family A server arguments:

~~~json
{
  "action": "build",
  "target": "linux64",
  "subtarget": "server",
  "output_path": "/Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/server/TarsiegeServer",
  "options": "[\"clean_build\",\"detailed_report\"]"
}
~~~

Poll that exact job to terminal success. Then call through MCP execute_code:

~~~csharp
Tarsiege.EditorBuild.PlayerBuilder.FinalizeLatestLinuxServerBuildFromMcp();
return "server-finalized";
~~~

The finalizer must close the exact seven-assembly component, delete the six
unreachable payloads, retain UnityEngine.dll, and write
Builds/Logs/linux-server-buildreport.tsv. Run the adopted server parser, then:

~~~sh
python3 Tools/session/v12-build-prep.py capture-target \
  --repo /Users/koshy/Tarsiege-URP --target server \
  --build-root /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/server \
  --executable /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/server/TarsiegeServer \
  --source-report /Users/koshy/Tarsiege-URP/Builds/Logs/linux-server-buildreport.tsv \
  --report-out /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/reports/server-buildreport.tsv \
  --archive-out /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/server.tar \
  --record-out /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/server-target.json
~~~

Family A client MCP build arguments:

~~~json
{
  "action": "build",
  "target": "linux64",
  "subtarget": "player",
  "output_path": "/Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/client/TarsiegeClient",
  "options": "[\"clean_build\",\"detailed_report\"]"
}
~~~

After terminal success call:

~~~csharp
Tarsiege.EditorBuild.PlayerBuilder.FinalizeLatestLinuxClientBuildFromMcp();
return "client-finalized";
~~~

Capture it with the same command shape, replacing server with client,
TarsiegeServer with TarsiegeClient, and the source report with
Builds/Logs/linux-client-buildreport.tsv. The client report must use schema
tarsiege.client-build-report.v1, subtarget Player, and bind the exact output,
target-specific 32-hex BuildReport GUID, executable, and artifact inventory.

Repeat both targets at family B's disjoint paths. Never start the next target
until the fixed report from the preceding target has been copied: repository
report paths are single-slot producer outputs.

capture-target refuses links/special files, stale/incomplete inventories, wrong
output paths/subtargets, malformed BuildReport GUIDs, reused destinations, or an
archive whose executable member differs. It emits an uncompressed plain tar with
only sorted regular files/directories.

## Heavy 130 -> 131 -> 130 through Unity MCP

Only after family A identity and both targets are sealed, run with MCP
execute_code:

~~~csharp
const string path = "Assets/Resources/Data/Armors/Heavy.asset";
var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<Tarsiege.ArmorDefinition>(path);
if (asset == null) throw new System.InvalidOperationException("Heavy.asset missing");
var serialized = new UnityEditor.SerializedObject(asset);
var mass = serialized.FindProperty("mass");
if (mass == null || mass.propertyType != UnityEditor.SerializedPropertyType.Float)
    throw new System.InvalidOperationException("Heavy.mass is not one serialized float");
if (mass.floatValue != 130f)
    throw new System.InvalidOperationException("Heavy preimage is not 130");
mass.floatValue = 131f;
serialized.ApplyModifiedPropertiesWithoutUndo();
UnityEditor.EditorUtility.SetDirty(asset);
UnityEditor.AssetDatabase.SaveAssetIfDirty(asset);
UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceUpdate);
return asset.mass;
~~~

Wait for refresh/compile settle and require Console errors zero. Capture B identity
and both B builds. Restore with the same MCP code, requiring preimage 131f and
writing 130f; refresh and capture restored identity. Never edit the YAML directly.

Require A/B/A closure:

~~~sh
python3 Tools/session/v12-build-prep.py verify-cycle \
  --a /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/identity.json \
  --b /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/B/identity.json \
  --restored /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/restored-identity.json
~~~

This requires A/restored equality for Heavy SHA, content hash, payload, manifest
format, and entry count, plus B inequality for Heavy SHA/hash/payload.

## Manifest and Linux staging

After restoration and all four target records:

~~~sh
python3 Tools/session/v12-build-prep.py assemble-manifest \
  --repo /Users/koshy/Tarsiege-URP \
  --a-identity /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/identity.json \
  --b-identity /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/B/identity.json \
  --restored-identity /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/restored-identity.json \
  --a-server /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/server-target.json \
  --a-client /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/A/client-target.json \
  --b-server /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/B/server-target.json \
  --b-client /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/families/B/client-target.json \
  --provenance-a "finalized-v12 token dd180cfd; Heavy 130; Unity 6000.5.3f1" \
  --provenance-b "finalized-v12 token dd180cfd; Heavy 131; Unity 6000.5.3f1" \
  --out /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/matrix-builds.json
~~~

Assembly delegates final verification to the production matrix loader: four unique
target BuildReport GUIDs, exact executable/report/archive digests, restored Heavy,
finalized v12, safe tars, and the final runtime field contract
family_id=v12-content_hash plus per-target build_guid and executable_sha256.

Unity reports contain macOS absolute paths. Preserve them in Linux rather than
rewriting Unity evidence. Generate the read-only-input container command:

~~~sh
python3 Tools/session/v12-build-prep.py docker-command \
  --repo /Users/koshy/Tarsiege-URP \
  --input-root /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z \
  --result-root /Users/koshy/Tarsiege-v12-results/v12-dd180cfd-20260815t001105z \
  --manifest /Users/koshy/Tarsiege-v12-inputs/v12-dd180cfd-20260815t001105z/matrix-builds.json \
  --mode check
~~~

Review and run the printed JSON argv exactly. It mounts the checkout and sealed
input run read-only at their original absolute paths, mounts only the result
parent writable, and runs python:3.13-bookworm as linux/amd64. After check passes
and leaves the result path nonexistent, repeat with mode execute.

Do not register a receipt until all four native cells pass, every runtime
candidate_bind matches report/executable/content identity, raw trace/log inventory
is complete, Heavy and ProjectSettings hashes are restored, and Unity's terminal
compile/Console proof is clean.
