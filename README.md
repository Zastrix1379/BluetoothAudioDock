<p align="center">
  <img src="assets/icon.png" width="96" height="96" alt="BluetoothAudioDock Icon" />
</p>

<h1 align="center">BluetoothAudioDock</h1>

<p align="center">
  A lightweight, zero-dependency Windows 10/11 taskbar utility combining <b>wireless peripheral battery monitoring (with 24h history charts)</b>, a <b>stable Bluetooth phone audio receiver (A2DP Sink)</b>, and a <b>dual-channel volume mixer</b> in a single ~260 KB executable.
</p>

<p align="center">
  一款轻量、零外部依赖的 Windows 10/11 任务栏桌面工具：将<b>无线外设电量监控（含 24 小时电量折线图）</b>、<b>防断连手机蓝牙音频接收（A2DP Sink）</b>与<b>手机/耳机双路独立音量调节</b>融为一体，单文件双击即用。
</p>

---

## Features / 核心特性

- **Unified 4-in-1 Control Center / 统一控制中心面板**
  - **概览 (Overview)**: Wireless peripheral battery cards + quick Bluetooth phone audio toggle & dual volume sliders. Click any card to inspect its 24h battery curve.
  - **手机音频 (Phone Audio)**: Windows native `AudioPlaybackConnection` receiver with auto-reconnect watchdog, **headset-only anti-speaker guard**, sleep/resume recovery, paired device selector, and live connection logs.
  - **设备 (Devices)**: Manage all discovered peripherals (inline rename, custom icon cycling, toggle taskbar display, hide/restore) + **24-hour active battery history line chart**.
  - **设置 (Settings)**: Theme switching (System / Light / Dark), taskbar strip placement, refresh interval, low-battery threshold, notifications, and start-on-login.
- **Win11 Fluent Theme (Light / Dark / System) / 深浅色自适应主题**
  - Automatically follows Windows Light/Dark mode or switches manually with zero flicker.
- **Dual Volume Control / 双路独立音量控制**
  - Independent sliders for **Phone Audio (`A2DP SNK` session)** and **PC Master / Headset output**, with click-to-mute and mouse-wheel fine-tuning.
- **Zero External Dependencies / 零依赖单文件**
  - Built directly with Windows built-in .NET Framework 4.x `csc.exe` + system WinRT metadata (`Windows.Media.winmd`).

---

## Requirements / 运行环境

- Windows 10 (2004 or later) / Windows 11
- Built-in .NET Framework 4.x (pre-installed on Windows)

---

## Build from Source / 从源码编译

Double-click or run in terminal:

```bat
scripts\build.cmd
```

This compiles `dist\BluetoothAudioDock.exe` and runs built-in protocol & estimator self-tests (`--self-test`).

Other helper scripts:
- `scripts\preview-demo.cmd` — Launch with sample data (`--demo`)
- `scripts\diagnose.cmd` — Export device diagnostics (`--diagnose`)

---

## Project Structure / 目录结构

```text
BluetoothAudioDock/
├── src/
│   ├── Program.cs                  # Entry point, tray icon, taskbar layout & self-test
│   ├── Core/                       # Device discovery, HID/Bluetooth/MCHOSE protocols, history & preferences
│   ├── Audio/                      # WinRT Bluetooth A2DP receiver & Core Audio WASAPI volume control
│   └── UI/                         # Win11 theme engine, custom Fluent controls, taskbar strip & 4-in-1 panel
├── assets/
│   ├── BluetoothAudioDock.ico      # Multi-resolution application icon (16-256px)
│   └── icon.png
├── scripts/build.cmd
├── LICENSE
└── README.md
```

---

## Credits & License / 致谢与许可

- Built upon [Peripheral-Battery-Monitor](https://github.com/thehiddenonelty/Peripheral-Battery-Monitor) (MIT License).
- Released under the [MIT-NC License (MIT + No-Claude Clause)](LICENSE).
