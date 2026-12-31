#!/bin/sh
set -eu

props=Directory.Build.props
readme=README.md
mode=100644

fail() {
  echo "$*" >&2
  exit 1
}

green() {
  commit="$1"
  job="$2"

  pages="$(gh api --paginate "repos/${GITHUB_REPOSITORY}/commits/${commit}/check-runs?per_page=100")" \
    || fail "the checks of ${commit} could not be read"

  found="$(printf '%s\n' "${pages}" | jq -rs --arg job "${job}" '
    (map(.check_runs[])) as $runs
    | ($runs | map(select(.status != "completed" or (.conclusion != "success" and .conclusion != "skipped")))) as $bad
    | if ($runs | length) != .[0].total_count then "\($runs | length) of \(.[0].total_count) checks were read"
      elif ($bad | length) > 0 then "\($bad[0].name) is \($bad[0].conclusion // $bad[0].status)"
      elif any($runs[]; .conclusion == "success" and (.name == $job or (.name | startswith($job + " (")))) then "green"
      else "\($job) did not pass there" end')" \
    || fail "what the API said of the checks of ${commit} could not be read"

  [ "${found}" = green ] || fail "${commit}: ${found}"
}

# バージョンだけを変えたプルリクエストは一部のテストしか動かしていないので、同じツリーでもマージのあとに全部を動かす。
already_tested() {
  proposed="$(git rev-parse --verify --quiet 'HEAD^2')" || fail "this commit merges no pull request"
  tree="$(git rev-parse --verify 'HEAD^{tree}')" || fail "the tree of this commit could not be read"
  tested="$(git rev-parse --verify "${proposed}^{tree}")" || fail "the tree of ${proposed} could not be read"
  [ "${tree}" = "${tested}" ] || fail "the merged tree is not the tree of ${proposed}"
  changed="$(git diff --name-only 'HEAD^1' HEAD)" || fail "what the pull request changed could not be read"
  [ -n "${changed}" ] || fail "the pull request changed nothing"
  printf '%s\n' "${changed}" | grep -qvxF -e "${props}" -e "${readme}" \
    || fail "the pull request changed nothing but $(printf '%s\n' "${changed}" | paste -sd ' ' -), so it may not have run in full"
  green "${proposed}" "$1"
}

declared_by() {
  git show "$1:${props}" | sed -n 's:^ *<Version>\(.*\)</Version>$:\1:p' \
    | grep -xE '[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?'
}

with_the_version_replaced() {
  git show "${base}:$1" | sed "s/$2/$3/g" | git hash-object -w --stdin
}

base_tree_with() {
  index="$(mktemp -d)" || return 1
  GIT_INDEX_FILE="${index}/index"
  export GIT_INDEX_FILE
  git read-tree "${base}" \
    && git update-index --cacheinfo "${mode},$1,${props}" --cacheinfo "${mode},$2,${readme}" \
    && git write-tree
  written=$?
  rm -rf "${index}"
  return "${written}"
}

only_the_version() {
  base="$(git rev-parse --verify --quiet 'HEAD^1')" || fail "this commit has no base"
  git rev-parse --verify --quiet 'HEAD^2' > /dev/null || fail "this commit merges no pull request"
  was="$(declared_by "${base}")" || fail "the version of the base could not be read"
  becomes="$(declared_by HEAD)" || fail "the version could not be read"
  [ "${was}" != "${becomes}" ] || fail "the version stays ${was}"

  escaped="$(printf '%s\n' "${was}" | sed 's/\./\\./g')"
  raised_props="$(with_the_version_replaced "${props}" "<Version>${escaped}<" "<Version>${becomes}<")" \
    || fail "${props} could not be written"
  raised_readme="$(with_the_version_replaced "${readme}" "carina:v${escaped}" "carina:v${becomes}")" \
    || fail "${readme} could not be written"
  raised="$(base_tree_with "${raised_props}" "${raised_readme}")" || fail "the raised tree could not be written"
  tree="$(git rev-parse --verify 'HEAD^{tree}')" || fail "the tree of this commit could not be read"
  [ "${tree}" = "${raised}" ] || fail "more changes than ${was} becoming ${becomes}"
  green "${base}" "$1"
}

answer() {
  case "${GITHUB_EVENT_NAME:?}" in
    push) (already_tested "$1") && said="skip=yes" || said="" ;;
    pull_request) (only_the_version "$1") && said="$(printf 'skip=yes\nversion=yes')" || said="" ;;
    *)
      echo "${GITHUB_EVENT_NAME} is neither a push nor a pull request" >&2
      said=""
      ;;
  esac

  if [ -z "${said}" ]; then
    echo "everything runs." >&2
    return 0
  fi

  echo "${said}"
}

record() {
  sha="$1"
  shift

  for check in "$@"; do
    printf '%s\n' "${check}"
  done | jq -Rn '[inputs | split(":") | {name: .[0], status: .[1], conclusion: (if .[2] == "" then null else .[2] end)}]
    | {total_count: length, check_runs: .}' > "${held}/api/${sha}.json"
}

