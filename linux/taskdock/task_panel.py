from __future__ import annotations

import copy
import subprocess
import threading
import time
import webbrowser
from datetime import date, timedelta
from typing import Callable, Dict, List, Optional, Set, Tuple

import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
from gi.repository import Gdk, GLib, Gtk, Pango

from . import autostart
from .jira_service import JiraService
from .models import (
    AppSettings,
    JiraCommentItem,
    JiraNotification,
    JiraTransition,
    TaskItem,
    build_gtk_css,
    format_tr_day_month,
    priority_label,
    section_dot_hex,
)
from .storage import SecretProtector, StorageService


DRAG_TARGET_ENTRY = [Gtk.TargetEntry.new("taskdock/jira-task", Gtk.TargetFlags.SAME_APP, 42)]


def _open_url_or_path(target: str) -> None:
    if not target:
        return
    try:
        subprocess.Popen(["xdg-open", target], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        return
    except Exception:
        pass
    try:
        webbrowser.open(target)
    except Exception:
        pass


class TaskPanelWindow(Gtk.Window):
    PANEL_WIDTH = 398
    PANEL_HEIGHT = 564

    def __init__(
        self,
        storage: StorageService,
        settings: AppSettings,
        tasks: List[TaskItem],
        on_tasks_changed: Callable[[], None],
        on_settings_changed: Callable[[], None],
        on_notifications_changed: Callable[[], None],
        on_new_notification_arrived: Callable[[str, str], None],
        on_reset_position: Callable[[], None],
        on_exit: Callable[[], None],
        on_open_state_changed: Callable[[bool], None],
    ) -> None:
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self._storage = storage
        self._settings = settings
        self._tasks = tasks
        self._notifications: List[JiraNotification] = storage.load_notifications()
        self._jira_current_user = ""

        self._on_tasks_changed = on_tasks_changed
        self._on_settings_changed = on_settings_changed
        self._on_notifications_changed = on_notifications_changed
        self._on_new_notification_arrived = on_new_notification_arrived
        self._on_reset_position = on_reset_position
        self._on_exit = on_exit
        self._on_open_state_changed = on_open_state_changed

        self._active_filter = "all"  # all, pending, jira, local, done
        self._expanded_task_id: Optional[str] = None
        self._view_mode = "tasks"  # tasks, notifications, settings
        self._settings_tab = 0  # 0=Genel, 1=Jira
        self._last_deactivated = 0.0

        self._collapsed_sections: Set[str] = self._parse_collapsed_sections()
        self._pending_new_task_title: Optional[str] = None
        self._status_message: Optional[str] = None
        self._status_is_error = False
        self._status_timer_id: Optional[int] = None
        self._is_syncing_jira = False

        # Drag-and-drop state
        self._dragging_task: Optional[TaskItem] = None
        self._drag_source_col: Optional[str] = None

        # Cached transitions & comments for currently expanded Jira card
        self._transitions_for_key: Optional[str] = None
        self._active_transitions: List[JiraTransition] = []
        self._loading_transitions = False

        self._comments_for_key: Optional[str] = None
        self._active_comments: List[JiraCommentItem] = []
        self._loading_comments = False
        self._posting_comment = False
        self._adding_new_comment = False
        self._editing_comment_id: Optional[str] = None

        # Jira settings test state
        self._jira_testing = False
        self._jira_test_msg: Optional[str] = None
        self._jira_test_error = False

        # CSS Provider
        self._css_provider = Gtk.CssProvider()
        Gtk.StyleContext.add_provider_for_screen(
            Gdk.Screen.get_default(),
            self._css_provider,
            Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION,
        )

        # Window setup
        self.set_title("TaskDock")
        self.set_decorated(False)
        self.set_resizable(False)
        self.set_app_paintable(True)
        self.set_keep_above(True)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_type_hint(Gdk.WindowTypeHint.DIALOG)
        self.set_default_size(self.PANEL_WIDTH, self.PANEL_HEIGHT)
        self.set_size_request(self.PANEL_WIDTH, self.PANEL_HEIGHT)
        self.get_style_context().add_class("taskdock-panel")

        screen = self.get_screen()
        visual = screen.get_rgba_visual()
        if visual is not None and screen.is_composited():
            self.set_visual(visual)

        self.connect("focus-out-event", self._on_focus_out)
        self.connect("key-press-event", self._on_key_press)
        self.connect("delete-event", lambda _w, _e: (self.hide_smoothly(), True)[1])

        self._build_shell()
        self._load_jira_inputs_once()
        self.apply_theme()

    # ==================== PUBLIC API ====================

    def get_unread_notification_count(self) -> int:
        return sum(1 for n in self._notifications if not n.is_read)

    def was_just_deactivated(self) -> bool:
        return (time.monotonic() - self._last_deactivated) < 0.28

    def apply_theme(self) -> None:
        self._css_provider.load_from_data(build_gtk_css(self._settings.dark_theme))
        self._refresh_header()
        self._refresh_active_view()

    def show_near_orb(self, orb_rect: Tuple[int, int, int, int], workarea: Gdk.Rectangle, open_settings: bool = False) -> None:
        if open_settings:
            self._view_mode = "settings"

        ox, oy, _ow, _oh = orb_rect
        x = ox - self.PANEL_WIDTH - 6
        y = oy + 2
        if x < workarea.x + 10:
            x = workarea.x + 10
        if y + self.PANEL_HEIGHT > workarea.y + workarea.height - 10:
            y = workarea.y + workarea.height - self.PANEL_HEIGHT - 10
        if y < workarea.y + 10:
            y = workarea.y + 10

        self._refresh_header()
        self._switch_view_mode(self._view_mode)
        self.move(x, y)
        self.show_all()
        self._apply_visibility_guards()
        self.present()
        self._on_open_state_changed(True)

    def hide_smoothly(self) -> None:
        if not self.get_visible():
            return
        self.hide()
        self._on_open_state_changed(False)

    # ==================== UI SHELL ====================

    def _build_shell(self) -> None:
        shell = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
        shell.get_style_context().add_class("panel-shell")
        self.add(shell)

        # ---- Header ----
        header_wrap = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        header_wrap.set_margin_top(14)
        header_wrap.set_margin_start(16)
        header_wrap.set_margin_end(14)
        header_wrap.set_margin_bottom(8)
        shell.pack_start(header_wrap, False, False, 0)

        top_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        header_wrap.pack_start(top_row, False, False, 0)

        title_col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        top_row.pack_start(title_col, True, True, 0)

        title_line = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=7)
        title_col.pack_start(title_line, False, False, 0)

        self._head_dot = Gtk.Label()
        self._head_dot.set_markup("<span foreground='#6366F1'>●</span>")
        title_line.pack_start(self._head_dot, False, False, 0)

        self._head_title = Gtk.Label(label="Haftalık Görevler")
        self._head_title.set_xalign(0)
        self._head_title.get_style_context().add_class("title-text")
        title_line.pack_start(self._head_title, False, False, 0)

        self._head_sub = Gtk.Label(label="")
        self._head_sub.set_xalign(0)
        self._head_sub.set_margin_start(15)
        self._head_sub.get_style_context().add_class("sub-text")
        title_col.pack_start(self._head_sub, False, False, 0)

        # Action icons row: Bell, Sync, Pin, Settings, Close
        btn_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=4)
        btn_row.set_valign(Gtk.Align.START)
        top_row.pack_end(btn_row, False, False, 0)

        # Bell button with badge overlay
        bell_overlay = Gtk.Overlay()
        self._bell_btn = Gtk.Button(label="🔔")
        self._bell_btn.set_tooltip_text("Jira Bildirimleri")
        self._bell_btn.get_style_context().add_class("icon-btn")
        self._bell_btn.connect("clicked", self._on_bell_clicked)
        bell_overlay.add(self._bell_btn)

        self._bell_badge = Gtk.Label(label="")
        self._bell_badge.get_style_context().add_class("unread-badge")
        self._bell_badge.set_halign(Gtk.Align.END)
        self._bell_badge.set_valign(Gtk.Align.START)
        self._bell_badge.set_no_show_all(True)
        bell_overlay.add_overlay(self._bell_badge)
        self._bell_overlay = bell_overlay
        btn_row.pack_start(bell_overlay, False, False, 0)

        self._sync_btn = Gtk.Button(label="↻")
        self._sync_btn.set_tooltip_text("Jira'yı Eşitle")
        self._sync_btn.get_style_context().add_class("icon-btn")
        self._sync_btn.connect("clicked", lambda _b: self.sync_jira_async(False))
        btn_row.pack_start(self._sync_btn, False, False, 0)

        self._pin_btn = Gtk.Button(label="📌")
        self._pin_btn.set_tooltip_text("Paneli Sabitle")
        self._pin_btn.get_style_context().add_class("icon-btn")
        self._pin_btn.connect("clicked", self._on_pin_clicked)
        btn_row.pack_start(self._pin_btn, False, False, 0)

        self._settings_btn = Gtk.Button(label="⚙")
        self._settings_btn.set_tooltip_text("Ayarlar")
        self._settings_btn.get_style_context().add_class("icon-btn")
        self._settings_btn.connect("clicked", self._on_settings_clicked)
        btn_row.pack_start(self._settings_btn, False, False, 0)

        close_btn = Gtk.Button(label="✕")
        close_btn.set_tooltip_text("Kapat (Esc)")
        close_btn.get_style_context().add_class("icon-btn")
        close_btn.connect("clicked", lambda _b: self.hide_smoothly())
        btn_row.pack_start(close_btn, False, False, 0)

        # Weekly progress bar
        self._progress = Gtk.ProgressBar()
        self._progress.get_style_context().add_class("week-progress")
        header_wrap.pack_start(self._progress, False, False, 0)

        # ---- Main Stack: Tasks / Notifications / Settings ----
        self._stack = Gtk.Stack()
        self._stack.set_transition_type(Gtk.StackTransitionType.CROSSFADE)
        self._stack.set_transition_duration(120)
        shell.pack_start(self._stack, True, True, 0)

        self._tasks_page = self._build_tasks_page()
        self._notifs_page = self._build_notifications_page()
        self._settings_page = self._build_settings_page()

        self._stack.add_named(self._tasks_page, "tasks")
        self._stack.add_named(self._notifs_page, "notifications")
        self._stack.add_named(self._settings_page, "settings")

    def _build_tasks_page(self) -> Gtk.Box:
        page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        page.set_margin_start(14)
        page.set_margin_end(14)
        page.set_margin_bottom(12)

        # Quick add box
        qa_box = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        qa_box.get_style_context().add_class("quick-add-box")
        page.pack_start(qa_box, False, False, 0)

        self._quick_entry = Gtk.Entry()
        self._quick_entry.set_placeholder_text("Yeni görev ekle... (Enter)")
        self._quick_entry.get_style_context().add_class("flat-entry")
        self._quick_entry.connect("activate", lambda _e: self._handle_quick_add_submit())
        qa_box.pack_start(self._quick_entry, True, True, 0)

        add_btn = Gtk.Button(label="+")
        add_btn.set_tooltip_text("Görev Ekle")
        add_btn.get_style_context().add_class("btn-accent")
        add_btn.connect("clicked", lambda _b: self._handle_quick_add_submit())
        qa_box.pack_end(add_btn, False, False, 0)

        # Filter pills row
        self._filter_bar = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=4)
        page.pack_start(self._filter_bar, False, False, 0)

        # "Lokal mi Jira mı?" choice bar (hidden by default)
        self._choice_bar = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        self._choice_bar.get_style_context().add_class("choice-banner")
        self._choice_bar.set_no_show_all(True)
        lbl = Gtk.Label(label="Nereye eklensin?")
        lbl.set_xalign(0)
        self._choice_bar.pack_start(lbl, True, True, 0)

        loc_btn = Gtk.Button(label="Lokal")
        loc_btn.get_style_context().add_class("btn-pill")
        loc_btn.connect("clicked", self._on_choose_local)
        self._choice_bar.pack_start(loc_btn, False, False, 0)

        self._choice_jira_btn = Gtk.Button(label="Jira")
        self._choice_jira_btn.get_style_context().add_class("btn-jira")
        self._choice_jira_btn.connect("clicked", self._on_choose_jira)
        self._choice_bar.pack_start(self._choice_jira_btn, False, False, 0)

        cancel_btn = Gtk.Button(label="✕")
        cancel_btn.get_style_context().add_class("icon-btn")
        cancel_btn.connect("clicked", self._on_cancel_choice)
        self._choice_bar.pack_start(cancel_btn, False, False, 0)
        page.pack_start(self._choice_bar, False, False, 0)

        # Status toast label
        self._status_lbl = Gtk.Label(label="")
        self._status_lbl.set_xalign(0)
        self._status_lbl.set_ellipsize(Pango.EllipsizeMode.END)
        self._status_lbl.get_style_context().add_class("status-toast")
        self._status_lbl.set_no_show_all(True)
        page.pack_start(self._status_lbl, False, False, 0)

        # Scrollable task list
        self._task_scroll = Gtk.ScrolledWindow()
        self._task_scroll.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        self._task_scroll.set_propagate_natural_height(False)
        page.pack_start(self._task_scroll, True, True, 0)

        self._task_list_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        self._task_list_box.set_margin_end(4)
        self._task_scroll.add(self._task_list_box)

        return page

    def _build_notifications_page(self) -> Gtk.Box:
        page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        page.set_margin_start(14)
        page.set_margin_end(14)
        page.set_margin_bottom(12)

        top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        page.pack_start(top, False, False, 0)

        back_btn = Gtk.Button(label="← Görevler")
        back_btn.get_style_context().add_class("btn-pill")
        back_btn.connect("clicked", lambda _b: self._switch_view_mode("tasks"))
        top.pack_start(back_btn, False, False, 0)

        self._clear_notifs_btn = Gtk.Button(label="Temizle")
        self._clear_notifs_btn.get_style_context().add_class("btn-pill")
        self._clear_notifs_btn.connect("clicked", self._on_clear_notifications)
        top.pack_end(self._clear_notifs_btn, False, False, 0)

        self._read_all_btn = Gtk.Button(label="Tümünü Oku")
        self._read_all_btn.get_style_context().add_class("btn-jira-soft")
        self._read_all_btn.connect("clicked", self._on_mark_all_read)
        top.pack_end(self._read_all_btn, False, False, 0)

        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        page.pack_start(sc, True, True, 0)

        self._notifs_list_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=7)
        self._notifs_list_box.set_margin_end(4)
        sc.add(self._notifs_list_box)
        return page

    def _build_settings_page(self) -> Gtk.Box:
        page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        page.set_margin_start(14)
        page.set_margin_end(14)
        page.set_margin_bottom(12)

        # Top tab bar: ← Görevler | Genel | Jira Bağlantısı
        top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        page.pack_start(top, False, False, 0)

        back_btn = Gtk.Button(label="← Görevler")
        back_btn.get_style_context().add_class("btn-pill")
        back_btn.connect("clicked", lambda _b: self._switch_view_mode("tasks"))
        top.pack_start(back_btn, False, False, 0)

        self._tab_gen_btn = Gtk.Button(label="Genel")
        self._tab_gen_btn.get_style_context().add_class("filter-pill")
        self._tab_gen_btn.connect("clicked", lambda _b: self._switch_settings_tab(0))
        top.pack_start(self._tab_gen_btn, False, False, 0)

        self._tab_jira_btn = Gtk.Button(label="Jira Bağlantısı")
        self._tab_jira_btn.get_style_context().add_class("filter-pill")
        self._tab_jira_btn.get_style_context().add_class("jira")
        self._tab_jira_btn.connect("clicked", lambda _b: self._switch_settings_tab(1))
        top.pack_start(self._tab_jira_btn, False, False, 0)

        self._settings_stack = Gtk.Stack()
        page.pack_start(self._settings_stack, True, True, 0)

        self._settings_stack.add_named(self._build_general_settings_tab(), "general")
        self._settings_stack.add_named(self._build_jira_settings_tab(), "jira")
        return page

    def _build_general_settings_tab(self) -> Gtk.ScrolledWindow:
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)

        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        box.set_margin_end(4)
        sc.add(box)

        # Card 1: Toggles
        card1 = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        card1.get_style_context().add_class("settings-card")
        box.pack_start(card1, False, False, 0)

        self._sw_autostart = self._add_toggle_row(
            card1,
            "Sistem açılınca otomatik başlat",
            "Giriş yapıldığında sağ üst simge otomatik gelir",
            autostart.is_autostart_enabled(),
            lambda val: autostart.set_autostart(val),
            True,
        )
        self._sw_dark = self._add_toggle_row(
            card1,
            "Koyu tema",
            "Koyu ve açık görünüm arasında geç",
            self._settings.dark_theme,
            self._on_toggle_dark_theme,
            True,
        )
        self._sw_dim = self._add_toggle_row(
            card1,
            "Beklemede simgeyi soluklaştır",
            "Çalışırken dikkat dağıtmaz, üzerine gelince netleşir",
            self._settings.dim_when_idle,
            self._on_toggle_dim,
            True,
        )
        self._sw_popup = self._add_toggle_row(
            card1,
            "Jira bildirim uyarısı (popup)",
            "Yorum veya kolon değişiminde masaüstü bildirimi göster",
            self._settings.jira_popup_alerts,
            self._on_toggle_popup,
            False,
        )

        # Card 2: Quick actions
        card2 = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        card2.get_style_context().add_class("settings-card")
        box.pack_start(card2, False, False, 0)

        self._add_action_row(
            card2,
            "Simgeyi başlangıç konumuna al",
            "Sağ üstün biraz altına geri hizalar",
            "Sıfırla",
            self._on_reset_position,
            True,
        )
        self._add_action_row(
            card2,
            "Tamamlanan lokal görevleri temizle",
            "Yeni haftaya temiz bir sayfa ile başla",
            "Temizle",
            self._on_clear_completed_local,
            True,
        )
        self._add_action_row(
            card2,
            "Veri klasörünü aç",
            "Görevlerin saklandığı JSON dosyalarını gör",
            "Aç",
            lambda: _open_url_or_path(self._storage.data_directory),
            False,
        )

        exit_btn = Gtk.Button(label="Uygulamadan Çık")
        exit_btn.get_style_context().add_class("btn-danger-soft")
        exit_btn.connect("clicked", lambda _b: self._on_exit())
        box.pack_start(exit_btn, False, False, 0)

        return sc

    def _build_jira_settings_tab(self) -> Gtk.ScrolledWindow:
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)

        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        box.set_margin_end(4)
        sc.add(box)

        # Top card: Enable toggle + Cloud/Server selector
        top_card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        top_card.get_style_context().add_class("settings-card")
        box.pack_start(top_card, False, False, 0)

        self._sw_jira_enabled = self._add_toggle_row(
            top_card,
            "Jira bağlantısını etkinleştir",
            "Görevleri çek, düzenle ve Jira'da yeni görev aç",
            self._settings.jira_enabled,
            self._on_toggle_jira_enabled,
            True,
        )

        mode_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        top_card.pack_start(mode_row, False, False, 0)

        self._mode_cloud_btn = Gtk.Button(label="Jira Cloud (.atlassian)")
        self._mode_cloud_btn.get_style_context().add_class("filter-pill")
        self._mode_cloud_btn.get_style_context().add_class("jira")
        self._mode_cloud_btn.connect("clicked", lambda _b: self._set_jira_mode("cloud"))
        mode_row.pack_start(self._mode_cloud_btn, True, True, 0)

        self._mode_server_btn = Gtk.Button(label="Server / Data Center")
        self._mode_server_btn.get_style_context().add_class("filter-pill")
        self._mode_server_btn.get_style_context().add_class("jira")
        self._mode_server_btn.connect("clicked", lambda _b: self._set_jira_mode("server"))
        mode_row.pack_start(self._mode_server_btn, True, True, 0)

        # Form card
        form_card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        form_card.get_style_context().add_class("settings-card")
        box.pack_start(form_card, False, False, 0)

        self._jira_url_entry = self._add_form_entry(form_card, "JIRA URL", "https://sirket.atlassian.net", False)
        self._jira_url_entry.connect("changed", self._on_jira_url_changed)
        self._jira_email_entry = self._add_form_entry(
            form_card, "E-POSTA / KULLANICI ADI", "ad@sirket.com (Server PAT için boş)", False
        )
        self._jira_token_entry = self._add_form_entry(
            form_card, "API TOKEN / PAT (KEYRING ŞİFRELİ)", "API Token veya PAT", True
        )

        split_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        form_card.pack_start(split_row, False, False, 0)

        proj_col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3)
        self._jira_project_entry = self._add_form_entry(proj_col, "PROJE KODU (OTOMATİK)", "Otomatik bulunur", False)
        split_row.pack_start(proj_col, True, True, 0)

        type_col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3)
        self._jira_type_entry = self._add_form_entry(type_col, "GÖREV TİPİ", "Task", False)
        split_row.pack_start(type_col, True, True, 0)

        # Buttons: Test & Save+Sync
        btn_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        box.pack_start(btn_row, False, False, 0)

        self._jira_test_btn = Gtk.Button(label="Bağlantıyı Test Et")
        self._jira_test_btn.get_style_context().add_class("btn-pill")
        self._jira_test_btn.connect("clicked", lambda _b: self._test_jira_connection_async())
        btn_row.pack_start(self._jira_test_btn, True, True, 0)

        save_btn = Gtk.Button(label="Kaydet & Eşitle")
        save_btn.get_style_context().add_class("btn-jira")
        save_btn.connect("clicked", self._on_save_and_sync_jira)
        btn_row.pack_start(save_btn, True, True, 0)

        # Test result / helper info
        self._jira_test_lbl = Gtk.Label(
            label="Token GNOME Keyring / Secret Service ile güvenli saklanır.\nCloud: id.atlassian.com > Security > API Tokens"
        )
        self._jira_test_lbl.set_xalign(0)
        self._jira_test_lbl.set_line_wrap(True)
        self._jira_test_lbl.get_style_context().add_class("sub-text")
        box.pack_start(self._jira_test_lbl, False, False, 0)

        return sc

    def _add_toggle_row(
        self,
        parent: Gtk.Box,
        title: str,
        desc: str,
        initial: bool,
        on_toggled: Callable[[bool], None],
        with_divider: bool,
    ) -> Gtk.Switch:
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        txt_col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        t_lbl = Gtk.Label(label=title)
        t_lbl.set_xalign(0)
        t_lbl.get_style_context().add_class("task-title")
        d_lbl = Gtk.Label(label=desc)
        d_lbl.set_xalign(0)
        d_lbl.set_line_wrap(True)
        d_lbl.get_style_context().add_class("sub-text")
        txt_col.pack_start(t_lbl, False, False, 0)
        txt_col.pack_start(d_lbl, False, False, 0)
        row.pack_start(txt_col, True, True, 0)

        sw = Gtk.Switch()
        sw.set_active(initial)
        sw.set_valign(Gtk.Align.CENTER)
        sw.connect("state-set", lambda _s, state, fn=on_toggled: (fn(bool(state)), False)[1])
        row.pack_end(sw, False, False, 0)
        parent.pack_start(row, False, False, 0)

        if with_divider:
            sep = Gtk.Separator(orientation=Gtk.Orientation.HORIZONTAL)
            sep.get_style_context().add_class("subtle-div")
            parent.pack_start(sep, False, False, 0)
        return sw

    def _add_action_row(
        self,
        parent: Gtk.Box,
        title: str,
        desc: str,
        btn_label: str,
        on_click: Callable[[], None],
        with_divider: bool,
    ) -> None:
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        txt_col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        t_lbl = Gtk.Label(label=title)
        t_lbl.set_xalign(0)
        t_lbl.get_style_context().add_class("task-title")
        d_lbl = Gtk.Label(label=desc)
        d_lbl.set_xalign(0)
        d_lbl.set_line_wrap(True)
        d_lbl.get_style_context().add_class("sub-text")
        txt_col.pack_start(t_lbl, False, False, 0)
        txt_col.pack_start(d_lbl, False, False, 0)
        row.pack_start(txt_col, True, True, 0)

        btn = Gtk.Button(label=btn_label)
        btn.set_valign(Gtk.Align.CENTER)
        btn.get_style_context().add_class("btn-pill")
        btn.connect("clicked", lambda _b, fn=on_click: fn())
        row.pack_end(btn, False, False, 0)
        parent.pack_start(row, False, False, 0)

        if with_divider:
            sep = Gtk.Separator(orientation=Gtk.Orientation.HORIZONTAL)
            sep.get_style_context().add_class("subtle-div")
            parent.pack_start(sep, False, False, 0)

    def _add_form_entry(self, parent: Gtk.Box, label: str, placeholder: str, secret: bool) -> Gtk.Entry:
        lbl = Gtk.Label(label=label)
        lbl.set_xalign(0)
        lbl.get_style_context().add_class("field-label")
        parent.pack_start(lbl, False, False, 0)

        ent = Gtk.Entry()
        ent.set_placeholder_text(placeholder)
        ent.get_style_context().add_class("box-entry")
        if secret:
            ent.set_visibility(False)
            ent.set_invisible_char("•")
        parent.pack_start(ent, False, False, 0)
        return ent

    # ==================== VIEW SWITCHING & HEADER ====================

    def _apply_visibility_guards(self) -> None:
        show_jira_btns = self._settings.has_jira_credentials()
        self._bell_overlay.set_visible(show_jira_btns or len(self._notifications) > 0)
        self._sync_btn.set_visible(show_jira_btns and self._view_mode != "settings")
        self._progress.set_visible(self._view_mode == "tasks")

        unread = self.get_unread_notification_count()
        self._bell_badge.set_visible(unread > 0)
        if unread > 0:
            self._bell_badge.set_text("9+" if unread > 9 else str(unread))

        show_choice = bool(self._pending_new_task_title) and self._view_mode == "tasks"
        if show_choice:
            self._choice_bar.show_all()
        else:
            self._choice_bar.hide()
        self._status_lbl.set_visible(bool(self._status_message) and self._view_mode == "tasks")

    def _switch_view_mode(self, mode: str) -> None:
        self._view_mode = mode
        self._stack.set_visible_child_name(mode)
        self._refresh_header()
        self._refresh_active_view()
        self._apply_visibility_guards()

    def _switch_settings_tab(self, idx: int) -> None:
        self._settings_tab = idx
        self._settings_stack.set_visible_child_name("general" if idx == 0 else "jira")
        self._refresh_settings_tab_styles()

    def _refresh_settings_tab_styles(self) -> None:
        ctx_g = self._tab_gen_btn.get_style_context()
        ctx_j = self._tab_jira_btn.get_style_context()
        if self._settings_tab == 0:
            ctx_g.add_class("active")
            ctx_j.remove_class("active")
        else:
            ctx_g.remove_class("active")
            ctx_j.add_class("active")

        is_cloud = (self._settings.jira_mode or "cloud").lower() == "cloud"
        if is_cloud:
            self._mode_cloud_btn.get_style_context().add_class("active")
            self._mode_server_btn.get_style_context().remove_class("active")
        else:
            self._mode_cloud_btn.get_style_context().remove_class("active")
            self._mode_server_btn.get_style_context().add_class("active")

    def _refresh_header(self) -> None:
        unread = self.get_unread_notification_count()
        if self._view_mode == "settings":
            self._head_dot.set_markup("<span foreground='#6366F1'>●</span>")
            self._head_title.set_text("Ayarlar")
            self._head_sub.set_text("Başlangıç, tema ve Jira bağlantısı")
        elif self._view_mode == "notifications":
            self._head_dot.set_markup("<span foreground='#EF4444'>●</span>")
            self._head_title.set_text("Jira Bildirimleri")
            self._head_sub.set_text(
                f"{unread} okunmamış bildirim" if unread > 0 else "Tüm bildirimler okundu"
            )
        else:
            self._head_dot.set_markup("<span foreground='#6366F1'>●</span>")
            self._head_title.set_text("Haftalık Görevler")
            self._head_sub.set_text(self._build_week_subtitle())

        # Header button active states
        self._set_class(self._pin_btn, "active", self._settings.is_pinned)
        self._set_class(self._settings_btn, "active", self._view_mode == "settings")
        self._set_class(self._bell_btn, "active", self._view_mode == "notifications")
        self._set_class(self._bell_btn, "alert", unread > 0 and self._view_mode != "notifications")
        self._set_class(self._sync_btn, "active", self._is_syncing_jira)

        # Progress bar
        total = len(self._tasks)
        done = sum(1 for t in self._tasks if t.is_completed)
        self._progress.set_fraction(done / total if total > 0 else 0.0)
        self._apply_visibility_guards()

    def _refresh_active_view(self) -> None:
        if self._view_mode == "tasks":
            self._rebuild_filter_bar()
            self._rebuild_task_list()
        elif self._view_mode == "notifications":
            self._rebuild_notifications_list()
        else:
            self._refresh_settings_tab_styles()

    def _build_week_subtitle(self) -> str:
        today = date.today()
        monday = today - timedelta(days=today.weekday())
        sunday = monday + timedelta(days=6)
        pending = sum(1 for t in self._tasks if not t.is_completed)
        status = "Tüm görevler tamamlandı" if pending == 0 else f"{pending} görev kaldı"
        return f"{format_tr_day_month(monday)} - {format_tr_day_month(sunday)}  ·  {status}"

    @staticmethod
    def _set_class(widget: Gtk.Widget, cls_name: str, enabled: bool) -> None:
        ctx = widget.get_style_context()
        if enabled:
            ctx.add_class(cls_name)
        else:
            ctx.remove_class(cls_name)

    def _show_status(self, msg: str, is_error: bool = False) -> None:
        self._status_message = msg
        self._status_is_error = is_error
        self._status_lbl.set_text(msg)
        self._set_class(self._status_lbl, "error", is_error)
        self._status_lbl.set_visible(bool(msg) and self._view_mode == "tasks")

        if self._status_timer_id is not None:
            GLib.source_remove(self._status_timer_id)
            self._status_timer_id = None
        if msg and not is_error:
            self._status_timer_id = GLib.timeout_add(4000, self._clear_status_timeout)

    def _clear_status_timeout(self) -> bool:
        self._status_timer_id = None
        if not self._status_is_error:
            self._status_message = None
            self._status_lbl.set_visible(False)
        return False

    # ==================== EVENTS ====================

    def _on_focus_out(self, _w: Gtk.Widget, _ev: Gdk.EventFocus) -> bool:
        if not self._settings.is_pinned and self._dragging_task is None and self.get_visible():
            self._last_deactivated = time.monotonic()
            self.hide_smoothly()
        return False

    def _on_key_press(self, _w: Gtk.Widget, ev: Gdk.EventKey) -> bool:
        if ev.keyval == Gdk.KEY_Escape:
            if self._adding_new_comment or self._editing_comment_id is not None:
                self._adding_new_comment = False
                self._editing_comment_id = None
                self._rebuild_task_list()
                return True
            if self._pending_new_task_title:
                self._pending_new_task_title = None
                self._apply_visibility_guards()
                return True
            if self._view_mode != "tasks":
                self._switch_view_mode("tasks")
                return True
            if self._expanded_task_id is not None:
                self._expanded_task_id = None
                self._rebuild_task_list()
                return True
            self.hide_smoothly()
            return True
        return False

    def _on_bell_clicked(self, _b: Gtk.Button) -> None:
        self._switch_view_mode("tasks" if self._view_mode == "notifications" else "notifications")

    def _on_pin_clicked(self, _b: Gtk.Button) -> None:
        self._settings.is_pinned = not self._settings.is_pinned
        self._storage.save_settings(self._settings)
        self._refresh_header()

    def _on_settings_clicked(self, _b: Gtk.Button) -> None:
        self._switch_view_mode("tasks" if self._view_mode == "settings" else "settings")

    # ==================== QUICK ADD & CHOICE BAR ====================

    def _handle_quick_add_submit(self) -> None:
        title = self._quick_entry.get_text().strip()
        if not title:
            return
        self._quick_entry.set_text("")
        if self._settings.has_jira_credentials():
            self._pending_new_task_title = title
            pk = self._settings.jira_project_key.strip()
            self._choice_jira_btn.set_label(f"Jira ({pk})" if pk else "Jira")
            self._apply_visibility_guards()
        else:
            self._add_local_task(title)

    def _on_choose_local(self, _b: Gtk.Button) -> None:
        title = self._pending_new_task_title
        self._pending_new_task_title = None
        self._apply_visibility_guards()
        if title:
            self._add_local_task(title)

    def _on_choose_jira(self, _b: Gtk.Button) -> None:
        title = self._pending_new_task_title
        self._pending_new_task_title = None
        self._apply_visibility_guards()
        if title:
            self._create_jira_task_async(title)

    def _on_cancel_choice(self, _b: Gtk.Button) -> None:
        self._pending_new_task_title = None
        self._apply_visibility_guards()

    def _add_local_task(self, title: str) -> None:
        item = TaskItem(title=title, priority="medium", day_tag="Genel", is_completed=False)
        self._tasks.insert(0, item)
        if self._active_filter in ("done", "jira"):
            self._active_filter = "local"
        self._save_and_notify_tasks()
        self._rebuild_filter_bar()
        self._rebuild_task_list()

    # ==================== FILTERS & 5-STAGE SECTIONS ====================

    def _parse_collapsed_sections(self) -> Set[str]:
        raw = self._settings.collapsed_sections
        if raw is None:
            raw = "In Progress,In Review,Done"
        return {p.strip() for p in raw.split(",") if p.strip()}

    def _save_collapsed_sections(self) -> None:
        self._settings.collapsed_sections = ",".join(sorted(self._collapsed_sections))
        self._storage.save_settings(self._settings)

    def _rebuild_filter_bar(self) -> None:
        for ch in list(self._filter_bar.get_children()):
            self._filter_bar.remove(ch)

        total = len(self._tasks)
        done = sum(1 for t in self._tasks if t.is_completed)
        pending = total - done
        jira_cnt = sum(1 for t in self._tasks if t.is_jira)
        local_cnt = total - jira_cnt

        pills: List[Tuple[str, str]] = [
            (f"Tümü ({total})", "all"),
            (f"Açık ({pending})", "pending"),
        ]
        if self._settings.has_jira_credentials() or jira_cnt > 0:
            pills.append((f"Jira ({jira_cnt})", "jira"))
        pills.append((f"Lokal ({local_cnt})", "local"))
        pills.append((f"Bitti ({done})", "done"))

        for label, key in pills:
            btn = Gtk.Button(label=label)
            btn.get_style_context().add_class("filter-pill")
            if key == "jira":
                btn.get_style_context().add_class("jira")
            if self._active_filter == key:
                btn.get_style_context().add_class("active")
            btn.connect("clicked", lambda _b, k=key: self._select_filter(k))
            self._filter_bar.pack_start(btn, False, False, 0)
        self._filter_bar.show_all()

    def _select_filter(self, key: str) -> None:
        self._active_filter = key
        self._rebuild_filter_bar()
        self._rebuild_task_list()

    def _get_filtered_tasks(self) -> List[TaskItem]:
        out = []
        for t in self._tasks:
            if self._active_filter == "pending" and t.is_completed:
                continue
            if self._active_filter == "jira" and not t.is_jira:
                continue
            if self._active_filter == "local" and t.is_jira:
                continue
            if self._active_filter == "done" and not t.is_completed:
                continue
            out.append(t)
        return out

    def _build_ordered_groups(self, visible: List[TaskItem]) -> List[Tuple[str, List[TaskItem]]]:
        local_items: List[TaskItem] = []
        buckets: Dict[str, List[TaskItem]] = {}
        for t in visible:
            if not t.is_jira:
                local_items.append(t)
            else:
                col = JiraService.normalize_column_key(t.jira_status, t.is_completed)
                buckets.setdefault(col, []).append(t)

        groups: List[Tuple[str, List[TaskItem]]] = []
        if self._active_filter != "jira" and local_items:
            groups.append(("Lokal Görevler", local_items))

        always_five = (self._active_filter == "jira") or (self._dragging_task is not None)
        for col in ("Daily Task", "To Do", "In Progress", "In Review"):
            items = buckets.pop(col, [])
            if always_five or items:
                groups.append((col, items))

        done_items = buckets.pop("Done", [])
        for extra_col, extra_items in buckets.items():
            if extra_items:
                groups.append((extra_col, extra_items))

        if (self._active_filter != "pending" or self._dragging_task is not None) and (always_five or done_items):
            groups.append(("Done", done_items))

        return groups

    # ==================== TASK LIST RENDERING ====================

    def _rebuild_task_list(self) -> None:
        for ch in list(self._task_list_box.get_children()):
            self._task_list_box.remove(ch)

        visible = self._get_filtered_tasks()
        has_any_jira = any(t.is_jira for t in visible)
        use_groups = (self._active_filter == "jira") or (
            self._active_filter in ("all", "pending") and (has_any_jira or self._settings.has_jira_credentials())
        )

        if not visible and not use_groups:
            self._append_empty_state()
            self._task_list_box.show_all()
            return

        if not use_groups:
            for item in visible:
                self._task_list_box.pack_start(self._build_task_card(item), False, False, 0)
        else:
            groups = self._build_ordered_groups(visible)
            if not groups:
                self._append_empty_state()
            else:
                for sec_key, items in groups:
                    is_collapsed = sec_key in self._collapsed_sections
                    sec_widget = self._build_section_block(sec_key, items, is_collapsed)
                    self._task_list_box.pack_start(sec_widget, False, False, 0)

        self._task_list_box.show_all()

    def _append_empty_state(self) -> None:
        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        card.get_style_context().add_class("settings-card")
        card.set_margin_top(14)

        heading_map = {
            "jira": "Jira görevi bulunamadı",
            "local": "Lokal görev bulunamadı",
            "done": "Henüz tamamlanan görev yok",
        }
        h = Gtk.Label(label=heading_map.get(self._active_filter, "Harika, liste tertemiz!"))
        h.get_style_context().add_class("task-title")
        d = Gtk.Label(label="Yukarıdan hemen yeni görev ekleyebilir\nveya Ayarlar'dan Jira'ya bağlanabilirsin.")
        d.set_justify(Gtk.Justification.CENTER)
        d.get_style_context().add_class("sub-text")
        card.pack_start(h, False, False, 4)
        card.pack_start(d, False, False, 2)
        self._task_list_box.pack_start(card, False, False, 0)

    def _build_section_block(self, sec_key: str, items: List[TaskItem], is_collapsed: bool) -> Gtk.Box:
        wrapper = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=5)

        header_eb = Gtk.EventBox()
        header_box = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        header_box.get_style_context().add_class("section-header")
        if is_collapsed:
            header_box.get_style_context().add_class("collapsed")
        header_eb.add(header_box)

        dot_hex = section_dot_hex(sec_key, self._settings.dark_theme)
        dot = Gtk.Label()
        dot.set_markup(f"<span foreground='{dot_hex}'>●</span>")
        header_box.pack_start(dot, False, False, 0)

        title = Gtk.Label(label=sec_key)
        title.get_style_context().add_class("task-title" if items else "sub-text")
        header_box.pack_start(title, False, False, 0)

        cnt = Gtk.Label(label=str(len(items)))
        cnt.get_style_context().add_class("section-count")
        header_box.pack_start(cnt, False, False, 0)

        spacer = Gtk.Box()
        header_box.pack_start(spacer, True, True, 0)

        drop_hint = Gtk.Label(label="Buraya bırak")
        drop_hint.get_style_context().add_class("drop-hint")
        drop_hint.set_no_show_all(True)
        drop_hint.set_visible(False)
        header_box.pack_end(drop_hint, False, False, 0)

        chev = Gtk.Label(label="▸" if is_collapsed else "▾")
        chev.get_style_context().add_class("meta-text")
        header_box.pack_end(chev, False, False, 0)

        header_eb.connect("button-release-event", lambda _w, ev, k=sec_key: self._on_section_clicked(ev, k))

        # Enable drag-drop destination for all Jira columns (even when collapsed!)
        is_jira_col = sec_key.lower() != "lokal görevler"
        if is_jira_col:
            self._wire_drop_target(wrapper, header_box, drop_hint, sec_key)

        wrapper.pack_start(header_eb, False, False, 0)

        if not is_collapsed and items:
            for item in items:
                wrapper.pack_start(self._build_task_card(item), False, False, 0)

        return wrapper

    def _on_section_clicked(self, ev: Gdk.EventButton, sec_key: str) -> bool:
        if ev.button != 1:
            return False
        if sec_key in self._collapsed_sections:
            self._collapsed_sections.remove(sec_key)
        else:
            self._collapsed_sections.add(sec_key)
        self._save_collapsed_sections()
        self._rebuild_task_list()
        return True

    def _wire_drop_target(self, target_widget: Gtk.Widget, header_box: Gtk.Box, drop_hint: Gtk.Label, col_key: str) -> None:
        target_widget.drag_dest_set(Gtk.DestDefaults.ALL, DRAG_TARGET_ENTRY, Gdk.DragAction.MOVE)

        def on_motion(_w: Gtk.Widget, _ctx: Gdk.DragContext, _x: int, _y: int, _t: int) -> bool:
            if self._dragging_task is not None and self._drag_source_col != col_key:
                header_box.get_style_context().add_class("drop-target")
                drop_hint.set_visible(True)
            return True

        def on_leave(_w: Gtk.Widget, _ctx: Gdk.DragContext, _t: int) -> None:
            header_box.get_style_context().remove_class("drop-target")
            drop_hint.set_visible(False)

        def on_data_received(
            _w: Gtk.Widget, _ctx: Gdk.DragContext, _x: int, _y: int, sel: Gtk.SelectionData, _info: int, _t: int
        ) -> None:
            header_box.get_style_context().remove_class("drop-target")
            drop_hint.set_visible(False)
            task_id = sel.get_text() or ""
            item = next((t for t in self._tasks if t.id == task_id), None)
            if item is not None and item.is_jira:
                src_col = JiraService.normalize_column_key(item.jira_status, item.is_completed)
                if src_col.lower() != col_key.lower():
                    self._move_jira_task_to_column_async(item, col_key)

        target_widget.connect("drag-motion", on_motion)
        target_widget.connect("drag-leave", on_leave)
        target_widget.connect("drag-data-received", on_data_received)

    def _build_task_card(self, item: TaskItem) -> Gtk.Box:
        is_expanded = self._expanded_task_id == item.id

        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
        card.get_style_context().add_class("task-card")
        if is_expanded:
            card.get_style_context().add_class("expanded")
        if item.is_jira:
            card.get_style_context().add_class("jira")

        # Card header row (clickable to expand; draggable for Jira tasks!)
        header_eb = Gtk.EventBox()
        header_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        header_eb.add(header_row)

        chk = Gtk.Button(label="✓" if item.is_completed else "")
        chk.set_valign(Gtk.Align.START)
        chk.get_style_context().add_class("check-btn")
        if item.is_jira:
            chk.get_style_context().add_class("jira")
        if item.is_completed:
            chk.get_style_context().add_class("checked")
        chk.connect("clicked", lambda _b, it=item: self._on_checkbox_clicked(it))
        header_row.pack_start(chk, False, False, 0)

        mid = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        header_row.pack_start(mid, True, True, 0)

        t_lbl = Gtk.Label(label=item.title or "(Başlıksız görev)")
        t_lbl.set_xalign(0)
        t_lbl.set_line_wrap(True)
        t_lbl.set_line_wrap_mode(Pango.WrapMode.WORD_CHAR)
        t_lbl.get_style_context().add_class("task-title")
        if item.is_completed:
            t_lbl.get_style_context().add_class("done")
        mid.pack_start(t_lbl, False, False, 0)

        # Metadata row
        meta = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=5)
        mid.pack_start(meta, False, False, 0)

        if item.is_jira:
            kp = Gtk.Label(label=item.jira_key)
            kp.get_style_context().add_class("jira-key-pill")
            meta.pack_start(kp, False, False, 0)
            if item.jira_status:
                sp = Gtk.Label(label=item.jira_status)
                sp.get_style_context().add_class("meta-pill")
                meta.pack_start(sp, False, False, 0)
        else:
            p_color = {"high": "#EF4444", "low": "#10B981"}.get(item.priority, "#F59E0B")
            pdot = Gtk.Label()
            pdot.set_markup(f"<span foreground='{p_color}'>●</span>")
            meta.pack_start(pdot, False, False, 0)

            pl = Gtk.Label(label=priority_label(item.priority))
            pl.get_style_context().add_class("meta-text")
            meta.pack_start(pl, False, False, 0)

            if item.day_tag and item.day_tag != "Genel":
                dp = Gtk.Label(label=item.day_tag)
                dp.get_style_context().add_class("meta-pill")
                meta.pack_start(dp, False, False, 0)

        if (item.notes or "").strip():
            nh = Gtk.Label(label="Not var")
            nh.get_style_context().add_class("note-hint")
            meta.pack_start(nh, False, False, 0)

        chev = Gtk.Label(label="▴" if is_expanded else "▾")
        chev.set_valign(Gtk.Align.START)
        chev.get_style_context().add_class("meta-text")
        header_row.pack_end(chev, False, False, 0)

        header_eb.connect("button-release-event", lambda _w, ev, it=item: self._on_card_clicked(ev, it))

        # Drag source for Jira cards
        if item.is_jira and self._settings.has_jira_credentials():
            header_eb.drag_source_set(Gdk.ModifierType.BUTTON1_MASK, DRAG_TARGET_ENTRY, Gdk.DragAction.MOVE)
            header_eb.connect("drag-begin", lambda _w, _ctx, it=item: self._on_task_drag_begin(it))
            header_eb.connect("drag-data-get", lambda _w, _ctx, sel, _i, _t, it=item: sel.set_text(it.id, -1))
            header_eb.connect("drag-end", lambda _w, _ctx: self._on_task_drag_end())

        card.pack_start(header_eb, False, False, 0)

        # Inline expanded accordion body
        if is_expanded:
            rev = Gtk.Revealer()
            rev.set_transition_type(Gtk.RevealerTransitionType.SLIDE_DOWN)
            rev.set_transition_duration(180)
            rev.add(self._build_expanded_editor(item, t_lbl))
            rev.set_reveal_child(True)
            card.pack_start(rev, False, False, 0)

        return card

    def _on_task_drag_begin(self, item: TaskItem) -> None:
        self._dragging_task = item
        self._drag_source_col = JiraService.normalize_column_key(item.jira_status, item.is_completed)
        if self._expanded_task_id is not None:
            self._expanded_task_id = None
        GLib.idle_add(self._rebuild_task_list)

    def _on_task_drag_end(self) -> None:
        self._dragging_task = None
        self._drag_source_col = None
        GLib.idle_add(self._rebuild_task_list)

    def _on_checkbox_clicked(self, item: TaskItem) -> None:
        if item.is_jira and self._settings.has_jira_credentials():
            self._toggle_jira_completion_async(item, not item.is_completed)
        else:
            item.is_completed = not item.is_completed
            self._save_and_notify_tasks()
            self._rebuild_filter_bar()
            self._rebuild_task_list()

    def _on_card_clicked(self, ev: Gdk.EventButton, item: TaskItem) -> bool:
        if ev.button != 1:
            return False
        if self._expanded_task_id == item.id:
            self._expanded_task_id = None
            self._adding_new_comment = False
            self._editing_comment_id = None
        else:
            self._expanded_task_id = item.id
            self._adding_new_comment = False
            self._editing_comment_id = None
            if item.is_jira:
                self._load_transitions_async(item)
                self._load_comments_async(item)
        self._rebuild_task_list()
        return True

    # ==================== EXPANDED INLINE EDITOR ====================

    def _build_expanded_editor(self, item: TaskItem, header_title_lbl: Gtk.Label) -> Gtk.Box:
        body = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        body.set_margin_top(8)

        sep = Gtk.Separator(orientation=Gtk.Orientation.HORIZONTAL)
        sep.get_style_context().add_class("subtle-div")
        body.pack_start(sep, False, False, 2)

        # Title
        lbl_t = Gtk.Label(label="BAŞLIK")
        lbl_t.set_xalign(0)
        lbl_t.get_style_context().add_class("field-label")
        body.pack_start(lbl_t, False, False, 0)

        title_ent = Gtk.Entry()
        title_ent.set_text(item.title)
        title_ent.get_style_context().add_class("box-entry")

        def on_title_changed(ent: Gtk.Entry) -> None:
            item.title = ent.get_text()
            header_title_lbl.set_text(item.title or "(Başlıksız görev)")
            self._save_and_notify_tasks()

        title_ent.connect("changed", on_title_changed)
        body.pack_start(title_ent, False, False, 0)

        # Notes / Description
        lbl_n = Gtk.Label(label="AÇIKLAMA / NOT" if item.is_jira else "NOTLAR / DETAY")
        lbl_n.set_xalign(0)
        lbl_n.get_style_context().add_class("field-label")
        body.pack_start(lbl_n, False, False, 0)

        notes_frame = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        notes_frame.get_style_context().add_class("notes-frame")
        notes_sc = Gtk.ScrolledWindow()
        notes_sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        notes_sc.set_size_request(-1, 56)
        notes_sc.connect("scroll-event", self._stop_inner_scroll_bubble)

        tv = Gtk.TextView()
        tv.set_wrap_mode(Gtk.WrapMode.WORD_CHAR)
        tv.get_style_context().add_class("box-textview")
        buf = tv.get_buffer()
        buf.set_text(item.notes or "")

        def on_notes_changed(b: Gtk.TextBuffer) -> None:
            item.notes = b.get_text(b.get_start_iter(), b.get_end_iter(), True)
            self._save_and_notify_tasks()

        buf.connect("changed", on_notes_changed)
        notes_sc.add(tv)
        notes_frame.add(notes_sc)
        body.pack_start(notes_frame, False, False, 0)

        if item.is_jira:
            self._append_jira_editor_controls(body, item)
        else:
            self._append_local_editor_controls(body, item)

        return body

    @staticmethod
    def _stop_inner_scroll_bubble(sc: Gtk.ScrolledWindow, _ev: Gdk.EventScroll) -> bool:
        vadj = sc.get_vadjustment()
        if vadj is not None and vadj.get_upper() > vadj.get_page_size() + 1:
            return False  # Let ScrolledWindow handle scroll itself
        return True  # Swallow so outer task list never scrolls while cursor is inside box

    def _append_jira_editor_controls(self, body: Gtk.Box, item: TaskItem) -> None:
        # Transitions row
        lbl_st = Gtk.Label(label=f"JIRA DURUMU ({item.jira_status or '-'})")
        lbl_st.set_xalign(0)
        lbl_st.get_style_context().add_class("field-label")
        body.pack_start(lbl_st, False, False, 0)

        tr_flow = Gtk.FlowBox()
        tr_flow.set_selection_mode(Gtk.SelectionMode.NONE)
        tr_flow.set_column_spacing(5)
        tr_flow.set_row_spacing(4)
        tr_flow.set_max_children_per_line(4)

        if self._loading_transitions and self._transitions_for_key == item.jira_key:
            lbl = Gtk.Label(label="Statüler yükleniyor...")
            lbl.get_style_context().add_class("meta-text")
            tr_flow.add(lbl)
        elif not self._active_transitions:
            lbl = Gtk.Label(label="Geçiş bulunamadı")
            lbl.get_style_context().add_class("meta-text")
            tr_flow.add(lbl)
        else:
            for tr in self._active_transitions:
                btn = Gtk.Button(label=tr.target_status_name or tr.name)
                btn.get_style_context().add_class("choice-chip")
                if tr.target_category_key.lower() == "done":
                    btn.get_style_context().add_class("done-tr")
                btn.connect("clicked", lambda _b, it=item, t=tr: self._apply_jira_transition_async(it, t))
                tr_flow.add(btn)
        body.pack_start(tr_flow, False, False, 0)

        # Comments header + "+" button
        comm_head = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        comm_lbl_txt = (
            "YORUMLAR (yükleniyor...)"
            if (self._loading_comments and self._comments_for_key == item.jira_key)
            else f"YORUMLAR ({len(self._active_comments)})"
        )
        comm_lbl = Gtk.Label(label=comm_lbl_txt)
        comm_lbl.set_xalign(0)
        comm_lbl.get_style_context().add_class("field-label")
        comm_head.pack_start(comm_lbl, True, True, 0)

        plus_btn = Gtk.Button(label="+")
        plus_btn.set_tooltip_text("Yeni Yorum Ekle")
        plus_btn.get_style_context().add_class("btn-pill" if self._adding_new_comment else "btn-accent")
        plus_btn.connect("clicked", self._on_toggle_add_comment)
        comm_head.pack_end(plus_btn, False, False, 0)
        body.pack_start(comm_head, False, False, 0)

        # Isolated scrollable separate editable comment cards
        comm_sc = Gtk.ScrolledWindow()
        comm_sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        comm_sc.set_size_request(-1, 118)
        comm_sc.connect("scroll-event", self._on_comments_scroll_event)

        comm_list = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        comm_list.set_margin_end(4)
        comm_sc.add(comm_list)

        if self._adding_new_comment:
            comm_list.pack_start(self._build_comment_composer_card(item, None), False, False, 0)

        if not self._adding_new_comment and not self._active_comments:
            empty_c = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
            empty_c.get_style_context().add_class("comment-card")
            el = Gtk.Label(
                label="Yorumlar yükleniyor..."
                if self._loading_comments
                else "Henüz yorum yok. Eklemek için + butonuna tıkla."
            )
            el.set_line_wrap(True)
            el.get_style_context().add_class("meta-text")
            empty_c.pack_start(el, False, False, 4)
            comm_list.pack_start(empty_c, False, False, 0)
        else:
            for c in reversed(self._active_comments):
                if self._editing_comment_id == c.id:
                    comm_list.pack_start(self._build_comment_composer_card(item, c), False, False, 0)
                else:
                    comm_list.pack_start(self._build_comment_display_card(c), False, False, 0)

        body.pack_start(comm_sc, False, False, 0)

        # Footer: Jira'da Aç + Jira'ya Kaydet
        footer = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        footer.set_margin_top(4)

        open_btn = Gtk.Button(label="Jira'da Aç ↗")
        open_btn.get_style_context().add_class("btn-jira-soft")
        open_btn.connect("clicked", lambda _b, u=item.jira_url: _open_url_or_path(u))
        footer.pack_start(open_btn, False, False, 0)

        save_btn = Gtk.Button(label="Jira'ya Kaydet")
        save_btn.get_style_context().add_class("btn-jira")
        save_btn.connect("clicked", lambda _b, it=item: self._save_expanded_jira_task_async(it))
        footer.pack_end(save_btn, False, False, 0)
        body.pack_start(footer, False, False, 0)

    def _on_comments_scroll_event(self, sc: Gtk.ScrolledWindow, ev: Gdk.EventScroll) -> bool:
        # Smooth isolated scrolling inside comment cards; NEVER scrolls outer task list
        vadj = sc.get_vadjustment()
        if vadj is not None and vadj.get_upper() > vadj.get_page_size() + 1:
            step = 28.0
            delta = 0.0
            if ev.direction == Gdk.ScrollDirection.UP:
                delta = -step
            elif ev.direction == Gdk.ScrollDirection.DOWN:
                delta = step
            elif ev.direction == Gdk.ScrollDirection.SMOOTH:
                ok, _dx, dy = ev.get_scroll_deltas()
                if ok:
                    delta = dy * step
            new_val = max(vadj.get_lower(), min(vadj.get_upper() - vadj.get_page_size(), vadj.get_value() + delta))
            vadj.set_value(new_val)
        return True  # Always stop propagation to outer task list!

    def _build_comment_display_card(self, c: JiraCommentItem) -> Gtk.EventBox:
        eb = Gtk.EventBox()
        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3)
        card.get_style_context().add_class("comment-card")
        eb.add(card)

        head = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        a_lbl = Gtk.Label(label=c.author or "Kullanıcı")
        a_lbl.set_xalign(0)
        a_lbl.get_style_context().add_class("comment-author")
        head.pack_start(a_lbl, False, False, 0)

        if c.created:
            t_lbl = Gtk.Label(label=c.created)
            t_lbl.get_style_context().add_class("meta-text")
            head.pack_start(t_lbl, False, False, 0)

        edit_hint = Gtk.Label(label="Düzenle")
        edit_hint.get_style_context().add_class("note-hint")
        head.pack_end(edit_hint, False, False, 0)
        card.pack_start(head, False, False, 0)

        body_lbl = Gtk.Label(label=c.body or "(Boş yorum)")
        body_lbl.set_xalign(0)
        body_lbl.set_line_wrap(True)
        body_lbl.set_line_wrap_mode(Pango.WrapMode.WORD_CHAR)
        body_lbl.get_style_context().add_class("comment-body")
        card.pack_start(body_lbl, False, False, 0)

        eb.connect("button-release-event", lambda _w, ev, cm=c: self._on_comment_card_clicked(ev, cm))
        return eb

    def _build_comment_composer_card(self, item: TaskItem, editing: Optional[JiraCommentItem]) -> Gtk.Box:
        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=5)
        card.get_style_context().add_class("comment-card")
        card.get_style_context().add_class("editing")

        hdr = Gtk.Label(
            label="Yeni Yorum" if editing is None else f"{editing.author} · Düzenleniyor"
        )
        hdr.set_xalign(0)
        hdr.get_style_context().add_class("note-hint")
        card.pack_start(hdr, False, False, 0)

        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sc.set_size_request(-1, 46)
        tv = Gtk.TextView()
        tv.set_wrap_mode(Gtk.WrapMode.WORD_CHAR)
        tv.get_style_context().add_class("box-textview")
        buf = tv.get_buffer()
        if editing is not None:
            buf.set_text(editing.body or "")
        sc.add(tv)
        card.pack_start(sc, False, False, 0)

        def submit() -> None:
            txt = buf.get_text(buf.get_start_iter(), buf.get_end_iter(), True).strip()
            if not txt:
                return
            if editing is None:
                self._post_new_comment_async(item, txt)
            else:
                self._update_comment_async(item, editing.id, txt)

        def on_key(_w: Gtk.Widget, ev: Gdk.EventKey) -> bool:
            if (ev.state & Gdk.ModifierType.CONTROL_MASK) and ev.keyval in (Gdk.KEY_Return, Gdk.KEY_KP_Enter):
                submit()
                return True
            return False

        tv.connect("key-press-event", on_key)

        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        save_btn = Gtk.Button(label="..." if self._posting_comment else ("Gönder" if editing is None else "Kaydet"))
        save_btn.get_style_context().add_class("btn-accent" if editing is None else "btn-jira")
        save_btn.connect("clicked", lambda _b: submit())
        row.pack_end(save_btn, False, False, 0)

        cancel_btn = Gtk.Button(label="İptal")
        cancel_btn.get_style_context().add_class("btn-pill")
        cancel_btn.connect("clicked", lambda _b: self._cancel_comment_edit())
        row.pack_end(cancel_btn, False, False, 0)
        card.pack_start(row, False, False, 0)

        GLib.idle_add(tv.grab_focus)
        return card

    def _on_toggle_add_comment(self, _b: Gtk.Button) -> None:
        self._adding_new_comment = not self._adding_new_comment
        self._editing_comment_id = None
        self._rebuild_task_list()

    def _on_comment_card_clicked(self, ev: Gdk.EventButton, c: JiraCommentItem) -> bool:
        if ev.button != 1 or not c.id:
            return False
        self._adding_new_comment = False
        self._editing_comment_id = c.id
        self._rebuild_task_list()
        return True

    def _cancel_comment_edit(self) -> None:
        self._adding_new_comment = False
        self._editing_comment_id = None
        self._rebuild_task_list()

    def _append_local_editor_controls(self, body: Gtk.Box, item: TaskItem) -> None:
        lbl_p = Gtk.Label(label="ÖNCELİK")
        lbl_p.set_xalign(0)
        lbl_p.get_style_context().add_class("field-label")
        body.pack_start(lbl_p, False, False, 0)

        p_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=5)
        for key in ("low", "medium", "high"):
            btn = Gtk.Button(label=priority_label(key))
            btn.get_style_context().add_class("choice-chip")
            if item.priority == key:
                btn.get_style_context().add_class("active")
            btn.connect("clicked", lambda _b, it=item, k=key: self._set_local_priority(it, k))
            p_row.pack_start(btn, False, False, 0)
        body.pack_start(p_row, False, False, 0)

        lbl_d = Gtk.Label(label="GÜN")
        lbl_d.set_xalign(0)
        lbl_d.get_style_context().add_class("field-label")
        body.pack_start(lbl_d, False, False, 0)

        d_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=4)
        for day in ("Genel", "Pzt", "Sal", "Çar", "Per", "Cum"):
            btn = Gtk.Button(label=day)
            btn.get_style_context().add_class("choice-chip")
            if item.day_tag == day:
                btn.get_style_context().add_class("active")
            btn.connect("clicked", lambda _b, it=item, d=day: self._set_local_day(it, d))
            d_row.pack_start(btn, False, False, 0)
        body.pack_start(d_row, False, False, 0)

        footer = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        footer.set_margin_top(4)
        ts = Gtk.Label(label=item.created_at)
        ts.get_style_context().add_class("meta-text")
        footer.pack_start(ts, True, True, 0)
        ts.set_xalign(0)

        del_btn = Gtk.Button(label="Sil")
        del_btn.get_style_context().add_class("btn-danger-soft")
        del_btn.connect("clicked", lambda _b, it=item: self._delete_local_task(it))
        footer.pack_start(del_btn, False, False, 0)

        ok_btn = Gtk.Button(label="Tamam")
        ok_btn.get_style_context().add_class("btn-accent")
        ok_btn.connect("clicked", lambda _b: self._collapse_expanded())
        footer.pack_start(ok_btn, False, False, 0)
        body.pack_start(footer, False, False, 0)

    def _set_local_priority(self, item: TaskItem, p: str) -> None:
        item.priority = p
        self._save_and_notify_tasks()
        self._rebuild_task_list()

    def _set_local_day(self, item: TaskItem, d: str) -> None:
        item.day_tag = d
        self._save_and_notify_tasks()
        self._rebuild_task_list()

    def _delete_local_task(self, item: TaskItem) -> None:
        if item in self._tasks:
            self._tasks.remove(item)
        if self._expanded_task_id == item.id:
            self._expanded_task_id = None
        self._save_and_notify_tasks()
        self._rebuild_filter_bar()
        self._rebuild_task_list()

    def _collapse_expanded(self) -> None:
        self._expanded_task_id = None
        self._rebuild_task_list()

    # ==================== NOTIFICATIONS INBOX ====================

    def _rebuild_notifications_list(self) -> None:
        for ch in list(self._notifs_list_box.get_children()):
            self._notifs_list_box.remove(ch)

        has_items = len(self._notifications) > 0
        self._read_all_btn.set_visible(has_items)
        self._clear_notifs_btn.set_visible(has_items)

        if not has_items:
            card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
            card.get_style_context().add_class("settings-card")
            card.set_margin_top(12)
            h = Gtk.Label(label="Henüz Jira bildirimi yok")
            h.get_style_context().add_class("task-title")
            d = Gtk.Label(
                label="Birisi görevine yorum yazdığında, kolon\ndeğiştirdiğinde veya yeni görev atandığında\nburada anında görünecek."
            )
            d.set_justify(Gtk.Justification.CENTER)
            d.get_style_context().add_class("sub-text")
            card.pack_start(h, False, False, 4)
            card.pack_start(d, False, False, 2)
            self._notifs_list_box.pack_start(card, False, False, 0)
            self._notifs_list_box.show_all()
            return

        for n in self._notifications:
            eb = Gtk.EventBox()
            card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
            card.get_style_context().add_class("notif-card")
            if not n.is_read:
                card.get_style_context().add_class("unread")
            eb.add(card)

            top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
            if not n.is_read:
                udot = Gtk.Label()
                udot.set_markup("<span foreground='#EF4444'>●</span>")
                top.pack_start(udot, False, False, 0)

            t_lbl_txt = "Yorum" if n.type == "comment" else ("Yeni" if n.type == "assigned" else "Kolon")
            tp = Gtk.Label(label=t_lbl_txt)
            tp.get_style_context().add_class("meta-pill")
            top.pack_start(tp, False, False, 0)

            if n.jira_key:
                kp = Gtk.Label(label=n.jira_key)
                kp.get_style_context().add_class("jira-key-pill")
                top.pack_start(kp, False, False, 0)

            ts = Gtk.Label(label=n.timestamp)
            ts.get_style_context().add_class("meta-text")
            top.pack_end(ts, False, False, 0)
            card.pack_start(top, False, False, 0)

            title = Gtk.Label(label=n.title)
            title.set_xalign(0)
            title.set_line_wrap(True)
            title.get_style_context().add_class("task-title")
            card.pack_start(title, False, False, 0)

            msg = Gtk.Label(label=n.message)
            msg.set_xalign(0)
            msg.set_line_wrap(True)
            msg.get_style_context().add_class("comment-body")
            card.pack_start(msg, False, False, 0)

            eb.connect("button-release-event", lambda _w, ev, nt=n: self._on_notification_clicked(ev, nt))
            self._notifs_list_box.pack_start(eb, False, False, 0)

        self._notifs_list_box.show_all()

    def _on_notification_clicked(self, ev: Gdk.EventButton, n: JiraNotification) -> bool:
        if ev.button != 1:
            return False
        if not n.is_read:
            n.is_read = True
            self._storage.save_notifications(self._notifications)
            self._on_notifications_changed()

        match = next((t for t in self._tasks if t.is_jira and t.jira_key.lower() == n.jira_key.lower()), None)
        if match is not None:
            col = JiraService.normalize_column_key(match.jira_status, match.is_completed)
            if col in self._collapsed_sections:
                self._collapsed_sections.remove(col)
                self._save_collapsed_sections()
            self._active_filter = "jira"
            self._expanded_task_id = match.id
            self._load_transitions_async(match)
            self._load_comments_async(match)
            self._switch_view_mode("tasks")
        elif n.jira_url:
            _open_url_or_path(n.jira_url)
            self._refresh_header()
            self._rebuild_notifications_list()
        return True

    def _on_mark_all_read(self, _b: Gtk.Button) -> None:
        for n in self._notifications:
            n.is_read = True
        self._storage.save_notifications(self._notifications)
        self._on_notifications_changed()
        self._refresh_header()
        self._rebuild_notifications_list()

    def _on_clear_notifications(self, _b: Gtk.Button) -> None:
        self._notifications.clear()
        self._storage.save_notifications(self._notifications)
        self._on_notifications_changed()
        self._refresh_header()
        self._rebuild_notifications_list()

    # ==================== SETTINGS HANDLERS ====================

    def _load_jira_inputs_once(self) -> None:
        self._jira_url_entry.set_text(self._settings.jira_base_url or "")
        self._jira_email_entry.set_text(self._settings.jira_email or "")
        self._jira_token_entry.set_text(SecretProtector.unprotect(self._settings.jira_token_protected))
        self._jira_project_entry.set_text(self._settings.jira_project_key or "")
        self._jira_type_entry.set_text(self._settings.jira_issue_type or "Task")
        self._refresh_settings_tab_styles()

    def _save_jira_inputs(self) -> None:
        self._settings.jira_base_url = self._jira_url_entry.get_text().strip()
        self._settings.jira_email = self._jira_email_entry.get_text().strip()
        raw_tok = self._jira_token_entry.get_text().strip()
        self._settings.jira_token_protected = SecretProtector.protect(raw_tok) if raw_tok else ""
        self._settings.jira_project_key = self._jira_project_entry.get_text().strip().upper()
        itype = self._jira_type_entry.get_text().strip()
        self._settings.jira_issue_type = itype if itype else "Task"
        self._storage.save_settings(self._settings)

    def _on_jira_url_changed(self, ent: Gtk.Entry) -> None:
        if ".atlassian.net" in ent.get_text().lower() and self._settings.jira_mode != "cloud":
            self._settings.jira_mode = "cloud"
            self._refresh_settings_tab_styles()

    def _set_jira_mode(self, mode: str) -> None:
        self._settings.jira_mode = mode
        self._refresh_settings_tab_styles()

    def _on_toggle_dark_theme(self, is_dark: bool) -> None:
        self._settings.dark_theme = is_dark
        self._storage.save_settings(self._settings)
        self.apply_theme()
        self._on_settings_changed()

    def _on_toggle_dim(self, dim: bool) -> None:
        self._settings.dim_when_idle = dim
        self._storage.save_settings(self._settings)
        self._on_settings_changed()

    def _on_toggle_popup(self, enabled: bool) -> None:
        self._settings.jira_popup_alerts = enabled
        self._storage.save_settings(self._settings)

    def _on_toggle_jira_enabled(self, enabled: bool) -> None:
        self._settings.jira_enabled = enabled
        self._storage.save_settings(self._settings)
        self._on_settings_changed()
        self._refresh_header()

    def _on_clear_completed_local(self) -> None:
        self._tasks[:] = [t for t in self._tasks if t.is_jira or not t.is_completed]
        self._expanded_task_id = None
        self._save_and_notify_tasks()
        self._switch_view_mode("tasks")

    def _on_save_and_sync_jira(self, _b: Gtk.Button) -> None:
        self._settings.jira_enabled = True
        self._sw_jira_enabled.set_active(True)
        self._save_jira_inputs()
        self._on_settings_changed()
        self._switch_view_mode("tasks")
        self.sync_jira_async(False)

    # ==================== JIRA ASYNC WORKERS ====================

    def _snapshot_settings(self) -> AppSettings:
        return copy.deepcopy(self._settings)

    @staticmethod
    def _shorten_error(msg: str) -> str:
        clean = (msg or "Bilinmeyen hata").replace("\r", " ").replace("\n", " ").strip()
        return clean[:69] + "..." if len(clean) > 72 else clean

    def _test_jira_connection_async(self) -> None:
        if self._jira_testing:
            return
        self._save_jira_inputs()
        self._jira_testing = True
        self._jira_test_btn.set_label("Test ediliyor...")
        self._jira_test_lbl.set_text("Bağlantı test ediliyor...")

        snap = self._snapshot_settings()
        snap.jira_enabled = True

        def worker() -> None:
            try:
                me = JiraService.test_connection(snap)

                def ok() -> bool:
                    self._jira_testing = False
                    self._jira_test_btn.set_label("Bağlantıyı Test Et")
                    self._jira_current_user = me.display_name
                    self._jira_test_lbl.set_markup(f"<span foreground='#10B981'>✓ Bağlandı: {GLib.markup_escape_text(me.display_name)}</span>")
                    return False

                GLib.idle_add(ok)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))

                def fail() -> bool:
                    self._jira_testing = False
                    self._jira_test_btn.set_label("Bağlantıyı Test Et")
                    self._jira_test_lbl.set_markup(f"<span foreground='#EF4444'>Hata: {GLib.markup_escape_text(err_txt)}</span>")
                    return False

                GLib.idle_add(fail)

        threading.Thread(target=worker, daemon=True).start()

    def sync_jira_async(self, silent_if_unconfigured: bool = False) -> None:
        if not self._settings.has_jira_credentials():
            if not silent_if_unconfigured:
                self._show_status("Jira bağlı değil. Ayarlar > Jira Bağlantısı'ndan ekleyebilirsin.", True)
            return
        if self._is_syncing_jira:
            return
        self._is_syncing_jira = True
        self._refresh_header()
        if not silent_if_unconfigured:
            self._show_status("Jira görevleri senkronize ediliyor...", False)

        snap = self._snapshot_settings()
        need_user = not self._jira_current_user

        def worker() -> None:
            try:
                fetched_me = self._jira_current_user
                if need_user:
                    try:
                        me = JiraService.test_connection(snap)
                        if me.display_name:
                            fetched_me = me.display_name
                    except Exception:
                        pass
                remote = JiraService.fetch_assigned_issues(snap)

                def done() -> bool:
                    self._is_syncing_jira = False
                    if fetched_me:
                        self._jira_current_user = fetched_me
                    new_cnt = self._merge_jira_tasks(remote)
                    if new_cnt > 0:
                        self._show_status(f"Jira: {new_cnt} yeni bildirim var!", False)
                    elif not silent_if_unconfigured:
                        now_hm = time.strftime("%H:%M")
                        self._show_status(f"Jira senkronize edildi ({len(remote)} görev) · {now_hm}", False)
                    self._refresh_header()
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))

                def fail() -> bool:
                    self._is_syncing_jira = False
                    self._refresh_header()
                    if not silent_if_unconfigured:
                        self._show_status(f"Jira sync hatası: {err_txt}", True)
                    return False

                GLib.idle_add(fail)

        threading.Thread(target=worker, daemon=True).start()

    def _merge_jira_tasks(self, remote_issues: List[TaskItem]) -> int:
        old_by_key = {t.jira_key.upper(): t for t in self._tasks if t.is_jira}
        had_prev = len(old_by_key) > 0
        newly_detected: List[JiraNotification] = []

        for rem in remote_issues:
            old = old_by_key.get(rem.jira_key.upper())
            if old is not None:
                if old.jira_status and rem.jira_status and old.jira_status.strip().lower() != rem.jira_status.strip().lower():
                    newly_detected.append(
                        JiraNotification(
                            type="status",
                            jira_key=rem.jira_key,
                            jira_url=rem.jira_url,
                            title=f"{rem.jira_key} · Kolon değişti",
                            message=f"{old.jira_status} → {rem.jira_status} · {rem.title}",
                        )
                    )

                had_baseline = old.jira_comment_count >= 0
                comment_changed = (
                    had_baseline
                    and bool(rem.jira_last_comment_id)
                    and rem.jira_last_comment_id != old.jira_last_comment_id
                    and rem.jira_comment_count >= old.jira_comment_count
                )
                if comment_changed:
                    is_own = bool(self._jira_current_user) and (
                        rem.jira_last_comment_author.lower() == self._jira_current_user.lower()
                    )
                    if not is_own:
                        who = rem.jira_last_comment_author or "Birisi"
                        newly_detected.append(
                            JiraNotification(
                                type="comment",
                                jira_key=rem.jira_key,
                                jira_url=rem.jira_url,
                                title=f"{rem.jira_key} · {who} mesaj yazdı",
                                message=rem.jira_last_comment_preview or rem.title,
                            )
                        )
            elif had_prev and not rem.is_completed:
                newly_detected.append(
                    JiraNotification(
                        type="assigned",
                        jira_key=rem.jira_key,
                        jira_url=rem.jira_url,
                        title=f"{rem.jira_key} · Sana yeni görev atandı",
                        message=f"{rem.title} ({rem.jira_status})" if rem.jira_status else rem.title,
                    )
                )

        if newly_detected:
            for n in reversed(newly_detected):
                self._notifications.insert(0, n)
            del self._notifications[50:]
            self._storage.save_notifications(self._notifications)
            self._on_notifications_changed()
            if self._settings.jira_popup_alerts:
                if len(newly_detected) == 1:
                    self._on_new_notification_arrived(newly_detected[0].title, newly_detected[0].message)
                else:
                    self._on_new_notification_arrived(
                        f"TaskDock · {len(newly_detected)} yeni Jira bildirimi",
                        f"{newly_detected[0].title} ve diğerleri",
                    )

        local_tasks = [t for t in self._tasks if not t.is_jira]
        self._tasks[:] = list(remote_issues) + local_tasks

        # Auto-detect project key
        if not self._settings.jira_project_key.strip():
            detected = JiraService.detect_most_common_project_key(remote_issues)
            if detected:
                self._settings.jira_project_key = detected
                self._storage.save_settings(self._settings)
                if not self._jira_project_entry.get_text().strip():
                    self._jira_project_entry.set_text(detected)

        self._save_and_notify_tasks()
        self._refresh_active_view()
        return len(newly_detected)

    def _create_jira_task_async(self, title: str) -> None:
        self._show_status("Jira'da görev oluşturuluyor...", False)
        snap = self._snapshot_settings()
        task_snap = list(self._tasks)

        def worker() -> None:
            try:
                created = JiraService.create_issue(snap, task_snap, title)

                def done() -> bool:
                    changed_cfg = False
                    if not self._settings.jira_project_key.strip() and snap.jira_project_key:
                        self._settings.jira_project_key = snap.jira_project_key
                        if not self._jira_project_entry.get_text().strip():
                            self._jira_project_entry.set_text(snap.jira_project_key)
                        changed_cfg = True
                    if snap.jira_issue_type and snap.jira_issue_type != self._settings.jira_issue_type:
                        self._settings.jira_issue_type = snap.jira_issue_type
                        self._jira_type_entry.set_text(snap.jira_issue_type)
                        changed_cfg = True
                    if changed_cfg:
                        self._storage.save_settings(self._settings)

                    self._tasks.insert(0, created)
                    if self._active_filter in ("done", "local"):
                        self._active_filter = "jira"
                    self._save_and_notify_tasks()
                    self._rebuild_filter_bar()
                    self._rebuild_task_list()
                    self._show_status(f"Jira'da oluşturuldu: {created.jira_key}", False)
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))
                GLib.idle_add(lambda: (self._show_status(f"Jira oluşturma hatası: {err_txt}", True), False)[1])

        threading.Thread(target=worker, daemon=True).start()

    def _save_expanded_jira_task_async(self, item: TaskItem) -> None:
        self._show_status(f"{item.jira_key} Jira'da güncelleniyor...", False)
        snap = self._snapshot_settings()
        item_copy = copy.deepcopy(item)

        def worker() -> None:
            try:
                JiraService.update_issue(snap, item_copy)

                def done() -> bool:
                    self._save_and_notify_tasks()
                    self._show_status(f"{item_copy.jira_key} Jira'da güncellendi ✓", False)
                    self._expanded_task_id = None
                    self._rebuild_task_list()
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))
                GLib.idle_add(lambda: (self._show_status(f"Güncelleme hatası: {err_txt}", True), False)[1])

        threading.Thread(target=worker, daemon=True).start()

    def _toggle_jira_completion_async(self, item: TaskItem, target_done: bool) -> None:
        self._show_status(f"{item.jira_key} durumu güncelleniyor...", False)
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                applied = JiraService.transition_by_completion(snap, key, target_done)

                def done() -> bool:
                    item.is_completed = target_done
                    if applied.target_status_name:
                        item.jira_status = applied.target_status_name
                    self._transitions_for_key = None
                    self._save_and_notify_tasks()
                    self._rebuild_filter_bar()
                    self._rebuild_task_list()
                    self._show_status(f"{key} → {item.jira_status}", False)
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))
                GLib.idle_add(lambda: (self._show_status(f"Statü geçiş hatası: {err_txt}", True), False)[1])

        threading.Thread(target=worker, daemon=True).start()

    def _apply_jira_transition_async(self, item: TaskItem, tr: JiraTransition) -> None:
        self._show_status(f"{item.jira_key} → {tr.target_status_name}...", False)
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                JiraService.transition_issue(snap, key, tr.id)

                def done() -> bool:
                    item.jira_status = tr.target_status_name
                    item.is_completed = tr.target_category_key.lower() == "done"
                    self._transitions_for_key = None
                    self._save_and_notify_tasks()
                    self._load_transitions_async(item)
                    self._rebuild_filter_bar()
                    self._rebuild_task_list()
                    self._show_status(f"{key} → {tr.target_status_name} ✓", False)
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))
                GLib.idle_add(lambda: (self._show_status(f"Statü hatası: {err_txt}", True), False)[1])

        threading.Thread(target=worker, daemon=True).start()

    def _move_jira_task_to_column_async(self, item: TaskItem, target_col: str) -> None:
        self._show_status(f"{item.jira_key} → {target_col} taşınıyor...", False)
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                applied = JiraService.transition_to_column(snap, key, target_col)

                def done() -> bool:
                    item.jira_status = applied.target_status_name or target_col
                    item.is_completed = (applied.target_category_key.lower() == "done") or (
                        target_col.lower() == "done"
                    )
                    self._transitions_for_key = None
                    self._save_and_notify_tasks()
                    self._rebuild_filter_bar()
                    self._rebuild_task_list()
                    self._show_status(f"{key} → {item.jira_status} ✓", False)
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))
                GLib.idle_add(lambda: (self._show_status(err_txt, True), self._rebuild_task_list(), False)[2])

        threading.Thread(target=worker, daemon=True).start()

    def _load_transitions_async(self, item: TaskItem) -> None:
        if not item.is_jira or not self._settings.has_jira_credentials():
            return
        if self._transitions_for_key == item.jira_key and not self._loading_transitions:
            return
        self._transitions_for_key = item.jira_key
        self._active_transitions = []
        self._loading_transitions = True
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                trs = JiraService.get_transitions(snap, key)
            except Exception:
                trs = []

            def done() -> bool:
                if self._transitions_for_key == key:
                    self._active_transitions = trs
                    self._loading_transitions = False
                    if self._view_mode == "tasks" and self._expanded_task_id == item.id:
                        self._rebuild_task_list()
                return False

            GLib.idle_add(done)

        threading.Thread(target=worker, daemon=True).start()

    def _load_comments_async(self, item: TaskItem) -> None:
        if not item.is_jira or not self._settings.has_jira_credentials():
            return
        if self._comments_for_key == item.jira_key and not self._loading_comments:
            return
        self._comments_for_key = item.jira_key
        self._active_comments = []
        self._loading_comments = True
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                cmts = JiraService.get_comments(snap, key)
            except Exception:
                cmts = []

            def done() -> bool:
                if self._comments_for_key == key:
                    self._active_comments = cmts
                    self._loading_comments = False
                    if self._view_mode == "tasks" and self._expanded_task_id == item.id:
                        self._rebuild_task_list()
                return False

            GLib.idle_add(done)

        threading.Thread(target=worker, daemon=True).start()

    def _post_new_comment_async(self, item: TaskItem, text: str) -> None:
        if self._posting_comment:
            return
        self._posting_comment = True
        self._show_status(f"{item.jira_key} için yorum gönderiliyor...", False)
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                added = JiraService.add_comment(snap, key, text)

                def done() -> bool:
                    self._posting_comment = False
                    self._adding_new_comment = False
                    if self._comments_for_key == key:
                        self._active_comments.append(added)
                    if added.id:
                        item.jira_last_comment_id = added.id
                    item.jira_comment_count = max(item.jira_comment_count + 1, len(self._active_comments))
                    item.jira_last_comment_author = added.author
                    prev = (added.body or "").replace("\r", " ").replace("\n", " ").strip()
                    item.jira_last_comment_preview = prev[:97] + "..." if len(prev) > 100 else prev
                    self._save_and_notify_tasks()
                    self._rebuild_task_list()
                    self._show_status(f"{key} · Yorum eklendi ✓", False)
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))

                def fail() -> bool:
                    self._posting_comment = False
                    self._show_status(f"Yorum hatası: {err_txt}", True)
                    return False

                GLib.idle_add(fail)

        threading.Thread(target=worker, daemon=True).start()

    def _update_comment_async(self, item: TaskItem, comment_id: str, new_text: str) -> None:
        if self._posting_comment:
            return
        self._posting_comment = True
        self._show_status(f"{item.jira_key} yorumu güncelleniyor...", False)
        snap = self._snapshot_settings()
        key = item.jira_key

        def worker() -> None:
            try:
                updated = JiraService.update_comment(snap, key, comment_id, new_text)

                def done() -> bool:
                    self._posting_comment = False
                    self._editing_comment_id = None
                    if self._comments_for_key == key:
                        for c in self._active_comments:
                            if c.id == comment_id:
                                c.body = updated.body
                                break
                    if item.jira_last_comment_id == comment_id:
                        prev = (updated.body or "").replace("\r", " ").replace("\n", " ").strip()
                        item.jira_last_comment_preview = prev[:97] + "..." if len(prev) > 100 else prev
                        self._save_and_notify_tasks()
                    self._rebuild_task_list()
                    self._show_status(f"{key} · Yorum güncellendi ✓", False)
                    return False

                GLib.idle_add(done)
            except Exception as ex:
                err_txt = self._shorten_error(str(ex))

                def fail() -> bool:
                    self._posting_comment = False
                    self._show_status(f"Yorum düzenleme hatası: {err_txt}", True)
                    return False

                GLib.idle_add(fail)

        threading.Thread(target=worker, daemon=True).start()

    def _save_and_notify_tasks(self) -> None:
        self._storage.save_tasks(self._tasks)
        self._refresh_header()
        self._on_tasks_changed()
