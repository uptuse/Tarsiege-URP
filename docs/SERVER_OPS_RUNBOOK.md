# Server ops runbook

For whoever runs a Tarsiege server — the project owner, or a community host. If you just
want to *play*, you want `docs/HOWTO_PLAY_WITH_FRIENDS.md` instead.

Everything here works on any Ubuntu box. Google Cloud is used as the worked example
because the account setup is already written down (`Tools/infra/GCP_SETUP_RUNBOOK.md`),
but nothing below is GCP-specific.

---

## What you are actually running

One process. `TarsiegeServer` is a headless Linux build of the game with no window, no
renderer and no local player. It holds the authoritative match: every client sends input,
the server decides what happened, and sends the result back.

**It is stateless between matches.** There is no database, no save file, no player
accounts, no persisted scores. When a match ends the next one starts from the same fixed
content. This is the single most useful fact in this document, and it shows up twice more
below: there is nothing to back up, and rollback is "run the old binary again".

Optionally there is a **second, much smaller process** — the registry — which is just a
list of servers so players can click a name instead of typing an IP. It is equally
stateless: restarting it empties the list, and every live server re-announces itself
within about half a minute.

---

## Ports

| Port | Protocol | Direction | What it is | Required? |
|---|---|---|---|---|
| 7979 | **UDP** | inbound | the game itself | yes |
| 8080 | **TCP** | inbound | the server list (nginx, in front of the registry) | only if you run a registry |
| 8477 | TCP | **loopback only** | the registry daemon itself | never expose this |
| 22 | TCP | inbound | SSH, so you can administer the box | yes, ideally IP-restricted |

Two things people get wrong here, every time:

- **The game port is UDP, not TCP.** A firewall rule that opens "port 7979" as TCP opens
  nothing useful. Cloud consoles default to TCP.
- **8477 must never face the internet.** The registry daemon has no authentication and no
  TLS, and refuses to bind anything but loopback for exactly that reason. nginx on 8080 is
  how it gets a public face. See `Tools/services/registry/DEPLOY.md`.

Most cloud providers have *two* firewalls — one on the account/VPC and one on the machine
(`ufw`). If you can see both, set both.

---

## The production launch line

This is the whole thing:

```
/opt/tarsiege/TarsiegeServer -role=server -listen=0.0.0.0 -port=7979
```

`-listen=0.0.0.0` means "accept connections on every network interface" and `-port=7979`
is the default anyway — both are written out because an ops runbook that relies on
defaults is a runbook that stops being true when a default changes.

To have the server appear in the in-game server browser, add the discovery flags (all
optional, and all covered in `Tools/services/registry/DEPLOY.md`):

```
  -registryUrl=http://YOUR.SERVER.IP:8080 \
  -serverId=my-server-01 \
  -serverName="My Server" \
  -publicAddress=YOUR.SERVER.IP \
  -region=eu-west
```

**No `-registryUrl` means the server is not listed anywhere.** That is the entire
private-server mechanism — it never speaks to a registry, so nothing can list it. There is
no "private" checkbox because there is nothing to ask a registry to keep quiet about.

### `-publicAddress` — why you have to say it

The server binds `0.0.0.0` and genuinely cannot see what the network put in front of it.
It has no way to learn its own public IP, so it asks you rather than guessing wrong and
publishing an address nobody can dial. Put the address your players type — usually the
VM's public IP.

Corollary: if you move the box, or the provider re-assigns the address, this flag is the
thing that goes stale. Nothing will warn you; the listing will simply stop working while
direct-IP joins keep succeeding.

---

