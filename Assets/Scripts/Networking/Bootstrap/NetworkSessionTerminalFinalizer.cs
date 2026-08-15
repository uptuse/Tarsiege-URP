using System;
using Unity.Netcode;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Enabled process-local owner for a controller that is itself disabled or destroyed
    /// while NGO's deferred shutdown is still draining. It never releases content early:
    /// the supplied terminal action runs only after NGO is fully inert.
    /// </summary>
    [DisallowMultipleComponent]
    internal sealed class NetworkSessionTerminalFinalizer : MonoBehaviour
    {
        NetworkManager _manager;
        Action _completion;
        bool _completed;

        internal static void Schedule(NetworkManager manager, Action completion)
        {
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));

            if (manager == null || (!manager.IsListening && !manager.ShutdownInProgress))
            {
                completion();
                return;
            }

            var owner = new GameObject("NetworkSessionTerminalFinalizer");
            DontDestroyOnLoad(owner);
            var finalizer = owner.AddComponent<NetworkSessionTerminalFinalizer>();
            finalizer._manager = manager;
            finalizer._completion = completion;
        }

        void Update()
        {
            if (_manager != null &&
                (_manager.IsListening || _manager.ShutdownInProgress))
                return;

            Complete();
        }

        void Complete()
        {
            if (_completed)
                return;

            _completed = true;
            Action completion = _completion;
            _completion = null;
            _manager = null;
            try
            {
                completion();
            }
            finally
            {
                Destroy(gameObject);
            }
        }
    }
}
