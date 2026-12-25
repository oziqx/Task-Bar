using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace TaskDock
{
    public class JiraUserInfo
    {
        public string DisplayName { get; set; }
        public string AccountId { get; set; }
        public string UserName { get; set; }
    }

    public class JiraService
    {
        static JiraService()
        {
            try
            {
                // TLS 1.2 + TLS 1.3 for modern Jira Cloud & corporate servers
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            }
        }

        private static bool IsCloud(AppSettings s)
        {
            if (s == null) return true;
            if (!string.IsNullOrEmpty(s.JiraMode))
            {
                return s.JiraMode.Equals("cloud", StringComparison.OrdinalIgnoreCase);
            }
            string url = (s.JiraBaseUrl ?? "").ToLowerInvariant();
            return url.Contains(".atlassian.net");
        }

        private static string NormalizeBaseUrl(string raw)
        {
            string url = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(url)) return "";
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
            }
            while (url.EndsWith("/")) url = url.Substring(0, url.Length - 1);
            return url;
        }

        private static string ApiPrefix(AppSettings s)
        {
            return IsCloud(s) ? "/rest/api/3" : "/rest/api/2";
        }

        private static string SendRequest(AppSettings s, string method, string path, string jsonBody)
        {
            string baseUrl = NormalizeBaseUrl(s.JiraBaseUrl);
            if (string.IsNullOrEmpty(baseUrl))
            {
                throw new Exception("Jira URL boş olamaz.");
            }
            string token = SecretProtector.Unprotect(s.JiraTokenProtected);
            if (string.IsNullOrEmpty(token))
            {
                throw new Exception("Jira API Token girilmemiş.");
            }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(baseUrl + path);
            req.Method = method;
            req.Accept = "application/json";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.UserAgent = "TaskDock/1.0";

            bool useBearer = !IsCloud(s) && string.IsNullOrWhiteSpace(s.JiraEmail);
            if (useBearer)
            {
                req.Headers["Authorization"] = "Bearer " + token;
            }
            else
            {
                string email = (s.JiraEmail ?? "").Trim();
                string rawAuth = email + ":" + token;
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawAuth));
                req.Headers["Authorization"] = "Basic " + b64;
            }

            if (jsonBody != null)
            {
                byte[] data = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentType = "application/json; charset=utf-8";
                req.ContentLength = data.Length;
                using (Stream st = req.GetRequestStream())
                {
                    st.Write(data, 0, data.Length);
                }
            }

            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                string detail = wex.Message;
                HttpWebResponse errResp = wex.Response as HttpWebResponse;
                if (errResp != null)
                {
                    try
                    {
                        using (Stream es = errResp.GetResponseStream())
                        using (StreamReader sr = new StreamReader(es, Encoding.UTF8))
                        {
                            string body = sr.ReadToEnd();
                            string parsedErr = ExtractJiraError(body);
                            if (!string.IsNullOrEmpty(parsedErr))
                            {
                                detail = "HTTP " + (int)errResp.StatusCode + ": " + parsedErr;
                            }
                            else
                            {
                                detail = "HTTP " + (int)errResp.StatusCode + " (" + errResp.StatusDescription + ")";
                            }
                        }
                    }
                    catch { }
                    errResp.Close();
                }
                throw new Exception(detail);
            }
        }

        private static string ExtractJiraError(string body)
        {
            try
            {
                Dictionary<string, object> d = MiniJson.Deserialize(body) as Dictionary<string, object>;
                if (d == null) return "";
                List<string> msgs = new List<string>();
                object em;
                if (d.TryGetValue("errorMessages", out em))
                {
                    List<object> list = em as List<object>;
                    if (list != null)
                    {
                        foreach (object o in list) if (o != null) msgs.Add(o.ToString());
                    }
                }
                object errs;
                if (d.TryGetValue("errors", out errs))
                {
                    Dictionary<string, object> ed = errs as Dictionary<string, object>;
                    if (ed != null)
                    {
                        foreach (KeyValuePair<string, object> kv in ed)
                        {
                            msgs.Add(kv.Key + ": " + (kv.Value ?? ""));
                        }
                    }
                }
                return string.Join(" · ", msgs.ToArray());
            }
            catch
            {
                return "";
            }
        }

        public static JiraUserInfo TestConnection(AppSettings s)
        {
            string resp = SendRequest(s, "GET", ApiPrefix(s) + "/myself", null);
            Dictionary<string, object> d = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            if (d == null) throw new Exception("Jira yanıtı okunamadı.");

            JiraUserInfo info = new JiraUserInfo();
            info.DisplayName = DictStr(d, "displayName", DictStr(d, "name", "Kullanıcı"));
            info.AccountId = DictStr(d, "accountId", "");
            info.UserName = DictStr(d, "name", "");
            return info;
        }

        public static List<TaskItem> FetchAssignedIssues(AppSettings s)
        {
            string baseUrl = NormalizeBaseUrl(s.JiraBaseUrl);
            string jql = "assignee = currentUser() AND (statusCategory != Done OR updated >= -14d) ORDER BY updated DESC";
            string resp;

            if (IsCloud(s))
            {
                string body = "{\"jql\":" + MiniJson.Quote(jql) +
                              ",\"maxResults\":60,\"fields\":[\"summary\",\"description\",\"status\",\"priority\",\"updated\",\"comment\"]}";
                try
                {
                    resp = SendRequest(s, "POST", "/rest/api/3/search/jql", body);
                }
                catch
                {
                    // Fallback to v2 search if instance expects legacy search endpoint
                    string q = Uri.EscapeDataString(jql);
                    resp = SendRequest(s, "GET", "/rest/api/2/search?jql=" + q + "&maxResults=60&fields=summary,description,status,priority,updated,comment", null);
                }
            }
            else
            {
                string q = Uri.EscapeDataString(jql);
                resp = SendRequest(s, "GET", "/rest/api/2/search?jql=" + q + "&maxResults=60&fields=summary,description,status,priority,updated,comment", null);
            }

            List<TaskItem> result = new List<TaskItem>();
            Dictionary<string, object> root = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("issues")) return result;

            List<object> issues = root["issues"] as List<object>;
            if (issues == null) return result;

            foreach (object obj in issues)
            {
                Dictionary<string, object> issue = obj as Dictionary<string, object>;
                if (issue == null) continue;
                string key = DictStr(issue, "key", "");
                if (string.IsNullOrEmpty(key)) continue;

                Dictionary<string, object> fields = issue.ContainsKey("fields") ? issue["fields"] as Dictionary<string, object> : null;
                if (fields == null) continue;

                TaskItem item = new TaskItem();
                item.Id = "jira_" + key;
                item.JiraKey = key;
                item.JiraUrl = baseUrl + "/browse/" + key;
                item.Title = DictStr(fields, "summary", key);
                item.Notes = ExtractDescriptionText(fields.ContainsKey("description") ? fields["description"] : null);
                item.DayTag = "Genel";

                // Status
                Dictionary<string, object> st = fields.ContainsKey("status") ? fields["status"] as Dictionary<string, object> : null;
                if (st != null)
                {
                    item.JiraStatus = DictStr(st, "name", "");
                    Dictionary<string, object> sc = st.ContainsKey("statusCategory") ? st["statusCategory"] as Dictionary<string, object> : null;
                    string catKey = sc != null ? DictStr(sc, "key", "") : "";
                    item.IsCompleted = catKey.Equals("done", StringComparison.OrdinalIgnoreCase);
                }

                // Priority
                Dictionary<string, object> pr = fields.ContainsKey("priority") ? fields["priority"] as Dictionary<string, object> : null;
                string pName = pr != null ? DictStr(pr, "name", "").ToLowerInvariant() : "";
                item.Priority = MapJiraPriorityToLocal(pName);

                string updated = DictStr(fields, "updated", "");
                item.CreatedAt = FormatJiraDate(updated);

                // Latest comment snapshot for change notifications
                item.JiraCommentCount = 0;
                Dictionary<string, object> commentWrap = fields.ContainsKey("comment") ? fields["comment"] as Dictionary<string, object> : null;
                if (commentWrap != null)
                {
                    object totObj;
                    if (commentWrap.TryGetValue("total", out totObj) && totObj != null)
                    {
                        double totNum;
                        if (double.TryParse(totObj.ToString(), out totNum)) item.JiraCommentCount = (int)Math.Round(totNum);
                    }

                    List<object> commentsArr = commentWrap.ContainsKey("comments") ? commentWrap["comments"] as List<object> : null;
                    if (commentsArr != null && commentsArr.Count > 0)
                    {
                        if (item.JiraCommentCount == 0) item.JiraCommentCount = commentsArr.Count;
                        Dictionary<string, object> lastC = commentsArr[commentsArr.Count - 1] as Dictionary<string, object>;
                        if (lastC != null)
                        {
                            item.JiraLastCommentId = DictStr(lastC, "id", "");
                            Dictionary<string, object> authorDict = lastC.ContainsKey("author") ? lastC["author"] as Dictionary<string, object> : null;
                            item.JiraLastCommentAuthor = authorDict != null ? DictStr(authorDict, "displayName", DictStr(authorDict, "name", "Birisi")) : "Birisi";
                            string rawBody = ExtractDescriptionText(lastC.ContainsKey("body") ? lastC["body"] : null);
                            rawBody = rawBody.Replace("\r", " ").Replace("\n", " ").Trim();
                            item.JiraLastCommentPreview = rawBody.Length > 100 ? rawBody.Substring(0, 97) + "..." : rawBody;
                        }
                    }
                }

                result.Add(item);
            }
            return result;
        }

        public static string ExtractProjectKey(string issueKey)
        {
            if (string.IsNullOrEmpty(issueKey)) return "";
            int dash = issueKey.IndexOf('-');
            if (dash > 0) return issueKey.Substring(0, dash).Trim().ToUpperInvariant();
            return "";
        }

        public static string DetectMostCommonProjectKey(List<TaskItem> tasks)
        {
            if (tasks == null || tasks.Count == 0) return "";
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string bestKey = "";
            int bestCount = 0;

            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i] == null || !tasks[i].IsJira) continue;
                string pk = ExtractProjectKey(tasks[i].JiraKey);
                if (string.IsNullOrEmpty(pk)) continue;
                int c = counts.ContainsKey(pk) ? counts[pk] + 1 : 1;
                counts[pk] = c;
                if (c > bestCount)
                {
                    bestCount = c;
                    bestKey = pk;
                }
            }
            return bestKey;
        }

        public static string FetchFirstAccessibleProjectKey(AppSettings s)
        {
            try
            {
                if (IsCloud(s))
                {
                    string resp = SendRequest(s, "GET", "/rest/api/3/project/search?maxResults=5", null);
                    Dictionary<string, object> root = MiniJson.Deserialize(resp) as Dictionary<string, object>;
                    if (root != null && root.ContainsKey("values"))
                    {
                        List<object> vals = root["values"] as List<object>;
                        if (vals != null && vals.Count > 0)
                        {
                            Dictionary<string, object> p = vals[0] as Dictionary<string, object>;
                            if (p != null) return DictStr(p, "key", "").ToUpperInvariant();
                        }
                    }
                }
            }
            catch { }

            try
            {
                string resp = SendRequest(s, "GET", "/rest/api/2/project", null);
                List<object> arr = MiniJson.Deserialize(resp) as List<object>;
                if (arr != null && arr.Count > 0)
                {
                    Dictionary<string, object> p = arr[0] as Dictionary<string, object>;
                    if (p != null) return DictStr(p, "key", "").ToUpperInvariant();
                }
            }
            catch { }

            return "";
        }

        private static string FetchFallbackIssueTypeName(AppSettings s, string projectKey)
        {
            try
            {
                string resp = SendRequest(s, "GET", ApiPrefix(s) + "/project/" + Uri.EscapeDataString(projectKey), null);
                Dictionary<string, object> proj = MiniJson.Deserialize(resp) as Dictionary<string, object>;
                if (proj == null || !proj.ContainsKey("issueTypes")) return "";

                List<object> types = proj["issueTypes"] as List<object>;
                if (types == null) return "";

                string firstRegular = "";
                foreach (object o in types)
                {
                    Dictionary<string, object> t = o as Dictionary<string, object>;
                    if (t == null) continue;
                    bool isSub = t.ContainsKey("subtask") && (t["subtask"] is bool) && (bool)t["subtask"];
                    if (isSub) continue;
                    string name = DictStr(t, "name", "");
                    if (string.IsNullOrEmpty(name)) continue;
                    if (string.IsNullOrEmpty(firstRegular)) firstRegular = name;
                    string low = name.ToLowerInvariant();
                    if (low == "task" || low == "görev" || low == "gorev") return name;
                }
                return firstRegular;
            }
            catch
            {
                return "";
            }
        }

        public static TaskItem CreateIssue(AppSettings s, List<TaskItem> existingTasks, string title, string notes, string priority)
        {
            string projectKey = (s.JiraProjectKey ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(projectKey))
            {
                projectKey = DetectMostCommonProjectKey(existingTasks);
            }
            if (string.IsNullOrEmpty(projectKey))
            {
                projectKey = FetchFirstAccessibleProjectKey(s);
            }
            if (string.IsNullOrEmpty(projectKey))
            {
                throw new Exception("Jira projesi otomatik bulunamadı. Ayarlar'dan Proje Kodu girebilirsin.");
            }
            s.JiraProjectKey = projectKey;

            string issueType = string.IsNullOrWhiteSpace(s.JiraIssueType) ? "Task" : s.JiraIssueType.Trim();

            JiraUserInfo me = null;
            try { me = TestConnection(s); } catch { }

            string resp;
            try
            {
                resp = PostCreateIssuePayload(s, projectKey, issueType, title, notes, me);
            }
            catch (Exception firstEx)
            {
                // If default "Task" isn't valid (e.g. Turkish "Görev"), auto-discover project's issue type and retry once
                string msgLow = (firstEx.Message ?? "").ToLowerInvariant();
                if (msgLow.Contains("issuetype") || msgLow.Contains("issue type") || msgLow.Contains("konu türü"))
                {
                    string fallbackType = FetchFallbackIssueTypeName(s, projectKey);
                    if (!string.IsNullOrEmpty(fallbackType) && !fallbackType.Equals(issueType, StringComparison.OrdinalIgnoreCase))
                    {
                        s.JiraIssueType = fallbackType;
                        resp = PostCreateIssuePayload(s, projectKey, fallbackType, title, notes, me);
                    }
                    else
                    {
                        throw;
                    }
                }
                else
                {
                    throw;
                }
            }

            Dictionary<string, object> created = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            string key = created != null ? DictStr(created, "key", "") : "";
            if (string.IsNullOrEmpty(key)) throw new Exception("Jira görev kodu alınamadı.");

            string baseUrl = NormalizeBaseUrl(s.JiraBaseUrl);
            TaskItem item = new TaskItem();
            item.Id = "jira_" + key;
            item.JiraKey = key;
            item.JiraStatus = "To Do";
            item.JiraUrl = baseUrl + "/browse/" + key;
            item.Title = title;
            item.Notes = notes ?? "";
            item.Priority = priority ?? "medium";
            item.DayTag = "Genel";
            item.IsCompleted = false;
            return item;
        }

        private static string PostCreateIssuePayload(AppSettings s, string projectKey, string issueType, string title, string notes, JiraUserInfo me)
        {
            StringBuilder fields = new StringBuilder();
            fields.Append("{");
            fields.Append("\"project\":{\"key\":").Append(MiniJson.Quote(projectKey)).Append("},");
            fields.Append("\"summary\":").Append(MiniJson.Quote(title)).Append(",");
            fields.Append("\"issuetype\":{\"name\":").Append(MiniJson.Quote(issueType)).Append("}");

            if (!string.IsNullOrWhiteSpace(notes))
            {
                fields.Append(",\"description\":").Append(IsCloud(s) ? TextToAdfJson(notes) : MiniJson.Quote(notes));
            }

            if (me != null)
            {
                if (IsCloud(s) && !string.IsNullOrEmpty(me.AccountId))
                {
                    fields.Append(",\"assignee\":{\"accountId\":").Append(MiniJson.Quote(me.AccountId)).Append("}");
                }
                else if (!IsCloud(s) && !string.IsNullOrEmpty(me.UserName))
                {
                    fields.Append(",\"assignee\":{\"name\":").Append(MiniJson.Quote(me.UserName)).Append("}");
                }
            }

            fields.Append("}");
            string payload = "{\"fields\":" + fields.ToString() + "}";
            return SendRequest(s, "POST", ApiPrefix(s) + "/issue", payload);
        }

        public static void UpdateIssue(AppSettings s, TaskItem item)
        {
            if (item == null || !item.IsJira) return;

            StringBuilder fields = new StringBuilder();
            fields.Append("{");
            fields.Append("\"summary\":").Append(MiniJson.Quote(item.Title ?? ""));
            fields.Append(",\"description\":").Append(IsCloud(s) ? TextToAdfJson(item.Notes ?? "") : MiniJson.Quote(item.Notes ?? ""));
            fields.Append("}");

            string payload = "{\"fields\":" + fields.ToString() + "}";
            SendRequest(s, "PUT", ApiPrefix(s) + "/issue/" + Uri.EscapeDataString(item.JiraKey), payload);
        }

        public static List<JiraTransition> GetTransitions(AppSettings s, string jiraKey)
        {
            List<JiraTransition> list = new List<JiraTransition>();
            string resp = SendRequest(s, "GET", ApiPrefix(s) + "/issue/" + Uri.EscapeDataString(jiraKey) + "/transitions", null);
            Dictionary<string, object> root = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("transitions")) return list;

            List<object> arr = root["transitions"] as List<object>;
            if (arr == null) return list;

            foreach (object obj in arr)
            {
                Dictionary<string, object> td = obj as Dictionary<string, object>;
                if (td == null) continue;
                JiraTransition tr = new JiraTransition();
                tr.Id = DictStr(td, "id", "");
                tr.Name = DictStr(td, "name", "");
                Dictionary<string, object> to = td.ContainsKey("to") ? td["to"] as Dictionary<string, object> : null;
                if (to != null)
                {
                    tr.TargetStatusName = DictStr(to, "name", tr.Name);
                    Dictionary<string, object> sc = to.ContainsKey("statusCategory") ? to["statusCategory"] as Dictionary<string, object> : null;
                    tr.TargetCategoryKey = sc != null ? DictStr(sc, "key", "") : "";
                }
                else
                {
                    tr.TargetStatusName = tr.Name;
                    tr.TargetCategoryKey = "";
                }
                if (!string.IsNullOrEmpty(tr.Id)) list.Add(tr);
            }
            return list;
        }

        public static JiraTransition TransitionIssue(AppSettings s, string jiraKey, string transitionId)
        {
            string payload = "{\"transition\":{\"id\":" + MiniJson.Quote(transitionId) + "}}";
            SendRequest(s, "POST", ApiPrefix(s) + "/issue/" + Uri.EscapeDataString(jiraKey) + "/transitions", payload);
            return null;
        }

        public static JiraTransition TransitionByCompletion(AppSettings s, string jiraKey, bool markDone)
        {
            List<JiraTransition> transitions = GetTransitions(s, jiraKey);
            JiraTransition chosen = null;

            if (markDone)
            {
                foreach (JiraTransition t in transitions)
                {
                    if (t.TargetCategoryKey.Equals("done", StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = t;
                        break;
                    }
                }
                if (chosen == null)
                {
                    foreach (JiraTransition t in transitions)
                    {
                        string n = (t.TargetStatusName ?? "").ToLowerInvariant();
                        if (n.Contains("done") || n.Contains("tamam") || n.Contains("closed") || n.Contains("resolved") || n.Contains("bitti"))
                        {
                            chosen = t;
                            break;
                        }
                    }
                }
            }
            else
            {
                foreach (JiraTransition t in transitions)
                {
                    if (t.TargetCategoryKey.Equals("indeterminate", StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = t;
                        break;
                    }
                }
                if (chosen == null)
                {
                    foreach (JiraTransition t in transitions)
                    {
                        if (t.TargetCategoryKey.Equals("new", StringComparison.OrdinalIgnoreCase))
                        {
                            chosen = t;
                            break;
                        }
                    }
                }
            }

            if (chosen == null)
            {
                throw new Exception(markDone
                    ? "Bu Jira görevi için 'Tamamlandı / Done' geçişi bulunamadı."
                    : "Bu Jira görevi için geri açma geçişi bulunamadı.");
            }

            TransitionIssue(s, jiraKey, chosen.Id);
            return chosen;
        }

        public static string NormalizeColumnKey(string statusName, bool isDoneCategory)
        {
            string raw = (statusName ?? "").Trim();
            string low = raw.Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant();

            if (isDoneCategory || low.Contains("done") || low.Contains("tamam") || low.Contains("closed") || low.Contains("resolved") || low.Contains("bitti"))
                return "Done";
            if (low.Contains("daily") || low.Contains("günlük") || low.Contains("gunluk"))
                return "Daily Task";
            if (low.Contains("progress") || low.Contains("devam"))
                return "In Progress";
            if (low.Contains("review") || low.Contains("inceleme") || low.Contains("qa") || low.Contains("test"))
                return "In Review";
            if (string.IsNullOrEmpty(low) || low.Contains("to do") || low.Contains("todo") || low.Contains("yapılacak") || low.Contains("yapilacak") || low.Contains("open") || low.Contains("backlog"))
                return "To Do";

            return raw;
        }

        public static JiraTransition TransitionToColumn(AppSettings s, string jiraKey, string targetColumn)
        {
            List<JiraTransition> transitions = GetTransitions(s, jiraKey);
            if (transitions.Count == 0)
            {
                throw new Exception("Bu görev için Jira'da kullanılabilir geçiş bulunamadı.");
            }

            string targetNorm = (targetColumn ?? "").Trim();
            string targetLow = targetNorm.Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant();
            JiraTransition chosen = null;

            // Pass 1: exact target status or transition name match
            for (int i = 0; i < transitions.Count; i++)
            {
                JiraTransition t = transitions[i];
                string stLow = (t.TargetStatusName ?? "").Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant().Trim();
                string nmLow = (t.Name ?? "").Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant().Trim();
                if (stLow == targetLow || nmLow == targetLow)
                {
                    chosen = t;
                    break;
                }
            }

            // Pass 2: canonical 5-column mapping match
            if (chosen == null)
            {
                for (int i = 0; i < transitions.Count; i++)
                {
                    JiraTransition t = transitions[i];
                    bool isDoneCat = (t.TargetCategoryKey ?? "").Equals("done", StringComparison.OrdinalIgnoreCase);
                    string mappedStatus = NormalizeColumnKey(t.TargetStatusName, isDoneCat);
                    string mappedName = NormalizeColumnKey(t.Name, isDoneCat);
                    if (mappedStatus.Equals(targetNorm, StringComparison.OrdinalIgnoreCase) ||
                        mappedName.Equals(targetNorm, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = t;
                        break;
                    }
                }
            }

            // Pass 3: substring match fallback
            if (chosen == null)
            {
                for (int i = 0; i < transitions.Count; i++)
                {
                    JiraTransition t = transitions[i];
                    string stLow = (t.TargetStatusName ?? "").Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant();
                    if (!string.IsNullOrEmpty(targetLow) && stLow.Contains(targetLow))
                    {
                        chosen = t;
                        break;
                    }
                }
            }

            if (chosen == null)
            {
                List<string> avail = new List<string>();
                for (int i = 0; i < transitions.Count; i++)
                {
                    string lbl = string.IsNullOrEmpty(transitions[i].TargetStatusName) ? transitions[i].Name : transitions[i].TargetStatusName;
                    if (!string.IsNullOrEmpty(lbl) && !avail.Contains(lbl)) avail.Add(lbl);
                }
                throw new Exception("Jira '" + targetColumn + "' geçişine izin vermiyor (mevcut: " + string.Join(", ", avail.ToArray()) + ").");
            }

            TransitionIssue(s, jiraKey, chosen.Id);
            return chosen;
        }

        public static List<JiraCommentItem> GetComments(AppSettings s, string jiraKey)
        {
            List<JiraCommentItem> list = new List<JiraCommentItem>();
            string resp = SendRequest(s, "GET", ApiPrefix(s) + "/issue/" + Uri.EscapeDataString(jiraKey) + "/comment", null);
            Dictionary<string, object> root = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("comments")) return list;

            List<object> arr = root["comments"] as List<object>;
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object> cd = arr[i] as Dictionary<string, object>;
                if (cd == null) continue;
                JiraCommentItem c = ParseCommentDict(cd);
                if (c != null) list.Add(c);
            }
            return list;
        }

        public static JiraCommentItem AddComment(AppSettings s, string jiraKey, string commentText)
        {
            string trimmed = (commentText ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                throw new Exception("Yorum boş olamaz.");
            }

            string bodyJson = IsCloud(s) ? TextToAdfJson(trimmed) : MiniJson.Quote(trimmed);
            string payload = "{\"body\":" + bodyJson + "}";
            string resp = SendRequest(s, "POST", ApiPrefix(s) + "/issue/" + Uri.EscapeDataString(jiraKey) + "/comment", payload);
            Dictionary<string, object> created = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            JiraCommentItem parsed = ParseCommentDict(created);
            if (parsed == null)
            {
                parsed = new JiraCommentItem
                {
                    Id = "",
                    Author = "Sen",
                    Body = trimmed,
                    Created = DateTime.Now.ToString("dd MMM, HH:mm")
                };
            }
            return parsed;
        }

        public static JiraCommentItem UpdateComment(AppSettings s, string jiraKey, string commentId, string newText)
        {
            string trimmed = (newText ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                throw new Exception("Yorum boş olamaz.");
            }
            if (string.IsNullOrEmpty(commentId))
            {
                throw new Exception("Yorum kimliği bulunamadı.");
            }

            string bodyJson = IsCloud(s) ? TextToAdfJson(trimmed) : MiniJson.Quote(trimmed);
            string payload = "{\"body\":" + bodyJson + "}";
            string resp = SendRequest(s, "PUT", ApiPrefix(s) + "/issue/" + Uri.EscapeDataString(jiraKey) + "/comment/" + Uri.EscapeDataString(commentId), payload);
            Dictionary<string, object> updated = MiniJson.Deserialize(resp) as Dictionary<string, object>;
            JiraCommentItem parsed = ParseCommentDict(updated);
            if (parsed == null)
            {
                parsed = new JiraCommentItem
                {
                    Id = commentId,
                    Author = "Sen",
                    Body = trimmed,
                    Created = DateTime.Now.ToString("dd MMM, HH:mm")
                };
            }
            return parsed;
        }

        private static JiraCommentItem ParseCommentDict(Dictionary<string, object> cd)
        {
            if (cd == null) return null;
            JiraCommentItem c = new JiraCommentItem();
            c.Id = DictStr(cd, "id", "");
            Dictionary<string, object> author = cd.ContainsKey("author") ? cd["author"] as Dictionary<string, object> : null;
            c.Author = author != null ? DictStr(author, "displayName", DictStr(author, "name", "Kullanıcı")) : "Kullanıcı";
            c.Body = ExtractDescriptionText(cd.ContainsKey("body") ? cd["body"] : null);
            string createdRaw = DictStr(cd, "created", "");
            DateTime dt;
            if (!string.IsNullOrEmpty(createdRaw) && DateTime.TryParse(createdRaw, out dt))
            {
                c.Created = dt.ToLocalTime().ToString("dd MMM, HH:mm");
            }
            else
            {
                c.Created = "";
            }
            return c;
        }

        private static string MapJiraPriorityToLocal(string jiraPriorityLower)
        {
            if (jiraPriorityLower.Contains("highest") || jiraPriorityLower.Contains("high") ||
                jiraPriorityLower.Contains("critical") || jiraPriorityLower.Contains("blocker") ||
                jiraPriorityLower.Contains("yüksek"))
            {
                return "high";
            }
            if (jiraPriorityLower.Contains("lowest") || jiraPriorityLower.Contains("low") ||
                jiraPriorityLower.Contains("minor") || jiraPriorityLower.Contains("düşük"))
            {
                return "low";
            }
            return "medium";
        }

        private static string FormatJiraDate(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "Jira";
            DateTime dt;
            if (DateTime.TryParse(iso, out dt))
            {
                return "Jira · " + dt.ToLocalTime().ToString("dd MMM, HH:mm");
            }
            return "Jira";
        }

        private static string ExtractDescriptionText(object descObj)
        {
            if (descObj == null) return "";
            if (descObj is string) return (string)descObj;

            // Atlassian Document Format (ADF) recursive text extractor
            StringBuilder sb = new StringBuilder();
            ExtractAdfNode(descObj, sb);
            return sb.ToString().Trim();
        }

        private static void ExtractAdfNode(object node, StringBuilder sb)
        {
            Dictionary<string, object> dict = node as Dictionary<string, object>;
            if (dict == null) return;

            string type = DictStr(dict, "type", "");
            if (type == "text")
            {
                sb.Append(DictStr(dict, "text", ""));
                return;
            }
            if (type == "hardBreak")
            {
                sb.AppendLine();
                return;
            }

            object contentObj;
            if (dict.TryGetValue("content", out contentObj))
            {
                List<object> children = contentObj as List<object>;
                if (children != null)
                {
                    foreach (object child in children)
                    {
                        ExtractAdfNode(child, sb);
                    }
                }
            }

            if (type == "paragraph" || type == "heading" || type == "listItem")
            {
                sb.AppendLine();
            }
        }

        private static string TextToAdfJson(string text)
        {
            string normalized = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = normalized.Split('\n');

            StringBuilder sb = new StringBuilder();
            sb.Append("{\"type\":\"doc\",\"version\":1,\"content\":[");
            bool firstPara = true;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!firstPara) sb.Append(",");
                firstPara = false;
                string line = lines[i];
                if (string.IsNullOrEmpty(line))
                {
                    sb.Append("{\"type\":\"paragraph\",\"content\":[]}");
                }
                else
                {
                    sb.Append("{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":")
                      .Append(MiniJson.Quote(line))
                      .Append("}]}");
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string DictStr(Dictionary<string, object> d, string key, string fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString();
            return fallback;
        }
    }
}
