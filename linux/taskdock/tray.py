from __future__ import annotations

import math
import shutil
import subprocess
from pathlib import Path
from typing import Callable, Optional

import cairo
import gi

gi.require_version("Gtk", "3.0")
from gi.repository import Gtk


def ensure_tray_icon_png(data_dir: str) -> str:
    icon_path = Path(data_dir) / "taskdock-icon.png"
    if icon_path.exists():
        return str(icon_path)
    try:
        icon_path.parent.mkdir(parents=True, exist_ok=True)
        size = 64
        surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
        cr = cairo.Context(surface)
        cr.set_operator(cairo.OPERATOR_CLEAR)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)

        # Rounded squircle background
        x, y, w, h, r = 4.0, 4.0, 56.0, 56.0, 16.0
        cr.new_sub_path()
        cr.arc(x + w - r, y + r, r, -math.pi / 2.0, 0.0)
        cr.arc(x + w - r, y + h - r, r, 0.0, math.pi / 2.0)
        cr.arc(x + r, y + h - r, r, math.pi / 2.0, math.pi)
        cr.arc(x + r, y + r, r, math.pi, 3.0 * math.pi / 2.0)
        cr.close_path()

        grad = cairo.LinearGradient(0, 0, size, size)
        grad.add_color_stop_rgba(0.0, 99 / 255.0, 102 / 255.0, 241 / 255.0, 1.0)
        grad.add_color_stop_rgba(1.0, 139 / 255.0, 92 / 255.0, 246 / 255.0, 1.0)
        cr.set_source(grad)
        cr.fill()

        # Crisp white checkmark
        cr.set_source_rgba(1.0, 1.0, 1.0, 1.0)
        cr.set_line_width(5.6)
        cr.set_line_cap(cairo.LINE_CAP_ROUND)
        cr.set_line_join(cairo.LINE_JOIN_ROUND)
        cr.move_to(19.0, 33.0)
        cr.line_to(28.0, 42.0)
        cr.line_to(45.0, 23.0)
        cr.stroke()

        surface.write_to_png(str(icon_path))
        return str(icon_path)
    except Exception:
        return "checkbox-checked-symbolic"


def show_desktop_notification(title: str, body: str, icon_path: str = "") -> None:
    try:
        gi.require_version("Notify", "0.7")
        from gi.repository import Notify

        if not Notify.is_initted():
            Notify.init("TaskDock")
        n = Notify.Notification.new(title, body, icon_path or "dialog-information")
        n.show()
        return
    except Exception:
        pass

    if shutil.which("notify-send"):
        try:
            cmd = ["notify-send", "-a", "TaskDock"]
            if icon_path:
                cmd.extend(["-i", icon_path])
            cmd.extend([title, body])
            subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except Exception:
            pass


class SystemTrayController:
    def __init__(
        self,
        icon_path: str,
        on_toggle_panel: Callable[[], None],
        on_sync_jira: Callable[[], None],
        on_open_settings: Callable[[], None],
        on_reset_position: Callable[[], None],
        on_exit: Callable[[], None],
    ) -> None:
        self._icon_path = icon_path
        self._indicator = None
        self._status_icon = None
        self._menu = self._build_menu(
            on_toggle_panel, on_sync_jira, on_open_settings, on_reset_position, on_exit
        )
        self._init_indicator(on_toggle_panel)

    @staticmethod
    def _build_menu(
        on_toggle_panel: Callable[[], None],
        on_sync_jira: Callable[[], None],
        on_open_settings: Callable[[], None],
        on_reset_position: Callable[[], None],
        on_exit: Callable[[], None],
    ) -> Gtk.Menu:
        menu = Gtk.Menu()
        entries = [
            ("Paneli Aç / Kapat", on_toggle_panel),
            ("Jira'yı Eşitle", on_sync_jira),
            ("Ayarlar", on_open_settings),
            ("Simgeyi Başlangıç Konumuna Al", on_reset_position),
            (None, None),
            ("Çıkış", on_exit),
        ]
        for label, cb in entries:
            if label is None:
                menu.append(Gtk.SeparatorMenuItem())
            else:
                item = Gtk.MenuItem(label=label)
                item.connect("activate", lambda _w, fn=cb: fn())
                menu.append(item)
        menu.show_all()
        return menu

    def _init_indicator(self, on_toggle_panel: Callable[[], None]) -> None:
        # 1. Try AyatanaAppIndicator3 (Debian 12+/Ubuntu 22.04+)
        for mod_name in ("AyatanaAppIndicator3", "AppIndicator3"):
            try:
                gi.require_version(mod_name, "0.1")
                mod = __import__(f"gi.repository.{mod_name}", fromlist=[mod_name])
                ind = mod.Indicator.new(
                    "taskdock-indicator",
                    self._icon_path,
                    mod.IndicatorCategory.APPLICATION_STATUS,
                )
                ind.set_status(mod.IndicatorStatus.ACTIVE)
                ind.set_title("TaskDock")
                ind.set_menu(self._menu)
                self._indicator = ind
                return
            except Exception:
                continue

        # 2. Fallback to Gtk.StatusIcon (XFCE, MATE, LXQt, i3, Cinnamon)
        try:
            si = Gtk.StatusIcon()
            if Path(self._icon_path).exists():
                si.set_from_file(self._icon_path)
            else:
                si.set_from_icon_name("checkbox-checked-symbolic")
            si.set_tooltip_text("TaskDock · Haftalık Görevler")
            si.connect("activate", lambda _s: on_toggle_panel())
            si.connect("popup-menu", self._on_status_icon_popup)
            si.set_visible(True)
            self._status_icon = si
        except Exception:
            pass

    def _on_status_icon_popup(self, _icon: object, button: int, activate_time: int) -> None:
        self._menu.popup(None, None, None, None, button, activate_time)

    def update_tooltip(self, pending_count: int) -> None:
        text = (
            "TaskDock · Tüm görevler tamamlandı"
            if pending_count == 0
            else f"TaskDock · {pending_count} görev kaldı"
        )
        if self._status_icon is not None:
            try:
                self._status_icon.set_tooltip_text(text)
            except Exception:
                pass
        if self._indicator is not None:
            try:
                self._indicator.set_title(text)
            except Exception:
                pass
