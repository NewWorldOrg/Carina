#!/bin/sh
# どのジョブが、どのプロジェクトのどのテストを、どの構成で動かすかをここだけで決める。
# ジョブは run で動かし、every-test-is-selected.sh は同じ一覧を projects と filter で読む。
# 一覧の文字列は空白で分けて渡す。
# shellcheck disable=SC2086
set -eu

UNIT='(FullyQualifiedName~Unit&Category!=Scale&Category!=Material)|(FullyQualifiedName!~DbIntegration&Category!=Feature&Category!=DbIntegration&Category!=Scale&Category!=Material)'
FEATURE='Category=Feature'
DB_INTEGRATION='(FullyQualifiedName~DbIntegration&Category!=Scale&Category!=Material)|Category=DbIntegration'
SCALE='Category=Scale'
MATERIAL='Category=Material'

FEATURE_SHARDS=6

# 名前を挙げた分だけを引き受け、残りは最後の部分が引き受ける。
# 新しいテストやクラスの名前を変えたテストは残りに入るので、どの部分からも漏れない。
SCHEMA_AREAS='.DbIntegration.Infra.Segments. .DbIntegration.Infra.Encodings.'
MATERIAL_FIRST='.FfmpegLearningFollowerMaterialTests. .HlsSegmenterMaterialTests. .LiveFragmentMaterialTests.'
MATERIAL_SECOND='.SyntheticBroadcastMaterialTests. .CaptionFramesMaterialTests. .FfmpegSponsorLettersReaderMaterialTests.'

# 宣言したバージョンを読むテスト。バージョンだけを変えたプルリクエストでは、これと Carina.Architecture.Tests だけを動かす。
# 同じテストはほかのジョブにも入っているので、jobs の一覧には出さない。
VERSION_READERS='.DeclaredVersionTests. .ProcessRecordTests. .GetVersionActionTests. .OpenApiDocumentTests. .StartAndStopAreSaidTests.
  .ExportLogLinesActionTests. .BroadcasterRelayTests. .HybridcastRelayTests. .ServiceCollectionExtensionsTests.'

usage() {
  echo "usage: $0 jobs | version-readers | parts <job> | projects <job> <part> | configuration <job> <part> | filter <job> <part> | run <job> <part>" >&2
  exit 2
}

parts() {
  case "$1" in
    unit) printf '%s\n' rules infrastructure ;;
    feature) seq 1 "${FEATURE_SHARDS}" ;;
    db-integration) printf '%s\n' infrastructure schema schema-and-services ;;
    material) printf '%s\n' 1 2 3 ;;
    scale) echo all ;;
    *) echo "no job runs tests under the name $1" >&2; exit 1 ;;
  esac
}

projects() {
  case "$1 $2" in
    'unit rules') names='Architecture Broadcast Conventions Domain' ;;
    'unit infrastructure') names='Api Db Infrastructure' ;;
    'feature '*) names='Api' ;;
    'db-integration infrastructure') names='Infrastructure' ;;
    'db-integration schema') names='Db' ;;
    'db-integration schema-and-services') names='Api Db' ;;
    'material '*) names='Infrastructure' ;;
    'scale all') names='Domain Infrastructure' ;;
    'version all') names='Api Architecture Infrastructure' ;;
    *) echo "the job $1 has no part $2" >&2; exit 1 ;;
  esac

  for name in ${names}; do
    echo "tests/Carina.${name}.Tests/Carina.${name}.Tests.csproj"
  done
}

configuration() {
  case "$1" in
    unit) echo Release ;;
    *) echo Debug ;;
  esac
}

named() {
  joined=""

  for name in "$@"; do
    joined="${joined:+${joined}|}FullyQualifiedName~${name}"
  done

  echo "${joined}"
}

not_named() {
  joined=""

  for name in "$@"; do
    joined="${joined:+${joined}&}FullyQualifiedName!~${name}"
  done

  echo "${joined}"
}

filter() {
  case "$1 $2" in
    'unit '*) echo "${UNIT}" ;;
    'feature '*)
      FEATURE_FILTER="${FEATURE}" FEATURE_PROJECT="$(projects feature "$2")" \
        "$(dirname "$0")/feature-shard.sh" "$2" "${FEATURE_SHARDS}"
      ;;
    'db-integration infrastructure') echo "${DB_INTEGRATION}" ;;
    'db-integration schema') echo "(${DB_INTEGRATION})&($(named ${SCHEMA_AREAS}))" ;;
    'db-integration schema-and-services') echo "(${DB_INTEGRATION})&($(not_named ${SCHEMA_AREAS}))" ;;
    'material 1') echo "(${MATERIAL})&($(named ${MATERIAL_FIRST}))" ;;
    'material 2') echo "(${MATERIAL})&($(named ${MATERIAL_SECOND}))" ;;
    'material 3') echo "(${MATERIAL})&($(not_named ${MATERIAL_FIRST} ${MATERIAL_SECOND}))" ;;
    'scale all') echo "${SCALE}" ;;
    'version all') echo "FullyQualifiedName~Carina.Architecture.Tests.|$(named ${VERSION_READERS})" ;;
    *) echo "the job $1 has no part $2" >&2; exit 1 ;;
  esac
}

run() {
  chosen="$(projects "$1" "$2")"
  selected="$(filter "$1" "$2")"
  built="$(configuration "$1")"
  held="$(mktemp -d)"
  trap 'rm -rf "${held}"' EXIT

  solution="${held}/part.slnf"
  # アナライザーは checks と format が同じコミットで動かす。
  settings="-c ${built} -p:RunAnalyzers=false"

  printf '{"solution":{"path":"%s/Carina.slnx","projects":[%s]}}\n' "${PWD}" \
    "$(for project in ${chosen}; do printf '"%s"\n' "${project}"; done | paste -sd, -)" > "${solution}"

  # version は checks の中で、checks がビルドしたものをそのまま試す。
  if [ "$1" != version ]; then
    dotnet build "${solution}" ${settings}
  fi

  { dotnet test "${solution}" --no-build ${settings} --filter "${selected}" --logger trx --results-directory results \
    || echo failed > "${held}/failed"; } | tee "${held}/log"

  if [ -e "${held}/failed" ]; then
    exit 1
  fi

  passed="$(sed -n 's/.*Passed: *\([0-9]\+\).*/\1/p' "${held}/log" | awk '{ total += $1 } END { print total + 0 }')"

  if [ "${passed}" -lt 1 ]; then
    echo "the filter ran ${passed} tests: dotnet test exits 0 when a filter matches nothing, so this job would be green having verified nothing" >&2
    exit 1
  fi

  echo "${passed} tests ran in the part $2 of the job $1."
}

[ "$#" -ge 1 ] || usage

case "$1 $#" in
  'jobs 1') printf '%s\n' unit feature db-integration material scale ;;
  'version-readers 1') printf '%s\n' ${VERSION_READERS} | tr -d . ;;
  'parts 2') parts "$2" ;;
  'projects 3') projects "$2" "$3" ;;
  'configuration 3') configuration "$2" ;;
  'filter 3') filter "$2" "$3" ;;
  'run 3') run "$2" "$3" ;;
  *) usage ;;
esac
