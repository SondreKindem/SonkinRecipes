#!/usr/bin/env bash
# Packs the server for computers without Docker: the server with .NET included, and the program that runs AI models.
# Usage: scripts/pack-server.sh 0.3.0 linux-x64|linux-arm64 output-folder
# Needs the .NET SDK.
set -euo pipefail

version=$1 runtime=$2 output=$(realpath -m "$3")
cd "$(dirname "$0")/.."

# The same version of llama.cpp as in the Docker image. The image's own copy only runs on newer systems than Debian 13.
# After changing the version in the Dockerfile, change these checksums too.
llama=$(grep -oP 'llama\.cpp:server-\Kb\d+' Dockerfile)
case $runtime in
  linux-x64) processor=x64 checksum=c3522f56f9283d598c215741ce1e3ef1fc9f1e04ddd056a886d3e3daa7562e47 ;;
  linux-arm64) processor=arm64 checksum=db6e108f678c1a29e975d3ddb38679dbecbcab541271d6bc0388f113233c1538 ;;
  *) echo "Unknown runtime: $runtime" >&2; exit 1 ;;
esac

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
files=$work/files
mkdir -p "$files/llama" "$output"

dotnet publish src/SonkinRecipes.Server --runtime "$runtime" --self-contained --output "$files"

curl --fail --silent --show-error --location --retry 3 --output "$work/llama.tar.gz" \
  "https://github.com/ggml-org/llama.cpp/releases/download/$llama/llama-$llama-bin-ubuntu-$processor.tar.gz"
sha256sum --check <<< "$checksum  $work/llama.tar.gz"
tar --extract --gzip --file "$work/llama.tar.gz" --directory "$files/llama" --strip-components=1 --wildcards \
  '*/llama-server' '*/lib*.so*' '*/LICENSE'

echo "$version" > "$files/VERSION"

# The Proxmox script downloads these by name, so the names stay the same in every release.
name=sonkin-recipes-server-$runtime.tar.gz
tar --create --gzip --owner=0 --group=0 --numeric-owner --file "$output/$name" --directory "$files" .
cd "$output"
sha256sum "$name" > "$name.sha256"
