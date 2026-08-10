using System;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Serialized approval and generation receipt for the terrain microrelief contract.
    /// This asset is intentionally separate from code: changing code cannot silently
    /// update approval. The only normal approval path is the phrase-gated Editor window.
    /// </summary>
    public sealed class TerrainMicroreliefLockAsset : ScriptableObject
    {
        [SerializeField] int approvalRevision;
        [SerializeField] string approvedFingerprint;
        [SerializeField, TextArea(4, 14)] string approvedPolicy;
        [SerializeField] string approvedUtc;
        [SerializeField] string generatedFingerprint;
        [SerializeField] string generatedUtc;

        internal int ApprovalRevision => approvalRevision;
        internal string ApprovedFingerprint => approvedFingerprint;
        internal string ApprovedPolicy => approvedPolicy;
        internal string GeneratedFingerprint => generatedFingerprint;

        internal void Approve(string fingerprint, string policy)
        {
            approvalRevision++;
            approvedFingerprint = fingerprint;
            approvedPolicy = policy;
            approvedUtc = DateTime.UtcNow.ToString("O");
            // Approval changes the contract, not the terrain. A successful forge must
            // stamp the new fingerprint before a player build is legal.
            generatedFingerprint = string.Empty;
            generatedUtc = string.Empty;
        }

        internal void GenerationStarted()
        {
            generatedFingerprint = string.Empty;
            generatedUtc = string.Empty;
        }

        internal void MarkGenerated(string fingerprint)
        {
            generatedFingerprint = fingerprint;
            generatedUtc = DateTime.UtcNow.ToString("O");
        }
    }

    internal static class TerrainMicroreliefGuard
    {
        internal const string LockPath =
            "Assets/Settings/TerrainMicroreliefLock.asset";
        internal const string ApprovalMenu =
            "Tarsiege/Terrain/Approve Microrelief Policy Change...";

        /// <summary>
        /// The words a human types to accept a new policy. Shared by the Editor window
        /// and the batch twin so there is exactly one phrase to change.
        /// </summary>
        internal const string ApprovalPhrase = "APPROVE MICRORELIEF CHANGE";

        internal const string BatchApprovalEnvVar = "TARSIEGE_MICRORELIEF_APPROVAL";

        internal static string CurrentPolicy =>
            TerrainForge.CurrentMicroreliefPolicyDescriptor();

        internal static string CurrentFingerprint => ComputeFingerprint(CurrentPolicy);

        internal static string ComputeFingerprint(string policy)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(policy));
                var text = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) text.Append(hash[i].ToString("x2"));
                return text.ToString();
            }
        }

        internal static TerrainMicroreliefLockAsset Load() =>
            AssetDatabase.LoadAssetAtPath<TerrainMicroreliefLockAsset>(LockPath);

        internal static void RequireApprovedPolicy()
        {
            RequireApprovedPolicy(out _);
        }

        static TerrainMicroreliefLockAsset RequireApprovedPolicy(out string current)
        {
            TerrainMicroreliefLockAsset terrainLock = Load();
            if (terrainLock == null)
                throw Refusal("The approval lock asset is missing.");

            current = CurrentFingerprint;
            if (!string.Equals(terrainLock.ApprovedFingerprint, current,
                               StringComparison.Ordinal))
                throw Refusal(
                    "The texture-driven microrelief policy differs from the user-approved contract. " +
                    "The terrain was not modified.");
            return terrainLock;
        }

        internal static void RequireApprovedAndGenerated()
        {
            TerrainMicroreliefLockAsset terrainLock = RequireApprovedPolicy(out string current);
            if (!string.Equals(terrainLock.GeneratedFingerprint, current,
                               StringComparison.Ordinal))
                throw Refusal(
                    "The approved microrelief policy has not produced the current TerrainData. " +
                    "Run the terrain forge successfully before building.");
        }

        internal static void MarkGenerationStarted()
        {
            TerrainMicroreliefLockAsset terrainLock = Load();
            terrainLock.GenerationStarted();
            EditorUtility.SetDirty(terrainLock);
            AssetDatabase.SaveAssetIfDirty(terrainLock);
        }

        internal static void MarkGenerated()
        {
            TerrainMicroreliefLockAsset terrainLock = Load();
            terrainLock.MarkGenerated(CurrentFingerprint);
            EditorUtility.SetDirty(terrainLock);
            AssetDatabase.SaveAssetIfDirty(terrainLock);
        }

        /// <summary>
        /// Headless twin of the approval window. Every forge in this project runs in
        /// batch, so an approval path that exists only as an Editor window is one that
        /// cannot actually be exercised — and the pressure then falls on deleting the
        /// guard instead of using it. The gate itself is unchanged: the caller must put
        /// the window's exact phrase in the environment, which no forge chain, script
        /// reload or dirty-tracking sweep ever does incidentally.
        /// </summary>
        internal static void ApproveFromBatch()
        {
            string phrase = Environment.GetEnvironmentVariable(BatchApprovalEnvVar);
            if (!string.Equals(phrase, ApprovalPhrase, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "[TerrainMicroreliefLock] Batch approval requires " +
                    BatchApprovalEnvVar + " to equal the exact approval phrase. " +
                    "Nothing was approved.");

            TerrainMicroreliefLockAsset terrainLock = Load();
            if (terrainLock == null)
            {
                terrainLock = ScriptableObject.CreateInstance<TerrainMicroreliefLockAsset>();
                terrainLock.name = "TerrainMicroreliefLock";
                AssetDatabase.CreateAsset(terrainLock, LockPath);
            }

            string policy = CurrentPolicy;
            string fingerprint = ComputeFingerprint(policy);
            terrainLock.Approve(fingerprint, policy);
            EditorUtility.SetDirty(terrainLock);
            AssetDatabase.SaveAssetIfDirty(terrainLock);
            Debug.Log("[TerrainMicroreliefLock] Batch-approved revision " +
                      terrainLock.ApprovalRevision + " -> " + fingerprint +
                      ". TerrainData regeneration is now required.");
        }

        static InvalidOperationException Refusal(string reason) =>
            new InvalidOperationException(
                "[TerrainMicroreliefLock] " + reason + "\n" +
                "Explicit approval is required through " + ApprovalMenu);

        /// <summary>
        /// One-time repository bootstrap for the already approved terrain. Deliberately
        /// has no MenuItem: future policy changes must use the interactive approval UI.
        /// </summary>
        internal static TerrainMicroreliefLockAsset BootstrapCurrentApprovedTerrain()
        {
            TerrainMicroreliefLockAsset terrainLock = Load();
            if (terrainLock != null)
                throw new InvalidOperationException(
                    "The one-time microrelief bootstrap is permanently closed because " +
                    "the lock asset already exists. Use the explicit approval window.");

            terrainLock = ScriptableObject.CreateInstance<TerrainMicroreliefLockAsset>();
            terrainLock.name = "TerrainMicroreliefLock";
            AssetDatabase.CreateAsset(terrainLock, LockPath);
            string fingerprint = CurrentFingerprint;
            terrainLock.Approve(fingerprint, CurrentPolicy);
            terrainLock.MarkGenerated(fingerprint);
            EditorUtility.SetDirty(terrainLock);
            AssetDatabase.SaveAssetIfDirty(terrainLock);
            return terrainLock;
        }
    }

    /// <summary>
    /// Makes an unapproved policy change visible immediately after script reload, before
    /// somebody reaches a forge or player build. This reports but does not auto-approve.
    /// </summary>
    [InitializeOnLoad]
    internal static class TerrainMicroreliefStartupGuard
    {
        static TerrainMicroreliefStartupGuard()
        {
            EditorApplication.delayCall += Validate;
        }

        static void Validate()
        {
            try { TerrainMicroreliefGuard.RequireApprovedAndGenerated(); }
            catch (Exception e) { Debug.LogError(e.Message); }
        }
    }

    internal sealed class TerrainMicroreliefBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            try { TerrainMicroreliefGuard.RequireApprovedAndGenerated(); }
            catch (Exception e) { throw new BuildFailedException(e.Message); }
        }
    }

    internal sealed class TerrainMicroreliefApprovalWindow : EditorWindow
    {
        const string ApprovalPhrase = TerrainMicroreliefGuard.ApprovalPhrase;
        string typedPhrase = string.Empty;
        Vector2 scroll;

        [MenuItem(TerrainMicroreliefGuard.ApprovalMenu)]
        static void OpenFromMenu()
        {
            if (!EditorUtility.DisplayDialog(
                    "Protected terrain microrelief",
                    "This changes the locked texture-to-heightmap contract used by every " +
                    "future terrain forge and player build. Continue only with the user's " +
                    "explicit approval.",
                    "Review policy change", "Cancel"))
                return;

            var window = GetWindow<TerrainMicroreliefApprovalWindow>(true,
                "Approve Terrain Microrelief", true);
            window.minSize = new Vector2(700f, 520f);
            window.ShowUtility();
        }

        void OnGUI()
        {
            TerrainMicroreliefLockAsset terrainLock = TerrainMicroreliefGuard.Load();
            string current = TerrainMicroreliefGuard.CurrentFingerprint;
            string approved = terrainLock != null
                ? terrainLock.ApprovedFingerprint : "<missing lock>";

            EditorGUILayout.HelpBox(
                "Approval authorizes the current sources, UVs, amplitudes, sampling, " +
                "resolution, cliff policy, and AO contract. It also invalidates the " +
                "generation stamp until TerrainForge completes successfully.",
                MessageType.Warning);
            EditorGUILayout.LabelField("Approved fingerprint", approved);
            EditorGUILayout.LabelField("Proposed fingerprint", current);

            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Height(300f));
            EditorGUILayout.TextArea(TerrainMicroreliefGuard.CurrentPolicy,
                GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Type exactly: " + ApprovalPhrase);
            typedPhrase = EditorGUILayout.TextField(typedPhrase);

            using (new EditorGUI.DisabledScope(
                       !string.Equals(typedPhrase, ApprovalPhrase,
                                      StringComparison.Ordinal)))
            {
                if (GUILayout.Button("Approve Current Microrelief Policy"))
                {
                    if (terrainLock == null)
                    {
                        terrainLock = ScriptableObject.CreateInstance<TerrainMicroreliefLockAsset>();
                        terrainLock.name = "TerrainMicroreliefLock";
                        AssetDatabase.CreateAsset(terrainLock,
                            TerrainMicroreliefGuard.LockPath);
                    }
                    terrainLock.Approve(current, TerrainMicroreliefGuard.CurrentPolicy);
                    EditorUtility.SetDirty(terrainLock);
                    AssetDatabase.SaveAssetIfDirty(terrainLock);
                    Debug.Log("[TerrainMicroreliefLock] User approved revision " +
                              terrainLock.ApprovalRevision + ". Terrain regeneration is required.");
                    Close();
                }
            }
        }
    }
}
