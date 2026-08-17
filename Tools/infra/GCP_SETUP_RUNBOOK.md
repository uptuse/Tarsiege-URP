# GCP Setup Runbook — one-time, ~15 minutes of clicking

> **STATUS 2026-08-16 — DONE except step 4.** Project `project-932af507-7630-4e87-989`
> (number 869712471326), billing linked, Compute Engine enabled, `gcloud` 580 installed and
> authorised as koshy.jason@gmail.com, `Tools/infra/gcp.env` written. Budget alarm created
> ($50, 50/90/100%). Quota: `CPUS_ALL_REGIONS` is **already 32** on this trial account —
> enough for exactly one `c2d-standard-32` and nothing else — and a preference for 48
> (`tarsiege-cpus-all-regions-48`) is filed and reconciling. Step 4 (activate full account)
> is NOT blocking the load test; it matters before the trial's 90 days expire.
> `PREEMPTIBLE_CPUS` is 0 in us-central1, so `gcp-vm.sh create --spot` will fail.

Why: the 64-player load tests and (later) the live community server run on a Google Cloud
machine, paid for by the ~$300 of free credit every new account gets. Two of the steps
trigger a review on Google's side that can take **up to 2 business days**, which is why this
is the first task of the launch track. Everything after your part is scripted.

Do the steps in order. Nothing here charges your card while credits remain, and step 6 adds
an alarm so you'd know long before it ever could.

## 1. Create the account
- Go to https://console.cloud.google.com and sign in with any Google account.
- Accept the free trial. It asks for a credit card — this is identity verification;
  the trial explicitly does not auto-charge when credits run out.
- You get ~$300 of credit valid ~90 days. We will use a fraction of it.

## 2. Create the project
- Top bar → project picker → **New project** → name it `tarsiege` → Create.
- Note the **Project ID** it generates (something like `tarsiege-4XXXXX`) — I need this.

## 3. Enable Compute Engine
- Left menu → **Compute Engine** → **VM instances** → it will say "Enable API" → Enable.
- Takes a minute or two. You don't need to create any VM — the scripts do that.

## 4. Upgrade to a paid account (credits still apply)
- A banner at the top says something like "Free trial — Activate full account". Click it.
- This does NOT start charging you: your $300 credit is still spent first. It removes the
  trial's limits and its 90-day expiry.
- Measured 2026-08-16: this trial account already allows 32 vCPUs (`CPUS_ALL_REGIONS`), so
  a single 32-vCPU load-test VM fits without activating. Older guidance said the cap was 8;
  check the live number with `gcloud compute project-info describe` before assuming either.

## 5. Request the CPU quota (the 2-day step — do this today)
- Left menu → **IAM & Admin** → **Quotas & system limits**.
- In the filter box type `CPUs (all regions)` and select that row.
- Click **Edit quota** → request **48** → in the justification box paste:
  > Short-lived multiplayer game server load testing (batch, non-production). Single 32-vCPU
  > VM, run a few hours at a time, then deleted.
- Also filter `CPUs` for region **us-central1** (row named just "CPUs", region us-central1)
  and request **48** there too if it's below that.
- Google usually approves small requests in minutes-to-hours, occasionally up to 2 business
  days. You'll get an email.

## 6. Add a spending alarm (peace of mind)
- Left menu → **Billing** → **Budgets & alerts** → **Create budget** → amount **$50** →
  email alerts at 50/90/100%. If you ever get one of these emails before we've talked about
  it, tell me and I shut everything down.

## 7. Give the tools access (needs you at the keyboard once)
- Install the CLI on the Mac: `brew install google-cloud-sdk`
  (or https://cloud.google.com/sdk/docs/install).
- Run: `gcloud auth login` (browser opens, pick the account)
- Run: `gcloud config set project <PROJECT_ID from step 2>`

## 8. Tell me
Reply with: the Project ID, and "quota approved" when the step-5 email arrives.
From there the scripts in `Tools/infra/` create the VM, run the load tests, and delete it —
you never touch the console again unless you want to watch.

---
Region note: `us-central1` is the default for load tests (cheap, big quota pool). The LIVE
game server's region gets chosen later, close to where your players actually are — that's a
separate, smaller machine (~$15–25/month equivalent in credits).
