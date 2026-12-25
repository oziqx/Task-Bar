from __future__ import annotations

import base64
import hashlib
import json
import os
import shutil
import subprocess
from pathlib import Path
from typing import List

from .models import AppSettings, JiraNotification, TaskItem


KEYRING_MARKER = "keyring::taskdock_jira_token"
LOCAL_OBF_PREFIX = "localv1::"


class SecretProtector:
    """Stores Jira API token securely in Linux Secret Service (GNOME Keyring / KWallet)
    with a graceful machine+UID-bound chmod 0600 fallback on minimal desktops."""

    @staticmethod
    def _has_secret_tool() -> bool:
        return shutil.which("secret-tool") is not None

    @staticmethod
    def _machine_key() -> bytes:
        machine_id = ""
        for path in ("/etc/machine-id", "/var/lib/dbus/machine-id"):
            try:
                if os.path.exists(path):
                    machine_id = Path(path).read_text(encoding="utf-8").strip()
                    break
            except OSError:
                pass
        uid = str(os.getuid()) if hasattr(os, "getuid") else "0"
        seed = f"TaskDockLinux::{machine_id}::{uid}::{os.environ.get('USER', '')}".encode("utf-8")
        return hashlib.sha256(seed).digest()

    @classmethod
    def _xor_bytes(cls, data: bytes) -> bytes:
        key = cls._machine_key()
        out = bytearray(len(data))
        for i, b in enumerate(data):
            out[i] = b ^ key[i % len(key)]
        return bytes(out)

    @classmethod
    def protect(cls, plain_text: str) -> str:
        if not plain_text:
            cls.clear_keyring()
            return ""

        # 1. Try native libsecret via PyGObject Secret-1
        try:
            import gi
            gi.require_version("Secret", "1")
            from gi.repository import Secret

            schema = Secret.Schema.new(
                "com.taskdock.JiraToken",
                Secret.SchemaFlags.NONE,
                {"service": Secret.SchemaAttributeType.STRING},
            )
            ok = Secret.password_store_sync(
                schema,
                {"service": "taskdock-jira"},
                Secret.COLLECTION_DEFAULT,
                "TaskDock Jira API Token",
                plain_text,
                None,
            )
            if ok:
                return KEYRING_MARKER
        except Exception:
            pass

        # 2. Try secret-tool CLI (libsecret-tools)
        if cls._has_secret_tool():
            try:
                res = subprocess.run(
                    [
                        "secret-tool", "store",
                        "--label=TaskDock Jira API Token",
                        "application", "taskdock",
                        "kind", "jira-token",
                    ],
                    input=plain_text.encode("utf-8"),
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    timeout=4,
                    check=False,
                )
                if res.returncode == 0:
                    return KEYRING_MARKER
            except Exception:
                pass

        # 3. Fallback: machine-id + UID bound obfuscated token (settings.json has 0600 perms)
        encoded = base64.b64encode(cls._xor_bytes(plain_text.encode("utf-8"))).decode("ascii")
        return LOCAL_OBF_PREFIX + encoded

    @classmethod
    def unprotect(cls, stored_value: str) -> str:
        if not stored_value:
            return ""

        if stored_value == KEYRING_MARKER:
            try:
                import gi
                gi.require_version("Secret", "1")
                from gi.repository import Secret

                schema = Secret.Schema.new(
                    "com.taskdock.JiraToken",
                    Secret.SchemaFlags.NONE,
                    {"service": Secret.SchemaAttributeType.STRING},
                )
                val = Secret.password_lookup_sync(schema, {"service": "taskdock-jira"}, None)
                if val:
                    return str(val)
            except Exception:
                pass

            if cls._has_secret_tool():
                try:
                    res = subprocess.run(
                        ["secret-tool", "lookup", "application", "taskdock", "kind", "jira-token"],
                        stdout=subprocess.PIPE,
                        stderr=subprocess.DEVNULL,
                        timeout=4,
                        check=False,
                    )
                    if res.returncode == 0:
                        return res.stdout.decode("utf-8").strip()
                except Exception:
                    pass
            return ""

        if stored_value.startswith(LOCAL_OBF_PREFIX):
            try:
                raw = base64.b64decode(stored_value[len(LOCAL_OBF_PREFIX):].encode("ascii"))
                return cls._xor_bytes(raw).decode("utf-8")
            except Exception:
                return ""

        return ""

    @classmethod
    def clear_keyring(cls) -> None:
        try:
            import gi
            gi.require_version("Secret", "1")
            from gi.repository import Secret

            schema = Secret.Schema.new(
                "com.taskdock.JiraToken",
                Secret.SchemaFlags.NONE,
                {"service": Secret.SchemaAttributeType.STRING},
            )
            Secret.password_clear_sync(schema, {"service": "taskdock-jira"}, None)
        except Exception:
            pass


