"""Synthetic, temporary fixtures for scale tests. Never native evidence."""

from __future__ import annotations

import hashlib
import json
import os
from pathlib import Path


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def executable(path: Path, text: str = "#!/bin/sh\nexit 0\n") -> Path:
    path.write_text(text, encoding="utf-8")
    path.chmod(0o755)
    return path


def write_json(path: Path, payload: dict) -> Path:
    path.write_text(json.dumps(payload, sort_keys=True) + "\n", encoding="utf-8")
    return path


STUB_DRIVER = r'''#!/usr/bin/env python3
import argparse
import hashlib
import json
from pathlib import Path

p = argparse.ArgumentParser()
for name in ("server", "client", "out", "count", "port", "seconds", "delay-ms",
             "jitter-ms", "loss-percent", "loss-interval", "server-host",
             "client-hosts", "build-attestation", "prereg-sha256",
             "topology-sha256", "condition"):
    p.add_argument("--" + name, required=True)
p.add_argument("--capture", action="store_true")
p.add_argument("--load-profile", default="scale-v1")
p.add_argument("--force-tick-wrap", action="store_true")
p.add_argument("--force-sequence-wrap", action="store_true")
a = p.parse_args()
out = Path(a.out)
out.mkdir(parents=True, exist_ok=True)
count = int(a.count)
hosts = a.client_hosts.split(",")

def emit(path, events):
    path.write_text("".join(json.dumps(event, sort_keys=True) + "\n" for event in events),
                    encoding="utf-8")
    return hashlib.sha256(path.read_bytes()).hexdigest()

server_trace = out / "server.ndjson"
server_events = [
    {"ev":"session_start","role_effective":"server","trace_schema":1,
     "protocol_version":1,"t":0.0},
    {"ev":"server_started","t":0.1},
]
server_events.extend({"ev":"client_connected","cid":i,"t":0.2+i/1000}
                     for i in range(1, count+1))
server_events.append({"ev":"session_end","reason":"complete","t":1.0})
processes = [{"role":"dedicated-server","index":0,"host":a.server_host,
              "trace":server_trace.name,"trace_sha256":emit(server_trace, server_events),
              "connected":True,"exit_code":0,"native":False}]
for i in range(1, count+1):
    trace = out / ("client-%03d.ndjson" % i)
    events = [
        {"ev":"session_start","role_effective":"client","trace_schema":1,
         "protocol_version":1,"t":0.0},
        {"ev":"client_connected","cid":i,"t":0.2},
        {"ev":"load_profile_active","profile":a.load_profile,
         "condition":a.condition,"t":0.3},
        {"ev":"session_end","reason":"complete","t":1.0},
    ]
    processes.append({"role":"standalone-client","index":i,"host":hosts[i-1],
                      "trace":trace.name,"trace_sha256":emit(trace, events),
                      "connected":True,"exit_code":0,"native":False})
capture = out / "server.pcap"
capture.write_bytes(b"fixture-pcap" + b"0" * 64)
capture_sha = hashlib.sha256(capture.read_bytes()).hexdigest()
provenance = out / "server.pcap.provenance.json"
provenance.write_text(json.dumps({"schema":1,"synthetic":True,
    "capture_file":capture.name,"capture_sha256":capture_sha,
    "note":"synthetic fixture; never evidence"}) + "\n", encoding="utf-8")
attestation = Path(a.build_attestation)
record = {
    "schema":1,"fixture":True,"native":False,"status":"complete",
    "build_attestation_sha256":hashlib.sha256(attestation.read_bytes()).hexdigest(),
    "prereg_sha256":a.prereg_sha256,"topology_sha256":a.topology_sha256,
    "topology":{"condition":a.condition,"client_count":count,
        "dedicated_server_count":1,"standalone_client_count":count,
        "server_host":a.server_host,"client_hosts":hosts,
        "impairment":{"one_way_delay_ms":int(a.delay_ms),
            "expected_rtt_ms":int(a.delay_ms)*2,"jitter_ms":int(a.jitter_ms),
            "loss_percent":int(a.loss_percent),"loss_interval":int(a.loss_interval)},
        "force_wrap":a.force_tick_wrap and a.force_sequence_wrap},
    "processes":processes,
    "load_profile":{"id":a.load_profile,"seed_derivation":"sha256:tarsiege-e4-v1",
                    "client_indices":list(range(1,count+1))},
    "capture":{"path":capture.name,"sha256":capture_sha,
               "provenance":provenance.name},
    "console":{"clean":True,"unexpected_errors":0,"unexpected_exceptions":0,
               "warning_baseline_exceeded":0},
    "wrap":{"tick_observed":a.force_tick_wrap,
            "sequence_observed":a.force_sequence_wrap},
}
if a.force_tick_wrap and a.force_sequence_wrap:
    durability = out / "durability.ndjson"
    rows = []
    for i in range(8):
        rows.append({"schema":1,"fixture":True,"t":i*10.0,
            "rss_bytes":100000000+i*100,"alloc_bytes_per_s":1000.0,
            "tick_ms":5.0,"live_ids":100,"id_capacity":1000,
            "dedup_keys":50,"dedup_capacity":1000,
            "tick_counter":i,"sequence_counter":i,
            "tick_wrap_count":1 if i >= 2 else 0,
            "sequence_wrap_count":1 if i >= 3 else 0,"integrity_errors":0})
    durability.write_text("".join(json.dumps(row, sort_keys=True) + "\n" for row in rows),
                          encoding="utf-8")
    record["durability_samples"] = {
        "path":durability.name,
        "sha256":hashlib.sha256(durability.read_bytes()).hexdigest()}
(out / "native-evidence.json").write_text(json.dumps(record, sort_keys=True) + "\n",
                                           encoding="utf-8")
'''


