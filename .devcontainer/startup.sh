#!/usr/bin/env bash
set -euo pipefail

readonly jellyfin_tag="v12.4"
readonly workspace_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
readonly checkout_root="$workspace_root/.devcontainer/deps"
readonly jellyfin_repo="$checkout_root/jellyfin"
readonly web_repo="$checkout_root/jellyfin-web"

mkdir -p "$checkout_root"

checkout_tag() {
    local repository_url="$1"
    local repository_path="$2"
    local previous_commit=""
    local target_commit

    if [[ -d "$repository_path/.git" ]]; then
        if [[ -n "$(git -C "$repository_path" status --porcelain --untracked-files=normal)" ]]; then
            printf 'Refusing to overwrite local changes in %s\n' "$repository_path" >&2
            return 1
        fi

        previous_commit="$(git -C "$repository_path" rev-parse HEAD)"
        git -C "$repository_path" fetch --depth 1 origin "+refs/tags/${jellyfin_tag}:refs/tags/${jellyfin_tag}"
        target_commit="$(git -C "$repository_path" rev-parse "refs/tags/${jellyfin_tag}^{commit}")"
        git -C "$repository_path" checkout --detach "$target_commit"
    elif [[ -e "$repository_path" ]]; then
        printf 'Expected a Git checkout at %s, but that path already exists.\n' "$repository_path" >&2
        return 1
    else
        git clone --depth 1 --branch "$jellyfin_tag" "$repository_url" "$repository_path"
        target_commit="$(git -C "$repository_path" rev-parse HEAD)"
    fi

    CHECKOUT_CHANGED=false
    if [[ "$previous_commit" != "$target_commit" ]]; then
        CHECKOUT_CHANGED=true
    fi
}

checkout_tag https://github.com/jellyfin/jellyfin.git "$jellyfin_repo"
server_checkout_changed="$CHECKOUT_CHANGED"
checkout_tag https://github.com/jellyfin/jellyfin-web.git "$web_repo"
web_checkout_changed="$CHECKOUT_CHANGED"

server_output="$jellyfin_repo/Jellyfin.Server/bin/Debug/net10.0/jellyfin.dll"
if [[ "$server_checkout_changed" == true || ! -f "$server_output" ]]; then
    dotnet build "$jellyfin_repo/Jellyfin.Server/Jellyfin.Server.csproj" --configuration Debug
else
    printf 'Jellyfin checkout is unchanged; skipping server build.\n'
fi

if [[ "$web_checkout_changed" == true || ! -f "$web_repo/dist/index.html" ]]; then
    cd "$web_repo"
    npm ci
    npm run build:development
else
    printf 'jellyfin-web checkout is unchanged; skipping web build.\n'
fi