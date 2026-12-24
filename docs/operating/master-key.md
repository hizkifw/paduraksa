# The master key

The master key opens `vault.db`, which holds every certificate key, DNS and notification secret, and TOTP seed. The key is one line of text: 32 random bytes in base64.

**Losing it loses the vault.** A [backup](backups.md) neither contains the key nor needs it to restore, so a copy outside the data volume is the only other copy.

Paduraksa reads the key from, in this order:

1. **`PADURAKSA_MASTER_KEY_FILE`**, the path of a file. The shipped `deploy/compose.yaml` sets it to a Docker secret, and the systemd unit to a `LoadCredential` file. A copy of the data directory then leaves out the master key, provided no older copy remains there. Use this for anything beyond a first try.
2. `PADURAKSA_MASTER_KEY`, the key itself in the environment. `docker inspect` shows it, so a file is better.
3. `/data/master.key`, generated on the first start when neither is set. It sits beside `vault.db`, so **a copy of `/data` is a copy of every secret**. The Overview warns about this until you move the key.

The container runs as uid 10001, so a key file must belong to that uid (`chown 10001:10001`, `chmod 400`). A root-only `0600` file makes the container restart in a loop, and the startup error names the uid that must read it.

Admin sessions do **not** depend on the master key.

### Moving the key out of the data directory

Do this on an install that generated its own key, which is what the Overview's warning is about. The key does not change, so nothing is re-encrypted.

```sh
# Stop the server
docker compose stop

# Copy the key to the machine and lock it down
docker compose cp paduraksa:/data/master.key ./master.key
sudo chown 10001:10001 master.key && sudo chmod 400 master.key

# Add the secrets: and environment: blocks from deploy/compose.yaml (they point at ./master.key), then remove the old copy
docker compose run --rm --no-deps --entrypoint rm paduraksa /data/master.key

# Start again
docker compose up -d
```

The warning disappears after the restart. Back `master.key` up apart from the volume.

A raw copy of the data directory made while the key was in it contains both the vault and its key. Passphrase-encrypted `.pdkbak` archives exclude the master key. After the move, run `paduraksa vault rotate-kek` ([Changing the master key](#changing-the-master-key)).

## Changing the master key

`paduraksa vault rotate-kek` wraps the vault's data keys under a new master key. Old copies of the vault still open with the old key. If someone obtained both, replace the underlying credentials and certificates too. **Stop the service first, and restart it afterwards.** A running process keeps the old key and cannot read what another process re-encrypted.

- With the generated `/data/master.key`, the command stores the new key itself and keeps `master.key.old`.
- With `PADURAKSA_MASTER_KEY_FILE` or `PADURAKSA_MASTER_KEY`, it reads the new key from a file you keep. Update the external secret or environment variable yourself after the rotation succeeds.

With the shipped Compose file, make a [backup](backups.md) first and keep a separate copy of the current key. Choose a fresh filename for the new key. Run each step only after the previous one succeeds.

```sh
# Generate a replacement and save a separate copy before rotating
head -c 32 /dev/urandom | base64 | sudo install -m 400 -o 10001 -g 10001 /dev/stdin new-master.key

# Keep the old secret mounted while rotating
docker compose down
docker compose run --rm -v "$PWD/new-master.key:/new-master.key:ro" paduraksa vault rotate-kek --new-key-file /new-master.key

# Only after a successful rotation, replace the Compose secret and verify the restart
sudo mv new-master.key master.key
docker compose up -d
docker compose exec paduraksa paduraksa doctor
```

With the generated key instead, the command updates `/data/master.key` itself. Skip the host-side rename and remove `/data/master.key.old` after verifying the restart.

The order lets the rotation survive a crash: store the new key first, then rotate, then retire the old key. [At-rest encryption](../design/vault-and-certificates.md#at-rest-encryption) explains why.
