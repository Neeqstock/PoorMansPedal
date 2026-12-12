#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
launcher="$script_dir/$(basename -- "${BASH_SOURCE[0]}")"
url="http://127.0.0.1:27302"

fail() {
    if command -v kdialog >/dev/null 2>&1; then
        kdialog --error "$1" --title "Poor Man's Pedal" || true
    else
        printf "Poor Man's Pedal: %s\n" "$1" >&2
    fi
    exit 1
}

if [[ "${1:-}" == "--install" ]]; then
    [[ "$launcher" != *$'\n'* ]] || fail "The launcher path cannot contain a newline."
    escaped="${launcher//\\/\\\\}"
    escaped="${escaped//\"/\\\"}"
    escaped="${escaped//\$/\\\$}"
    escaped="${escaped//\`/\\\`}"
    escaped="${escaped//%/%%}"
    applications="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
    mkdir -p -- "$applications"
    cat > "$applications/poormanspedal.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Poor Man's Pedal
Comment=Open the phone control surface
Exec=/bin/bash "$escaped"
Icon=applications-multimedia
Terminal=false
Categories=AudioVideo;Audio;
EOF
    if command -v update-desktop-database >/dev/null 2>&1; then
        update-desktop-database "$applications"
    fi
    printf 'Installed %s\n' "$applications/poormanspedal.desktop"
    exit 0
fi

if [[ "${1:-}" == "--daemon" ]]; then
    exec "$PMP_DOTNET" "$script_dir/bin/Release/net9.0/poormanspedald.dll" --midi alsa
fi

[[ $# == 0 ]] || fail "Unknown launcher option: $1"
for command in curl flock systemd-run xdg-open; do
    command -v "$command" >/dev/null 2>&1 || fail "Required command not found: $command"
done

state_dir="${XDG_STATE_HOME:-$HOME/.local/state}/poormanspedal"
mkdir -p -- "$state_dir"
exec 9>"$state_dir/launcher.lock"
flock -w 40 9 || fail "Another launch is taking too long. Please try again."

ready() {
    local state
    state="$(curl --silent --fail --max-time 1 "$url/api/state")" || return 1
    [[ "$state" == *'"accessCode":'* && "$state" == *'"midi":'* && "$state" == *'"regions":'* ]]
}

if ! ready; then
    dll="$script_dir/bin/Release/net9.0/poormanspedald.dll"
    [[ -f "$dll" ]] || fail "The daemon is not built. Build Surface/PoorMansPedal.Daemon in Release mode first."

    local_dotnet="${XDG_DATA_HOME:-$HOME/.local/share}/poormanspedal/dotnet/dotnet"
    if [[ -x "$local_dotnet" ]]; then
        dotnet="$local_dotnet"
    elif command -v dotnet >/dev/null 2>&1; then
        dotnet="$(command -v dotnet)"
    else
        fail "The .NET 9 and ASP.NET Core 9 runtimes are required."
    fi

    run=(/bin/bash "$launcher" --daemon)
    if [[ ! -w /dev/uinput ]]; then
        if command -v sg >/dev/null 2>&1 && id -nG "$(id -un)" | grep -qw input; then
            run=(sg input -c 'exec /bin/bash "$PMP_LAUNCHER" --daemon')
        else
            fail "No permission to use /dev/uinput. Install the uinput rule and add your user to the input group; see the README."
        fi
    fi

    if ! systemd-run --user --quiet --collect --unit=poormanspedal \
        --setenv="PMP_DOTNET=$dotnet" --setenv="PMP_LAUNCHER=$launcher" \
        "${run[@]}" 9>&-; then
        fail "Could not start the user service. Check: journalctl --user -u poormanspedal"
    fi

    for ((attempt = 0; attempt < 300; attempt++)); do
        ready && break
        sleep 0.1
    done
    ready || fail "The server did not start. Check: journalctl --user -u poormanspedal"
fi

state="$(curl --silent --fail --max-time 1 "$url/api/state")" ||
    fail "The server became unreachable."
if [[ "$state" != *'"midi":"Linux ALSA sequencer'* ]]; then
    message="The server is running without ALSA MIDI. Check the MIDI status in Devices."
    if command -v kdialog >/dev/null 2>&1; then
        kdialog --sorry "$message" --title "Poor Man's Pedal" || true
    else
        printf "Poor Man's Pedal: %s\n" "$message" >&2
    fi
fi

xdg-open "$url/" 9>&- || fail "The server is running, but the browser could not be opened."
