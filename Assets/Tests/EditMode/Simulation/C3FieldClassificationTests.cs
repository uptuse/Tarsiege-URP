using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    public sealed class C3FieldClassificationTests
    {
        [Test]
        public void EveryFieldInTheRegistryIsClassified()
        {
            Type[] types =
            {
                typeof(PlayerMotor),
                typeof(GroundProbe),
                typeof(EnergyPool),
                typeof(Health),
                typeof(WeaponController),
                typeof(AmmoInventory),
                typeof(PackController)
            };

            var missing = new List<string>();
            const BindingFlags Flags =
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly;

            for (int t = 0; t < types.Length; t++)
            {
                FieldInfo[] fields = types[t].GetFields(Flags);
                for (int f = 0; f < fields.Length; f++)
                {
                    FieldInfo field = fields[f];
                    if (field.IsStatic || field.IsLiteral) continue;
                    if (field.GetCustomAttribute<SimFieldAttribute>() == null)
                        missing.Add(types[t].Name + "." + field.Name);
                }
            }

            Assert.That(
                missing,
                Is.Empty,
                "Unclassified avatar fields: " +
                string.Join(", ", missing));
        }
    }
}
