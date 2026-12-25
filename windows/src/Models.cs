using System;
using System.Collections.Generic;
using System.Drawing;

namespace TaskDock
{
    public class TaskItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Notes { get; set; }
        public bool IsCompleted { get; set; }
        public string Priority { get; set; } // "low", "medium", "high"
        public string DayTag { get; set; }   // "Genel", "Pzt", "Sal", "Çar", "Per", "Cum"
        public string CreatedAt { get; set; }

        // Jira fields (empty for local tasks)
        public string JiraKey { get; set; }
        public string JiraStatus { get; set; }
        public string JiraUrl { get; set; }
        public int JiraCommentCount { get; set; }
        public string JiraLastCommentId { get; set; }
        public string JiraLastCommentAuthor { get; set; }
        public string JiraLastCommentPreview { get; set; }

        public bool IsJira
        {
            get { return !string.IsNullOrEmpty(JiraKey); }
        }

        public TaskItem()
        {
            Id = Guid.NewGuid().ToString("N");
            Title = "";
            Notes = "";
            IsCompleted = false;
            Priority = "medium";
            DayTag = "Genel";
            CreatedAt = DateTime.Now.ToString("dd MMM, HH:mm");
            JiraKey = "";
            JiraStatus = "";
            JiraUrl = "";
            JiraCommentCount = -1; // -1 means not yet snapshotted
            JiraLastCommentId = "";
            JiraLastCommentAuthor = "";
            JiraLastCommentPreview = "";
        }
    }

    public class JiraNotification
    {
        public string Id { get; set; }
        public string Type { get; set; } // "comment", "status", "assigned"
        public string JiraKey { get; set; }
        public string JiraUrl { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
        public string Timestamp { get; set; }
        public bool IsRead { get; set; }

        public JiraNotification()
        {
            Id = Guid.NewGuid().ToString("N");
            Type = "status";
            JiraKey = "";
            JiraUrl = "";
            Title = "";
            Message = "";
            Timestamp = DateTime.Now.ToString("dd MMM, HH:mm");
            IsRead = false;
        }
    }

    public class JiraTransition
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string TargetStatusName { get; set; }
        public string TargetCategoryKey { get; set; } // "new", "indeterminate", "done"
    }

    public class JiraCommentItem
    {
        public string Id { get; set; }
        public string Author { get; set; }
        public string Body { get; set; }
        public string Created { get; set; }
    }

    public class AppSettings
    {
        public bool DarkTheme { get; set; }
        public bool DimWhenIdle { get; set; }
        public double VerticalOffset { get; set; }
        public bool IsPinned { get; set; }

        // Jira integration settings
        public bool JiraEnabled { get; set; }
        public string JiraMode { get; set; } // "cloud" or "server"
        public string JiraBaseUrl { get; set; }
        public string JiraEmail { get; set; }
        public string JiraTokenProtected { get; set; } // Windows DPAPI Base64
        public string JiraProjectKey { get; set; }
        public string JiraIssueType { get; set; }
        public int JiraSyncMinutes { get; set; }
        public string CollapsedSections { get; set; } // comma-separated collapsed section names
        public bool JiraPopupAlerts { get; set; }

        public AppSettings()
        {
            DarkTheme = true;
            DimWhenIdle = true;
            VerticalOffset = 78.0;
            IsPinned = false;

            JiraEnabled = false;
            JiraMode = "cloud";
            JiraBaseUrl = "";
            JiraEmail = "";
            JiraTokenProtected = "";
            JiraProjectKey = "";
            JiraIssueType = "Task";
            JiraSyncMinutes = 3;
            CollapsedSections = "In Progress,In Review,Done";
            JiraPopupAlerts = true;
        }

        public bool HasJiraCredentials()
        {
            return JiraEnabled
                && !string.IsNullOrWhiteSpace(JiraBaseUrl)
                && !string.IsNullOrWhiteSpace(JiraTokenProtected);
        }
    }

    public class ThemePalette
    {
        public bool IsDark { get; set; }
        public Color PanelBg { get; set; }
        public Color PanelBorder { get; set; }
        public Color CardBg { get; set; }
        public Color CardHoverBg { get; set; }
        public Color CardExpandedBg { get; set; }
        public Color CardBorder { get; set; }
        public Color InputBg { get; set; }
        public Color InputBorder { get; set; }
        public Color TextPrimary { get; set; }
        public Color TextSecondary { get; set; }
        public Color TextMuted { get; set; }
        public Color Accent { get; set; }
        public Color AccentSoft { get; set; }
        public Color AccentBorder { get; set; }
        public Color AccentText { get; set; }
        public Color JiraBlue { get; set; }
        public Color JiraSoft { get; set; }
        public Color Success { get; set; }
        public Color Warning { get; set; }
        public Color Danger { get; set; }
        public Color DangerSoft { get; set; }
        public Color Divider { get; set; }
        public Color PillBg { get; set; }
        public Color OrbBg { get; set; }
        public Color OrbBorder { get; set; }
        public Color ScrollThumb { get; set; }

        public static ThemePalette Create(bool isDark)
        {
            if (isDark)
            {
                return new ThemePalette
                {
                    IsDark = true,
                    PanelBg = Color.FromArgb(255, 20, 23, 32),
                    PanelBorder = Color.FromArgb(255, 48, 55, 74),
                    CardBg = Color.FromArgb(255, 28, 32, 45),
                    CardHoverBg = Color.FromArgb(255, 35, 40, 56),
                    CardExpandedBg = Color.FromArgb(255, 32, 37, 52),
                    CardBorder = Color.FromArgb(255, 43, 49, 67),
                    InputBg = Color.FromArgb(255, 22, 25, 36),
                    InputBorder = Color.FromArgb(255, 55, 63, 84),
                    TextPrimary = Color.FromArgb(255, 243, 244, 246),
                    TextSecondary = Color.FromArgb(255, 184, 193, 209),
                    TextMuted = Color.FromArgb(255, 126, 137, 158),
                    Accent = Color.FromArgb(255, 99, 102, 241),
                    AccentSoft = Color.FromArgb(255, 37, 41, 74),
                    AccentBorder = Color.FromArgb(255, 92, 98, 205),
                    AccentText = Color.FromArgb(255, 165, 180, 252),
                    JiraBlue = Color.FromArgb(255, 56, 139, 253),
                    JiraSoft = Color.FromArgb(255, 25, 46, 78),
                    Success = Color.FromArgb(255, 16, 185, 129),
                    Warning = Color.FromArgb(255, 245, 158, 11),
                    Danger = Color.FromArgb(255, 239, 68, 68),
                    DangerSoft = Color.FromArgb(255, 56, 30, 38),
                    Divider = Color.FromArgb(255, 40, 46, 63),
                    PillBg = Color.FromArgb(255, 38, 44, 62),
                    OrbBg = Color.FromArgb(244, 22, 26, 38),
                    OrbBorder = Color.FromArgb(185, 129, 140, 248),
                    ScrollThumb = Color.FromArgb(255, 68, 76, 98)
                };
            }

            return new ThemePalette
            {
                IsDark = false,
                PanelBg = Color.FromArgb(255, 248, 250, 252),
                PanelBorder = Color.FromArgb(255, 203, 213, 225),
                CardBg = Color.FromArgb(255, 255, 255, 255),
                CardHoverBg = Color.FromArgb(255, 241, 245, 249),
                CardExpandedBg = Color.FromArgb(255, 255, 255, 255),
                CardBorder = Color.FromArgb(255, 224, 231, 240),
                InputBg = Color.FromArgb(255, 241, 245, 249),
                InputBorder = Color.FromArgb(255, 203, 213, 225),
                TextPrimary = Color.FromArgb(255, 15, 23, 42),
                TextSecondary = Color.FromArgb(255, 71, 85, 105),
                TextMuted = Color.FromArgb(255, 100, 116, 139),
                Accent = Color.FromArgb(255, 79, 70, 229),
                AccentSoft = Color.FromArgb(255, 235, 237, 255),
                AccentBorder = Color.FromArgb(255, 129, 140, 248),
                AccentText = Color.FromArgb(255, 67, 56, 202),
                JiraBlue = Color.FromArgb(255, 12, 102, 228),
                JiraSoft = Color.FromArgb(255, 233, 242, 255),
                Success = Color.FromArgb(255, 5, 150, 105),
                Warning = Color.FromArgb(255, 217, 119, 6),
                Danger = Color.FromArgb(255, 220, 38, 38),
                DangerSoft = Color.FromArgb(255, 254, 235, 235),
                Divider = Color.FromArgb(255, 226, 232, 240),
                PillBg = Color.FromArgb(255, 226, 232, 240),
                OrbBg = Color.FromArgb(248, 255, 255, 255),
                OrbBorder = Color.FromArgb(190, 79, 70, 229),
                ScrollThumb = Color.FromArgb(255, 180, 192, 208)
            };
        }

        public Color GetPriorityColor(string priority)
        {
            if (priority == "high") return Danger;
            if (priority == "low") return Success;
            return Warning;
        }

        public static string GetPriorityLabel(string priority)
        {
            if (priority == "high") return "Yüksek";
            if (priority == "low") return "Düşük";
            return "Orta";
        }
    }
}