> ## ⚠ FORBIDDEN IN PRODUCTION
>
> These flags exist for tests and evidence runs. On a live server they range from
> "misleading" to "your server disappears at 3am and nobody knows why".
>
> | Flag | What it does to a live server |
> |---|---|
> | `-autoQuitSeconds=N` | **Kills the server after N seconds.** This is the number-one operator footgun. It is how the automated soaks stop themselves, and it will silently end your community's evening. Never set it. `0` (the default) means "run until asked to stop". |
> | `-tracePath=…` | Turns on the NDJSON trace recorder, which writes a line per network event to disk forever. Fills the disk, costs frame time. The recorder only installs at all when this is set — leave it unset and it does not exist. |
> | `-simDelayMs=N` | Adds fake network delay. Your players will feel it and blame their ISP. |
> | `-simJitterMs=N` | Adds fake jitter. Same. |
> | `-simLossPercent=N` | Throws away N% of packets on purpose. Same. |
> | `-simLossInterval=N` | Drops every Nth packet on purpose. Same. |
>
> Also, on the **build** side rather than the launch side: `TARSIEGE_DEV_BUILD` must be
> **unset** and `-development` must not be passed when you build anything a human will
> play. A development player carries the profiler, deep stack traces and unstripped
> logging, and costs measurable framerate. Check your shell before a release build:
>
> ```
> env | grep TARSIEGE_DEV_BUILD     # expect no output
> ```
>
> None of these six flags is dangerous by accident — every one has to be typed. The risk
> is a systemd unit copy-pasted from a test invocation. Read your `ExecStart` line before
> you enable it.

---

## One-time setup

### 1. Get a Linux box

Ubuntu 24.04 LTS, 2 vCPU, 2–4 GB RAM is plenty for a friends-scale server. On GCP that is
an `e2-small` or `e2-medium`; account setup is `Tools/infra/GCP_SETUP_RUNBOOK.md`.

> `Tools/infra/gcp-vm.sh` is **not** this. That script provisions a throwaway 32-vCPU
> load-test VM and deletes it afterwards; its defaults (`c2d-standard-32`) would cost
> roughly a hundred times what a live game server does. Use it for load tests, create the
> live server by hand or with your provider's console.

Open the ports from the table above, on both firewalls.

### 2. Build on the Mac, run on Linux

Builds are made on the Mac and executed on Linux. Three entry points, all in
`Assets/Scripts/Editor/Build/PlayerBuilder.cs`:

| Entry point | Output |
|---|---|
| `PlayerBuilder.BuildLinuxServer` | `Builds/Linux64/TarsiegeServer` |
| `PlayerBuilder.BuildMacClient` | `Builds/Mac/Tarsiege.app` |
| `PlayerBuilder.BuildWindowsClient` | `Builds/Windows64/Tarsiege.exe` |

Build the server and **both** clients from the same commit — see *Updating* below for why
that is not optional.

### 3. Ship the server up

```
ssh YOUR.SERVER.IP 'sudo mkdir -p /opt/tarsiege && sudo chown $USER /opt/tarsiege'
rsync -a --delete Builds/Linux64/ YOUR.SERVER.IP:/opt/tarsiege/
ssh YOUR.SERVER.IP 'chmod +x /opt/tarsiege/TarsiegeServer'
```

The missing execute bit is the most common reason a first run exits instantly.

### 4. Make it a service

Run it under systemd so it survives your SSH session, a crash and a reboot.

```
sudo useradd --system --home /opt/tarsiege --shell /usr/sbin/nologin tarsiege
sudo mkdir -p /var/log/tarsiege && sudo chown tarsiege /var/log/tarsiege /opt/tarsiege
```

`/etc/systemd/system/tarsiege.service`:

```ini
[Unit]
Description=Tarsiege dedicated server
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=tarsiege
WorkingDirectory=/opt/tarsiege
# READ THIS LINE BEFORE ENABLING. No -autoQuitSeconds, no -tracePath, no -sim* flags.
ExecStart=/opt/tarsiege/TarsiegeServer -role=server -listen=0.0.0.0 -port=7979 \
          -logFile /var/log/tarsiege/server.log
Restart=always
RestartSec=5
# A crash loop should be loud, not invisible: give up after 5 restarts in 5 minutes so
# `systemctl status` shows "failed" instead of a server that is permanently half-alive.
StartLimitBurst=5
StartLimitIntervalSec=300
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=true
ReadWritePaths=/var/log/tarsiege /opt/tarsiege

[Install]
WantedBy=multi-user.target
```

Add the discovery flags to `ExecStart` if you are running a registry.

```
sudo systemctl daemon-reload
sudo systemctl enable --now tarsiege
```

### 5. Optionally, the server list

