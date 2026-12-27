#!/usr/bin/env bash
# Packs the server for computers without Docker: the server with .NET included, and the program that runs AI models.
# Usage: scripts/pack-server.sh 0.3.0 linux-x64|linux-arm64 output-folder
# Needs the .NET SDK and Docker.
set -euo pipefail

version=$1 runtime=$2 output=$(realpath -m "$3")
cd "$(dirname "$0")/.."
case $runtime in
  linux-x64) platform=linux/amd64 ;;
  linux-arm64) platform=linux/arm64 ;;
  *) echo "Unknown runtime: $runtime" >&2; exit 1 ;;
esac

files=$(mktemp -d)
trap 'rm -rf "$files"' EXIT
chmod 755 "$files"

dotnet publish src/SonkinRecipes.Server --runtime "$runtime" --self-contained --output "$files"
docker buildx build --platform "$platform" --target llama-files --output "type=local,dest=$files/llama" .
echo "$version" > "$files/VERSION"

# The Proxmox script downloads these by name, so the names stay the same in every release.
name=sonkin-recipes-server-$runtime.tar.gz
mkdir -p "$output"
tar --create --gzip --owner=0 --group=0 --numeric-owner --file "$output/$name" --directory "$files" .
cd "$output"
sha256sum "$name" > "$name.sha256"
