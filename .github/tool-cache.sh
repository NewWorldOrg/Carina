#!/bin/sh
set -eu

compiled="ffmpeg-build whisper-build"
title="Tool inputs"

fail() {
  echo "$*" >&2
  exit 1
}

# 別のステージを作り直すためにキャッシュから取り寄せたステップには CACHED が付かず、取り寄せたレイヤーの行だけが出る。
# 実際に動いたステップは、秒の付いた出力の行を出す。
stages_of() {
  awk '
    /^#[0-9]+ \[[^]]* [0-9]+\/[0-9]+\] / {
      match($0, /\[[^]]*\]/)
      count = split(substr($0, RSTART + 1, RLENGTH - 2), part, " ")
      if (substr($0, RSTART + RLENGTH + 1, 5) != "FROM ") stage[$1] = part[count - 1]
    }
    $2 == "CACHED" { cached[$1] = 1 }
    $2 ~ /^sha256:/ || $2 == "extracting" { fetched[$1] = 1 }
    $2 ~ /^[0-9]+\.[0-9]+$/ { ran[$1] = 1 }
    $2 == "DONE" { done[$1] = 1 }
    END {
      for (step in stage) {
        kept = step in cached || (step in fetched && !(step in ran))
        print stage[step], (step in done && !kept) ? "built" : "cached"
      }
    }
  ' "$1"
}

inputs_of() {
  stage="$1"
  shift
  body="$(awk -v stage="${stage}" '/^FROM / { inside = ($NF == stage) } inside' Dockerfile)"
  [ -n "${body}" ] || fail "Dockerfile has no stage ${stage}"
  image="$(printf '%s\n' "${body}" | sed -n '1s/^FROM \([^:]*\):.*/\1/p')"
  base="$(cat "$@" | grep -oE "\] FROM ${image}:[^ ]+@sha256:[0-9a-f]+" | LC_ALL=C sort -u)" \
    || fail "the logs name no digest of ${image}, which ${stage} is built on"

  {
    printf '%s\n' "${body}" "${base}"

    for source in $(printf '%s\n' "${body}" | sed -n 's/^COPY \([^-].*\) [^ ]*$/\1/p'); do
      cat "${source}"
    done
  } | sha256sum | cut -c 1-16
}

report() {
  kept="$1"
  shift
  found="$(for log in "$@"; do stages_of "${log}"; done | LC_ALL=C sort -u)"
  stages="$(printf '%s\n' "${found}" | sed -n 's/ .*//p' | uniq)"
  [ -n "${stages}" ] || fail "no step of a stage was found in the logs, so nothing can be said of the cache"
  built="$(printf '%s\n' "${found}" | sed -n 's/ built$//p')"
  now=""

  for stage in ${stages}; do
    if printf '%s\n' "${built}" | grep -qxF "${stage}"; then
      echo "${stage}: built"
    else
      echo "${stage}: from the cache"
    fi
  done

  count="$(printf '%s\n' "${stages}" | grep -c .)"
  echo "$((count - $(printf '%s\n' "${built}" | grep -c . || true))) of ${count} tool stages came from the cache."

  for stage in ${compiled}; do
    inputs="${stage}=$(inputs_of "${stage}" "$@")" || exit 1
    now="${now:+${now} }${inputs}"

    if printf '%s\n' "${built}" | grep -qxF "${stage}"; then
      case " ${kept} " in
        *" ${inputs} "*) echo "::warning title=The cache was lost::${stage} was compiled although its inputs are those of the last run." ;;
        "  ") echo "${stage} was compiled, and what the last run was built from is not known." ;;
        *) echo "${stage} was compiled because its inputs changed." ;;
      esac
    fi
  done

  echo "::notice title=${title}::${now}"
}

kept() {
  repository="repos/${GITHUB_REPOSITORY:?}"
  run="$(gh api "${repository}/actions/workflows/cache.yml/runs?branch=${GITHUB_REF_NAME:?}&status=success&per_page=1" \
    --jq '.workflow_runs[0].id // empty')"
  [ -n "${run}" ] || return 0
  job="$(gh api "${repository}/actions/runs/${run}/jobs" --jq '.jobs[0].id')"
  gh api "${repository}/check-runs/${job}/annotations" --jq ".[] | select(.title == \"${title}\") | .message"
}

says() {
  what="$1"
  wanted="$2"
  shift 2
  report "$@" > "${held}/said"
  grep -qxF "${wanted}" "${held}/said" || fail "${what}: expected '${wanted}' in: $(cat "${held}/said")"
  echo "${what}: ${wanted}"
}

never_says() {
  what="$1"
  unwanted="$2"
  shift 2
  report "$@" > "${held}/said"
  ! grep -qF "${unwanted}" "${held}/said" || fail "${what}: '${unwanted}' is in: $(cat "${held}/said")"
  echo "${what}: no '${unwanted}'"
}

