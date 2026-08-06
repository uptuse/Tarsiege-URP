# Playing Tarsiege with friends

How to get a game running on your Mac and let people on the same network join.
Everything below uses the built app at `Builds/Mac/Tarsiege.app`.

## The short version

One machine runs the game **and** plays (that's `host`). Everyone else joins as `client`
using that machine's IP address. Default port is **7979**.

## Start a host

Double-clicking the app starts a normal single-player sandbox — no one can join that.
To host, launch it from Terminal:

```
Builds/Mac/Tarsiege.app/Contents/MacOS/Tarsiege -role=host -port=7979
```

You play in that window like normal. Leave it running.

## Join as a friend

They need the same build of the app, then:

```
Tarsiege.app/Contents/MacOS/Tarsiege -role=client -address=192.168.1.42 -port=7979
```

Replace `192.168.1.42` with the host machine's local IP. To find it on the host:
**System Settings → Network → Wi-Fi → Details**, or in Terminal:

```
ipconfig getifaddr en0
```

Both `-role=client` and `-role client` work, and the flags are case-insensitive.

## Dedicated server (nobody plays on that machine)

```
Builds/Mac/Tarsiege.app/Contents/MacOS/Tarsiege -role=server -port=7979 -listen=0.0.0.0
```

`-listen=0.0.0.0` means "accept connections on every network interface", which is what
you want for LAN play. It's already the default, so you can leave it off.

## Sending the build to friends

Don't zip the app with Finder's "Compress" — it can mangle the app bundle. Use:

```
ditto -c -k --sequesterRsrc --keepParent Builds/Mac/Tarsiege.app ~/Desktop/Tarsiege.zip
```

Then share `Tarsiege.zip` via your cloud drive. It's about 2.6 GB.

## First launch on their Mac (important)

The app isn't signed by a developer Apple recognises, so macOS will refuse it the first
time. Tell your friends to do this **once**:

- Unzip, then **right-click (or Control-click) the app → Open**, and click **Open** in the
  dialog. Double-clicking will not offer that choice — the right-click matters.

If macOS still refuses ("damaged and can't be opened" — that's the quarantine flag from
the download, not real damage), run this once in Terminal:

```
xattr -dc ~/Downloads/Tarsiege.app
```

After that it launches normally, including from Terminal with the `-role` flags above.

## LAN checklist

- Everyone on the **same Wi-Fi / router**. This does not work over the internet yet —
  there's no relay or matchmaking, so a friend outside your network can't reach you
  without port forwarding.
- If a friend can't connect, the usual cause is the Mac firewall.
  **System Settings → Network → Firewall** → allow incoming connections for Tarsiege.
- Everyone must run the **same build**. Not "roughly the same version" — the same build.

## If someone's version doesn't match

They get refused at the door with the reason `protocol_version_mismatch`. That is
working as intended, not a bug: it means their copy of the game and yours disagree about
the rules, and letting them in would desync the match. If they send you something
unreadable instead, the reason is `approval_payload_malformed`. Either way: rebuild and
redistribute the app so everyone is on one binary.

## Rough edges to expect right now

- **Movement feels the ping.** Your input goes to the host and comes back before you see
  it. On the same Wi-Fi this is fine; over a slow link it feels rubbery. Client-side
  prediction is the next big piece of work and will fix this.
- **Someone leaving is safe.** A player disconnecting used to take the whole match down
  with them. It doesn't any more.
- **Bots are single-player only.** They don't currently spawn in a networked match.
- **If you die in a networked match, you stay dead.** Respawning works in single player,
  but not yet on a server — quit and relaunch to rejoin. Half the fix is in (the server
  does put you back on a spawn point); the other half is being reviewed.
- **Don't throw mines yet.** Skiing over a thrown mine can stop the match. Deployables you
  place from a *pack* (turrets, stations, sensors) are fine — it's specifically the mine on
  your weapon wheel. Single player is affected too.
- **Capture-the-flag has not been played end-to-end over the network yet.** Flags,
  stands and scoring all work offline; the networked path is untested, so treat a
  weird flag moment in a LAN game as new information rather than something you broke.
- Two people is well tested. Larger groups are not yet.

## Sanity check before inviting people

If something feels broken, run the built-in two-process check — it starts a server and a
client on your own machine and tells you whether the basics work:

```
Tools/smoke-two-process.sh --seconds 30
```

It prints `two-process smoke passed` and where it wrote its logs. If that fails, the
problem is the build, not your network.
