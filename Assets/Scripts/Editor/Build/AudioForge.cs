using System;
using System.IO;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Offline procedural sound synthesis: 44.1 kHz 16-bit mono WAVs into
    /// Assets/Audio/Generated/. Loops are made seamless by tail-into-head crossfade.
    /// Deterministic (fixed seeds).
    /// </summary>
    internal static class AudioForge
    {
        const int SR = 44100;
        const string Dir = "Assets/Audio/Generated/";

        internal static void Run()
        {
            Save("wind_loop", WindLoop());
            Save("jet_loop", JetLoop());
            Save("disc_fire", DiscFire());
            Save("chaingun_shot", ChaingunShot());
            Save("plasma_fire", PlasmaFire());
            Save("blaster_fire", BlasterFire());
            Save("laser_fire", LaserFire());
            Save("mortar_fire", MortarFire());
            Save("explosion_small", Explosion(1.2f, 0.8f));
            Save("explosion_medium", Explosion(2.0f, 1.0f));
            Save("explosion_large", Explosion(3.0f, 1.25f));
            Save("missile_loop", MissileLoop());
            Save("lock_tone", LockTone());
            Save("lock_warn", LockWarn());
            Save("ui_click", UiClick());
            Save("ui_confirm", UiConfirm());
            Save("repair_loop", RepairLoop());
            Save("elf_loop", ElfLoop());
            Save("turret_fire", TurretFire());
            Save("generator_hum_loop", GeneratorHum());
            Save("vehicle_engine_loop", VehicleEngine());
            Save("thunder_distant", ThunderDistant());
            Save("alarm_klaxon", AlarmKlaxon());
            Save("drone_hum", DroneHum());
            Save("meteor_rumble", MeteorRumble());
            Save("ping_blip", PingBlip());
            Save("xp_chime", XpChime());
        }

        // =================================================================== sounds

        static float[] WindLoop()
        {
            int n = 60 * SR;
            float[] pink = PinkNoise(n, 11);
            var bp1 = new Biquad();
            var bp2 = new Biquad();
            var whistle = new Biquad();
            var outBuf = new float[n];
            for (int i = 0; i < n; i++)
            {
                if ((i & 255) == 0) // recompute swept filters every 256 samples
                {
                    float t = i / (float)SR;
                    bp1.Bandpass(250f * (1f + 0.4f * Mathf.Sin(2f * Mathf.PI * 0.050f * t)), 1.2f);
                    bp2.Bandpass(600f * (1f + 0.3f * Mathf.Sin(2f * Mathf.PI * 0.073f * t)), 2.0f);
                    whistle.Bandpass(850f * (1f + 0.15f * Mathf.Sin(2f * Mathf.PI * 0.031f * t)), 12f);
                }
                float x = pink[i];
                outBuf[i] = 0.75f * bp1.Process(x) + 0.45f * bp2.Process(x) + 0.9f * whistle.Process(x);
            }
            outBuf = CrossfadeLoop(outBuf, 2f);
            Normalize(outBuf, 0.55f);
            return outBuf;
        }

        static float[] JetLoop()
        {
            int n = 4 * SR;
            float[] brown = BrownNoise(n, 23);
            var buf = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                phase += 90f / SR;
                if (phase >= 1f) phase -= 1f;
                float saw = 2f * phase - 1f;
                buf[i] = 0.65f * brown[i] + 0.30f * saw;
            }
            var bp = new Biquad();
            bp.Bandpass(420f, 0.7f);
            for (int i = 0; i < n; i++)
                buf[i] = 0.5f * buf[i] + 0.6f * bp.Process(buf[i]);
            buf = CrossfadeLoop(buf, 0.5f);
            Normalize(buf, 0.6f);
            return buf;
        }

        static float[] DiscFire()
        {
            int n = (int)(1.2f * SR);
            var buf = new float[n];
            var rng = new System.Random(31);
            var bp = new Biquad();
            bp.Bandpass(3000f, 0.8f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                // chirp 200 -> 40 Hz over 80 ms
                float f = Mathf.Lerp(200f, 40f, Mathf.Clamp01(t / 0.08f));
                ph += 2.0 * Math.PI * f / SR;
                float chirp = (float)Math.Sin(ph) * Mathf.Exp(-t * 14f);
                float noise = t < 0.03f ? bp.Process((float)(rng.NextDouble() * 2 - 1)) * (1f - t / 0.03f) : 0f;
                buf[i] = SoftClip(1.7f * (chirp + 0.8f * noise));
            }
            buf = Reverb(buf, 0.35f, 0.80f);
            Normalize(buf, 0.85f);
            return buf;
        }

        static float[] ChaingunShot()
        {
            int n = (int)(0.16f * SR);
            var buf = new float[n];
            var rng = new System.Random(37);
            var bp = new Biquad();
            bp.Bandpass(2500f, 0.8f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float noise = t < 0.03f
                    ? bp.Process((float)(rng.NextDouble() * 2 - 1)) * Mathf.Exp(-t * 90f)
                    : 0f;
                ph += 2.0 * Math.PI * 120.0 / SR;
                float thump = (float)Math.Sin(ph) * Mathf.Exp(-t * 30f);
                buf[i] = SoftClip(2.2f * (noise + 0.9f * thump));
            }
            Normalize(buf, 0.85f);
            return buf;
        }

        static float[] PlasmaFire()
        {
            int n = (int)(0.30f * SR);
            var buf = new float[n];
            double phC = 0, phM = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float u = t / 0.30f;
                float modF = Mathf.Lerp(600f, 80f, u);
                phM += 2.0 * Math.PI * modF / SR;
                float index = 4f * (1f - u);
                float baseF = Mathf.Lerp(300f, 120f, u); // down-chirp
                phC += 2.0 * Math.PI * (220.0 + baseF) / SR;
                float s = (float)Math.Sin(phC + index * Math.Sin(phM));
                buf[i] = s * Mathf.Exp(-t * 8f) * Mathf.Min(1f, t * 400f);
            }
            Normalize(buf, 0.8f);
            return buf;
        }

        static float[] BlasterFire()
        {
            int n = (int)(0.12f * SR);
            var buf = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(900f, 300f, t / 0.12f);
                ph += 2.0 * Math.PI * f / SR;
                float square = (float)Math.Tanh(3.0 * Math.Sin(ph)); // square-ish
                buf[i] = square * Mathf.Exp(-t * 18f) * Mathf.Min(1f, t * 800f);
            }
            Normalize(buf, 0.75f);
            return buf;
        }

        static float[] LaserFire()
        {
            int n = (int)(0.20f * SR);
            var buf = new float[n];
            double phC = 0, phM = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float u = t / 0.20f;
                float carrier = 1800f * Mathf.Exp(-u * 1.5f) + 400f;
                phC += 2.0 * Math.PI * carrier / SR;
                phM += 2.0 * Math.PI * 2200.0 / SR;
                float s = (float)Math.Sin(phC + 2.0 * (1f - u) * Math.Sin(phM));
                buf[i] = s * Mathf.Exp(-t * 12f) * Mathf.Min(1f, t * 900f);
            }
            Normalize(buf, 0.75f);
            return buf;
        }

        static float[] MortarFire()
        {
            int n = (int)(1.5f * SR);
            var buf = new float[n];
            float[] brown = BrownNoise(n, 41);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(60f, 30f, Mathf.Clamp01(t / 0.4f));
                ph += 2.0 * Math.PI * f / SR;
                float thump = (float)Math.Sin(ph) * Mathf.Exp(-t * 5f);
                float rumble = brown[i] * Mathf.Exp(-t * 3f) * 0.5f;
                buf[i] = SoftClip(1.8f * (thump + rumble));
            }
            buf = Reverb(buf, 0.4f, 0.83f);
            Normalize(buf, 0.9f);
            return buf;
        }

        static float[] Explosion(float duration, float weight)
        {
            int n = (int)(duration * SR);
            var buf = new float[n];
            var rng = new System.Random(53 + (int)(duration * 10));
            float[] brown = BrownNoise(n, 57 + (int)(duration * 10));
            var crack = new Biquad();
            crack.Bandpass(3000f, 0.7f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                // sub drop 80 -> 25 Hz
                float f = Mathf.Lerp(80f, 25f, Mathf.Clamp01(t / (0.5f * duration)));
                ph += 2.0 * Math.PI * f / SR;
                float sub = (float)Math.Sin(ph) * Mathf.Exp(-t * (4f / weight));
                float crackS = t < 0.12f
                    ? crack.Process((float)(rng.NextDouble() * 2 - 1)) * Mathf.Exp(-t * 40f)
                    : 0f;
                float rumble = brown[i] * Mathf.Exp(-t * (1.6f / weight)) * 0.7f;
                buf[i] = SoftClip(2.0f * weight * (sub + 0.8f * crackS + rumble));
            }
            buf = Reverb(buf, 0.35f, 0.84f);
            Normalize(buf, 0.92f);
            return buf;
        }

        static float[] MissileLoop()
        {
            int n = 2 * SR;
            var buf = new float[n];
            var rng = new System.Random(61);
            var bp = new Biquad();
            bp.Bandpass(2000f, 1.0f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float lfo = 1f + 0.15f * Mathf.Sin(2f * Mathf.PI * 8f * t);
                buf[i] = bp.Process((float)(rng.NextDouble() * 2 - 1)) * lfo;
            }
            buf = CrossfadeLoop(buf, 0.3f);
            Normalize(buf, 0.5f);
            return buf;
        }

        static float[] LockTone() => Beep(880f, 0.12f);

        static float[] LockWarn()
        {
            int n = (int)(0.4f * SR);
            var buf = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                int seg = (int)(t / 0.1f);
                float f = (seg % 2 == 0) ? 660f : 440f;
                ph += 2.0 * Math.PI * f / SR;
                float segT = t - seg * 0.1f;
                float env = Mathf.Min(1f, segT * 600f) * Mathf.Min(1f, (0.1f - segT) * 600f);
                buf[i] = (float)Math.Sin(ph) * env;
            }
            Normalize(buf, 0.6f);
            return buf;
        }

        static float[] UiClick()
        {
            int n = (int)(0.045f * SR);
            var buf = new float[n];
            var rng = new System.Random(71);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                ph += 2.0 * Math.PI * 1200.0 / SR;
                float blip = (float)Math.Sin(ph) * Mathf.Exp(-t * 120f);
                float tick = t < 0.005f ? (float)(rng.NextDouble() * 2 - 1) * (1f - t / 0.005f) * 0.4f : 0f;
                buf[i] = blip + tick;
            }
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] UiConfirm()
        {
            int n = (int)(0.16f * SR);
            var buf = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = t < 0.07f ? 660f : 880f;
                ph += 2.0 * Math.PI * f / SR;
                float segT = t < 0.07f ? t : t - 0.07f;
                float env = Mathf.Min(1f, segT * 800f) * Mathf.Exp(-segT * 25f);
                buf[i] = (float)Math.Sin(ph) * env;
            }
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] RepairLoop()
        {
            int n = 2 * SR;
            var buf = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float trem = 1f + 0.2f * Mathf.Sin(2f * Mathf.PI * 6f * t);
                buf[i] = (Mathf.Sin(2f * Mathf.PI * 220f * t) +
                          0.30f * Mathf.Sin(2f * Mathf.PI * 660f * t)) * trem;
            }
            buf = CrossfadeLoop(buf, 0.2f);
            Normalize(buf, 0.4f);
            return buf;
        }

        static float[] ElfLoop()
        {
            int n = 1 * SR;
            var buf = new float[n];
            var rng = new System.Random(83);
            var bp = new Biquad();
            bp.Bandpass(1800f, 0.7f);
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                // crackle: sparse random impulses
                float imp = rng.NextDouble() < 60.0 / SR ? (float)(rng.NextDouble() * 2 - 1) * 3f : 0f;
                float crackle = bp.Process(imp);
                phase += 110f / SR;
                if (phase >= 1f) phase -= 1f;
                float buzz = (2f * phase - 1f) * 0.25f;
                buf[i] = crackle + buzz;
            }
            buf = CrossfadeLoop(buf, 0.1f);
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] TurretFire()
        {
            int n = (int)(0.25f * SR);
            var buf = new float[n];
            var rng = new System.Random(89);
            var bp = new Biquad();
            bp.Bandpass(2200f, 0.9f);
            double ph = 0, phT = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(700f, 250f, Mathf.Clamp01(t / 0.15f));
                ph += 2.0 * Math.PI * f / SR;
                phT += 2.0 * Math.PI * 90.0 / SR;
                float zap = (float)Math.Tanh(2.5 * Math.Sin(ph)) * Mathf.Exp(-t * 16f);
                float thump = (float)Math.Sin(phT) * Mathf.Exp(-t * 22f);
                float noise = t < 0.02f ? bp.Process((float)(rng.NextDouble() * 2 - 1)) * (1f - t / 0.02f) : 0f;
                buf[i] = SoftClip(1.6f * (zap + 0.8f * thump + 0.5f * noise));
            }
            Normalize(buf, 0.8f);
            return buf;
        }

        static float[] GeneratorHum()
        {
            int n = 3 * SR;
            var buf = new float[n];
            var rng = new System.Random(97);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float wob = 1f + 0.1f * Mathf.Sin(2f * Mathf.PI * 0.5f * t);
                float s = Mathf.Sin(2f * Mathf.PI * 55f * t) +
                          0.5f * Mathf.Sin(2f * Mathf.PI * 110f * t) +
                          0.25f * Mathf.Sin(2f * Mathf.PI * 165f * t);
                buf[i] = s * wob + 0.02f * (float)(rng.NextDouble() * 2 - 1);
            }
            buf = CrossfadeLoop(buf, 0.4f);
            Normalize(buf, 0.45f);
            return buf;
        }

        static float[] VehicleEngine()
        {
            int n = 3 * SR;
            var buf = new float[n];
            var rng = new System.Random(101);
            var bp = new Biquad();
            bp.Bandpass(300f, 0.8f);
            float p1 = 0f, p2 = 0f;
            for (int i = 0; i < n; i++)
            {
                p1 += 100f / SR; if (p1 >= 1f) p1 -= 1f;
                p2 += 101.5f / SR; if (p2 >= 1f) p2 -= 1f;
                float saw = (2f * p1 - 1f) * 0.5f + (2f * p2 - 1f) * 0.5f;
                float noise = bp.Process((float)(rng.NextDouble() * 2 - 1)) * 0.4f;
                buf[i] = saw + noise;
            }
            buf = CrossfadeLoop(buf, 0.4f);
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] ThunderDistant()
        {
            // Far-off rolling thunder: slow-attack brown rumble with two secondary
            // crack-rolls, everything lowpassed hard (distance kills the highs).
            int n = (int)(4.5f * SR);
            var buf = new float[n];
            float[] brown = BrownNoise(n, 103);
            var rng = new System.Random(107);
            var lp = new Biquad();
            lp.Lowpass(240f, 0.7f);
            var crack = new Biquad();
            crack.Bandpass(500f, 1.2f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float attack = Mathf.Min(1f, t / 0.35f);
                float body = brown[i] * attack * Mathf.Exp(-t * 1.1f);
                // secondary rolls at ~1.4 s and ~2.6 s
                float roll = 0f;
                float t1 = t - 1.4f, t2 = t - 2.6f;
                if (t1 > 0f) roll += brown[(i * 7) % n] * Mathf.Min(1f, t1 / 0.2f) * Mathf.Exp(-t1 * 2.2f) * 0.6f;
                if (t2 > 0f) roll += brown[(i * 13) % n] * Mathf.Min(1f, t2 / 0.25f) * Mathf.Exp(-t2 * 2.6f) * 0.4f;
                float crackle = t < 0.5f
                    ? crack.Process((float)(rng.NextDouble() * 2 - 1)) * attack * Mathf.Exp(-t * 5f) * 0.3f
                    : 0f;
                buf[i] = lp.Process(SoftClip(1.6f * (body + roll + crackle)));
            }
            buf = Reverb(buf, 0.45f, 0.86f);
            Normalize(buf, 0.85f);
            return buf;
        }

        static float[] AlarmKlaxon()
        {
            // Base-alarm two-tone klaxon: hard square-ish alternation 520/390 Hz,
            // 0.55 s per tone, seamless 2.2 s loop.
            int n = (int)(2.2f * SR);
            var buf = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                int seg = (int)(t / 0.55f);
                float f = (seg % 2 == 0) ? 520f : 390f;
                ph += 2.0 * Math.PI * f / SR;
                float segT = t - seg * 0.55f;
                float env = Mathf.Min(1f, segT * 200f) * Mathf.Min(1f, (0.55f - segT) * 200f);
                float tone = (float)Math.Tanh(2.5 * Math.Sin(ph));
                // sub-octave weight so it carries outdoors
                float sub = 0.35f * Mathf.Sin((float)(ph * 0.5));
                buf[i] = (tone + sub) * env;
            }
            buf = CrossfadeLoop(buf, 0.05f);
            Normalize(buf, 0.7f);
            return buf;
        }

        static float[] DroneHum()
        {
            // Companion-drone rotor hum: detuned saw pair + soft bandpassed air,
            // gentle 9 Hz throb. 2 s seamless loop.
            int n = 2 * SR;
            var buf = new float[n];
            var rng = new System.Random(109);
            var bp = new Biquad();
            bp.Bandpass(900f, 1.5f);
            float p1 = 0f, p2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                p1 += 180f / SR; if (p1 >= 1f) p1 -= 1f;
                p2 += 183.5f / SR; if (p2 >= 1f) p2 -= 1f;
                float saw = (2f * p1 - 1f) * 0.5f + (2f * p2 - 1f) * 0.5f;
                float air = bp.Process((float)(rng.NextDouble() * 2 - 1)) * 0.25f;
                float throb = 1f + 0.18f * Mathf.Sin(2f * Mathf.PI * 9f * t);
                buf[i] = (saw * 0.6f + air) * throb;
            }
            buf = CrossfadeLoop(buf, 0.3f);
            Normalize(buf, 0.45f);
            return buf;
        }

        static float[] MeteorRumble()
        {
            // Meteor-shower ambience: deep rumble bed + a slow airy whoosh sweeping
            // down (2400 -> 300 Hz), long tail. 6 s, loopable.
            int n = 6 * SR;
            var buf = new float[n];
            float[] brown = BrownNoise(n, 113);
            float[] pink = PinkNoise(n, 127);
            var whoosh = new Biquad();
            var lp = new Biquad();
            lp.Lowpass(160f, 0.7f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                if ((i & 255) == 0)
                {
                    float sweep01 = Mathf.PingPong(t / 3f, 1f); // down and back over the loop
                    whoosh.Bandpass(Mathf.Lerp(2400f, 300f, sweep01), 1.8f);
                }
                float bed = lp.Process(brown[i]) * 1.2f;
                float air = whoosh.Process(pink[i]) * 0.5f;
                buf[i] = SoftClip(bed + air);
            }
            buf = CrossfadeLoop(buf, 1.0f);
            Normalize(buf, 0.6f);
            return buf;
        }

        static float[] PingBlip()
        {
            // Contextual-ping marker: tight two-note blip (988 -> 1319 Hz).
            int n = (int)(0.15f * SR);
            var buf = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = t < 0.06f ? 988f : 1319f;
                ph += 2.0 * Math.PI * f / SR;
                float segT = t < 0.06f ? t : t - 0.06f;
                float env = Mathf.Min(1f, segT * 1200f) * Mathf.Exp(-segT * 45f);
                buf[i] = (float)Math.Sin(ph) * env;
            }
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] XpChime()
        {
            // Progression toast: ascending major arpeggio (C6 E6 G6) with soft
            // bell partials.
            int n = (int)(0.55f * SR);
            var buf = new float[n];
            float[] notes = { 1046.5f, 1318.5f, 1568.0f };
            for (int k = 0; k < notes.Length; k++)
            {
                float start = k * 0.11f;
                double ph = 0, ph2 = 0;
                for (int i = (int)(start * SR); i < n; i++)
                {
                    float t = i / (float)SR - start;
                    ph += 2.0 * Math.PI * notes[k] / SR;
                    ph2 += 2.0 * Math.PI * notes[k] * 2.76 / SR; // inharmonic bell partial
                    float env = Mathf.Min(1f, t * 900f) * Mathf.Exp(-t * 9f);
                    buf[i] += ((float)Math.Sin(ph) + 0.25f * (float)Math.Sin(ph2)) * env * 0.6f;
                }
            }
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] Beep(float freq, float duration)
        {
            int n = (int)(duration * SR);
            var buf = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float env = Mathf.Min(1f, t * 600f) * Mathf.Min(1f, (duration - t) * 600f);
                buf[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env;
            }
            Normalize(buf, 0.6f);
            return buf;
        }

        // ==================================================================== DSP

        static float[] WhiteNoise(int n, int seed)
        {
            var rng = new System.Random(seed);
            var b = new float[n];
            for (int i = 0; i < n; i++) b[i] = (float)(rng.NextDouble() * 2 - 1);
            return b;
        }

        /// <summary>Paul Kellet economy pink-noise filter over white noise.</summary>
        static float[] PinkNoise(int n, int seed)
        {
            var rng = new System.Random(seed);
            var b = new float[n];
            float b0 = 0, b1 = 0, b2 = 0;
            for (int i = 0; i < n; i++)
            {
                float w = (float)(rng.NextDouble() * 2 - 1);
                b0 = 0.99765f * b0 + w * 0.0990460f;
                b1 = 0.96300f * b1 + w * 0.2965164f;
                b2 = 0.57000f * b2 + w * 1.0526913f;
                b[i] = (b0 + b1 + b2 + w * 0.1848f) * 0.2f;
            }
            return b;
        }

        /// <summary>Leaky-integrated white noise.</summary>
        static float[] BrownNoise(int n, int seed)
        {
            var rng = new System.Random(seed);
            var b = new float[n];
            float acc = 0f;
            for (int i = 0; i < n; i++)
            {
                acc = 0.998f * acc + (float)(rng.NextDouble() * 2 - 1) * 0.02f;
                b[i] = acc * 8f;
            }
            return b;
        }

        static float SoftClip(float x) => (float)Math.Tanh(x);

        static void Normalize(float[] buf, float peak)
        {
            float max = 1e-6f;
            for (int i = 0; i < buf.Length; i++)
                max = Mathf.Max(max, Mathf.Abs(buf[i]));
            float g = peak / max;
            for (int i = 0; i < buf.Length; i++)
                buf[i] *= g;
        }

        /// <summary>
        /// Make a buffer loop seamlessly: crossfade the final fadeSeconds into the head,
        /// then drop that tail. Returns the trimmed buffer.
        /// </summary>
        static float[] CrossfadeLoop(float[] buf, float fadeSeconds)
        {
            int n = buf.Length;
            int f = Mathf.Min((int)(fadeSeconds * SR), n / 4);
            for (int i = 0; i < f; i++)
            {
                float t = i / (float)f;
                buf[i] = buf[i] * t + buf[n - f + i] * (1f - t);
            }
            var trimmed = new float[n - f];
            Array.Copy(buf, trimmed, n - f);
            return trimmed;
        }

        /// <summary>RBJ biquad (bandpass, constant 0 dB peak; also lowpass).</summary>
        class Biquad
        {
            float _b0, _b1, _b2, _a1, _a2;
            float _z1, _z2;

            public void Bandpass(float freq, float q)
            {
                freq = Mathf.Clamp(freq, 20f, SR * 0.45f);
                float w0 = 2f * Mathf.PI * freq / SR;
                float alpha = Mathf.Sin(w0) / (2f * q);
                float cos = Mathf.Cos(w0);
                float a0 = 1f + alpha;
                _b0 = alpha / a0;
                _b1 = 0f;
                _b2 = -alpha / a0;
                _a1 = -2f * cos / a0;
                _a2 = (1f - alpha) / a0;
            }

            public void Lowpass(float freq, float q)
            {
                freq = Mathf.Clamp(freq, 20f, SR * 0.45f);
                float w0 = 2f * Mathf.PI * freq / SR;
                float alpha = Mathf.Sin(w0) / (2f * q);
                float cos = Mathf.Cos(w0);
                float a0 = 1f + alpha;
                _b0 = (1f - cos) * 0.5f / a0;
                _b1 = (1f - cos) / a0;
                _b2 = (1f - cos) * 0.5f / a0;
                _a1 = -2f * cos / a0;
                _a2 = (1f - alpha) / a0;
            }

            public float Process(float x)
            {
                // transposed direct form II
                float y = _b0 * x + _z1;
                _z1 = _b1 * x - _a1 * y + _z2;
                _z2 = _b2 * x - _a2 * y;
                return y;
            }
        }

        /// <summary>Schroeder reverb: 4 parallel combs + 2 series allpasses. Returns dry+wet mix.</summary>
        static float[] Reverb(float[] input, float wet, float feedback)
        {
            int[] combDelays = { 1116, 1188, 1277, 1356 };
            int[] apDelays = { 556, 441 };
            int n = input.Length;
            var outBuf = new float[n];

            var combBufs = new float[combDelays.Length][];
            var combIdx = new int[combDelays.Length];
            for (int c = 0; c < combDelays.Length; c++)
                combBufs[c] = new float[combDelays[c]];

            var apBufs = new float[apDelays.Length][];
            var apIdx = new int[apDelays.Length];
            for (int a = 0; a < apDelays.Length; a++)
                apBufs[a] = new float[apDelays[a]];

            for (int i = 0; i < n; i++)
            {
                float x = input[i];
                float sum = 0f;
                for (int c = 0; c < combDelays.Length; c++)
                {
                    float delayed = combBufs[c][combIdx[c]];
                    combBufs[c][combIdx[c]] = x + delayed * feedback;
                    combIdx[c] = (combIdx[c] + 1) % combDelays[c];
                    sum += delayed;
                }
                sum *= 0.25f;
                for (int a = 0; a < apDelays.Length; a++)
                {
                    const float g = 0.5f;
                    float delayed = apBufs[a][apIdx[a]];
                    float y = -g * sum + delayed;
                    apBufs[a][apIdx[a]] = sum + g * y;
                    apIdx[a] = (apIdx[a] + 1) % apDelays[a];
                    sum = y;
                }
                outBuf[i] = input[i] * (1f - wet) + sum * wet;
            }
            return outBuf;
        }

        // ==================================================================== WAV

        static void Save(string name, float[] samples)
        {
            Forge.WriteBytesAndImport(Dir + name + ".wav", EncodeWav(samples));
        }

        /// <summary>Minimal RIFF/PCM16 mono encoder.</summary>
        static byte[] EncodeWav(float[] samples)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int dataLen = samples.Length * 2;
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + dataLen);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);              // fmt chunk size
                w.Write((short)1);        // PCM
                w.Write((short)1);        // mono
                w.Write(SR);              // sample rate
                w.Write(SR * 2);          // byte rate
                w.Write((short)2);        // block align
                w.Write((short)16);       // bits per sample
                w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                w.Write(dataLen);
                for (int i = 0; i < samples.Length; i++)
                {
                    float s = Mathf.Clamp(samples[i], -1f, 1f);
                    w.Write((short)Mathf.RoundToInt(s * 32760f));
                }
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
