using System;
using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public static class SimQueryValidation
    {
        public static void ValidateFiniteNonNegative(float value, string parameterName)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                throw new ArgumentOutOfRangeException(parameterName, "Value must be finite and non-negative.");
        }

        public static void ValidateVector(in SimVec3 value, string parameterName)
        {
            if (float.IsNaN(value.X) || float.IsInfinity(value.X) ||
                float.IsNaN(value.Y) || float.IsInfinity(value.Y) ||
                float.IsNaN(value.Z) || float.IsInfinity(value.Z))
                throw new ArgumentOutOfRangeException(parameterName, "Vector must be finite.");
        }

        public static void ValidateDirection(in SimVec3 value, string parameterName)
        {
            ValidateVector(value, parameterName);
            double lengthSquared = (double)value.X * value.X + (double)value.Y * value.Y + (double)value.Z * value.Z;
            if (lengthSquared <= 0d) throw new ArgumentOutOfRangeException(parameterName, "Direction must be non-zero.");
        }
    }

    public static class SimQueryOrdering
    {
        public static uint QuantizeDistance(float distanceMetres, ushort distanceQuantumMillimetres)
        {
            SimQueryValidation.ValidateFiniteNonNegative(distanceMetres, nameof(distanceMetres));
            if (distanceQuantumMillimetres == 0) throw new ArgumentOutOfRangeException(nameof(distanceQuantumMillimetres));
            double bucket = Math.Floor((double)distanceMetres * 1000d / distanceQuantumMillimetres);
            if (bucket > uint.MaxValue) throw new ArgumentOutOfRangeException(nameof(distanceMetres));
            return (uint)bucket;
        }

        public static SimQueryResult OrderAndCopy(SimQueryHit[] candidates, int candidateCount, SimQueryHit[] results, ushort resultLimit)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            if (results == null) throw new ArgumentNullException(nameof(results));
            if (candidateCount < 0 || candidateCount > candidates.Length) throw new ArgumentOutOfRangeException(nameof(candidateCount));
            if (resultLimit == 0) throw new ArgumentOutOfRangeException(nameof(resultLimit));
            Array.Clear(results, 0, results.Length);
            Array.Sort(candidates, 0, candidateCount, Comparer.Instance);
            int capacity = Math.Min(results.Length, resultLimit);
            int count = Math.Min(candidateCount, capacity);
            if (count > 0) Array.Copy(candidates, 0, results, 0, count);
            return new SimQueryResult(count, candidateCount > capacity);
        }

        sealed class Comparer : IComparer<SimQueryHit>
        {
            internal static readonly Comparer Instance = new Comparer();
            public int Compare(SimQueryHit left, SimQueryHit right)
            {
                int compared = left.QuantizedDistance.CompareTo(right.QuantizedDistance);
                return compared != 0 ? compared : left.ColliderId.CompareTo(right.ColliderId);
            }
        }
    }
}