`Tools/services/registry/DEPLOY.md` is the ~5-minute runbook and the authority — copy the
`Tools/services` folder up, run `python3 -m registry --port 8477 --require-dedicated
--reject-loopback`, put nginx in front on 8080. The protocol itself is
`docs/DISCOVERY_PROTOCOL.md`; read its §11 before you expose anything.

To run the daemon as a service instead of `nohup`,
`/etc/systemd/system/tarsiege-registry.service`:

```ini
[Unit]
Description=Tarsiege server registry
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=tarsiege
WorkingDirectory=/opt/tarsiege-services
# Loopback-only by design. nginx on :8080 is the public face; this must never bind
# a public interface, because it has no authentication and no TLS.
ExecStart=/usr/bin/python3 -m registry --port 8477 --require-dedicated --reject-loopback
Restart=always
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=true

[Install]
WantedBy=multi-user.target
```

nginx, per `DEPLOY.md`, in `/etc/nginx/sites-available/tarsiege`:

```nginx
server {
  listen 8080;
  location / {
    proxy_pass http://127.0.0.1:8477;
    proxy_set_header X-Forwarded-For $remote_addr;
  }
}
```

```
sudo ln -sf /etc/nginx/sites-available/tarsiege /etc/nginx/sites-enabled/tarsiege
sudo nginx -t && sudo systemctl reload nginx
sudo systemctl enable --now tarsiege-registry
```

---

## Day-to-day

| Want | Command |
|---|---|
| start | `sudo systemctl start tarsiege` |
| stop | `sudo systemctl stop tarsiege` |
| restart (kicks everyone) | `sudo systemctl restart tarsiege` |
| is it up? | `sudo systemctl status tarsiege` |
| supervision log (starts, crashes, restarts) | `journalctl -u tarsiege -n 200 --no-pager` |
| the game's own log | `tail -f /var/log/tarsiege/server.log` |
| is the port actually open? | `sudo ss -ulnp \| grep 7979` |
| is the registry answering? | `curl -s http://YOUR.SERVER.IP:8080/v1/health` |

The two logs answer different questions. `journalctl` tells you whether systemd started
the process and whether it died; `server.log` is what the game itself printed. A server
that "won't start" is nearly always visible in the first and a server that "acts strange"
in the second.

There is no in-game admin console, no RCON and no way to kick a player. Restarting the
service is the only lever, and it ends the match for everyone.

### Log rotation

`server.log` grows without bound. `/etc/logrotate.d/tarsiege`:

```
/var/log/tarsiege/*.log {
    weekly
    rotate 4
    compress
    missingok
    notifempty
    copytruncate
}
```

`copytruncate` matters — the server holds the file open and will keep writing to a
renamed inode otherwise.

---

## Updating

**Rebuild the server and both clients from the same commit, and redistribute all three
together.** Not "roughly the same version" — the same commit.

### Why

When a client connects it sends a small approval payload carrying the protocol version and
a hash of the game content. The server compares both against its own and refuses anything
that disagrees, with a named reason:

- `protocol_version_mismatch` — the two builds disagree about the rules of the game
- `content_hash_mismatch` — same rules, different content
- `approval_payload_malformed` — the client sent something unreadable

This is not a bug to work around. Letting a mismatched client in would desync the match in
a way nobody could diagnose afterwards. The refusal is the feature; the operator's job is
to make sure it never fires, by never shipping a client from a different tree than the
server.

### The procedure

1. Commit everything. Uncommitted source is a build nobody can reproduce.
2. Build all three: `BuildLinuxServer`, `BuildMacClient`, `BuildWindowsClient`.
3. Package the clients:
   ```
   Tools/release/package-clients.sh
   ```
   It writes `Artifacts/dist/<commit>/Tarsiege-Mac.zip` and `Tarsiege-Windows.zip`, each
   with a `BUILD_INFO.txt` naming the commit and protocol version. It **refuses** (exit 2)
   if either build is missing or if `Assets/Scripts` has uncommitted changes — that
   refusal is the same content-hash honesty the approval gate enforces, moved earlier.
4. Upload both zips somewhere players can reach them —
   `Tools/infra/serve-downloads.md`.
