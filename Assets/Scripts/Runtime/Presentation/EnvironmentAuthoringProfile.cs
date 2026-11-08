using System;
using UnityEngine;

namespace Tarsiege
{
    public enum TraversalRouteKind { PrimarySkiLine, HighRisk, ShelteredCombat }

    [Serializable]
    public sealed class TraversalRoute
    {
        public string name;
        public TraversalRouteKind kind;
        [Min(2f)] public float visualWidth = 18f;
        public Vector2[] worldPoints;
    }

    [Serializable]
    public sealed class BiomeZone
    {
        public string name;
        public Vector2 center;
        [Min(10f)] public float radius = 300f;
        [Range(-1f, 1f)] public float vegetationBias;
        [Range(-1f, 1f)] public float exposedSoilBias;
        public Color macroTint = Color.white;
    }

    [CreateAssetMenu(menuName = "Let Gravity Wait/Presentation/Environment Authoring Profile")]
    public sealed class EnvironmentAuthoringProfile : ScriptableObject
    {
        public TraversalRoute[] routes;
        public BiomeZone[] biomeZones;

        public TraversalRoute PrimaryRoute
        {
            get
            {
                if (routes == null) return null;
                foreach (var route in routes)
                    if (route != null && route.kind == TraversalRouteKind.PrimarySkiLine)
                        return route;
                return null;
            }
        }
    }
}
