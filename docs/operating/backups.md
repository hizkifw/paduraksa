# Backups and restore

Back up the **data directory and the master key separately**. A copy of `vault.db` without the key is useless, and a copy of the key without the volume opens nothing. Together they hold every credential the proxy has.

Do not copy the files of a running server: SQLite keeps part of the database in `-wal` files. Use `paduraksa backup`, below.

`paduraksa backup` stores the following in one encrypted archive.

- the config database, which includes the honeypot's sessions with their client addresses;
- the vault (certificate keys, ACME, DNS and notification credentials, access-list password verifiers and TOTP secrets);
- the last-known-good config, if present.

Keep your deployment files and environment settings separately. The archive excludes them, the master key and log files. **Nothing can recover a lost passphrase.** You can make it while the server runs, and it restores on **any** machine with that machine's own master key. The old machine's key is not in the file and is not needed.

Make one:

```sh
# Write a dated, encrypted backup into the data volume; it asks for the passphrase twice
docker exec -it paduraksa paduraksa backup --out /data/backups/paduraksa-$(date +%F).pdkbak
```

- Use a long, unique passphrase of 12 to 1024 characters.
- It is never an argument. For a script, give it as a file (`--passphrase-file /run/secrets/backup_passphrase`, or `-` for standard input) or as `PADURAKSA_BACKUP_PASSPHRASE` (export it first, then pass `docker exec -e PADURAKSA_BACKUP_PASSPHRASE` without a value).
- The CLI never overwrites a backup file.

The Owner can also download one from **Settings > Backup**, or with an API token that has the `backup:create` scope. This Bash example uses `jq` to encode the passphrase, including quotes and backslashes. Use an address covered by the admin certificate.

```bash
(
  set -euo pipefail
  umask 077
  work=$(mktemp -d ./backup.XXXXXXXX)
  trap 'rm -rf -- "$work"' EXIT
  read -rs -p 'Owner API token: ' token
  printf '\n'
  printf 'Authorization: Bearer %s\n' "$token" > "$work/auth.hdr"
  read -rs -p 'Backup passphrase: ' passphrase
  printf '\n'
  printf '%s' "$passphrase" | jq -Rs '{passphrase: .}' > "$work/body.json"
  curl -fsS --cacert root.pem -H "@$work/auth.hdr" -H 'Content-Type: application/json' \
    --data-binary "@$work/body.json" https://localhost:9443/api/v1/backup -o "$work/archive"
  ln "$work/archive" "paduraksa-$(date +%Y%m%d-%H%M%S).pdkbak"
)
```

A routine that works for a homelab:

1. **Run it on a schedule.** A nightly cron job or systemd timer on the machine works. Name each file with the date.
2. **Copy the files off the machine.** `/data/backups` is on the same disk as the data it protects. Use `docker cp`, `rsync` or your backup tool. Restrict access to the copies and keep at least one outside the reach of the server.
3. **Keep the passphrase off this machine**, in a password manager for example.
4. **Prune** old files by date, and **try a restore** on a spare machine once, so that the first restore is not on the day you need it.

## Restore

Stop the service first. A restore replaces the databases, and `paduraksa restore` refuses to run while a server uses the directory. If the archive is already in the data volume, substitute its filename below. Start the service only after restore reports success.

```sh
# Stop the server
docker compose stop

# Restore from a backup file
docker compose run --rm paduraksa restore /data/backups/paduraksa-2026-11-12.pdkbak

# Start again
docker compose up -d
```

**On a new machine**, prepare the Compose file and a new `./master.key` as in [Getting started](../guide/getting-started.md). Leave the service stopped. The new volume has no backups in it yet, so mount a copy of the archive from the host. Run from the Compose directory.

```sh
sudo install -m 400 -o 10001 -g 10001 /path/to/backup.pdkbak ./restore.pdkbak
docker compose run --rm -v "$PWD/restore.pdkbak:/restore.pdkbak:ro" paduraksa restore /restore.pdkbak
```

Enter the archive passphrase when prompted. After a successful restore, run `docker compose up -d` and `docker compose exec paduraksa paduraksa doctor`.

The restore:

- checks the passphrase, archive format, contents and database migrations before replacing the current files. Upgrade first if the format or migrations are too new;
- moves the databases it replaces to `/data/pre-restore-<time>/`, which you can delete once you have checked the result;
- re-wraps the vault under **this machine's** master key;
- generates `/data/master.key` only if neither master key variable is configured and the file is absent. The shipped Compose file requires its external secret;
- attempts to undo changes on failure and reports any file it could not put back.

Then sign in as before. Review users, sessions and API tokens. Revocations made after the backup may need to be repeated.

### If the process dies in the middle of a restore

A kill or a power cut stops the rollback that would undo a failed restore. The restore first moves the current `paduraksa.db`, `vault.db`, their `-wal` and `-shm` files and `last-good.json` to `/data/pre-restore-<time>/`. Then it puts the restored `vault.db`, `paduraksa.db` and `last-good.json` in `/data`.

A crash can interrupt either the move or the install. Some original files may still be in `/data` and others in `pre-restore-<time>/`. The master key stays in place. The staging directory `/data/run/restore-<random>/` can contain sensitive unpacked files.

Keep the service stopped. Preserve both the current files and the entire pre-restore directory before recovery. Do not delete database files or their WAL files to make space. Once you have identified the interrupted restore, remove its leftover staging directory.

- **To finish restoring**, rerun the same restore command with the intact archive. It moves remaining databases aside again. Retain all pre-restore directories until you verify the result.
- **To return to the previous state**, use a verified pre-restore backup. If you only have the interrupted move, first establish which original files moved and which stayed in place. Recover each database together with its matching WAL and shared-memory files. Keep restored files separate from originals. If you cannot establish a complete set, leave the service stopped.
