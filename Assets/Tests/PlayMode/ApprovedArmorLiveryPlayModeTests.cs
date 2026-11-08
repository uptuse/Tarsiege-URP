using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class ApprovedArmorLiveryPlayModeTests
    {
        [UnityTest]
        public IEnumerator SelectedMediumLiveries_ApplyAtRuntimeAndKeepKiteNeckShort()
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.That(prefab, Is.Not.Null);
            GameObject player = Object.Instantiate(prefab);
            try
            {
                GroundProbe probe = player.GetComponent<GroundProbe>();
                if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
                yield return null;
                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController controller =
                    player.GetComponent<ArmorVisualController>();
                Assert.That(avatar, Is.Not.Null);
                Assert.That(controller, Is.Not.Null);

                int baseMapId = Shader.PropertyToID("_BaseMap");
                int baseColorId = Shader.PropertyToID("_BaseColor");
                int emissionColorId = Shader.PropertyToID("_EmissionColor");
                int primaryId = Shader.PropertyToID("_Primary");
                int patternId = Shader.PropertyToID("_Pattern");
                int markingId = Shader.PropertyToID("_Marking");
                var block = new MaterialPropertyBlock();
                Color galePrimary = Color.clear;
                Color forgePrimary = Color.clear;
                float galePattern = -1f;
                float forgePattern = -1f;
                float galeMarking = -1f;
                float forgeMarking = -1f;

                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                {
                    avatar.team = team;
                    controller.ApplyTeamPaint();
                    yield return null;

                    int roamerSlots = 0;
                    int kiteSlots = 0;
                    int helmetAtlasSlots = 0;
                    int smokedVisorSlots = 0;
                    int breakerSlots = 0;
                    foreach (Renderer renderer in
                             player.GetComponentsInChildren<Renderer>(true))
                    {
                        for (int index = 0;
                             index < renderer.sharedMaterials.Length; index++)
                        {
                            Material material = renderer.sharedMaterials[index];
                            if (material == null) continue;
                            block.Clear();
                            renderer.GetPropertyBlock(block, index);
                            if (material.shader.name ==
                                "Tarsiege/Character/MediumLivery")
                            {
                                if (renderer.name.Contains("ChestPlate"))
                                {
                                    Color value = block.GetColor(primaryId);
                                    if (team == Team.Alpha)
                                    {
                                        galePrimary = value;
                                        galePattern = block.GetFloat(patternId);
                                        galeMarking = block.GetFloat(markingId);
                                    }
                                    else
                                    {
                                        forgePrimary = value;
                                        forgePattern = block.GetFloat(patternId);
                                        forgeMarking = block.GetFloat(markingId);
                                    }
                                }
                                roamerSlots++;
                            }
                            else if (material.name.StartsWith("M_Kite_Light_"))
                            {
                                Texture texture = block.GetTexture(baseMapId);
                                if (texture != null && texture.name.Contains(
                                        team == Team.Alpha ? "Gale" : "Forge"))
                                    kiteSlots++;
                                if (material.name.Contains("Helmet_Crown"))
                                {
                                    Color tint = block.GetColor(baseColorId);
                                    Assert.That(tint.r, Is.EqualTo(1f)
                                        .Within(.002f));
                                    Assert.That(tint.g, Is.EqualTo(1f)
                                        .Within(.002f));
                                    Assert.That(tint.b, Is.EqualTo(1f)
                                        .Within(.002f));
                                    helmetAtlasSlots++;
                                }
                                if (material.name.Contains("Helmet_Visor"))
                                {
                                    Assert.That(block.GetColor(emissionColorId)
                                        .maxColorComponent, Is.EqualTo(0f)
                                        .Within(.002f));
                                    smokedVisorSlots++;
                                }
                            }
                            else if (material.name.StartsWith("M_Breaker_Heavy_"))
                            {
                                Texture texture = block.GetTexture(baseMapId);
                                if (texture != null && texture.name.Contains(
                                        team == Team.Alpha ? "Gale" : "Forge"))
                                    breakerSlots++;
                            }
                        }
                    }
                    Assert.That(roamerSlots, Is.GreaterThan(0), team.ToString());
                    Assert.That(kiteSlots, Is.GreaterThan(0), team.ToString());
                    Assert.That(helmetAtlasSlots, Is.GreaterThan(0),
                        team.ToString());
                    Assert.That(smokedVisorSlots, Is.GreaterThan(0),
                        team.ToString());
                    Assert.That(breakerSlots, Is.GreaterThan(0), team.ToString());
                }

                Assert.That(galePrimary.r, Is.EqualTo(.67f).Within(.002f));
                Assert.That(galePrimary.g, Is.EqualTo(.63f).Within(.002f));
                Assert.That(galePrimary.b, Is.EqualTo(.54f).Within(.002f));
                Assert.That(galePattern, Is.EqualTo(18f));
                Assert.That(galeMarking, Is.EqualTo(5f));
                Assert.That(forgePrimary.r, Is.EqualTo(.083f).Within(.002f));
                Assert.That(forgePrimary.g, Is.EqualTo(.090f).Within(.002f));
                Assert.That(forgePrimary.b, Is.EqualTo(.098f).Within(.002f));
                Assert.That(forgePattern, Is.EqualTo(19f));
                Assert.That(forgeMarking, Is.EqualTo(4f));
                Transform neck = null;
                foreach (Transform transform in
                         player.GetComponentsInChildren<Transform>(true))
                    if (transform.name == "neck.x" &&
                        Mathf.Abs(transform.localScale.y - .35f) < .002f)
                    {
                        neck = transform;
                        break;
                    }
                Assert.That(neck, Is.Not.Null,
                    "compressed Kite neck did not survive runtime animation setup");
            }
            finally
            {
                Object.Destroy(player);
            }
        }

