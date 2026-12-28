#!/usr/bin/env bash
# Makes an LXC container on Proxmox VE and installs Sonkin Recipes in it. Run this in the shell of the Proxmox server:
#
#   bash -c "$(curl -fsSL https://raw.githubusercontent.com/SondreKindem/SonkinRecipes/main/proxmox/sonkin-recipes.sh)"
#
# Every setting below can be set beforehand, for example: export var_ram=2048
set -Eeuo pipefail
# The language of your own computer can come along over SSH, and Proxmox's tools complain when they do not have it.
export LC_ALL=C.UTF-8

repo=SondreKindem/SonkinRecipes

ctid=${var_ctid:-}
hostname=${var_hostname:-sonkin-recipes}
cpu=${var_cpu:-2}
ram=${var_ram:-4096}
disk=${var_disk:-10}
bridge=${var_brg:-vmbr0}
net=${var_net:-dhcp}
gateway=${var_gateway:-}
vlan=${var_vlan:-}
storage=${var_container_storage:-}
template_storage=${var_template_storage:-}

log=$(mktemp)
created=

say() { printf '\e[1;34m•\e[0m %s\n' "$*"; }
ok() { printf '\e[1;32m✓\e[0m %s\n' "$*"; }
fail() { printf '\e[1;31m✗\e[0m %s\n' "$*" >&2; exit 1; }

# Runs a command and only shows what it said if it fails.
quietly() {
  "$@" >"$log" 2>&1 </dev/null || { cat "$log" >&2; return 1; }
}

# Asks for a setting, and keeps what it was if the answer is empty.
ask() { # name of the variable, question
  local answer
  read -rp "  $2 [${!1:-none}]: " answer
  [[ -z $answer ]] || printf -v "$1" '%s' "$answer"
}

