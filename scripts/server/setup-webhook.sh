#!/bin/bash
# Once per server, as root, from /opt/smokemkk (a git clone): the GitHub push webhook (docs/PLAN.md §4.4 "Deploy on push").
# The listener is an unprivileged user that only checks GitHub's signature and leaves a request file;
# systemd sees the file and runs deploy.sh as root. Idempotent; keeps an existing secret.
set -euo pipefail
apt-get install -y -q webhook >/dev/null
id smokehook &>/dev/null || useradd --system --no-create-home --shell /usr/sbin/nologin smokehook
install -d -m 750 -g smokehook /etc/smokemkk
[ -s /etc/smokemkk/webhook-secret ] || (umask 077; openssl rand -hex 32 > /etc/smokemkk/webhook-secret)
(umask 027; cat > /etc/smokemkk/hooks.json <<J
[{
  "id": "deploy",
  "execute-command": "/usr/bin/touch",
  "pass-arguments-to-command": [{ "source": "string", "name": "/run/smokemkk/request" }],
  "response-message": "ok",
  "trigger-rule-mismatch-http-response-code": 403,
  "trigger-rule": { "and": [
    { "match": { "type": "payload-hmac-sha256", "secret": "$(cat /etc/smokemkk/webhook-secret)", "parameter": { "source": "header", "name": "X-Hub-Signature-256" } } },
    { "match": { "type": "value", "value": "refs/heads/main", "parameter": { "source": "payload", "name": "ref" } } }
  ] }
}]
J
)
chgrp smokehook /etc/smokemkk/hooks.json; chmod 640 /etc/smokemkk/hooks.json
cat > /etc/systemd/system/smokemkk-webhook.service <<'U'
[Unit]
Description=Smoke MKK GitHub webhook listener
After=network-online.target
Wants=network-online.target
[Service]
User=smokehook
ExecStart=/usr/bin/webhook -hooks /etc/smokemkk/hooks.json -port 9000 -http-methods POST
RuntimeDirectory=smokemkk
RuntimeDirectoryPreserve=yes
Restart=always
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes
CapabilityBoundingSet=
MemoryMax=100M
[Install]
WantedBy=multi-user.target
U
cat > /etc/systemd/system/smokemkk-deploy.path <<'U'
[Unit]
Description=Deploy Smoke MKK when the webhook asks for it
[Path]
PathExists=/run/smokemkk/request
[Install]
WantedBy=multi-user.target
U
cat > /etc/systemd/system/smokemkk-deploy.service <<'U'
[Unit]
Description=Smoke MKK deploy (fetch main, build, restart)
After=docker.service
[Service]
Type=oneshot
ExecStart=/bin/bash /opt/smokemkk/scripts/server/deploy.sh
TimeoutStartSec=30min
U
systemctl daemon-reload
systemctl enable -q smokemkk-webhook.service smokemkk-deploy.path
systemctl restart smokemkk-webhook.service smokemkk-deploy.path
ufw allow 9000/tcp >/dev/null
systemctl is-active smokemkk-webhook.service smokemkk-deploy.path
