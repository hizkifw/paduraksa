#!/usr/bin/env bash
# Usage: deploy/hybrid-h3/check.sh IMAGE
# Requires Docker and Python 3. Only the disposable admin listener is published, on loopback.
set -euo pipefail
if [[ $# != 1 ]]; then
    echo "Usage: $0 IMAGE" >&2
    exit 2
fi

cid=$(docker run -d --rm --tmpfs /data:uid=10001,gid=10001,mode=700 -p 127.0.0.1::9443 "$1")
trap 'docker stop -t 10 "$cid" >/dev/null || true' EXIT
python3 - "$cid" <<'PY'
import http.client
import json
import secrets
import ssl
import subprocess
import sys
import time

def docker(*args):
    return subprocess.check_output(["docker", *args], text=True).strip()

cid = sys.argv[1]
address = docker("port", cid, "9443")
# The fresh container has its own local CA. Trust only this short-lived loopback setup connection.
client = http.client.HTTPSConnection(address, timeout=15, context=ssl._create_unverified_context())
deadline = time.monotonic() + 60
while True:
    try:
        client.request("GET", "/healthz")
        response = client.getresponse()
        response.read()
        if response.status == 200:
            break
    except OSError:
        pass
    client.close()
    if time.monotonic() > deadline:
        sys.exit("Timed out waiting for the disposable admin listener")
    time.sleep(1)

headers = {"Origin": "https://" + address, "Content-Type": "application/json"}

def post(path, **data):
    client.request("POST", "/api/v1/" + path, json.dumps(data), headers)
    response = client.getresponse()
    body = response.read()
    if response.status != 201:
        sys.exit(f"{path}: expected 201, got {response.status}")
    if path == "setup":
        headers["Cookie"] = "; ".join(v.split(";")[0] for k, v in response.getheaders() if k.lower() == "set-cookie")
    return json.loads(body)

post("setup", setupToken=docker("exec", cid, "cat", "/data/setup-token"),
     username="owner", password=secrets.token_urlsafe(24))
leaf = post("certificates/self-signed", names=["example.test"])
post("hosts", id="host_034wzZoNpxm3a53aJxIOBE", names=["example.test"], kind="respond",
     respond={"statusCode": 200, "body": "ok"},
     certificate={"mode": "specific", "certificateId": leaf["certificate"]["id"]})
client.close()
PY

# Check the negotiated group and ALPN. Some s_client builds return success even after a failed QUIC handshake.
failed=0
for alpn in h2 h3; do
    transport=-tls1_3
    if [[ $alpn == h3 ]]; then transport=-quic; fi
    for offer in X25519 X25519MLKEM768 SecP384r1MLKEM1024 'X25519MLKEM768:*X25519' 'SecP384r1MLKEM1024:*X25519'; do
        group=${offer%%:*}
        if [[ $offer == *:* ]]; then offer="*$offer"; fi
        result=$(docker exec "$cid" timeout 10 openssl s_client -connect 127.0.0.1:443 \
            -servername example.test "$transport" -alpn "$alpn" -trace -groups "$offer" </dev/null 2>&1 || true)
        selected=$(awk '/ServerHello,/ { server=1 }
            server && /NamedGroup:/ { print $2; server=0 }' <<<"$result" | tail -1)
        if [[ $selected == ecdh_x25519 ]]; then selected=X25519; fi
        if [[ $selected == "$group" ]] && grep -Fxq "ALPN protocol: $alpn" <<<"$result" &&
            grep -q 'Finished, Length=' <<<"$result"; then
            echo "PASS $alpn $offer -> $selected"
        else
            echo "FAIL $alpn $offer -> ${selected:-none}" >&2
            failed=1
        fi
    done
done
exit "$failed"
