#!/bin/sh
set -eu

reference="${1:?the tag in the registry, such as ghcr.io/owner/carina:sha-0123456789ab}"

if answer="$(docker buildx imagetools inspect "${reference}" 2>&1)"; then
  echo "${reference} is already in the registry and is left as it is." >&2
  echo yes
  exit 0
fi

case "${answer}" in
  *": not found"*) echo no ;;
  *)
    echo "whether ${reference} is in the registry could not be told, so nothing is pushed:" >&2
    echo "${answer}" >&2
    exit 1
    ;;
esac
