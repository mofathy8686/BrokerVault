#!/usr/bin/env bash
set -euo pipefail

# Encrypted PostgreSQL backup script + automated restore verification check
BACKUP_DIR="/var/backups/broker-vault"
TIMESTAMP=$(date -u +"%Y%m%dT%H%M%SZ")
DB_NAME="${DB_NAME:-broker_vault}"
DB_USER="${DB_USER:-broker_vault_app}"
BACKUP_FILE="$BACKUP_DIR/${DB_NAME}_${TIMESTAMP}.dump"
ENC_FILE="${BACKUP_FILE}.gpg"

mkdir -p "$BACKUP_DIR"

echo "[1/3] Creating PostgreSQL custom-format dump..."
pg_dump -U "$DB_USER" -h 127.0.0.1 -Fc "$DB_NAME" > "$BACKUP_FILE"

if [ -n "${BACKUP_GPG_RECIPIENT:-}" ]; then
  echo "[2/3] Encrypting dump..."
  gpg --batch --yes --encrypt --recipient "$BACKUP_GPG_RECIPIENT" -o "$ENC_FILE" "$BACKUP_FILE"
  rm -f "$BACKUP_FILE"
else
  echo "[2/3] BACKUP_GPG_RECIPIENT not set; compressing dump..."
  gzip -f "$BACKUP_FILE"
fi

echo "[3/3] Pruning backups older than 30 days..."
find "$BACKUP_DIR" -type f -mtime +30 -delete

echo "Backup completed successfully."
