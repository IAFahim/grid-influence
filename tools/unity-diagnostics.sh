#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
awk '
{
    line = tolower($0)
    gsub(/\\/, "/", line)
    package = line ~ /(^|[\/[:space:]"])com[.]gi[.]entities([\/@]|$)/
    compiler = line ~ /(^|[[:space:]:])(burst[[:space:]]+)?(warning|error)[[:space:]]+[a-z]+[0-9]+:/
    if (line ~ /burst[[:space:]]+error/ || (package && compiler))
        print
}
' "$1" | sort -u
