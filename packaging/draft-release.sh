#!/usr/bin/env bash
#
# Drafts a GitHub release with the installer and with what the changelog says about its version. Used by the workflow "Release",
# in the top folder of the repository.
#
# Usage: packaging/draft-release.sh FOLDER   (with the installer and SHA256SUMS.txt, as packaging/build.ps1 leaves it)
set -euo pipefail

folder=${1:?folder with the installer}
version=$(sed -n 's/.*<VersionPrefix>\(.*\)<\/VersionPrefix>.*/\1/p' Directory.Build.props)
tag="v$version"
fail() { echo "::error::$1"; exit 1; }

(cd "$folder" && tr -d '\r' < SHA256SUMS.txt | sha256sum --check) || fail "the installer is not the one that was built"
ls "$folder"/PixelDesktopBridge-"$version"-*-setup.exe > /dev/null || fail "there is no installer for version $version"

# The part of the changelog below the heading of this version.
awk -v heading="## $version" '/^## /{inside = index($0, heading) == 1; next} inside' CHANGELOG.md > notes.md
grep -q '[^[:space:]]' notes.md || fail "CHANGELOG.md says nothing about $version"
repository=${GITHUB_REPOSITORY:?}
sed -i -E "s#\]\((docs/[^)]*)\)#](https://github.com/$repository/blob/$tag/\1)#g" notes.md

if gh release view "$tag" > /dev/null 2>&1; then
    fail "there already is a release or a draft for $tag; delete the draft, or raise the version in Directory.Build.props"
fi

options=(--draft --target "${GITHUB_SHA:?}" --title "PixelDesktopBridge $version" --notes-file notes.md)
case $version in 0.*) options+=(--prerelease) ;; esac
gh release create "$tag" "$folder"/* "${options[@]}"
