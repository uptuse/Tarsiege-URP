// PLANTED VIOLATION (A2-001). A helper that reaches for the engine clock instead of
// the tick's dt. §C4: simulation never directly reads Time.
using UnityEngine;

namespace Tarsiege.Simulation
{
    public static class MovementSmoothing
    {
        public static float Blend(float from, float to) =>
            from + (to - from) * Time.deltaTime;
    }
}
