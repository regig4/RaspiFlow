#!/bin/bash
# Takes photos from several cameras and sends them to RaspiFlow. Run it on the Mac.
#
#   bash scripts/cameras.sh mac
#   bash scripts/cameras.sh mac android=http://ADDRESS:8080/shot.jpg wjg=rtsp://ADDRESS:554/...
#
# A bare name is the Mac's built-in camera, name=http... is a single photo from a URL,
# name=rtsp... is one frame of a stream. Names allow a-z, 0-9 and _.
#
# Pauses while the retained MQTT message on raspiflow/cameras/enabled is OFF.
URL=${RASPIFLOW_URL:-https://localhost:7026/label-image}
INTERVAL=${INTERVAL:-60}
SWITCH_URL=${SWITCH_URL:-mqtt://raspberrypi.local/raspiflow/cameras/enabled}

[ $# -gt 0 ] || { sed -n '2,10p' "$0" | cut -c3-; exit 1; }
TMP=$(mktemp -d) || exit 1
trap 'rm -rf "$TMP"' EXIT
trap 'exit 0' INT TERM

take_photo() { # source file
  case $1 in
    "")               imagesnap -q -w 2 "$2" ;;
    http://*|https://*) curl -sSf --max-time 10 -o "$2" "$1" ;;
    rtsp://*)         ffmpeg -nostdin -loglevel error -rtsp_transport tcp -timeout 10000000 -i "$1" -frames:v 1 -y "$2" ;;
    *)                echo "unknown source: $1" >&2; return 1 ;;
  esac
}

cameras_off() { curl -s -m 2 "$SWITCH_URL" | grep -aq OFF; }

while true; do
  if cameras_off; then
    echo "$(date +%T) cameras are off"
    sleep "$INTERVAL" & wait $!
    continue
  fi
  for camera in "$@"; do
    name=${camera%%=*}
    source=; [ "$camera" = "$name" ] || source=${camera#*=}
    photo="$TMP/$name.jpg"
    rm -f "$photo"
    if error=$(take_photo "$source" "$photo" 2>&1) && [ -s "$photo" ]; then
      command -v sips >/dev/null && sips -Z 1280 "$photo" >/dev/null 2>&1
      response=$(curl -sSk --max-time 180 -F "image=@$photo" -F "camera=$name" "$URL" 2>&1)
      echo "$(date +%T) [$name] ${response:0:300}"
    else
      echo "$(date +%T) [$name] no photo: ${error:-empty file}"
    fi
  done
  sleep "$INTERVAL" & wait $!
done
