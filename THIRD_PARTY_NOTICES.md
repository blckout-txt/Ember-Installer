# Third-party notices

Ember Installer is a fork of [LimeLoader Installer](https://github.com/Lime-Loader/LimeLoaderInstaller)
(GPL-3.0). Everything credited in [README.md](README.md#credits) still applies.

## OnDeviceADB

`OnDeviceADB/` is a git submodule of [DanTheMan827/OnDeviceADB](https://github.com/DanTheMan827/OnDeviceADB),
pinned to revision `5d12ed02a03130fe3de9e5693ae1b061038673fc`. Copyright 2024 Daniel Radtke, licensed
under the [Apache License, Version 2.0](https://github.com/DanTheMan827/OnDeviceADB/blob/5d12ed02a03130fe3de9e5693ae1b061038673fc/LICENSE)
(full text in `OnDeviceADB/LICENSE` after `git submodule update --init`). The installer compiles its C#
sources unmodified and bundles its `libs/arm64-v8a/libadb.so`, which upstream identifies as built by
[rendiix/termux-adb-fastboot](https://github.com/rendiix/termux-adb-fastboot) (Apache-2.0).

Apache-2.0 code may be combined into a GPL-3.0 work; the combined installer is distributed under GPL-3.0.
