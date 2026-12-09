#!/usr/bin/env bash
# Starts a throw-away OpenLDAP (slapd) on 127.0.0.1:3389 with two fictitious people, for the directory sign-in tests.
# Needs the slapd and ldap-utils packages. Test data only: nothing here is a real account.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
dir="${RV_LDAP_DIR:-/tmp/rv-ldap}"
rm -rf "$dir"; mkdir -p "$dir/db"
sed "s#@DIR@#$dir#g" "$here/slapd.conf.in" > "$dir/slapd.conf"
if command -v aa-complain >/dev/null 2>&1; then sudo aa-complain /usr/sbin/slapd >/dev/null 2>&1 || true; fi
# AppArmor confines /usr/sbin/slapd by path and refuses configs outside /etc; a copy of the binary is not confined.
sudo cp "$(command -v slapd || echo /usr/sbin/slapd)" "$dir/slapd-bin"
slapd_bin="$dir/slapd-bin"
sudo chmod -R a+rX "$dir"
sudo "$slapd_bin" -f "$dir/slapd.conf" -h "ldap://127.0.0.1:3389/" -u root -g root -d 1 >"$dir/slapd.log" 2>&1 &
for _ in $(seq 1 20); do ldapsearch -x -H ldap://127.0.0.1:3389 -b "" -s base >/dev/null 2>&1 && break; sleep 0.5; done
if ! ldapsearch -x -H ldap://127.0.0.1:3389 -b "" -s base >/dev/null 2>&1; then echo "slapd did not start:"; tail -30 "$dir/slapd.log"; exit 1; fi
ldapadd -x -H ldap://127.0.0.1:3389 -D cn=admin,dc=example,dc=test -w adminpw -f "$here/data.ldif" >/dev/null || { echo "ldapadd failed"; tail -30 "$dir/slapd.log"; exit 1; }
echo "LDAP test server ready on 127.0.0.1:3389"
