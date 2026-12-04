#!/usr/bin/env bash
# The cloud image as Render starts it (ADR-0068, docs/DEPLOY.md): Production, an empty PostgreSQL
# given as a URL, email off, the demo office seeded, a bootstrap Admin - then what a visitor and
# a search engine get. CI runs it; so can anyone with Docker. Usage: check-cloud-image.sh <image>
set -uo pipefail
IMAGE="${1:-smartdesk-cloud}"
NET=sd-cloud-test
BASE=http://localhost:8099
fail=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fail=1; fi; }

docker rm -f sd-cloud-app sd-cloud-pg >/dev/null 2>&1
docker network rm "$NET" >/dev/null 2>&1
docker network create "$NET" >/dev/null
docker run -d --name sd-cloud-pg --network "$NET" \
  -e POSTGRES_USER=app -e POSTGRES_PASSWORD=app -e POSTGRES_DB=smartdesk postgres:17-alpine >/dev/null
for i in $(seq 1 60); do docker exec sd-cloud-pg pg_isready -U app -d smartdesk >/dev/null 2>&1 && break; sleep 1; done

ADMIN_EMAIL=owner@example.com
ADMIN_PASSWORD="Cloud-Test-${RANDOM}x9!"
docker run -d --name sd-cloud-app --network "$NET" -p 8099:8080 --memory 512m \
  -e ASPNETCORE_ENVIRONMENT=Production -e PORT=8080 -e DOTNET_gcServer=0 \
  -e ConnectionStrings__DefaultConnection="postgresql://app:app@sd-cloud-pg:5432/smartdesk?sslmode=disable" \
  -e Jwt__Key="$(openssl rand -base64 48)" -e RENDER_EXTERNAL_URL="$BASE" \
  -e BootstrapAdmin__Email="$ADMIN_EMAIL" -e BootstrapAdmin__Password="$ADMIN_PASSWORD" \
  -e BootstrapAdmin__FirstName=Cloud -e BootstrapAdmin__LastName=Owner \
  -e Database__MigrateOnStartup=true -e DemoData__SeedOnStartup=true -e Email__Enabled=false \
  -e ForwardedHeaders__TrustAllProxies=true \
  "$IMAGE" >/dev/null

started=$SECONDS
for i in $(seq 1 120); do
  [ "$(curl -s -o /dev/null -m 3 -w '%{http_code}' $BASE/health)" = 200 ] && break
  sleep 2
done
echo "healthy after $((SECONDS - started))s"

check "the page"                 "curl -fsS $BASE/ | grep -q '<app-root>'"
check "a route of the app"       "curl -fsS $BASE/reservations/mine | grep -q '<app-root>'"
check "the page's description"   "curl -fsS $BASE/ | grep -q 'name=\"description\"'"
check "security headers"         "curl -fsSI $BASE/ | grep -qi '^x-frame-options: DENY'"
check "index checked again"      "curl -fsSI $BASE/ | grep -qi '^cache-control: no-cache'"
check "service worker list"      "curl -fsS $BASE/ngsw.json | grep -q configVersion"
check "manifest type"            "curl -fsSI $BASE/manifest.webmanifest | grep -qi '^content-type: application/manifest+json'"
check "a missing file is 404"    "test \"\$(curl -s -o /dev/null -w '%{http_code}' $BASE/chunk-NOPE1234.js)\" = 404"
check "robots.txt"               "curl -fsS $BASE/robots.txt | grep -q 'Sitemap: $BASE/sitemap.xml'"
check "sitemap.xml"              "curl -fsS $BASE/sitemap.xml | grep -q '<loc>$BASE/</loc>'"
check "the API asks who"         "test \"\$(curl -s -o /dev/null -w '%{http_code}' $BASE/api/assistant)\" = 401"

token=$(curl -fsS -X POST -H 'Content-Type: application/json' \
  -d "{\"email\":\"$ADMIN_EMAIL\",\"password\":\"$ADMIN_PASSWORD\"}" $BASE/api/auth/login | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')
check "the bootstrap Admin signs in" "test -n \"$token\""
check "the demo admin can't"     "test \"\$(curl -s -o /dev/null -w '%{http_code}' -X POST -H 'Content-Type: application/json' -d '{\"email\":\"admin@smartdesk.local\",\"password\":\"SmartDesk123!\"}' $BASE/api/auth/login)\" = 401"
# The demo office comes in once the app answers: give it a minute.
for i in $(seq 1 60); do
  curl -fsS -H "Authorization: Bearer $token" $BASE/api/floor-plans | grep -q '"plan":{' && break
  sleep 2
done
sleep 2
resources=$(curl -fsS -H "Authorization: Bearer $token" $BASE/api/resources | grep -o '"id"' | wc -l)
check "the demo office is there ($resources resources)" "test $resources -ge 20"
plans=$(curl -fsS -H "Authorization: Bearer $token" $BASE/api/floor-plans | grep -o '"plan":{' | wc -l)
check "with its floor plans ($plans)" "test $plans -ge 3"

docker stats --no-stream --format 'memory {{.MemUsage}}' sd-cloud-app
echo "--- warnings and errors in the log:"
docker logs sd-cloud-app 2>&1 | grep -E ' (WRN|ERR|FTL) ' | cut -c1-220 | head -20
exit $fail
