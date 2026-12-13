# Replaying the collaboration database

These migrations support the optional collaboration service. The read-only
SmartAccount inspector and native protocol checks do not require a database.
Database replay is a manual check. Run it only on a fresh, disposable local
PostgreSQL 16 instance with `psql` and a role that can create roles. Never use a
shared or deployed database. The first command creates the two Supabase API roles.

From the repository root, set the local scratch port and user for the instance.
Use an empty database named `sa_replay`. This Bash example uses the default
PostgreSQL port. Authentication follows your local PostgreSQL configuration.

```bash
set -euo pipefail
export LC_ALL=C
export PGHOST=127.0.0.1 PGPORT=5432 PGUSER=postgres PGDATABASE=sa_replay
psql -X -v ON_ERROR_STOP=1 -c 'CREATE ROLE anon NOLOGIN' -c 'CREATE ROLE authenticated NOLOGIN'
for migration in supabase/migrations/*.sql; do
  psql -X -v ON_ERROR_STOP=1 --single-transaction -f "$migration"
done
psql -X -v ON_ERROR_STOP=1 --single-transaction -f supabase/tests/replay_assertions.sql
```

Apply every file in filename order, including migrations with the same date.
The [replay assertions](tests/replay_assertions.sql) raise an error on a mismatch.
A successful run exits with code zero. Each file has its own transaction. If a
step fails, inspect the first error and repeat on a fresh instance. Keep the
historical migrations intact so that replay covers the legacy table rename.
