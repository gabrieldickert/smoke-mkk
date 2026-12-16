#!/bin/bash
# Put a backup back (docs/PLAN.md §4.4 "Backup"): bash scripts/server/restore.sh /var/backups/smokemkk/<file>.tar.gz
# Replaces the database, media and keys of the running stack with the backup's. .env is not restored; on a new server copy `env` from the archive first.
# Rehearsal without touching the live site: COMPOSE_PROJECT_NAME=restoretest SERVICES="api web" in front, then
# docker compose -p restoretest down -v
set -euo pipefail
umask 077; export COMPOSE_PROGRESS=quiet
F=$(realpath "$1"); cd /opt/smokemkk
T=$(mktemp -d /var/backups/smokemkk/.restore.XXXXXX); trap 'rm -rf "$T"' EXIT
tar xzf "$F" -C "$T"
docker compose stop api web
docker compose up -d --wait db
docker compose cp "$T/SmokeMkk.bak" db:/var/opt/mssql/restore.bak
docker compose exec -T -u root db chmod 644 /var/opt/mssql/restore.bak </dev/null
docker compose exec -T db bash -c '/opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -i /dev/stdin' <<'Q' | tail -1
IF DB_ID('SmokeMkk') IS NOT NULL ALTER DATABASE SmokeMkk SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE SmokeMkk FROM DISK='/var/opt/mssql/restore.bak' WITH REPLACE, CHECKSUM;
ALTER DATABASE SmokeMkk SET MULTI_USER;
-- The login is created anew on a new server; db-init then maps it to a fresh user.
EXEC('USE SmokeMkk; IF USER_ID(''smokemkk'') IS NOT NULL DROP USER smokemkk');
Q
docker compose exec -T -u root db rm /var/opt/mssql/restore.bak </dev/null
tar c -C "$T" media keys | docker compose run --rm --no-deps -T --entrypoint sh api -c '
  find wwwroot/media -mindepth 1 -delete; mkdir -p umbraco/Data/DataProtection-Keys; find umbraco/Data/DataProtection-Keys -mindepth 1 -delete
  mkdir /tmp/r && tar x --no-same-owner -C /tmp/r && cp -r /tmp/r/media/. wwwroot/media/ && cp -r /tmp/r/keys/. umbraco/Data/DataProtection-Keys/'
docker compose up -d ${SERVICES:-}
for _ in $(seq 60); do
  if docker compose exec -T web wget -qO /dev/null http://api:8080/health </dev/null 2>/dev/null; then echo "Restored $(basename "$F"), backend healthy."; exit; fi
  sleep 5
done
echo "Restored, but the backend is not healthy: docker compose logs api"; exit 1
