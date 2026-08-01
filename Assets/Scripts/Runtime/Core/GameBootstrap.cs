using UnityEngine;

namespace Tarsiege
{
    public interface ISpawnHandler
    {
        void SpawnInitialPlayer();
    }

    /// <summary>Scene entry point: cursor lock + initial spawn kick-off.</summary>
    public class GameBootstrap : MonoBehaviour
    {
        void Start()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            var handler = FindFirstObjectByType<MonoBehaviour>() == null ? null : FindSpawnHandler();
            handler?.SpawnInitialPlayer();
        }

        ISpawnHandler FindSpawnHandler()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (mb is ISpawnHandler h) return h;
            return null;
        }
    }
}