prove() {
  held="$(mktemp -d)"
  trap 'rm -rf "${held}"' EXIT
  cd "${held}"
  mkdir patches
  echo one > patches/a.patch

  cat > Dockerfile <<'EOF'
ARG DOTNET_VERSION=11.0
FROM example.invalid/sdk:${DOTNET_VERSION} AS ffmpeg-build
COPY patches/a.patch /src/patches/
RUN make ffmpeg
FROM example.invalid/sdk:${DOTNET_VERSION} AS whisper-build
RUN make whisper
FROM example.invalid/runtime:${DOTNET_VERSION} AS runtime-tools
COPY --from=ffmpeg-build /out/ /usr/local/bin/
EOF

  cat > cold.log <<'EOF'
#5 [ffmpeg-build 1/3] FROM example.invalid/sdk:11.0@sha256:aaaa
#5 DONE 3.0s

#6 [ffmpeg-build 2/3] COPY patches/a.patch /src/patches/
#6 DONE 0.1s

#7 [ffmpeg-build 3/3] RUN make ffmpeg
#7 0.411 compiling
#7 DONE 178.0s

#8 [whisper-build 2/2] RUN make whisper
#8 DONE 90.0s

#9 [linux/amd64 runtime-tools 2/2] COPY --from=ffmpeg-build /out/ /usr/local/bin/
#9 DONE 0.2s

#10 exporting to GitHub Actions Cache
#10 DONE 9.0s
EOF

  cat > warm.log <<'EOF'
#5 [ffmpeg-build 1/3] FROM example.invalid/sdk:11.0@sha256:aaaa
#5 DONE 0.0s

#6 [ffmpeg-build 2/3] COPY patches/a.patch /src/patches/
#6 CACHED

#7 [ffmpeg-build 3/3] RUN make ffmpeg
#7 sha256:bbbb 5.00MB / 5.00MB 0.2s done
#7 DONE 0.4s

#7 [ffmpeg-build 3/3] RUN make ffmpeg
#7 CACHED

#8 [whisper-build 2/2] RUN make whisper
#8 CACHED

#9 [runtime-tools 2/2] COPY --from=ffmpeg-build /out/ /usr/local/bin/
#9 DONE 0.2s
EOF

  cat > fetched.log <<'EOF'
#5 [ffmpeg-build 1/3] FROM example.invalid/sdk:11.0@sha256:aaaa
#5 DONE 0.0s

#6 [ffmpeg-build 2/3] COPY patches/a.patch /src/patches/
#6 CACHED

#7 [ffmpeg-build 3/3] RUN make ffmpeg
#7 sha256:bbbb 5.00MB / 5.00MB 0.2s done
#7 extracting sha256:bbbb 1.1s done
#7 DONE 18.7s

#8 [whisper-build 2/2] RUN make whisper
#8 sha256:cccc 5.00MB / 5.00MB 0.2s done
#8 DONE 8.9s

#9 [runtime-tools 2/2] COPY --from=ffmpeg-build /out/ /usr/local/bin/
#9 DONE 0.2s
EOF

  last="$(report "" warm.log | sed -n "s/^::notice title=${title}:://p")"
  lost="::warning title=The cache was lost::ffmpeg-build was compiled although its inputs are those of the last run."

  says "nothing was cached" "0 of 3 tool stages came from the cache." "" cold.log
  says "a step that was cached and then fetched counts as cached" "2 of 3 tool stages came from the cache." "" warm.log
  says "a step whose layer was fetched for a stage built again counts as cached" "2 of 3 tool stages came from the cache." "" fetched.log
  never_says "a layer fetched for a stage built again" "::warning" "${last}" fetched.log
  says "a stage built in one log and cached in the next was built" "0 of 3 tool stages came from the cache." "" cold.log warm.log
  says "a compile from the inputs of the last run" "${lost}" "${last}" cold.log
  never_says "no compile" "::warning" "${last}" warm.log
  never_says "a compile after nothing is known" "::warning" "" cold.log
  says "a compile after nothing is known" \
    "ffmpeg-build was compiled, and what the last run was built from is not known." "" cold.log

  echo two > patches/a.patch
  says "a compile after a patch changed" "ffmpeg-build was compiled because its inputs changed." "${last}" cold.log
  says "the tool that patch is not for" \
    "::warning title=The cache was lost::whisper-build was compiled although its inputs are those of the last run." \
    "${last}" cold.log
  echo one > patches/a.patch

  sed 's/@sha256:aaaa/@sha256:cccc/' cold.log > moved.log
  never_says "a compile on another base image" "::warning" "${last}" moved.log

  sed 's/make ffmpeg/make -j ffmpeg/' Dockerfile > changed && mv changed Dockerfile
  says "a compile after the stage changed" "ffmpeg-build was compiled because its inputs changed." "${last}" cold.log

  echo "#1 DONE 0.0s" > empty.log
  ! (report "" empty.log) 2> why || fail "a log without a stage was taken for an answer"
  echo "a log without a stage: $(cat why)"
}

case "${1-}" in
  report) shift && report "$@" ;;
  kept) kept ;;
  prove) prove ;;
  *) fail "usage: $0 report <what kept printed> <build log>... | kept | prove" ;;
esac
