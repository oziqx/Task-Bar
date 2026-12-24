using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace TaskDock
{
    public static class SecretProtector
    {
        public static string Protect(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return "";
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(plainText);
                byte[] encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(encrypted);
            }
            catch
            {
                return "";
            }
        }

        public static string Unprotect(string protectedBase64)
        {
            if (string.IsNullOrEmpty(protectedBase64)) return "";
            try
            {
                byte[] encrypted = Convert.FromBase64String(protectedBase64);
                byte[] bytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch
            {
                return "";
            }
        }
    }

    public class StorageService
    {
        private readonly string _dataDir;
        private readonly string _tasksPath;
        private readonly string _settingsPath;
        private readonly string _notificationsPath;

        public StorageService()
        {
            string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrEmpty(exeDir))
            {
                exeDir = AppDomain.CurrentDomain.BaseDirectory;
            }
            _dataDir = Path.Combine(exeDir, "data");
            _tasksPath = Path.Combine(_dataDir, "tasks.json");
            _settingsPath = Path.Combine(_dataDir, "settings.json");
            _notificationsPath = Path.Combine(_dataDir, "notifications.json");
            EnsureDirectory();
        }

        public string DataDirectory
        {
            get { return _dataDir; }
        }

        private void EnsureDirectory()
        {
            if (!Directory.Exists(_dataDir))
            {
                Directory.CreateDirectory(_dataDir);
            }
        }

        public List<TaskItem> LoadTasks()
        {
            try
            {
                if (!File.Exists(_tasksPath))
                {
                    List<TaskItem> defaults = CreateStarterTasks();
                    SaveTasks(defaults);
                    return defaults;
                }

                string json = File.ReadAllText(_tasksPath, Encoding.UTF8);
                Dictionary<string, object> root = MiniJson.Deserialize(json) as Dictionary<string, object>;
                if (root != null && root.ContainsKey("Tasks"))
                {
                    List<object> list = root["Tasks"] as List<object>;
                    if (list != null)
                    {
                        List<TaskItem> result = new List<TaskItem>();
                        foreach (object obj in list)
                        {
                            Dictionary<string, object> d = obj as Dictionary<string, object>;
                            if (d == null) continue;
                            TaskItem item = new TaskItem();
                            item.Id = GetString(d, "Id", item.Id);
                            item.Title = GetString(d, "Title", "");
                            item.Notes = GetString(d, "Notes", "");
                            item.IsCompleted = GetBool(d, "IsCompleted", false);
                            item.Priority = GetString(d, "Priority", "medium");
                            item.DayTag = GetString(d, "DayTag", "Genel");
                            item.CreatedAt = GetString(d, "CreatedAt", item.CreatedAt);
                            item.JiraKey = GetString(d, "JiraKey", "");
                            item.JiraStatus = GetString(d, "JiraStatus", "");
                            item.JiraUrl = GetString(d, "JiraUrl", "");
                            item.JiraCommentCount = (int)Math.Round(GetDouble(d, "JiraCommentCount", -1));
                            item.JiraLastCommentId = GetString(d, "JiraLastCommentId", "");
                            item.JiraLastCommentAuthor = GetString(d, "JiraLastCommentAuthor", "");
                            item.JiraLastCommentPreview = GetString(d, "JiraLastCommentPreview", "");
                            result.Add(item);
                        }
                        return result;
                    }
                }
            }
            catch { }
            return new List<TaskItem>();
        }

        public void SaveTasks(List<TaskItem> tasks)
        {
            try
            {
                EnsureDirectory();
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"Tasks\":[");
                if (tasks != null)
                {
                    for (int i = 0; i < tasks.Count; i++)
                    {
                        if (i > 0) sb.Append(",");
                        TaskItem t = tasks[i];
                        sb.Append("{");
                        sb.Append("\"Id\":").Append(MiniJson.Quote(t.Id)).Append(",");
                        sb.Append("\"Title\":").Append(MiniJson.Quote(t.Title)).Append(",");
                        sb.Append("\"Notes\":").Append(MiniJson.Quote(t.Notes)).Append(",");
                        sb.Append("\"IsCompleted\":").Append(t.IsCompleted ? "true" : "false").Append(",");
                        sb.Append("\"Priority\":").Append(MiniJson.Quote(t.Priority)).Append(",");
                        sb.Append("\"DayTag\":").Append(MiniJson.Quote(t.DayTag)).Append(",");
                        sb.Append("\"CreatedAt\":").Append(MiniJson.Quote(t.CreatedAt)).Append(",");
                        sb.Append("\"JiraKey\":").Append(MiniJson.Quote(t.JiraKey)).Append(",");
                        sb.Append("\"JiraStatus\":").Append(MiniJson.Quote(t.JiraStatus)).Append(",");
                        sb.Append("\"JiraUrl\":").Append(MiniJson.Quote(t.JiraUrl)).Append(",");
                        sb.Append("\"JiraCommentCount\":").Append(t.JiraCommentCount).Append(",");
                        sb.Append("\"JiraLastCommentId\":").Append(MiniJson.Quote(t.JiraLastCommentId)).Append(",");
                        sb.Append("\"JiraLastCommentAuthor\":").Append(MiniJson.Quote(t.JiraLastCommentAuthor)).Append(",");
                        sb.Append("\"JiraLastCommentPreview\":").Append(MiniJson.Quote(t.JiraLastCommentPreview));
                        sb.Append("}");
                    }
                }
                sb.Append("]}");
                File.WriteAllText(_tasksPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public AppSettings LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    string json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                    Dictionary<string, object> d = MiniJson.Deserialize(json) as Dictionary<string, object>;
                    if (d != null)
                    {
                        AppSettings s = new AppSettings();
                        s.DarkTheme = GetBool(d, "DarkTheme", true);
                        s.DimWhenIdle = GetBool(d, "DimWhenIdle", true);
                        s.VerticalOffset = GetDouble(d, "VerticalOffset", 78.0);
                        s.IsPinned = GetBool(d, "IsPinned", false);

                        s.JiraEnabled = GetBool(d, "JiraEnabled", false);
                        s.JiraMode = GetString(d, "JiraMode", "cloud");
                        s.JiraBaseUrl = GetString(d, "JiraBaseUrl", "");
                        s.JiraEmail = GetString(d, "JiraEmail", "");
                        s.JiraTokenProtected = GetString(d, "JiraTokenProtected", "");
                        s.JiraProjectKey = GetString(d, "JiraProjectKey", "");
                        s.JiraIssueType = GetString(d, "JiraIssueType", "Task");
                        s.JiraSyncMinutes = (int)Math.Max(1, Math.Round(GetDouble(d, "JiraSyncMinutes", 3)));
                        s.CollapsedSections = GetString(d, "CollapsedSections", "In Progress,In Review,Done");
                        s.JiraPopupAlerts = GetBool(d, "JiraPopupAlerts", true);
                        return s;
                    }
                }
            }
            catch { }

            AppSettings defaults = new AppSettings();
            SaveSettings(defaults);
            return defaults;
        }

        public void SaveSettings(AppSettings s)
        {
            try
            {
                EnsureDirectory();
                if (s == null) s = new AppSettings();
                StringBuilder sb = new StringBuilder();
                sb.Append("{");
                sb.Append("\"DarkTheme\":").Append(s.DarkTheme ? "true" : "false").Append(",");
                sb.Append("\"DimWhenIdle\":").Append(s.DimWhenIdle ? "true" : "false").Append(",");
                sb.Append("\"VerticalOffset\":").Append(s.VerticalOffset.ToString("0.##", CultureInfo.InvariantCulture)).Append(",");
                sb.Append("\"IsPinned\":").Append(s.IsPinned ? "true" : "false").Append(",");
                sb.Append("\"JiraEnabled\":").Append(s.JiraEnabled ? "true" : "false").Append(",");
                sb.Append("\"JiraMode\":").Append(MiniJson.Quote(s.JiraMode)).Append(",");
                sb.Append("\"JiraBaseUrl\":").Append(MiniJson.Quote(s.JiraBaseUrl)).Append(",");
                sb.Append("\"JiraEmail\":").Append(MiniJson.Quote(s.JiraEmail)).Append(",");
                sb.Append("\"JiraTokenProtected\":").Append(MiniJson.Quote(s.JiraTokenProtected)).Append(",");
                sb.Append("\"JiraProjectKey\":").Append(MiniJson.Quote(s.JiraProjectKey)).Append(",");
                sb.Append("\"JiraIssueType\":").Append(MiniJson.Quote(s.JiraIssueType)).Append(",");
                sb.Append("\"JiraSyncMinutes\":").Append(s.JiraSyncMinutes).Append(",");
                sb.Append("\"CollapsedSections\":").Append(MiniJson.Quote(s.CollapsedSections)).Append(",");
                sb.Append("\"JiraPopupAlerts\":").Append(s.JiraPopupAlerts ? "true" : "false");
                sb.Append("}");
                File.WriteAllText(_settingsPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public List<JiraNotification> LoadNotifications()
        {
            List<JiraNotification> result = new List<JiraNotification>();
            try
            {
                if (!File.Exists(_notificationsPath)) return result;
                string json = File.ReadAllText(_notificationsPath, Encoding.UTF8);
                Dictionary<string, object> root = MiniJson.Deserialize(json) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("Notifications")) return result;
                List<object> list = root["Notifications"] as List<object>;
                if (list == null) return result;

                foreach (object obj in list)
                {
                    Dictionary<string, object> d = obj as Dictionary<string, object>;
                    if (d == null) continue;
                    JiraNotification n = new JiraNotification();
                    n.Id = GetString(d, "Id", n.Id);
                    n.Type = GetString(d, "Type", "status");
                    n.JiraKey = GetString(d, "JiraKey", "");
                    n.JiraUrl = GetString(d, "JiraUrl", "");
                    n.Title = GetString(d, "Title", "");
                    n.Message = GetString(d, "Message", "");
                    n.Timestamp = GetString(d, "Timestamp", n.Timestamp);
                    n.IsRead = GetBool(d, "IsRead", false);
                    result.Add(n);
                }
            }
            catch { }
            return result;
        }

        public void SaveNotifications(List<JiraNotification> items)
        {
            try
            {
                EnsureDirectory();
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"Notifications\":[");
                if (items != null)
                {
                    int limit = Math.Min(items.Count, 50);
                    for (int i = 0; i < limit; i++)
                    {
                        if (i > 0) sb.Append(",");
                        JiraNotification n = items[i];
                        sb.Append("{");
                        sb.Append("\"Id\":").Append(MiniJson.Quote(n.Id)).Append(",");
                        sb.Append("\"Type\":").Append(MiniJson.Quote(n.Type)).Append(",");
                        sb.Append("\"JiraKey\":").Append(MiniJson.Quote(n.JiraKey)).Append(",");
                        sb.Append("\"JiraUrl\":").Append(MiniJson.Quote(n.JiraUrl)).Append(",");
                        sb.Append("\"Title\":").Append(MiniJson.Quote(n.Title)).Append(",");
                        sb.Append("\"Message\":").Append(MiniJson.Quote(n.Message)).Append(",");
                        sb.Append("\"Timestamp\":").Append(MiniJson.Quote(n.Timestamp)).Append(",");
                        sb.Append("\"IsRead\":").Append(n.IsRead ? "true" : "false");
                        sb.Append("}");
                    }
                }
                sb.Append("]}");
                File.WriteAllText(_notificationsPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static string GetString(Dictionary<string, object> d, string key, string fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString();
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v is bool) return (bool)v;
            return fallback;
        }

        private static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                double num;
                if (double.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out num))
                    return num;
            }
            return fallback;
        }

        private List<TaskItem> CreateStarterTasks()
        {
            return new List<TaskItem>
            {
                new TaskItem
                {
                    Title = "Haftalık sprint toplantısı notlarını toparla",
                    Notes = "Öncelikli maddeleri ekip kanalına paylaş, aksiyon sahiplerini işaretle.",
                    Priority = "high",
                    DayTag = "Pzt",
                    IsCompleted = false
                },
                new TaskItem
                {
                    Title = "TaskDock taslağını incele ve Jira bağlantısını ekle",
                    Notes = "Ayarlar > Jira Bağlantısı bölümünden Jira Cloud veya Server bilgilerini girerek tasklarını senkronize edebilirsin.",
                    Priority = "medium",
                    DayTag = "Genel",
                    IsCompleted = false
                }
            };
        }
    }

    public static class MiniJson
    {
        public static string Quote(string s)
        {
            if (s == null) return "\"\"";
            StringBuilder sb = new StringBuilder(s.Length + 4);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.AppendFormat("\\u{0:X4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static object Deserialize(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int idx = 0;
            return ParseValue(json, ref idx);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && s.Length - i >= 4 && s.Substring(i, 4) == "true") { i += 4; return true; }
            if (c == 'f' && s.Length - i >= 5 && s.Substring(i, 5) == "false") { i += 5; return false; }
            if (c == 'n' && s.Length - i >= 4 && s.Substring(i, 4) == "null") { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        private static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>();
            i++; // '{'
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; break; }
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                object val = ParseValue(s, ref i);
                if (key != null) dict[key] = val;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
            }
            return dict;
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            List<object> list = new List<object>();
            i++; // '['
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; break; }
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
            }
            return list;
        }

        private static string ParseString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= s.Length)
                            {
                                int code;
                                if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                }
                                i += 4;
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static double ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E'))
                i++;
            double val;
            double.TryParse(s.Substring(start, i - start), NumberStyles.Any, CultureInfo.InvariantCulture, out val);
            return val;
        }
    }
}
