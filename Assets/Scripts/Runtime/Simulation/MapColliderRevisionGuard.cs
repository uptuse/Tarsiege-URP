using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;

namespace Tarsiege
{
    /// <summary>
    /// Thrown when the collider identity the session actually bound disagrees with the
    /// generated <see cref="MapColliderRevision"/> table that manifest row 6101 hashes.
    /// A distinct type because this is not "a collider is missing authoring" (the
    /// registry's own fail-closed message) — it is DRIFT between two build outputs, and
    /// the operator response is different: re-run <c>ForgeColliderIdentity</c>.
    /// </summary>
    public sealed class MapColliderRevisionDriftException : InvalidOperationException
    {
        public MapColliderRevisionDriftException(string message) : base(message) { }
    }

    /// <summary>
    /// Closes the drift hole named at the end of manifest-closure step 2: the registry
    /// a session binds is built from the LOADED SCENE, while manifest row 6101 hashes
    /// the GENERATED table. Both are build outputs of the same forge run, so nothing but
    /// a hand-edit (or a stale re-forge, or a changed simulation query layer mask) can
    /// make them disagree — and if they do, the session is hashing a map it is not
    /// simulating. That must be a NAMED bind failure, not a warning nobody reads.
    ///
    /// <para>Scope is the STATIC id set only. Position/rotation/scale are deliberately
    /// NOT re-compared here: re-quantizing every transform at bind would duplicate the
    /// forge's write-side rounding at runtime, which is exactly the float re-rounding
    /// step 2 removed. Shape/geometry is out of 6101 entirely — acceptance-queue item 7.
    /// </para>
    ///
    /// <para>Nothing here runs inside a tick; this is composition-time verification, the
    /// same class as <see cref="CanonicalManifestSource"/> and
    /// <see cref="MapColliderIdentity"/>.</para>
    /// </summary>
    public static class MapColliderRevisionGuard
    {
        /// <summary>How many drifted ids the message names before it says "and N more".</summary>
        public const int MaxNamedIds = 8;

        /// <summary>
        /// The registry overload: extracts every <see cref="SimColliderClass.StaticLevel"/>
        /// binding's id and compares it to the generated table. Dynamic bindings are
        /// ignored — 6101 covers the authored static map, and dynamic identity is a
        /// separate, still-open contract.
        /// </summary>
        public static void VerifyOrThrow(SimColliderRegistry registry)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));

            var authored = new List<uint>();
            foreach (SimColliderBinding binding in registry.Bindings)
                if (binding.ColliderClass == SimColliderClass.StaticLevel)
                    authored.Add(binding.ColliderId.Value);

            VerifyStaticIdsOrThrow(authored);
        }

        /// <summary>
        /// The set comparison, callable without a Unity scene so the property is
        /// testable in EditMode. Duplicates in <paramref name="authoredStaticIds"/> are
        /// themselves a failure: the registry rejects duplicate ids, so seeing one here
        /// means the caller assembled the set some other way.
        /// </summary>
        public static void VerifyStaticIdsOrThrow(IEnumerable<uint> authoredStaticIds)
        {
            if (authoredStaticIds == null)
                throw new ArgumentNullException(nameof(authoredStaticIds));

            var authored = new HashSet<uint>();
            foreach (uint id in authoredStaticIds)
            {
                if (id == 0U)
                    throw new MapColliderRevisionDriftException(
                        "Bound collider identity contains id 0, which is the " +
                        "'no id' sentinel; the scene stamp is corrupt. Re-run " +
                        "Tools/forge.sh ForgeColliderIdentity --force.");
                if (!authored.Add(id))
                    throw new MapColliderRevisionDriftException(
                        "Bound collider identity contains duplicate stable id " + id +
                        "; a hit cannot be attributed to one collider.");
                if (!SimColliderIdSpace.IsForgeAuthored(id))
                    throw new MapColliderRevisionDriftException(
                        "Bound static collider id " + id + " sets bit 31, which " +
                        "ADR-0007 reserves for lifecycle-derived identity; the hashed " +
                        "map revision may only contain forge-authored ids.");
            }

            var table = new HashSet<uint>();
            MapColliderRevisionEntry[] entries = MapColliderRevision.Entries();
            for (int i = 0; i < entries.Length; i++)
                if (!table.Add(entries[i].StableColliderId))
                    throw new MapColliderRevisionDriftException(
                        "The generated MapColliderRevision table contains duplicate " +
                        "stable id " + entries[i].StableColliderId +
                        "; it is a corrupt build output.");

            var missing = new List<uint>();   // hashed, but not simulated
            foreach (uint id in table)
                if (!authored.Contains(id)) missing.Add(id);

            var extra = new List<uint>();     // simulated, but not hashed
            foreach (uint id in authored)
                if (!table.Contains(id)) extra.Add(id);

            if (missing.Count == 0 && extra.Count == 0) return;

            missing.Sort();
            extra.Sort();
            throw new MapColliderRevisionDriftException(
                "The bound simulation collider registry does not match the generated " +
                "MapColliderRevision table that manifest row 6101 hashes: " +
                missing.Count + " id(s) hashed but not bound" + Sample(missing) +
                "; " + extra.Count + " id(s) bound but not hashed" + Sample(extra) +
                ". One of the two build outputs is stale or hand-edited — re-run " +
                "Tools/forge.sh ForgeColliderIdentity --force and re-check the " +
                "session's simulation query layer mask. The session refuses to bind " +
                "a map it would hash incorrectly.");
        }

        static string Sample(List<uint> ids)
        {
            if (ids.Count == 0) return string.Empty;
            var text = new System.Text.StringBuilder(" (");
            int named = ids.Count < MaxNamedIds ? ids.Count : MaxNamedIds;
            for (int i = 0; i < named; i++)
            {
                if (i != 0) text.Append(", ");
                text.Append(ids[i]);
            }
            if (ids.Count > named)
                text.Append(", and ").Append(ids.Count - named).Append(" more");
            text.Append(')');
            return text.ToString();
        }
    }
}