commit() {
  tree="$1"
  shift
  parents=""

  for parent in "$@"; do
    parents="${parents} -p ${parent}"
  done

  echo "a commit" | git commit-tree "${tree}" ${parents}
}

tree_with() {
  printf '%s\n' "<Project>" "    <Version>$1</Version>" "$3" "</Project>" > "${props}"
  printf '%s\n' "# Carina" "ghcr.io/owner/carina:v$2" "$4" > "${readme}"
  echo "$5" > code
  git add -A
  git write-tree
}

expect() {
  what="$1"
  wanted="$2"
  event="$3"
  head="$4"
  job="$5"

  git update-ref --no-deref HEAD "${head}"
  GITHUB_EVENT_NAME="${event}" GITHUB_REPOSITORY=owner/carina "${script}" answer "${job}" > "${held}/said" 2> "${held}/why" \
    || fail "${what}: there was no answer: $(cat "${held}/why")"
  said="$(tr '\n' ' ' < "${held}/said")"

  if [ -z "${said}" ]; then
    said="$(tail -n 2 "${held}/why" | sed 's/[0-9a-f]\{40\}/that commit/; $s/^everything runs\.$//' | tr -d '\n')"
    [ "$(tail -n 1 "${held}/why")" = "everything runs." ] || fail "${what}: neither an answer nor a full run"
  fi

  [ "${said% }" = "${wanted}" ] || fail "${what}: expected '${wanted}' and the answer was '${said% }'"
  echo "${what}: ${said% }"
}

