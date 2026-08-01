using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    public enum SoundBucket
    {
        Sfx,
        Music,
        Ui
    }

    /// <summary>
    /// Static volume buckets over plain AudioSources (no AudioMixer asset in the
    /// project). Register captures the source's authored volume as its base;
    /// Apply scales base × bucket × master. AudioListener.volume carries the master
    /// as a safety net for unregistered (prefab-baked 3D) sources, so registered
    /// sources only get the bucket scale to avoid double-applying master.
    /// </summary>
    public static class SoundMixer
    {
        class Entry
        {
            public AudioSource source;
            public SoundBucket bucket;
            public float baseVolume;
        }

        static readonly List<Entry> Entries = new List<Entry>(32);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Entries.Clear();
            SettingsStore.Changed -= OnSettingsChanged;
            SettingsStore.Changed += OnSettingsChanged;
        }

        static void OnSettingsChanged(SettingsData data) => Apply(data);

        public static void Register(AudioSource source, SoundBucket bucket)
        {
            if (source == null) return;
            for (int i = 0; i < Entries.Count; i++)
                if (Entries[i].source == source) return;

            var entry = new Entry { source = source, bucket = bucket, baseVolume = source.volume };
            Entries.Add(entry);
            ApplyTo(entry, SettingsStore.Current);
        }

        public static void Unregister(AudioSource source)
        {
            for (int i = Entries.Count - 1; i >= 0; i--)
                if (Entries[i].source == source || Entries[i].source == null)
                    Entries.RemoveAt(i);
        }

        /// <summary>Applies the given (or current) settings to master + all buckets.</summary>
        public static void Apply(SettingsData data = null)
        {
            data ??= SettingsStore.Current;
            AudioListener.volume = data.masterVolume;
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (Entries[i].source == null)
                {
                    Entries.RemoveAt(i);
                    continue;
                }
                ApplyTo(Entries[i], data);
            }
        }

        static void ApplyTo(Entry entry, SettingsData data)
        {
            float bucket = entry.bucket switch
            {
                SoundBucket.Music => data.musicVolume,
                SoundBucket.Ui => data.sfxVolume,
                _ => data.sfxVolume
            };
            entry.source.volume = entry.baseVolume * bucket;
        }
    }
}
