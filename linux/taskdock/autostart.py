from __future__ import annotations

import os
import sys
from pathlib import Path


DESKTOP_FILENAME = "taskdock.desktop"


def _autostart_file() -> Path:
    xdg_config = os.environ.get("XDG_CONFIG_HOME")
    base = Path(xdg_config) if xdg_config else (Path.home() / ".config")
    return base / "autostart" / DESKTOP_FILENAME


def _resolve_exec_command() -> str:
    # If installed system-wide via .deb (/usr/bin/taskdock), prefer that command
    if Path("/usr/bin/taskdock").exists():
        return "/usr/bin/taskdock"
    run_py = Path(__file__).resolve().parent.parent / "run.py"
    return f'{sys.executable} "{run_py}"'


def is_autostart_enabled() -> bool:
    return _autostart_file().exists()


def set_autostart(enable: bool) -> bool:
    target = _autostart_file()
    try:
        if enable:
            target.parent.mkdir(parents=True, exist_ok=True)
            exec_cmd = _resolve_exec_command()
            content = (
                "[Desktop Entry]\n"
                "Type=Application\n"
                "Name=TaskDock\n"
                "Comment=Ultra-hafif haftalık görev ve Jira yardımcısı\n"
                f"Exec={exec_cmd}\n"
                "Terminal=false\n"
                "X-GNOME-Autostart-enabled=true\n"
                "StartupNotify=false\n"
            )
            target.write_text(content, encoding="utf-8")
        else:
            if target.exists():
                target.unlink()
        return True
    except OSError:
        return False
