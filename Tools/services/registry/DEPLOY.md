# Deploying the server registry

Run this on the SAME VPS as your dedicated server: one box, two processes, one bill.
The registry is what turns "give everyone your IP" into "everyone clicks a name".

The protocol is `docs/DISCOVERY_PROTOCOL.md`. Read §11 before you deploy: there is no
TLS, no caller authentication and no persistence. Anyone who can reach the port can list
a server, and a listing is only a claim — joining is what proves a server is real.

## 1. Copy it up

```
scp -r Tools/services user@YOUR.SERVER.IP:~/tarsiege-services
```

## 2. Run it (loopback only — this is deliberate)

```
cd ~/tarsiege-services
nohup python3 -m registry --port 8477 --require-dedicated --reject-loopback \
  > ~/registry.log 2>&1 &
```

Python 3 only, no packages to install. `--require-dedicated` refuses to list a listen
host (only real dedicated servers belong in a public browser) and `--reject-loopback`
refuses `127.0.0.1` rows, which nobody else could reach anyway.

**The daemon refuses to bind anything but loopback, on purpose** — it has no
authentication and no TLS, so it must not be the thing facing the internet. Step 3 is how
it gets there.

## 3. Put a proxy in front (this is what friends actually talk to)

```
sudo apt install nginx
sudo tee /etc/nginx/sites-available/tarsiege >/dev/null <<'EOF'
server {
  listen 8080;
  location / {
    proxy_pass http://127.0.0.1:8477;
    proxy_set_header X-Forwarded-For $remote_addr;
  }
}
EOF
sudo ln -sf /etc/nginx/sites-available/tarsiege /etc/nginx/sites-enabled/tarsiege
sudo nginx -t && sudo systemctl reload nginx
```

Then open **TCP 8080** in your provider's firewall panel (and `sudo ufw allow 8080/tcp`
if the VM runs ufw). Check it from your own machine:

```
curl http://YOUR.SERVER.IP:8080/v1/health      # -> {"ok": true, "schema": 1}
```

## 4. Point the game server at it

Add four flags to the dedicated server you are already running:

```
~/tarsiege/LetGravityWaitServer -role=server -listen=0.0.0.0 -port=7979 \
  -registryUrl=http://YOUR.SERVER.IP:8080 \
  -serverId=my-server-01 -serverName="My Server" \
  -publicAddress=YOUR.SERVER.IP -region=eu-west
```

`-publicAddress` is the address your friends dial — the VPS IP you already know. The
server cannot work it out: it binds `0.0.0.0` and cannot see what NAT put in front of it,
so it asks you rather than guessing. `-serverId` is 8–64 characters of letters, digits,
`.`, `_` or `-`, and is how the registry recognises this box across restarts.

**No `-registryUrl` means no advertising.** That is the whole private-server mechanism:
the server never speaks to the registry, so nothing can list it.

## 5. Friends

They type `http://YOUR.SERVER.IP:8080` into the **Registry** field on the multiplayer
screen once, press REFRESH, and click your server. Nobody types an IP again.

## Residuals you are accepting

- **Anyone who can reach port 8080 can list a server.** There is no authentication; the
  owner fingerprint is a source address (§8). A spoofed listing is display-only harm — it
  cannot make anyone join anything, because joining dials the advertised address and
  either works or does not.
- **A restart empties the list.** No persistence; every server reappears within one
  heartbeat (30 s) and the whole fleet within the TTL (90 s).
- **Listings are unverified.** Nothing in the registry has dialled the addresses it
  publishes (§9). The browser says so on screen.
- **Plain HTTP.** Add a certificate to the nginx block if you want the listing traffic
  private; the game traffic itself is a separate UDP port and unaffected.
