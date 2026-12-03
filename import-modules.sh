#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
IMPORT_FILE="${1:-$SCRIPT_DIR/backend/modules.import.txt}"
ENV_FILE="$SCRIPT_DIR/backend/.env"

if [[ ! -f "$IMPORT_FILE" ]]; then
  echo "No se encontró el archivo de importación: $IMPORT_FILE" >&2
  exit 1
fi

if [[ ! -f "$ENV_FILE" ]]; then
  echo "No se encontró $ENV_FILE" >&2
  exit 1
fi

CONN_STR="$(grep -E '^ConnectionStrings__DefaultConnection=' "$ENV_FILE" | head -n1 | cut -d'=' -f2- | sed 's/^"//; s/"$//')"
if [[ -z "$CONN_STR" ]]; then
  echo "Falta ConnectionStrings__DefaultConnection en $ENV_FILE" >&2
  exit 1
fi

eval "$(python3 - "$CONN_STR" <<'PYEOF'
import shlex, sys
conn = sys.argv[1]
parts = {}
for item in conn.split(';'):
    if '=' in item:
        k, v = item.split('=', 1)
        v = v.strip()
        if len(v) >= 2 and v[0] == "'" and v[-1] == "'":
            v = v[1:-1]
        parts[k.strip().lower()] = v
host = parts.get('host', '127.0.0.1')
if host == 'host.docker.internal':
    host = '127.0.0.1'
print(f"DB_HOST={shlex.quote(host)}")
print(f"DB_PORT={shlex.quote(parts.get('port', '5432'))}")
print(f"DB_NAME={shlex.quote(parts.get('database', 'TecNM_LoginControl'))}")
print(f"DB_USER={shlex.quote(parts.get('username', 'TecNM_LoginControl'))}")
print(f"DB_PASS={shlex.quote(parts.get('password', ''))}")
PYEOF
)"

export PGPASSWORD="$DB_PASS"

INSERTED=0
UPDATED=0
LINE_NUM=0

while IFS= read -r raw_line || [[ -n "$raw_line" ]]; do
  LINE_NUM=$((LINE_NUM + 1))
  line="$(echo "$raw_line" | sed 's/^[[:space:]]*//; s/[[:space:]]*$//')"
  [[ -z "$line" || "$line" == \#* ]] && continue

  IFS='|' read -r f_name f_url f_active f_key f_id f_admin_only _rest <<< "$line"
  name="$(echo "${f_name:-}" | xargs)"
  entry_url="$(echo "${f_url:-}" | xargs)"
  is_active="$(echo "${f_active:-}" | xargs | tr '[:upper:]' '[:lower:]')"
  api_key="$(echo "${f_key:-}" | xargs)"
  mod_id="$(echo "${f_id:-}" | xargs)"
  admin_only="$(echo "${f_admin_only:-false}" | xargs | tr '[:upper:]' '[:lower:]')"
  [[ -z "$admin_only" ]] && admin_only="false"

  if [[ -z "$name" || -z "$entry_url" || ( "$is_active" != "true" && "$is_active" != "false" ) || ( "$admin_only" != "true" && "$admin_only" != "false" ) ]]; then
    echo "Línea $LINE_NUM ignorada (formato inválido): $raw_line" >&2
    continue
  fi

  if ! normalized_url="$(python3 - "$entry_url" <<'PYEOF'
import sys
from urllib.parse import urlsplit

raw = sys.argv[1]
if any(c.isspace() for c in raw) or '?' in raw or '#' in raw:
    sys.exit(1)
p = urlsplit(raw)
if p.scheme != 'https' or not p.netloc or not p.hostname:
    sys.exit(1)
if p.username is not None or p.password is not None or '@' in p.netloc:
    sys.exit(1)
if p.path not in ('', '/') or p.query or p.fragment:
    sys.exit(1)
try:
    port = p.port
except ValueError:
    sys.exit(1)
host_part = f"[{p.hostname}]" if ':' in p.hostname else p.hostname
expected_netloc = f"{host_part}:{port}" if port is not None else host_part
if p.netloc.lower() != expected_netloc.lower():
    sys.exit(1)
print(f"https://{p.netloc}")
PYEOF
  )"; then
    echo "Línea $LINE_NUM ignorada (entry_url debe ser URL HTTPS de sitio base sin path, query ni fragmento): $raw_line" >&2
    continue
  fi
  entry_url="$normalized_url"

  key_hash_hex=""
  if [[ -n "$api_key" ]]; then
    key_hash_hex="$(printf '%s' "$api_key" | sha256sum | awk '{print $1}')"
  fi

  existing_id=""
  if [[ -n "$mod_id" ]]; then
    existing_id="$(psql -h "$DB_HOST" -p "$DB_PORT" -U "$DB_USER" -d "$DB_NAME" -tAc \
      "SELECT id FROM modules WHERE id = '$mod_id'::uuid LIMIT 1;")"
  fi
  if [[ -z "$existing_id" ]]; then
    escaped_name="${name//\'/\'\'}"
    existing_id="$(psql -h "$DB_HOST" -p "$DB_PORT" -U "$DB_USER" -d "$DB_NAME" -tAc \
      "SELECT id FROM modules WHERE lower(name) = lower('$escaped_name') LIMIT 1;")"
  fi

  escaped_name="${name//\'/\'\'}"
  escaped_url="${entry_url//\'/\'\'}"

  if [[ -z "$existing_id" ]]; then
    if [[ -z "$key_hash_hex" ]]; then
      echo "Línea $LINE_NUM ignorada ($name): api_key es obligatorio para INSERT." >&2
      continue
    fi
    new_id="${mod_id:-$(cat /proc/sys/kernel/random/uuid)}"
    psql -h "$DB_HOST" -p "$DB_PORT" -U "$DB_USER" -d "$DB_NAME" -v ON_ERROR_STOP=1 -q -c \
      "INSERT INTO modules (id, name, entry_url, api_key_hash, is_active, admin_only) VALUES ('$new_id'::uuid, '$escaped_name', '$escaped_url', decode('$key_hash_hex', 'hex'), $is_active, $admin_only);"
    INSERTED=$((INSERTED + 1))
    echo "INSERT: $name ($new_id)"
  else
    if [[ -n "$key_hash_hex" ]]; then
      psql -h "$DB_HOST" -p "$DB_PORT" -U "$DB_USER" -d "$DB_NAME" -v ON_ERROR_STOP=1 -q -c \
        "UPDATE modules SET name = '$escaped_name', entry_url = '$escaped_url', is_active = $is_active, admin_only = $admin_only, api_key_hash = decode('$key_hash_hex', 'hex') WHERE id = '$existing_id'::uuid;"
    else
      psql -h "$DB_HOST" -p "$DB_PORT" -U "$DB_USER" -d "$DB_NAME" -v ON_ERROR_STOP=1 -q -c \
        "UPDATE modules SET name = '$escaped_name', entry_url = '$escaped_url', is_active = $is_active, admin_only = $admin_only WHERE id = '$existing_id'::uuid;"
    fi
    UPDATED=$((UPDATED + 1))
    echo "UPDATE: $name ($existing_id)"
  fi
done < "$IMPORT_FILE"

echo "Importación finalizada: Insertados=$INSERTED, Actualizados=$UPDATED"
