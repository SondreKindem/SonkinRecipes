#!/usr/bin/env bash
# Installs a release of Sonkin Recipes in this container, or updates to it. Needs Debian 13.
# sonkin-recipes.sh runs this when it has made the container, and so does the "update" command inside it.
#
#   install.sh v0.3.0
set -Eeuo pipefail
umask 022

repo=SondreKindem/SonkinRecipes
tag=${1:?Give the version to install, such as v0.3.0}

app=/opt/sonkin-recipes
previous=/opt/sonkin-recipes.previous
data=/var/lib/sonkin-recipes
settings=/etc/sonkin-recipes.env
unit=/etc/systemd/system/sonkin-recipes.service

current=
work=
replacing=

say() { printf '\e[1;34m•\e[0m %s\n' "$*"; }
ok() { printf '\e[1;32m✓\e[0m %s\n' "$*"; }
fail() { printf '\e[1;31m✗\e[0m %s\n' "$*" >&2; exit 1; }

# Runs a command and only shows what it said if it fails.
quietly() {
  "$@" >"$work/log" 2>&1 </dev/null || { cat "$work/log" >&2; return 1; }
}

# Whatever stops an update halfway, the version that worked comes back, with the database as it was.
finish() {
  local code=$?
  trap - EXIT
  trap '' INT TERM HUP
  set +e
  if [[ -n $replacing ]]; then
    say "Going back to version $current"
    systemctl stop sonkin-recipes
    # The program is moved last, so the rest of the copy is complete when it is there.
    if [[ -d $previous/app ]]; then
      rm -rf "${app:?}" "${data:?}"/recipes.db*
      cp -a "$previous"/data/recipes.db* "$data/"
      cp -a "$previous/unit" "$unit"
      mv "$previous/app" "$app"
    fi
    systemctl daemon-reload
    systemctl reset-failed sonkin-recipes
    if systemctl start sonkin-recipes && answers; then
      rm -rf "${previous:?}"
      echo "Version $current is running again, and the recipes are as they were before the update."
    else
      echo "Version $current did not start either. See 'journalctl -u sonkin-recipes'." >&2
    fi
  fi
  if [[ -n $work ]]; then rm -rf "${work:?}"; fi
  exit "$code"
}
trap finish EXIT
trap 'exit 130' INT TERM HUP

write_unit() {
  cat >"$unit" <<UNIT
[Unit]
Description=Sonkin Recipes
After=network-online.target
Wants=network-online.target

[Service]
User=sonkin-recipes
WorkingDirectory=$app
ExecStart=$app/SonkinRecipes.Server
Environment=DataPath=$data ASPNETCORE_HTTP_PORTS=8080
EnvironmentFile=-$settings
StateDirectory=sonkin-recipes
StateDirectoryMode=0700
NoNewPrivileges=true
Restart=on-failure
RestartSec=5

[Install]
WantedBy=multi-user.target
UNIT
  systemctl daemon-reload
}

