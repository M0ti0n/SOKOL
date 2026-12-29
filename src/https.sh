#!/bin/bash
# HTTPS for SOKOL on Linux; "sokol https" runs it. Caddy in front of SOKOL, with the server's own certificate authority (CA).
# The same Caddy and CA as the https.sh of GNEZDO, KOS, SOVA and DETEL, so PCs that already trust them need nothing more.
# SOKOL's part is /etc/caddy/sokol.caddy, pulled in by one "import" line in /etc/caddy/Caddyfile; nothing else in there is changed.
# If GNEZDO's https.sh is run again later (it writes the whole Caddyfile anew), run "sokol https" again too.
#   PORT: where SOKOL answers   HTTPS_PORT   NAMES: names and addresses of this server   CA_OUT: where SOKOL gives the certificate from
#   HTTPS_OFF=1: takes everything of SOKOL out again
set -euo pipefail
CADDYFILE=/etc/caddy/Caddyfile
SITE=/etc/caddy/sokol.caddy
CA_SRC=/var/lib/caddy/.local/share/caddy/pki/authorities/local/root.crt
CA_WEB=/var/www/sokol-ca
CA_SYS=/usr/local/share/ca-certificates/caddy-local-root.crt
OURS='# Caddy for SOKOL'
cd /tmp

if [ "${HTTPS_OFF:-}" = 1 ]; then
  [ -f $SITE ] || exit 0
  if [ -f $CADDYFILE ]; then sed -i '/^# SOKOL (sokol https)$/d; \#^import /etc/caddy/sokol.caddy$#d' $CADDYFILE; fi
  rm -f $SITE
  # a Caddyfile that we made, and that nobody else uses now
  if grep -qs "^$OURS" $CADDYFILE && ! grep -q '^import' $CADDYFILE; then
    if [ -f $CADDYFILE.orig ]; then mv $CADDYFILE.orig $CADDYFILE; else rm -f $CADDYFILE; fi
  fi
  grep -qs "$CA_WEB" $CADDYFILE || rm -rf $CA_WEB
  if [ -f $CADDYFILE ]; then systemctl reload-or-restart caddy || true; else systemctl stop caddy || true; fi
  exit 0
fi

SITES=$(for n in $NAMES; do printf 'https://%s:%s, ' "$n" "$HTTPS_PORT"; done | sed 's/, $//')
echo "Pripravljam Caddy ..."
if ! command -v caddy >/dev/null || ! command -v curl >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive NEEDRESTART_SUSPEND=1
  if ! { apt-get update -q && apt-get install -y -q caddy curl; } > /tmp/sokol-caddy.log 2>&1; then
    tail -5 /tmp/sokol-caddy.log; echo "NAPAKA: programa Caddy ni bilo mogoče namestiti. Strežnik zanj potrebuje internet."; exit 1
  fi
fi

SAVED=$(mktemp -d); trap 'rm -rf "$SAVED"' EXIT
for f in $CADDYFILE $SITE; do [ ! -f $f ] || cp $f "$SAVED/"; done
cat > $SITE <<CADDY
# SOKOL over HTTPS (sokol https): a certificate from the server's own CA, as GNEZDO, KOS, SOVA and DETEL
$SITES {
	tls internal
	reverse_proxy 127.0.0.1:$PORT
}
CADDY
# The other apps go through the same Caddy: when something is wrong, everything is as it was
put_back() { for f in $CADDYFILE $SITE; do if [ -f "$SAVED/$(basename $f)" ]; then cp "$SAVED/$(basename $f)" $f; else rm -f $f; fi; done; }
if ! grep -qs local_certs $CADDYFILE; then
  # no HTTPS of another app on this server: a Caddyfile of our own, which also hands out the certificate as the others do
  [ ! -f $CADDYFILE ] || [ -f $CADDYFILE.orig ] || cp $CADDYFILE $CADDYFILE.orig
  HTTP_SITES=$(for n in $NAMES; do printf 'http://%s, ' "$n"; done | sed 's/, $//')
  cat > $CADDYFILE <<CADDY
$OURS (sokol https)
{
	# certificates from the server's own CA (office network, no internet needed)
	local_certs
}

# plain http: the CA certificate for the PCs
$HTTP_SITES {
	handle /ca.crt {
		root * $CA_WEB
		file_server
	}
	handle {
		redir https://{host}:$HTTPS_PORT{uri}
	}
}
CADDY
fi
grep -qxF "import $SITE" $CADDYFILE || printf '\n# SOKOL (sokol https)\nimport %s\n' $SITE >> $CADDYFILE
if ! caddy validate --config $CADDYFILE --adapter caddyfile > "$SAVED/log" 2>&1; then
  tail -5 "$SAVED/log"; put_back
  echo "NAPAKA: nastavitve za Caddy niso veljavne. Vse je ostalo, kot je bilo."; exit 1
fi
systemctl enable -q caddy 2>/dev/null
if ! systemctl reload-or-restart caddy 2>/dev/null; then
  sleep 2
  if ! systemctl reload-or-restart caddy 2>/dev/null && ! systemctl restart caddy 2>/dev/null; then
    journalctl -u caddy -n 6 --no-pager -o cat | cut -c1-300
    put_back; systemctl restart caddy 2>/dev/null || true
    echo "NAPAKA: Caddy se s temi nastavitvami ne zažene. Vse je ostalo, kot je bilo."; exit 1
  fi
fi
for i in $(seq 1 30); do [ -f $CA_SRC ] && break; sleep 1; done
if [ ! -f $CA_SRC ]; then journalctl -u caddy -n 10 --no-pager -o cat; echo "NAPAKA: Caddy ni naredil certifikata."; exit 1; fi
mkdir -p $CA_WEB; cp $CA_SRC $CA_WEB/ca.crt; chmod 644 $CA_WEB/ca.crt
install -m 644 $CA_SRC "$CA_OUT"
# the server itself trusts it too, so that the other apps on it can ask SOKOL over https
if ! cmp -s $CA_SRC $CA_SYS; then install -m 644 $CA_SRC $CA_SYS; update-ca-certificates >/dev/null 2>&1 || true; fi
for i in $(seq 1 30); do
  # one of the names or numbers has to answer; a name is looked for on this server itself
  for n in $NAMES; do
    at=(--resolve "$n:$HTTPS_PORT:127.0.0.1"); [[ ! $n =~ ^[0-9.]+$ ]] || at=()      # a number has to be asked at that number: Caddy chooses the certificate by it
    if curl -fs -m 5 --noproxy '*' --cacert $CA_SRC "${at[@]}" -o /dev/null "https://$n:$HTTPS_PORT/" 2>/dev/null; then exit 0; fi
  done
  sleep 1
done
journalctl -u caddy -n 10 --no-pager -o cat | cut -c1-300
put_back; if [ -f $CADDYFILE ]; then systemctl reload-or-restart caddy 2>/dev/null || true; else systemctl stop caddy || true; fi
echo "NAPAKA: https se ne odziva. Vse je ostalo, kot je bilo."; exit 1
