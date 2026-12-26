#!/usr/bin/env bash
set -euo pipefail

if [ $# -lt 2 ]; then
    echo "Usage: $0 <package_folder> <docker_image> ..." >&2
    exit 1
fi

package_folder=$(realpath "$1")
shift
test_folder=$(cd "$(dirname "$0")" && pwd)
install_script="$test_folder/../../packaging/linux/install.sh"

work_folder=$(mktemp -d)
server_process=''
trap 'kill $server_process 2> /dev/null || true; rm -rf "$work_folder"' EXIT

mkdir "$work_folder/served"
python3 "$test_folder/download_server.py" "$work_folder/served" "$work_folder/port" &
server_process=$!
until [ -s "$work_folder/port" ]; do sleep 0.1; done
base_url="http://127.0.0.1:$(cat "$work_folder/port")"

openssl ecparam -name secp384r1 -genkey -noout -out "$work_folder/key.pem"
openssl ec -in "$work_folder/key.pem" -pubout -out "$work_folder/public-key.pem" 2> /dev/null

create_channel() {
    local channel=$1 require_signature=$2 folder="$work_folder/served/$1"
    cp -r "$package_folder" "$folder"
    openssl dgst -sha256 -sign "$work_folder/key.pem" -out "$folder/SHA256SUMS.sig" "$folder/SHA256SUMS"
    sed -e "s|{{BASE_URL}}|$base_url|" -e "s|{{CHANNEL}}|$channel|" -e "s|{{REQUIRE_SIGNATURE}}|$require_signature|" \
        -e "/^signing_key='-----BEGIN PUBLIC KEY-----\$/,/^-----END PUBLIC KEY-----'\$/c signing_key='$(sed ':a;N;$!ba;s/\n/\\n/g' "$work_folder/public-key.pem")'" \
        "$install_script" > "$folder/install.sh"
    ! grep -q '{{' "$folder/install.sh"
}

create_channel release true
create_channel dev false
rm "$work_folder/served/dev/SHA256SUMS.sig"
create_channel changed-package true
for file in pingt.deb pingt.rpm pingt.tar.gz; do echo changed >> "$work_folder/served/changed-package/$file"; done
create_channel changed-checksums true
(cd "$work_folder/served/changed-checksums" && for file in pingt.deb pingt.rpm pingt.tar.gz; do echo changed >> "$file"; done && sha256sum pingt.* > SHA256SUMS)

failed_images=()
for image in "$@"; do
    echo "::group::$image"
    docker run --rm --network host --env "BASE_URL=$base_url" --volume "$test_folder/check-install.sh:/check-install.sh:ro" "$image" bash /check-install.sh || failed_images+=("$image")
    echo '::endgroup::'
done

if [ ${#failed_images[@]} -gt 0 ]; then
    echo "Failed: ${failed_images[*]}"
    exit 1
fi
echo "Passed: $*"
