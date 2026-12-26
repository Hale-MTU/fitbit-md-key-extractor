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

## Two paths

| Your tracker | Do this |
|--------------|---------|
| Is new, or works with the stock app | **Path 1:** onboard it once with the stock app, then `./run.sh` gets its key. Enter the key in your app. That is all |
| Was factory reset, and you have its key | **Path 2:** the key is still the same, but the tracker's setup has to be ended: save its request from your app to a file, run `./60_answer_setup.sh FILE`, load the answer in your app |

Do not reset a tracker that works: path 1 needs no reset.

For [OpenWatch](https://github.com/Hale-MTU/OpenWatch), its guide "Connect a Fitbit tracker"
(`docs/how-to/fitbit-tracker.md`) goes through both paths, on the phone and here.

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

## Path 1, step 1 — onboard your tracker on a real phone  (you, once)

1. On your phone, open the **Fitbit / Google Health** app.
2. Sign in with the Google account you will also use on the emulator.
3. **Pair/onboard your tracker** the normal way and let it sync.

This is what writes the keys into the cloud. (Already set up on that account? You
can skip this.)

## Path 1, step 2 — run the pipeline  (scripted)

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

Keep `out/md_keys.txt` safe, like a password, and keep the emulator: path 2 needs both. Also keep
the tracker on the account. On the phone, close the stock app or take its Bluetooth access away
before another app connects to the tracker.

## Path 2 — after a factory reset, end the tracker's setup

A tracker that was reset still takes the same MD key, but stays on its setup screen and shares no
measurements. It waits for a sync with the vendor's servers: the stock app reads `GET /sync/dump`,
sends it on, and writes the servers' answer to `PUT /sync/response`. Here the stock app on the
emulator gets the answer, so the phone does not need it.

You need the emulator from path 1, still signed in to the account the tracker is on.

1. On the phone, pair the tracker with its MD key in your app, which has to be able to save the
   request and load the answer. OpenWatch can.
2. Start the emulator ahead of time, so the answer does not have to wait. This sends nothing:

   ```bash
   ./60_answer_setup.sh --check
   ```

3. Save the tracker's request from the app and copy the file here. Have it answered:

   ```bash
   ./60_answer_setup.sh fitbit-setup-request.bin
   ```

4. Copy `out/fitbit-setup-answer.bin` to the phone and load it in the app, soon. The tracker leaves
   its setup screen.
5. Delete the files: the two on the phone, and the two in `out/`.

Good to know:

- **The request goes to the vendor's servers on your account.** It can hold what the tracker recorded.
- **An answer works once.** After another reset the tracker refuses it; save a new request.
- It also seems to set the tracker's clock to the time it was made, so a late one leaves it slow. One
  loaded three minutes after its request was taken; how long one stays good is not known.
- With several trackers on the account, set `TRACKER_NAME` to the one that was reset.
- Setting the tracker up with the stock app again works too, and its key stays the same.

### The same without files, over adb

With the phone connected over adb (USB debugging on) and an app that takes part, such as OpenWatch,
one command does steps 2 to 5, in under a minute and with nothing to tap:

```bash
./60_answer_setup.sh                 # after step 1, with the tracker opened once in the app
./60_answer_setup.sh --again         # for a tracker already set up: sets its clock (not yet tried)
```

An app takes part through a content provider that only adb can reach; the script's first lines
describe it. Set `SETUP_APPS` to its package.

Tried on a Charge 6, once with files and once over adb: 9-31 KB in, about 90 KB back.

## Notes & troubleshooting

- `50` reads `device_database.core_device` for each device's `encodedId`; if your
  tracker isn't listed, it hasn't synced to this account yet (redo path 1, step 1, then on
  the emulator pull‑to‑refresh / re‑open the app).
- The hook relies on two app internals: the `oly`/`ome` keys singleton and the kept
  class names `com.fitbit.bowie.{network.BowieApi,model.BowieKeyData}`. Obfuscated
  names (`oly`, `ome`) can change between app versions — if `50` reports `ERR`,
  re‑derive them from a fresh decompile (look for `BowieApi.fetchKey` and the
  `Single<BowieApi>` it is created from).
- `60` relies on `qui.O()` (the sync client), `sfg.d`, `sfl`, `sfm` and `aivy`. If `--check` fails after an
  app update, look for the class that builds `devices/client/tracker/data/`.
- Keep the app version in `apk/` reasonably current with the account.
