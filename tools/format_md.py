#!/usr/bin/env python3
"""Turn captured BowieKeyData rows into MD-key lines.

Reads TSV on stdin: <type>\t<keyId>\t<keyBase64>\t<encodedId>\t<deviceName>
Writes one `MD-<keyId:08X>-00000000:<32-hex-upper>` line per MOBILE_DATA key,
grouped and commented by device.
"""
import sys, base64, binascii

rows = []
for line in sys.stdin:
    line = line.rstrip("\n")
    if not line:
        continue
    parts = line.split("\t")
    if len(parts) < 5:
        continue
    rows.append(parts[:5])

by_dev = {}
for typ, key_id, key_b64, enc, name in rows:
    by_dev.setdefault((enc, name), []).append((typ, key_id, key_b64))

if not by_dev:
    print("# no keys captured", file=sys.stderr)
    sys.exit(1)

for (enc, name), keys in by_dev.items():
    print(f"# device {name} (encodedId {enc})")
    for typ, key_id, key_b64 in keys:
        try:
            kid = int(key_id)
            raw = base64.b64decode(key_b64)
            hexkey = binascii.hexlify(raw).decode().upper()
        except Exception as e:  # noqa
            print(f"#   skipped {typ} keyId={key_id}: {e}")
            continue
        if typ == "MOBILE_DATA":
            print(f"MD-{kid:08X}-00000000:{hexkey}")
        else:
            print(f"#   {typ} keyId={kid} ({kid:08X}) key={hexkey}")
    print()
