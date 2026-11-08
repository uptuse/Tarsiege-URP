#!/usr/bin/env python3
"""Ask the LAN gateway for a port mapping over UPnP-IGD — no router login.

This is how consoles and games open their ports: an SSDP discovery on the LAN,
then SOAP calls against the gateway's WANIPConnection service. Written for the
2026-09-02 remote playtest (dedicated server on the owner's Mac, both players
off-LAN), kept because the need recurs whenever this Mac hosts.

usage:
  python3 Tools/infra/upnp_port.py external-ip
  python3 Tools/infra/upnp_port.py status  --port 7979 [--proto UDP]
  python3 Tools/infra/upnp_port.py add     --port 7979 --to 192.168.68.142 \
      [--proto UDP] [--desc Tarsiege] [--lease 0]
  python3 Tools/infra/upnp_port.py delete  --port 7979 [--proto UDP]

`external-ip` doubles as the double-NAT detector: a private or CGNAT
(100.64/10) answer means a second router sits between this one and the
internet, and a mapping here alone will not make the port reachable.

JSON verdict on stdout. Exit 0 ok · 1 the gateway refused or disagreed ·
2 could-not-run (no UPnP gateway found, malformed reply). Stdlib only.
"""
import json
import re
import socket
import sys
import urllib.request
from xml.etree import ElementTree

SSDP_ADDR = ("239.255.255.250", 1900)
SEARCH_TARGETS = (
    "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
    "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
)
WAN_SERVICES = (
    "urn:schemas-upnp-org:service:WANIPConnection:1",
    "urn:schemas-upnp-org:service:WANIPConnection:2",
    "urn:schemas-upnp-org:service:WANPPPConnection:1",
)


def die(code, **payload):
    print(json.dumps(payload))
    sys.exit(code)


def discover(timeout=3.0):
    locations = []
    for target in SEARCH_TARGETS:
        msg = (
            "M-SEARCH * HTTP/1.1\r\n"
            f"HOST: {SSDP_ADDR[0]}:{SSDP_ADDR[1]}\r\n"
            'MAN: "ssdp:discover"\r\n'
            "MX: 2\r\n"
            f"ST: {target}\r\n\r\n"
        ).encode()
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        sock.settimeout(timeout)
        try:
            sock.sendto(msg, SSDP_ADDR)
            while True:
                try:
                    data, _ = sock.recvfrom(4096)
                except socket.timeout:
                    break
                m = re.search(rb"(?im)^LOCATION:\s*(\S+)", data)
                if m:
                    loc = m.group(1).decode()
                    if loc not in locations:
                        locations.append(loc)
        finally:
            sock.close()
        if locations:
            break
    return locations


def find_control(location):
    with urllib.request.urlopen(location, timeout=5) as r:
        xml = r.read()
    root = ElementTree.fromstring(xml)
    ns = {"d": "urn:schemas-upnp-org:device-1-0"}
    base = root.findtext("d:URLBase", default="", namespaces=ns).strip()
    if not base:
        m = re.match(r"(https?://[^/]+)", location)
        base = m.group(1) if m else ""
    for svc in root.iter("{urn:schemas-upnp-org:device-1-0}service"):
        stype = (svc.findtext("d:serviceType", default="", namespaces=ns) or "").strip()
        if stype in WAN_SERVICES:
            control = (svc.findtext("d:controlURL", default="", namespaces=ns) or "").strip()
            if control.startswith("http"):
                return control, stype
            return base.rstrip("/") + "/" + control.lstrip("/"), stype
    return None, None


def soap(control, stype, action, args):
    body_args = "".join(f"<{k}>{v}</{k}>" for k, v in args)
    envelope = (
        '<?xml version="1.0"?>'
        '<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" '
        's:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">'
        f'<s:Body><u:{action} xmlns:u="{stype}">{body_args}</u:{action}></s:Body>'
        "</s:Envelope>"
    ).encode()
    req = urllib.request.Request(
        control,
        data=envelope,
        headers={
            "Content-Type": 'text/xml; charset="utf-8"',
            "SOAPAction": f'"{stype}#{action}"',
        },
    )
    try:
        with urllib.request.urlopen(req, timeout=6) as r:
            return r.status, r.read().decode(errors="replace")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode(errors="replace")


def text_of(xml, tag):
    m = re.search(rf"<{tag}>([^<]*)</{tag}>", xml)
    return m.group(1) if m else None


