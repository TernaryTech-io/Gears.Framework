#!/usr/bin/env bash
# Builds, packs and publishes one project. Used by the workflows of Gears.Framework and of every provider.
#
#   eng/publish.sh gitea <project.csproj> [more.csproj...]   needs PACKAGES_TOKEN, and RELEASE_TOKEN (below)
#   eng/publish.sh nuget <project.csproj> [more.csproj...]   needs NUGET_API_KEY
#
# The first project sets the version, and any others are published with it at the same one.
#
# Gears.Framework and the providers are released together, at the same version
#   A release of Gears.Framework starts every provider's build, and each publishes at the framework's version.
#   A provider's change on main can't have a version of its own, so its build starts a release of
#   Gears.Framework, which brings every package to the next version.
#   Starting another repository's build needs a Gitea token that can write to repositories: RELEASE_TOKEN,
#   or PACKAGES_TOKEN when that isn't set.
#
# Versions
#   gitea  For Gears.Framework, the next version after the highest release in the feed (or VersionPrefix, if that is higher):
#          main raises the patch (0.1.0 -> 0.1.1) and tags the commit v0.1.1; any other branch is a
#          prerelease of that version, numbered per branch (0.1.1-feature-x.1, then .2).
#          For a new minor or major, raise VersionPrefix: 0.5.0 makes the next release 0.5.1.
#          For a provider, main takes the version of the latest Gears.Framework release. Its other branches
#          are numbered like Gears.Framework's.
#   nuget  The version in the tag, so nuget.org gets the same number as Gitea.
#
# A provider is built against the Gears.Framework package already in the same feed: the release of the same
# version (on nuget.org it waits for it), or for a branch build, the latest release or the latest build of
# Gears.Framework's branch of the same name if that is newer.
set -euo pipefail
shopt -s inherit_errexit   # without it, a failure inside $(...) would not stop the script

# .NET needs ICU, which some runner images leave out.
ldconfig -p 2>/dev/null | grep libicuuc >/dev/null || export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true

# The providers a release of Gears.Framework starts: each is a repository and its project's name.
providers=(Gears.Data.{Cosmos,Csv,DuckDb,LiteDb,MongoDb,MsSql,MySql,PgSql,Snowflake,Spreadsheet,Sqlite})

die() { echo "::error::$*" >&2; exit 1; }

target=${1:?usage: publish.sh gitea|nuget project.csproj}
project=${2:?usage: publish.sh gitea|nuget project.csproj}
others=("${@:3}")
for file in "$project" "${others[@]}"; do [ -f "$file" ] || die "$file doesn't exist."; done
root=$(cd "$(dirname "$0")/.." && pwd)
repo=$(cd "$(dirname "$project")" && git rev-parse --show-toplevel)
id=$(basename "$project" .csproj)
out=$root/artifacts/packages
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

case $target in
  gitea)
    key=${PACKAGES_TOKEN:-}; [ -n "$key" ] || die "The PACKAGES_TOKEN secret isn't set."
    feed="$GITHUB_SERVER_URL/api/packages/$GITHUB_REPOSITORY_OWNER/nuget"
    source="$feed/index.json"; packages="$feed/package"
    [ "$GITHUB_REF_NAME" = main ] && release=true || release=false
    repos="$GITHUB_SERVER_URL/api/v1/repos/$GITHUB_REPOSITORY_OWNER"; starter=${RELEASE_TOKEN:-$key} ;;
  nuget)
    key=${NUGET_API_KEY:-}; [ -n "$key" ] || die "The NUGET_API_KEY secret isn't set."
    source="https://api.nuget.org/v3/index.json"; packages="https://api.nuget.org/v3-flatcontainer"
    release=true ;;
  *) die "Unknown target '$target'." ;;
esac

# Every version of a package in the feed, prereleases included. Anything but "found" or "not found" stops the build,
# so an unreachable feed is never mistaken for an empty one.
versions() {
  local reply status
  reply=$(curl -sS --retry 3 -w '\n%{http_code}' "$packages/${1,,}/index.json")
  status=${reply##*$'\n'}
  case $status in
    200) grep -oE '"[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?"' <<<"$reply" | tr -d '"' || true ;;
    404) ;;
    *) die "Reading $1's versions from $packages failed with HTTP $status." ;;
  esac
}