write_update_command() {
  # A new file is moved into place, since the old one may be in use.
  cat >/usr/bin/.update.new <<UPDATE
#!/usr/bin/env bash
# Updates Sonkin Recipes to the latest release.
set -euo pipefail
((EUID == 0)) || { echo "Run this as root." >&2; exit 1; }
tag=\$(curl -fsS -o /dev/null -w '%{redirect_url}' https://github.com/$repo/releases/latest)
[[ \$tag == */tag/* ]] || { echo "GitHub did not say which version is the latest." >&2; exit 1; }
tag=\${tag##*/}
script=\$(curl -fsSL "https://raw.githubusercontent.com/$repo/\$tag/proxmox/install.sh")
exec bash -c "\$script" update "\$tag"
UPDATE
  chmod 755 /usr/bin/.update.new
  mv /usr/bin/.update.new /usr/bin/update
}

# Waits until the server is ready. Changing the database for a new version can take a while.
answers() {
  local i
  for ((i = 0; i < 120; i++)); do
    if curl -fs --noproxy '*' -o /dev/null http://127.0.0.1:8080/healthz; then return 0; fi
    # A server that stops is started again after five seconds, and then it has failed once.
    if [[ $(systemctl show -P NRestarts sonkin-recipes) -ge 2 ]]; then return 1; fi
    sleep 1
  done
  return 1
}

main() {
  local arch package url started code

  ((EUID == 0)) || fail "Run this as root."
  if [[ -f $app/VERSION ]]; then current=$(cat "$app/VERSION"); fi
  if [[ $current == "${tag#v}" ]]; then
    ok "Sonkin Recipes $current is already the latest version."
    return
  fi

  case $(dpkg --print-architecture) in
    amd64) arch=x64 ;;
    arm64) arch=arm64 ;;
    *) fail "Sonkin Recipes only runs on 64-bit Intel, AMD and ARM processors." ;;
  esac
  # On the same disk as the program, so that it can be moved into place.
  work=$(mktemp -d /opt/.sonkin-recipes.XXXXXX)

  say "Installing what Sonkin Recipes needs from Debian"
  export DEBIAN_FRONTEND=noninteractive
  quietly apt-get update || fail "Debian's package list could not be updated."
  quietly apt-get install -y --no-install-recommends ca-certificates curl libgomp1 libicu76 libssl3t64 libstdc++6 tzdata ||
    fail "Debian's packages could not be installed."

  say "Downloading Sonkin Recipes ${tag#v}"
  package=sonkin-recipes-server-linux-$arch.tar.gz
  url=https://github.com/$repo/releases/download/$tag/$package
  quietly curl -fsSL --retry 3 -o "$work/$package" "$url" || fail "$url could not be downloaded."
  quietly curl -fsSL --retry 3 -o "$work/$package.sha256" "$url.sha256" || fail "$url.sha256 could not be downloaded."
  (cd "$work" && sha256sum --quiet -c "$package.sha256") || fail "The download is damaged. Try again."
  mkdir "$work/app"
  tar -xzf "$work/$package" -C "$work/app" --no-same-owner || fail "The download could not be unpacked."
  [[ $(cat "$work/app/VERSION") == "${tag#v}" ]] || fail "The download is not version ${tag#v}."
  chmod 755 "$work/app"
  rm "${work:?}/${package:?}"

  id -u sonkin-recipes >/dev/null 2>&1 ||
    useradd --system --home-dir "$data" --shell /usr/sbin/nologin sonkin-recipes
  if [[ ! -f $settings ]]; then
    cat >"$settings" <<'SETTINGS'
# Settings for Sonkin Recipes, one NAME=value per line. The README lists them.
# Run "systemctl restart sonkin-recipes" after a change.
#ForcePasswordSignIn=true
SETTINGS
    chmod 600 "$settings"
  fi

  if [[ -n $current ]]; then
    say "Replacing version $current"
    rm -rf "${previous:?}"
    mkdir -m 700 "$previous" "$previous/data"
    replacing=1
    systemctl stop sonkin-recipes
    # A new version can change the database. The pictures are left alone.
    cp -a "$data"/recipes.db* "$previous/data/"
    cp -a "$unit" "$previous/unit"
    mv "$app" "$previous/app"
  fi
  mv "$work/app" "$app"
  write_unit
  started=$(date +%s)
  quietly systemctl enable sonkin-recipes
  systemctl reset-failed sonkin-recipes 2>/dev/null || true
  systemctl start sonkin-recipes
  if ! answers; then
    journalctl -u sonkin-recipes --since "@$started" --no-pager -n 40 >&2 || true
    fail "Sonkin Recipes ${tag#v} did not start."
  fi
  write_update_command
  replacing=
  rm -rf "${previous:?}"

  ok "Sonkin Recipes ${tag#v} is running${current:+ (it was $current)}"
  # The server only says this while it has no admin.
  code=$(journalctl -u sonkin-recipes --since "@$started" --no-pager -o cat |
    sed -n 's/.*enter this setup code: //p' | tail -n 1)
  if [[ -n $code ]]; then echo "  Setup code for the first admin: $code"; fi
}

main
