#!/usr/bin/env bash
# Tests tools/docker-run-cleanup.sh against a stub `docker` that reads its state from files, so no Docker is needed.
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "${here}/../.." && pwd)"
cleanup_script="${root}/tools/docker-run-cleanup.sh"
failures=0
tmp="$(mktemp -d)"
trap 'rm -rf "${tmp}"' EXIT

# A stub docker: containers and volumes are files, dangling volumes are a third file, and every removal is logged.
cat > "${tmp}/docker" <<'STUB'
#!/usr/bin/env bash
state="${STUB_STATE:?}"
case "$*" in
  "ps -aq --filter label=org.testcontainers=true") cat "${state}/containers" 2>/dev/null ;;
  "volume ls -q") cat "${state}/volumes" 2>/dev/null ;;
  "volume ls -q -f dangling=true") cat "${state}/dangling" 2>/dev/null ;;
  "network ls -q --filter label=org.testcontainers=true") cat "${state}/networks" 2>/dev/null ;;
  "network rm "*) name="${3}"; echo "network rm ${name}" >> "${state}/log"; grep -vx "${name}" "${state}/networks" > "${state}/n.tmp"; mv "${state}/n.tmp" "${state}/networks" ;;
  "rm -fv "*) id="${3}"; echo "rm ${id}" >> "${state}/log"; grep -vx "${id}" "${state}/containers" > "${state}/c.tmp"; mv "${state}/c.tmp" "${state}/containers" ;;
  "volume rm "*) name="${3}"; echo "volume rm ${name}" >> "${state}/log"; grep -vx "${name}" "${state}/volumes" > "${state}/v.tmp"; mv "${state}/v.tmp" "${state}/volumes" ;;
  "system prune -f --volumes") echo "system prune" >> "${state}/log" ;;
  *) echo "stub: unexpected docker $*" >&2; exit 2 ;;
esac
STUB
chmod +x "${tmp}/docker"

fresh_state() { # dir
  rm -rf "$1"; mkdir -p "$1"; : > "$1/log"
}

check() { # description, expected-log-line-or-empty, log file, grep mode
  local description="$1" expected="$2" log="$3"
  if [[ -z "${expected}" ]]; then
    if [[ -s "${log}" ]]; then echo "FAIL: ${description}: expected nothing removed, got: $(tr '\n' ';' < "${log}")"; failures=$((failures+1)); fi
  elif ! grep -qxF "${expected}" "${log}"; then
    echo "FAIL: ${description}: expected '${expected}', got: $(tr '\n' ';' < "${log}")"; failures=$((failures+1))
  fi
}
check_absent() { # description, line that must not be removed, log file
  if grep -qxF "$2" "$3"; then echo "FAIL: $1: '$2' was removed but must be kept"; failures=$((failures+1)); fi
}

old_c="aaaa1111aaaa1111aaaa1111aaaa1111aaaa1111aaaa1111aaaa1111aaaa1111"
new_c="bbbb2222bbbb2222bbbb2222bbbb2222bbbb2222bbbb2222bbbb2222bbbb2222"
old_v="cccc3333cccc3333cccc3333cccc3333cccc3333cccc3333cccc3333cccc3333"
new_v="dddd4444dddd4444dddd4444dddd4444dddd4444dddd4444dddd4444dddd4444"
linked_v="eeee5555eeee5555eeee5555eeee5555eeee5555eeee5555eeee5555eeee5555"
named="liquibase_wiki_postgres_data"

# Case 1: a run created one container and two volumes; the machine already had one container, one volume, and a named volume.
S="${tmp}/case1"; fresh_state "${S}"
printf '%s\n' "${old_c}" > "${S}/containers"; printf '%s\n' "${old_v}" "${named}" > "${S}/volumes"
cp "${S}/containers" "${S}/before-containers"; cp "${S}/volumes" "${S}/before-volumes"
printf '%s\n' "${new_c}" >> "${S}/containers"; printf '%s\n' "${new_v}" >> "${S}/volumes"
printf '%s\n' "${old_v}" "${named}" "${new_v}" > "${S}/dangling"
STUB_STATE="${S}" PATH="${tmp}:${PATH}" DOCKER="${tmp}/docker" bash -c "source '${cleanup_script}'; docker_cleanup_since '${S}/before-containers' '${S}/before-volumes'" 2>"${S}/err" || true
check "a container the run created is removed" "rm ${new_c}" "${S}/log"
check "an anonymous volume the run created and nothing uses is removed" "volume rm ${new_v}" "${S}/log"
check_absent "a container that existed before the run is kept" "rm ${old_c}" "${S}/log"
check_absent "an anonymous volume that existed before the run is kept" "volume rm ${old_v}" "${S}/log"
check_absent "a named volume is never removed" "volume rm ${named}" "${S}/log"

