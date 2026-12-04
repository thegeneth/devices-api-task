#!/bin/sh
# Creates the application database with least-privilege roles (runs once, on an empty data volume).
#   devices_owner: owns the schema; used only by the migrator (DDL).
#   devices_app:   used by the API; may only read and write rows (DML), never change the schema.
(
set -eu

psql -v ON_ERROR_STOP=1 \
     -v owner_pass="${DEVICES_OWNER_PASSWORD}" \
     -v app_pass="${DEVICES_APP_PASSWORD}" \
     --username "$POSTGRES_USER" --dbname postgres <<'SQL'
CREATE ROLE devices_owner LOGIN PASSWORD :'owner_pass';
CREATE ROLE devices_app LOGIN PASSWORD :'app_pass' CONNECTION LIMIT 200;
CREATE DATABASE devicesdb OWNER devices_owner;
SQL

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname devicesdb <<'SQL'
ALTER SCHEMA public OWNER TO devices_owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON DATABASE devicesdb FROM PUBLIC;
GRANT CONNECT ON DATABASE devicesdb TO devices_app;
GRANT USAGE ON SCHEMA public TO devices_app;
-- Objects created later by the migrator are automatically usable (DML only) by the API role.
ALTER DEFAULT PRIVILEGES FOR ROLE devices_owner IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO devices_app;
ALTER DEFAULT PRIVILEGES FOR ROLE devices_owner IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO devices_app;
SQL
)
