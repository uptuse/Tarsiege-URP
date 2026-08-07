# Playing Tarsiege with friends

How to get a game running and let people join — on your own network, or over the
internet. Everything below uses the built app at `Builds/Mac/Tarsiege.app`.

Two ways to play with people who are **not** on your Wi-Fi: forward a port on your
router, or rent a small Linux box and run the dedicated server there. Both are near the
bottom of this page. There is no matchmaking or lobby list — you give people an address,
they type it in.

## The short version

One machine runs the game **and** plays (that's `host`). Everyone else joins as `client`
using that machine's IP address. Default port is **7979**.

> **Weapon switching works over the network now. Choosing your own loadout does not.**
> Everyone spawns with the same server-chosen kit — Spinfusor, Chaingun, RepairTool — and
> you can switch freely between those three in a networked game: the server sees the
> switch and fires the weapon you actually selected. What is still fixed is the KIT
> itself. There is no loadout screen in a networked match, and picking your own weapons
> needs authoritative weapon state that has not shipped yet (D-6). Offline play is
> unaffected — it has always had the full loadout.
>
> One honest caveat while you play: your client shows the slot you ASKED for, not the one
> the server granted. They agree in practice, but a switch the server refuses (no ammo,
> mid-reload, dead) can leave your HUD briefly optimistic. Closing that is D-6's job.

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

## Joining from inside the game

You don't have to use Terminal to join. Launch the app normally, and on the main menu
press **MULTIPLAYER**: type the address and port into the two fields and press **JOIN**
(or **HOST** to run the game on your own machine). Addresses you have connected to before
come back as a recents list, so you type a friend's server once. The Terminal flags above
do the same thing and are handy for a dedicated server that should start unattended.

## Hosting from your own machine (the classic way)

Unzip the download and you get two things side by side: **Tarsiege.app** and
**Tarsiege Server.command**. Double-click the `.command` and you are hosting.

A terminal window opens and prints your LAN address, the port, and where the log is going.
**That window IS the server** — close it, or press Ctrl-C in it, and the server stops.
Nothing keeps running in the background afterwards.

Then start the game normally (double-click the app) and join your own address, or let
friends join it.

If you prefer a one-liner, it is the same thing:

```
Builds/Mac/Tarsiege.app/Contents/MacOS/Tarsiege -role=server -listen=0.0.0.0 -port=7979
```

**What this actually is, because it matters.** This starts a real **dedicated server**
process on your Mac — the same program that runs on a rented Linux box, same flags, same
architecture. It is *not* a "listen host" where one player's game also acts as everyone
else's server; Tarsiege deliberately does not have one of those, because a player's frame
rate should never be everyone's tick rate. So the only difference between hosting here and
renting a VPS is which machine the process runs on.

To appear in the in-game **SERVERS** list, set three things in a Terminal before launching
(all optional — with none of them the server simply is not listed anywhere):

```
export TARSIEGE_REGISTRY_URL=http://YOUR.REGISTRY.IP:8080
export TARSIEGE_PUBLIC_ADDRESS=203.0.113.10        # what friends dial — your public IP
export TARSIEGE_SERVER_NAME="Jason's Server"
open "Tarsiege Server.command"
```

`TARSIEGE_PORT` overrides the port if 7979 is busy.

Friends on your own Wi-Fi can join immediately. **Friends elsewhere need UDP 7979
forwarded to this Mac** — that is the next section, and the CGNAT caveat there applies
exactly the same way. If port forwarding is not possible for you, the rented-server path
below is the answer.

## Over the internet, option 1: forward a port on your router

Play from your own Mac; friends connect to your home's public address.

1. On the host Mac, find its **local** IP: `ipconfig getifaddr en0`.
2. In your router's admin page (usually http://192.168.1.1), find **Port Forwarding** and
   add one rule: external port **7979**, internal port **7979**, protocol **UDP**,
   destination the local IP from step 1. UDP matters — this game does not use TCP.
3. Find your **public** IP: visit https://whatismyipaddress.com on the host Mac.
4. Allow the game through the Mac firewall: **System Settings → Network → Firewall →
   Options** → allow incoming connections for Tarsiege. (If the firewall is off, skip it.)
5. Start the host (`-role=host -port=7979`, or the HOST button) and give friends the
   public IP. They put it in the JOIN screen with port 7979.

**The honest caveat: this does not work for everyone.** Many internet providers put you
behind their own router as well as yours (it's called CGNAT). The tell: your router's own
status page shows a WAN address starting `100.64.` – `100.127.`, `10.`, or `192.168.`, and
it does **not** match what whatismyipaddress showed you. If those two disagree, port
forwarding cannot work no matter how you configure it — use option 2 instead. The other
common failure is a provider that blocks inbound traffic outright; if the forward looks
right and nobody can connect, assume that and move to option 2.

Also worth knowing: your public IP usually changes every few days, so re-check it before
each session.

## Over the internet, option 2: rent a small Linux server (recommended)

Nobody plays on this machine — it only runs the match, so everyone has the same ping and
nobody has to leave a computer on. Any small cloud VM works; the cheapest tier at any
provider is enough for a handful of players.

1. Build the Linux dedicated server on your Mac:
   `Tools/build-multiplayer.sh server` → `Builds/Linux64/` (about 230 MB).
2. Rent a Linux VM (Ubuntu is a safe pick). You get an IP address and an SSH login.
3. Copy the build up:
   `scp -r Builds/Linux64 user@YOUR.SERVER.IP:~/tarsiege`
4. Open the port in the provider's firewall panel: allow **UDP 7979** inbound. Most
   providers also have a per-VM firewall — do both if you see both. If the VM runs `ufw`:
   `sudo ufw allow 7979/udp`.
5. SSH in and start it:
   ```
   chmod +x ~/tarsiege/TarsiegeServer
   ~/tarsiege/TarsiegeServer -role=server -listen=0.0.0.0 -port=7979 -logFile ~/tarsiege/server.log
   ```
   Add `nohup ... &` (or run it inside `screen`/`tmux`) so it keeps running after you log
   out.
6. Everyone — including you — joins that IP on port 7979 from the JOIN screen.

The server needs no graphics card and no display. If it exits immediately, read
`~/tarsiege/server.log`; the usual cause is a missing execute bit from step 5.

## The server list (so nobody types an IP twice)

With a registry running, your servers show up in a list inside the game and friends click
a name instead of copying an address. They type **one** address ever — the registry's —
and everything after that is click-to-join.

**Run the registry** on the same VPS as your dedicated server:
`Tools/services/registry/DEPLOY.md` is the ~5-minute runbook (copy the folder, run
`python3 -m registry`, put nginx in front, open TCP 8080). Python 3 only, nothing to
install.

**Point your server at it** — four extra flags on the server you are already running:

```
-registryUrl=http://YOUR.SERVER.IP:8080 -serverId=my-server-01 \
-serverName="My Server" -publicAddress=YOUR.SERVER.IP
```

`-publicAddress` is the address friends dial: the VPS IP you already know. The server
cannot work it out for itself — it binds `0.0.0.0` and cannot see what the network put in
front of it — so it asks you rather than guessing wrong.

**Friends**: main menu → MULTIPLAYER → put the registry address in the **Registry** field
→ **REFRESH** → click **JOIN** on a server. The field is remembered, so that is a
one-time step.

Three honest notes:

- **No `-registryUrl` means the server is not listed at all.** That is the whole "private
  server" mechanism — it never tells anyone it exists. There is no checkbox because there
  is nothing to ask a registry to keep quiet about.
- **Only dedicated servers appear.** A game you host from inside the app is not listed;
  the browser is for real servers people can join at any time.
- **A listing is a claim, not a promise.** The registry has never dialled the servers it
  lists, so a row can be stale — clicking JOIN is what proves a server is really there.
  Rows your build cannot join are greyed out with their version number rather than hidden.

Servers stop being listed about 90 seconds after they go quiet, and a registry restart
empties the list until each server checks in again (about 30 seconds).

## Sending the build to friends

Don't zip the app with Finder's "Compress" — it can mangle the app bundle. Use:

```
ditto -c -k --sequesterRsrc --keepParent Builds/Mac/Tarsiege.app ~/Desktop/Tarsiege.zip
```

Then share `Tarsiege.zip` via your cloud drive. The app is 2.6 GB on disk and the zip
is about 1.0 GB, so it uploads faster than you expect.

The zip built by the project (`Builds/Dist/Tarsiege-<commit>.zip`) already contains a
folder holding **both** `Tarsiege.app` and `Tarsiege Server.command`, so anyone who
unzips it can host without being sent a second file. Keep the two together — the
launcher looks for the app beside itself and says so plainly if it has been moved.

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

- Everyone on the **same Wi-Fi / router** — or use one of the two internet options above.
  There is no relay and no matchmaking, so someone outside your network needs either a
  forwarded port or a rented server; they cannot "find" your game.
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
- **Dying and respawning work.** You come back at your base with full health after about
  three seconds, and you can move, jet and shoot straight away. Your health bar shows the
  server's real number — damage you take and healing you get are the authoritative
  values, not a local guess, and someone joining part-way through sees everyone's true
  health rather than a full bar. You respawn *inside* your base, so your first step may be
  into a wall — jet over it.
- **Mines are safe again.** Skiing over a thrown mine used to be able to stop the match.
  It doesn't any more; mines and pack deployables are both fine to use.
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
