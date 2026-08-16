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
            Save("targeting_loop", TargetingLoop());
            Save("turret_fire", TurretFire());
            Save("generator_hum_loop", GeneratorHum());
            Save("vehicle_engine_loop", VehicleEngine());
            Save("thunder_distant", ThunderDistant());
            Save("alarm_klaxon", AlarmKlaxon());
            Save("drone_hum", DroneHum());
            Save("meteor_rumble", MeteorRumble());
            Save("ping_blip", PingBlip());
            Save("xp_chime", XpChime());
            Save("music_menu", MusicMenu());
            Save("music_calm", MusicCalm());
            Save("music_combat_layer", MusicCombatLayer());
            Save("sting_victory", StingVictory());
            Save("sting_defeat", StingDefeat());
            Save("horn_flag_taken", HornFlagTaken());
            Save("horn_flag_dropped", HornFlagDropped());
            Save("horn_flag_returned", HornFlagReturned());
            Save("horn_flag_captured", HornFlagCaptured());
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

        /// <summary>
        /// THICKER AND SLOWER than the original 0.30 s chirp, to match the fat slow bolt.
        /// Three changes carry that: the whole envelope runs 0.46 s with a gentler
        /// exponential decay (8 -> 4.5) so it does not snap shut; every frequency drops
        /// roughly an octave (carrier 220 -> 110, chirp 300..120 -> 150..55) so it reads
        /// as mass rather than a zap; and a small amount of the octave below is mixed in
        /// under the FM to give it a body the pure carrier did not have.
        /// </summary>
        static float[] PlasmaFire()
        {
            const float dur = 0.46f;
            int n = (int)(dur * SR);
            var buf = new float[n];
            double phC = 0, phM = 0, phSub = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float u = t / dur;
                float modF = Mathf.Lerp(300f, 40f, u);
                phM += 2.0 * Math.PI * modF / SR;
                float index = 5f * (1f - u);
                float baseF = Mathf.Lerp(150f, 55f, u); // slower, deeper down-chirp
                phC += 2.0 * Math.PI * (110.0 + baseF) / SR;
                phSub += 2.0 * Math.PI * (55.0 + baseF * 0.5) / SR;
                float s = (float)Math.Sin(phC + index * Math.Sin(phM));
                float sub = (float)Math.Sin(phSub) * 0.45f;
                buf[i] = (s + sub) * Mathf.Exp(-t * 4.5f) * Mathf.Min(1f, t * 260f);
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

        static float[] TargetingLoop()
        {
            // Designation laser: a thin, steady high tone with a slow 4 Hz tick —
            // quiet and precise, unlike the ELF's crackle or the drones' hum. Loud
            // enough for the ReplicatedBeamCue's remote leg to matter (a painted
            // target's teammates should be able to hear the paint nearby).
            int n = 1 * SR;
            var buf = new float[n];
            float phase = 0f, tickPhase = 0f;
            for (int i = 0; i < n; i++)
            {
                phase += 2400f / SR;
                if (phase >= 1f) phase -= 1f;
                tickPhase += 4f / SR;
                if (tickPhase >= 1f) tickPhase -= 1f;
                float tone = Mathf.Sin(phase * 2f * Mathf.PI) * 0.18f;
                float tick = tickPhase < 0.05f
                    ? Mathf.Sin(tickPhase / 0.05f * Mathf.PI) * 0.3f
                    : 0f;
                buf[i] = tone + tone * tick;
            }
            buf = CrossfadeLoop(buf, 0.1f);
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

        // ==================================================================== music
        //
        // Vertical layering, not sequencing: music_calm and music_combat_layer are the
        // same length (16 bars at 100 BPM = 38.4 s) and started on the same dspTime,
        // so combat intensity is a volume ramp on an always-synced layer and nothing
        // ever needs re-syncing. Taste rule throughout: drones, one arp, sparse
        // percussion — no melody. A minor.

        const float MusicBpm = 100f;
        const float MusicBeat = 60f / MusicBpm;          // 0.6 s
        const float MusicBar = MusicBeat * 4f;           // 2.4 s
        const float MusicLoopSec = MusicBar * 16f;       // 38.4 s

        // A-minor progression, one chord per 4 bars: Am, F, C, G. Voicings low+close.
        static readonly float[][] ChordVoicings =
        {
            new[] { 110.00f, 164.81f, 220.00f, 261.63f },  // Am: A2 E3 A3 C4
            new[] {  87.31f, 174.61f, 220.00f, 261.63f },  // F:  F2 F3 A3 C4
            new[] { 130.81f, 196.00f, 261.63f, 329.63f },  // C:  C3 G3 C4 E4
            new[] {  98.00f, 196.00f, 246.94f, 293.66f },  // G:  G2 G3 B3 D4
        };
        static readonly float[] ChordRootsLow = { 55.00f, 43.65f, 65.41f, 49.00f };
        // Arp tones per chord, octave 3-4 — chord tones only, never a melody.
        static readonly float[][] ArpTones =
        {
            new[] { 220.00f, 261.63f, 329.63f, 440.00f },  // Am: A3 C4 E4 A4
            new[] { 174.61f, 220.00f, 261.63f, 349.23f },  // F:  F3 A3 C4 F4
            new[] { 196.00f, 261.63f, 329.63f, 392.00f },  // C:  G3 C4 E4 G4
            new[] { 196.00f, 246.94f, 293.66f, 392.00f },  // G:  G3 B3 D4 G4
        };

        /// <summary>Three-voice detuned additive pad note with slow attack/release.</summary>
        static void AddPadNote(float[] buf, float freq, float start, float dur, float amp)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            int n = Mathf.Min(buf.Length, i0 + (int)(dur * SR));
            float[] detCents = { 0f, 6f, -6f };
            foreach (float cents in detCents)
            {
                double f = freq * Math.Pow(2.0, cents / 1200.0);
                double ph1 = 0, ph2 = 0, ph3 = 0;
                for (int i = i0; i < n; i++)
                {
                    float t = (i - i0) / (float)SR;
                    float env = Mathf.Min(1f, t / 1.2f) *
                                Mathf.Clamp01((dur - t) / 1.6f);
                    if (env <= 0f) continue;
                    ph1 += 2.0 * Math.PI * f / SR;
                    ph2 += 2.0 * Math.PI * f * 2.0 / SR;
                    ph3 += 2.0 * Math.PI * f * 3.0 / SR;
                    buf[i] += ((float)Math.Sin(ph1) +
                               0.45f * (float)Math.Sin(ph2) +
                               0.22f * (float)Math.Sin(ph3)) * env * amp * 0.3333f;
                }
            }
        }

        /// <summary>Soft sub pluck an octave below the chord root.</summary>
        static void AddSubPluck(float[] buf, float freq, float start, float amp)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            int n = Mathf.Min(buf.Length, i0 + (int)(2.5f * SR));
            double ph = 0;
            for (int i = i0; i < n; i++)
            {
                float t = (i - i0) / (float)SR;
                float env = Mathf.Min(1f, t * 30f) * Mathf.Exp(-t * 1.6f);
                ph += 2.0 * Math.PI * freq / SR;
                buf[i] += (float)Math.Sin(ph) * env * amp;
            }
        }

        static float[] MusicCalm()
        {
            int n = (int)(MusicLoopSec * SR);
            var buf = new float[n];
            for (int c = 0; c < 4; c++)
            {
                float chordStart = c * MusicBar * 4f;
                foreach (float f in ChordVoicings[c])
                    AddPadNote(buf, f, chordStart, MusicBar * 4f + 0.8f, 0.30f);
                AddSubPluck(buf, ChordRootsLow[c], chordStart, 0.34f);
                AddSubPluck(buf, ChordRootsLow[c], chordStart + MusicBar * 2f, 0.24f);
            }
            var lp = new Biquad();
            lp.Lowpass(820f, 0.71f);
            for (int i = 0; i < n; i++) buf[i] = lp.Process(buf[i]);
            buf = Reverb(buf, 0.18f, 0.35f);
            buf = CrossfadeLoop(buf, 2f);
            Normalize(buf, 0.42f);
            return buf;
        }

        static float[] MusicCombatLayer()
        {
            int n = (int)(MusicLoopSec * SR);
            var buf = new float[n];
            var rng = new System.Random(211);

            // Kick: pitch-drop sine on every beat, resting on the last beat of each
            // 4-bar phrase so the loop breathes.
            for (int beat = 0; beat < 64; beat++)
            {
                if (beat % 16 == 15) continue;
                int i0 = (int)(beat * MusicBeat * SR);
                double ph = 0;
                int len = Mathf.Min(n - i0, (int)(0.20f * SR));
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float f = Mathf.Lerp(150f, 48f, Mathf.Min(1f, t / 0.12f));
                    ph += 2.0 * Math.PI * f / SR;
                    buf[i0 + i] += (float)Math.Sin(ph) * Mathf.Exp(-t * 22f) * 0.85f;
                }
            }

            // Snare-ish noise crack on beats 2 and 4.
            var snareBp = new Biquad();
            snareBp.Bandpass(1900f, 1.1f);
            for (int beat = 1; beat < 64; beat += 2)
            {
                int i0 = (int)(beat * MusicBeat * SR);
                int len = Mathf.Min(n - i0, (int)(0.13f * SR));
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float w = (float)(rng.NextDouble() * 2 - 1);
                    buf[i0 + i] += snareBp.Process(w) * Mathf.Exp(-t * 34f) * 0.55f;
                }
            }

            // Hats: filtered noise sixteenths, offbeats accented.
            var hatBp = new Biquad();
            hatBp.Bandpass(9000f, 0.8f);
            for (int six = 0; six < 256; six++)
            {
                int i0 = (int)(six * MusicBeat * 0.25f * SR);
                int len = Mathf.Min(n - i0, (int)(0.05f * SR));
                float acc = six % 4 == 2 ? 0.30f : 0.16f;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float w = (float)(rng.NextDouble() * 2 - 1);
                    buf[i0 + i] += hatBp.Process(w) * Mathf.Exp(-t * 90f) * acc;
                }
            }

            // The one arp: square-ish eighths cycling chord tones, gated at 70%.
            var arpLp = new Biquad();
            arpLp.Lowpass(1500f, 0.9f);
            for (int eighth = 0; eighth < 128; eighth++)
            {
                int chord = eighth / 32;
                float[] tones = ArpTones[Mathf.Clamp(chord, 0, 3)];
                float f = tones[eighth % tones.Length];
                int i0 = (int)(eighth * MusicBeat * 0.5f * SR);
                int len = Mathf.Min(n - i0, (int)(MusicBeat * 0.5f * 0.7f * SR));
                double ph1 = 0, ph3 = 0, ph5 = 0;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float env = Mathf.Min(1f, t * 400f) *
                                Mathf.Clamp01((len / (float)SR - t) / 0.03f);
                    ph1 += 2.0 * Math.PI * f / SR;
                    ph3 += 2.0 * Math.PI * f * 3.0 / SR;
                    ph5 += 2.0 * Math.PI * f * 5.0 / SR;
                    float sq = (float)Math.Sin(ph1) + 0.33f * (float)Math.Sin(ph3) +
                               0.2f * (float)Math.Sin(ph5);
                    buf[i0 + i] += arpLp.Process(sq) * env * 0.30f;
                }
            }

            buf = Reverb(buf, 0.22f, 0.40f);
            // Same crossfade window as MusicCalm — CrossfadeLoop trims by the fade
            // length, and the two loops MUST end up sample-identical in length or the
            // vertical layering slowly drifts out of phase.
            buf = CrossfadeLoop(buf, 2f);
            Normalize(buf, 0.5f);
            return buf;
        }

        static float[] MusicMenu()
        {
            // 8 bars at 66 BPM (29.1 s): pads only, darker filter — the dead-air fix,
            // not a theme. Am then Fmaj7.
            const float bar = 60f / 66f * 4f;
            int n = (int)(bar * 8f * SR);
            var buf = new float[n];
            float[] am = { 110.00f, 164.81f, 220.00f, 261.63f };
            float[] fmaj7 = { 87.31f, 174.61f, 220.00f, 329.63f };
            foreach (float f in am) AddPadNote(buf, f, 0f, bar * 4f + 1.5f, 0.30f);
            foreach (float f in fmaj7)
                AddPadNote(buf, f, bar * 4f, bar * 4f + 1.5f, 0.30f);
            AddSubPluck(buf, 55.00f, 0f, 0.30f);
            AddSubPluck(buf, 43.65f, bar * 4f, 0.30f);
            var lp = new Biquad();
            lp.Lowpass(520f, 0.71f);
            for (int i = 0; i < n; i++) buf[i] = lp.Process(buf[i]);
            buf = Reverb(buf, 0.28f, 0.5f);
            buf = CrossfadeLoop(buf, 3f);
            Normalize(buf, 0.40f);
            return buf;
        }

        /// <summary>Bell note in the XpChime language (2.76× inharmonic partial).</summary>
        static void AddBellNote(float[] buf, float freq, float start, float decay, float amp)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            double ph = 0, ph2 = 0;
            for (int i = i0; i < buf.Length; i++)
            {
                float t = (i - i0) / (float)SR;
                float env = Mathf.Min(1f, t * 700f) * Mathf.Exp(-t * decay);
                if (env < 0.0004f && t > 0.1f) break;
                ph += 2.0 * Math.PI * freq / SR;
                ph2 += 2.0 * Math.PI * freq * 2.76 / SR;
                buf[i] += ((float)Math.Sin(ph) + 0.25f * (float)Math.Sin(ph2)) * env * amp;
            }
        }

        static float[] StingVictory()
        {
            int n = (int)(4.5f * SR);
            var buf = new float[n];
            float[] notes = { 440.00f, 523.25f, 659.26f, 880.00f };  // A5-ward rise
            for (int k = 0; k < notes.Length; k++)
                AddBellNote(buf, notes[k], k * 0.22f, 2.6f, 0.5f);
            foreach (float f in ChordVoicings[0])
                AddPadNote(buf, f * 2f, 0f, 4.2f, 0.16f);
            buf = Reverb(buf, 0.3f, 0.45f);
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] StingDefeat()
        {
            int n = (int)(5.0f * SR);
            var buf = new float[n];
            float[] notes = { 659.26f, 523.25f, 440.00f, 329.63f };  // falling
            for (int k = 0; k < notes.Length; k++)
                AddBellNote(buf, notes[k], k * 0.35f, 2.0f, 0.42f);
            AddSubPluck(buf, 55.00f, 0.2f, 0.4f);
            AddPadNote(buf, 110.00f, 0f, 4.6f, 0.2f);
            buf = Reverb(buf, 0.32f, 0.5f);
            Normalize(buf, 0.5f);
            return buf;
        }

        // ==================================================================== horns
        //
        // Flag-event stingers — the procedural stand-in for an announcer. Brass-ish:
        // six-harmonic stack with light vibrato through a mid bandpass.

        static void AddHornNote(float[] buf, float freq, float start, float dur, float amp)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            int n = Mathf.Min(buf.Length, i0 + (int)((dur + 0.25f) * SR));
            var ph = new double[6];
            for (int i = i0; i < n; i++)
            {
                float t = (i - i0) / (float)SR;
                float env = Mathf.Min(1f, t / 0.035f) * Mathf.Clamp01((dur - t) / 0.22f);
                if (env <= 0f) continue;
                float vib = 1f + 0.006f * Mathf.Sin(2f * Mathf.PI * 5.2f * t);
                float s = 0f;
                for (int h = 0; h < 6; h++)
                {
                    ph[h] += 2.0 * Math.PI * freq * vib * (h + 1) / SR;
                    s += (float)Math.Sin(ph[h]) / (h + 1);
                }
                buf[i] += s * env * amp * 0.35f;
            }
        }

        static float[] Horn(params (float freq, float start, float dur)[] notes)
        {
            float end = 0f;
            foreach (var m in notes) end = Mathf.Max(end, m.start + m.dur);
            var buf = new float[(int)((end + 1.2f) * SR)];
            var bp = new Biquad();
            bp.Bandpass(720f, 0.55f);
            foreach (var m in notes) AddHornNote(buf, m.freq, m.start, m.dur, 0.8f);
            for (int i = 0; i < buf.Length; i++)
                buf[i] = buf[i] * 0.45f + bp.Process(buf[i]) * 0.9f;
            buf = Reverb(buf, 0.3f, 0.45f);
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] HornFlagTaken() =>
            Horn((220.00f, 0f, 0.26f), (293.66f, 0.26f, 0.55f));           // rising 4th

        static float[] HornFlagDropped() =>
            Horn((293.66f, 0f, 0.16f), (261.63f, 0.16f, 0.42f));           // falling step

        static float[] HornFlagReturned() =>
            Horn((329.63f, 0f, 0.2f), (220.00f, 0.2f, 0.5f));              // settle home

        static float[] HornFlagCaptured() =>
            Horn((220.00f, 0f, 0.18f), (329.63f, 0.18f, 0.18f),
                 (440.00f, 0.36f, 0.8f));                                  // triumph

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
