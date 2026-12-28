#!/bin/bash
# Runs everything RaspiFlow needs on the Mac in one Terminal window: Ollama, Docker,
# the project, the tunnel to the Raspberry Pi and the camera.
#
#   bash scripts/mac.sh install     check the setup and start at every login
#   bash scripts/mac.sh run         start now, in this window; Ctrl+C stops everything
#   bash scripts/mac.sh uninstall   stop starting at login
#
# It opens in Terminal rather than hidden, because macOS grants camera access per app.
REPO=$(cd "$(dirname "$0")/.." && pwd)
PI=${PI:-bartek@raspberrypi.local}
CAMERAS=${CAMERAS:-mac}
PORT=7026
SUPPORT="$HOME/Library/Application Support/RaspiFlow"
LAUNCHER="$SUPPORT/RaspiFlow.command"
AGENT="$HOME/Library/LaunchAgents/com.raspiflow.start.plist"
LOGS="$HOME/Library/Logs/RaspiFlow"
export PATH="$PATH:/opt/homebrew/bin:/usr/local/bin:/usr/local/share/dotnet:$HOME/.dotnet"

say() { echo "$(date +%T) $*"; }
ssh_works() { ssh -o BatchMode=yes -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new "$PI" true 2>/dev/null; }
port_open() { nc -z localhost "$1" >/dev/null 2>&1; }

keep_running() { # name command...
  name=$1; shift
  while true; do
    "$@" >>"$LOGS/$name.log" 2>&1
    say "$name zakończył działanie, ponawiam za 15 s (szczegóły: $LOGS/$name.log)"
    sleep 15
  done
}

install() {
  for tool in ollama docker dotnet imagesnap; do
    command -v $tool >/dev/null || { echo "Nie widzę programu: $tool"; exit 1; }
  done
  if ! ssh_works; then
    echo "Tunel musi się łączyć z Pi bez hasła. Zaraz dodam klucz, Pi zapyta o hasło ostatni raz."
    ls "$HOME"/.ssh/id_*.pub >/dev/null 2>&1 || ssh-keygen -t ed25519 -N "" -f "$HOME/.ssh/id_ed25519"
    ssh-copy-id "$PI"
    ssh_works || { echo "Dalej nie łączy się bez hasła. Autostart niezainstalowany."; exit 1; }
  fi
  mkdir -p "$SUPPORT" "$(dirname "$AGENT")"
  printf '#!/bin/bash\nPI=%q CAMERAS=%q exec bash %q run\n' "$PI" "$CAMERAS" "$REPO/scripts/mac.sh" >"$LAUNCHER"
  chmod +x "$LAUNCHER"
  cat >"$AGENT" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>com.raspiflow.start</string>
  <key>ProgramArguments</key><array>
    <string>/usr/bin/open</string><string>-a</string><string>Terminal</string>
    <string>$LAUNCHER</string>
  </array>
  <key>RunAtLoad</key><true/>
</dict></plist>
PLIST
  echo "Gotowe. RaspiFlow wystartuje przy każdym logowaniu na Maca."
  echo "Żeby uruchomić teraz: zamknij stare okna z Ollamą, projektem, tunelem i kamerą, a potem wpisz:"
  echo "  open \"$LAUNCHER\""
}

uninstall() {
  rm -f "$AGENT" "$LAUNCHER"
  echo "Autostart usunięty. Działające okno zatrzymasz przez Ctrl+C."
}

stop_all() {
  trap '' INT TERM HUP
  echo; say "Zatrzymuję wszystko..."
  kill -TERM 0
  wait
  exit 0
}

run() {
  mkdir -p "$LOGS"
  rm -f "$LOGS"/*.log
  trap stop_all INT TERM HUP

  if port_open 11434; then say "Ollama już działa"; else
    say "Uruchamiam Ollamę"
    keep_running ollama env OLLAMA_HOST=0.0.0.0 ollama serve &
  fi
  caffeinate -i -w $$ &   # no idle sleep while this window is open

  if ! docker info >/dev/null 2>&1; then
    say "Uruchamiam Dockera"
    open -g -a Docker
    until docker info >/dev/null 2>&1; do sleep 3; done
  fi

  if port_open $PORT; then say "Projekt już działa"; else
    say "Uruchamiam projekt (pierwszy raz może potrwać kilka minut)"
    cd "$REPO/RaspberryAzure.AppHost" || exit 1
    keep_running project dotnet run &
  fi
  until port_open $PORT; do sleep 3; done
  say "Projekt gotowy"

  say "Łączę tunel do $PI"
  keep_running tunnel ssh -N -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=30 \
    -o ExitOnForwardFailure=yes -R $PORT:localhost:$PORT "$PI" &

  say "Uruchamiam kamerę. Ctrl+C zatrzymuje wszystko."
  bash "$REPO/scripts/cameras.sh" $CAMERAS &
  wait
}

case "${1:-}" in
  install|run|uninstall) "$1" ;;
  *) sed -n '2,8p' "$0" | cut -c3-; exit 1 ;;
esac
