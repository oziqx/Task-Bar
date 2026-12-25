from __future__ import annotations

import uuid
from dataclasses import dataclass, field
from datetime import datetime
from typing import Dict


TR_MONTHS = [
    "", "Oca", "Şub", "Mar", "Nis", "May", "Haz",
    "Tem", "Ağu", "Eyl", "Eki", "Kas", "Ara",
]


def format_tr_timestamp(dt: datetime | None = None) -> str:
    now = dt or datetime.now()
    return f"{now.day:02d} {TR_MONTHS[now.month]}, {now.strftime('%H:%M')}"


def format_tr_day_month(dt: datetime) -> str:
    return f"{dt.day:02d} {TR_MONTHS[dt.month]}"


@dataclass
class TaskItem:
    id: str = field(default_factory=lambda: uuid.uuid4().hex)
    title: str = ""
    notes: str = ""
    is_completed: bool = False
    priority: str = "medium"  # "low", "medium", "high"
    day_tag: str = "Genel"    # "Genel", "Pzt", "Sal", "Çar", "Per", "Cum"
    created_at: str = field(default_factory=format_tr_timestamp)

    # Jira fields (empty for local tasks)
    jira_key: str = ""
    jira_status: str = ""
    jira_url: str = ""
    jira_comment_count: int = -1  # -1 = not yet snapshotted
    jira_last_comment_id: str = ""
    jira_last_comment_author: str = ""
    jira_last_comment_preview: str = ""

    @property
    def is_jira(self) -> bool:
        return bool(self.jira_key)

    def to_dict(self) -> Dict[str, object]:
        return {
            "Id": self.id,
            "Title": self.title,
            "Notes": self.notes,
            "IsCompleted": self.is_completed,
            "Priority": self.priority,
            "DayTag": self.day_tag,
            "CreatedAt": self.created_at,
            "JiraKey": self.jira_key,
            "JiraStatus": self.jira_status,
            "JiraUrl": self.jira_url,
            "JiraCommentCount": self.jira_comment_count,
            "JiraLastCommentId": self.jira_last_comment_id,
            "JiraLastCommentAuthor": self.jira_last_comment_author,
            "JiraLastCommentPreview": self.jira_last_comment_preview,
        }

    @classmethod
    def from_dict(cls, d: Dict[str, object]) -> "TaskItem":
        return cls(
            id=str(d.get("Id") or uuid.uuid4().hex),
            title=str(d.get("Title") or ""),
            notes=str(d.get("Notes") or ""),
            is_completed=bool(d.get("IsCompleted", False)),
            priority=str(d.get("Priority") or "medium"),
            day_tag=str(d.get("DayTag") or "Genel"),
            created_at=str(d.get("CreatedAt") or format_tr_timestamp()),
            jira_key=str(d.get("JiraKey") or ""),
            jira_status=str(d.get("JiraStatus") or ""),
            jira_url=str(d.get("JiraUrl") or ""),
            jira_comment_count=int(d.get("JiraCommentCount", -1)),
            jira_last_comment_id=str(d.get("JiraLastCommentId") or ""),
            jira_last_comment_author=str(d.get("JiraLastCommentAuthor") or ""),
            jira_last_comment_preview=str(d.get("JiraLastCommentPreview") or ""),
        )


@dataclass
class JiraTransition:
    id: str = ""
    name: str = ""
    target_status_name: str = ""
    target_category_key: str = ""  # "new", "indeterminate", "done"


@dataclass
class JiraCommentItem:
    id: str = ""
    author: str = "Kullanıcı"
    body: str = ""
    created: str = ""