class StorageService:
    def __init__(self) -> None:
        xdg_data = os.environ.get("XDG_DATA_HOME")
        base = Path(xdg_data) if xdg_data else (Path.home() / ".local" / "share")
        self._data_dir = base / "taskdock"
        self._tasks_path = self._data_dir / "tasks.json"
        self._settings_path = self._data_dir / "settings.json"
        self._notifications_path = self._data_dir / "notifications.json"
        self._ensure_dir()

    @property
    def data_directory(self) -> str:
        return str(self._data_dir)

    def _ensure_dir(self) -> None:
        self._data_dir.mkdir(parents=True, exist_ok=True)
        try:
            os.chmod(self._data_dir, 0o700)
        except OSError:
            pass

    def _write_json(self, path: Path, payload: object, secret_mode: bool = False) -> None:
        self._ensure_dir()
        tmp = path.with_suffix(".tmp")
        tmp.write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")
        if secret_mode:
            try:
                os.chmod(tmp, 0o600)
            except OSError:
                pass
        os.replace(tmp, path)

    def load_tasks(self) -> List[TaskItem]:
        if not self._tasks_path.exists():
            defaults = self._create_starter_tasks()
            self.save_tasks(defaults)
            return defaults
        try:
            raw = json.loads(self._tasks_path.read_text(encoding="utf-8"))
            items = raw.get("Tasks", []) if isinstance(raw, dict) else []
            return [TaskItem.from_dict(x) for x in items if isinstance(x, dict)]
        except Exception:
            return []

    def save_tasks(self, tasks: List[TaskItem]) -> None:
        try:
            self._write_json(self._tasks_path, {"Tasks": [t.to_dict() for t in tasks]})
        except OSError:
            pass

    def load_settings(self) -> AppSettings:
        if self._settings_path.exists():
            try:
                raw = json.loads(self._settings_path.read_text(encoding="utf-8"))
                if isinstance(raw, dict):
                    return AppSettings.from_dict(raw)
            except Exception:
                pass
        defaults = AppSettings()
        self.save_settings(defaults)
        return defaults

    def save_settings(self, settings: AppSettings) -> None:
        try:
            self._write_json(self._settings_path, settings.to_dict(), secret_mode=True)
        except OSError:
            pass

    def load_notifications(self) -> List[JiraNotification]:
        if not self._notifications_path.exists():
            return []
        try:
            raw = json.loads(self._notifications_path.read_text(encoding="utf-8"))
            items = raw.get("Notifications", []) if isinstance(raw, dict) else []
            return [JiraNotification.from_dict(x) for x in items if isinstance(x, dict)]
        except Exception:
            return []

    def save_notifications(self, notifications: List[JiraNotification]) -> None:
        try:
            capped = notifications[:50]
            self._write_json(
                self._notifications_path,
                {"Notifications": [n.to_dict() for n in capped]},
            )
        except OSError:
            pass

    @staticmethod
    def _create_starter_tasks() -> List[TaskItem]:
        return [
            TaskItem(
                title="Haftalık sprint toplantısı notlarını toparla",
                notes="Öncelikli maddeleri ekip kanalına paylaş, aksiyon sahiplerini işaretle.",
                priority="high",
                day_tag="Pzt",
                is_completed=False,
            ),
            TaskItem(
                title="TaskDock Linux sürümünü incele ve Jira bağlantısını ekle",
                notes="Ayarlar > Jira Bağlantısı sekmesinden Jira Cloud veya Server bilgilerini girerek görevlerini senkronize edebilirsin.",
                priority="medium",
                day_tag="Genel",
                is_completed=False,
            ),
        ]
