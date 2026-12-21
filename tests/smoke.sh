#!/usr/bin/env bash
# Smoke test of the HTTP/pairing layer under Mono (media and audio are Windows-only and report "nothing").
# Usage: ./build.sh && tests/smoke.sh
set -uo pipefail
cd "$(dirname "$0")/.."
export HOME=$(mktemp -d)   # fresh %APPDATA% equivalent
mono build/Tapeloop.exe --headless & PID=$!
trap 'kill $PID 2>/dev/null' EXIT
L=http://127.0.0.1:47811
LAN=http://$(hostname -I | awk '{print $1}'):47811
for i in $(seq 50); do curl -s -o /dev/null $L/ && break; sleep 0.2; done
fail=0
check() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1 (got $2, want $3)"; fail=1; fi; }
code() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
H='X-Tapeloop: 1'
J=$(mktemp)

check "index public"               $(code $L/) 200
check "index is html"            "$(curl -s -o /dev/null -D - $L/ | grep -i '^content-type' | grep -c text/html)" 1
check "CSP header"                 "$(curl -sI $L/ | grep -ci 'content-security-policy')" 1
check "state needs pairing"        $(code $L/api/state) 401
check "pair page only local"       $(code $LAN/pair.html) 404
check "pairinfo only local"        $(code $LAN/api/pairinfo) 404
check "DNS rebinding blocked"    $(code -H "Host: evil.example:47811" $L/api/pairinfo) 421
check "rebinding on static"      $(code -H "Host: evil.example" $L/) 421
check "pair page local"            $(code $L/pair.html) 200
check "pairinfo has network flag" "$(curl -s $L/api/pairinfo | grep -c publicNet)" 1
check "pair without header"        $(code -X POST -d "" "$L/api/pair?code=000000") 403
PIN=$(curl -s $L/api/pairinfo | python3 -c 'import sys,json;print(json.load(sys.stdin)["code"])')
WRONG=$(printf '%06d' $(( (10#$PIN + 1) % 1000000 )))
for i in 1 2 3 4; do code -X POST -d "" -H "$H" "$LAN/api/pair?code=$WRONG" >/dev/null; done
check "5th wrong guess rejected"   $(code -X POST -d "" -H "$H" "$LAN/api/pair?code=$WRONG") 403
check "code dead after 5 misses"   $(code -X POST -d "" -H "$H" "$LAN/api/pair?code=$PIN") 403
PIN=$(curl -s $L/api/pairinfo | python3 -c 'import sys,json;print(json.load(sys.stdin)["code"])')
check "pair with right code"       $(code -c $J -X POST -d "" -H "$H" "$LAN/api/pair?code=$PIN") 204
check "cookie HttpOnly+Strict"     "$(grep -c '#HttpOnly_' $J)" 1
check "code is single-use"         $(code -X POST -d "" -H "$H" "$LAN/api/pair?code=$PIN") 403
check "state with cookie"          $(code -b $J $LAN/api/state) 200
check "state body"                 "$(curl -s -b $J $LAN/api/state | sed 's/"pc":"[^"]*"/"pc":"X"/')" '{"hasMedia":false,"vol":null,"appVol":null,"pc":"X"}'
check "cmd without header"         $(code -b $J -X POST -d "" "$LAN/api/cmd?a=next") 403
check "cmd unknown action"         $(code -b $J -X POST -d "" -H "$H" "$LAN/api/cmd?a=rm") 400
check "cmd no media"               $(code -b $J -X POST -d "" -H "$H" "$LAN/api/cmd?a=next") 409
check "forged cookie"              $(code -b 'tl=AAAA' $LAN/api/state) 401
check "unknown path"               $(code --path-as-is -b $J "$LAN/../../etc/passwd") 404
check "unpair without header"    $(code -b $J -X POST -d "" "$LAN/api/unpair") 403
check "unpair"                   $(code -b $J -X POST -d "" -H "$H" "$LAN/api/unpair") 204
check "token dead after unpair"  $(code -b $J $LAN/api/state) 401
check "device list empty after unpair" "$(wc -l < $HOME/.config/Tapeloop/devices.txt)" 0
exit $fail
