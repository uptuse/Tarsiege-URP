using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One remembered endpoint. Most-recently-joined first.
    /// </summary>
    [Serializable]
    public class ServerBookmark
    {
        public string label = "";
        public string address = "127.0.0.1";

        /// <summary>
        /// int, NOT ushort. Unity's serializer is unreliable on ushort and JsonUtility
        /// inherits its rules — the value silently round-trips as 0, which then reads as a
        /// transport bug. Clamp on the way out instead.
        /// </summary>
        public int port = 7979;

        public long lastJoinedUnix;
        public bool lastJoinSucceeded;

        public ushort PortValue => (ushort)Mathf.Clamp(port, 1, 65535);

        public string Endpoint => address + ":" + PortValue;

        public string DisplayLabel => string.IsNullOrEmpty(label) ? Endpoint : label;
    }

    /// <summary>JsonUtility cannot serialize a bare List&lt;T&gt; at the root.</summary>
    [Serializable]
    public class ServerBookmarkBook
    {
        public List<ServerBookmark> entries = new List<ServerBookmark>();

        /// <summary>
        /// The server-registry this player browses, or empty for none. It lives here
        /// rather than in its own file because it is the same kind of fact as a
        /// bookmark — an address this machine was told about — and one file is one
        /// thing to lose. Absent from an older servers.json, JsonUtility leaves it
        /// empty, which is exactly "no registry configured".
        /// </summary>
        public string registryUrl = "";
    }

    /// <summary>
    /// Recently-joined servers, persisted as JSON next to the other stores.
    ///
    /// This is what makes the multiplayer screen read like a server browser without
    /// inventing a discovery protocol: the project deliberately has no Lobby/Relay
    /// (docs/MULTIPLAYER_TEMPLATE_AUDIT.md defers cloud session services), so there is no
    /// list to enumerate. A recents list is what direct-connect games actually ship, and
    /// it is honest — every row is somewhere this machine really connected.
    ///
    /// Follows SettingsStore/ProfileStore exactly: persistentDataPath JSON, an
    /// OverridePath test hook, a lazily-loaded cache, and a Changed event. Zero PlayerPrefs
    /// — this project has none anywhere.
    /// </summary>
    public static class ServerBookmarkStore
    {
        /// <summary>Test hook: when set, load/save use this absolute path instead.</summary>
        internal static string OverridePath;

        public const int MaxEntries = 12;

        static ServerBookmarkBook _current;

        static string FilePath => string.IsNullOrEmpty(OverridePath)
            ? Path.Combine(Application.persistentDataPath, "servers.json")
            : OverridePath;

        public static event Action<ServerBookmarkBook> Changed;

        /// <summary>
        /// Domain reload is disabled, so all three statics survive a play session:
        /// <see cref="Changed"/> keeps the previous session's multiplayer screen
        /// subscribed, <see cref="OverridePath"/> would redirect a real session's server
        /// list to a test file, and the cache would hide edits made on disk between runs.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Changed = null;
            OverridePath = null;
            _current = null;
        }

        public static ServerBookmarkBook Current
        {
            get
            {
                if (_current == null) _current = Load();
                return _current;
            }
        }

        public static ServerBookmarkBook Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var book = JsonUtility.FromJson<ServerBookmarkBook>(File.ReadAllText(FilePath));
                    if (book != null)
                    {
                        if (book.entries == null) book.entries = new List<ServerBookmark>();
                        // JsonUtility preserves nulls for malformed array elements, and the
                        // recents list dereferences every row — one null in servers.json
                        // would break the whole multiplayer screen.
                        book.entries.RemoveAll(e => e == null || string.IsNullOrWhiteSpace(e.address));
                        return book;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ServerBookmarkStore] Load failed: " + e.Message);
            }
            return new ServerBookmarkBook();
        }

        public static void Save(ServerBookmarkBook book)
        {
            if (book == null) return;
            if (book.entries == null) book.entries = new List<ServerBookmark>();
            if (book.entries.Count > MaxEntries)
                book.entries.RemoveRange(MaxEntries, book.entries.Count - MaxEntries);

            _current = book;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(book, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ServerBookmarkStore] Save failed: " + e.Message);
            }
            Changed?.Invoke(book);
        }

        /// <summary>
        /// The registry address the SERVERS tab queries. Friends type ONE address ever —
        /// this one — and everything after it is click-to-join. Empty means the browser
        /// has nothing to ask and says so.
        /// </summary>
        public static string RegistryUrl
        {
            get => Current.registryUrl ?? "";
            set
            {
                var book = Current;
                string next = (value ?? "").Trim();
                if (string.Equals(book.registryUrl ?? "", next, StringComparison.Ordinal)) return;
                book.registryUrl = next;
                Save(book);
            }
        }

        /// <summary>Insert or promote to the head of the list, trimmed to MaxEntries.</summary>
        public static void Remember(string address, ushort port, string label = null)
        {
            if (string.IsNullOrWhiteSpace(address)) return;

            var book = Current;
            var existing = Find(book, address, port);
            if (existing != null) book.entries.Remove(existing);

            var entry = existing ?? new ServerBookmark();
            entry.address = address.Trim();
            entry.port = port;
            if (!string.IsNullOrEmpty(label)) entry.label = label;
            entry.lastJoinedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            book.entries.Insert(0, entry);
            Save(book);
        }

        public static void Forget(string address, ushort port)
        {
            var book = Current;
            var existing = Find(book, address, port);
            if (existing == null) return;
            book.entries.Remove(existing);
            Save(book);
        }

        /// <summary>
        /// Record whether the last attempt actually connected, so the list can mark dead
        /// endpoints without removing them — a server being down is not a reason to forget it.
        /// </summary>
        public static void RecordResult(string address, ushort port, bool succeeded)
        {
            var book = Current;
            var existing = Find(book, address, port);
            if (existing == null) return;
            existing.lastJoinSucceeded = succeeded;
            Save(book);
        }

        /// <summary>Test hook: drops the cached instance so the next access reloads.</summary>
        internal static void ResetCache() => _current = null;

        static ServerBookmark Find(ServerBookmarkBook book, string address, ushort port)
        {
            if (book?.entries == null || string.IsNullOrEmpty(address)) return null;
            string wanted = address.Trim();
            foreach (var e in book.entries)
                if (e != null && e.address == wanted && e.PortValue == port) return e;
            return null;
        }
    }
}
