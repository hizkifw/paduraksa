# Upgrading

Before you upgrade, make a [backup](backups.md) and read the [changelog](../changelog.md). Keep the backup and the current image reference for rollback. Restore checks the archive format and database migrations. If the target build does not recognize them, upgrade it before restoring.

The shipped Compose file tracks `:main`. For stable releases in the 0.1 series use `image: ghcr.io/hizkifw/paduraksa:0.1`. If you pinned a full version such as `:0.1.0` or a digest, edit the image reference before pulling. A pull alone keeps that selection.

With the published image (the default compose file):

```sh
# Pull the new image and recreate the container
docker compose pull
docker compose up -d
```

For a [local build](docker.md#the-compose-file), enable the commented `build:` block in `deploy/compose.yaml` first. From the repository root run the following commands.

```sh
# Update the source, then rebuild and recreate
git pull --ff-only
cd deploy
docker compose up -d --build
```

After the upgrade, run `paduraksa doctor`. It reports a downgraded database, a master key that no longer opens the vault, a port that something else took, and a running server that is still the old version:

```sh
# Check the machine
docker compose exec paduraksa paduraksa doctor
```

If you can, run it before the upgrade too. A `[info]` line about pending migrations then belongs to the upgrade, and anything else was already wrong. See [the CLI](../automation/cli.md#doctor).

**About Paduraksa** in the user menu (top right) shows the running version, commit and build date. Scripts can read the same from `GET /api/v1/version`.

Migrations run at startup, before the listeners bind. Use `docker compose stop` for a graceful stop with a 30-second drain.

**To roll back after a migration**, stop the service, select the previous image and [restore the pre-upgrade backup](backups.md#restore) with that image before starting it. An older build can refuse a database with newer migrations. Restoring rolls back user, session and token changes too.

The compose example sets a stable `hostname`. Without one, a recreated container gets a new name, and the admin certificate is re-issued with a new serial. That is harmless, and `Paduraksa__Admin__CertificateNames` provides a stable name instead.
