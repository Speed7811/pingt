#!/usr/bin/env bash
set -euo pipefail

prepare_system() {
    if command -v apt-get > /dev/null; then
        apt-get update -qq && apt-get install -y -qq curl openssl
    elif command -v dnf > /dev/null; then
        dnf install -y -q openssl
    elif command -v zypper > /dev/null; then
        zypper --quiet refresh && zypper --quiet --non-interactive install curl openssl gawk
    elif command -v pacman > /dev/null; then
        pacman -Sy --noconfirm --needed curl openssl icu
    fi
}

install_pingt() {
    curl -fsSL "$BASE_URL/go/pingt-install-linux?channel=$1" | bash
}

expect_rejected() {
    local channel=$1 expected_message=$2 output

    if output=$(install_pingt "$channel" 2>&1); then
        echo "FAILED: $channel was installed."
        exit 1
    fi

    if [[ "$output" != *"$expected_message"* ]] || command -v pingt; then
        echo "FAILED: $channel was not rejected as expected: $output"
        exit 1
    fi

    echo "Rejected as expected: $expected_message"
}

expect_ping_without_root() {
    local output
    output=$(LANG=de_DE.UTF-8 chroot --userspec=65534:65534 / "$(command -v pingt)" -n 1 127.0.0.1)

    if ! grep -Eq '^\[[0-9]{2}\.[0-9]{2}\.[0-9]{4} .*\] Antwort von 127\.0\.0\.1: seq=1 Bytes=32 Zeit(<1|=[0-9]+)ms TTL=64$' <<< "$output"; then
        echo "FAILED: ping without root: $output"
        exit 1
    fi

    echo 'Ping without root works.'
}

prepare_system > /dev/null 2>&1

expect_rejected changed-package 'Checksum mismatch'
expect_rejected changed-checksums 'The signature is not valid'

for channel in release release dev; do
    echo "--- Install from $channel"
    install_pingt "$channel" 2>&1 | grep -E '^(Signature|Checksum|Pingt|To uninstall|Another) ' || true
    expect_ping_without_root
done
