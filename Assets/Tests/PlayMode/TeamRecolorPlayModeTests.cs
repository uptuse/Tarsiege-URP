using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public class TeamRecolorPlayModeTests
    {
        [UnityTest]
        public IEnumerator VehicleTeamAssignedAfterAwake_RecoloursOnTheNextFrame()
        {
            GameObject prefab = Resources.Load<GameObject>(
                "Prefabs/Vehicles/Vehicle_Shrike");
            Assert.IsNotNull(prefab);
            GameObject vehicle = Object.Instantiate(prefab);
            try
            {
                yield return null;
                Health health = vehicle.GetComponent<Health>();
                Assert.IsNotNull(health);
                health.team = Team.Beta;
                yield return null;

                int primaryId = Shader.PropertyToID("_TeamPrimary");
                Renderer hull = vehicle.GetComponentsInChildren<Renderer>(true)
                    .First(r => r.sharedMaterials.Any(m =>
                        m != null && m.HasProperty(primaryId)));
                int slot = System.Array.FindIndex(hull.sharedMaterials,
                    m => m != null && m.HasProperty(primaryId));
                var block = new MaterialPropertyBlock();
                hull.GetPropertyBlock(block, slot);
                Assert.Less(Vector4.Distance(TeamUtil.BodyPaintColor(Team.Beta),
                    block.GetColor(primaryId)), .002f);
            }
            finally
            {
                Object.Destroy(vehicle);
            }
        }
    }
}
