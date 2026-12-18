# app

See the [project guide](../AGENT-GUIDE.md).

- `app/moncenter.py` (Python, PySide6) — runs `ddcutil`, parses its output, exposes the monitor to QML, tray and global shortcuts.
- `app/Main.qml` — the window: picture modes, input and audio, device info.

Use the verification commands in the linked guide. Follow the project testing rules for behavior changes.