prove() {
  script="$(cd "$(dirname "$0")" && pwd)/$(basename "$0")"
  held="$(mktemp -d)"
  trap 'rm -rf "${held}"' EXIT
  mkdir -p "${held}/bin" "${held}/api" "${held}/repo"

  cat > "${held}/bin/gh" <<EOF
#!/bin/sh
for asked in "\$@"; do
  case "\${asked}" in
    repos/owner/carina/commits/*/check-runs*)
      sha="\${asked#repos/owner/carina/commits/}"
      exec cat "${held}/api/\${sha%%/*}.json"
      ;;
  esac
done
exit 1
EOF
  chmod +x "${held}/bin/gh"
  PATH="${held}/bin:${PATH}"

  export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
  export GIT_AUTHOR_NAME=prove GIT_AUTHOR_EMAIL=prove@example.invalid
  export GIT_COMMITTER_NAME=prove GIT_COMMITTER_EMAIL=prove@example.invalid
  cd "${held}/repo"
  git init -q

  skips="skip=yes"
  version="skip=yes version=yes"

  before="$(tree_with 1.2.0 1.2.0 "" "" old)"
  after="$(tree_with 1.2.0 1.2.0 "" "" new)"
  base="$(commit "${before}")"

  of_another() {
    echo "$1" | git commit-tree "${after}" -p "${base}"
  }

  green="$(of_another green)"
  record "${green}" checks:completed:success "shard (1):completed:success" "shard (2):completed:success" publish:completed:skipped
  red="$(of_another red)"
  record "${red}" checks:completed:success "shard (1):completed:failure"
  cancelled="$(of_another cancelled)"
  record "${cancelled}" checks:completed:success "shard (1):completed:cancelled"
  running="$(of_another running)"
  record "${running}" checks:completed:success "shard (1):in_progress:"
  unchecked="$(of_another unchecked)"
  record "${unchecked}"
  cut="$(of_another cut)"
  printf '%s\n' '{"total_count": 2, "check_runs": [{"name": "checks", "status": "completed", "conclusion": "success"}]}' > "${held}/api/${cut}.json"
  strange="$(of_another strange)"
  echo '{"message": "Server Error"}' > "${held}/api/${strange}.json"
  unanswered="$(of_another unanswered)"

  of() {
    commit "${after}" "${base}" "$1"
  }

  expect "the merged tree is the one a green pull request was tested with" "${skips}" push "$(of "${green}")" checks
  expect "the same, asked by a job of a matrix" "${skips}" push "$(of "${green}")" shard
  expect "the same tree, but one check failed" "that commit: shard (1) is failure" push "$(of "${red}")" checks
  expect "the same tree, but one check was cancelled" "that commit: shard (1) is cancelled" \
    push "$(of "${cancelled}")" checks
  expect "the same tree, but one check has not ended" "that commit: shard (1) is in_progress" \
    push "$(of "${running}")" checks
  expect "the same tree, but nothing was checked" "that commit: checks did not pass there" \
    push "$(of "${unchecked}")" checks
  expect "the same tree, but this job did not run" "that commit: format did not pass there" \
    push "$(of "${green}")" format
  expect "the same tree, but this job was skipped" "that commit: publish did not pass there" \
    push "$(of "${green}")" publish
  expect "the same tree, but the list of checks is cut short" "that commit: 1 of 2 checks were read" \
    push "$(of "${cut}")" checks
  expect "the same tree, but the API answers something else" "what the API said of the checks of that commit could not be read" \
    push "$(of "${strange}")" checks
  expect "the same tree, but the API does not answer" "the checks of that commit could not be read" \
    push "$(of "${unanswered}")" checks
  expect "the merged tree is not the one of the pull request" "the merged tree is not the tree of that commit" \
    push "$(commit "$(tree_with 1.2.0 1.2.0 "" "" both)" "${base}" "${green}")" checks
  expect "a squash of a green pull request" "this commit merges no pull request" \
    push "$(commit "${after}" "${base}")" checks
  expect "a push of the tested commit itself" "this commit merges no pull request" push "${green}" checks
  expect "the first commit of all" "this commit merges no pull request" push "${base}" checks

  bumped="$(tree_with 1.3.0 1.3.0 "" "" old)"
  sound="$(echo sound | git commit-tree "${before}")"
  record "${sound}" checks:completed:success "shard (1):completed:success" publish:completed:success image:completed:skipped
  broken="$(echo broken | git commit-tree "${before}")"
  record "${broken}" checks:completed:success "shard (1):completed:failure"
  pending="$(echo pending | git commit-tree "${before}")"
  record "${pending}" checks:completed:success publish:queued:
  silent="$(echo silent | git commit-tree "${before}")"

  proposed() {
    commit "$1" "$2" "$(commit "$1" "$2")"
  }

  expect "only the version, on a green base" "${version}" pull_request "$(proposed "${bumped}" "${sound}")" checks
  expect "the same, asked for the image" "${version}" pull_request "$(proposed "${bumped}" "${sound}")" publish
  expect "only the version, but the base is red" "that commit: shard (1) is failure" \
    pull_request "$(proposed "${bumped}" "${broken}")" checks
  expect "only the version, but the base is still running" "that commit: publish is queued" \
    pull_request "$(proposed "${bumped}" "${pending}")" checks
  expect "only the version, but the API does not answer" "the checks of that commit could not be read" \
    pull_request "$(proposed "${bumped}" "${silent}")" checks
  expect "the version and one more line beside it" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(tree_with 1.3.0 1.3.0 "    <Nullable>disable</Nullable>" "" old)" "${sound}")" checks
  expect "the version and one more line of the README" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(tree_with 1.3.0 1.3.0 "" "one more line" old)" "${sound}")" checks
  expect "the version and another file" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(tree_with 1.3.0 1.3.0 "" "" new)" "${sound}")" checks
  expect "the version in the build alone" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(tree_with 1.3.0 1.2.0 "" "" old)" "${sound}")" checks
  expect "the version in the README alone" "the version stays 1.2.0" \
    pull_request "$(proposed "$(tree_with 1.2.0 1.3.0 "" "" old)" "${sound}")" checks
  expect "two different versions" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(tree_with 1.3.0 1.4.0 "" "" old)" "${sound}")" checks
  expect "a version that is not one" "the version could not be read" \
    pull_request "$(proposed "$(tree_with '$(id)' '$(id)' "" "" old)" "${sound}")" checks
  expect "nothing changed" "the version stays 1.2.0" pull_request "$(proposed "${before}" "${sound}")" checks
  expect "a change of the code" "the version stays 1.2.0" pull_request "$(proposed "${after}" "${sound}")" checks

  git read-tree "${bumped}"
  git update-index --cacheinfo "100755,$(git rev-parse "${bumped}:${props}"),${props}"
  expect "the version and the mode of its file" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(git write-tree)" "${sound}")" checks
  git read-tree "${bumped}"
  git update-index --add --cacheinfo "${mode},$(git hash-object -w code),added"
  expect "the version and a new file" "more changes than 1.2.0 becoming 1.3.0" \
    pull_request "$(proposed "$(git write-tree)" "${sound}")" checks

  expect "only the version, pushed rather than proposed" "the merged tree is not the tree of that commit" \
    push "$(commit "${bumped}" "${sound}" "${green}")" checks

  merged() {
    tested="$(echo "$2" | git commit-tree "$1" -p "${sound}")"
    record "${tested}" checks:completed:success "shard (1):completed:success" publish:completed:skipped
    commit "$1" "${sound}" "${tested}"
  }

  expect "only the version merged, from a green pull request with the same tree" \
    "the pull request changed nothing but Directory.Build.props README.md, so it may not have run in full" \
    push "$(merged "${bumped}" "only the version")" checks
  expect "only the README merged, from a green pull request with the same tree" \
    "the pull request changed nothing but README.md, so it may not have run in full" \
    push "$(merged "$(tree_with 1.2.0 1.2.0 "" "one more line" old)" "only the README")" checks
  expect "the version and the code merged, from a green pull request with the same tree" "${skips}" \
    push "$(merged "$(tree_with 1.3.0 1.3.0 "" "" new)" "the version and the code")" checks
  expect "nothing merged, from a green pull request with the same tree" "the pull request changed nothing" \
    push "$(merged "${before}" "nothing")" checks
  expect "a tested tree, on an event that is neither" "workflow_dispatch is neither a push nor a pull request" \
    workflow_dispatch "$(of "${green}")" checks
}

case "${1-}" in
  answer) answer "${2:-${GITHUB_JOB:?the job that asks}}" ;;
  prove) prove ;;
  *) fail "usage: $0 answer [the job that has to have passed, this one unless named] | prove" ;;
esac
