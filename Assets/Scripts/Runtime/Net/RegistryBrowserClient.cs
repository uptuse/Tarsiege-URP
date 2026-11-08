using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Tarsiege.Networking
{
    /// <summary>
    /// The server browser's half of the discovery protocol: one `POST /v1/list` and a
    /// callback. Runtime-side because <c>MultiplayerScreen</c> is, and the asmdef ladder
    /// forbids Runtime → Networking.
    ///
    /// <para>It answers with rows, never with truth. DISCOVERY_PROTOCOL.md §9: nothing in
    /// the registry has dialled the addresses it publishes, so a row is an unverified
    /// claim and the join attempt is the only proof. The UI states that; this class does
    /// not soften it.</para>
    ///
    /// <para>A registry that is down, slow, or lying must never be able to break the
    /// screen it feeds: every failure path returns an error string and an empty list.</para>
    /// </summary>
    public sealed class RegistryBrowserClient : MonoBehaviour
    {
        /// <summary>A registry on the far side of the internet is not worth a hung UI.</summary>
        public const int TimeoutSeconds = 8;

        static RegistryBrowserClient _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _instance = null;

        /// <summary>
        /// The shared pump. A hidden DontDestroyOnLoad object, created on first use, so a
        /// screen that is opened and closed does not leak a coroutine host per visit.
        /// </summary>
        public static RegistryBrowserClient Instance
        {
            get
            {
                if (_instance != null) return _instance;
                var go = new GameObject("RegistryBrowserClient") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<RegistryBrowserClient>();
                return _instance;
            }
        }

        /// <summary>
        /// Fetches one page. <paramref name="onDone"/> always runs exactly once: with rows
        /// and an empty error, or with an empty list and a reason.
        /// </summary>
        public void FetchServers(
            string registryUrl,
            int localProtocolVersion,
            string contentHash,
            Action<List<DiscoveryServerRow>, string> onDone)
        {
            if (onDone == null) return;
            string endpoint = DiscoveryProtocol.Endpoint(registryUrl, DiscoveryProtocol.ListPath);
            if (endpoint.Length == 0)
            {
                onDone(new List<DiscoveryServerRow>(), "No registry address set.");
                return;
            }

            StartCoroutine(FetchRoutine(endpoint, localProtocolVersion, contentHash, onDone));
        }

        IEnumerator FetchRoutine(
            string endpoint,
            int localProtocolVersion,
            string contentHash,
            Action<List<DiscoveryServerRow>, string> onDone)
        {
            string body = DiscoveryProtocol.BuildListQuery(localProtocolVersion, contentHash);

            using (var request = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = TimeoutSeconds;

                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    string text = request.downloadHandler != null ? request.downloadHandler.text : "";
                    string reason = DiscoveryProtocol.TryParseRejection(text, out DiscoveryRejection rejection)
                        ? rejection.reason_code
                        : request.error;
                    onDone(new List<DiscoveryServerRow>(), Describe(reason));
                    yield break;
                }

                if (!DiscoveryProtocol.TryParseList(
                        request.downloadHandler.text, out DiscoveryListResponse response, out string error))
                {
                    onDone(new List<DiscoveryServerRow>(), Describe(error));
                    yield break;
                }

                onDone(response.servers, "");
            }
        }

        /// <summary>
        /// Turns a machine reason into something a player can act on, without inventing
        /// facts: an unrecognised code is shown verbatim rather than smoothed away.
        /// </summary>
        public static string Describe(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return "The registry could not be reached.";
            switch (reason)
            {
                case "DISCOVERY_SCHEMA_UNSUPPORTED":
                    return "This build and that registry speak different discovery versions.";
                case "DISCOVERY_MALFORMED":
                case "DISCOVERY_FIELD_MISSING":
                case "DISCOVERY_FIELD_UNKNOWN":
                case "DISCOVERY_FIELD_OUT_OF_BOUNDS":
                    return "The registry refused the query (" + reason + ").";
                case "DISCOVERY_ENDPOINT_UNKNOWN":
                    return "That address answered, but it is not a Let Gravity Wait registry.";
                default:
                    return reason;
            }
        }
    }
}
