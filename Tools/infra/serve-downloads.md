# Where to put the client zips

`Tools/release/package-clients.sh` writes `Artifacts/dist/<commit>/Tarsiege-Mac.zip` and
`Tarsiege-Windows.zip`. Two ways to hand them out; pick one.

**Cheapest — the box you already pay for.** Serve them from the same nginx that fronts the
registry (`Tools/services/registry/DEPLOY.md`). No new bill, no new account.

```sh
Tools/infra/host-downloads.sh push          # both zips, newest packaged build
```
That is the whole thing: it makes the remote directory, uploads both zips under
`/downloads/<commit>/`, fetches the URLs back to prove they answer, and prints a message
you can paste to your players. `--dry-run` first if you want to see the commands.
`Tools/infra/deploy-live.sh install` already put the `location /downloads/` block in the
nginx conf, so there is nothing to edit by hand.

By hand, if you are not using those scripts:

```sh
ssh YOUR.SERVER.IP 'sudo mkdir -p /var/www/downloads && sudo chown $USER /var/www/downloads'
scp Artifacts/dist/<commit>/Tarsiege-*.zip YOUR.SERVER.IP:/var/www/downloads/
# add to the tarsiege server{} block, then: sudo nginx -t && sudo systemctl reload nginx
#   location /downloads/ { alias /var/www/downloads/; autoindex on; }
```
Players get `http://YOUR.SERVER.IP:8080/downloads/`. Note the game server and the download
share one machine's bandwidth — fine for friends, not for a launch day.

**Sturdier — a GCP bucket.** Pennies per month, and downloads don't compete with the match.

```sh
gcloud storage buckets create gs://tarsiege-downloads --location=US
gcloud storage cp Artifacts/dist/<commit>/Tarsiege-*.zip gs://tarsiege-downloads/<commit>/
gcloud storage buckets add-iam-policy-binding gs://tarsiege-downloads \
  --member=allUsers --role=roles/storage.objectViewer
```
Players get `https://storage.googleapis.com/tarsiege-downloads/<commit>/Tarsiege-Mac.zip`.

Either way: **keep the commit in the path.** Overwriting one URL means someone's cached
copy silently becomes the wrong build, and they get turned away at the door with no idea
why (see *Updating* in `docs/SERVER_OPS_RUNBOOK.md`).