releases() { grep -E '^[0-9]+\.[0-9]+\.[0-9]+$' || true; }

# The highest version. sort -V alone puts 0.1.1-feature-x.1 after 0.1.1, but it puts 0.1.1~feature-x.1 before it.
highest() { sed 's/-/~/' | sort -V | tail -n 1 | sed 's/~/-/'; }

# Calls Gitea's API for a repository's publish workflow, and prints the HTTP status.
workflow() {
  curl -sS --retry 3 -o /dev/null -w '%{http_code}' -H "Authorization: token $starter" \
    "${@:3}" "$repos/$1/actions/workflows/publish.yml$2" || true
}

# Starts a repository's publish workflow on main.
start() {
  local status
  status=$(workflow "$1" /dispatches -H 'Content-Type: application/json' -d '{"ref":"refs/heads/main"}')
  case $status in
    200|204) echo "Started $1's build." ;;
    *) echo "::error::Starting $1's build failed with HTTP $status." >&2; return 1 ;;
  esac
}

# The branch as a prerelease label: feature/My_Thing -> feature-my-thing. A label of only digits gets a
# letter, since 007 isn't a valid one.
label=$(tr '[:upper:]' '[:lower:]' <<<"${GITHUB_REF_NAME:-}" | sed -E 's/[^a-z0-9]+/-/g; s/^-+//' \
  | cut -c1-30 | sed -E 's/-+$//; s/^([0-9]*)$/b\1/')

next_version() {
  local published prefix major minor patch next last
  published=$(versions "$id")
  prefix=$(dotnet msbuild "$project" -getProperty:VersionPrefix | tr -d '[:space:]')
  # available: Gears.Framework's versions, for a provider.
  IFS=. read -r major minor patch < <(printf '%s\n' $published ${available:-} "$prefix" | releases | sort -V | tail -n 1)
  next="$major.$minor.$((patch + 1))"
  if $release; then echo "$next"; return; fi
  next+="-$label"
  last=$(sed -nE "s/^$next\.([0-9]+)$/\1/p" <<<"$published" | sort -n | tail -n 1)
  echo "$next.$((${last:-0} + 1))"
}

