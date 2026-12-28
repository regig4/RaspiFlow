#!/bin/bash
# Zbiera zdjęcia z kilku kamer i wysyła je do RaspiFlow. Uruchamiaj na Macu.
#
#   bash scripts/kamery.sh mac
#   bash scripts/kamery.sh mac android=http://ADRES:8080/shot.jpg chinska=rtsp://ADRES:554/...
#
# Sama nazwa = kamera wbudowana w Maca, nazwa=http... = pojedyncze zdjęcie z adresu,
# nazwa=rtsp... = klatka ze strumienia. W nazwach: a-z, 0-9 i _.
URL=${RASPIFLOW_URL:-https://localhost:7026/label-image}
CO_ILE=${CO_ILE:-60}

[ $# -gt 0 ] || { sed -n '2,8p' "$0" | cut -c3-; exit 1; }
TMP=$(mktemp -d) || exit 1
trap 'rm -rf "$TMP"' EXIT
trap 'exit 0' INT TERM

zrob_zdjecie() { # adres plik
  case $1 in
    "")               imagesnap -q -w 2 "$2" ;;
    http://*|https://*) curl -sSf --max-time 10 -o "$2" "$1" ;;
    rtsp://*)         ffmpeg -nostdin -loglevel error -rtsp_transport tcp -timeout 10000000 -i "$1" -frames:v 1 -y "$2" ;;
    *)                echo "nie znam takiego adresu: $1" >&2; return 1 ;;
  esac
}

while true; do
  for kamera in "$@"; do
    nazwa=${kamera%%=*}
    adres=; [ "$kamera" = "$nazwa" ] || adres=${kamera#*=}
    foto="$TMP/$nazwa.jpg"
    rm -f "$foto"
    if blad=$(zrob_zdjecie "$adres" "$foto" 2>&1) && [ -s "$foto" ]; then
      command -v sips >/dev/null && sips -Z 1280 "$foto" >/dev/null 2>&1
      odp=$(curl -sSk --max-time 180 -F "image=@$foto" -F "camera=$nazwa" "$URL" 2>&1)
      echo "$(date +%T) [$nazwa] ${odp:0:300}"
    else
      echo "$(date +%T) [$nazwa] brak zdjęcia: ${blad:-pusty plik}"
    fi
  done
  sleep "$CO_ILE" & wait $!
done
