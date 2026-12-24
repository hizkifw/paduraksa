# Bare metal (systemd)

Use this instead of Docker. The service is the same binary, run by systemd with a master key in a credential file.

1. Publish a self-contained build, so the machine needs no .NET runtime:

   ```sh
   # Publish as your own user, then install as root
   dotnet publish src/Paduraksa.Server/Paduraksa.Server.csproj -c Release -r linux-x64 --self-contained true -o ./artifacts/linux-x64
   sudo install -d -m 0755 /opt/paduraksa
   sudo cp -R ./artifacts/linux-x64/. /opt/paduraksa/
   ```

   **Install libmsquic** from Microsoft's feed for your Ubuntu release. The commands below are for 24.04 (`noble`). On 26.04, use `https://packages.microsoft.com/keys/microsoft-2025.asc` (fingerprint `AA86F75E427A19DD33346403EE4D7792F748182B`) and `https://packages.microsoft.com/ubuntu/26.04/prod resolute main`, as the image does. Without it HTTP/3 is off, and the startup log says `HTTP/3 is off: libmsquic isn't available...`.

   ```sh
   # Add Microsoft's signing key and package feed
   curl -fsSL https://packages.microsoft.com/keys/microsoft.asc \
     | sudo gpg --dearmor -o /usr/share/keyrings/microsoft-prod.gpg
   echo "deb [arch=$(dpkg --print-architecture) signed-by=/usr/share/keyrings/microsoft-prod.gpg] https://packages.microsoft.com/ubuntu/24.04/prod noble main" \
     | sudo tee /etc/apt/sources.list.d/microsoft-prod.list >/dev/null

   # Install libmsquic
   sudo apt-get update && sudo apt-get install -y libmsquic=2.6.5
   ```

2. Create the service user and data directory:

   ```sh
   # The service user, and the data directory it owns
   sudo useradd --system --user-group --home /var/lib/paduraksa --shell /usr/sbin/nologin paduraksa
   sudo install -d -o paduraksa -g paduraksa -m 0750 /var/lib/paduraksa

   # The master key, readable by root only
   sudo install -d -m 0750 /etc/paduraksa
   head -c 32 /dev/urandom | base64 | sudo install -m 600 /dev/stdin /etc/paduraksa/master.key
   ```

3. Install [`deploy/paduraksa.service`](../../deploy/paduraksa.service) as `/etc/systemd/system/paduraksa.service` and
   start it. Unlike the Compose deployment, the unit has no loopback port mapping. The admin listener binds to all IPv4 interfaces by default. Restrict port 9443 to your management network before starting, or set `Environment=Paduraksa__Listen__AdminBind=127.0.0.1` in the unit's `[Service]` section and use an [SSH tunnel](admin-access.md).

   ```sh
   # Install the unit from the checkout, then start it now and at boot
   sudo install -m 0644 deploy/paduraksa.service /etc/systemd/system/paduraksa.service
   sudo systemctl daemon-reload
   sudo systemctl enable --now paduraksa

   # Follow the log; the setup-token banner is here
   sudo journalctl -u paduraksa -f
   ```

   The unit runs the app as `paduraksa` with only `CAP_NET_BIND_SERVICE`, for ports 80 and 443. The master key reaches it through systemd's `LoadCredential`, so only the service can read it, and it is never in the data directory. The unit does not restart in a loop after a failed start (exit 2) or an invalid configuration (exit 3).

4. Finish setup as in [Getting started](../guide/getting-started.md):
    - read the setup token from the journal;
    - trust the CA root from `https://<host>:9443/api/v1/ca/root.pem` (PEM; save it as `paduraksa.crt` for `update-ca-certificates`) or `/api/v1/ca/root.crt` (DER, for Android and iOS);
    - open `https://<host>:9443/`.

## Post-quantum key exchange

On bare metal, the host's OpenSSL picks the TLS key-exchange groups (see [Key exchange](../guide/tls.md#key-exchange)).

- **OpenSSL 3.5 or later** (Ubuntu 26.04, Debian 13, Fedora 43 and later) offers `X25519MLKEM768` by default. You don't need to change anything for it.
- **`SecP384r1MLKEM1024` as well** needs the image's configuration. Copy [`deploy/openssl.cnf`](../../deploy/openssl.cnf) to `/etc/ssl/paduraksa.cnf` (mode 0644, since the service user can't read `/etc/paduraksa`) and uncomment the `OPENSSL_CONF` line in the unit. OpenSSL ignores `OPENSSL_CONF` in a binary with a file capability, so keep the unit's `AmbientCapabilities` rather than `setcap` on the binary. This file replaces the system's OpenSSL configuration for Paduraksa only. If your system's `openssl.cnf` has a `system_default` section of its own (a `CipherString`, `MinProtocol` or crypto-policies include, as on Fedora and RHEL), merge the `Groups` line into it instead, so that policy keeps applying.
- **Older OpenSSL** (Ubuntu 24.04 has 3.0) has no ML-KEM. Keep `OPENSSL_CONF` unset there: before 3.3, OpenSSL rejects the file's syntax.

Check with `openssl version`, and see the [TLS guide](../guide/tls.md#key-exchange) for a test command.
