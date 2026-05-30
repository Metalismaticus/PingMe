using Vintagestory.API.Client;
using Vintagestory.API.Common;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PingMe
{
    public class PingmeConfig
    {
        public HashSet<string> Nicknames { get; set; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Options
        public bool SoundEnabled { get; set; } = true;
        public bool SystemNotifications { get; set; } = true;   // show all system chats
        public bool ItemNotifications { get; set; } = true;    // show item pickup notifications
        public float ToastStaySeconds { get; set; } = 3.8f;     // toast duration

        // System notifications pass-through prefixes (always allowed even if SystemNotifications==false)
        public List<string> SystemPassPrefixes { get; set; } =
            new List<string>();

        // System notifications block prefixes (always suppressed, even if SystemNotifications==true)
        public List<string> SystemBlockPrefixes { get; set; } =
            new List<string>();

        // Player names whose chat messages must NEVER trigger a mention ping,
        // even if those messages contain one of your tracked nicknames.
        public HashSet<string> IgnoredAuthors { get; set; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Validate config on load
        public void Validate()
        {
            ToastStaySeconds = Math.Max(0.5f, Math.Min(30f, ToastStaySeconds));
            if (SystemPassPrefixes == null)
                SystemPassPrefixes = new List<string>();
            if (SystemBlockPrefixes == null)
                SystemBlockPrefixes = new List<string>();
            if (Nicknames == null)
                Nicknames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (IgnoredAuthors == null)
                IgnoredAuthors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class PingmeService
    {
        readonly ICoreClientAPI capi;
        readonly ToastManager toasts;
        readonly PingmeConfig config;

        // Callback supplied by the mod system to open the settings dialog.
        public Action? OpenSettings { get; set; }

        public PingmeService(ICoreClientAPI capi, ToastManager toasts, PingmeConfig config)
        {
            this.capi = capi;
            this.toasts = toasts;
            this.config = config;
        }

        public void SaveConfig() => capi.StoreModConfig(config, "pingme.json");

        public void OnSendChatMessage(int groupId, ref string message, ref EnumHandling handled)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            if (!message.StartsWith(".pingme", StringComparison.OrdinalIgnoreCase)) return;

            handled = EnumHandling.Handled;

            var parts = message.Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
            {
                capi.ShowChatMessage("[pingme] Commands:");
                capi.ShowChatMessage(".pingme open            — open the settings window");
                capi.ShowChatMessage(".pingme add <nick>      — add a nickname");
                capi.ShowChatMessage(".pingme show            — show the nickname list");
                capi.ShowChatMessage(".pingme delete <nick>   — delete a nickname");
                capi.ShowChatMessage(".pingme sound           — toggle sound on/off");
                capi.ShowChatMessage(".pingme system          — toggle all system notifications on/off");
                capi.ShowChatMessage(".pingme items           — toggle item pickup notifications on/off");
                capi.ShowChatMessage(".pingme time <sec>      — toast duration");
                capi.ShowChatMessage(".pingme pass <list|add <p>|del <p>|clear>   — whitelist prefixes (shown even if system off)");
                capi.ShowChatMessage(".pingme block <list|add <p>|del <p>|clear>  — blacklist prefixes (always suppressed)");
                capi.ShowChatMessage(".pingme ignore <list|add <name>|del <name>|clear>  — chat from these players never pings");
                return;
            }

            var cmd = parts[1].ToLowerInvariant();
            switch (cmd)
            {
                case "open":
                case "gui":
                case "settings":
                    if (OpenSettings != null) OpenSettings();
                    else capi.ShowChatMessage("[pingme] Settings dialog is not available.");
                    break;

                case "add":
                {
                    if (parts.Length < 3) { capi.ShowChatMessage("[pingme] Provide a nickname: .pingme add <nick>"); return; }
                    var toAdd = parts[2].Trim();
                    if (string.IsNullOrWhiteSpace(toAdd)) { capi.ShowChatMessage("[pingme] Nickname cannot be empty or whitespace."); return; }
                    if (config.Nicknames.Add(toAdd))
                    {
                        capi.StoreModConfig(config, "pingme.json");
                        capi.ShowChatMessage($"[pingme] Added: {toAdd}");
                    }
                    else capi.ShowChatMessage($"[pingme] Already exists: {toAdd}");
                    break;
                }

                case "show":
                    capi.ShowChatMessage(
                        config.Nicknames.Count == 0
                        ? "[pingme] List is empty."
                        : "[pingme] " + string.Join(", ", config.Nicknames.OrderBy(s => s))
                    );
                    break;

                case "delete":
                case "del":
                case "remove":
                {
                    if (parts.Length < 3) { capi.ShowChatMessage("[pingme] Provide a nickname: .pingme delete <nick>"); return; }
                    var toDel = parts[2].Trim();
                    if (config.Nicknames.Remove(toDel))
                    {
                        capi.StoreModConfig(config, "pingme.json");
                        capi.ShowChatMessage($"[pingme] Removed: {toDel}");
                    }
                    else capi.ShowChatMessage($"[pingme] Not found: {toDel}");
                    break;
                }

                case "sound":
                    config.SoundEnabled = !config.SoundEnabled;
                    capi.StoreModConfig(config, "pingme.json");
                    capi.ShowChatMessage($"[pingme] Sound: {(config.SoundEnabled ? "on" : "off")}");
                    break;

                case "system":
                    config.SystemNotifications = !config.SystemNotifications;
                    capi.StoreModConfig(config, "pingme.json");
                    capi.ShowChatMessage($"[pingme] System: {(config.SystemNotifications ? "on (all)" : "off (except prefix-based)")}");
                    break;

                case "items":
                case "item":
                    config.ItemNotifications = !config.ItemNotifications;
                    capi.StoreModConfig(config, "pingme.json");
                    capi.ShowChatMessage($"[pingme] Item notifications: {(config.ItemNotifications ? "on" : "off")}");
                    break;

                case "time":
                {
                    if (parts.Length < 3)
                    {
                        capi.ShowChatMessage($"[pingme] Current: {config.ToastStaySeconds:0.##} sec. Example: .pingme time 5");
                        return;
                    }
                    var raw = parts[2].Trim().Replace(',', '.');
                    if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float secs))
                    {
                        secs = Math.Max(0.5f, Math.Min(30f, secs));
                        config.ToastStaySeconds = secs;
                        capi.StoreModConfig(config, "pingme.json");
                        capi.ShowChatMessage($"[pingme] Duration: {secs:0.##} sec");
                    }
                    else
                    {
                        capi.ShowChatMessage("[pingme] Invalid number. Example: .pingme time 4.5");
                    }
                    break;
                }

                case "pass":
                case "sysprefix": // legacy alias
                case "sp":
                    HandlePrefixCommand(parts, config.SystemPassPrefixes, "pass");
                    break;

                case "block":
                    HandlePrefixCommand(parts, config.SystemBlockPrefixes, "block");
                    break;

                case "ignore":
                case "mute":
                    HandleIgnoreCommand(parts);
                    break;

                default:
                    capi.ShowChatMessage("[pingme] Unknown command. Use: open | add | show | delete | sound | system | items | time | pass | block | ignore");
                    break;
            }
        }

        void HandleIgnoreCommand(string[] parts)
        {
            if (parts.Length < 3)
            {
                capi.ShowChatMessage("[pingme] Usage: .pingme ignore <list|add <name>|del <name>|clear>");
                return;
            }
            var subparts = parts[2].Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            var sub = subparts[0].ToLowerInvariant();
            switch (sub)
            {
                case "list":
                    capi.ShowChatMessage(config.IgnoredAuthors.Count == 0
                        ? "[pingme] ignore: (empty)"
                        : "[pingme] ignore: " + string.Join(", ", config.IgnoredAuthors.OrderBy(s => s)));
                    break;

                case "add":
                    if (subparts.Length < 2) { capi.ShowChatMessage("[pingme] .pingme ignore add <name>"); break; }
                    var name = subparts[1].Trim();
                    if (string.IsNullOrEmpty(name)) { capi.ShowChatMessage("[pingme] Empty name."); break; }
                    if (config.IgnoredAuthors.Add(name))
                    {
                        SaveConfig();
                        capi.ShowChatMessage($"[pingme] ignore: added \"{name}\"");
                    }
                    else capi.ShowChatMessage($"[pingme] Already ignored: {name}");
                    break;

                case "del":
                case "remove":
                    if (subparts.Length < 2) { capi.ShowChatMessage("[pingme] .pingme ignore del <name>"); break; }
                    var rn = subparts[1].Trim();
                    if (config.IgnoredAuthors.Remove(rn))
                    {
                        SaveConfig();
                        capi.ShowChatMessage($"[pingme] ignore: removed \"{rn}\"");
                    }
                    else capi.ShowChatMessage($"[pingme] Not in ignore list: {rn}");
                    break;

                case "clear":
                    config.IgnoredAuthors.Clear();
                    SaveConfig();
                    capi.ShowChatMessage("[pingme] ignore: cleared");
                    break;

                default:
                    capi.ShowChatMessage("[pingme] Unknown. Use: list | add | del | clear");
                    break;
            }
        }

        void HandlePrefixCommand(string[] parts, List<string> target, string label)
        {
            if (parts.Length < 3)
            {
                capi.ShowChatMessage($"[pingme] Usage: .pingme {label} <list|add <p>|del <p>|clear>");
                return;
            }
            var subparts = parts[2].Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            var sub = subparts[0].ToLowerInvariant();
            switch (sub)
            {
                case "list":
                    capi.ShowChatMessage(target.Count == 0
                        ? $"[pingme] {label}: (empty)"
                        : $"[pingme] {label}: " + string.Join(", ", target));
                    break;

                case "add":
                    if (subparts.Length < 2) { capi.ShowChatMessage($"[pingme] .pingme {label} add <prefix>"); break; }
                    var pfx = subparts[1].Trim();
                    if (string.IsNullOrEmpty(pfx)) { capi.ShowChatMessage("[pingme] Empty prefix."); break; }
                    if (!target.Any(x => x.Equals(pfx, StringComparison.OrdinalIgnoreCase)))
                    {
                        target.Add(pfx);
                        SaveConfig();
                        capi.ShowChatMessage($"[pingme] {label}: added \"{pfx}\"");
                    }
                    else capi.ShowChatMessage($"[pingme] Already exists: {pfx}");
                    break;

                case "del":
                case "remove":
                    if (subparts.Length < 2) { capi.ShowChatMessage($"[pingme] .pingme {label} del <prefix>"); break; }
                    var del = subparts[1].Trim();
                    int removed = target.RemoveAll(x => x.Equals(del, StringComparison.OrdinalIgnoreCase));
                    if (removed > 0)
                    {
                        SaveConfig();
                        capi.ShowChatMessage($"[pingme] {label}: removed \"{del}\"");
                    }
                    else capi.ShowChatMessage($"[pingme] Not found: {del}");
                    break;

                case "clear":
                    target.Clear();
                    SaveConfig();
                    capi.ShowChatMessage($"[pingme] {label}: cleared");
                    break;

                default:
                    capi.ShowChatMessage("[pingme] Unknown. Use: list | add | del | clear");
                    break;
            }
        }

        public void OnChatMessage(int groupId, string message, EnumChatType chattype, string data)
        {
            try
            {
                if (string.IsNullOrEmpty(message)) return;

                string clean = StripTags(message);
                clean = OneLine(clean);
                clean = Trunc100(clean);

                // Route by chat type.
                //   Notification               → system message (block/pass/master toggle)
                //   OthersMessage/OwnMessage   → chat → nickname match
                //   Everything else (CommandSuccess/CommandError/AllGroups/GroupInvite/
                //                    JoinLeave/Macro)
                //     → only show if user explicitly whitelisted it via a pass prefix.
                //     This stops e.g. "Player X has left" from triggering a ping just
                //     because "Player X" happens to be in the nickname list.
                if (chattype == EnumChatType.Notification)
                {
                    if (StartsWithAny(clean, config.SystemBlockPrefixes)) return;

                    bool passByPrefix = StartsWithAny(clean, config.SystemPassPrefixes);
                    if (!config.SystemNotifications && !passByPrefix) return;

                    toasts.Enqueue(GroupTitle(groupId), clean);
                    return;
                }

                if (chattype != EnumChatType.OthersMessage && chattype != EnumChatType.OwnMessage)
                {
                    // Non-chat, non-Notification types: only emit on explicit whitelist.
                    if (StartsWithAny(clean, config.SystemBlockPrefixes)) return;
                    if (StartsWithAny(clean, config.SystemPassPrefixes))
                        toasts.Enqueue(GroupTitle(groupId), clean);
                    return;
                }

                // Chat-style message — match nicknames.
                if (!ContainsAnyNicknameWordBounded(clean)) return;

                ParseAuthorAndBody(clean, out string author, out string body);

                var myName = capi?.World?.Player?.PlayerName;
                if (!string.IsNullOrEmpty(author) && !string.IsNullOrEmpty(myName) &&
                    author.Equals(myName, StringComparison.OrdinalIgnoreCase)) return;

                if (!string.IsNullOrEmpty(author) && config.IgnoredAuthors.Contains(author)) return;

                if (!string.IsNullOrEmpty(author)) author += ":";

                var chatTitle = GroupTitle(groupId);
                toasts.EnqueueChat(chatTitle, author, Trunc100(OneLine(body)));
            }
            catch (Exception ex)
            {
                try { capi?.Logger?.Error($"[PingMe] OnChatMessage error: {ex}"); } catch { }
            }
        }

        static string StripTags(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return Regex.Replace(text, @"</?\w+[^>]*>", "", RegexOptions.CultureInvariant);
        }

        static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = s.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Replace("\t", " ");
            return Regex.Replace(s, @"\s{2,}", " ");
        }

        static string Trunc100(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            const int max = 100;
            if (s.Length <= max) return s;
            return s.Substring(0, max - 1) + "…";
        }

        static bool StartsWithAny(string s, List<string> prefixes)
        {
            if (string.IsNullOrEmpty(s) || prefixes == null || prefixes.Count == 0) return false;
            foreach (var p in prefixes)
            {
                if (!string.IsNullOrEmpty(p) && s.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Cache compiled regex per nickname to avoid recompilation on every message
        readonly Dictionary<string, Regex> nicknameRegexCache = new Dictionary<string, Regex>(StringComparer.OrdinalIgnoreCase);

        bool ContainsAnyNicknameWordBounded(string message)
        {
            if (config.Nicknames == null || config.Nicknames.Count == 0) return false;

            // Rebuild cache if nicknames changed
            if (nicknameRegexCache.Count != config.Nicknames.Count
                || !config.Nicknames.All(n => nicknameRegexCache.ContainsKey(n)))
            {
                RebuildNicknameCache();
            }

            foreach (var kvp in nicknameRegexCache)
            {
                if (kvp.Value.IsMatch(message)) return true;
            }
            return false;
        }

        void RebuildNicknameCache()
        {
            nicknameRegexCache.Clear();
            foreach (var nick in config.Nicknames)
            {
                if (string.IsNullOrWhiteSpace(nick)) continue;
                var pattern = $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(nick)}(?![\p{{L}}\p{{N}}_])";
                nicknameRegexCache[nick] = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            }
        }

        static void ParseAuthorAndBody(string message, out string author, out string body)
        {
            author = string.Empty;
            body = message ?? string.Empty;

            var m1 = Regex.Match(body, @"^\s*<([^>]+)>\s*(.*)$");
            if (m1.Success) { author = m1.Groups[1].Value.Trim(); body = m1.Groups[2].Value; return; }

            var m2 = Regex.Match(body, @"^\s*([^:]{1,64}):\s*(.*)$");
            if (m2.Success) { author = m2.Groups[1].Value.Trim(); body = m2.Groups[2].Value; }
        }

        string GroupTitle(int groupId)
        {
            try
            {
                var player = capi?.World?.Player;
                if (player != null)
                {
                    var membership = player.GetGroup(groupId);
                    if (membership != null && !string.IsNullOrWhiteSpace(membership.GroupName))
                    {
                        return membership.GroupName;
                    }
                }
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Error while getting group title {groupId}: {ex}");
            }

            if (groupId == 0) return "General chat";
            return $"Group {groupId}";
        }
    }
}