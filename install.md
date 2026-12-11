# Installing Lithium Launcher

Lithium Launcher is a lightweight Minecraft: Java Edition launcher for **Windows** and **Linux**.

You don't need to install .NET or Java first. The launcher ships as a self-contained build, and it downloads the right Java runtime for each Minecraft version on its own.

- [Windows](#windows)
- [Linux](#linux)
- [First launch](#first-launch)
- [Where your data is stored](#where-your-data-is-stored)
- [Troubleshooting](#troubleshooting)

---

## Windows

**Requirements:** Windows 10 or 11, 64-bit.

### 1. Download

Open the [latest release](https://github.com/stakllzz/Lithium/releases/latest) and download **`LithiumLauncher-win-x64.zip`**.

### 2. (Optional) Verify the download

If the release includes a `.sha256` file, you can check that the archive isn't corrupted. Open **PowerShell** in your Downloads folder and run:

```powershell
Get-FileHash .\LithiumLauncher-win-x64.zip -Algorithm SHA256
```

The hash it prints should match the one in the `.sha256` file.

### 3. Extract

Right-click the archive → **Extract All…** and pick a permanent location, for example:

```
C:\Games\LithiumLauncher
```

Don't run the launcher straight from inside the zip. Extract it first.

### 4. Run

Double-click **`LithiumLauncher.exe`**.

> **"Windows protected your PC"?**
> The launcher isn't code-signed yet, so SmartScreen may show a warning the first time.
> Click **More info → Run anyway**.

To make it easier to open later, right-click `LithiumLauncher.exe` → **Show more options → Send to → Desktop (create shortcut)**, or pin it to Start.

### Updating on Windows

When a new version is out, the launcher shows a badge next to the version number in the sidebar. Go to **Settings → Updates** and click **Download**. Then close the launcher and replace the old files with the new ones. Your accounts, instances and settings are stored separately and won't be touched.

### Uninstalling on Windows

1. Delete the folder you extracted the launcher to.
2. *(Optional)* To also remove accounts, instances, worlds and logs, delete:
   ```
   %LOCALAPPDATA%\LithiumLauncher
   ```
   Paste this path into the File Explorer address bar to open it.

---

## Linux

**Requirements:** a 64-bit distribution (x64 or arm64) with a desktop environment.

### 1. Download

Open the [latest release](https://github.com/stakllzz/Lithium/releases/latest) and download the archive for your CPU:

| CPU | File |
|---|---|
| Intel / AMD (most PCs) | `LithiumLauncher-linux-x64.tar.gz` |
| ARM (e.g. Raspberry Pi 5) | `LithiumLauncher-linux-arm64.tar.gz` |

Not sure which one? Run `uname -m`: `x86_64` means x64, `aarch64` means arm64.

### 2. (Optional) Verify the download

Download the matching `.sha256` file into the same folder and run:

```bash
sha256sum -c LithiumLauncher-linux-x64.tar.gz.sha256
```

You should see `OK`.

### 3. Install

```bash
tar xzf LithiumLauncher-linux-x64.tar.gz
cd LithiumLauncher
./install.sh
```

You don't need `sudo`: everything is installed for your user only.

| What | Where |
|---|---|
| Program | `~/.local/opt/LithiumLauncher` |
| Start command (terminal and menu shortcut) | `~/.local/bin/lithium-launcher` |
| Menu shortcut and icon | `~/.local/share/applications`, `~/.local/share/icons` |

### 4. Run

Find **Lithium Launcher** in your applications menu, or run:

```bash
lithium-launcher
```

If the command isn't found, `~/.local/bin` isn't in your `PATH`. Either use the menu shortcut or run the program directly:

```bash
~/.local/opt/LithiumLauncher/LithiumLauncher
```

### If you move or delete the program folder

`~/.local/bin/lithium-launcher` is a small script that sits outside the program folder. If the program file is no longer where the installer put it, starting the launcher (from the menu or the terminal) shows an error window with the missing path, or prints it in the terminal, and exits with code 127. Your accounts and instances are not touched.

If you moved the launcher, run `./install.sh` from its new folder and the path will be updated. If you deleted it on purpose, run `./uninstall.sh` (or delete `~/.local/bin/lithium-launcher` and the menu shortcut yourself).

### Missing libraries

If nothing happens when you start the launcher, some system libraries are probably missing.

**Debian / Ubuntu / Linux Mint:**
```bash
sudo apt install libfontconfig1 libx11-6 libice6 libsm6
```

**Fedora:**
```bash
sudo dnf install fontconfig libX11 libICE libSM
```

**Arch Linux:**
```bash
sudo pacman -S fontconfig libx11 libice libsm
```

### ARM64 note

Mojang doesn't publish Java for Linux arm64, so on ARM you need to install Java yourself and point the launcher to it in the instance settings. For example, on Debian/Ubuntu:

```bash
sudo apt install openjdk-21-jre
```

Minecraft 1.20.5 and newer need Java 21. Older versions usually need Java 17 or 8.

### Updating on Linux

Download the new archive and run `./install.sh` again. It replaces the program and keeps your data.

### Uninstalling on Linux

From the extracted archive folder:

```bash
./uninstall.sh
```

This removes the program, the command and the menu shortcut. Your data stays in `~/.local/share/LithiumLauncher`. To delete it too:

```bash
rm -rf ~/.local/share/LithiumLauncher
```

---

## First launch

On the first start, a setup wizard walks you through:

1. **Language:** English or Russian (you can change it later in Settings).
2. **Account:**
   - **Offline profile:** just enter a nickname (3–16 characters: letters, digits, `_`). Works right away, but only on servers in offline mode.
   - **Microsoft account:** needs an Azure Client ID (see the [README](https://github.com/stakllzz/Lithium#readme)).
3. **First instance:** Minecraft version, mod loader (Vanilla, Fabric, Quilt, Forge, NeoForge) and RAM.
4. **Look:** accent color and animations.

Every step can be skipped, and you can run the wizard again from **Settings → Interface**.

Then press **Play**. The first launch downloads Minecraft and Java, so it can take a few minutes depending on your connection.

---

## Where your data is stored

| System | Folder |
|---|---|
| Windows | `%LOCALAPPDATA%\LithiumLauncher` |
| Linux | `~/.local/share/LithiumLauncher` |

This folder holds your accounts, instances, worlds, backups and logs. Logs are in the `logs` subfolder.

---

## Troubleshooting

**The game crashes on start.**
The launcher shows a crash window that explains the most common causes. Check the `logs` folder for details.

**Microsoft sign-in returns error 403.**
Mojang only allows approved apps to use Minecraft services. See *Microsoft sign-in setup* in the [README](https://github.com/stakllzz/Lithium#readme), or use an offline profile.

**The game crashes with Vulkan (Minecraft 26.2+).**
Open the instance settings and switch the graphics API to **OpenGL**.

**Something else?**
[Open an issue](https://github.com/stakllzz/Lithium/issues) and attach the latest log file.
