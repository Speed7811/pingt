#!/usr/bin/env bash
set -euo pipefail

nfpm_image='goreleaser/nfpm:v2.49.2'

if [ $# -ne 3 ]; then
    echo "Usage: $0 <executable> <version> <output_folder>" >&2
    exit 1
fi

executable=$(realpath "$1")
version=$2
output_folder=$(realpath -m "$3")
source_folder=$(cd "$(dirname "$0")" && pwd)
license_file="$source_folder/../../LICENSE"

staging_folder=$(mktemp -d)
trap 'rm -rf "$staging_folder"' EXIT

install -D -m 755 "$executable" "$staging_folder/pingt"
install -m 644 "$license_file" "$source_folder/nfpm.yaml" "$staging_folder"
install -m 755 "$source_folder/postinstall.sh" "$staging_folder"

mkdir -p "$output_folder"

tar --create --gzip --file "$output_folder/pingt.tar.gz" --directory "$staging_folder" \
    --owner=0 --group=0 --transform 's,^,pingt/,' pingt LICENSE

for packager in deb rpm; do
    docker run --rm --user "$(id -u):$(id -g)" --env "PINGT_VERSION=$version" \
        --volume "$staging_folder:/staging:ro" --volume "$output_folder:/output" --workdir /staging \
        "$nfpm_image" package --config nfpm.yaml --packager "$packager" --target "/output/pingt.$packager"
done

cd "$output_folder"
sha256sum pingt.deb pingt.rpm pingt.tar.gz > SHA256SUMS
cat SHA256SUMS
