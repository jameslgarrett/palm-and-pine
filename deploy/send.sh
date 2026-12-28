#!/usr/bin/env bash
# Builds the app with Aspire, sends it to a server and starts it. The first time, say where people will open it and which time
# zone the kitchen is in. After that the server is enough:
#
#   deploy/send.sh user@host https://dinner.example.com America/New_York
#   deploy/send.sh user@host
#
# The server needs Docker with its compose plugin, and Caddy in the Docker network "edge" (see server.caddy). The user has to be
# allowed to use sudo without a password. Nothing is built on the server, so it can be a small one. For an Arm server, set
# SERVER_PLATFORM=linux/arm64.
#
# The server makes the passwords itself, the first time, and keeps them in a file that only that user can read. They are never
# on this computer. The images go over ssh and not through a public registry: Claude's command is in one, and isn't ours to publish.
set -euo pipefail

target=${1:?usage: deploy/send.sh user@host [https://address time-zone]}
address=${2:-}
time_zone=${3:-}
folder=${SERVER_FOLDER:-/opt/apps/palm-and-pine}
repo=$(cd "$(dirname "$0")/.." && pwd)
version=$(git -C "$repo" rev-parse --short HEAD)$([ -z "$(git -C "$repo" status --porcelain)" ] || date +-%Y%m%d%H%M%S)

# Not in $TMPDIR: on a Mac that path is so long that ssh refuses to keep its connection in it.
work=$(mktemp -d /tmp/palm-and-pine.XXXXXX)
# One connection for everything: some companies shut out an address that opens many in a row.
server() { ssh -o ControlMaster=auto -o ControlPath="$work/%C" -o ControlPersist=300 "$target" "$@"; }
trap 'ssh -o ControlPath="$work/%C" -O exit "$target" 2>/dev/null || true; rm -rf "$work"' EXIT

if ! server "test -f $folder/.env" && { [ -z "$address" ] || [ -z "$time_zone" ]; }; then
  echo "The app isn't on $target yet. Say where people will open it and the kitchen's time zone, too:" >&2
  echo "  deploy/send.sh $target https://dinner.example.com America/New_York" >&2
  exit 1
fi

echo "Building version $version ..."
aspire publish --apphost "$repo/src/MealPlanner.AppHost" --output-path "$work/files" --non-interactive --nologo > "$work/log" || { cat "$work/log" >&2; exit 1; }
aspire do build --apphost "$repo/src/MealPlanner.AppHost" --output-path "$work/files" --non-interactive --nologo > "$work/log" || { cat "$work/log" >&2; exit 1; }
docker tag apiservice:latest "palm-and-pine-app:$version"
docker tag mcp:latest "palm-and-pine-mcp:$version"

echo "Sending it to $target ..."
docker save "palm-and-pine-app:$version" "palm-and-pine-mcp:$version" | gzip -1 | server "gunzip | sudo docker load -q"
docker image rm "palm-and-pine-app:$version" "palm-and-pine-mcp:$version" > /dev/null   # only these names: the server has them now
server "sudo mkdir -p $folder && sudo chown \$(id -u):\$(id -g) $folder && tar -C $folder -xf - --no-same-owner" \
  < <(cp "$work/files/.env" "$work/files/settings.example" && COPYFILE_DISABLE=1 tar -C "$work/files" --no-xattrs -cf - docker-compose.yaml settings.example)

echo "Starting it ..."
server "cd $folder && VERSION='$version' ADDRESS='$address' TIME_ZONE='$time_zone' sh -s" <<'ON_SERVER'
set -eu   # this script arrives as input, so nothing it starts may read any: hence each "< /dev/null"
umask 077
touch .env
# What this version asks for and the server has no value for yet. A value that is there already is never changed.
for name in $(sed -n 's/^\([A-Z0-9_]*\)=.*/\1/p' settings.example); do
  grep -q "^$name=" .env && continue
  case $name in
    *_IMAGE) continue ;;
    *_PORT) value=8080 ;;
    STARTER_PASSWORD) value="Aa1-$(openssl rand -hex 12)" ;;
    *_PASSWORD) value=$(openssl rand -hex 24) ;;
    REMOTE_ADDRESS) value=$ADDRESS ;;
    TIME_ZONE) value=$TIME_ZONE ;;
    *) value=; echo "  $name has no value yet. The app works without it. To set it, edit $PWD/.env." ;;
  esac
  echo "$name=$value" >> .env
done

before=$(cat running-version 2> /dev/null || true)   # the last one that did start
use() { sed -i -e '/^APISERVICE_IMAGE=/d' -e '/^MCP_IMAGE=/d' .env; printf 'APISERVICE_IMAGE=palm-and-pine-app:%s\nMCP_IMAGE=palm-and-pine-mcp:%s\n' "$1" "$1" >> .env; }
use "$VERSION"
sudo docker network inspect edge > /dev/null 2>&1 < /dev/null || sudo docker network create edge > /dev/null < /dev/null
if ! sudo docker compose up -d --wait --wait-timeout 180 < /dev/null; then
  echo "Version $VERSION did not start. The last lines of its log:" >&2
  sudo docker compose logs --tail 40 apiservice mcp >&2 < /dev/null || true
  [ -z "$before" ] || echo "The version before is still here. To go back to it, put $before in place of $VERSION in $PWD/.env and run: sudo docker compose up -d" >&2
  exit 1
fi

# Keep this version and the one before, to go back to. The older ones would fill the disk.
for app in palm-and-pine-app palm-and-pine-mcp; do
  sudo docker image ls "$app" --format '{{.Tag}}' < /dev/null | grep -v -x -e "$VERSION" -e "${before:-$VERSION}" | while read -r old; do sudo docker image rm "$app:$old" > /dev/null < /dev/null; done
done
echo "$VERSION" > running-version
echo "Version $VERSION is running."
ON_SERVER