# Case 2: a new anonymous volume that a running container still uses is not removed.
S="${tmp}/case2"; fresh_state "${S}"
: > "${S}/containers"; printf '%s\n' "${linked_v}" > "${S}/volumes"; : > "${S}/before-containers"; : > "${S}/before-volumes"
: > "${S}/dangling"   # in use, so not dangling
STUB_STATE="${S}" PATH="${tmp}:${PATH}" DOCKER="${tmp}/docker" bash -c "source '${cleanup_script}'; docker_cleanup_since '${S}/before-containers' '${S}/before-volumes'" 2>"${S}/err" || true
check_absent "a volume still in use is not removed" "volume rm ${linked_v}" "${S}/log"

# Case 4: a Testcontainers network the run created is removed; one that existed before the run is kept.
old_n="net-old-0001"
new_n="net-new-0002"
S="${tmp}/case4"; fresh_state "${S}"
: > "${S}/containers"; : > "${S}/volumes"; : > "${S}/dangling"
printf '%s\n' "${old_n}" "${new_n}" > "${S}/networks"
: > "${S}/before-containers"; : > "${S}/before-volumes"; printf '%s\n' "${old_n}" > "${S}/before-networks"
STUB_STATE="${S}" PATH="${tmp}:${PATH}" DOCKER="${tmp}/docker" bash -c "source '${cleanup_script}'; docker_cleanup_since '${S}/before-containers' '${S}/before-volumes' '${S}/before-networks'" 2>"${S}/err" || true
check "a network the run created is removed" "network rm ${new_n}" "${S}/log"
check_absent "a network that existed before the run is kept" "network rm ${old_n}" "${S}/log"

# Case 5: reclaiming disk between passes. On a developer's machine only what the run created may go: a machine-wide prune
# also deletes stopped containers and unused volumes that belong to other projects. A CI runner has nothing else on it.
for ci in "" false true; do
  S="${tmp}/case5-${ci:-unset}"; fresh_state "${S}"
  printf '%s\n' "${old_c}" "${new_c}" > "${S}/containers"; printf '%s\n' "${old_v}" "${new_v}" > "${S}/volumes"
  cp "${S}/volumes" "${S}/dangling"; : > "${S}/networks"
  mkdir "${S}/snapshot"
  printf '%s\n' "${old_c}" > "${S}/snapshot/containers"; printf '%s\n' "${old_v}" > "${S}/snapshot/volumes"; : > "${S}/snapshot/networks"
  CI="${ci}" STUB_STATE="${S}" DOCKER="${tmp}/docker" bash -c "source '${cleanup_script}'; docker_reclaim_between_passes '${S}/snapshot'" >/dev/null 2>"${S}/err" || true
  if [[ "${ci}" == "true" ]]; then
    check "CI: the whole runner is pruned" "system prune" "${S}/log"
  else
    check "CI='${ci}': a container the run created is removed" "rm ${new_c}" "${S}/log"
    check "CI='${ci}': a volume the run created is removed" "volume rm ${new_v}" "${S}/log"
    check_absent "CI='${ci}': the machine is not pruned" "system prune" "${S}/log"
    check_absent "CI='${ci}': a container that existed before the run is kept" "rm ${old_c}" "${S}/log"
    check_absent "CI='${ci}': a volume that existed before the run is kept" "volume rm ${old_v}" "${S}/log"
  fi
done
if grep -vE '^[[:space:]]*#' "${root}/run-integration-tests.sh" | grep -qE 'docker[[:space:]]+([a-z]+[[:space:]]+)?prune'; then
  echo "FAIL: run-integration-tests.sh prunes Docker directly instead of through docker_reclaim_between_passes"; failures=$((failures+1))
fi

# Case 3: nothing new since the run started, so nothing is removed.
S="${tmp}/case3"; fresh_state "${S}"
printf '%s\n' "${old_c}" > "${S}/containers"; printf '%s\n' "${old_v}" > "${S}/volumes"; printf '%s\n' "${old_v}" > "${S}/dangling"
cp "${S}/containers" "${S}/before-containers"; cp "${S}/volumes" "${S}/before-volumes"
STUB_STATE="${S}" PATH="${tmp}:${PATH}" DOCKER="${tmp}/docker" bash -c "source '${cleanup_script}'; docker_cleanup_since '${S}/before-containers' '${S}/before-volumes'" 2>"${S}/err" || true
check "nothing new means nothing removed" "" "${S}/log"

if (( failures > 0 )); then echo "${failures} failure(s)"; exit 1; fi
echo "docker-run-cleanup: all cases passed"
