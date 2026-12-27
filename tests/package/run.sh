#!/usr/bin/env bash
# Starts a packed server on a clean Debian 13, which is what the Proxmox container runs, and checks its llama-server too.
# Usage: tests/package/run.sh sonkin-recipes-server-linux-x64.tar.gz
set -euo pipefail

folder=$(dirname "$(realpath "$1")") name=$(basename "$1")
(cd "$folder" && sha256sum --check "$name.sha256")

docker run --rm --volume "$folder:/packages:ro" --env NAME="$name" debian:13 bash -euc '
  apt-get update -qq
  DEBIAN_FRONTEND=noninteractive apt-get install -qq --no-install-recommends ca-certificates curl libgomp1 libicu76 libssl3t64 > /dev/null
  mkdir /app
  tar --extract --gzip --file "/packages/$NAME" --directory /app
  echo "Version $(cat /app/VERSION)"

  LD_LIBRARY_PATH=/app/llama /app/llama/llama-server --version
  if LD_LIBRARY_PATH=/app/llama ldd /app/llama/llama-server /app/llama/*.so | grep "not found"; then exit 1; fi

  DataPath=/data ASPNETCORE_HTTP_PORTS=8080 /app/SonkinRecipes.Server > /server.log 2>&1 &
  if ! curl --silent --show-error --fail --retry 30 --retry-delay 1 --retry-connrefused http://localhost:8080/healthz; then cat /server.log; exit 1; fi
  echo
  curl --silent --show-error --fail --output /dev/null http://localhost:8080/
  grep "setup code" /server.log
'