if [ "$target" = nuget ]; then
  git -C "$repo" merge-base --is-ancestor HEAD origin/main || die "This commit isn't on main."
  # A commit has a tag for every version it was released at, so the one that started this build comes first.
  version=$(git -C "$repo" tag --points-at HEAD | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' | sort -V || true)
  if grep -qxF "${GITHUB_REF_NAME:-}" <<<"$version"; then version=$GITHUB_REF_NAME; else version=$(tail -n 1 <<<"$version"); fi
  [ -n "$version" ] || die "This commit has no release tag (v0.1.1). Gitea's main build adds it."
  version=${version#v}
fi

properties=(-p:ContinuousIntegrationBuild=true)
if [ "$id" != Gears.Framework ]; then
  available=$(versions Gears.Framework)
  if [ "$target" = nuget ]; then
    # Both are published at about the same time, and nuget.org takes some minutes to list a new version.
    framework=$version
    for ((waited = 0; ; waited++)); do
      grep -qxF "$framework" <<<"$available" && break
      [ "$waited" -lt "${FRAMEWORK_WAIT_MINUTES:-45}" ] || die "Gears.Framework $framework isn't on nuget.org. Publish it first, then run this again."
      echo "Waiting for Gears.Framework $framework to be on nuget.org"
      sleep 60
      available=$(versions Gears.Framework)
    done
  else
    framework=$({ releases <<<"$available"
      $release || grep -E "^[0-9.]+-$label\.[0-9]+$" <<<"$available" || true; } | highest)
    [ -n "$framework" ] || die "No Gears.Framework release$($release || echo " or $label build") is in the feed yet. Publish it first, then run this again."
  fi
  echo "Building against Gears.Framework $framework"
  properties+=("-p:GearsFrameworkVersion=$framework")
  if [ "$target" = gitea ]; then
    # Gears.Framework comes only from Gitea, and everything else only from nuget.org.
    cat > "$work/nuget.config" <<XML
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="gitea" value="$source" allowInsecureConnections="true" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
    <packageSource key="gitea"><package pattern="Gears.Framework" /></packageSource>
  </packageSourceMapping>
</configuration>
XML
    # NuGet remembers a feed's versions for 30 minutes, which would hide one that was just published.
    properties+=("-p:RestoreConfigFile=$work/nuget.config" -p:RestoreNoHttpCache=true)
  fi
fi

pack() {
  local file
  rm -rf "$out"
  for file in "$project" "${others[@]}"; do
    dotnet pack "$file" -c Release -o "$out" "-p:Version=$1" "${properties[@]}"
  done
}

if [ "$target" = nuget ]; then
  pack "$version"
  # Pushes the .snupkg beside it too. A version that's already there is skipped, so this can be run again.
  for file in "$project" "${others[@]}"; do
    dotnet nuget push "$out/$(basename "$file" .csproj).$version.nupkg" --source "$source" --api-key "$key" --skip-duplicate
  done
  echo "Published $id $version to nuget.org"
  exit
fi

# Before a release that starts the providers' builds: the token has to reach all of them.
if $release && [ "$id" = Gears.Framework ]; then
  for provider in "${providers[@]}"; do
    status=$(workflow "$provider" "")
    [ "$status" = 200 ] || die "Nothing was published: reading $provider's publish workflow failed with HTTP $status. Set the RELEASE_TOKEN secret to a Gitea token that can write to repositories."
  done
fi

# Two builds at once can pick the same version. The feed takes only the first, so the other picks again.
for attempt in 1 2 3 4 5; do
  if $release && [ "$id" != Gears.Framework ]; then
    published=$(versions "$id")
    if grep -qxF "$framework" <<<"$published"; then
      if [ "${GITHUB_EVENT_NAME:-}" != push ]; then
        echo "$id $framework is already published."
        exit
      fi
      echo "$id $framework is already published, so this change needs a release of Gears.Framework."
      start Gears.Framework || die "This change isn't released. Run Gears.Framework's publish workflow on main to release it."
      exit
    fi
    [ "$({ releases <<<"$published"; echo "$framework"; } | highest)" = "$framework" ] \
      || die "$id has a higher release than Gears.Framework $framework. Raise VersionPrefix in Gears.Framework to at least that version."
    version=$framework
  else
    version=$(next_version)
  fi
  pack "$version"
  if dotnet nuget push "$out/$id.$version.nupkg" --source "$source" --api-key "$key" --no-symbols --allow-insecure-connections; then
    dotnet nuget push "$out/$id.$version.snupkg" --source "$source" --api-key "$key" --allow-insecure-connections \
      || echo "::warning::The symbols for $id $version weren't published."
    for file in "${others[@]}"; do
      other=$(basename "$file" .csproj)
      dotnet nuget push "$out/$other.$version.nupkg" --source "$source" --api-key "$key" --no-symbols --allow-insecure-connections \
        || die "$id $version was published, but $other wasn't. Run this again to publish both at the next version."
      dotnet nuget push "$out/$other.$version.snupkg" --source "$source" --api-key "$key" --allow-insecure-connections \
        || echo "::warning::The symbols for $other $version weren't published."
    done
    if $release; then
      git -C "$repo" tag "v$version"
      git -C "$repo" push origin "v$version"
    fi
    echo "Published $id $version to $source"
    if $release && [ "$id" = Gears.Framework ]; then
      failed=()
      for provider in "${providers[@]}"; do start "$provider" || failed+=("$provider"); done
      [ ${#failed[@]} = 0 ] || die "$id $version was published, but these builds weren't started: ${failed[*]}. Run their publish workflow on main."
    fi
    exit
  fi
  taken=$(versions "$id")
  grep -qxF "$version" <<<"$taken" || die "Publishing $id $version failed."
  echo "$id $version was just published by another build; trying the next version."
done
die "Couldn't get a free version for $id."
