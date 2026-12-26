# Fitbit MD‑key extractor

Recovers the **MD (mobile‑data / GoldenGate DTLS) pre‑shared keys** for your *own*
Fitbit tracker, so you can talk to the device from your own / open‑source software
instead of the stock app. Output is one line per key, in a simple MD‑key format:

```
MD-<keyId:08X>-00000000:<32-hex-upper>
```

Everything is done against **your own account and your own device**. No Google
credentials are ever handled by these scripts — you type them yourself in the
emulator.

## How it works

Since the Google Health migration, the legacy no‑root key fetch is gone: login is
pure Google‑account (GAIA) and the fitbit bearer is minted on demand and tunnelled
through Google's gRPC proxy, so there is no token sitting on disk to grab. And the
app only fetches a device's keys when it actually connects to it over Bluetooth.

This pipeline sidesteps both problems:

1. You onboard the tracker once, on a **real phone** (normal Bluetooth setup). That
   provisions the keys **cloud‑side** for your account.
2. A **rooted Google‑APIs emulator** (same account) runs the genuine app. We then
   **invoke the app's own authenticated keys fetcher** via Frida — the app does the
   GAIA auth and proxy call for us — and read the parsed key out of memory
   (`BowieKeyData`). No tracker, no Bluetooth, no bearer juggling needed on the
   emulator.

The emulator is used only as a logged‑in "reader" of cloud keys; your phone is
**not** rooted.

## Prerequisites

**`00_setup.sh` installs everything for you, no root** — Android SDK command‑line
tools, `platform-tools`, `emulator`, a local Temurin JRE (only if you have no
`java`), a Python venv with the `frida` CLI, and the matching `frida-server`
binary. It is idempotent and installs under `$SDK_ROOT` (default `~/Android/Sdk`)
and inside this folder (`.venv/`, `frida-server`, `jdk/`).

You only need these on the host first (standard tools, no root):

- `curl`, `unzip`, `tar`, `xz`, and `python3`.
- Access to **`/dev/kvm`** for a fast x86_64 emulator — if you're not in the `kvm`
  group, `00_setup.sh` tells you the one‑time `usermod` command (needs admin once).
- The genuine app's **APK + splits**. `05_pull_apk.sh` pulls them automatically
  from a real phone connected over adb (USB debugging on, app installed), into
  `apk/`. You can also drop them there by hand.

The emulator uses a **Google‑APIs** image (NOT Google **Play**, so `adb root`
works): `system-images;android-35;google_apis;x86_64`, installed by
`10_create_emulator.sh`.

Everything is configurable in `config.sh` (paths, AVD name, image, download URLs).
If `sdkmanager` ever complains about an "SDK XML version", bump
`CMDLINE_TOOLS_URL` there to the current build and re‑run `00_setup.sh`.

## Step 1 — onboard your tracker on a real phone  (you, once)

1. On your phone, open the **Fitbit / Google Health** app.
2. Sign in with the Google account you will also use on the emulator.
3. **Pair/onboard your tracker** the normal way and let it sync.

This is what writes the keys into the cloud. (Already set up on that account? You
can skip this.)

## Step 2 — run the pipeline  (scripted)

```bash
./run.sh
```

…or run the stages individually:

| stage | what it does |
|-------|--------------|
| `00_setup.sh` | install host prerequisites (SDK, emulator, frida, frida-server) |
| `05_pull_apk.sh` | pull the app APKs from a connected real phone (skips if `apk/` exists) |
| `10_create_emulator.sh` | create the rooted AVD (idempotent) |
| `20_boot.sh`            | boot it, `adb root`, push + start `frida-server` |
| `30_install_app.sh`     | install the genuine app (base + splits) |
| `40_login.sh`           | launch the app; **you** sign in with the same account, then press ENTER |
| `50_extract_keys.sh`    | read device `encodedId`s, invoke the fetcher, write `out/md_keys.txt` |

The result is printed and saved to `out/md_keys.txt`. "MobileTrack" (the phone
step‑tracker) is skipped by default; set `KEEP_MOBILETRACK=1` to include it.

## After a factory reset — end the tracker's setup  (optional)

A tracker that was reset still takes the same MD key, but stays on its setup screen and shares no
measurements. The simplest way out is to set it up with the stock app once more; its MD key stays the
same.

This stage does without the stock app on the phone. The tracker waits for a sync with the vendor's
servers: the stock app reads `GET /sync/dump`, sends it on, and writes the servers' answer to
`PUT /sync/response`. Here the emulator's stock app gets the answer instead:

1. Pair the tracker with its MD key in an app that takes part, such as
   [OpenWatch](https://github.com/Hale-MTU/OpenWatch), and open it there.
2. With the phone connected over adb, run `./60_answer_setup.sh`.

It starts the emulator if it is off, has the app on the phone read the request, has the stock app's own
sync client on the emulator get the answer, and has it written to the tracker. Under a minute, with
nothing to tap. Other ways to run it:

```bash
./60_answer_setup.sh --again         # for a tracker already set up: sets its clock
./60_answer_setup.sh REQUEST_FILE    # only the answer, to out/fitbit-setup-answer.bin
./60_answer_setup.sh --check         # checks the stock app's internals, sends nothing
```

- **The request goes to the vendor's servers on your account.** It can hold what the tracker recorded.
- The emulator must be signed in to the account the tracker is on (stages 20-40).
- An answer is good once: after another reset the tracker refuses it. It also seems to set the clock to
  the time it was made, so write it to the tracker soon.
- With several trackers on the account, set `TRACKER_NAME` to the one that was reset.
- An app takes part through a content provider that only adb can reach; the script's first lines
  describe it. Set `SETUP_APPS` to its package.
- Done twice, on a Charge 6: 9-31 KB in, about 90 KB back. `--again` is not yet tried.

## Notes & troubleshooting

- `50` reads `device_database.core_device` for each device's `encodedId`; if your
  tracker isn't listed, it hasn't synced to this account yet (redo step 1, then on
  the emulator pull‑to‑refresh / re‑open the app).
- The hook relies on two app internals: the `oly`/`ome` keys singleton and the kept
  class names `com.fitbit.bowie.{network.BowieApi,model.BowieKeyData}`. Obfuscated
  names (`oly`, `ome`) can change between app versions — if `50` reports `ERR`,
  re‑derive them from a fresh decompile (look for `BowieApi.fetchKey` and the
  `Single<BowieApi>` it is created from).
- `60` relies on `qui.O()` (the sync client), `sfg.d`, `sfl`, `sfm` and `aivy`. If `--check` fails after an
  app update, look for the class that builds `devices/client/tracker/data/`.
- Keep the app version in `apk/` reasonably current with the account.
