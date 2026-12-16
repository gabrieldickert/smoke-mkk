#!/bin/bash
# Runs on the server as smokemkk-deploy.service (docs/PLAN.md §4.4 "Deploy on push"): fetch main, build, restart what changed.
# Log: journalctl -u smokemkk-deploy
# A failed build leaves the running containers alone.
# ponytail: no automatic rollback; `git revert` + push, or `git checkout <commit>` here and `docker compose up -d --build`.
set -euo pipefail
main() {   # a function, so bash has read the whole file before git replaces it
  cd /opt/smokemkk
  rm -f /run/smokemkk/request   # first: a push during this run leaves a new request and starts another run
  local old; old=$(git rev-parse HEAD)
  git fetch -q origin main
  git reset -q --hard origin/main
  echo "Deploying $(git log -1 --format='%h %s' | cut -c1-100)"
  docker compose --env-file "$([ -f .env ] && echo .env || echo .env.example)" build --quiet
  if [ ! -f .env ]; then
    echo "No .env yet: images built, nothing started."
    return
  fi
  docker compose up -d --remove-orphans
  # The Caddyfile is a single-file mount: git writes a new file, the running container still sees the old one.
  git diff --quiet "$old" HEAD -- Caddyfile || docker compose restart caddy
  docker image prune -f >/dev/null
  docker builder prune -f --keep-storage 8GB >/dev/null
  for _ in $(seq 60); do
    if docker compose exec -T web wget -qO /dev/null http://api:8080/health 2>/dev/null; then echo "Deployed, backend healthy."; return; fi
    sleep 5
  done
  echo "Backend not healthy after 5 minutes: docker compose logs api"; return 1
}
main; exit
