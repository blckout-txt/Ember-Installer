# LimeLoader Installer

LimeLoader Installer patches and signs ARM64 Android Unity IL2CPP APKs with the LimeLoader runtime. The Android app runs on the headset. The Windows app connects to the headset through Android Debug Bridge (ADB). [Installer releases](https://github.com/Lime-Loader/LimeLoaderInstaller/releases) · [LimeLoader](https://github.com/Lime-Loader/LimeLoader)

## Patch a game

1. Back up the game's saves before replacing the installed package. Open the installer and grant the requested permissions. On Windows, select the connected ADB device.
2. Select the game and choose **Patch** to use the released loader. To install a locally built loader, choose **Patch with Custom melon_data.zip** and select the payload.
3. Follow the installer prompts to replace the original package. Launch the patched game and leave it open during first-time assembly generation. With a payload that supports on-headset generation, restart the game when its loader log reports **Interop assemblies are ready**.

The installer also accepts local Unity dependencies and can restore a backed-up APK with **Restore Unpatched APK**. The loader documents the mod, cache and log locations. [Game directory layout](https://github.com/Lime-Loader/LimeLoader#patch-and-run-a-game)

## Source and licensing

The .NET MAUI interface is in `App/`. APK patching, manifest editing, alignment and signing are in `Core/`. [GPL-3.0 license](LICENSE)

| Component | Contribution |
| --- | --- |
| [ReVanced Manager](https://github.com/ReVanced/revanced-manager) | Interface design inspiration |
| [Inter](https://fonts.google.com/specimen/Inter) | Interface typeface, distributed under the [Open Font License](https://openfontlicense.org/) |
| [ADB](https://developer.android.com/tools/releases/platform-tools) and [AAPT2](https://developer.android.com/tools/aapt2) | Android tools distributed under the Android SDK License Agreement |
| [SAI](https://github.com/Aefyr/SAI) | [GPL-3.0](https://github.com/Aefyr/SAI/blob/master/LICENSE) |
| [SplitAPKInstall](https://github.com/nkalra0123/splitapkinstall) | [Apache 2.0](https://github.com/nkalra0123/splitapkinstall/blob/master/LICENSE) |
| [Apkifier](https://github.com/emulamer/Apkifier) | [MIT](https://github.com/emulamer/Apkifier/blob/master/LICENSE) |
| [QuestPatcher](https://github.com/Lauriethefish/QuestPatcher) | [zlib](https://github.com/Lauriethefish/QuestPatcher/blob/main/LICENSE) |

The installer incorporates QuestPatcher's APK Signature Scheme v2 code into `APKSigner` and adapts the signing helper namespaces to `Core/Utilities/Signing`. The original QuestPatcher AXML implementation is included in `Core/Utilities/Axml`.
