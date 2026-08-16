# GCP Setup Runbook — one-time, ~15 minutes of clicking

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
- This does NOT start charging you: your $300 credit is still spent first. It only removes
  the trial's toy limits (the trial caps you at 8 CPU cores; our load test needs 32).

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
