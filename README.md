# Ember Installer

An on-headset installer and maintenance app for **Ancient Dungeon VR** on Meta Quest and the
[Ember](https://github.com/blckout-txt/Ember) mod. It runs on the headset and works through the headset's own
Wireless debugging ([OnDeviceADB](https://github.com/DanTheMan827/OnDeviceADB)): it patches the game with
[Lime Loader](https://github.com/Lime-Loader/LimeLoader), installs Ember releases from
[Ember-releases](https://github.com/blckout-txt/Ember-releases), and keeps both working across reboots and game
updates. Ember Installer is a fork of [LimeLoader Installer](https://github.com/Lime-Loader/LimeLoaderInstaller).

## Pairing

The installer needs Wireless debugging once:

1. On the headset: **Settings → System → Developer**, turn on **Wireless debugging**, then choose
   **Pair device with pairing code**.
2. In the installer: **Home → Connect headset**. Keep the address `127.0.0.1` (the headset talking to itself) and
   enter the **pairing port** and **six-digit code** from the pairing dialog, plus the **connection port** shown on
   the Wireless debugging screen (a different number). Tap **Pair and connect**.

The address and connection port are saved (the pairing code is not). After the first connection the installer
grants itself permission to switch Wireless debugging on and read its new port, so it reconnects by itself after a
reboot. **Settings → Forget headset connection** clears it; pair again if reconnecting ever fails.

## Setup (first run)

**Home → Run setup**. Every step is saved, so setup resumes where it stopped if the app is closed or crashes.

1. Connects, checks the game is installed and records its version, and copies its APKs.
2. Backs up `Android/data/de.erthu.ancientdungeonfull` (and `obb`, if any) to `/sdcard/EmberInstaller/Backups/`
   and verifies every file by hash.
3. Picks the newest Ember release that supports this exact game build (its `versionCode` and `libil2cpp.so`), and
   downloads it and its Lime Loader, checking each file's SHA-256 against `release.json`.
4. Patches the game with Lime Loader (or reuses a cached build for the same game version, Lime Loader version and
   signing key), uninstalls the store build (only with a verified backup) and installs the patched one.
5. Restores the game's data, running as the game itself so the game owns its files.
6. Places the release's prepared interop assemblies and starts the game once, until Lime Loader's log says its files
   are ready, then records the game's known-good state (the baseline).
7. Backs up the modded state and installs Ember.

If anything fails the task stops and offers **Restore last good backup**.

## Startup task (after every reboot)

Meta's sign-in for the patched game stops working after a restart: reinstalling the game from the store and running
it is what refreshes it (and it brings in game updates). After a reboot the installer posts **Perform Startup Task**
(also asked when the app opens, in case the notification was missed) with **Run**, **Snooze 30 min** and **Skip**.
Nothing runs until you pick Run.

1. Backs up the game's data and Lime Loader's folder (verified), and uninstalls the modded game.
2. Opens the game's store page; install it there. The task carries on by itself once it is installed.
3. Runs the store game for the configured time (10-30 s, default 15; **Settings**) so it signs in, then closes it.
4. Same game version: installs the cached patched build. Updated game: patches the new build with the latest
   release's Lime Loader.
5. Restores the data, lets Lime Loader regenerate, checks for a game update (below), and checks the mod's files
   against the install manifest, repairing them if needed.

Every step is saved and resumable; on failure it stops and offers **Restore last good backup**.

## Update detection

After setup, after every startup task and on every launch, the installer compares the game with the known-good
baseline. **Any one** of these counts as a game update:

- the game's `versionCode`;
- the SHA-512 of `lib/arm64-v8a/libil2cpp.so` (what Lime Loader records as `GameAssemblyHash` and what
  `release.json` calls `il2cppAssemblyHash`);
- the hash in Lime Loader's `MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg`;
- the file list and hashes of `MelonLoader/Il2CppAssemblies/`.

On an update the patched-APK cache for the old build is dropped. If the latest release supports the new build
(`gameVersionCodes` and `il2cppAssemblyHash`), Ember is updated. If not, the Home page says so and offers **Keep
playing modded** or **Switch to the unmodded game**.

Mod updates: on launch (when enabled) the installer checks the releases repository for the newest non-draft release
(pre-releases optional). A newer Ember for the same Lime Loader reinstalls the mod files only. A new Lime Loader
re-patches the game and installs it over the patched one; every patched build is signed with the installer's own
key, so the game and its data stay in place.

## Files on the headset

| Path | What |
| --- | --- |
| `/sdcard/MelonLoader/de.erthu.ancientdungeonfull/` | Lime Loader's folder for the game (from its bootstrap: external storage + `MelonLoader/` + package) |
| `…/Mods/` | Ember (from the release zip's `Mods/`) |
| `…/MelonLoader/Il2CppAssemblies/` and `…/Dependencies/Il2CppAssemblyGenerator/Config.cfg` | Interop assemblies shipped with a release, and Lime Loader's record of them |
| `/sdcard/EmberInstaller/Backups/<id>/` | Backups: one folder per part plus `manifest.json` with every file's hash |

Only files listed in the release zip are written, and only under `Mods/`, `MelonLoader/Il2CppAssemblies/` and that
`Config.cfg`. The installer keeps a manifest of what it installed, so updates remove exactly the files a release
dropped.

## Retargeting to another game

Everything game-specific is in [`App/Resources/Raw/gameconfig.json`](App/Resources/Raw/gameconfig.json): game and
mod names, the package, the Meta store page (`itemId`, `webUrl`, store-app links), the releases repository and
asset names, Lime Loader's folder layout and log lines, and where backups go. Paths are built from it and nowhere
else. The tests check the shipped file (`dotnet test Tests`). The releases repository must follow Ember's
[release contract](https://github.com/blckout-txt/Ember/blob/main/RELEASES.md).

## Building

.NET 9 SDK (pinned in `global.json`; the app targets `net8.0-android`), the `maui-android` workload, JDK 17 and the
Android SDK. Clone with submodules (`git clone --recurse-submodules`, or `git submodule update --init`).

```sh
dotnet workload install maui-android
dotnet test Tests/EmberInstaller.Tests.csproj
dotnet build App/EmberInstaller.csproj -c Release
```

CI builds the APK on every push and signs it with the keystore in the `EMBER_KEYSTORE_BASE64` /
`EMBER_KEYSTORE_PASS` secrets (key alias `ember`), or with the debug key when they are not set.

## Not verified yet

These need a headset session to confirm; the code handles them defensively and logs what it does:

- The Meta store-app link `oculus.store://link/products?item_id=…` is an unconfirmed URI format. The store item id
  is confirmed (`5138511912885491`); if the link does not open, the installer falls back to the web page.
- Restoring `Android/data`: copied over adb, then made readable and writable for the game (`chmod -R o+rwX`
  inside its folder; the copies belong to the shell, and Horizon OS only fixes the owner of the top folders when the
  game starts). Confirmed on a Quest 3 that the copy and permissions apply; not yet confirmed that the game saves
  over restored files. (`run-as` does not work for this: it runs without the game's storage access.)
- Reconnecting after a reboot by switching Wireless debugging on with the granted WRITE_SECURE_SETTINGS and reading
  the new port from logcat (OnDeviceADB's `EnableAdbWiFiAsync`).
- Polling for the store reinstall while the store is in front: if Horizon OS pauses the installer, the task resumes
  when the installer is opened again.
- Whether the configured run time (default 15 s) reaches the main menu on every headset; raise it in Settings if not.

## Credits

The .NET MAUI app is in `App/`, the installer's logic in `Logic/` (unit-tested in `Tests/`). APK patching, manifest editing, alignment and signing are in `Core/`, from LimeLoader Installer. Ember Installer is distributed under the [GPL-3.0 license](LICENSE); third-party code is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

| Component | Contribution |
| --- | --- |
| [LimeLoader Installer](https://github.com/Lime-Loader/LimeLoaderInstaller) | The project this is forked from: the patcher in `Core/` and the app's original design ([GPL-3.0](LICENSE)) |
| [OnDeviceADB](https://github.com/DanTheMan827/OnDeviceADB) | ADB on the headset ([Apache 2.0](https://github.com/DanTheMan827/OnDeviceADB/blob/master/LICENSE)) |
| [ReVanced Manager](https://github.com/ReVanced/revanced-manager) | Interface design inspiration |
| [Inter](https://fonts.google.com/specimen/Inter) | Interface typeface, distributed under the [Open Font License](https://openfontlicense.org/) |
| [ADB](https://developer.android.com/tools/releases/platform-tools) and [AAPT2](https://developer.android.com/tools/aapt2) | Android tools distributed under the Android SDK License Agreement |
| [SAI](https://github.com/Aefyr/SAI) | [GPL-3.0](https://github.com/Aefyr/SAI/blob/master/LICENSE) |
| [SplitAPKInstall](https://github.com/nkalra0123/splitapkinstall) | [Apache 2.0](https://github.com/nkalra0123/splitapkinstall/blob/master/LICENSE) |
| [Apkifier](https://github.com/emulamer/Apkifier) | [MIT](https://github.com/emulamer/Apkifier/blob/master/LICENSE) |
| [QuestPatcher](https://github.com/Lauriethefish/QuestPatcher) | [zlib](https://github.com/Lauriethefish/QuestPatcher/blob/main/LICENSE) |

The installer incorporates QuestPatcher's APK Signature Scheme v2 code into `APKSigner` and adapts the signing helper namespaces to `Core/Utilities/Signing`. The original QuestPatcher AXML implementation is included in `Core/Utilities/Axml`.