@dataclass
class JiraNotification:
    id: str = field(default_factory=lambda: uuid.uuid4().hex)
    type: str = "status"  # "comment", "status", "assigned"
    jira_key: str = ""
    jira_url: str = ""
    title: str = ""
    message: str = ""
    timestamp: str = field(default_factory=format_tr_timestamp)
    is_read: bool = False

    def to_dict(self) -> Dict[str, object]:
        return {
            "Id": self.id,
            "Type": self.type,
            "JiraKey": self.jira_key,
            "JiraUrl": self.jira_url,
            "Title": self.title,
            "Message": self.message,
            "Timestamp": self.timestamp,
            "IsRead": self.is_read,
        }

    @classmethod
    def from_dict(cls, d: Dict[str, object]) -> "JiraNotification":
        return cls(
            id=str(d.get("Id") or uuid.uuid4().hex),
            type=str(d.get("Type") or "status"),
            jira_key=str(d.get("JiraKey") or ""),
            jira_url=str(d.get("JiraUrl") or ""),
            title=str(d.get("Title") or ""),
            message=str(d.get("Message") or ""),
            timestamp=str(d.get("Timestamp") or format_tr_timestamp()),
            is_read=bool(d.get("IsRead", False)),
        )


@dataclass
class AppSettings:
    dark_theme: bool = True
    dim_when_idle: bool = True
    vertical_offset: float = 78.0
    is_pinned: bool = False

    jira_enabled: bool = False
    jira_mode: str = "cloud"  # "cloud" or "server"
    jira_base_url: str = ""
    jira_email: str = ""
    jira_token_protected: str = ""  # Stored in libsecret or machine-key fallback
    jira_project_key: str = ""
    jira_issue_type: str = "Task"
    jira_sync_minutes: int = 3
    collapsed_sections: str = "In Progress,In Review,Done"
    jira_popup_alerts: bool = True

    def has_jira_credentials(self, resolved_token: str = "") -> bool:
        tok = resolved_token if resolved_token else self.jira_token_protected
        return bool(self.jira_enabled and self.jira_base_url.strip() and tok.strip())

    def to_dict(self) -> Dict[str, object]:
        return {
            "DarkTheme": self.dark_theme,
            "DimWhenIdle": self.dim_when_idle,
            "VerticalOffset": round(float(self.vertical_offset), 2),
            "IsPinned": self.is_pinned,
            "JiraEnabled": self.jira_enabled,
            "JiraMode": self.jira_mode,
            "JiraBaseUrl": self.jira_base_url,
            "JiraEmail": self.jira_email,
            "JiraTokenProtected": self.jira_token_protected,
            "JiraProjectKey": self.jira_project_key,
            "JiraIssueType": self.jira_issue_type,
            "JiraSyncMinutes": max(1, int(self.jira_sync_minutes)),
            "CollapsedSections": self.collapsed_sections,
            "JiraPopupAlerts": self.jira_popup_alerts,
        }

    @classmethod
    def from_dict(cls, d: Dict[str, object]) -> "AppSettings":
        return cls(
            dark_theme=bool(d.get("DarkTheme", True)),
            dim_when_idle=bool(d.get("DimWhenIdle", True)),
            vertical_offset=float(d.get("VerticalOffset", 78.0)),
            is_pinned=bool(d.get("IsPinned", False)),
            jira_enabled=bool(d.get("JiraEnabled", False)),
            jira_mode=str(d.get("JiraMode") or "cloud"),
            jira_base_url=str(d.get("JiraBaseUrl") or ""),
            jira_email=str(d.get("JiraEmail") or ""),
            jira_token_protected=str(d.get("JiraTokenProtected") or ""),
            jira_project_key=str(d.get("JiraProjectKey") or ""),
            jira_issue_type=str(d.get("JiraIssueType") or "Task"),
            jira_sync_minutes=max(1, int(d.get("JiraSyncMinutes", 3))),
            collapsed_sections=str(
                d.get("CollapsedSections")
                if d.get("CollapsedSections") is not None
                else "In Progress,In Review,Done"
            ),
            jira_popup_alerts=bool(d.get("JiraPopupAlerts", True)),
        )


def priority_label(priority: str) -> str:
    if priority == "high":
        return "Yüksek"
    if priority == "low":
        return "Düşük"
    return "Orta"


def section_dot_hex(section_key: str, is_dark: bool) -> str:
    low = section_key.lower()
    if low == "daily task":
        return "#A855F7"
    if low == "to do":
        return "#388BFD" if is_dark else "#0C66E4"
    if low == "in progress":
        return "#F59E0B" if is_dark else "#D97706"
    if low == "in review":
        return "#06B6D4"
    if low == "done":
        return "#10B981" if is_dark else "#059669"
    return "#6366F1" if is_dark else "#4F46E5"


