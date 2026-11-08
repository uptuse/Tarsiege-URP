using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class WakeTeaserScenePlayModeTests
    {
        const float Dt = 1f / 60f;
        const int CaptureEvery = 4;
        const int SimulationFrames = 540;

        RenderTexture _target;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            AudioListener.pause = false;
            if (_target != null)
            {
                _target.Release();
                Object.DestroyImmediate(_target);
                _target = null;
            }
            yield return null;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator ShippingTeaserSceneBuildsThirtyTwoRiderAudioPostCut()
        {
            Time.captureDeltaTime = Dt;
            AudioListener.pause = true;
            AsyncOperation load = SceneManager.LoadSceneAsync(
                "WakeTeaserBowl", LoadSceneMode.Single);
            Assert.IsNotNull(load, "WakeTeaserBowl must be enabled in Build Settings.");
            while (!load.isDone) yield return null;
            yield return null;

            WakeTeaserBowlDirector director =
                Object.FindAnyObjectByType<WakeTeaserBowlDirector>();
            Assert.IsNotNull(director, "shipping teaser director missing");
            director.SetManualPlayback(true);
            director.Initialize();
            director.ResetPlayback();
            Assert.IsTrue(director.Initialized);
            Assert.AreEqual(WakeTeaserBowlDirector.IncomingRiderCount,
                director.BotCount);
            Assert.AreEqual(112, director.PhysicalRibbonCount,
                "8 Light x4 + 16 Medium x4 + 8 Heavy x2 physical ribbons required");
            Assert.IsTrue(director.UsesOnlyPhysicalEmitters,
                "teaser Wakes must originate under real JetEmitter transforms");
            Assert.IsNull(GameObject.Find("TeaserBot_00_Strand_0"),
                "legacy arbitrary teaser ribbon clones must not return");
            Assert.IsNotNull(director.ShotCamera);
            Assert.IsNotNull(GameObject.Find("WakeTeaserLocalVolume"),
                "teaser-local post volume missing");

            AudioSource[] audio = Object.FindObjectsByType<AudioSource>(
                FindObjectsInactive.Include);
            int wiredLayers = 0;
            for (int i = 0; i < audio.Length; i++)
                if (audio[i] != null && audio[i].clip != null) wiredLayers++;
            Assert.That(wiredLayers, Is.GreaterThanOrEqualTo(4),
                "wind, rumble, jet and pressure-impact layers must be wired");

            string output = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName,
                "Screenshots", "ApprovedWake", "TeaserBowlProduction");
            string frames = PrepareFrames(output);
            _target = new RenderTexture(1280, 720, 24,
                RenderTextureFormat.ARGB32) { name = "WakeTeaserSceneCapture" };
            Camera camera = director.ShotCamera;
            camera.aspect = 16f / 9f;
            camera.targetTexture = _target;

            int captureIndex = 0;
            bool keyframe = false;
            for (int frame = 0; frame < SimulationFrames; frame++)
            {
                float time = frame * Dt;
                director.EvaluateAt(time);
                if (frame % CaptureEvery == 0)
                {
                    Capture(camera, Path.Combine(frames,
                        "frame_" + captureIndex++.ToString("000") + ".png"));
                    if (!keyframe && time >= 7.2f)
                    {
                        Capture(camera, Path.Combine(output,
                            "wake_teaser_production_keyframe.png"));
                        keyframe = true;
                    }
                }
                if (frame % 30 == 0) yield return null;
            }

            camera.targetTexture = null;
            Assert.AreEqual(SimulationFrames / CaptureEvery,
                Directory.GetFiles(frames, "frame_*.png").Length);
            Assert.IsTrue(keyframe);

            AsyncOperation restore = SceneManager.LoadSceneAsync(
                "TarsiegeSandbox", LoadSceneMode.Single);
            if (restore != null)
                while (!restore.isDone) yield return null;
        }

        static string PrepareFrames(string output)
        {
            Directory.CreateDirectory(output);
            string frames = Path.Combine(output, "frames");
            Directory.CreateDirectory(frames);
            string[] old = Directory.GetFiles(frames, "frame_*.png");
            for (int i = 0; i < old.Length; i++) File.Delete(old[i]);
            return frames;
        }

        void Capture(Camera camera, string path)
        {
            RenderTexture previous = RenderTexture.active;
            camera.Render();
            RenderTexture.active = _target;
            var texture = new Texture2D(
                _target.width, _target.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, _target.width, _target.height),
                0, 0, false);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            RenderTexture.active = previous;
        }
    }
}
