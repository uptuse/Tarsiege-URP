# Where to put the client zips

`Tools/release/package-clients.sh` writes `Artifacts/dist/<commit>/Let-Gravity-Wait-Mac.zip` and
`Let-Gravity-Wait-Windows.zip` — about **1 GB each**. Two ways to hand them out, and the default
changed for a reason.

**Default — a Cloud Storage bucket.** Pennies a month, Google's bandwidth, and — the
point — it does not touch the game server at all.

```sh
Tools/infra/host-downloads.sh push          # both zips, newest packaged build
```
That is the whole thing: it creates the bucket if it is not there, makes the objects
publicly readable, uploads both zips under `<commit>/`, fetches the URLs back to prove
they answer, and prints a message you can paste to your players. `--dry-run` first if you
want to see the commands. The bucket name comes from `DOWNLOADS_BUCKET` in `live.env`, or
is derived from `PROJECT_ID` if you leave that blank.

Players get `https://storage.googleapis.com/<bucket>/<commit>/Let-Gravity-Wait-Mac.zip`.

**Fallback — the game box's nginx.** `--on-server` puts them back under
`/downloads/<commit>/` on the VM, served by the same nginx that fronts the registry.

```sh
Tools/infra/host-downloads.sh push --on-server
```
It works, it needs no bucket, and it prints a warning every single time, because:

> 64 players × ~1 GB, downloaded in the window right before the match, over the **same
> network card the UDP game traffic uses**. That is not a background task; it is the
> loudest thing on the link at exactly the moment the match needs it. Fine for a few
> friends on a quiet evening. Not for a launch night.
> (Finding F5, `docs/proposed/PLAN_PRESSURE_TEST.md`.)

Use it when your organisation blocks public buckets, when you are testing with two
people, or when you have no GCP project — not because it is one flag shorter.

By hand, if you are not using those scripts:

```sh
# bucket
gcloud storage buckets create gs://YOUR-BUCKET --location=YOUR-REGION
gcloud storage cp Artifacts/dist/<commit>/Tarsiege-*.zip gs://YOUR-BUCKET/<commit>/
gcloud storage buckets add-iam-policy-binding gs://YOUR-BUCKET \
  --member=allUsers --role=roles/storage.objectViewer

# or on the box
ssh YOUR.SERVER.IP 'sudo mkdir -p /var/www/downloads && sudo chown $USER /var/www/downloads'
scp Artifacts/dist/<commit>/Tarsiege-*.zip YOUR.SERVER.IP:/var/www/downloads/
# the location /downloads/ block is already in the nginx conf deploy-live.sh installs
```

Either way: **keep the commit in the path.** Overwriting one URL means someone's cached
copy silently becomes the wrong build, and they get turned away at the door with no idea
why (see *Updating* in `docs/SERVER_OPS_RUNBOOK.md`).