def build_gtk_css(is_dark: bool) -> bytes:
    if is_dark:
        c = {
            "panel_bg": "#141720",
            "panel_border": "#30374A",
            "card_bg": "#1C202D",
            "card_hover": "#232838",
            "card_expanded": "#202534",
            "card_border": "#2B3143",
            "input_bg": "#161924",
            "input_border": "#373F54",
            "text_primary": "#F3F4F6",
            "text_secondary": "#B8C1D1",
            "text_muted": "#7E899E",
            "accent": "#6366F1",
            "accent_soft": "#25294A",
            "accent_border": "#5C62CD",
            "accent_text": "#A5B4FC",
            "jira_blue": "#388BFD",
            "jira_soft": "#192E4E",
            "success": "#10B981",
            "success_soft": "#13382E",
            "warning": "#F59E0B",
            "danger": "#EF4444",
            "danger_soft": "#381E26",
            "divider": "#282E3F",
            "pill_bg": "#262C3E",
            "scroll_thumb": "#444C62",
        }
    else:
        c = {
            "panel_bg": "#F8FAFC",
            "panel_border": "#CBD5E1",
            "card_bg": "#FFFFFF",
            "card_hover": "#F1F5F9",
            "card_expanded": "#FFFFFF",
            "card_border": "#E0E7F0",
            "input_bg": "#F1F5F9",
            "input_border": "#CBD5E1",
            "text_primary": "#0F172A",
            "text_secondary": "#475569",
            "text_muted": "#64748B",
            "accent": "#4F46E5",
            "accent_soft": "#EBEDFF",
            "accent_border": "#818CF8",
            "accent_text": "#4338CA",
            "jira_blue": "#0C66E4",
            "jira_soft": "#E9F2FF",
            "success": "#059669",
            "success_soft": "#DCFCE7",
            "warning": "#D97706",
            "danger": "#DC2626",
            "danger_soft": "#FEEBEB",
            "divider": "#E2E8F0",
            "pill_bg": "#E2E8F0",
            "scroll_thumb": "#B4C0D0",
        }

    css = f"""
    window.taskdock-panel {{
        background-color: transparent;
    }}
    .panel-shell {{
        background-color: {c['panel_bg']};
        border: 1px solid {c['panel_border']};
        border-radius: 16px;
        color: {c['text_primary']};
    }}
    label {{
        color: {c['text_primary']};
    }}
    .title-text {{
        font-size: 15px;
        font-weight: 600;
        color: {c['text_primary']};
    }}
    .sub-text {{
        font-size: 11px;
        color: {c['text_muted']};
    }}
    .field-label {{
        font-size: 9.5px;
        font-weight: 700;
        color: {c['text_muted']};
    }}
    .icon-btn {{
        background: transparent;
        border: 1px solid transparent;
        border-radius: 7px;
        min-width: 28px;
        min-height: 28px;
        padding: 0;
        color: {c['text_secondary']};
    }}
    .icon-btn:hover {{
        background-color: {c['pill_bg']};
    }}
    .icon-btn.active {{
        background-color: {c['accent_soft']};
        border-color: {c['accent_border']};
        color: {c['accent_text']};
    }}
    .icon-btn.alert {{
        color: {c['warning']};
    }}
    .unread-badge {{
        background-color: {c['danger']};
        color: #FFFFFF;
        border-radius: 8px;
        font-size: 9px;
        font-weight: 700;
        padding: 0 4px;
        min-width: 14px;
        min-height: 14px;
    }}
    progressbar.week-progress trough {{
        background-color: {c['pill_bg']};
        border-radius: 3px;
        min-height: 4px;
        border: none;
    }}
    progressbar.week-progress progress {{
        background-image: linear-gradient(90deg, {c['accent']}, {c['success']});
        border-radius: 3px;
        min-height: 4px;
    }}
    .quick-add-box {{
        background-color: {c['input_bg']};
        border: 1px solid {c['input_border']};
        border-radius: 11px;
        padding: 4px 6px 4px 10px;
    }}
    .quick-add-box:focus-within {{
        border-color: {c['accent']};
    }}
    entry.flat-entry {{
        background: transparent;
        border: none;
        box-shadow: none;
        color: {c['text_primary']};
        font-size: 12.5px;
        padding: 4px 2px;
        min-height: 24px;
    }}
    entry.box-entry {{
        background-color: {c['input_bg']};
        border: 1px solid {c['input_border']};
        border-radius: 7px;
        color: {c['text_primary']};
        font-size: 12px;
        padding: 4px 8px;
        min-height: 26px;
        box-shadow: none;
    }}
    entry.box-entry:focus {{
        border-color: {c['accent']};
    }}
    textview.box-textview, textview.box-textview text {{
        background-color: {c['input_bg']};
        color: {c['text_primary']};
        font-size: 11.8px;
    }}
    .notes-frame {{
        background-color: {c['input_bg']};
        border: 1px solid {c['input_border']};
        border-radius: 7px;
        padding: 4px 6px;
    }}
    .notes-frame:focus-within {{
        border-color: {c['accent']};
    }}
    .btn-accent {{
        background-color: {c['accent']};
        color: #FFFFFF;
        border: none;
        border-radius: 7px;
        font-size: 11.5px;
        font-weight: 600;
        padding: 4px 10px;
        min-height: 24px;
    }}
    .btn-accent:hover {{
        opacity: 0.92;
    }}
    .btn-jira {{
        background-color: {c['jira_blue']};
        color: #FFFFFF;
        border: none;
        border-radius: 7px;
        font-size: 11.5px;
        font-weight: 600;
        padding: 4px 10px;
        min-height: 24px;
    }}
    .btn-jira-soft {{
        background-color: {c['jira_soft']};
        color: {c['jira_blue']};
        border: 1px solid transparent;
        border-radius: 7px;
        font-size: 11px;
        font-weight: 600;
        padding: 3px 9px;
        min-height: 22px;
    }}
    .btn-pill {{
        background-color: {c['pill_bg']};
        color: {c['text_primary']};
        border: 1px solid transparent;
        border-radius: 7px;
        font-size: 11px;
        font-weight: 600;
        padding: 3px 9px;
        min-height: 22px;
    }}
    .btn-pill:hover {{
        border-color: {c['input_border']};
    }}
    .btn-danger-soft {{
        background-color: {c['danger_soft']};
        color: {c['danger']};
        border: 1px solid alpha({c['danger']}, 0.35);
        border-radius: 7px;
        font-size: 11.5px;
        font-weight: 600;
        padding: 4px 10px;
        min-height: 24px;
    }}
    .filter-pill {{
        background: transparent;
        border: 1px solid {c['divider']};
        border-radius: 8px;
        color: {c['text_secondary']};
        font-size: 10.8px;
        font-weight: 600;
        padding: 2px 7px;
        min-height: 24px;
    }}
    .filter-pill.active {{
        background-color: {c['accent_soft']};
        border-color: {c['accent_border']};
        color: {c['accent_text']};
    }}
    .filter-pill.jira.active {{
        background-color: {c['jira_soft']};
        border-color: {c['jira_blue']};
        color: {c['jira_blue']};
    }}
    .choice-banner {{
        background-color: {c['card_expanded']};
        border: 1px solid {c['accent_border']};
        border-radius: 10px;
        padding: 6px 8px;
    }}
    .status-toast {{
        background-color: {c['jira_soft']};
        color: {c['jira_blue']};
        border-radius: 7px;
        padding: 4px 8px;
        font-size: 11px;
    }}
    .status-toast.error {{
        background-color: {c['danger_soft']};
        color: {c['danger']};
    }}
    .section-header {{
        background-color: transparent;
        border: 1px solid transparent;
        border-radius: 8px;
        padding: 4px 8px;
        min-height: 28px;
    }}
    .section-header.collapsed {{
        background-color: {c['input_bg']};
    }}
    .section-header:hover {{
        background-color: {c['card_hover']};
    }}
    .section-header.drop-target {{
        background-color: {c['accent_soft']};
        border: 1.5px solid {c['jira_blue']};
    }}
    .section-count {{
        background-color: {c['pill_bg']};
        color: {c['text_secondary']};
        border-radius: 8px;
        font-size: 10px;
        font-weight: 700;
        padding: 1px 6px;
    }}
    .drop-hint {{
        background-color: {c['jira_blue']};
        color: #FFFFFF;
        border-radius: 6px;
        font-size: 9.5px;
        font-weight: 700;
        padding: 1px 6px;
    }}
    .task-card {{
        background-color: {c['card_bg']};
        border: 1px solid {c['card_border']};
        border-radius: 12px;
        padding: 8px 10px;
    }}
    .task-card:hover {{
        background-color: {c['card_hover']};
    }}
    .task-card.expanded {{
        background-color: {c['card_expanded']};
        border-color: {c['accent_border']};
    }}
    .task-card.expanded.jira {{
        border-color: {c['jira_blue']};
    }}
    .task-title {{
        font-size: 12.5px;
        font-weight: 600;
        color: {c['text_primary']};
    }}
    .task-title.done {{
        color: {c['text_muted']};
        text-decoration: line-through;
        font-weight: 400;
    }}
    .check-btn {{
        background: transparent;
        border: 1.6px solid {c['text_muted']};
        border-radius: 6px;
        min-width: 19px;
        min-height: 19px;
        padding: 0;
        color: #FFFFFF;
        font-size: 11px;
        font-weight: 700;
    }}
    .check-btn.jira {{
        border-color: {c['jira_blue']};
    }}
    .check-btn.checked {{
        background-color: {c['success']};
        border-color: {c['success']};
    }}
    .jira-key-pill {{
        background-color: {c['jira_soft']};
        color: {c['jira_blue']};
        border-radius: 4px;
        font-size: 10px;
        font-weight: 700;
        padding: 1px 6px;
    }}
    .meta-pill {{
        background-color: {c['pill_bg']};
        color: {c['text_secondary']};
        border-radius: 4px;
        font-size: 10px;
        padding: 1px 6px;
    }}
    .meta-text {{
        font-size: 10.5px;
        color: {c['text_muted']};
    }}
    .note-hint {{
        font-size: 10.5px;
        color: {c['accent_text']};
    }}
    .choice-chip {{
        background-color: {c['input_bg']};
        border: 1px solid {c['card_border']};
        border-radius: 6px;
        color: {c['text_secondary']};
        font-size: 10.5px;
        padding: 2px 7px;
        min-height: 20px;
    }}
    .choice-chip.active {{
        background-color: {c['accent_soft']};
        border-color: {c['accent']};
        color: {c['accent_text']};
        font-weight: 600;
    }}
    .choice-chip.done-tr {{
        background-color: {c['success_soft']};
        border-color: {c['success']};
        color: {c['success']};
        font-weight: 600;
    }}
    .comment-card {{
        background-color: {c['input_bg']};
        border: 1px solid {c['card_border']};
        border-radius: 8px;
        padding: 6px 8px;
    }}
    .comment-card:hover {{
        border-color: {c['accent_border']};
    }}
    .comment-card.editing {{
        border-color: {c['jira_blue']};
    }}
    .comment-author {{
        font-size: 10.5px;
        font-weight: 700;
        color: {c['text_primary']};
    }}
    .comment-body {{
        font-size: 11px;
        color: {c['text_secondary']};
    }}
    .notif-card {{
        background-color: {c['card_bg']};
        border: 1px solid {c['card_border']};
        border-radius: 12px;
        padding: 8px 10px;
    }}
    .notif-card.unread {{
        background-color: {c['card_expanded']};
        border-color: {c['accent_border']};
    }}
    .settings-card {{
        background-color: {c['card_bg']};
        border: 1px solid {c['card_border']};
        border-radius: 12px;
        padding: 8px 12px;
    }}
    separator.subtle-div {{
        background-color: {c['divider']};
        min-height: 1px;
    }}
    scrollbar slider {{
        background-color: {c['scroll_thumb']};
        border-radius: 3px;
        min-width: 5px;
        min-height: 24px;
    }}
    scrollbar trough {{
        background: transparent;
    }}
    """
    return css.encode("utf-8")
