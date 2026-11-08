# Server ops runbook

For whoever runs a Let Gravity Wait server — the project owner, or a community host. If you just
want to *play*, you want `docs/HOWTO_PLAY_WITH_FRIENDS.md` instead.

Everything here works on any Ubuntu box. Google Cloud is used as the worked example
because the account setup is already written down (`Tools/infra/GCP_SETUP_RUNBOOK.md`),
but nothing below is GCP-specific.

---

## What you are actually running

One process. `LetGravityWaitServer` is the headless Linux build of Let Gravity Wait.
It has no window, no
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
/opt/tarsiege/LetGravityWaitServer -role=server -listen=0.0.0.0 -port=7979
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

## One command, or seven steps

Everything in *One-time setup* and *Updating* below is also automated, against Google
Cloud, by `Tools/infra/deploy-live.sh`:

```
cp Tools/infra/live.env.example Tools/infra/live.env   # fill in four owner decisions
Tools/infra/deploy-live.sh create --dry-run            # read it before you run it
Tools/infra/deploy-live.sh create                      # small VM, reserved IP, firewall
# paste the printed IP into live.env (PUBLIC_ADDRESS, REGISTRY_URL)
Tools/infra/deploy-live.sh provision                   # python3, nginx, service user
Tools/infra/deploy-live.sh push                        # Builds/Linux64 -> /opt/tarsiege
Tools/infra/deploy-live.sh install                     # units + nginx + logrotate
Tools/infra/deploy-live.sh status                      # systemd, registry health, UDP probe
```

The units and the nginx block it installs are rendered from
`Tools/infra/templates/`, and it **refuses** (exit 2) to render a unit carrying any of
the forbidden flags below — including one smuggled in through a value in `live.env`.
`Tools/infra/host-downloads.sh` publishes the client zips — to a Cloud Storage bucket by
default, deliberately *not* on the game box (see *Updating*).

`install` also puts a **watchdog** on the box: a systemd timer that every two minutes
checks that the unit is active and that UDP 7979 is actually bound, and writes the answer
where nginx serves it at `/health`.

```
Tools/infra/deploy-live.sh health          # 0 = up, 1 = down (or stale), and it says why
```

Anyone can open `http://YOUR.SERVER.IP:8080/health` in a phone browser: **200 with the
check's JSON** when the server is up, **503 with the reason** when it is not. It does not
restart anything — see *Is it actually up?* below.

Read this document anyway. The script automates the steps; it does not replace knowing
what they are, and every step below is the thing it is doing.

---

## One-time setup

### 1. Get a Linux box

Ubuntu 24.04 LTS, 2 vCPU, 2–4 GB RAM is plenty for a friends-scale server. On GCP that is
an `e2-small` or `e2-medium`; account setup is `Tools/infra/GCP_SETUP_RUNBOOK.md`.

**Turn off unattended upgrades on it.** Stock Ubuntu images ship with a timer that wakes
in the small hours, takes the CPU for an `apt` run and is entitled to restart services and
the network stack underneath whatever is running. On a 2 vCPU box hosting a live match
that is missed ticks and an unexplained mid-session disconnect; in a long soak it is a
hole in the result that nothing in the log explains.

```
sudo tee /etc/apt/apt.conf.d/99tarsiege-no-unattended-upgrades >/dev/null <<'EOF'
APT::Periodic::Update-Package-Lists "0";
APT::Periodic::Unattended-Upgrade "0";
Unattended-Upgrade::Enabled "false";
EOF
sudo systemctl disable --now unattended-upgrades.service apt-daily.timer apt-daily-upgrade.timer
```

`deploy-live.sh provision` does this for you. Security updates are still your job — run
`sudo apt-get update && sudo apt-get upgrade` **between** sessions, with a restart you
chose. A game server should not change underneath itself.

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
| `PlayerBuilder.BuildLinuxServer` | `Builds/Linux64/LetGravityWaitServer` |
| `PlayerBuilder.BuildMacClient` | `Builds/Mac/Let Gravity Wait.app` |
| `PlayerBuilder.BuildWindowsClient` | `Builds/Windows64/LetGravityWait.exe` |

