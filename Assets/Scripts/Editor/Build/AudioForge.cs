using System;
using System.IO;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Offline procedural sound synthesis: 44.1 kHz 16-bit WAVs into
    /// Assets/Audio/Generated/. Mono for anything played positionally (Unity's 3D
    /// spatializer wants mono sources); stereo for music, stings, horns and the 2D
    /// ambience beds. Loops are made seamless by tail-into-head crossfade.
    /// Deterministic (fixed seeds).
    ///
    /// One-shot combat sounds are emitted as a base file plus _v1.._v3 variants
    /// (same recipe, jittered pitch/decay/seed) so the runtime can round-robin them —
    /// a single sample repeated ten times a second reads as a MIDI gun no matter how
    /// good the recipe is. The BASE filename never changes: existing wiring
    /// (AssetForge fireSound, PrefabForge explosion clips, SceneForge OptionalClip)
    /// keys off it, and variants are discovered by suffix.
    /// </summary>
    internal static class AudioForge
    {
        const int SR = 44100;
        const string Dir = "Assets/Audio/Generated/";

        internal static void Run()
        {
            // ---- ambience beds (2D → stereo, decorrelated channels)
            SaveStereo("wind_loop", WindLoop(11), WindLoop(12));
            SaveStereo("meteor_rumble", MeteorRumble(113, 127), MeteorRumble(131, 137));
            {
                var (l, r) = ReverbStereo(ThunderDistant(), 0.45f, 0.86f);
                NormalizePair(l, r, 0.85f);
                SaveStereo("thunder_distant", l, r);
            }

            // ---- positional loops (mono, unchanged wiring)
            Save("jet_loop", JetLoop());
            Save("missile_loop", MissileLoop());
            Save("repair_loop", RepairLoop());
            Save("elf_loop", ElfLoop());
            Save("targeting_loop", TargetingLoop());
            Save("generator_hum_loop", GeneratorHum());
            Save("vehicle_engine_loop", VehicleEngine());
            Save("alarm_klaxon", AlarmKlaxon());
            Save("drone_hum", DroneHum());

            // ---- weapon one-shots (mono + variants)
            SaveVariants("disc_fire", DiscFire, 31);
            SaveVariants("chaingun_shot", ChaingunShot, 37);
            SaveVariants("plasma_fire", PlasmaFire, 43);
            SaveVariants("blaster_fire", BlasterFire, 47);
            SaveVariants("laser_fire", LaserFire, 59);
            SaveVariants("mortar_fire", MortarFire, 41);
            SaveVariants("turret_fire", TurretFire, 89);

            // ---- explosions (mono + variants + a far-field timbre for distance layering)
            SaveVariants("explosion_small", (p, d, s) => Explosion(1.2f, 0.8f, p, d, s), 53);
            SaveVariants("explosion_medium", (p, d, s) => Explosion(2.0f, 1.0f, p, d, s), 57);
            SaveVariants("explosion_large", (p, d, s) => Explosion(3.0f, 1.25f, p, d, s), 61);
            Save("explosion_small_far", ExplosionFar(1.8f, 0.8f, 151));
            Save("explosion_medium_far", ExplosionFar(2.8f, 1.0f, 157));
            Save("explosion_large_far", ExplosionFar(4.0f, 1.3f, 163));

            // ---- player feel (mono; local 2D but tiny either way)
            Save("ski_loop", SkiLoop());
            SaveVariants("land_thump", LandThump, 173);
            Save("hit_confirm", HitConfirm());
            Save("hit_confirm_kill", HitConfirmKill());
            SaveVariants("damage_taken", DamageTaken, 179);
            Save("flag_carrier_loop", FlagCarrierLoop());

            // ---- feedback / UI (mono, unchanged)
            Save("lock_tone", LockTone());
            Save("lock_warn", LockWarn());
            Save("ui_click", UiClick());
            Save("ui_confirm", UiConfirm());
            Save("ping_blip", PingBlip());
            Save("xp_chime", XpChime());

            // ---- music (stereo)
            SaveStereoPair(MusicMenu(), "music_menu");
            SaveStereoPair(MusicCalm(), "music_calm");
            SaveStereoPair(MusicTensionLayer(), "music_tension_layer");
            SaveStereoPair(MusicCombatLayer(), "music_combat_layer");
            SaveStereoPair(StingVictory(), "sting_victory");
            SaveStereoPair(StingDefeat(), "sting_defeat");

            // ---- horns (stereo — the 2D announcer)
            SaveStereoPair(HornFlagTaken(), "horn_flag_taken");
            SaveStereoPair(HornFlagDropped(), "horn_flag_dropped");
            SaveStereoPair(HornFlagReturned(), "horn_flag_returned");
            SaveStereoPair(HornFlagCaptured(), "horn_flag_captured");
        }

        // ============================================================ variant scheme
        //
        // Four takes per one-shot: index 0 is the canonical file (unchanged name),
        // 1..3 are _v suffixed. Pitch/decay offsets are small enough to stay "the same
        // gun", large enough that the ear stops predicting the sample.

        static readonly float[] VarPitch = { 1f, 1.042f, 0.957f, 1.089f };
        static readonly float[] VarDecay = { 1f, 0.91f, 1.10f, 0.96f };

        static void SaveVariants(string name, Func<float, float, int, float[]> gen, int baseSeed)
        {
            for (int i = 0; i < 4; i++)
            {
                float[] s = gen(VarPitch[i], VarDecay[i], baseSeed + i * 101);
                Save(i == 0 ? name : name + "_v" + i, s);
            }
        }

        // =================================================================== sounds

        static float[] WindLoop(int seed)
        {
            int n = 60 * SR;
            float[] pink = PinkNoise(n, seed);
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

        /// <summary>
        /// The signature weapon, so it earns three layers: the launch chirp, an attack
        /// crack, and a short metallic ring (the "spinfusor whine") that identifies the
        /// disc even when the low end is masked by other combat.
        /// </summary>
        static float[] DiscFire(float pitch, float decay, int seed)
        {
            int n = (int)(1.2f * SR);
            var buf = new float[n];
            var rng = new System.Random(seed);
            var bp = new Biquad();
            bp.Bandpass(3000f * pitch, 0.8f);
            double ph = 0, phR1 = 0, phR2 = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                // chirp 200 -> 40 Hz over 80 ms
                float f = Mathf.Lerp(200f, 40f, Mathf.Clamp01(t / 0.08f)) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                float chirp = (float)Math.Sin(ph) * Mathf.Exp(-t * 14f / decay);
                float crack = t < 0.03f ? bp.Process((float)(rng.NextDouble() * 2 - 1)) * (1f - t / 0.03f) : 0f;
                phR1 += 2.0 * Math.PI * 2450.0 * pitch / SR;
                phR2 += 2.0 * Math.PI * 3620.0 * pitch / SR;
                float ring = ((float)Math.Sin(phR1) + 0.6f * (float)Math.Sin(phR2)) *
                             Mathf.Exp(-t * 9f / decay) * 0.16f;
                buf[i] = SoftClip(1.7f * (chirp + 0.8f * crack + ring));
            }
            buf = Reverb(buf, 0.35f, 0.80f);
            Normalize(buf, 0.85f);
            return buf;
        }

        static float[] ChaingunShot(float pitch, float decay, int seed)
        {
            int n = (int)(0.16f * SR);
            var buf = new float[n];
            var rng = new System.Random(seed);
            var bp = new Biquad();
            bp.Bandpass(2500f * pitch, 0.8f);
            var body = new Biquad();
            body.Bandpass(240f * pitch, 1.1f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float w = (float)(rng.NextDouble() * 2 - 1);
                float noise = t < 0.03f ? bp.Process(w) * Mathf.Exp(-t * 90f / decay) : 0f;
                // mid "mechanism" body under the crack keeps rapid fire from being all hiss
                float mech = body.Process(w) * Mathf.Exp(-t * 50f / decay) * 0.7f;
                ph += 2.0 * Math.PI * 120.0 * pitch / SR;
                float thump = (float)Math.Sin(ph) * Mathf.Exp(-t * 30f / decay);
                buf[i] = SoftClip(2.2f * (noise + mech + 0.9f * thump));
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
        static float[] PlasmaFire(float pitch, float decay, int seed)
        {
            const float dur = 0.46f;
            int n = (int)(dur * SR);
            var buf = new float[n];
            double phC = 0, phM = 0, phSub = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float u = t / dur;
                float modF = Mathf.Lerp(300f, 40f, u) * pitch;
                phM += 2.0 * Math.PI * modF / SR;
                float index = 5f * (1f - u);
                float baseF = Mathf.Lerp(150f, 55f, u) * pitch; // slower, deeper down-chirp
                phC += 2.0 * Math.PI * (110.0 * pitch + baseF) / SR;
                phSub += 2.0 * Math.PI * (55.0 * pitch + baseF * 0.5) / SR;
                float s = (float)Math.Sin(phC + index * Math.Sin(phM));
                float sub = (float)Math.Sin(phSub) * 0.45f;
                buf[i] = (s + sub) * Mathf.Exp(-t * 4.5f / decay) * Mathf.Min(1f, t * 260f);
            }
            Normalize(buf, 0.8f);
            return buf;
        }

        static float[] BlasterFire(float pitch, float decay, int seed)
        {
            int n = (int)(0.12f * SR);
            var buf = new float[n];
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(900f, 300f, t / 0.12f) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                float square = (float)Math.Tanh(3.0 * Math.Sin(ph)); // square-ish
                buf[i] = square * Mathf.Exp(-t * 18f / decay) * Mathf.Min(1f, t * 800f);
            }
            Normalize(buf, 0.75f);
            return buf;
        }

        static float[] LaserFire(float pitch, float decay, int seed)
        {
            int n = (int)(0.20f * SR);
            var buf = new float[n];
            double phC = 0, phM = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float u = t / 0.20f;
                float carrier = (1800f * Mathf.Exp(-u * 1.5f) + 400f) * pitch;
                phC += 2.0 * Math.PI * carrier / SR;
                phM += 2.0 * Math.PI * 2200.0 * pitch / SR;
                float s = (float)Math.Sin(phC + 2.0 * (1f - u) * Math.Sin(phM));
                buf[i] = s * Mathf.Exp(-t * 12f / decay) * Mathf.Min(1f, t * 900f);
            }
            Normalize(buf, 0.75f);
            return buf;
        }

        static float[] MortarFire(float pitch, float decay, int seed)
        {
            int n = (int)(1.5f * SR);
            var buf = new float[n];
            float[] brown = BrownNoise(n, seed);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(60f, 30f, Mathf.Clamp01(t / 0.4f)) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                float thump = (float)Math.Sin(ph) * Mathf.Exp(-t * 5f / decay);
                float rumble = brown[i] * Mathf.Exp(-t * 3f / decay) * 0.5f;
                buf[i] = SoftClip(1.8f * (thump + rumble));
            }
            buf = Reverb(buf, 0.4f, 0.83f);
            Normalize(buf, 0.9f);
            return buf;
        }

        static float[] Explosion(float duration, float weight, float pitch, float decay, int seed)
        {
            int n = (int)(duration * SR);
            var buf = new float[n];
            var rng = new System.Random(seed);
            float[] brown = BrownNoise(n, seed + 4);
            var crack = new Biquad();
            crack.Bandpass(3000f * pitch, 0.7f);
            var mid = new Biquad();
            mid.Bandpass(280f * pitch, 0.9f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                // sub drop 80 -> 25 Hz
                float f = Mathf.Lerp(80f, 25f, Mathf.Clamp01(t / (0.5f * duration))) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                float sub = (float)Math.Sin(ph) * Mathf.Exp(-t * (4f / (weight * decay)));
                float w = (float)(rng.NextDouble() * 2 - 1);
                float crackS = t < 0.12f ? crack.Process(w) * Mathf.Exp(-t * 40f) : 0f;
                // mid-band body between the crack and the rumble — a bare sub+hiss
                // explosion sounds hollow on small speakers
                float body = mid.Process(w) * Mathf.Exp(-t * (7f / (weight * decay))) * 0.6f;
                float rumble = brown[i] * Mathf.Exp(-t * (1.6f / (weight * decay))) * 0.7f;
                buf[i] = SoftClip(2.0f * weight * (sub + 0.8f * crackS + body + rumble));
            }
            buf = Reverb(buf, 0.35f, 0.84f);
            Normalize(buf, 0.92f);
            return buf;
        }

        /// <summary>
        /// The same blast heard across the map: distance eats the crack and the highs,
        /// leaves a slow-attack lowpassed "whump" with a long tail. OneShotVariants
        /// crossfades this against the near file by listener distance at spawn.
        /// </summary>
        static float[] ExplosionFar(float duration, float weight, int seed)
        {
            int n = (int)(duration * SR);
            var buf = new float[n];
            float[] brown = BrownNoise(n, seed);
            var lp = new Biquad();
            lp.Lowpass(320f, 0.7f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float attack = Mathf.Min(1f, t / 0.09f); // air is a slow messenger
                float f = Mathf.Lerp(60f, 24f, Mathf.Clamp01(t / (0.6f * duration)));
                ph += 2.0 * Math.PI * f / SR;
                float sub = (float)Math.Sin(ph) * Mathf.Exp(-t * (2.6f / weight));
                float rumble = brown[i] * Mathf.Exp(-t * (1.1f / weight)) * 0.9f;
                buf[i] = lp.Process(SoftClip(1.9f * weight * (sub + rumble) * attack));
            }
            buf = Reverb(buf, 0.5f, 0.88f);
            Normalize(buf, 0.8f);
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

        // ============================================================== player feel

        /// <summary>
        /// Ground-contact slide: broadband hiss following a slow filter wander, granular
        /// "chatter" impulses (edges over terrain), and a faint sub layer. Volume/pitch
        /// are speed-driven at runtime (LocalPlayerSfx), so the loop itself stays even.
        /// </summary>
        static float[] SkiLoop()
        {
            int n = 2 * SR;
            float[] pink = PinkNoise(n, 167);
            var rng = new System.Random(169);
            var slide = new Biquad();
            var chatter = new Biquad();
            chatter.Bandpass(1350f, 5f);
            var subLp = new Biquad();
            subLp.Lowpass(140f, 0.7f);
            float[] brown = BrownNoise(n, 171);
            var buf = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                if ((i & 255) == 0)
                    slide.Bandpass(480f * (1f + 0.25f * Mathf.Sin(2f * Mathf.PI * 0.9f * t)), 1.1f);
                float hiss = slide.Process(pink[i]);
                float imp = rng.NextDouble() < 90.0 / SR ? (float)(rng.NextDouble() * 2 - 1) * 2.5f : 0f;
                float grains = chatter.Process(imp);
                float sub = subLp.Process(brown[i]) * 0.5f;
                buf[i] = hiss + 0.5f * grains + sub;
            }
            buf = CrossfadeLoop(buf, 0.35f);
            Normalize(buf, 0.5f);
            return buf;
        }

        static float[] LandThump(float pitch, float decay, int seed)
        {
            int n = (int)(0.35f * SR);
            var buf = new float[n];
            var rng = new System.Random(seed);
            var crunch = new Biquad();
            crunch.Lowpass(800f * pitch, 0.8f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(110f, 35f, Mathf.Clamp01(t / 0.1f)) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                float thump = (float)Math.Sin(ph) * Mathf.Exp(-t * 16f / decay);
                float grit = t < 0.06f
                    ? crunch.Process((float)(rng.NextDouble() * 2 - 1)) * (1f - t / 0.06f) * 0.5f
                    : 0f;
                buf[i] = SoftClip(1.6f * (thump + grit));
            }
            Normalize(buf, 0.7f);
            return buf;
        }

        /// <summary>Hit-confirm tick: bright, tiny, unmistakable — the audio hitmarker.</summary>
        static float[] HitConfirm()
        {
            int n = (int)(0.07f * SR);
            var buf = new float[n];
            double ph1 = 0, ph2 = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                ph1 += 2.0 * Math.PI * 1500.0 / SR;
                ph2 += 2.0 * Math.PI * 2250.0 / SR;
                float env = Mathf.Min(1f, t * 2500f) * Mathf.Exp(-t * 70f);
                buf[i] = ((float)Math.Sin(ph1) + 0.5f * (float)Math.Sin(ph2)) * env;
            }
            Normalize(buf, 0.5f);
            return buf;
        }

        /// <summary>Kill confirm: the tick resolves downward — "closed".</summary>
        static float[] HitConfirmKill()
        {
            int n = (int)(0.35f * SR);
            var buf = new float[n];
            float[] notes = { 1318.5f, 659.26f };
            for (int k = 0; k < notes.Length; k++)
            {
                float start = k * 0.09f;
                double ph = 0, ph2 = 0;
                for (int i = (int)(start * SR); i < n; i++)
                {
                    float t = i / (float)SR - start;
                    ph += 2.0 * Math.PI * notes[k] / SR;
                    ph2 += 2.0 * Math.PI * notes[k] * 2.76 / SR;
                    float env = Mathf.Min(1f, t * 1500f) * Mathf.Exp(-t * 18f);
                    buf[i] += ((float)Math.Sin(ph) + 0.25f * (float)Math.Sin(ph2)) * env * 0.6f;
                }
            }
            Normalize(buf, 0.55f);
            return buf;
        }

        static float[] DamageTaken(float pitch, float decay, int seed)
        {
            int n = (int)(0.22f * SR);
            var buf = new float[n];
            var rng = new System.Random(seed);
            var lp = new Biquad();
            lp.Lowpass(500f * pitch, 0.8f);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(175f, 90f, Mathf.Clamp01(t / 0.09f)) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                float body = (float)Math.Sin(ph) * Mathf.Exp(-t * 14f / decay);
                float thud = t < 0.05f
                    ? lp.Process((float)(rng.NextDouble() * 2 - 1)) * (1f - t / 0.05f) * 0.6f
                    : 0f;
                buf[i] = SoftClip(1.5f * (body + thud));
            }
            Normalize(buf, 0.55f);
            return buf;
        }

        /// <summary>
        /// Carrier presence loop: a low heartbeat pair (urgency) under a faint high
        /// shimmer (the flag's energy). 3D on the carrier beacon so the most important
        /// entity on the field is audible before it is visible.
        /// </summary>
        static float[] FlagCarrierLoop()
        {
            int n = (int)(2.4f * SR);
            var buf = new float[n];
            for (int beat = 0; beat < 4; beat++)
            {
                // lub-dub at 0.0/0.32 within each 1.2 s cycle
                float start = (beat / 2) * 1.2f + (beat % 2) * 0.32f;
                float amp = beat % 2 == 0 ? 0.8f : 0.55f;
                int i0 = (int)(start * SR);
                double ph = 0;
                int len = Mathf.Min(n - i0, (int)(0.22f * SR));
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float f = Mathf.Lerp(58f, 40f, Mathf.Min(1f, t / 0.08f));
                    ph += 2.0 * Math.PI * f / SR;
                    buf[i0 + i] += (float)Math.Sin(ph) * Mathf.Exp(-t * 18f) * amp;
                }
            }
            double phS = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                phS += 2.0 * Math.PI * 2400.0 / SR;
                float trem = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 3f * t);
                buf[i] += (float)Math.Sin(phS) * trem * 0.05f;
            }
            buf = CrossfadeLoop(buf, 0.25f);
            Normalize(buf, 0.6f);
            return buf;
        }

        // ================================================================= feedback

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

        static float[] TurretFire(float pitch, float decay, int seed)
        {
            int n = (int)(0.25f * SR);
            var buf = new float[n];
            var rng = new System.Random(seed);
            var bp = new Biquad();
            bp.Bandpass(2200f * pitch, 0.9f);
            double ph = 0, phT = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(700f, 250f, Mathf.Clamp01(t / 0.15f)) * pitch;
                ph += 2.0 * Math.PI * f / SR;
                phT += 2.0 * Math.PI * 90.0 * pitch / SR;
                float zap = (float)Math.Tanh(2.5 * Math.Sin(ph)) * Mathf.Exp(-t * 16f / decay);
                float thump = (float)Math.Sin(phT) * Mathf.Exp(-t * 22f / decay);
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
            return buf; // stereo reverb + normalize applied by the caller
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

        static float[] MeteorRumble(int seedBrown, int seedPink)
        {
            // Meteor-shower ambience: deep rumble bed + a slow airy whoosh sweeping
            // down (2400 -> 300 Hz), long tail. 6 s, loopable.
            int n = 6 * SR;
            var buf = new float[n];
            float[] brown = BrownNoise(n, seedBrown);
            float[] pink = PinkNoise(n, seedPink);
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
        // Vertical layering, not sequencing: music_calm, music_tension_layer and
        // music_combat_layer are the same length (32 bars at 100 BPM = 76.8 s) and
        // started on the same dspTime, so intensity is a volume ramp on always-synced
        // layers and nothing ever needs re-syncing. The 32-bar form carries an A half
        // (Am F C G) and a B half (Am F Dm Em) so a long match doesn't wear one
        // 4-chord loop bald. Taste rule throughout: drones, one arp, sparse
        // percussion — no melody. A minor. All music is stereo.

        const float MusicBpm = 100f;
        const float MusicBeat = 60f / MusicBpm;          // 0.6 s
        const float MusicBar = MusicBeat * 4f;           // 2.4 s
        const int MusicChords = 8;                        // 4 bars each
        const float MusicLoopSec = MusicBar * 4f * MusicChords; // 76.8 s

        // One chord per 4 bars. Voicings low+close.
        static readonly float[][] ChordVoicings =
        {
            new[] { 110.00f, 164.81f, 220.00f, 261.63f },  // Am: A2 E3 A3 C4
            new[] {  87.31f, 174.61f, 220.00f, 261.63f },  // F:  F2 F3 A3 C4
            new[] { 130.81f, 196.00f, 261.63f, 329.63f },  // C:  C3 G3 C4 E4
            new[] {  98.00f, 196.00f, 246.94f, 293.66f },  // G:  G2 G3 B3 D4
            new[] { 110.00f, 164.81f, 220.00f, 261.63f },  // Am
            new[] {  87.31f, 174.61f, 220.00f, 261.63f },  // F
            new[] { 146.83f, 220.00f, 293.66f, 349.23f },  // Dm: D3 A3 D4 F4
            new[] { 164.81f, 246.94f, 329.63f, 392.00f },  // Em: E3 B3 E4 G4
        };
        static readonly float[] ChordRootsLow =
            { 55.00f, 43.65f, 65.41f, 49.00f, 55.00f, 43.65f, 73.42f, 82.41f };
        // Arp tones per chord, octave 3-4 — chord tones only, never a melody.
        static readonly float[][] ArpTones =
        {
            new[] { 220.00f, 261.63f, 329.63f, 440.00f },  // Am: A3 C4 E4 A4
            new[] { 174.61f, 220.00f, 261.63f, 349.23f },  // F:  F3 A3 C4 F4
            new[] { 196.00f, 261.63f, 329.63f, 392.00f },  // C:  G3 C4 E4 G4
            new[] { 196.00f, 246.94f, 293.66f, 392.00f },  // G:  G3 B3 D4 G4
            new[] { 220.00f, 261.63f, 329.63f, 440.00f },  // Am
            new[] { 174.61f, 220.00f, 261.63f, 349.23f },  // F
            new[] { 220.00f, 293.66f, 349.23f, 440.00f },  // Dm: A3 D4 F4 A4
            new[] { 246.94f, 329.63f, 392.00f, 493.88f },  // Em: B3 E4 G4 B4
        };

        /// <summary>Equal-power pan gains for pan in [-1, 1].</summary>
        static (float gl, float gr) Pan(float pan)
        {
            float theta = (pan + 1f) * 0.25f * Mathf.PI;
            return (Mathf.Cos(theta), Mathf.Sin(theta));
        }

        /// <summary>
        /// Three-voice detuned additive pad note. The detuned voices split left/right,
        /// which is where the stereo width of the beds comes from — no widener tricks.
        /// </summary>
        static void AddPadNote(float[] l, float[] r, float freq, float start, float dur, float amp)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            int n = Mathf.Min(l.Length, i0 + (int)(dur * SR));
            (float cents, float pan)[] voices = { (0f, 0f), (6f, -0.6f), (-6f, 0.6f) };
            foreach (var (cents, pan) in voices)
            {
                double f = freq * Math.Pow(2.0, cents / 1200.0);
                var (gl, gr) = Pan(pan);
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
                    float s = ((float)Math.Sin(ph1) +
                               0.45f * (float)Math.Sin(ph2) +
                               0.22f * (float)Math.Sin(ph3)) * env * amp * 0.3333f;
                    l[i] += s * gl;
                    r[i] += s * gr;
                }
            }
        }

        /// <summary>Soft sub pluck an octave below the chord root. Centered.</summary>
        static void AddSubPluck(float[] l, float[] r, float freq, float start, float amp)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            int n = Mathf.Min(l.Length, i0 + (int)(2.5f * SR));
            double ph = 0;
            for (int i = i0; i < n; i++)
            {
                float t = (i - i0) / (float)SR;
                float env = Mathf.Min(1f, t * 30f) * Mathf.Exp(-t * 1.6f);
                ph += 2.0 * Math.PI * freq / SR;
                float s = (float)Math.Sin(ph) * env * amp * 0.707f;
                l[i] += s;
                r[i] += s;
            }
        }

        /// <summary>
        /// Karplus-Strong plucked string: a noise-seeded delay line with an averaging
        /// lowpass in the feedback path. ~15 lines and it sounds organic in a way the
        /// sine-stack pads never will — used as sparse chord-tone accents, not melody.
        /// </summary>
        static void AddKsPluck(float[] l, float[] r, float freq, float start, float amp,
            float pan, int seed)
        {
            int period = Mathf.Max(2, Mathf.RoundToInt(SR / freq));
            var line = new float[period];
            var rng = new System.Random(seed);
            for (int k = 0; k < period; k++)
                line[k] = (float)(rng.NextDouble() * 2 - 1);
            var (gl, gr) = Pan(pan);
            int i0 = Mathf.Max(0, (int)(start * SR));
            int idx = 0;
            for (int i = i0; i < l.Length; i++)
            {
                float x = line[idx];
                int next = (idx + 1) % period;
                line[idx] = (x + line[next]) * 0.5f * 0.996f;
                idx = next;
                float t = (i - i0) / (float)SR;
                if (t > 3f && Mathf.Abs(x) < 0.0005f) break;
                l[i] += x * amp * gl;
                r[i] += x * amp * gr;
            }
        }

        static float[][] MusicCalm()
        {
            int n = (int)(MusicLoopSec * SR);
            var l = new float[n];
            var r = new float[n];
            for (int c = 0; c < MusicChords; c++)
            {
                float chordStart = c * MusicBar * 4f;
                foreach (float f in ChordVoicings[c])
                    AddPadNote(l, r, f, chordStart, MusicBar * 4f + 0.8f, 0.30f);
                AddSubPluck(l, r, ChordRootsLow[c], chordStart, 0.34f);
                AddSubPluck(l, r, ChordRootsLow[c], chordStart + MusicBar * 2f, 0.24f);
                // Sparse KS accents: one chord tone per bar, drifting through the
                // voicing, pan alternating — texture, not melody.
                for (int bar = 0; bar < 4; bar++)
                {
                    float[] tones = ArpTones[c];
                    float tone = tones[(c + bar) % tones.Length];
                    AddKsPluck(l, r, tone, chordStart + bar * MusicBar + MusicBeat * 1.5f,
                        0.16f, (bar % 2 == 0) ? -0.35f : 0.35f, 300 + c * 7 + bar);
                }
            }
            var lpL = new Biquad(); lpL.Lowpass(820f, 0.71f);
            var lpR = new Biquad(); lpR.Lowpass(820f, 0.71f);
            for (int i = 0; i < n; i++)
            {
                l[i] = lpL.Process(l[i]);
                r[i] = lpR.Process(r[i]);
            }
            ReverbStereoInPlace(l, r, 0.18f, 0.35f);
            l = CrossfadeLoop(l, 2f);
            r = CrossfadeLoop(r, 2f);
            NormalizePair(l, r, 0.42f);
            return new[] { l, r };
        }

        /// <summary>
        /// The middle intensity: audible pressure without the drums committing to a
        /// fight. Gated sub eighths, a soft tom pulse, a quiet shaker — sits between
        /// the calm bed and the combat layer, phase-locked with both.
        /// </summary>
        static float[][] MusicTensionLayer()
        {
            int n = (int)(MusicLoopSec * SR);
            var l = new float[n];
            var r = new float[n];
            var rng = new System.Random(199);
            int beatsTotal = 4 * MusicChords * 4; // 128

            // Gated sub eighths on the chord root — the heartbeat of "something is up".
            var subLp = new Biquad();
            subLp.Lowpass(180f, 0.8f);
            for (int eighth = 0; eighth < beatsTotal * 2; eighth++)
            {
                int chord = eighth / 32; // 4 bars = 32 eighths per chord
                float f = ChordRootsLow[Mathf.Clamp(chord, 0, MusicChords - 1)];
                if (eighth % 8 == 7) continue; // rest the last eighth of each bar
                int i0 = (int)(eighth * MusicBeat * 0.5f * SR);
                int len = Mathf.Min(n - i0, (int)(MusicBeat * 0.5f * 0.55f * SR));
                double ph = 0;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float env = Mathf.Min(1f, t * 300f) *
                                Mathf.Clamp01((len / (float)SR - t) / 0.04f);
                    ph += 2.0 * Math.PI * f / SR;
                    float s = subLp.Process((float)Math.Sin(ph)) * env * 0.34f;
                    l[i0 + i] += s * 0.707f;
                    r[i0 + i] += s * 0.707f;
                }
            }

            // Soft tom on beat 3 of every second bar.
            for (int bar = 1; bar < 4 * MusicChords; bar += 2)
            {
                int i0 = (int)((bar * 4 + 2) * MusicBeat * SR);
                int len = Mathf.Min(n - i0, (int)(0.3f * SR));
                double ph = 0;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float f = Mathf.Lerp(110f, 78f, Mathf.Min(1f, t / 0.15f));
                    ph += 2.0 * Math.PI * f / SR;
                    float s = (float)Math.Sin(ph) * Mathf.Exp(-t * 14f) * 0.4f;
                    l[i0 + i] += s * 0.707f;
                    r[i0 + i] += s * 0.707f;
                }
            }

            // Quiet shaker sixteenths, alternating slightly left/right.
            var shakerBp = new Biquad();
            shakerBp.Bandpass(6500f, 1.0f);
            for (int six = 0; six < beatsTotal * 4; six++)
            {
                int i0 = (int)(six * MusicBeat * 0.25f * SR);
                int len = Mathf.Min(n - i0, (int)(0.04f * SR));
                float acc = six % 4 == 2 ? 0.09f : 0.05f;
                var (gl, gr) = Pan(six % 2 == 0 ? -0.3f : 0.3f);
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float w = (float)(rng.NextDouble() * 2 - 1);
                    float s = shakerBp.Process(w) * Mathf.Exp(-t * 110f) * acc;
                    l[i0 + i] += s * gl;
                    r[i0 + i] += s * gr;
                }
            }

            ReverbStereoInPlace(l, r, 0.2f, 0.38f);
            // Same crossfade window as MusicCalm — CrossfadeLoop trims by the fade
            // length, and every layer MUST end up sample-identical in length or the
            // vertical layering slowly drifts out of phase.
            l = CrossfadeLoop(l, 2f);
            r = CrossfadeLoop(r, 2f);
            NormalizePair(l, r, 0.45f);
            return new[] { l, r };
        }

        static float[][] MusicCombatLayer()
        {
            int n = (int)(MusicLoopSec * SR);
            var l = new float[n];
            var r = new float[n];
            var rng = new System.Random(211);
            int beatsTotal = 4 * MusicChords * 4; // 128

            // Kick: pitch-drop sine on every beat, resting on the last beat of each
            // 4-bar phrase so the loop breathes. Centered.
            for (int beat = 0; beat < beatsTotal; beat++)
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
                    float s = (float)Math.Sin(ph) * Mathf.Exp(-t * 22f) * 0.85f;
                    l[i0 + i] += s * 0.707f;
                    r[i0 + i] += s * 0.707f;
                }
            }

            // Snare-ish noise crack on beats 2 and 4. Centered.
            var snareBp = new Biquad();
            snareBp.Bandpass(1900f, 1.1f);
            for (int beat = 1; beat < beatsTotal; beat += 2)
            {
                int i0 = (int)(beat * MusicBeat * SR);
                int len = Mathf.Min(n - i0, (int)(0.13f * SR));
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float w = (float)(rng.NextDouble() * 2 - 1);
                    float s = snareBp.Process(w) * Mathf.Exp(-t * 34f) * 0.55f;
                    l[i0 + i] += s * 0.707f;
                    r[i0 + i] += s * 0.707f;
                }
            }

            // Hats: filtered noise sixteenths, offbeats accented, ping-ponging ±0.4.
            var hatBp = new Biquad();
            hatBp.Bandpass(9000f, 0.8f);
            for (int six = 0; six < beatsTotal * 4; six++)
            {
                int i0 = (int)(six * MusicBeat * 0.25f * SR);
                int len = Mathf.Min(n - i0, (int)(0.05f * SR));
                float acc = six % 4 == 2 ? 0.30f : 0.16f;
                var (gl, gr) = Pan(six % 2 == 0 ? -0.4f : 0.4f);
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)SR;
                    float w = (float)(rng.NextDouble() * 2 - 1);
                    float s = hatBp.Process(w) * Mathf.Exp(-t * 90f) * acc;
                    l[i0 + i] += s * gl;
                    r[i0 + i] += s * gr;
                }
            }

            // The one arp: square-ish eighths cycling chord tones, gated at 70%,
            // drifting gently across the image.
            var arpLp = new Biquad();
            arpLp.Lowpass(1500f, 0.9f);
            for (int eighth = 0; eighth < beatsTotal * 2; eighth++)
            {
                int chord = eighth / 32; // 4 bars = 32 eighths per chord
                float[] tones = ArpTones[Mathf.Clamp(chord, 0, MusicChords - 1)];
                float f = tones[eighth % tones.Length];
                int i0 = (int)(eighth * MusicBeat * 0.5f * SR);
                int len = Mathf.Min(n - i0, (int)(MusicBeat * 0.5f * 0.7f * SR));
                var (gl, gr) = Pan(0.25f * Mathf.Sin(eighth * 0.7f));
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
                    float s = arpLp.Process(sq) * env * 0.30f;
                    l[i0 + i] += s * gl;
                    r[i0 + i] += s * gr;
                }
            }

            ReverbStereoInPlace(l, r, 0.22f, 0.40f);
            // Same crossfade window as the other layers — see MusicTensionLayer.
            l = CrossfadeLoop(l, 2f);
            r = CrossfadeLoop(r, 2f);
            NormalizePair(l, r, 0.5f);
            return new[] { l, r };
        }

        static float[][] MusicMenu()
        {
            // 8 bars at 66 BPM (29.1 s): pads only, darker filter — the dead-air fix,
            // not a theme. Am then Fmaj7, with one KS pluck per chord as a pulse.
            const float bar = 60f / 66f * 4f;
            int n = (int)(bar * 8f * SR);
            var l = new float[n];
            var r = new float[n];
            float[] am = { 110.00f, 164.81f, 220.00f, 261.63f };
            float[] fmaj7 = { 87.31f, 174.61f, 220.00f, 329.63f };
            foreach (float f in am) AddPadNote(l, r, f, 0f, bar * 4f + 1.5f, 0.30f);
            foreach (float f in fmaj7)
                AddPadNote(l, r, f, bar * 4f, bar * 4f + 1.5f, 0.30f);
            AddSubPluck(l, r, 55.00f, 0f, 0.30f);
            AddSubPluck(l, r, 43.65f, bar * 4f, 0.30f);
            AddKsPluck(l, r, 220.00f, bar * 1.5f, 0.14f, -0.3f, 401);
            AddKsPluck(l, r, 261.63f, bar * 3f, 0.12f, 0.3f, 402);
            AddKsPluck(l, r, 220.00f, bar * 5.5f, 0.14f, 0.3f, 403);
            AddKsPluck(l, r, 174.61f, bar * 7f, 0.12f, -0.3f, 404);
            var lpL = new Biquad(); lpL.Lowpass(520f, 0.71f);
            var lpR = new Biquad(); lpR.Lowpass(520f, 0.71f);
            for (int i = 0; i < n; i++)
            {
                l[i] = lpL.Process(l[i]);
                r[i] = lpR.Process(r[i]);
            }
            ReverbStereoInPlace(l, r, 0.28f, 0.5f);
            l = CrossfadeLoop(l, 3f);
            r = CrossfadeLoop(r, 3f);
            NormalizePair(l, r, 0.40f);
            return new[] { l, r };
        }

        /// <summary>Bell note in the XpChime language (2.76× inharmonic partial).</summary>
        static void AddBellNote(float[] l, float[] r, float freq, float start, float decay,
            float amp, float pan)
        {
            int i0 = Mathf.Max(0, (int)(start * SR));
            var (gl, gr) = Pan(pan);
            double ph = 0, ph2 = 0;
            for (int i = i0; i < l.Length; i++)
            {
                float t = (i - i0) / (float)SR;
                float env = Mathf.Min(1f, t * 700f) * Mathf.Exp(-t * decay);
                if (env < 0.0004f && t > 0.1f) break;
                ph += 2.0 * Math.PI * freq / SR;
                ph2 += 2.0 * Math.PI * freq * 2.76 / SR;
                float s = ((float)Math.Sin(ph) + 0.25f * (float)Math.Sin(ph2)) * env * amp;
                l[i] += s * gl;
                r[i] += s * gr;
            }
        }

        static float[][] StingVictory()
        {
            int n = (int)(4.5f * SR);
            var l = new float[n];
            var r = new float[n];
            float[] notes = { 440.00f, 523.25f, 659.26f, 880.00f };  // A5-ward rise
            float[] pans = { -0.5f, 0.25f, -0.25f, 0.5f };
            for (int k = 0; k < notes.Length; k++)
                AddBellNote(l, r, notes[k], k * 0.22f, 2.6f, 0.5f, pans[k]);
            foreach (float f in ChordVoicings[0])
                AddPadNote(l, r, f * 2f, 0f, 4.2f, 0.16f);
            ReverbStereoInPlace(l, r, 0.3f, 0.45f);
            NormalizePair(l, r, 0.55f);
            return new[] { l, r };
        }

        static float[][] StingDefeat()
        {
            int n = (int)(5.0f * SR);
            var l = new float[n];
            var r = new float[n];
            float[] notes = { 659.26f, 523.25f, 440.00f, 329.63f };  // falling
            float[] pans = { 0.4f, -0.25f, 0.25f, -0.4f };
            for (int k = 0; k < notes.Length; k++)
                AddBellNote(l, r, notes[k], k * 0.35f, 2.0f, 0.42f, pans[k]);
            AddSubPluck(l, r, 55.00f, 0.2f, 0.4f);
            AddPadNote(l, r, 110.00f, 0f, 4.6f, 0.2f);
            ReverbStereoInPlace(l, r, 0.32f, 0.5f);
            NormalizePair(l, r, 0.5f);
            return new[] { l, r };
        }

        // ==================================================================== horns
        //
        // Flag-event stingers — the procedural stand-in for an announcer. Brass-ish:
        // six-harmonic stack with light vibrato through a mid bandpass, widened by the
        // stereo reverb.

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

        static float[][] Horn(params (float freq, float start, float dur)[] notes)
        {
            float end = 0f;
            foreach (var m in notes) end = Mathf.Max(end, m.start + m.dur);
            var buf = new float[(int)((end + 1.2f) * SR)];
            var bp = new Biquad();
            bp.Bandpass(720f, 0.55f);
            foreach (var m in notes) AddHornNote(buf, m.freq, m.start, m.dur, 0.8f);
            for (int i = 0; i < buf.Length; i++)
                buf[i] = buf[i] * 0.45f + bp.Process(buf[i]) * 0.9f;
            var (l, r) = ReverbStereo(buf, 0.3f, 0.45f);
            NormalizePair(l, r, 0.55f);
            return new[] { l, r };
        }

        static float[][] HornFlagTaken() =>
            Horn((220.00f, 0f, 0.26f), (293.66f, 0.26f, 0.55f));           // rising 4th

        static float[][] HornFlagDropped() =>
            Horn((293.66f, 0f, 0.16f), (261.63f, 0.16f, 0.42f));           // falling step

        static float[][] HornFlagReturned() =>
            Horn((329.63f, 0f, 0.2f), (220.00f, 0.2f, 0.5f));              // settle home

        static float[][] HornFlagCaptured() =>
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

        /// <summary>Shared gain across both channels, so the image doesn't shift.</summary>
        static void NormalizePair(float[] l, float[] r, float peak)
        {
            float max = 1e-6f;
            for (int i = 0; i < l.Length; i++)
                max = Mathf.Max(max, Mathf.Max(Mathf.Abs(l[i]), Mathf.Abs(r[i])));
            float g = peak / max;
            for (int i = 0; i < l.Length; i++)
            {
                l[i] *= g;
                r[i] *= g;
            }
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

        // ------------------------------------------------------------------ reverb
        //
        // Freeverb topology: 8 parallel damped combs + 4 series allpasses. The old
        // 4-comb Schroeder (~25-30 ms delays, no damping) rang like a metal pipe on
        // anything sustained; damping in the comb feedback path decays the highs
        // faster than the lows, which is what real air does. The right channel runs
        // the same network with all delays offset (+23 samples, the classic freeverb
        // stereo spread), giving decorrelated tails without phasing the dry signal.

        static readonly int[] CombDelays = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
        static readonly int[] AllpassDelays = { 556, 441, 341, 225 };
        const int StereoSpread = 23;

        class Comb
        {
            readonly float[] _buf;
            int _idx;
            float _store;
            readonly float _feedback, _damp;

            public Comb(int delay, float feedback, float damp)
            {
                _buf = new float[delay];
                _feedback = feedback;
                _damp = damp;
            }

            public float Process(float x)
            {
                float y = _buf[_idx];
                _store = y * (1f - _damp) + _store * _damp;
                _buf[_idx] = x + _store * _feedback;
                _idx = (_idx + 1) % _buf.Length;
                return y;
            }
        }

        class Allpass
        {
            readonly float[] _buf;
            int _idx;
            const float G = 0.5f;

            public Allpass(int delay) => _buf = new float[delay];

            public float Process(float x)
            {
                float delayed = _buf[_idx];
                float y = -G * x + delayed;
                _buf[_idx] = x + G * y;
                _idx = (_idx + 1) % _buf.Length;
                return y;
            }
        }

        static float[] ReverbChannel(float[] input, float feedback, float damp, int offset)
        {
            var combs = new Comb[CombDelays.Length];
            for (int c = 0; c < combs.Length; c++)
                combs[c] = new Comb(CombDelays[c] + offset, feedback, damp);
            var aps = new Allpass[AllpassDelays.Length];
            for (int a = 0; a < aps.Length; a++)
                aps[a] = new Allpass(AllpassDelays[a] + offset);

            int n = input.Length;
            var wet = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                for (int c = 0; c < combs.Length; c++)
                    sum += combs[c].Process(input[i]);
                sum *= 0.125f;
                for (int a = 0; a < aps.Length; a++)
                    sum = aps[a].Process(sum);
                wet[i] = sum;
            }
            return wet;
        }

        /// <summary>Mono dry+wet mix (same call shape the recipes always used).</summary>
        static float[] Reverb(float[] input, float wet, float feedback)
        {
            float[] tail = ReverbChannel(input, feedback, 0.35f, 0);
            int n = input.Length;
            var outBuf = new float[n];
            for (int i = 0; i < n; i++)
                outBuf[i] = input[i] * (1f - wet) + tail[i] * wet;
            return outBuf;
        }

        /// <summary>Mono in, decorrelated stereo out.</summary>
        static (float[] l, float[] r) ReverbStereo(float[] input, float wet, float feedback)
        {
            float[] wetL = ReverbChannel(input, feedback, 0.35f, 0);
            float[] wetR = ReverbChannel(input, feedback, 0.35f, StereoSpread);
            int n = input.Length;
            var l = new float[n];
            var r = new float[n];
            for (int i = 0; i < n; i++)
            {
                l[i] = input[i] * (1f - wet) + wetL[i] * wet;
                r[i] = input[i] * (1f - wet) + wetR[i] * wet;
            }
            return (l, r);
        }

        /// <summary>Stereo in, stereo out: each channel through its own comb set.</summary>
        static void ReverbStereoInPlace(float[] l, float[] r, float wet, float feedback)
        {
            float[] wetL = ReverbChannel(l, feedback, 0.35f, 0);
            float[] wetR = ReverbChannel(r, feedback, 0.35f, StereoSpread);
            for (int i = 0; i < l.Length; i++)
            {
                l[i] = l[i] * (1f - wet) + wetL[i] * wet;
                r[i] = r[i] * (1f - wet) + wetR[i] * wet;
            }
        }

        // ==================================================================== WAV

        static void Save(string name, float[] samples)
        {
            Forge.WriteBytesAndImport(Dir + name + ".wav", EncodeWav(new[] { samples }));
        }

        static void SaveStereo(string name, float[] left, float[] right)
        {
            if (left.Length != right.Length)
                throw new InvalidOperationException(
                    name + ": stereo channel lengths differ (" + left.Length + " vs " +
                    right.Length + ") — loop crossfades must match");
            Forge.WriteBytesAndImport(Dir + name + ".wav", EncodeWav(new[] { left, right }));
        }

        static void SaveStereoPair(float[][] lr, string name) => SaveStereo(name, lr[0], lr[1]);

        /// <summary>Minimal RIFF/PCM16 encoder, mono or interleaved stereo.</summary>
        static byte[] EncodeWav(float[][] channels)
        {
            int ch = channels.Length;
            int frames = channels[0].Length;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int dataLen = frames * ch * 2;
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + dataLen);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);                  // fmt chunk size
                w.Write((short)1);            // PCM
                w.Write((short)ch);
                w.Write(SR);                  // sample rate
                w.Write(SR * ch * 2);         // byte rate
                w.Write((short)(ch * 2));     // block align
                w.Write((short)16);           // bits per sample
                w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                w.Write(dataLen);
                for (int i = 0; i < frames; i++)
                    for (int c = 0; c < ch; c++)
                    {
                        float s = Mathf.Clamp(channels[c][i], -1f, 1f);
                        w.Write((short)Mathf.RoundToInt(s * 32760f));
                    }
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
