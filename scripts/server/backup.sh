#!/bin/bash
# Nightly on the server (smokemkk-backup.timer, 03:00 Berlin; docs/PLAN.md §4.4 "Backup"; NF7): one archive per run with
# the database, media, Umbraco's data-protection keys and .env. Kept 30 days. `backup.sh install` sets up the timer.
# Log: journalctl -u smokemkk-backup
# ponytail: same disk only, so a lost server loses the backups too; NF7's encrypted off-server copy follows once the storage is chosen.
set -euo pipefail
umask 077; export COMPOSE_PROGRESS=quiet
DIR=/var/backups/smokemkk; KEEP_DAYS=30; MIN_FREE_GB=10

if [ "${1:-}" = install ]; then
  cat > /etc/systemd/system/smokemkk-backup.service <<'U'
[Unit]
Description=Smoke MKK backup (database, media, keys)
After=docker.service
[Service]
Type=oneshot
ExecStart=/bin/bash /opt/smokemkk/scripts/server/backup.sh
Nice=19
IOSchedulingClass=idle
MemoryMax=300M
TimeoutStartSec=1h
U
  cat > /etc/systemd/system/smokemkk-backup.timer <<'U'
[Unit]
Description=Smoke MKK backup every night
[Timer]
OnCalendar=*-*-* 03:00:00 Europe/Berlin
Persistent=true
[Install]
WantedBy=timers.target
U
  systemctl daemon-reload; systemctl enable -q --now smokemkk-backup.timer
  systemctl list-timers smokemkk-backup.timer --no-pager --no-legend
  exit
fi

cd /opt/smokemkk
mkdir -p "$DIR"; T=$(mktemp -d "$DIR/.tmp.XXXXXX")
trap 'rm -rf "$T"; docker compose exec -T -u root db rm -f /var/opt/mssql/backup.bak </dev/null' EXIT
free=$(df --output=avail -BG "$DIR" | tail -1 | tr -dc 0-9)
[ "$free" -ge "$MIN_FREE_GB" ] || { echo "Only $free GB free, need $MIN_FREE_GB: no backup made, old ones kept."; exit 1; }
docker compose exec -T db bash -c '/opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -i /dev/stdin' \
  <<< "BACKUP DATABASE SmokeMkk TO DISK='/var/opt/mssql/backup.bak' WITH INIT, FORMAT, CHECKSUM, COPY_ONLY" | tail -1
docker compose cp db:/var/opt/mssql/backup.bak "$T/SmokeMkk.bak"
docker compose cp api:/app/wwwroot/media "$T/media"
docker compose cp api:/app/umbraco/Data/DataProtection-Keys "$T/keys"
cp .env "$T/env"
F="$DIR/$(TZ=Europe/Berlin date +%F_%H%M).tar.gz"
tar czf "$T/out.part" -C "$T" SmokeMkk.bak media keys env && gzip -t "$T/out.part" && mv "$T/out.part" "$F"
find "$DIR" -maxdepth 1 -name '*.tar.gz' -mtime +$((KEEP_DAYS - 1)) -delete   # only reached after a good backup
echo "Backup $(basename "$F") $(du -h "$F" | cut -f1); $(ls "$DIR" | wc -l) kept, $(du -ch "$DIR"/*.tar.gz | tail -1 | cut -f1) in total, $free GB free."
