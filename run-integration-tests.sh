#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Docker resources: the containers and anonymous volumes this run creates are removed when the script exits, however
# it exits (tools/docker-run-cleanup.sh). Each EXIT trap below calls on_exit, because a later trap replaces an earlier one.
source "${root}/tools/docker-run-cleanup.sh"
run_snapshot="$(mktemp -d)"
docker_snapshot "${run_snapshot}"
on_exit() {
  docker_cleanup_since "${run_snapshot}/containers" "${run_snapshot}/volumes"
  rm -rf -- "${run_snapshot}"
}
trap on_exit EXIT
results="${root}/TestResults/integration"
mkdir -p "${results}"

# Preflight (DEC-011): say what will run, what will be skipped and why, before any container
# starts. PENGDOWS_EXTRA_LIB_DIRS (colon-separated) adds native-library directories this host needs,
# e.g. a libxml2.so.2 compatibility directory for Db2 or InterBase's libgds.so; nothing local is
# hard-coded here. PREFLIGHT_ONLY=1 prints the report and exits.
if [[ -n "${PENGDOWS_EXTRA_LIB_DIRS:-}" ]]; then
  export LD_LIBRARY_PATH="${PENGDOWS_EXTRA_LIB_DIRS}${LD_LIBRARY_PATH:+:${LD_LIBRARY_PATH}}"
fi

has_library() {
  local name="$1" dir
  IFS=':' read -r -a dirs <<< "${LD_LIBRARY_PATH:-}"
  for dir in "${dirs[@]}"; do
    [[ -n "${dir}" && -e "${dir}/${name}" ]] && return 0
  done
  ldconfig -p 2>/dev/null | grep -q " ${name} " && return 0
  return 1
}

# Aurora (opt-in, INCLUDE_AURORA=true) is a managed AWS service. With no AURORA_*_HOST given, the run creates its own
# clusters (tools/aurora-it.sh up) and deletes them when it ends, however it ends; with them given, it uses those and
# leaves them alone. Aurora is in scope when INTEGRATION_ONLY is empty or names one of the Aurora databases.
aurora_in_scope() {
  [[ "${INCLUDE_AURORA:-}" == "true" ]] || return 1
  [[ -z "${INTEGRATION_ONLY:-}" ]] && return 0
  [[ ",${INTEGRATION_ONLY// /}," == *,AuroraPostgreSql,* || ",${INTEGRATION_ONLY// /}," == *,AuroraMySql,* ]]
}
aurora_given() { [[ -n "${AURORA_POSTGRES_HOST:-}" || -n "${AURORA_MYSQL_HOST:-}" ]]; }

db2_compat_runtime_dir=""
cleanup_db2_compat_runtime() {
  if [[ -n "${db2_compat_runtime_dir}" && -d "${db2_compat_runtime_dir}" &&
        "${db2_compat_runtime_dir}" == */pengdows-db2.* ]]; then
    rm -rf -- "${db2_compat_runtime_dir}"
  fi
}

# Db2 is in scope for a full run with INCLUDE_DB2=true and for INTEGRATION_ONLY lists that name it.
db2_in_scope() {
  [[ -z "${INTEGRATION_ONLY:-}" ]] && { [[ "${INCLUDE_DB2:-}" == "true" ]]; return; }
  [[ ",${INTEGRATION_ONLY// /}," == *,Db2,* ]]
}

# The IBM driver package is linked against the libxml2.so.2 / ICU 72 ABI. Provision those
# compatibility libraries into a temporary directory when the host no longer carries them;
# never install or relink system libraries just to run integration tests. This only matters
# when Db2 will run, and a failed download must not stop the databases that do not need it.
if db2_in_scope &&
   { ! has_library libxml2.so.2 || ! has_library libicuuc.so.72 || ! has_library libicudata.so.72; }; then
  db2_env="$(mktemp)"
  if GITHUB_ENV="${db2_env}" bash "${DB2_COMPAT_INSTALLER:-${root}/scripts/install-db2-compat-libs.sh}"; then
    set -a
    # shellcheck disable=SC1090
    source "${db2_env}"
    set +a
    db2_compat_runtime_dir="${DB2_COMPAT_RUNTIME_DIR:-}"
    # Appended, so the host's own libraries win and the compatibility copies only fill the gaps.
    export LD_LIBRARY_PATH="${LD_LIBRARY_PATH:+${LD_LIBRARY_PATH}:}${DB2_COMPAT_LIB_DIR}"
    trap 'cleanup_db2_compat_runtime; on_exit' EXIT
  else
    echo "  WARN    Db2: could not provision the libxml2/ICU compatibility libraries; Db2 tests will fail" >&2
  fi
  rm -f "${db2_env}"