Build the server and **both** clients from the same commit — see *Updating* below for why
that is not optional.

### 3. Ship the server up

```
ssh YOUR.SERVER.IP 'sudo mkdir -p /opt/tarsiege && sudo chown $USER /opt/tarsiege'
rsync -a --delete Builds/Linux64/ YOUR.SERVER.IP:/opt/tarsiege/
ssh YOUR.SERVER.IP 'chmod +x /opt/tarsiege/LetGravityWaitServer'
```

The missing execute bit is the most common reason a first run exits instantly.

### 4. Make it a service

Run it under systemd so it survives your SSH session, a crash and a reboot.

```
sudo useradd --system --home /opt/tarsiege --shell /usr/sbin/nologin tarsiege
sudo mkdir -p /var/log/tarsiege && sudo chown tarsiege /var/log/tarsiege
sudo chown -R $USER:tarsiege /opt/tarsiege && sudo chmod -R g+rwX /opt/tarsiege
```

Note who owns `/opt/tarsiege`: **you**, with the service account as the group. Not the
service account outright. If the directory belongs to `tarsiege`, the `rsync` in
*Updating* runs as your login user and fails with a permission error that reads like an
SSH problem. The group write bit is what the server itself needs — Unity puts
`persistentDataPath` under the service account's home, which is this directory.

`/etc/systemd/system/tarsiege.service`:

