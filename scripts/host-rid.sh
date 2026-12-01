#!/usr/bin/env bash
set -euo pipefail
case "$(uname -s)" in Darwin) os=osx;; Linux) os=linux;; MINGW*|MSYS*|CYGWIN*) os=win;; *) echo 'Unsupported host OS' >&2; exit 2;; esac
case "$(uname -m)" in arm64|aarch64|ARM64) arch=arm64;; x86_64|amd64) arch=x64;; *) echo 'Unsupported host architecture' >&2; exit 2;; esac
printf '%s-%s\n' "$os" "$arch"