fi

preflight() {
  local fatal=0
  echo "== integration preflight =="
  echo "INTEGRATION_ONLY: ${INTEGRATION_ONLY:-<all always-on databases>}"
  echo "LD_LIBRARY_PATH: ${LD_LIBRARY_PATH:-<unset>}"
  if docker info >/dev/null 2>&1; then
    echo "  ok      Docker is reachable"
  else
    echo "  PROBLEM Docker is not reachable: every container-backed database would fail"
    fatal=1
  fi
  if ! db2_in_scope; then
    echo "  skip    Db2 (opt-in: INCLUDE_DB2=true, or name it in INTEGRATION_ONLY)"
  elif has_library libxml2.so.2 && has_library libicuuc.so.72 && has_library libicudata.so.72; then
    echo "  ok      Db2: legacy libxml2/ICU dependencies resolve"
  else
    echo "  WARN    Db2: legacy libxml2/ICU dependencies are not fully resolved; Db2 tests will fail" \
         "(the runner normally provisions them; use PENGDOWS_EXTRA_LIB_DIRS for a local copy)"
  fi
  local tfm informix_lib
  for tfm in ${INTEGRATION_FRAMEWORKS:-net8.0 net10.0}; do
    informix_lib="${root}/pengdows.crud.IntegrationTests/bin/Release/${tfm}/native/lib"
    if [[ -d "${informix_lib}" ]]; then
      echo "  ok      Informix native client present for ${tfm}"
    else
      echo "  info    Informix native client for ${tfm} is copied by the build; it appears after the first build"
    fi
  done
  if [[ "${INCLUDE_INTERBASE:-}" == "true" ]]; then
    if has_library libgds.so; then
      echo "  ok      InterBase: libgds.so resolves"
    else
      echo "  PROBLEM InterBase: libgds.so not found; the run would time out waiting for the server." \
           "Add the directory that holds libgds.so to PENGDOWS_EXTRA_LIB_DIRS"
      fatal=1
    fi
    if has_library libdl.so; then
      echo "  ok      InterBase: libdl.so resolves"
    else
      echo "  PROBLEM InterBase: libdl.so not found; the driver cannot load without it (Ubuntu 26.04 ships only libdl.so.2)." \
           "Make a directory with libdl.so -> /usr/lib/x86_64-linux-gnu/libdl.so.2 and add it to PENGDOWS_EXTRA_LIB_DIRS"
      fatal=1
    fi
    if docker ps -a --format '{{.Names}}' 2>/dev/null | grep -qx 'interbase-interbase-1'; then
      echo "  ok      InterBase: licensed container interbase-interbase-1 exists"
    else
      echo "  WARN    InterBase: container interbase-interbase-1 not found (see testbed/InterBase/InterBaseTestContainer.cs)"
    fi
  else
    echo "  skip    InterBase (opt-in: INCLUDE_INTERBASE=true)"
  fi
  if [[ "${INCLUDE_SNOWFLAKE:-}" == "true" ]]; then
    local missing="" var
    for var in SNOWFLAKE_ACCOUNT SNOWFLAKE_USER SNOWFLAKE_PASSWORD SNOWFLAKE_WAREHOUSE; do
      [[ -z "${!var:-}" ]] && missing="${missing} ${var}"
    done
    if [[ -z "${missing}" ]]; then
      echo "  ok      Snowflake credentials set"
    else
      echo "  WARN    Snowflake: missing${missing}"
    fi
  else
    echo "  skip    Snowflake (opt-in: INCLUDE_SNOWFLAKE=true)"
  fi
  if [[ "${INCLUDE_SAPHANA:-}" == "true" ]]; then
    local available_gb
    available_gb=$(awk '/MemAvailable/ {printf "%d", $2/1048576}' /proc/meminfo 2>/dev/null || echo 0)
    if (( available_gb >= 16 )); then
      echo "  ok      SAP HANA: ${available_gb} GB available"
    else
      echo "  WARN    SAP HANA: ${available_gb} GB available; its image needs 16-32 GB"
    fi
  else
    echo "  skip    SAP HANA (opt-in: INCLUDE_SAPHANA=true)"
  fi
  if aurora_in_scope; then
    if aurora_given; then
      echo "  ok      Aurora: using the clusters named by AURORA_*_HOST (not created or deleted by this run)"
    elif ! command -v aws >/dev/null 2>&1; then
      echo "  PROBLEM Aurora: the AWS CLI is not installed, so the clusters cannot be created"
      fatal=1
    elif ! aws sts get-caller-identity >/dev/null 2>&1; then
      echo "  PROBLEM Aurora: the AWS CLI is not signed in (aws login); the clusters cannot be created"
      fatal=1
    else
      echo "  ok      Aurora: this run creates an Aurora PostgreSQL and an Aurora MySQL cluster and deletes them at the end" \
           "(tools/aurora-it.sh; billed while they exist)"
    fi
  else
    echo "  skip    Aurora (opt-in: INCLUDE_AURORA=true)"
  fi
  echo "Progress: ${root}/TestResults/integration/progress.log (summary-<tfm>.md at the end)"
  return "${fatal}"
}