# The storage to use for a kind of content. Asks if there are several and none is the usual one.
pick_storage() { # kind of content, what it is for, usual names
  local found name usual
  mapfile -t found < <(pvesm status --content "$1" 2>/dev/null | awk 'NR > 1 && $3 == "active" { print $1 }')
  ((${#found[@]})) || fail "No active storage can hold $2. Turn it on under Datacenter > Storage."
  if ((${#found[@]} == 1)); then echo "${found[0]}"; return; fi
  for usual in "${@:3}"; do
    for name in "${found[@]}"; do
      if [[ $name == "$usual" ]]; then echo "$name"; return; fi
    done
  done
  [[ -t 0 ]] || fail "Several storages can hold $2 (${found[*]}). Set var_container_storage and var_template_storage."
  echo "Which storage should hold $2?" >&2
  PS3="Number: "
  select name in "${found[@]}"; do
    if [[ -n $name ]]; then echo "$name"; return; fi
  done
  exit 1
}

finish() {
  local code=$? answer=
  trap - EXIT
  rm -f "${log:?}"
  if ((code)) && [[ -n $created ]]; then
    echo
    if [[ -t 0 ]]; then read -rp "The installation did not finish. Remove container $ctid again? [y/N]: " answer || true; fi
    if [[ $answer == [Yy]* ]]; then
      pct stop "$ctid" >/dev/null 2>&1 || true
      pct destroy "$ctid" >/dev/null && echo "Container $ctid is removed."
    else
      echo "Container $ctid is still there. Look inside with 'pct enter $ctid', or remove it with 'pct stop $ctid; pct destroy $ctid'."
    fi
  fi
  exit "$code"
}
trap finish EXIT
trap 'exit 130' INT TERM HUP

main() {
  local tag installer template net0 ip answer i

  printf '\n\e[1mSonkin Recipes\e[0m in a Proxmox container\n\n'
  ((EUID == 0)) || fail "Run this as root."
  { command -v pct && command -v pveam; } >/dev/null || fail "Run this in the shell of a Proxmox VE server."
  [[ $(uname -m) == x86_64 ]] || fail "This script only supports Proxmox VE on 64-bit Intel and AMD processors."

  # The address of the latest release leads to its tag. This has no request limit, unlike GitHub's API.
  tag=$(curl -fsS -o /dev/null -w '%{redirect_url}' "https://github.com/$repo/releases/latest") ||
    fail "GitHub could not be reached."
  [[ $tag == */tag/* ]] || fail "There is no release of Sonkin Recipes to install yet."
  tag=${tag##*/}
  installer=$(curl -fsSL "https://raw.githubusercontent.com/$repo/$tag/proxmox/install.sh") ||
    fail "The installer for $tag could not be downloaded."

  [[ -n $ctid ]] || ctid=$(pvesh get /cluster/nextid)
  [[ -n $storage ]] || storage=$(pick_storage rootdir "the container" local-lvm local-zfs)
  [[ -n $template_storage ]] || template_storage=$(pick_storage vztmpl "the Debian template" local)

  cat <<SETTINGS
  Version    ${tag#v}
  Container  $ctid ($hostname), Debian 13, unprivileged
  Size       $cpu cores, $ram MB memory, $disk GB disk on $storage
  Network    $bridge${vlan:+, VLAN $vlan}, $net${gateway:+, gateway $gateway}

SETTINGS
  if [[ -t 0 ]]; then
    read -rp "Use these settings? [Y/n]: " answer
    if [[ $answer == [Nn]* ]]; then
      ask ctid "Container ID"
      ask hostname "Host name"
      ask cpu "Processor cores"
      ask ram "Memory in MB"
      ask disk "Disk in GB"
      ask storage "Storage for the container"
      ask bridge "Network bridge"
      ask vlan "VLAN tag"
      ask net "IPv4 address, dhcp or like 192.168.1.50/24"
      if [[ $net != dhcp ]]; then ask gateway "Gateway"; fi
    fi
    echo
  fi

  say "Getting the Debian 13 template"
  quietly pveam update || true
  template=$(pveam available --section system | awk '$2 ~ /^debian-13-standard_.*_amd64/ { print $2 }' | sort -V | tail -n 1)
  [[ -n $template ]] || fail "Proxmox does not offer a Debian 13 template. Update Proxmox VE and try again."
  if [[ $(pveam list "$template_storage") != *"/$template"* ]]; then
    quietly pveam download "$template_storage" "$template" || fail "The template could not be downloaded."
  fi

  say "Making container $ctid"
  net0="name=eth0,bridge=$bridge,ip=$net"
  if [[ $net != dhcp && -n $gateway ]]; then net0+=",gw=$gateway"; fi
  if [[ -n $vlan ]]; then net0+=",tag=$vlan"; fi
  # Debian 13's systemd needs nesting to work properly in a container.
  quietly pct create "$ctid" "$template_storage:vztmpl/$template" --hostname "$hostname" --ostype debian \
    --unprivileged 1 --features nesting=1 --cores "$cpu" --memory "$ram" --swap 512 --rootfs "$storage:$disk" \
    --net0 "$net0" --onboot 1 --tags recipes --description "Sonkin Recipes: https://github.com/$repo" ||
    fail "The container could not be made."
  created=1
  quietly pct start "$ctid" || fail "The container could not be started."

  say "Waiting for the network"
  for ((i = 0; ; i++)); do
    if pct exec "$ctid" -- getent hosts github.com >/dev/null 2>&1 </dev/null; then break; fi
    ((i < 30)) || fail "The container cannot reach the internet. Check the network settings."
    sleep 2
  done

  # The container has no root password, so its console in Proxmox opens without one.
  # shellcheck disable=SC2016
  quietly pct exec "$ctid" -- bash -c 'd=/etc/systemd/system/container-getty@1.service.d; mkdir -p $d
    printf "[Service]\nExecStart=\nExecStart=-/sbin/agetty --autologin root --noclear --keep-baud tty%%I 115200,38400,9600 \$TERM\n" >$d/autologin.conf
    systemctl daemon-reload; systemctl restart container-getty@1' ||
    say "The console in Proxmox will ask for a password. Use 'pct enter $ctid' instead."

  pct exec "$ctid" -- bash -c "$installer" install "$tag" </dev/null ||
    fail "Sonkin Recipes could not be installed."

  ip=$(pct exec "$ctid" -- hostname -I </dev/null | awk '{ print $1 }')
  cat <<DONE

  Open     http://$ip:8080
  Update   type 'update' in the container's console, or 'pct exec $ctid -- update' here

DONE
}

main