[UnityTest]
        public IEnumerator MediumHeadPbr_SwapsFactionTextureSetAtRuntime()
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.That(prefab, Is.Not.Null);
            GameObject player = Object.Instantiate(prefab);
            try
            {
                GroundProbe probe = player.GetComponent<GroundProbe>();
                if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
                yield return null;

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController controller =
                    player.GetComponent<ArmorVisualController>();
                int baseColorId = Shader.PropertyToID("_BaseColor");
                int baseMapId = Shader.PropertyToID("_BaseMap");
                int bumpMapId = Shader.PropertyToID("_BumpMap");
                int metallicMapId = Shader.PropertyToID("_MetallicGlossMap");
                int occlusionMapId = Shader.PropertyToID("_OcclusionMap");
                int emissionMapId = Shader.PropertyToID("_EmissionMap");
                int emissionColorId = Shader.PropertyToID("_EmissionColor");
                int metallicId = Shader.PropertyToID("_Metallic");
                int smoothnessId = Shader.PropertyToID("_Smoothness");
                var block = new MaterialPropertyBlock();

                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                {
                    avatar.team = team;
                    controller.ApplyTeamPaint();
                    yield return null;
                    string faction = team == Team.Alpha ? "Gale" : "Forge";
                    int headSlots = 0;

                    foreach (Renderer renderer in
                             player.GetComponentsInChildren<Renderer>(true))
                    {
                        for (int index = 0;
                             index < renderer.sharedMaterials.Length; index++)
                        {
                            Material material = renderer.sharedMaterials[index];
                            if (material == null ||
                                material.name != "M_Roamer_Medium_Head") continue;
                            block.Clear();
                            renderer.GetPropertyBlock(block, index);
                            Assert.That(block.GetTexture(baseMapId).name,
                                Does.Contain(faction), renderer.name);
                            Assert.That(block.GetTexture(metallicMapId).name,
                                Does.Contain(faction), renderer.name);
                            Assert.That(block.GetTexture(emissionMapId).name,
                                Does.Contain(faction), renderer.name);
                            Assert.That(block.GetTexture(bumpMapId).name,
                                Is.EqualTo("T_Roamer_Medium_Head_NormalGL"),
                                renderer.name);
                            Assert.That(block.GetTexture(occlusionMapId).name,
                                Is.EqualTo("T_Roamer_Medium_Head_AO"),
                                renderer.name);
                            Color baseColor = block.GetColor(baseColorId);
                            Color emissionColor = block.GetColor(emissionColorId);
                            Assert.That(baseColor.r, Is.EqualTo(1f).Within(.001f));
                            Assert.That(baseColor.g, Is.EqualTo(1f).Within(.001f));
                            Assert.That(baseColor.b, Is.EqualTo(1f).Within(.001f));
                            Assert.That(emissionColor.r, Is.EqualTo(1f).Within(.001f));
                            Assert.That(emissionColor.g, Is.EqualTo(1f).Within(.001f));
                            Assert.That(emissionColor.b, Is.EqualTo(1f).Within(.001f));
                            Assert.That(block.GetFloat(metallicId),
                                Is.EqualTo(1f).Within(.001f));
                            Assert.That(block.GetFloat(smoothnessId),
                                Is.EqualTo(1f).Within(.001f));
                            headSlots++;
                        }
                    }
                    Assert.That(headSlots, Is.GreaterThan(0), team.ToString());
                }
            }
            finally
            {
                Object.Destroy(player);
            }
        }

    }
}
