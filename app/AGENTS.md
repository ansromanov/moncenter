# app

Подробные общие правила находятся в [руководстве](../AGENT-GUIDE.md).

- `app/moncenter.py` (Python, PySide6) — runs `ddcutil`, parses its output, exposes the monitor to QML, tray and global shortcuts.
- `app/Main.qml` — the window: picture modes, input and audio, device info.

Проверяй изменения командой из раздела Gate в руководстве. Для изменения поведения соблюдай правила тестирования проекта.
