#!/usr/bin/env bash
set -euo pipefail

app_directory=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
executable="${app_directory}/SkyCD.App"
if [[ ! -x "$executable" ]]; then
  printf 'SkyCD executable not found or not executable: %s\n' "$executable" >&2
  exit 1
fi

# Escape Exec quoting first, then escape the resulting desktop-entry string.
exec_value=${executable//\\/\\\\}
exec_value=${exec_value//\"/\\\"}
exec_value=${exec_value//\$/\\\$}
exec_value=${exec_value//\`/\\\`}
exec_value=${exec_value//%/%%}
exec_value=${exec_value//\\/\\\\}
exec_value=${exec_value//$'\n'/\\n}
exec_value=${exec_value//$'\r'/\\r}
exec_value=${exec_value//$'\t'/\\t}

applications_directory="${XDG_DATA_HOME:-${HOME}/.local/share}/applications"
mkdir -p -- "$applications_directory"
entry=$(mktemp "${applications_directory}/.skycd.XXXXXX")
trap 'rm -f -- "$entry"' EXIT
cat > "$entry" <<EOF
[Desktop Entry]
Type=Application
Name=SkyCD
Exec=env -- "${exec_value}"
Terminal=false
Categories=Utility;
EOF
mv -f -- "$entry" "${applications_directory}/org.skycd.SkyCD.desktop"
