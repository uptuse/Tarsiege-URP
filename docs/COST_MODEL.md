# G10 dedicated-server cost model

`Tools/release/cost_model.py` combines measured server CPU/egress cells with explicit
provider pricing and capacity facts. Its output is always labelled
`cost-model-not-release-evidence`: it supports planning, but it never satisfies the
external `audit.cost` release gate. That gate still requires a real autoscaling group,
real bills, and observed join churn.

Run it with:

```sh
python3 Tools/release/cost_model.py \
  RUN/scale-inputs.json provider-costs.json \
  --concurrent-players 1000 --output RUN/cost-model.json
```

The scale input is the E9 `scale-inputs.json` contract plus three required provenance
fields at the top level: `run`, `players`, and `native_evidence`. It must contain measured
`server_frame_ms_p99` (`ms`) and `server_egress_bytes_per_s` (`B/s`) cells, each with its
own source. A missing cell is an error, never zero or a value derived from another cell.

Provider input schema 1 has these fields:

```json
{
  "schema": 1,
  "provider": "provider-name",
  "region": "region-name",
  "currency": "USD",
  "pricing_as_of": "2026-08-14",
  "source": "provider price-sheet URL or bill identifier",
  "authoritative": false,
  "compute_per_instance_hour": 1.25,
  "egress_per_gib": 0.09,
  "certified_players_per_instance": 64,
  "target_average_players_per_instance": 48,
  "join_churn_headroom_fraction": 0.25
}
```

`certified_players_per_instance` is a provider/hardware fact backed by the native scale
run, not a capacity extrapolated from frame time. Headroom may increase the modeled fleet
size; it cannot inflate certified single-instance capacity. The model linearly projects
measured egress per player and lists that assumption in every output.
