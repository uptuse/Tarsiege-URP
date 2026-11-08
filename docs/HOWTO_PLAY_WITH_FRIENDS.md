# Playing Let Gravity Wait with friends

Four steps: download, open, type in an address, press JOIN. That's the whole thing.

If you are the person *running* the server, you want `docs/SERVER_OPS_RUNBOOK.md`
instead — this page is for everyone else.

---

## 1. Get the download

Whoever is running the server will send you a link to one of two files:

- **Let-Gravity-Wait-Mac.zip** — for a Mac
- **Let-Gravity-Wait-Windows.zip** — for a Windows PC

They're about a gigabyte each, so start the download before you need it — not five
minutes before everyone's meant to be playing.

Get the one for your computer. Unzip it wherever you like — Desktop is fine. Inside
you'll find the game and a small text file called `BUILD_INFO.txt`; ignore that for now,
it's only useful if something goes wrong later.

**Everyone playing together needs the same download.** Not "a recent one" — the same one.
If your friend sends you a new link, take it, even if you already have the game.

## 2. Open it

**On Windows:** double-click **LetGravityWait.exe**.

Windows may show a blue "Windows protected your PC" box the first time. That appears for
any program that isn't from a big company, and it's expected here. Click **More info**,
then **Run anyway**.

**On a Mac:** the first time only, **right-click** (or Control-click) the
**Let Gravity Wait** app and
choose **Open**, then click **Open** in the box that appears. Plain double-clicking won't
offer that choice — the right-click is the trick. After that, double-clicking works
normally forever.

If the Mac instead says the app is *"damaged and can't be opened"*, it isn't damaged —
that's a label macOS puts on things downloaded from the internet. Open the **Terminal**
app, paste this line, and press Return:

```
xattr -dc ~/Downloads/Let\ Gravity\ Wait.app
```

(Change the path if you unzipped it somewhere other than Downloads.) Then open it again.

## 3. Go to the Multiplayer screen

From the main menu, press **MULTIPLAYER**.

You'll see two ways in. Use whichever one your friend gave you.

### A: they sent you an address

Type it into the **Address** box, put the number after the colon into the **Port** box,
and press **JOIN**.

So if you were sent `203.0.113.10:7979` — Address is `203.0.113.10`, Port is `7979`.
If they only gave you an address with no colon, leave the Port box as it is.

### B: they sent you a server list link

If what you were sent starts with `http://`, that's a server list — it means you'll never
have to type an address again.

Put it in the **Registry** box, press **REFRESH**, and their server appears in the list
below with a **JOIN** button next to it. Click it.

You only do this once. The box remembers what you typed, and so does the list of servers
you've joined before — next time, it's one click.

## 4. Play

That's it. You're in.

---

## When it doesn't work

Work down this list in order. The first three cover almost everything.

**The game tells you why it was refused — read the red box.** When a JOIN is turned away,
the multiplayer screen shows what happened in plain English and what to do about it. Under
that, in small grey text, is a *reason code* like `content_hash_mismatch`. You don't need
to understand it; if the plain English didn't help, send that code to whoever runs the
server and they will know exactly what happened.

**"It just sits there" / nothing happens when you press JOIN.**
Nine times out of ten the server isn't running yet. Ask the person hosting to check —
they may have a status link (something ending in `/health`) that answers in one tap.
The game doesn't find servers by itself and there's no matchmaking — if the address is
wrong or the server is off, JOIN has nothing to talk to.

**"Your game doesn't match this server" / anything mentioning a version or a mismatch.**
Your copy of the game and theirs are different builds. This is deliberate: the server
turns away anyone whose game doesn't exactly match, because letting you in would break
the match for everybody in a way nobody could work out afterwards.

The fix is always the same — **ask for a fresh download link and re-download.** Delete
the old copy so you don't open it by mistake.

To check what you have, open `BUILD_INFO.txt` from your unzipped folder and compare the
`commit` line with your friend's. If they don't match, that's your answer.

Three reason codes mean this, all with the same fix:

- `protocol_version_mismatch` — the two games disagree about the rules
- `content_hash_mismatch` — same rules, different game content
- `approval_payload_malformed` — your game sent something the server couldn't read
  (usually a half-unzipped copy — delete the folder and unzip it again)

**"The server is busy admitting players" / "isn't taking new players right now".**
Nothing is wrong with your download. The server is either letting a crowd in at once or
briefly overloaded. Wait a few seconds and press JOIN again; the second try usually works.
The codes for these are `late_join_not_ready` and `server_overrun_refused_admission`.

**It worked yesterday and today it doesn't.**
Either the server moved (home internet addresses change every few days — ask for the
current one) or the server was updated (re-download). If you're using a server list link
instead of a raw address, the first problem sorts itself out.

**Your firewall.**
Usually only a problem for the person *hosting*, not for joining. But if you're the host:

- **Windows:** the first time you host, Windows asks whether to allow **Let Gravity Wait**
  through the firewall. Say yes, and tick **Private networks**.
- **Mac:** System Settings → Network → Firewall → Options → allow incoming connections for
  **Let Gravity Wait**. If the firewall is switched off, skip this.

**Friends on your Wi-Fi can join, friends elsewhere can't.**
That's a hosting problem, not a you problem. Whoever is hosting needs to read
`docs/SERVER_OPS_RUNBOOK.md` — the short version is that home internet connections often
can't accept incoming players at all, and renting a small server for a few dollars a month
is the reliable fix.

**Something is wrong but nothing above matches.**
Tell whoever runs the server *what you saw on screen*, word for word. The server keeps a
log of every refusal and the exact words are what let them find it.

---

## Worth knowing

It's early days, so a few honest notes:

- **Everyone spawns with the same loadout in a networked match.** Choosing your own kit
  works offline but not online yet.
- **Bots don't show up in networked matches.** They're single-player only for now.
- **Small groups are well tested; large ones aren't.** If something strange happens with a
  lot of people, that's genuinely useful information — say so.

Whoever runs the server will know what's changed since this was written. Ask them.
