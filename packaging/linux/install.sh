#!/usr/bin/env bash
set -euo pipefail

product='Pingt'
channel='{{CHANNEL}}'
download_url='{{BASE_URL}}/go/pingt-download?channel={{CHANNEL}}&file='
require_signature='{{REQUIRE_SIGNATURE}}'
minimum_glibc_version='2.28'
permission='cap_net_raw'
signing_key='-----BEGIN PUBLIC KEY-----
MHYwEAYHKoZIzj0CAQYFK4EEACIDYgAEcNA5EoQfcViz5fwOOHNKeXZZbudqhIvr
Gt9hxrwoTiN9SPxeIgRNQBJpbk+LbY3Zr867t9NhMPbYLC5/AI8tOp1wKabpfj3R
Op2epUFGsydbYi8HAAjqCridpDf3AaDM
-----END PUBLIC KEY-----'

fail() {
    echo "$1" >&2
    exit 1
}

require_command() {
    command -v "$1" > /dev/null || fail "The command $1 is missing. Install it and run the installation again."
}

check_system() {
    [ "$(id -u)" -eq 0 ] || fail 'Administrator rights are required. Run the installation with sudo.'
    [ "$(uname -s)" = 'Linux' ] && [ "$(uname -m)" = 'x86_64' ] || fail "$product needs a 64-bit Linux (x86_64)."

    local glibc_version
    glibc_version=$(getconf GNU_LIBC_VERSION 2> /dev/null | cut -d ' ' -f 2) || true
    [ -n "$glibc_version" ] || fail "$product needs a Linux with glibc. Alpine Linux is not supported."

    if [ "$(printf '%s\n' "$minimum_glibc_version" "$glibc_version" | sort -V | head -n 1)" != "$minimum_glibc_version" ]; then
        fail "$product needs glibc $minimum_glibc_version or newer, this system has $glibc_version."
    fi
}

get_package_file() {
    local distributions=''

    if [ -r /etc/os-release ]; then
        distributions=$(. /etc/os-release && echo "${ID:-} ${ID_LIKE:-}")
    fi

    if [ -e /run/ostree-booted ]; then
        echo 'pingt.tar.gz'
        return
    fi

    case " $distributions " in
        *' debian '* | *' ubuntu '*)
            command -v apt-get > /dev/null && echo 'pingt.deb' && return ;;
        *' fedora '* | *' rhel '*)
            command -v dnf > /dev/null && echo 'pingt.rpm' && return ;;
        *' suse '* | *' opensuse '*)
            command -v zypper > /dev/null && echo 'pingt.rpm' && return ;;
    esac

    echo 'pingt.tar.gz'
}

download() {
    curl --fail --silent --show-error --location --output "$work_folder/$1" "$download_url$1" || fail "The download of $1 failed."
}

verify_signature() {
    if [ "$require_signature" = 'false' ]; then
        return
    fi

    require_command openssl
    download SHA256SUMS.sig
    echo "$signing_key" > "$work_folder/signing-key.pem"

    openssl dgst -sha256 -verify "$work_folder/signing-key.pem" -signature "$work_folder/SHA256SUMS.sig" "$work_folder/SHA256SUMS" > /dev/null 2>&1 \
        || fail 'The signature is not valid. Nothing was installed.'
    echo 'Signature verified.'
}

verify_checksum() {
    local expected actual
    expected=$(awk -v file="$1" '$2 == file { print $1 }' "$work_folder/SHA256SUMS")
    actual=$(sha256sum "$work_folder/$1" | cut -d ' ' -f 1)

    [ -n "$expected" ] && [ "$actual" = "$expected" ] || fail "Checksum mismatch: expected ${expected:-none}, got $actual. Nothing was installed."
    echo "Checksum verified: $actual"
}

install_deb() {
    export DEBIAN_FRONTEND=noninteractive
    apt-get update -qq || true
    apt-get install -y -qq --reinstall --allow-downgrades "$1"
}

install_rpm() {
    if command -v zypper > /dev/null; then
        zypper --non-interactive install --force --allow-unsigned-rpm "$1"
    elif [ "$(rpm -q pingt)" = "$(rpm -q --nosignature --package "$1")" ]; then
        dnf reinstall -y "$1"
    else
        dnf install -y "$1"
    fi
}

install_archive() {
    tar --extract --gzip --file "$1" --directory "$work_folder"
    install -D -m 755 "$work_folder/pingt/pingt" "$target"
}

ensure_permission() {
    if [[ "$(getcap "$target" 2> /dev/null)" == *"$permission"* ]]; then
        return
    fi

    command -v setcap > /dev/null || fail "The command setcap is missing, so $product is not allowed to send pings yet. Install libcap and run the installation again."
    setcap "$permission+ep" "$target" || fail "$product is installed, but the permission to send pings could not be set."
}

show_result() {
    local version found

    version=$("$target" -v) || fail "$product is installed, but does not start. It needs the ICU library (package icu or libicu)."
    echo
    echo "$product $version installed to $target"
    echo "To uninstall it, run: $uninstall_command"

    hash -r
    found=$(command -v pingt || true)
    if [ -n "$found" ] && ! [ "$found" -ef "$target" ]; then
        echo
        echo "Another pingt was found at $found."
        echo "  The 'pingt' command starts that file instead of the version just installed."
        echo '  To use the new version, delete that file:'
        echo "    sudo rm $found"
    fi
}

main() {
    PATH="$PATH:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"

    check_system
    require_command curl
    require_command sha256sum

    work_folder=$(mktemp -d)
    trap 'rm -rf "$work_folder"' EXIT
    chmod 755 "$work_folder"

    local package_file
    package_file=$(get_package_file)

    echo "Downloading $product ($channel, $package_file) ..."
    download SHA256SUMS
    verify_signature
    download "$package_file"
    verify_checksum "$package_file"

    case "$package_file" in
        *.deb)
            target='/usr/bin/pingt'
            uninstall_command='sudo apt remove pingt'
            install_deb "$work_folder/$package_file" ;;
        *.rpm)
            target='/usr/bin/pingt'
            uninstall_command="sudo $(command -v zypper > /dev/null && echo zypper || echo dnf) remove pingt"
            install_rpm "$work_folder/$package_file" ;;
        *)
            target='/usr/local/bin/pingt'
            uninstall_command="sudo rm $target"
            install_archive "$work_folder/$package_file" ;;
    esac

    ensure_permission
    show_result
}

main "$@"
