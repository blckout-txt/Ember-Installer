# Ember Installer

An on-headset installer and maintenance app for **Ancient Dungeon VR** on Meta Quest and the
[Ember](https://github.com/blckout-txt/Ember) mod. It runs on the headset, talks to it through
[OnDeviceADB](https://github.com/DanTheMan827/OnDeviceADB), patches the game with
[Lime Loader](https://github.com/Lime-Loader/LimeLoader) and installs Ember releases from
[Ember-releases](https://github.com/blckout-txt/Ember-releases).

Everything game-specific is in [`App/Resources/Raw/gameconfig.json`](App/Resources/Raw/gameconfig.json).

Ember Installer is a fork of [LimeLoader Installer](https://github.com/Lime-Loader/LimeLoaderInstaller).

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
