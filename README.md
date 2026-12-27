# Fitbit MD‑key extractor

Recovers the **MD (mobile‑data / GoldenGate DTLS) pre‑shared keys** for your *own*
Fitbit tracker, so you can talk to the device from your own / open‑source software
instead of the stock app. Output is one line per key, in a simple MD‑key format:

```
MD-<keyId:08X>-00000000:<32-hex-upper>
```

Everything is done against **your own account and your own device**. You sign in to
Google yourself, in the emulator.

There are two ways to run it, and both do the same:

- **[The desktop app](#the-desktop-app)**: a window that installs what it needs and leads you
  through it, with the emulator inside it.
- **The scripts**: the same steps in a terminal, on Linux. The rest of this page is about them.

## Two paths

| Your tracker | Do this | In the desktop app |
|--------------|---------|--------------------|
| Is new, or works with the stock app | **Path 1:** onboard it once with the stock app, then `./run.sh` gets its key. Enter the key in your app. That is all | *Get my tracker's key* |
| Was factory reset, and you have its key | **Path 2:** the key is still the same, but the tracker's setup has to be ended: save its request from your app to a file, run `./60_answer_setup.sh FILE`, load the answer in your app | *Finish the setup after a reset* |

Do not reset a tracker that works: path 1 needs no reset.

For [OpenWatch](https://github.com/Hale-MTU/OpenWatch), its guide "Connect a Fitbit tracker"
(`docs/how-to/fitbit-tracker.md`) goes through both paths, on the phone and here.

## The desktop app

Get it from the [releases](https://github.com/Hale-MTU/fitbit-md-key-extractor/releases). It needs none of the
prerequisites below, and no .NET:

| Your computer | File | To start it |
|---------------|------|-------------|
| Linux (x86-64) | `…-linux-x64.tar.gz` | Unpack it and run `./fitbit-md-extractor` |
| Windows (x86-64) | `…-windows-x64.exe` | Open it. At the warning choose *More info*, then *Run anyway* |
| Mac with Apple silicon | `…-macos-apple-silicon.zip` | Unpack it and open the app. Close the warning, then choose *Open Anyway* in System Settings → Privacy & Security |
| Mac with Intel | `…-macos-intel.zip` | The same |

The warnings are there because the builds carry no certificate. Each file has its SHA-256 beside it.

Pick a path, and it stops only where it needs you:

1. **Tools.** It shows what is missing, and installs it once you accept the Android SDK licence: Java,
   Google's Android tools, the emulator, Android 15 and Frida. No administrator rights and no Python.
   It takes about 8 GB in all; you can choose another folder for the Android part.
2. **Emulator.** It makes the emulator and starts it, inside the window.
3. **Fitbit app.** It copies the app from a phone connected with USB debugging on, or takes the `.apk`
   files you pick.
4. **Sign in.** You sign in on the emulated phone. Click it and type; Ctrl+V or *Paste* pastes. The app
   goes on once your tracker is on the account.
5. **Your key,** to copy or to save, or **Finish the setup,** with the two files or with the phone
   connected.

What is done already is skipped, so the next time takes under a minute. Closing the window turns the
emulator off, and what is on it stays.

Good to know:

- **It shares the SDK and the emulator (`fitbit`) with the scripts,** so you can use either. If the
  emulator already runs in a window of its own, the app uses it there. Close it first to have it inside.
- **What it keeps:** its own Java and Frida, and the folder you chose for the Android tools, all in its
  data folder: `~/.local/share/fitbit-md-extractor` on Linux, `%LOCALAPPDATA%\fitbit-md-extractor` on
  Windows, `~/Library/Application Support/fitbit-md-extractor` on macOS. It does not keep the key, the
  request or the answer; they are only where you save them.
- **What you type on the phone passes through the app** on its way to the emulator. It is not logged or
  kept. The emulator takes it only with a token that is new at every start.
- **Details,** at the bottom, has what the app did, to add to an issue. It has no key and no password in it.
- These variables of `config.sh` work here too: `SDK_ROOT`, `AVD_NAME`, `SYS_IMAGE`, `EMU_GPU`,
  `EMU_DENSITY`, `PKG` and `SETUP_APPS`.

**What has been tried,** on Linux on 2026-12-26: installing the tools, the emulator in the window, the sign-in
page, and the key of a Charge 6, which was the same as the scripts'. Not tried: *Finish the setup* with a real
request, which has only been checked without sending anything. On Windows and macOS the tests pass and the window
opens, on GitHub's machines; nobody has gone through the steps there yet.

### Working on it

The app is in [`desktop/`](desktop), made with [Avalonia](https://avaloniaui.net) and .NET. You need the .NET 10 SDK.

```bash
cd desktop
dotnet run --project src/Extractor.Desktop
dotnet test                              # needs no emulator, phone or internet
../scripts/package-desktop.sh linux-x64  # the file of a release, in desktop/out/release/
```

The last one also takes `win-x64`, and on a Mac `osx-arm64` and `osx-x64`.

| folder | what is in it |
|--------|---------------|
| `src/Extractor.Core` | all the work, with no window: tools, adb, emulator, hooks, keys, tracker setup |
| `src/Extractor.Desktop` | the window: a view model and a view for each step, and `PhoneView`, the emulator's screen |
| `tests/Extractor.Tests` | the tests, on a made-up computer that answers as adb, the emulator and a phone do |

- The hooks are the ones in `frida/`: the app carries a copy from the build, so a change there is for both.
- `Tools/Downloads.cs` has the versions of the downloads and their checksums. Change them together. The app
  uses Android command-line tools 19.0, the ones before `sdkmanager` became a wrapper around another program.
- Frida runs on the emulator itself (`frida-inject`). Since Frida 17 a script has to bring the bridge to Java,
  which the app takes out of the `frida-tools` package.
- The emulator's screen and input go through its own gRPC interface, as in Android Studio.

### Releasing it

```bash
scripts/release.sh 0.2.0 notes.md
```

It sets the version, commits it, makes the tag `v0.2.0` with the notes as its message, and pushes `main` and the tag
to both remotes, `github` and `origin`. On GitHub the tag starts `.github/workflows/release.yml`: the tests on the three
systems, a build on each, a start of each build, and then the release with the notes and the files. If anything
fails, nothing is published.

To try a change to the packaging, start the `release` workflow by hand: it does all of it but publish, and the
builds are in the run, with a picture of the open window on Windows and macOS.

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

## Prerequisites of the scripts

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
- In the desktop app, these errors read "not built the way this app knows it" (`50`) and "did not get an
  answer" (`60`).

## Licence

Free software under the GNU Affero General Public License, version 3 or (at your option) any later version
(AGPL-3.0-or-later), the same as OpenVitals and OpenWatch. See [LICENSE](LICENSE).

`desktop/src/Extractor.Core/Android/emulator_control.proto` comes from the Android Open Source Project, under the
Apache License 2.0. The Fitbit app is not part of this repository or of its releases.
