#!/bin/sh
set -e

target='/usr/bin/pingt'
permission='cap_net_raw+ep'

if ! setcap "$permission" "$target"; then
    echo "Pingt is not allowed to send pings yet. Run this command once:"
    echo "  sudo setcap $permission $target"
fi
