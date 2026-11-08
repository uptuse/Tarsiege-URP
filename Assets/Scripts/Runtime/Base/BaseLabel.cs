using UnityEngine;

namespace Tarsiege
{
    /// <summary>Scene marker naming a base and its owning team (used by SceneForge/HUD).</summary>
    public class BaseLabel : MonoBehaviour
    {
        public Team team = Team.Alpha;
        public string baseName = "Station";
    }
}
