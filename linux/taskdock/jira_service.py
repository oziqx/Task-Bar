from __future__ import annotations

import base64
import json
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass
from datetime import datetime
from typing import Any, Dict, List, Optional

from .models import (
    AppSettings,
    JiraCommentItem,
    JiraTransition,
    TaskItem,
    format_tr_timestamp,
)
from .storage import SecretProtector


@dataclass
class JiraUserInfo:
    display_name: str = "Kullanıcı"
    account_id: str = ""
    username: str = ""


class JiraService:
    @staticmethod
    def is_cloud(s: AppSettings) -> bool:
        if s.jira_mode:
            return s.jira_mode.lower() == "cloud"
        return ".atlassian.net" in (s.jira_base_url or "").lower()

    @staticmethod
    def normalize_base_url(raw: str) -> str:
        url = (raw or "").strip()
        if not url:
            return ""
        if not url.lower().startswith(("http://", "https://")):
            url = "https://" + url
        return url.rstrip("/")

    @classmethod
    def api_prefix(cls, s: AppSettings) -> str:
        return "/rest/api/3" if cls.is_cloud(s) else "/rest/api/2"

    @classmethod
    def _send(cls, s: AppSettings, method: str, path: str, payload: Optional[Dict[str, Any]] = None) -> Any:
        base_url = cls.normalize_base_url(s.jira_base_url)
        if not base_url:
            raise RuntimeError("Jira URL boş olamaz.")

        token = SecretProtector.unprotect(s.jira_token_protected)
        if not token:
            raise RuntimeError("Jira API Token girilmemiş.")

        data_bytes = None
        headers = {
            "Accept": "application/json",
            "User-Agent": "TaskDock-Linux/1.0",
        }
        if payload is not None:
            data_bytes = json.dumps(payload, ensure_ascii=False).encode("utf-8")
            headers["Content-Type"] = "application/json; charset=utf-8"

        use_bearer = (not cls.is_cloud(s)) and (not (s.jira_email or "").strip())
        if use_bearer:
            headers["Authorization"] = f"Bearer {token}"
        else:
            raw_auth = f"{(s.jira_email or '').strip()}:{token}".encode("utf-8")
            headers["Authorization"] = "Basic " + base64.b64encode(raw_auth).decode("ascii")

        req = urllib.request.Request(base_url + path, data=data_bytes, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=15) as resp:
                raw_body = resp.read().decode("utf-8", errors="replace").strip()
                if not raw_body:
                    return {}
                return json.loads(raw_body)
        except urllib.error.HTTPError as err:
            detail = f"HTTP {err.code} ({err.reason})"
            try:
                err_body = err.read().decode("utf-8", errors="replace")
                parsed_err = cls._extract_jira_error(err_body)
                if parsed_err:
                    detail = f"HTTP {err.code}: {parsed_err}"
            except Exception:
                pass
            raise RuntimeError(detail) from err
        except urllib.error.URLError as err:
            raise RuntimeError(f"Bağlantı hatası: {err.reason}") from err

    @staticmethod
    def _extract_jira_error(body: str) -> str:
        try:
            d = json.loads(body)
            if not isinstance(d, dict):
                return ""
            msgs: List[str] = []
            for m in d.get("errorMessages") or []:
                if m:
                    msgs.append(str(m))
            errs = d.get("errors")
            if isinstance(errs, dict):
                for k, v in errs.items():
                    msgs.append(f"{k}: {v}")
            return " · ".join(msgs)
        except Exception:
            return ""

    @staticmethod
    def _tr_lower(text: str) -> str:
        return (text or "").replace("İ", "I").replace("ı", "i").lower().strip()

    @classmethod
    def normalize_column_key(cls, status_name: str, is_done_category: bool) -> str:
        raw = (status_name or "").strip()
        low = cls._tr_lower(raw)
        if is_done_category or any(k in low for k in ("done", "tamam", "closed", "resolved", "bitti")):
            return "Done"
        if any(k in low for k in ("daily", "günlük", "gunluk")):
            return "Daily Task"
        if any(k in low for k in ("progress", "devam")):
            return "In Progress"
        if any(k in low for k in ("review", "inceleme", "qa", "test")):
            return "In Review"
        if not low or any(k in low for k in ("to do", "todo", "yapılacak", "yapilacak", "open", "backlog")):
            return "To Do"
        return raw

    @classmethod
    def test_connection(cls, s: AppSettings) -> JiraUserInfo:
        d = cls._send(s, "GET", cls.api_prefix(s) + "/myself")
        if not isinstance(d, dict):
            raise RuntimeError("Jira yanıtı okunamadı.")
        return JiraUserInfo(
            display_name=str(d.get("displayName") or d.get("name") or "Kullanıcı"),
            account_id=str(d.get("accountId") or ""),
            username=str(d.get("name") or ""),
        )

    @classmethod
    def fetch_assigned_issues(cls, s: AppSettings) -> List[TaskItem]:
        base_url = cls.normalize_base_url(s.jira_base_url)
        jql = "assignee = currentUser() AND (statusCategory != Done OR updated >= -14d) ORDER BY updated DESC"

        if cls.is_cloud(s):
            try:
                root = cls._send(
                    s,
                    "POST",
                    "/rest/api/3/search/jql",
                    {
                        "jql": jql,
                        "maxResults": 60,
                        "fields": ["summary", "description", "status", "priority", "updated", "comment"],
                    },
                )
            except Exception:
                q = urllib.parse.quote(jql)
                root = cls._send(
                    s,
                    "GET",
                    f"/rest/api/2/search?jql={q}&maxResults=60&fields=summary,description,status,priority,updated,comment",
                )
        else:
            q = urllib.parse.quote(jql)
            root = cls._send(
                s,
                "GET",
                f"/rest/api/2/search?jql={q}&maxResults=60&fields=summary,description,status,priority,updated,comment",
            )

        issues = root.get("issues", []) if isinstance(root, dict) else []
        result: List[TaskItem] = []

        for issue in issues:
            if not isinstance(issue, dict):
                continue
            key = str(issue.get("key") or "")
            if not key:
                continue
            fields = issue.get("fields")
            if not isinstance(fields, dict):
                continue

            item = TaskItem(
                id=f"jira_{key}",
                jira_key=key,
                jira_url=f"{base_url}/browse/{key}",
                title=str(fields.get("summary") or key),
                notes=cls.extract_description_text(fields.get("description")),
                day_tag="Genel",
            )

            st = fields.get("status")
            if isinstance(st, dict):
                item.jira_status = str(st.get("name") or "")
                sc = st.get("statusCategory")
                cat_key = str(sc.get("key") or "") if isinstance(sc, dict) else ""
                item.is_completed = cat_key.lower() == "done"

            pr = fields.get("priority")
            p_name = str(pr.get("name") or "").lower() if isinstance(pr, dict) else ""
            item.priority = cls._map_priority(p_name)
            item.created_at = cls._format_jira_date(str(fields.get("updated") or ""))

            # Comment snapshot for change notifications
            item.jira_comment_count = 0
            c_wrap = fields.get("comment")
            if isinstance(c_wrap, dict):
                if c_wrap.get("total") is not None:
                    try:
                        item.jira_comment_count = int(c_wrap["total"])
                    except (ValueError, TypeError):
                        pass
                c_arr = c_wrap.get("comments")
                if isinstance(c_arr, list) and c_arr:
                    if item.jira_comment_count == 0:
                        item.jira_comment_count = len(c_arr)
                    last_c = c_arr[-1]
                    if isinstance(last_c, dict):
                        item.jira_last_comment_id = str(last_c.get("id") or "")
                        author = last_c.get("author")
                        if isinstance(author, dict):
                            item.jira_last_comment_author = str(
                                author.get("displayName") or author.get("name") or "Birisi"
                            )
                        else:
                            item.jira_last_comment_author = "Birisi"
                        raw_body = cls.extract_description_text(last_c.get("body"))
                        raw_body = raw_body.replace("\r", " ").replace("\n", " ").strip()
                        item.jira_last_comment_preview = (
                            raw_body[:97] + "..." if len(raw_body) > 100 else raw_body
                        )

            result.append(item)
        return result

    @staticmethod
    def extract_project_key(issue_key: str) -> str:
        if not issue_key or "-" not in issue_key:
            return ""
        return issue_key.split("-", 1)[0].strip().upper()

    @classmethod
    def detect_most_common_project_key(cls, tasks: List[TaskItem]) -> str:
        counts: Dict[str, int] = {}
        best_key = ""
        best_cnt = 0
        for t in tasks:
            if not t.is_jira:
                continue
            pk = cls.extract_project_key(t.jira_key)
            if not pk:
                continue
            counts[pk] = counts.get(pk, 0) + 1
            if counts[pk] > best_cnt:
                best_cnt = counts[pk]
                best_key = pk
        return best_key

    @classmethod
    def fetch_first_accessible_project_key(cls, s: AppSettings) -> str:
        if cls.is_cloud(s):
            try:
                root = cls._send(s, "GET", "/rest/api/3/project/search?maxResults=5")
                vals = root.get("values") if isinstance(root, dict) else None
                if isinstance(vals, list) and vals and isinstance(vals[0], dict):
                    return str(vals[0].get("key") or "").upper()
            except Exception:
                pass
        try:
            arr = cls._send(s, "GET", "/rest/api/2/project")
            if isinstance(arr, list) and arr and isinstance(arr[0], dict):
                return str(arr[0].get("key") or "").upper()
        except Exception:
            pass
        return ""

    @classmethod
    def _fetch_fallback_issue_type(cls, s: AppSettings, project_key: str) -> str:
        try:
            proj = cls._send(s, "GET", cls.api_prefix(s) + "/project/" + urllib.parse.quote(project_key))
            types = proj.get("issueTypes") if isinstance(proj, dict) else None
            if not isinstance(types, list):
                return ""
            first_regular = ""
            for t in types:
                if not isinstance(t, dict) or t.get("subtask") is True:
                    continue
                name = str(t.get("name") or "")
                if not name:
                    continue
                if not first_regular:
                    first_regular = name
                if name.lower() in ("task", "görev", "gorev"):
                    return name
            return first_regular
        except Exception:
            return ""

    @classmethod
    def create_issue(
        cls, s: AppSettings, existing_tasks: List[TaskItem], title: str, notes: str = "", priority: str = "medium"
    ) -> TaskItem:
        project_key = (s.jira_project_key or "").strip().upper()
        if not project_key:
            project_key = cls.detect_most_common_project_key(existing_tasks)
        if not project_key:
            project_key = cls.fetch_first_accessible_project_key(s)
        if not project_key:
            raise RuntimeError("Jira projesi otomatik bulunamadı. Ayarlar'dan Proje Kodu girebilirsin.")
        s.jira_project_key = project_key

        issue_type = (s.jira_issue_type or "Task").strip() or "Task"
        me: Optional[JiraUserInfo] = None
        try:
            me = cls.test_connection(s)
        except Exception:
            pass

        try:
            created = cls._post_create_issue(s, project_key, issue_type, title, notes, me)
        except Exception as first_err:
            msg_low = str(first_err).lower()
            if any(k in msg_low for k in ("issuetype", "issue type", "konu türü")):
                fallback = cls._fetch_fallback_issue_type(s, project_key)
                if fallback and fallback.lower() != issue_type.lower():
                    s.jira_issue_type = fallback
                    created = cls._post_create_issue(s, project_key, fallback, title, notes, me)
                else:
                    raise
            else:
                raise

        key = str(created.get("key") or "") if isinstance(created, dict) else ""
        if not key:
            raise RuntimeError("Jira görev kodu alınamadı.")

        base_url = cls.normalize_base_url(s.jira_base_url)
        return TaskItem(
            id=f"jira_{key}",
            jira_key=key,
            jira_status="To Do",
            jira_url=f"{base_url}/browse/{key}",
            title=title,
            notes=notes,
            priority=priority,
            day_tag="Genel",
            is_completed=False,
            jira_comment_count=0,
        )

    @classmethod
    def _post_create_issue(
        cls,
        s: AppSettings,
        project_key: str,
        issue_type: str,
        title: str,
        notes: str,
        me: Optional[JiraUserInfo],
    ) -> Any:
        fields: Dict[str, Any] = {
            "project": {"key": project_key},
            "summary": title,
            "issuetype": {"name": issue_type},
        }
        if notes.strip():
            fields["description"] = cls.text_to_adf(notes) if cls.is_cloud(s) else notes
        if me is not None:
            if cls.is_cloud(s) and me.account_id:
                fields["assignee"] = {"accountId": me.account_id}
            elif (not cls.is_cloud(s)) and me.username:
                fields["assignee"] = {"name": me.username}
        return cls._send(s, "POST", cls.api_prefix(s) + "/issue", {"fields": fields})

    @classmethod
    def update_issue(cls, s: AppSettings, item: TaskItem) -> None:
        if not item.is_jira:
            return
        fields: Dict[str, Any] = {
            "summary": item.title or "",
            "description": cls.text_to_adf(item.notes or "") if cls.is_cloud(s) else (item.notes or ""),
        }
        cls._send(
            s,
            "PUT",
            cls.api_prefix(s) + "/issue/" + urllib.parse.quote(item.jira_key),
            {"fields": fields},
        )

    @classmethod
    def get_transitions(cls, s: AppSettings, jira_key: str) -> List[JiraTransition]:
        root = cls._send(
            s, "GET", cls.api_prefix(s) + "/issue/" + urllib.parse.quote(jira_key) + "/transitions"
        )
        arr = root.get("transitions", []) if isinstance(root, dict) else []
        out: List[JiraTransition] = []
        for td in arr:
            if not isinstance(td, dict):
                continue
            tid = str(td.get("id") or "")
            if not tid:
                continue
            name = str(td.get("name") or "")
            to = td.get("to")
            if isinstance(to, dict):
                target_name = str(to.get("name") or name)
                sc = to.get("statusCategory")
                cat_key = str(sc.get("key") or "") if isinstance(sc, dict) else ""
            else:
                target_name = name
                cat_key = ""
            out.append(JiraTransition(id=tid, name=name, target_status_name=target_name, target_category_key=cat_key))
        return out

    @classmethod
    def transition_issue(cls, s: AppSettings, jira_key: str, transition_id: str) -> None:
        cls._send(
            s,
            "POST",
            cls.api_prefix(s) + "/issue/" + urllib.parse.quote(jira_key) + "/transitions",
            {"transition": {"id": transition_id}},
        )

    @classmethod
    def transition_by_completion(cls, s: AppSettings, jira_key: str, mark_done: bool) -> JiraTransition:
        transitions = cls.get_transitions(s, jira_key)
        chosen: Optional[JiraTransition] = None

        if mark_done:
            for t in transitions:
                if t.target_category_key.lower() == "done":
                    chosen = t
                    break
            if chosen is None:
                for t in transitions:
                    low = cls._tr_lower(t.target_status_name)
                    if any(k in low for k in ("done", "tamam", "closed", "resolved", "bitti")):
                        chosen = t
                        break
        else:
            for t in transitions:
                if t.target_category_key.lower() == "indeterminate":
                    chosen = t
                    break
            if chosen is None:
                for t in transitions:
                    if t.target_category_key.lower() == "new":
                        chosen = t
                        break

        if chosen is None:
            raise RuntimeError(
                "Bu Jira görevi için 'Tamamlandı / Done' geçişi bulunamadı."
                if mark_done
                else "Bu Jira görevi için geri açma geçişi bulunamadı."
            )

        cls.transition_issue(s, jira_key, chosen.id)
        return chosen

    @classmethod
    def transition_to_column(cls, s: AppSettings, jira_key: str, target_column: str) -> JiraTransition:
        transitions = cls.get_transitions(s, jira_key)
        if not transitions:
            raise RuntimeError("Bu görev için Jira'da kullanılabilir geçiş bulunamadı.")

        target_norm = (target_column or "").strip()
        target_low = cls._tr_lower(target_norm)
        chosen: Optional[JiraTransition] = None

        # Pass 1: exact match
        for t in transitions:
            if cls._tr_lower(t.target_status_name) == target_low or cls._tr_lower(t.name) == target_low:
                chosen = t
                break

        # Pass 2: canonical 5-column mapping match
        if chosen is None:
            for t in transitions:
                is_done_cat = t.target_category_key.lower() == "done"
                if (
                    cls.normalize_column_key(t.target_status_name, is_done_cat).lower() == target_norm.lower()
                    or cls.normalize_column_key(t.name, is_done_cat).lower() == target_norm.lower()
                ):
                    chosen = t
                    break

        # Pass 3: substring fallback
        if chosen is None and target_low:
            for t in transitions:
                if target_low in cls._tr_lower(t.target_status_name):
                    chosen = t
                    break

        if chosen is None:
            avail = []
            for t in transitions:
                lbl = t.target_status_name or t.name
                if lbl and lbl not in avail:
                    avail.append(lbl)
            raise RuntimeError(
                f"Jira '{target_column}' geçişine izin vermiyor (mevcut: {', '.join(avail)})."
            )

        cls.transition_issue(s, jira_key, chosen.id)
        return chosen

    @classmethod
    def get_comments(cls, s: AppSettings, jira_key: str) -> List[JiraCommentItem]:
        root = cls._send(
            s, "GET", cls.api_prefix(s) + "/issue/" + urllib.parse.quote(jira_key) + "/comment"
        )
        arr = root.get("comments", []) if isinstance(root, dict) else []
        out: List[JiraCommentItem] = []
        for cd in arr:
            parsed = cls._parse_comment(cd)
            if parsed is not None:
                out.append(parsed)
        return out

    @classmethod
    def add_comment(cls, s: AppSettings, jira_key: str, text: str) -> JiraCommentItem:
        trimmed = (text or "").strip()
        if not trimmed:
            raise RuntimeError("Yorum boş olamaz.")
        body_val: Any = cls.text_to_adf(trimmed) if cls.is_cloud(s) else trimmed
        created = cls._send(
            s,
            "POST",
            cls.api_prefix(s) + "/issue/" + urllib.parse.quote(jira_key) + "/comment",
            {"body": body_val},
        )
        return cls._parse_comment(created) or JiraCommentItem(
            id="", author="Sen", body=trimmed, created=format_tr_timestamp()
        )

    @classmethod
    def update_comment(cls, s: AppSettings, jira_key: str, comment_id: str, new_text: str) -> JiraCommentItem:
        trimmed = (new_text or "").strip()
        if not trimmed:
            raise RuntimeError("Yorum boş olamaz.")
        if not comment_id:
            raise RuntimeError("Yorum kimliği bulunamadı.")
        body_val: Any = cls.text_to_adf(trimmed) if cls.is_cloud(s) else trimmed
        updated = cls._send(
            s,
            "PUT",
            cls.api_prefix(s)
            + "/issue/"
            + urllib.parse.quote(jira_key)
            + "/comment/"
            + urllib.parse.quote(comment_id),
            {"body": body_val},
        )
        return cls._parse_comment(updated) or JiraCommentItem(
            id=comment_id, author="Sen", body=trimmed, created=format_tr_timestamp()
        )

    @classmethod
    def _parse_comment(cls, cd: Any) -> Optional[JiraCommentItem]:
        if not isinstance(cd, dict):
            return None
        author = cd.get("author")
        author_name = (
            str(author.get("displayName") or author.get("name") or "Kullanıcı")
            if isinstance(author, dict)
            else "Kullanıcı"
        )
        created_str = cls._format_comment_date(str(cd.get("created") or ""))
        return JiraCommentItem(
            id=str(cd.get("id") or ""),
            author=author_name,
            body=cls.extract_description_text(cd.get("body")),
            created=created_str,
        )

    @staticmethod
    def _map_priority(p_low: str) -> str:
        if any(k in p_low for k in ("highest", "high", "critical", "blocker", "yüksek")):
            return "high"
        if any(k in p_low for k in ("lowest", "low", "minor", "düşük")):
            return "low"
        return "medium"

    @staticmethod
    def _parse_iso_dt(raw: str) -> Optional[datetime]:
        if not raw:
            return None
        try:
            # Handle Jira ISO timestamps like 2026-12-25T20:10:00.000+0300 or Z
            s = raw.replace("Z", "+00:00")
            if len(s) >= 5 and s[-5] in ("+", "-") and s[-4:].isdigit():
                s = s[:-2] + ":" + s[-2:]
            dt = datetime.fromisoformat(s)
            return dt.astimezone() if dt.tzinfo else dt
        except Exception:
            return None

    @classmethod
    def _format_jira_date(cls, iso: str) -> str:
        dt = cls._parse_iso_dt(iso)
        return f"Jira · {format_tr_timestamp(dt)}" if dt else "Jira"

    @classmethod
    def _format_comment_date(cls, iso: str) -> str:
        dt = cls._parse_iso_dt(iso)
        return format_tr_timestamp(dt) if dt else ""

    @classmethod
    def extract_description_text(cls, desc: Any) -> str:
        if desc is None:
            return ""
        if isinstance(desc, str):
            return desc
        parts: List[str] = []
        cls._walk_adf(desc, parts)
        return "".join(parts).strip()

    @classmethod
    def _walk_adf(cls, node: Any, out: List[str]) -> None:
        if not isinstance(node, dict):
            return
        ntype = node.get("type")
        if ntype == "text":
            out.append(str(node.get("text") or ""))
            return
        if ntype == "hardBreak":
            out.append("\n")
            return
        children = node.get("content")
        if isinstance(children, list):
            for ch in children:
                cls._walk_adf(ch, out)
        if ntype in ("paragraph", "heading", "listItem"):
            out.append("\n")

    @staticmethod
    def text_to_adf(text: str) -> Dict[str, Any]:
        lines = (text or "").replace("\r\n", "\n").replace("\r", "\n").split("\n")
        content = []
        for line in lines:
            if line:
                content.append({"type": "paragraph", "content": [{"type": "text", "text": line}]})
            else:
                content.append({"type": "paragraph", "content": []})
        return {"type": "doc", "version": 1, "content": content}