if ! preflight; then
  echo "Preflight found a problem that would fail the run; stopping." >&2
  exit 1
fi
if [[ "${PREFLIGHT_ONLY:-}" == "1" ]]; then
  exit 0
fi

# FirebirdEmbeddedConnectionTests run in-process against a real Firebird Embedded engine. Provision
# the pinned runtime (no system-wide install) unless the caller already did.
if [[ -z "${FIREBIRD_EMBEDDED_CLIENT_LIBRARY:-}" ]]; then
  firebird_env="$(mktemp)"
  GITHUB_ENV="${firebird_env}" "${root}/scripts/install-firebird-embedded.sh"
  set -a
  # shellcheck disable=SC1090
  source "${firebird_env}"
  set +a
  rm -f "${firebird_env}"
  # Provisioned here, so removed here: the runtime directory was left behind in /tmp on every run
  # (REV-066).
  # Only the directory install-firebird-embedded.sh created (its mktemp name), and the function
  # always succeeds so it never changes the script's exit status.
  firebird_runtime_dir="${FIREBIRD_RUNTIME_DIR:-}"
  cleanup_firebird_runtime() {
    if [[ -n "${firebird_runtime_dir}" && -d "${firebird_runtime_dir}" &&
          "${firebird_runtime_dir}" == */pengdows-firebird.* ]]; then
      rm -rf -- "${firebird_runtime_dir}"
    fi
    cleanup_db2_compat_runtime
  }
  trap 'cleanup_firebird_runtime; on_exit' EXIT
fi

# Aurora: create the clusters now and delete them when the script exits for any reason (success, failure, Ctrl-C),
# so nothing keeps billing. The flag is set before `up` so a half-created run is torn down too. If the delete
# itself fails, say so loudly: the resources are tagged pengdows-aurora-it and `tools/aurora-it.sh down` retries.
aurora_provisioned=0
cleanup_aurora_it() {
  (( aurora_provisioned )) || return 0
  aurora_provisioned=0
  if ! "${root}/tools/aurora-it.sh" down; then
    echo "ERROR: Aurora resources may still exist and be billing; run tools/aurora-it.sh down" >&2
  fi
}
if aurora_in_scope && ! aurora_given; then
  aurora_provisioned=1
  trap 'cleanup_aurora_it; if declare -F cleanup_firebird_runtime >/dev/null; then cleanup_firebird_runtime; else cleanup_db2_compat_runtime; fi; on_exit' EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM
  "${root}/tools/aurora-it.sh" up || { echo "Aurora provisioning failed; deleting what was created." >&2; exit 1; }
  # shellcheck disable=SC1090
  source "$("${root}/tools/aurora-it.sh" env)"
fi

# Informix.Net.Core-lnx's native client (libthcli15a.so) resolves its own dependencies through
# LD_LIBRARY_PATH, which glibc reads only at process start, and reads INFORMIXDIR (its CSDK tree:
# GLS locale and message files) and INFORMIXSQLHOSTS through native getenv(), which never sees
# values a .NET process sets for itself. The testbed re-executes itself with all three; vstest's
# testhost cannot, so export them here. The native tree is identical for both target frameworks.
# Db2's bootstrap loads libdb2.so by absolute path; the compatibility directory, when needed,
# was added above so the driver's legacy transitive dependencies can be resolved by glibc.
for tfm in net8.0 net10.0; do
  informix_lib="${root}/pengdows.crud.IntegrationTests/bin/Release/${tfm}/native/lib"
  LD_LIBRARY_PATH="${informix_lib}${LD_LIBRARY_PATH:+:${LD_LIBRARY_PATH}}"