def main(argv):
    if len(argv) < 2 or argv[1] in ("-h", "--help"):
        print(__doc__)
        return 64
    cmd = argv[1]
    opts = {}
    i = 2
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            opts[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            die(64, verdict="bad-usage", unexpected=argv[i])
    port = opts.get("port", "7979")
    proto = opts.get("proto", "UDP").upper()

    locations = discover()
    if not locations:
        die(2, verdict="could-not-run",
            reason="no UPnP InternetGatewayDevice answered SSDP — UPnP may be "
                   "disabled on the router")
    control = stype = None
    for loc in locations:
        try:
            control, stype = find_control(loc)
        except Exception:
            continue
        if control:
            break
    if not control:
        die(2, verdict="could-not-run",
            reason="gateway answered SSDP but exposed no WAN*Connection service",
            locations=locations)

    if cmd == "external-ip":
        status, xml = soap(control, stype, "GetExternalIPAddress", [])
        ip = text_of(xml, "NewExternalIPAddress")
        if status != 200 or not ip:
            die(1, verdict="fail", action="GetExternalIPAddress", http=status)
        private = (
            ip.startswith(("10.", "192.168.", "172.16.", "172.17.", "172.18.",
                           "172.19.", "172.2", "172.30.", "172.31."))
            or re.match(r"^100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.", ip)
        )
        die(0, verdict="ok", external_ip=ip, double_nat=bool(private),
            gateway_control=control)

    if cmd == "status":
        status, xml = soap(control, stype, "GetSpecificPortMappingEntry", [
            ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", proto)])
        if status == 200:
            die(0, verdict="ok", mapped=True, port=int(port), proto=proto,
                to=text_of(xml, "NewInternalClient"),
                internal_port=text_of(xml, "NewInternalPort"),
                desc=text_of(xml, "NewPortMappingDescription"),
                lease=text_of(xml, "NewLeaseDuration"))
        if "714" in (text_of(xml, "errorCode") or "") or status == 500:
            die(0, verdict="ok", mapped=False, port=int(port), proto=proto)
        die(1, verdict="fail", action="GetSpecificPortMappingEntry", http=status)

    if cmd == "add":
        to = opts.get("to")
        if not to:
            die(64, verdict="bad-usage", reason="--to LAN_IP required")
        status, xml = soap(control, stype, "AddPortMapping", [
            ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", proto),
            ("NewInternalPort", port), ("NewInternalClient", to),
            ("NewEnabled", "1"),
            ("NewPortMappingDescription", opts.get("desc", "Tarsiege")),
            ("NewLeaseDuration", opts.get("lease", "0"))])
        if status != 200:
            err = text_of(xml, "errorCode")
            # 725: gateway only accepts lease 0; 718: conflict. Retry once on 725.
            if err == "725" and opts.get("lease", "0") != "0":
                status, xml = soap(control, stype, "AddPortMapping", [
                    ("NewRemoteHost", ""), ("NewExternalPort", port),
                    ("NewProtocol", proto), ("NewInternalPort", port),
                    ("NewInternalClient", to), ("NewEnabled", "1"),
                    ("NewPortMappingDescription", opts.get("desc", "Tarsiege")),
                    ("NewLeaseDuration", "0")])
            if status != 200:
                die(1, verdict="fail", action="AddPortMapping", http=status,
                    error_code=text_of(xml, "errorCode"),
                    error=text_of(xml, "errorDescription"))
        # read back — an accepted-but-absent mapping is a silent failure
        status, xml = soap(control, stype, "GetSpecificPortMappingEntry", [
            ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", proto)])
        if status != 200 or text_of(xml, "NewInternalClient") != to:
            die(1, verdict="fail",
                reason="AddPortMapping returned 200 but the read-back disagrees",
                readback_client=text_of(xml, "NewInternalClient"))
        die(0, verdict="ok", mapped=True, port=int(port), proto=proto, to=to,
            lease=text_of(xml, "NewLeaseDuration"))

    if cmd == "delete":
        status, xml = soap(control, stype, "DeletePortMapping", [
            ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", proto)])
        if status != 200:
            die(1, verdict="fail", action="DeletePortMapping", http=status,
                error_code=text_of(xml, "errorCode"))
        die(0, verdict="ok", deleted=True, port=int(port), proto=proto)

    die(64, verdict="bad-usage", reason=f"unknown command {cmd!r}")


if __name__ == "__main__":
    sys.exit(main(sys.argv) or 0)
