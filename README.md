# ITGmania Launcher

A standalone Windows launcher and extension layer for **[ITGmania](https://github.com/itgmania/itgmania)** and the **[Simply Love](https://github.com/Simply-Love/Simply-Love-SM5)** theme framework.

Instead of bundling or mirroring ITGmania or Simply Love, this repository contains **only** the launcher, theme overlays, surgical patcher, and session companion scripts. At install/update time, the launcher downloads official ITGmania and upstream Simply Love directly from their GitHub repositories and cleanly applies our extensions on top.

## Quick Start (1 Download)

No Git, PowerShell, or `.NET` runtime required:

1. Download **`ITGmaniaLauncher.exe`** from the [**Latest Release**](https://github.com/VictorBaezM/ITGmania-Launcher/releases/latest).
2. Run `ITGmaniaLauncher.exe` and click **Install ITGmania & Theme**:
   - Downloads and runs the official ITGmania Windows installer if ITGmania isn't installed yet.
   - Downloads the latest upstream **Simply Love** theme, copies in our standalone Lua overlays, applies 5 minimal hooks cleanly in staging, and swaps `Themes\Simply Love` atomically (never touching `Songs/`, `Save/`, or `Program\ITGmania.exe`).
3. Click **Play ITGmania** — the launcher starts ITGmania (with the session companion attached) and closes itself immediately.

> **Optional:** Python 3 enables the online Daily Rotation & real-time Favorites Sync companion bridge. Without Python, ITGmania and the in-game live Top Search Bar still launch and run normally.

## Repository Structure

```text
├── launcher/                  # Standalone .NET 10 WPF launcher (ITGmaniaLauncher.exe)
│   └── Services/
│       ├── VersionService.cs  # Checks official ITGmania, upstream Simply Love, and this repo
│       ├── ThemePatcher.cs    # Deterministic, idempotent 5-hook patcher (also runs in CI)
│       ├── UpdateService.cs   # Downloads, validates, patches in staging, and swaps atomically
│       └── LaunchService.cs   # Starts detached play session and exits launcher cleanly
├── theme-overlay/             # Standalone Simply Love Lua overlays
│   └── BGAnimations/ScreenSelectMusic overlay/
│       ├── TopSearchBar.lua           # Live top search bar ([S] / [Tab] / click)
│       └── RotationManagerOverlay.lua # In-game Daily Rotation & Favorites Hub ([R] / SortMenu)
├── companion/Data/            # Session companion Python scripts
│   ├── itgmania_rotation_launcher.py  # Online Z-I-v daily rotation, sanitizer & IPC bridge
│   └── rotation_gui.py / .pyw         # Optional desktop rotation manager UI
├── install.ps1                # Local developer build & deploy script
└── .github/workflows/
    ├── verify-upstream-hooks.yml      # Weekly CI test against latest upstream Simply Love
    └── release-launcher.yml           # Builds & publishes standalone ITGmaniaLauncher.exe
```

## Features

- **Clean Separation:** Leaves stock `Program\ITGmania.exe` untouched and leaves **zero background processes** running when you aren't playing.
- **Conditional Updates:** The **Install / Update** button only appears when an ITGmania, Simply Love, or extension update is actually detected.
- **Live Top Search Bar (`TopSearchBar.lua`):** Docked search bar above the MusicWheel (`[S]`, `[Tab]`, or mouse click) with instant filtering by title, artist, pack, and `[difficulty]`.
- **In-Game Daily Rotation & Favorites Hub (`RotationManagerOverlay.lua`):** Accessible via `[R]`, the header pill, or *SortMenu → Daily Rotation* for Category Mix quotas, Targeted Artist/Tag fetches, live progress tracking, and safe song-wheel reloads.
- **Cross-Pack Quick Favorite (`[F]` / `Select`):** Instant favorite/unfavorite hotkey on `ScreenSelectMusic` with cross-pack unfavoriting so unfavoriting inside `Spotify Verified - Favorites` removes the song cleanly everywhere.
- **Automated Upstream Compatibility Checks:** Every week (and on every push), GitHub Actions fetches the latest `Simply-Love/Simply-Love-SM5` (`itgmania-release`) and executes `ITGmaniaLauncher.exe --verify-patch` to verify all 5 hooks apply cleanly, opening an Issue automatically if upstream ever changes a hooked anchor.

## Building Locally

For local development from source (requires `.NET 10 SDK` on Windows):

```powershell
git clone https://github.com/VictorBaezM/ITGmania-Launcher.git
cd ITGmania-Launcher
.\install.ps1
```

*(Pass `-ItgRoot "D:\Path\To\ITGmania"` if your ITGmania installation is not in `C:\Games\ITGmania`.)*

## Credits & License

This project builds on top of two upstream open-source projects—neither of whose codebases are mirrored in this repository:
- **[ITGmania](https://github.com/itgmania/itgmania)** — Core rhythm game engine.
- **[Simply Love](https://github.com/Simply-Love/Simply-Love-SM5)** — Theme framework originally created by hurtpiggypig and maintained for ITGmania by teejusb and contributors.

Licensed under **GNU General Public License v3.0 or later (`GPL-3.0-or-later`)** — see [LICENSE](./LICENSE).
