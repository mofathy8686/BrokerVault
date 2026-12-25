#!/usr/bin/env bash
set -euo pipefail

# Automated restore test into a scratch database to verify backup integrity (PDF Section 10 & 13)
if [ $# -lt 1 ]; then
  echo "Usage: $0 <path-to-dump-file>"
  exit 1
fi

DUMP_FILE="$1"
TEST_DB="broker_vault_restore_test"

dropdb --if-exists "$TEST_DB"
createdb "$TEST_DB"
pg_restore --no-owner --no-acl -d "$TEST_DB" "$DUMP_FILE"
psql -d "$TEST_DB" -c "SELECT count(*) AS broker_count FROM brokers;"
dropdb "$TEST_DB"

echo "Restore verification passed."
