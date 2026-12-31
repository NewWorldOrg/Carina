#!/bin/sh
# テストのジョブは test-part.sh の一覧のとおりに動く。
# ここでは同じ一覧を読み、各部分が実際に動かすプロジェクトだけを数えて、すべてのテストがちょうど 1 回選ばれることを確かめる。
set -eu

if [ "${1:-}" = "list" ]; then
  asked="$2"
  project="$(cat "${asked}/project")"

  if [ -e "${asked}/filter" ]; then
    dotnet test "${project}" --no-build --list-tests --filter "$(cat "${asked}/filter")" > "${asked}/raw" 2>&1 || true
  else
    dotnet test "${project}" --no-build --list-tests > "${asked}/raw" 2>&1 || true
  fi

  strange="$(grep -vE \
    '^$|^    [^ ]|^Test run for .*\(.*\)$|^The following Tests are available:$|^No test matches the given testcase filter .* in .*$' \
    "${asked}/raw" || true)"

  if [ -n "${strange}" ]; then
    echo "listing ${project} said something other than a list of tests, so the population cannot be trusted:" >&2
    cat "${asked}/raw" >&2
    exit 1
  fi

  sed -n 's/^    \([^ ].*\)$/\1/p' "${asked}/raw" > "${asked}/tests"
  exit 0
fi

held="$(mktemp -d)"
trap 'rm -rf "${held}"' EXIT

projects="$(find tests -mindepth 2 -maxdepth 2 -name '*.Tests.csproj' | LC_ALL=C sort)"

if [ -z "${projects}" ]; then
  echo "no test project was found on disk, so this check would pass having compared nothing" >&2
  exit 1
fi

count=0

ask() {
  count=$((count + 1))
  asked="${held}/$1-$(printf '%03d' "${count}")"
  mkdir "${asked}"
  echo "$2" > "${asked}/project"
}

for project in ${projects}; do
  ask every "${project}"
  echo "the whole of it" > "${asked}/part"
done

for job in $(.github/test-part.sh jobs); do
  if ! grep -qF ".github/test-part.sh run ${job} " .github/workflows/build.yml; then
    echo "no job of the workflow runs the parts of ${job}, so its tests are listed here and run nowhere" >&2
    exit 1
  fi

  parts="$(.github/test-part.sh parts "${job}")"

  for part in ${parts}; do
    filter="$(.github/test-part.sh filter "${job}" "${part}")"
    chosen="$(.github/test-part.sh projects "${job}" "${part}")"

    for project in ${chosen}; do
      ask part "${project}"
      echo "${filter}" > "${asked}/filter"
      echo "${job} ${part}" > "${asked}/part"
    done
  done
done

for name in $(.github/test-part.sh version-readers); do
  if [ -z "$(find tests -name "${name}.cs")" ]; then
    echo "no test class is named ${name}, so a pull request that changes only the version would not run what it is listed for" >&2
    exit 1
  fi
done

if ! find "${held}" -mindepth 1 -maxdepth 1 -type d | LC_ALL=C sort | xargs -P "$(nproc)" -n 1 "$0" list; then
  exit 1
fi

for asked in "${held}"/*/; do
  if [ ! -s "${asked}/tests" ]; then
    echo "$(cat "${asked}/project") listed no test for $(cat "${asked}/part"), so a whole project silently dropped out or is built there for nothing" >&2
    exit 1
  fi
done

cat "${held}"/every-*/tests | LC_ALL=C sort > "${held}/every-test"
cat "${held}"/part-*/tests | LC_ALL=C sort > "${held}/selected-by-a-job"

unselected="$(LC_ALL=C comm -23 "${held}/every-test" "${held}/selected-by-a-job")"

if [ -n "${unselected}" ]; then
  echo "no job selects these tests, so no job runs them:" >&2
  echo "${unselected}" >&2
  exit 1
fi

selected_twice="$(LC_ALL=C comm -13 "${held}/every-test" "${held}/selected-by-a-job")"

if [ -n "${selected_twice}" ]; then
  echo "more than one part selects these tests, so they run where they do not belong as well:" >&2
  echo "${selected_twice}" >&2
  exit 1
fi

for asked in "${held}"/part-*/; do
  printf '%6d  %s  %s\n' "$(wc -l < "${asked}/tests")" "$(cat "${asked}/part")" "$(basename "$(cat "${asked}/project")" .csproj)"
done

echo "$(wc -l < "${held}/every-test") tests across $(echo "${projects}" | wc -l) test projects on disk, every one of them selected by exactly one part of a job."