def fixture_bundle(root: Path, *, driver_text: str = STUB_DRIVER,
                   compressed_counters: bool = False) -> dict[str, Path]:
    server = executable(root / "fixture-server")
    client = executable(root / "fixture-client")
    driver = executable(root / "fixture-driver", driver_text)
    build_log = root / "build.log"
    test_report = root / "tests.json"
    console_report = root / "console.json"
    build_log.write_text("fixture build only\n", encoding="utf-8")
    test_report.write_text('{"fixture":true,"passed":true}\n', encoding="utf-8")
    console_report.write_text('{"fixture":true,"clean":true}\n', encoding="utf-8")
    attestation = root / "build-attestation.json"
    write_json(attestation, {
        "schema": 1, "fixture": True, "native": False,
        "commit": "fixture-not-a-commit", "dirty": False,
        "unity": "fixture", "os": "fixture", "compressed_counters": compressed_counters,
        "server": {"path": str(server), "sha256": digest(server),
                   "kind": "dedicated-server", "target": "fixture"},
        "client": {"path": str(client), "sha256": digest(client),
                   "kind": "standalone-client", "target": "fixture"},
        "load_driver": {"path": str(driver), "sha256": digest(driver),
                        "kind": "load-driver", "target": "fixture"},
        "build_log": {"path": str(build_log), "sha256": digest(build_log)},
        "test_report": {"path": str(test_report), "sha256": digest(test_report)},
        "console_report": {"path": str(console_report), "sha256": digest(console_report)},
        "build_exit_code": 0, "tests_exit_code": 0, "console_clean": True,
        "content_manifest_sha256": "11" * 32,
        "wire_registry_sha256": "22" * 32,
    })
    hardware = root / "hardware.json"
    write_json(hardware, {
        "cpu": "fixture", "gpu": "fixture", "memory": "fixture",
        "os": "fixture", "driver": "fixture", "power_mode": "fixture",
        "build_type": "fixture", "scene": "fixture",
        "quality_settings": "fixture", "host_id": "local",
        "co_tenanted": True,
    })
    prereg = root / "prereg.md"
    prereg.write_text("# Fixture preregistration\nNever evidence.\n", encoding="utf-8")
    return {"server": server, "client": client, "driver": driver,
            "attestation": attestation, "hardware": hardware, "prereg": prereg}
