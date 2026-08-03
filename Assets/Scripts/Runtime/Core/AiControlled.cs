using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Marker: this avatar is driven by AI, not by a human. Added by
    /// <c>OfflineBotDirector</c> in the same pass that strips the human-facing
    /// organs (input relay, cameras, viewmodel) off a spawned player prefab.
    ///
    /// Stateless by design — it carries no field, so it needs no
    /// <c>IComponentStateAdapter</c> and never enters a snapshot. It exists so
    /// damage-time rules (see <see cref="FriendlyFire"/>) can tell a bot's shot
    /// from a player's without reaching into the bot director's roster, which
    /// only exists in the offline sandbox.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AiControlled : MonoBehaviour
    {
    }
}