done
export LD_LIBRARY_PATH
export INFORMIXDIR="${INFORMIXDIR:-${root}/pengdows.crud.IntegrationTests/bin/Release/net10.0/native}"

# The suite runs one database per test process, at most two at a time (INTEGRATION_PARALLEL), like
# the testbed's two-slot dispatcher: every database up at once saturated the host and ran Oracle
# Free out of server processes (ORA-12516). The queue is longest first by expected seconds, so the
# slow databases start at once and the short ones fill the other slot instead of one slow database
# finishing alone at the end. The weights are seconds per database measured on net10.0 (2026-10-05,
# one process each, two at a time); refresh them from the timing table printed at the end, which a
# single database's whole suite dominates (Spanner). INTEGRATION_ONLY limits the queue.
#
# always_on_databases must match IntegrationTestConfiguration.BaseProviders
# (IntegrationTestConfigurationTests.RunScriptBatches_AreTheAlwaysOnProviders).
always_on_databases=(Sqlite PostgreSql SqlServer MySql MariaDb Firebird CockroachDb DuckDB YugabyteDb TiDb FlatFile Informix SingleStore)
declare -A integration_weights=(
  [Snowflake]=1146 [Spanner]=1025 [SapHana]=437 [Db2]=356 [Firebird]=278 [YugabyteDb]=228
  [SqlServer]=209 [CockroachDb]=187 [SybaseASE]=151 [Oracle]=150 [SingleStore]=146 [DuckDB]=143
  [MySql]=135 [MariaDb]=133 [PostgreSql]=130 [Sqlite]=129 [TiDb]=128 [Informix]=124
  [InterBase]=121 [Access]=120 [FlatFile]=116 [AuroraPostgreSql]=120 [AuroraMySql]=120
)

if [[ -n "${INTEGRATION_ONLY:-}" ]]; then
  IFS=',' read -r -a requested <<< "${INTEGRATION_ONLY// /}"
else
  requested=("${always_on_databases[@]}")
  [[ "${INCLUDE_SNOWFLAKE:-}" == "true" ]] && requested+=(Snowflake)
  [[ "${INCLUDE_SAPHANA:-}" == "true" ]] && requested+=(SapHana)
  [[ "${INCLUDE_INTERBASE:-}" == "true" ]] && requested+=(InterBase)
  [[ "${INCLUDE_AURORA:-}" == "true" ]] && requested+=(AuroraPostgreSql AuroraMySql)
  # Docker images CI cannot depend on (licensing, a deprecated registry, a beta image, slow start-up);
  # see testbed/OptInContainers.cs. Same variables as IntegrationTestConfiguration.OptInContainers.
  [[ "${INCLUDE_ORACLE:-}" == "true" ]] && requested+=(Oracle)
  [[ "${INCLUDE_DB2:-}" == "true" ]] && requested+=(Db2)
  [[ "${INCLUDE_SYBASE:-}" == "true" ]] && requested+=(SybaseASE)
  [[ "${INCLUDE_SPANNER:-}" == "true" ]] && requested+=(Spanner)
  [[ "${OSTYPE:-}" == msys* || "${OSTYPE:-}" == cygwin* ]] && requested+=(Access)
