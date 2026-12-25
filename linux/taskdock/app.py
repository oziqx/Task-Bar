from __future__ import annotations

import fcntl
import os
import signal
import sys
from pathlib import Path
from typing import Optional

import gi

gi.require_version("Gtk", "3.0")
from gi.repository import GLib, Gtk

from .floating_orb import FloatingOrbWindow
from .storage import StorageService
from .task_panel import TaskPanelWindow
from .tray import SystemTrayController, ensure_tray_icon_png, show_desktop_notification


class TaskDockApp:
    def __init__(self) -> None:
        self._lock_file = None
        self._sync_timer_id: Optional[int] = None

        self._storage = StorageService()
        self._settings = self._storage.load_settings()
        self._tasks = self._storage.load_tasks()
        self._icon_path = ensure_tray_icon_png(self._storage.data_directory)

        self._orb = FloatingOrbWindow(
            settings=self._settings,
            on_toggle_panel=lambda: self.toggle_panel(False),
            on_sync_jira=lambda: self._panel.sync_jira_async(False),
            on_open_settings=lambda: self.open_panel(True),
            on_reset_position=self.reset_orb_position,
            on_exit=self.quit_app,
            on_offset_changed=self._on_orb_offset_changed,
        )

        self._panel = TaskPanelWindow(
            storage=self._storage,
            settings=self._settings,
            tasks=self._tasks,
            on_tasks_changed=self._refresh_badges,
            on_settings_changed=self._on_settings_changed,
            on_notifications_changed=self._refresh_badges,
            on_new_notification_arrived=self._on_new_notification,
            on_reset_position=self.reset_orb_position,
            on_exit=self.quit_app,
            on_open_state_changed=self._orb.set_panel_open_state,
        )

        self._tray = SystemTrayController(
            icon_path=self._icon_path,
            on_toggle_panel=lambda: self.toggle_panel(False),
            on_sync_jira=lambda: self._panel.sync_jira_async(False),
            on_open_settings=lambda: self.open_panel(True),
            on_reset_position=self.reset_orb_position,
            on_exit=self.quit_app,
        )

        self._refresh_badges()
        self._setup_jira_auto_sync()

    def acquire_single_instance(self) -> bool:
        uid = os.getuid() if hasattr(os, "getuid") else 0
        lock_path = Path(f"/tmp/taskdock-{uid}.lock")
        try:
            self._lock_file = open(lock_path, "w", encoding="utf-8")
            fcntl.flock(self._lock_file.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
            self._lock_file.write(str(os.getpid()))
            self._lock_file.flush()
            return True
        except OSError:
            return False

    def run(self) -> int:
        if not self.acquire_single_instance():
            return 0

        signal.signal(signal.SIGINT, lambda *_a: GLib.idle_add(self.quit_app))
        signal.signal(signal.SIGTERM, lambda *_a: GLib.idle_add(self.quit_app))

        self._orb.show_all()

        # Initial background Jira sync shortly after startup
        GLib.timeout_add(1500, self._initial_sync)

        Gtk.main()
        return 0

    def _initial_sync(self) -> bool:
        if self._settings.has_jira_credentials():
            self._panel.sync_jira_async(True)
        return False

    def _setup_jira_auto_sync(self) -> None:
        if self._sync_timer_id is not None:
            GLib.source_remove(self._sync_timer_id)
            self._sync_timer_id = None
        if self._settings.has_jira_credentials():
            mins = max(1, int(self._settings.jira_sync_minutes))
            self._sync_timer_id = GLib.timeout_add_seconds(mins * 60, self._on_auto_sync_tick)

    def _on_auto_sync_tick(self) -> bool:
        if self._settings.has_jira_credentials():
            self._panel.sync_jira_async(True)
            return True
        self._sync_timer_id = None
        return False

    def toggle_panel(self, open_settings: bool = False) -> None:
        if self._panel.get_visible():
            self._panel.hide_smoothly()
            return
        if self._panel.was_just_deactivated():
            return
        self.open_panel(open_settings)

    def open_panel(self, open_settings: bool = False) -> None:
        self._panel.show_near_orb(
            self._orb.get_anchor_rect(),
            self._orb.get_primary_workarea(),
            open_settings=open_settings,
        )

    def reset_orb_position(self) -> None:
        self._settings.vertical_offset = 78.0
        self._storage.save_settings(self._settings)
        self._orb.position_on_right_edge()

    def _on_orb_offset_changed(self, offset: float) -> None:
        self._settings.vertical_offset = offset
        self._storage.save_settings(self._settings)
        if self._panel.get_visible():
            self.open_panel(False)

    def _on_settings_changed(self) -> None:
        self._orb.apply_theme()
        self._orb.refresh_idle_opacity()
        self._setup_jira_auto_sync()

    def _refresh_badges(self) -> None:
        pending = sum(1 for t in self._tasks if not t.is_completed)
        unread = self._panel.get_unread_notification_count()
        self._orb.update_badge(pending)
        self._orb.update_notification_badge(unread)
        self._tray.update_tooltip(pending)

    def _on_new_notification(self, title: str, body: str) -> None:
        show_desktop_notification(title, body, self._icon_path)

    def quit_app(self) -> bool:
        if self._sync_timer_id is not None:
            GLib.source_remove(self._sync_timer_id)
            self._sync_timer_id = None
        try:
            self._panel.destroy()
            self._orb.destroy()
        except Exception:
            pass
        if self._lock_file is not None:
            try:
                fcntl.flock(self._lock_file.fileno(), fcntl.LOCK_UN)
                self._lock_file.close()
            except OSError:
                pass
        Gtk.main_quit()
        return False


def main() -> int:
    app = TaskDockApp()
    return app.run()


if __name__ == "__main__":
    sys.exit(main())
