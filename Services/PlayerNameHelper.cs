using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using DalamudTataru;
using DalamudTataru.Models;

namespace DalamudTataru.Services;

/// <summary>
/// 處理玩家角色名稱的辨識、保護與反遮罩替換，防止 AI 或機器翻譯將玩家名稱音譯或翻譯為漢字（例如 Crew -> 克魯威）。
/// 支援本地玩家與周遭／聊天室中的其他玩家角色名稱。
/// </summary>
public static class PlayerNameHelper
{
    public const string PlayerPlaceholder = "⟦PLAYER⟧";
    private const int MaxKnownOtherPlayers = 500;

    // 快取最後已知之玩家全名（防止在過場動畫或傳送讀取時 LocalPlayer 暫時為 null）
    public static string LastKnownPlayerFullName { get; set; } = string.Empty;

    // 快取其他已知玩家角色全名（來自 ObjectTable 與聊天室）
    private static readonly ConcurrentDictionary<string, byte> knownOtherPlayerFullNames = new(StringComparer.OrdinalIgnoreCase);

    public sealed class MaskContext
    {
        public string? FixedSpeaker { get; set; }
        public Dictionary<string, string> Placeholders { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 建議於遊戲主執行緒呼叫，從 ObjectTable 刷新本地與周遭玩家角色名稱快取。
    /// </summary>
    public static void RefreshKnownPlayers()
    {
        try
        {
            var objectTable = DalamudTataru.Plugin.ObjectTable;
            if (objectTable == null) return;

            var localPlayer = objectTable.LocalPlayer;
            string localFullName = string.Empty;
            if (localPlayer != null && !string.IsNullOrWhiteSpace(localPlayer.Name.TextValue))
            {
                localFullName = localPlayer.Name.TextValue.Trim();
                LastKnownPlayerFullName = localFullName;
            }

            foreach (var obj in objectTable)
            {
                if (obj is IPlayerCharacter pc)
                {
                    var name = pc.Name.TextValue?.Trim();
                    if (!string.IsNullOrWhiteSpace(name) &&
                        !string.Equals(name, localFullName, StringComparison.OrdinalIgnoreCase))
                    {
                        RegisterPlayerName(name);
                    }
                }
            }
        }
        catch
        {
            // Ignore in unit test, early initialization, or non-main-thread access
        }
    }

    /// <summary>
    /// 註冊已知玩家名稱（例如聊天室發話者或連結中的玩家）。
    /// </summary>
    public static void RegisterPlayerName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var trimmed = name.Trim();
        if (trimmed.Length < 2) return;

        var localFull = LastKnownPlayerFullName;
        if (!string.IsNullOrEmpty(localFull) && string.Equals(trimmed, localFull, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (knownOtherPlayerFullNames.Count >= MaxKnownOtherPlayers && !knownOtherPlayerFullNames.ContainsKey(trimmed))
        {
            knownOtherPlayerFullNames.Clear();
        }

        knownOtherPlayerFullNames.TryAdd(trimmed, 0);
    }

    /// <summary>
    /// 取得當前玩家全名（First Last）
    /// </summary>
    public static string GetPlayerFullName(Configuration? config = null)
    {
        try
        {
            var localPlayer = DalamudTataru.Plugin.ObjectTable?.LocalPlayer;
            if (localPlayer != null && !string.IsNullOrWhiteSpace(localPlayer.Name.TextValue))
            {
                LastKnownPlayerFullName = localPlayer.Name.TextValue.Trim();
                return LastKnownPlayerFullName;
            }
        }
        catch
        {
            // Ignore in unit test or early initialization
        }

        if (!string.IsNullOrWhiteSpace(LastKnownPlayerFullName))
        {
            return LastKnownPlayerFullName;
        }

        if (config != null && !string.IsNullOrWhiteSpace(config.ManualPlayerCharacterName))
        {
            return config.ManualPlayerCharacterName.Trim();
        }

        return string.Empty;
    }

    /// <summary>
    /// 取得玩家的名字 (First Name)
    /// </summary>
    public static string GetPlayerFirstName(Configuration? config = null)
    {
        var fullName = GetPlayerFullName(config);
        if (string.IsNullOrWhiteSpace(fullName)) return string.Empty;

        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 ? parts[0] : fullName;
    }

    /// <summary>
    /// 取得玩家的姓氏 (Last Name)
    /// </summary>
    public static string GetPlayerLastName(Configuration? config = null)
    {
        var fullName = GetPlayerFullName(config);
        if (string.IsNullOrWhiteSpace(fullName)) return string.Empty;

        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 1 ? parts[1] : string.Empty;
    }

    /// <summary>
    /// 取得最終欲顯示在翻譯台詞中的玩家稱呼（若有自訂名稱則優先採用，否則採用角色名）
    /// </summary>
    public static string GetTargetDisplayName(Configuration config)
    {
        if (!string.IsNullOrWhiteSpace(config.CustomPlayerNameReplacement))
        {
            return config.CustomPlayerNameReplacement.Trim();
        }

        var firstName = GetPlayerFirstName(config);
        if (!string.IsNullOrWhiteSpace(firstName))
        {
            return firstName;
        }

        return string.Empty;
    }

    /// <summary>
    /// 在向 AI 或翻譯 API 發送前，將台詞中的玩家名稱替換為特殊佔位符，防止被音譯或翻譯。
    /// </summary>
    public static (string maskedSpeaker, string maskedText) Mask(string speaker, string text, Configuration config)
    {
        var (maskedSpeaker, maskedText, _) = MaskWithContext(speaker, text, config);
        return (maskedSpeaker, maskedText);
    }

    /// <summary>
    /// 在向 AI 或翻譯 API 發送前，將台詞中的本地玩家與其他玩家名稱替換為佔位符並記錄還原上下文。
    /// </summary>
    public static (string maskedSpeaker, string maskedText, MaskContext context) MaskWithContext(string speaker, string text, Configuration config)
    {
        var context = new MaskContext();
        if (!config.ProtectPlayerName)
        {
            return (speaker, text, context);
        }

        var fullName = GetPlayerFullName(config);
        var firstName = GetPlayerFirstName(config);
        var lastName = GetPlayerLastName(config);
        bool hasCustomReplacement = !string.IsNullOrWhiteSpace(config.CustomPlayerNameReplacement);

        string maskedSpeaker = speaker;
        string maskedText = text;
        int placeholderIndex = 0;

        string NextToken(string originalValue)
        {
            var key = $"P{placeholderIndex++}";
            context.Placeholders[key] = originalValue;
            return $"⟦{key}⟧";
        }

        // 1. 若說話者本身就是本地玩家
        if (!string.IsNullOrWhiteSpace(fullName) && string.Equals(speaker.Trim(), fullName, StringComparison.OrdinalIgnoreCase))
        {
            maskedSpeaker = PlayerPlaceholder;
            context.FixedSpeaker = hasCustomReplacement ? config.CustomPlayerNameReplacement.Trim() : speaker;
        }
        else if (!string.IsNullOrWhiteSpace(firstName) && firstName.Length >= 2 && string.Equals(speaker.Trim(), firstName, StringComparison.OrdinalIgnoreCase))
        {
            maskedSpeaker = PlayerPlaceholder;
            context.FixedSpeaker = hasCustomReplacement ? config.CustomPlayerNameReplacement.Trim() : speaker;
        }
        else if (!string.IsNullOrWhiteSpace(lastName) && lastName.Length >= 3 && string.Equals(speaker.Trim(), lastName, StringComparison.OrdinalIgnoreCase))
        {
            maskedSpeaker = PlayerPlaceholder;
            context.FixedSpeaker = hasCustomReplacement ? config.CustomPlayerNameReplacement.Trim() : speaker;
        }

        // 2. 遮罩台詞文字中的本地玩家全名 (例如 "Crew Azure")
        if (!string.IsNullOrWhiteSpace(fullName) && fullName.Length >= 3 && maskedText.Contains(fullName, StringComparison.OrdinalIgnoreCase))
        {
            var pattern = $@"(?<![a-zA-Z0-9]){Regex.Escape(fullName)}(?![a-zA-Z0-9])";
            maskedText = Regex.Replace(maskedText, pattern, m =>
                hasCustomReplacement ? PlayerPlaceholder : NextToken(m.Value), RegexOptions.IgnoreCase);
        }

        // 3. 遮罩台詞文字中的本地玩家名 (例如 "Crew")
        if (!string.IsNullOrWhiteSpace(firstName) && firstName.Length >= 2 && maskedText.Contains(firstName, StringComparison.OrdinalIgnoreCase))
        {
            var pattern = $@"(?<![a-zA-Z0-9]){Regex.Escape(firstName)}(?![a-zA-Z0-9])";
            maskedText = Regex.Replace(maskedText, pattern, m =>
                hasCustomReplacement ? PlayerPlaceholder : NextToken(m.Value), RegexOptions.IgnoreCase);
        }

        // 4. 遮罩台詞文字中的本地玩家姓氏 (例如 "Azure")（僅當姓氏長度 >= 4 且不是名字時）
        if (!string.IsNullOrWhiteSpace(lastName) && lastName.Length >= 4 && !string.Equals(lastName, firstName, StringComparison.OrdinalIgnoreCase) && maskedText.Contains(lastName, StringComparison.OrdinalIgnoreCase))
        {
            var pattern = $@"(?<![a-zA-Z0-9]){Regex.Escape(lastName)}(?![a-zA-Z0-9])";
            maskedText = Regex.Replace(maskedText, pattern, m =>
                hasCustomReplacement ? PlayerPlaceholder : NextToken(m.Value), RegexOptions.IgnoreCase);
        }

        // 5. 保護其他已知玩家角色名稱（周遭玩家 / 隊友 / 聊天室玩家）
        if (!knownOtherPlayerFullNames.IsEmpty)
        {
            var otherPlayers = knownOtherPlayerFullNames.Keys
                .OrderByDescending(n => n.Length)
                .ToList();

            foreach (var otherFull in otherPlayers)
            {
                if (string.IsNullOrWhiteSpace(otherFull) || otherFull.Length < 2) continue;

                var parts = otherFull.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var otherFirst = parts.Length > 0 ? parts[0] : otherFull;
                var otherLast = parts.Length > 1 ? parts[1] : string.Empty;

                // 若說話者為已知其他玩家，保留原名不翻譯
                if (context.FixedSpeaker == null && !string.IsNullOrWhiteSpace(speaker))
                {
                    var trimmedSpeaker = speaker.Trim();
                    if (string.Equals(trimmedSpeaker, otherFull, StringComparison.OrdinalIgnoreCase) ||
                        (otherFirst.Length >= 3 && string.Equals(trimmedSpeaker, otherFirst, StringComparison.OrdinalIgnoreCase)))
                    {
                        context.FixedSpeaker = speaker;
                    }
                }

                // 遮罩其他玩家全名
                if (otherFull.Length >= 3 && maskedText.Contains(otherFull, StringComparison.OrdinalIgnoreCase))
                {
                    var pattern = $@"(?<![a-zA-Z0-9]){Regex.Escape(otherFull)}(?![a-zA-Z0-9])";
                    maskedText = Regex.Replace(maskedText, pattern, m => NextToken(m.Value), RegexOptions.IgnoreCase);
                }

                // 遮罩其他玩家名字（長度 >= 3 才遮罩，避免誤傷常見短字）
                if (otherFirst.Length >= 3 && maskedText.Contains(otherFirst, StringComparison.OrdinalIgnoreCase))
                {
                    var pattern = $@"(?<![a-zA-Z0-9]){Regex.Escape(otherFirst)}(?![a-zA-Z0-9])";
                    maskedText = Regex.Replace(maskedText, pattern, m => NextToken(m.Value), RegexOptions.IgnoreCase);
                }

                // 遮罩其他玩家姓氏（長度 >= 4 才遮罩，避免誤傷常見英文單字）
                if (!string.IsNullOrWhiteSpace(otherLast) && otherLast.Length >= 4 &&
                    !string.Equals(otherLast, otherFirst, StringComparison.OrdinalIgnoreCase) &&
                    maskedText.Contains(otherLast, StringComparison.OrdinalIgnoreCase))
                {
                    var pattern = $@"(?<![a-zA-Z0-9]){Regex.Escape(otherLast)}(?![a-zA-Z0-9])";
                    maskedText = Regex.Replace(maskedText, pattern, m => NextToken(m.Value), RegexOptions.IgnoreCase);
                }
            }
        }

        return (maskedSpeaker, maskedText, context);
    }

    /// <summary>
    /// 在翻譯完成後，將佔位符 ⟦PLAYER⟧ 與 ⟦P0⟧.. 還原為目標玩家稱呼或原始玩家名稱。
    /// </summary>
    public static string Unmask(string text, Configuration config, MaskContext? context = null)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        string result = text;

        // 1. 還原其他玩家 / 精確原名佔位符 ⟦P0⟧, ⟦P1⟧ ...
        if (context != null && context.Placeholders.Count > 0)
        {
            foreach (var kv in context.Placeholders)
            {
                var keyEscaped = Regex.Escape(kv.Key);
                var pPattern = $@"\u27e6\s*{keyEscaped}\s*\u27e7|\[\s*{keyEscaped}\s*\]|\{{\{{\s*{keyEscaped}\s*\}}\}}|<{keyEscaped}>|【\s*{keyEscaped}\s*】";
                result = Regex.Replace(result, pPattern, m => kv.Value, RegexOptions.IgnoreCase);
            }
        }

        // 2. 還原本地玩家佔位符 ⟦PLAYER⟧（同時相容機器翻譯可能將 PLAYER 譯為 玩家/選手 的情況）
        var targetName = GetTargetDisplayName(config);
        if (string.IsNullOrEmpty(targetName))
        {
            targetName = "冒險者";
        }

        var pattern = @"\u27e6\s*(?:PLAYER|玩家|選手|角色)\s*\u27e7|\[\s*(?:PLAYER|玩家)\s*\]|\{\{\s*(?:PLAYER|玩家)\s*\}\}|<\s*(?:PLAYER|玩家)\s*>|【\s*(?:PLAYER|玩家|選手)\s*】";
        result = Regex.Replace(result, pattern, m => targetName, RegexOptions.IgnoreCase);

        return result;
    }
}