5. Tell people to re-download **before** you restart the server. The window between
   restarting and everyone updating is a window of refusals.
6. Ship and restart:
   ```
   rsync -a --delete Builds/Linux64/ YOUR.SERVER.IP:/opt/tarsiege/
   ssh YOUR.SERVER.IP 'chmod +x /opt/tarsiege/TarsiegeServer && sudo systemctl restart tarsiege'
   ```

Keep the previous `Builds/Linux64/` directory and the previous zips until the new build
has survived an evening.

---

## Backup and rollback

**There is nothing to back up.** No database, no save files, no accounts, no persisted
match history. The server is a pure function of the build plus whatever the players are
doing right now. If the machine burns down you lose the machine, not the game.

Which makes rollback trivial and worth stating plainly: **rollback is re-deploying the
previous build.** Copy the old `Builds/Linux64/` back up, restart the service, and tell
players to re-download the matching client zip — the one whose `BUILD_INFO.txt` names the
same commit. There is no migration and no state to reconcile, because there is no state.

The only things worth keeping a copy of are the two systemd units, the nginx block, and
the `Artifacts/dist/<commit>/` zips for whatever build is currently live. All four fit in
an email to yourself.

---

## What it costs

For a small friends-scale server left running continuously, a 2 vCPU / 2–4 GB Ubuntu VM
plus its disk and a modest amount of egress lands in the **rough order of $15–25/month
equivalent** at a major cloud provider's on-demand list price. The registry and nginx ride
on the same box for free — one box, two processes, one bill.

Three ways that number moves:

- **Don't leave it up when nobody plays.** Stopping the VM between sessions cuts compute
  to zero and leaves only the disk. This is the single biggest lever and it costs one
  console click.
- **Egress is the variable.** Compute is fixed; bandwidth scales with how many people play
  for how long. A handful of friends is negligible; a busy public server is not.
- **A new GCP account's free credit covers months of this.** See
  `Tools/infra/GCP_SETUP_RUNBOOK.md`, including its billing-alarm step — set that up.

This is a back-of-envelope figure for one small server, deliberately not a number this
document promises to keep accurate. The real modelling tool is
`Tools/release/cost_model.py`, which takes measured scale inputs and operator-supplied
provider prices; use it when you care about a fleet rather than a friend group.

---

## When something is wrong

| Symptom | Almost always |
|---|---|
| Nobody can connect, server looks fine | UDP 7979 not open (opened as TCP, or only on one of the two firewalls) |
| Server exits immediately on first run | missing execute bit — `chmod +x /opt/tarsiege/TarsiegeServer` |
| Server vanished after a while, no crash in the log | `-autoQuitSeconds` in the `ExecStart` line |
| Server was fine, now restarts constantly | `journalctl -u tarsiege` — read the last run before the loop, not the loop |
| A specific player is refused, others fine | that player has an old download; check the reason in the log against the *Updating* table |
| Everyone is refused after an update | you restarted the server before redistributing clients |
| Server doesn't appear in the browser | missing `-registryUrl`/`-serverId`/`-publicAddress`, or TCP 8080 closed. Check `curl http://YOUR.SERVER.IP:8080/v1/health` from your own machine |
| It appears in the browser but JOIN fails | `-publicAddress` is wrong or stale — a listing is a claim the registry never verified |
| Disk full | `-tracePath` in the `ExecStart` line, or no log rotation |

Before you invite people to a fresh box, run the two-process check on your own machine —
it starts a real server and a real client and tells you whether the basics work:

```
Tools/smoke-two-process.sh --seconds 30
```

If that fails, the problem is the build, not your network.

## See also

- `docs/HOWTO_PLAY_WITH_FRIENDS.md` — hand this to players
- `Tools/services/registry/DEPLOY.md` — the registry, in detail
- `docs/DISCOVERY_PROTOCOL.md` — what the registry promises and does not
- `Tools/infra/GCP_SETUP_RUNBOOK.md` — one-time cloud account setup
- `Tools/infra/serve-downloads.md` — where to put the client zips
- `Tools/release/package-clients.sh` — makes the zips, refuses to make dishonest ones
