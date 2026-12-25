from __future__ import annotations

import math
from typing import Callable, Optional

import cairo
import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
from gi.repository import Gdk, GLib, Gtk

from .models import AppSettings


def _rounded_rect_path(cr: cairo.Context, x: float, y: float, w: float, h: float, r: float) -> None:
    r = min(r, w / 2.0, h / 2.0)
    cr.new_sub_path()
    cr.arc(x + w - r, y + r, r, -math.pi / 2.0, 0.0)
    cr.arc(x + w - r, y + h - r, r, 0.0, math.pi / 2.0)
    cr.arc(x + r, y + h - r, r, math.pi / 2.0, math.pi)
    cr.arc(x + r, y + r, r, math.pi, 3.0 * math.pi / 2.0)
    cr.close_path()


class FloatingOrbWindow(Gtk.Window):
    SIZE = 68

    def __init__(
        self,
        settings: AppSettings,
        on_toggle_panel: Callable[[], None],
        on_sync_jira: Callable[[], None],
        on_open_settings: Callable[[], None],
        on_reset_position: Callable[[], None],
        on_exit: Callable[[], None],
        on_offset_changed: Callable[[float], None],
    ) -> None:
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self._settings = settings
        self._on_toggle_panel = on_toggle_panel
        self._on_sync_jira = on_sync_jira
        self._on_open_settings = on_open_settings
        self._on_reset_position = on_reset_position
        self._on_exit = on_exit
        self._on_offset_changed = on_offset_changed

        self._pending_count = 0
        self._unread_notif_count = 0
        self._is_panel_open = False
        self._is_hovered = False
        self._is_pressed = False
        self._current_alpha = 1.0
        self._target_alpha = 1.0
        self._fade_timer_id: Optional[int] = None

        self._pointer_down = False
        self._dragging = False
        self._drag_start_root_y = 0.0
        self._drag_start_win_y = 0
        self._layer_shell_active = False

        self.set_title("TaskDock")
        self.set_decorated(False)
        self.set_resizable(False)
        self.set_app_paintable(True)
        self.set_keep_above(True)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_accept_focus(False)
        self.set_type_hint(Gdk.WindowTypeHint.UTILITY)
        self.set_default_size(self.SIZE, self.SIZE)
        self.set_size_request(self.SIZE, self.SIZE)
        self.stick()

        screen = self.get_screen()
        visual = screen.get_rgba_visual()
        if visual is not None and screen.is_composited():
            self.set_visual(visual)

        self._try_enable_layer_shell()

        self.add_events(
            Gdk.EventMask.BUTTON_PRESS_MASK
            | Gdk.EventMask.BUTTON_RELEASE_MASK
            | Gdk.EventMask.POINTER_MOTION_MASK
            | Gdk.EventMask.ENTER_NOTIFY_MASK
            | Gdk.EventMask.LEAVE_NOTIFY_MASK
        )
        self.connect("draw", self._on_draw)
        self.connect("enter-notify-event", self._on_enter)
        self.connect("leave-notify-event", self._on_leave)
        self.connect("button-press-event", self._on_button_press)
        self.connect("motion-notify-event", self._on_motion)
        self.connect("button-release-event", self._on_button_release)
        self.connect("realize", self._on_realize)

        self._menu = self._build_context_menu()
        self._current_alpha = self._compute_target_alpha()
        self._target_alpha = self._current_alpha

    def _try_enable_layer_shell(self) -> None:
        display = Gdk.Display.get_default()
        if display is None or "Wayland" not in type(display).__name__:
            return
        try:
            gi.require_version("GtkLayerShell", "0.1")
            from gi.repository import GtkLayerShell

            if GtkLayerShell.is_supported():
                GtkLayerShell.init_for_window(self)
                GtkLayerShell.set_layer(self, GtkLayerShell.Layer.TOP)
                GtkLayerShell.set_anchor(self, GtkLayerShell.Edge.TOP, True)
                GtkLayerShell.set_anchor(self, GtkLayerShell.Edge.RIGHT, True)
                GtkLayerShell.set_margin(self, GtkLayerShell.Edge.RIGHT, 4)
                GtkLayerShell.set_margin(self, GtkLayerShell.Edge.TOP, max(16, int(self._settings.vertical_offset)))
                self._layer_shell_active = True
        except Exception:
            self._layer_shell_active = False

    def _on_realize(self, _widget: Gtk.Widget) -> None:
        gdk_win = self.get_window()
        if gdk_win is not None:
            cursor = Gdk.Cursor.new_from_name(self.get_display(), "pointer")
            if cursor is not None:
                gdk_win.set_cursor(cursor)
        self.position_on_right_edge()

    def _build_context_menu(self) -> Gtk.Menu:
        menu = Gtk.Menu()
        items = [
            ("Paneli Aç / Kapat", self._on_toggle_panel),
            ("Jira'yı Eşitle", self._on_sync_jira),
            ("Ayarlar", self._on_open_settings),
            ("Başlangıç Konumuna Al", self._on_reset_position),
            (None, None),
            ("Çıkış", self._on_exit),
        ]
        for label, cb in items:
            if label is None:
                menu.append(Gtk.SeparatorMenuItem())
            else:
                mi = Gtk.MenuItem(label=label)
                mi.connect("activate", lambda _w, fn=cb: fn())
                menu.append(mi)
        menu.show_all()
        return menu

    def get_primary_workarea(self) -> Gdk.Rectangle:
        display = Gdk.Display.get_default()
        if display is not None:
            mon = display.get_primary_monitor() or display.get_monitor(0)
            if mon is not None:
                return mon.get_workarea()
        rect = Gdk.Rectangle()
        rect.x, rect.y, rect.width, rect.height = 0, 0, 1920, 1080
        return rect

    def position_on_right_edge(self) -> None:
        wa = self.get_primary_workarea()
        offset = int(round(self._settings.vertical_offset))
        min_off = 16
        max_off = max(min_off, wa.height - self.SIZE - 16)
        offset = max(min_off, min(max_off, offset))

        if self._layer_shell_active:
            try:
                from gi.repository import GtkLayerShell

                GtkLayerShell.set_margin(self, GtkLayerShell.Edge.TOP, offset)
            except Exception:
                pass
        else:
            x = wa.x + wa.width - self.SIZE - 4
            y = wa.y + offset
            self.move(x, y)

    def get_anchor_rect(self) -> tuple[int, int, int, int]:
        wa = self.get_primary_workarea()
        if self._layer_shell_active:
            offset = int(round(self._settings.vertical_offset))
            return (wa.x + wa.width - self.SIZE - 4, wa.y + offset, self.SIZE, self.SIZE)
        rx, ry = self.get_position()
        return (int(rx), int(ry), self.SIZE, self.SIZE)

    def apply_theme(self) -> None:
        self.queue_draw()

    def update_badge(self, pending_count: int) -> None:
        if self._pending_count != pending_count:
            self._pending_count = pending_count
            self.queue_draw()

    def update_notification_badge(self, unread_count: int) -> None:
        if self._unread_notif_count != unread_count:
            self._unread_notif_count = unread_count
            self.queue_draw()

    def set_panel_open_state(self, is_open: bool) -> None:
        self._is_panel_open = is_open
        self._update_target_alpha()
        self.queue_draw()

    def refresh_idle_opacity(self) -> None:
        self._update_target_alpha()

    def _compute_target_alpha(self) -> float:
        if self._is_panel_open or self._is_hovered or self._dragging or not self._settings.dim_when_idle:
            return 1.0
        return 0.66

    def _update_target_alpha(self) -> None:
        self._target_alpha = self._compute_target_alpha()
        if abs(self._current_alpha - self._target_alpha) > 0.01:
            if self._fade_timer_id is None:
                self._fade_timer_id = GLib.timeout_add(16, self._on_fade_tick)
        else:
            self._current_alpha = self._target_alpha
            self.queue_draw()

    def _on_fade_tick(self) -> bool:
        diff = self._target_alpha - self._current_alpha
        if abs(diff) < 0.03:
            self._current_alpha = self._target_alpha
            self._fade_timer_id = None
            self.queue_draw()
            return False
        self._current_alpha += diff * 0.30
        self.queue_draw()
        return True

    def _on_enter(self, _w: Gtk.Widget, _ev: Gdk.EventCrossing) -> bool:
        self._is_hovered = True
        self._update_target_alpha()
        self.queue_draw()
        return False

    def _on_leave(self, _w: Gtk.Widget, _ev: Gdk.EventCrossing) -> bool:
        self._is_hovered = False
        self._is_pressed = False
        self._update_target_alpha()
        self.queue_draw()
        return False

    def _on_button_press(self, _w: Gtk.Widget, ev: Gdk.EventButton) -> bool:
        if ev.button == 3:
            self._menu.popup_at_pointer(ev)
            return True
        if ev.button != 1:
            return False
        self._pointer_down = True
        self._dragging = False
        self._is_pressed = True
        self._drag_start_root_y = ev.y_root
        _, win_y, _, _ = self.get_anchor_rect()
        self._drag_start_win_y = win_y
        self.queue_draw()
        return True

    def _on_motion(self, _w: Gtk.Widget, ev: Gdk.EventMotion) -> bool:
        if not self._pointer_down:
            return False
        dy = ev.y_root - self._drag_start_root_y
        if not self._dragging and abs(dy) > 6.0:
            self._dragging = True
        if self._dragging:
            wa = self.get_primary_workarea()
            new_y = int(round(self._drag_start_win_y + dy))
            min_y = wa.y + 16
            max_y = wa.y + wa.height - self.SIZE - 16
            new_y = max(min_y, min(max_y, new_y))
            offset = float(new_y - wa.y)
            self._settings.vertical_offset = offset
            self.position_on_right_edge()
        return True

    def _on_button_release(self, _w: Gtk.Widget, ev: Gdk.EventButton) -> bool:
        if not self._pointer_down or ev.button != 1:
            return False
        self._pointer_down = False
        self._is_pressed = False
        self.queue_draw()

        if self._dragging:
            self._dragging = False
            self._on_offset_changed(self._settings.vertical_offset)
        else:
            self._on_toggle_panel()
        return True

    def _on_draw(self, _widget: Gtk.Widget, cr: cairo.Context) -> bool:
        cr.set_operator(cairo.OPERATOR_SOURCE)
        cr.set_source_rgba(0, 0, 0, 0)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)

        alpha = self._current_alpha
        is_dark = self._settings.dark_theme
        size = 44.0 if self._is_pressed else (48.0 if self._is_hovered else 46.0)
        ox = (self.SIZE - size) / 2.0
        oy = (self.SIZE - size) / 2.0
        radius = 14.0

        # Multi-layer soft drop shadow
        base_shadow = (0.14 if is_dark else 0.08) * alpha
        for i in (3, 2, 1):
            spread = i * 1.8
            _rounded_rect_path(
                cr,
                ox - spread * 0.5,
                oy + 1.6 + spread * 0.3,
                size + spread,
                size + spread,
                radius + spread * 0.4,
            )
            cr.set_source_rgba(0, 0, 0, base_shadow / i)
            cr.fill()

        # Orb body
        _rounded_rect_path(cr, ox, oy, size, size, radius)
        if is_dark:
            cr.set_source_rgba(22 / 255.0, 26 / 255.0, 38 / 255.0, 0.96 * alpha)
        else:
            cr.set_source_rgba(1.0, 1.0, 1.0, 0.97 * alpha)
        cr.fill_preserve()

        # Border glow
        if self._is_panel_open or self._is_hovered:
            if is_dark:
                cr.set_source_rgba(99 / 255.0, 102 / 255.0, 241 / 255.0, alpha)
            else:
                cr.set_source_rgba(79 / 255.0, 70 / 255.0, 229 / 255.0, alpha)
        else:
            if is_dark:
                cr.set_source_rgba(129 / 255.0, 140 / 255.0, 248 / 255.0, 0.72 * alpha)
            else:
                cr.set_source_rgba(79 / 255.0, 70 / 255.0, 229 / 255.0, 0.74 * alpha)
        cr.set_line_width(1.35)
        cr.stroke()

        # Gradient checklist glyph
        cx = ox + size / 2.0
        cy = oy + size / 2.0
        s = 10.5
        grad = cairo.LinearGradient(cx - s, cy - s, cx + s, cy + s)
        grad.add_color_stop_rgba(0.0, 129 / 255.0, 140 / 255.0, 248 / 255.0, alpha)
        grad.add_color_stop_rgba(1.0, 192 / 255.0, 132 / 255.0, 252 / 255.0, alpha)
        cr.set_source(grad)
        cr.set_line_width(2.15)
        cr.set_line_cap(cairo.LINE_CAP_ROUND)
        cr.set_line_join(cairo.LINE_JOIN_ROUND)

        # Check 1 + line 1
        cr.move_to(cx - s * 0.85, cy - s * 0.35)
        cr.line_to(cx - s * 0.55, cy - s * 0.05)
        cr.line_to(cx - s * 0.05, cy - s * 0.65)
        cr.stroke()
        cr.move_to(cx + s * 0.25, cy - s * 0.35)
        cr.line_to(cx + s * 0.90, cy - s * 0.35)
        cr.stroke()

        # Check 2 + line 2
        cr.move_to(cx - s * 0.85, cy + s * 0.45)
        cr.line_to(cx - s * 0.55, cy + s * 0.75)
        cr.line_to(cx - s * 0.05, cy + s * 0.15)
        cr.stroke()
        cr.move_to(cx + s * 0.25, cy + s * 0.45)
        cr.line_to(cx + s * 0.90, cy + s * 0.45)
        cr.stroke()

        # Top-left pending task count badge (indigo)
        if self._pending_count > 0:
            text = "99+" if self._pending_count > 99 else str(self._pending_count)
            cr.select_font_face("Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD)
            cr.set_font_size(10.0)
            ext = cr.text_extents(text)
            bh = 19.0
            bw = max(bh, ext.width + 9.0)
            bx, by = 4.0, 4.0
            _rounded_rect_path(cr, bx, by, bw, bh, bh / 2.0)
            if is_dark:
                cr.set_source_rgba(99 / 255.0, 102 / 255.0, 241 / 255.0, alpha)
            else:
                cr.set_source_rgba(79 / 255.0, 70 / 255.0, 229 / 255.0, alpha)
            cr.fill_preserve()
            if is_dark:
                cr.set_source_rgba(22 / 255.0, 26 / 255.0, 38 / 255.0, alpha)
            else:
                cr.set_source_rgba(1.0, 1.0, 1.0, alpha)
            cr.set_line_width(1.5)
            cr.stroke()

            cr.set_source_rgba(1.0, 1.0, 1.0, alpha)
            tx = bx + (bw - ext.width) / 2.0 - ext.x_bearing
            ty = by + (bh - ext.height) / 2.0 - ext.y_bearing
            cr.move_to(tx, ty)
            cr.show_text(text)

        # Top-right unread Jira notification alert badge (red)
        if self._unread_notif_count > 0:
            ntext = "9+" if self._unread_notif_count > 9 else str(self._unread_notif_count)
            cr.select_font_face("Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD)
            cr.set_font_size(9.5)
            ext = cr.text_extents(ntext)
            nh = 17.0
            nw = 22.0 if self._unread_notif_count > 9 else nh
            nx = self.SIZE - nw - 4.0
            ny = 4.0
            _rounded_rect_path(cr, nx, ny, nw, nh, nh / 2.0)
            cr.set_source_rgba(239 / 255.0, 68 / 255.0, 68 / 255.0, alpha)
            cr.fill_preserve()
            if is_dark:
                cr.set_source_rgba(22 / 255.0, 26 / 255.0, 38 / 255.0, alpha)
            else:
                cr.set_source_rgba(1.0, 1.0, 1.0, alpha)
            cr.set_line_width(1.5)
            cr.stroke()

            cr.set_source_rgba(1.0, 1.0, 1.0, alpha)
            tx = nx + (nw - ext.width) / 2.0 - ext.x_bearing
            ty = ny + (nh - ext.height) / 2.0 - ext.y_bearing
            cr.move_to(tx, ty)
            cr.show_text(ntext)

        return False