fi
# Combined entries: a test pinned to "A+B" needs both databases in one process, so when both are requested the combination
# gets a process of its own.
manifest_combinations="$(awk -F'\t' '$2 ~ /\+/ { print $2 }' "${root}/pengdows.crud.IntegrationTests/integration-targets.txt" | sort -u)"
for combo in ${manifest_combinations}; do
  members=(${combo//+/ })
  all_requested=1
  for member in "${members[@]}"; do
    [[ " ${requested[*]} " == *" ${member} "* ]] || all_requested=0
  done
  (( all_requested )) && requested+=("${combo}")
done
mapfile -t queue < <(for db in "${requested[@]}"; do echo "${integration_weights[$db]:-10} ${db}"; done |
  sort -k1,1nr -k2,2 | awk '{print $2}')
parallel="${INTEGRATION_PARALLEL:-2}"
failed=()

# Test methods pinned to other databases (integration-targets.txt, generated and checked by IntegrationTargetPinTests) are
# excluded from this database's run, so they never run here only to skip. A method is pinned to the databases its body
# configures; a method pinned to db is kept. Each excluded method contributes FullyQualifiedName!=Name and
# FullyQualifiedName!~Name\( (the second excludes its theory rows, whose names carry their arguments; "(" is escaped for
# the filter grammar), joined with &.
integration_exclusion_filter() {
  local db="$1" manifest="${root}/pengdows.crud.IntegrationTests/integration-targets.txt"
  awk -F'\t' -v db="${db}" '
    { n = split($2, targets, ","); keep = 0
      for (i = 1; i <= n; i++) if (targets[i] == db) keep = 1
      if (!keep) print "FullyQualifiedName!=" $1 "&FullyQualifiedName!~" $1 "\\(" }' "${manifest}" | paste -sd'&' -
}

# A combined entry ("A+B") runs the methods pinned to exactly that combination (a test whose skips need both databases in one
# process), in a process where both are enabled. Its filter is positive: only those names run.
integration_combination_filter() {
  local combo="$1" manifest="${root}/pengdows.crud.IntegrationTests/integration-targets.txt"
  awk -F'\t' -v combo="${combo}" '$2 == combo { print "FullyQualifiedName=" $1 }' "${manifest}" | paste -sd'|' -
}

# The filter reaches `dotnet test` in a runsettings file (<TestCaseFilter>), not on the command line. For Access it is about
# 39,000 characters, and Windows refuses a command line over about 32,767 ("Argument list too long", exit 126), which failed
# every database's run at once. A file has no such limit and the runner honors it. The filter is XML text, so & < > are
# escaped (its terms are joined with &). Checked by IntegrationTargetPinTests.
write_filter_settings() {
  local file="$1" selection="$2"
  {
    echo '<?xml version="1.0" encoding="utf-8"?>'
    echo '<RunSettings>'
    echo '  <RunConfiguration>'
    printf '    <TestCaseFilter>%s</TestCaseFilter>\n' \
      "$(printf '%s' "${selection}" | sed -e 's/&/\&amp;/g' -e 's/</\&lt;/g' -e 's/>/\&gt;/g')"
    echo '  </RunConfiguration>'
    echo '</RunSettings>'
  } > "${file}"
}

run_database() {
  local tfm="$1" db="$2" started=${SECONDS} status=0 exclusion selection only="${2//+/,}"
  if [[ "${db}" == *+* ]]; then
    selection="$(integration_combination_filter "${db}")"
  else
    selection="$(integration_exclusion_filter "${db}")"
  fi
  local settings_args=()
  if [[ -n "${selection}" ]]; then
    write_filter_settings "${results}/filter-${tfm}-${db}.runsettings" "${selection}"
    settings_args=(--settings "${results}/filter-${tfm}-${db}.runsettings")
  fi
  if [[ "${db}" == *+* && -z "${selection}" ]]; then
    echo "${db} $((SECONDS - started)) 0" >> "${results}/timings-${tfm}.txt"
    return 0
  fi
  INTEGRATION_ONLY="${only}" \
  INFORMIXSQLHOSTS="${INFORMIXSQLHOSTS_BASE:-${TMPDIR:-/tmp}/pengdows-informix-sqlhosts}-${tfm}-${db}" \
    dotnet test "${root}/pengdows.crud.IntegrationTests/pengdows.crud.IntegrationTests.csproj" \
      -c Release -f "${tfm}" --no-build "${settings_args[@]}" \
      --results-directory "${results}" \
      --logger "trx;LogFileName=IntegrationTests-${tfm}-${db}.trx" \
      > "${results}/IntegrationTests-${tfm}-${db}.log" 2>&1 || status=$?
  echo "${db} $((SECONDS - started)) ${status}" >> "${results}/timings-${tfm}.txt"
  return "${status}"
}

# One target framework at a time: each process still gets its own sqlhosts file (the Informix
# client resolves its server through INFORMIXSQLHOSTS, and a shared file let concurrent processes
# use each other's Informix database). Override with INTEGRATION_FRAMEWORKS="net10.0" for one.
for tfm in ${INTEGRATION_FRAMEWORKS:-net8.0 net10.0}; do
  dotnet build "${root}/pengdows.crud.IntegrationTests/pengdows.crud.IntegrationTests.csproj" -c Release -f "${tfm}"
  : > "${results}/timings-${tfm}.txt"
  declare -A running=()
  for db in "${queue[@]}"; do
    while (( ${#running[@]} >= parallel )); do
      wait -n || true
      for pid in "${!running[@]}"; do
        if ! kill -0 "${pid}" 2>/dev/null; then
          wait "${pid}" || failed+=("${tfm} ${running[$pid]}")
          unset "running[$pid]"
        fi
      done
    done
    echo "[${tfm}] starting ${db}"
    run_database "${tfm}" "${db}" &
    running[$!]="${db}"
  done
  for pid in "${!running[@]}"; do
    wait "${pid}" || failed+=("${tfm} ${running[$pid]}")
  done
  unset running

  echo "== ${tfm}: seconds per database (tune integration_weights with these) =="
  sort -k2,2nr "${results}/timings-${tfm}.txt" |
    awk '{printf "  %-12s %6ss  %s\n", $1, $2, ($3 == 0 ? "passed" : "FAILED (exit " $3 ")")}'
done

# Record who ran, when and against which commit in docs/integration-status.md (a pass or a failure), so the
# repo shows at a glance whether the commit about to ship has had its integration run.
python3 "${root}/tools/record-integration-run.py" --results "${results}" --doc "${root}/docs/integration-status.md" ||
  echo "warning: could not update docs/integration-status.md" >&2

if (( ${#failed[@]} > 0 )); then
  for item in "${failed[@]}"; do
    item_tfm="${item%% *}"
    item_db="${item#* }"
    logfile="${results}/IntegrationTests-${item_tfm}-${item_db}.log"
    if [[ -f "${logfile}" ]]; then
      echo "=== Last 150 lines of ${item_tfm}-${item_db} log ===" >&2
      tail -150 "${logfile}" >&2
      echo "=== End of ${item_tfm}-${item_db} log ===" >&2
    fi
  done
  echo "Integration suite failed on: ${failed[*]} (logs: ${results}/IntegrationTests-<tfm>-<db>.log)" >&2
  exit 1
fi

# Reclaim disk space consumed by IntegrationTests container layers and stopped containers before
# the testbed matrix runs. The testbed starts all 40+ databases across two TFM passes; without
# this prune the second pass runs into disk-full errors (Sybase/YugabyteDB/SingleStore) on the
# GitHub-hosted runner after the first pass and IntegrationTests have already used most of the
# available space. `--volumes` is essential: database containers (Oracle, YugabyteDB, SingleStore,
# Sybase ASE, Db2) create named volumes for their data files; `docker system prune -f` without
# `--volumes` leaves ALL named volumes intact and they accumulate across the IntegrationTests and
# testbed passes. Tagged images are kept (they were pre-pulled and their layers are reused).
echo "Pruning stopped Docker containers, dangling layers, and unused volumes before testbed matrix runs..."
docker system prune -f --volumes || true
echo "=== Disk state before testbed matrix (after prune) ==="
df -h /
docker system df || true

# testbed is multi-targeted (net8.0;net10.0); run the matrix on each. Override with
# TESTBED_FRAMEWORKS="net10.0" to run just one. It runs the databases INTEGRATION_ONLY names (the
# testbed takes the same names), so INTEGRATION_ONLY=Oracle is an Oracle-only run end to end;
# TESTBED_ONLY overrides that for the matrix alone.
#
# The testbed is started through the dotnet host (`dotnet testbed.dll`), not `dotnet run`, which starts testbed.exe, the
# apphost. On Windows the Access worker (ACE/OLE DB) then intermittently never exited after reporting success, and
# the whole script waited on it: about a third of apphost runs hung (8 of 30 through `dotnet run`, 16 of 30 with
# --no-build), against 0 of 50 through the host. Part of the cause was the testbed never disposing the DatabaseContext it
# created (disposing it cut the apphost rate to 2 of 30 through `dotnet run`, 5 of 40 run directly); the rest is not
# found, and the host launch is the one that has not hung.
_testbed_first=true
for tfm in ${TESTBED_FRAMEWORKS:-net8.0 net10.0}; do
  if [[ "${_testbed_first}" != "true" ]]; then
    # Between TFM passes prune stopped containers, dangling layers, and unused named volumes so
    # the second pass has enough disk space for databases that need large data files
    # (Sybase, YugabyteDB, SingleStore). `--volumes` is required: without it named volumes from
    # the previous TFM pass remain on disk and cause disk-full errors in the next pass.
    echo "Pruning Docker resources (including unused volumes) between testbed runs (${tfm})..."
    docker system prune -f --volumes || true
    echo "=== Disk state before testbed ${tfm} (after prune) ==="
    df -h /
    docker system df || true
  fi
  _testbed_first=false
  dotnet build "${root}/testbed/testbed.csproj" -c Release -f "${tfm}"
  TESTBED_ONLY="${TESTBED_ONLY:-${INTEGRATION_ONLY:-}}" \
    dotnet "${root}/testbed/bin/Release/${tfm}/testbed.dll"
done