```ini
[Unit]
Description=Let Gravity Wait dedicated server
After=network-online.target
Wants=network-online.target
# A crash loop should be loud, not invisible: give up after 5 restarts in 5 minutes so
# `systemctl status` shows "failed" instead of a server that is permanently half-alive.
# These two live in [Unit]. systemd documents them nowhere else; in [Service] they are
# at best a deprecated compatibility spelling, and a rate limit that was quietly ignored
# looks exactly like one that was never asked for.
StartLimitBurst=5
StartLimitIntervalSec=300

[Service]
Type=simple
User=tarsiege
WorkingDirectory=/opt/tarsiege
# READ THIS LINE BEFORE ENABLING. No -autoQuitSeconds, no -tracePath, no -sim* flags.
ExecStart=/opt/tarsiege/LetGravityWaitServer -role=server -listen=0.0.0.0 -port=7979 \
          -logFile /var/log/tarsiege/server.log
# on-failure, not always: a clean exit(0) is a decision somebody made, and restarting it
# hides the decision. A crash is a nonzero exit and is what you want brought back.
Restart=on-failure
RestartSec=5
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
Description=Let Gravity Wait server registry
After=network-online.target
Wants=network-online.target
StartLimitBurst=5
StartLimitIntervalSec=300

[Service]
Type=simple
User=tarsiege
# /opt, NOT the `~/tarsiege-services` DEPLOY.md uses. That path is written for the
# `nohup` version, run as you; this unit sets ProtectHome=true, which makes every home
# directory invisible to the process, so a copy under `~` would simply not be there.
WorkingDirectory=/opt/tarsiege-services
# Loopback-only by design. nginx on :8080 is the public face; this must never bind
# a public interface, because it has no authentication and no TLS.
ExecStart=/usr/bin/python3 -m registry --port 8477 --require-dedicated --reject-loopback
Restart=on-failure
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

### Is it actually up?

The failure that costs you an evening is not a crash — it is a crash **nobody noticed**.
`Restart=on-failure` with `StartLimitBurst=5/300s` means five crashes in five minutes puts
the unit in `failed` and it stays there, correctly and silently, until a human looks.

So `deploy-live.sh install` also installs a watchdog: `tarsiege-watchdog.timer` fires
every two minutes and asks two questions.

1. Does systemd say `tarsiege` is `active`?
2. Is anything actually listening on UDP 7979 (`ss -lun`)?

The second is the one that earns its keep. A unit can be `active` while the game has
wedged without ever binding, and "systemctl says it's running" is exactly the reassurance
that wastes an hour.

It writes the answer to `/var/www/health`, which nginx serves at `/health`:

```
Tools/infra/deploy-live.sh health
curl -i http://YOUR.SERVER.IP:8080/health
```

- **200** and a small JSON blob — the unit is active and the port is bound, as of
  `checked_at`.
- **503** and a reason — it is not, and the body says which of the two checks failed.
- **stale** — `deploy-live.sh health` also fails if the page is more than ten minutes old,
  because a green page nobody has refreshed since the timer died is the one way a health
  check lies.

Send that URL to whoever asks "is the server up?". It needs no SSH, no `gcloud` and no
laptop, which is the entire point: it answers from a phone.

**It never restarts anything, and that is deliberate.** A watchdog that restarted the
service would erase the `failed` latch — turning a loud, diagnosable "it crashed five
times, come and look" into a machine that flaps forever and never says why. The watchdog's
job is to make the failure visible; deciding what to do about it is yours. Read
`journalctl -u tarsiege` before you restart anything.

`journalctl -u tarsiege-watchdog` is the watchdog's own log; every failed check is written
there at error level.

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
   It writes `Artifacts/dist/<commit>/Let-Gravity-Wait-Mac.zip` and
   `Let-Gravity-Wait-Windows.zip`, each
   with a `BUILD_INFO.txt` naming the commit and protocol version. It **refuses** (exit 2)
   if either build is missing or if `Assets/Scripts` has uncommitted changes — that
   refusal is the same content-hash honesty the approval gate enforces, moved earlier.
4. Publish both zips where players can reach them:
   ```
   Tools/infra/host-downloads.sh push
   ```
   It uploads both to a Cloud Storage bucket (`DOWNLOADS_BUCKET` in `live.env`, or one
   derived from your project id), proves the URLs answer, and prints a message you can
   paste to your players.

   **Not on the game box.** Each zip is about a gigabyte. Sixty-four people pulling one
   each in the window before a match, over the same network card the UDP game traffic
   uses, is the loudest thing on that link at the worst possible moment. The old
   behaviour is still there as `--on-server`, and it warns you every time. Details and
   the by-hand commands: `Tools/infra/serve-downloads.md`.
5. Tell people to re-download **before** you restart the server. The window between
   restarting and everyone updating is a window of refusals.
6. Ship and restart:
   ```
   rsync -a --delete Builds/Linux64/ YOUR.SERVER.IP:/opt/tarsiege/
   ssh YOUR.SERVER.IP 'chmod +x /opt/tarsiege/LetGravityWaitServer && sudo systemctl restart tarsiege'
   ```
   or `Tools/infra/deploy-live.sh update`, which does the same three things and prints
   the redistribution warning again on its way past.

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

That figure is written against the shape named in step 1: on GCP, `e2-medium` (2 vCPU /
4 GB) is about $24/month of compute, and it is what `Tools/infra/live.env.example`
defaults to for exactly that reason. The next shape up, `e2-standard-4`, is roughly
$98/month — a defensible choice if a busy evening starts missing ticks, and four times
the bill, which is why it is a decision rather than a default.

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
| Server exits immediately on first run | missing execute bit — `chmod +x /opt/tarsiege/LetGravityWaitServer` |
| Server vanished after a while, no crash in the log | `-autoQuitSeconds` in the `ExecStart` line |
| Server was fine, now restarts constantly | `journalctl -u tarsiege` — read the last run before the loop, not the loop |
| Nobody noticed the server was down for an hour | nothing was watching. `deploy-live.sh health`, and hand that URL out |
| `/health` says 200 but nobody can join | check `checked_at` in the body — if it is old, `tarsiege-watchdog.timer` has stopped and you are reading a green light from the past |
| Server disappeared overnight, nothing in the log | unattended-upgrades restarted it or the box. See *One-time setup* step 1 |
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
- `Tools/infra/deploy-live.sh` — this document, automated against GCP
- `Tools/infra/host-downloads.sh` — publishes the client zips (bucket by default)
- `Tools/infra/serve-downloads.md` — where to put the client zips, and why not on the box
- `Tools/release/package-clients.sh` — makes the zips, refuses to make dishonest ones
