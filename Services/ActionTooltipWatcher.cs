using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Gui;
using Dalamud.Plugin.Services;
using DalamudTataru.Models;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DalamudTataru.Services;

public class ActionTooltipWatcher : IDisposable
{
    private readonly IGameGui gameGui;
    private readonly IDataManager dataManager;
    private readonly IPluginLog log;
    private readonly Configuration config;
    private readonly GeminiTranslator translator;

    private readonly ConcurrentDictionary<string, string> translationCache = new();
    private readonly ConcurrentDictionary<string, bool> pendingTranslations = new();
    private readonly ConcurrentDictionary<string, DateTime> failedCooldowns = new();
    private readonly SemaphoreSlim translationSemaphore = new(2, 2);

    // Lumina skill & status dictionaries
    private readonly Dictionary<uint, string> actionNames = new();
    private readonly Dictionary<uint, string> actionDescriptions = new();
    private readonly Dictionary<uint, string> traitNames = new();
    private readonly Dictionary<uint, string> craftActionNames = new();
    private readonly Dictionary<uint, string> craftActionDescriptions = new();
    private readonly Dictionary<uint, string> generalActionNames = new();
    private readonly Dictionary<uint, string> generalActionDescriptions = new();
    private readonly HashSet<string> knownTerms = new(StringComparer.Ordinal);
    private List<string> longKnownTerms = new();
    private volatile bool luminaLoaded = false;

    public ActionHoverInfo? CurrentHover { get; private set; }
    private string? lastHoverKey = null;
    private DateTime hoverStartTime = DateTime.MinValue;
    private const int HoverDebounceMs = 60;

    private static readonly Regex QuotedJaRegex = new(@"「([^「」]{2,40})」", RegexOptions.Compiled);
    private static readonly Regex UnmaskRegex = new(@"⟦\s*SK\s*(\d+)\s*⟧", RegexOptions.Compiled);

    private static readonly HashSet<string> IgnoredTooltipLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        // Japanese ActionDetail labels
        "ウェポンスキル", "魔法", "アビリティ", "スペル", "特性", "パッシブ",
        "リミットブレイク", "システム", "アクション", "エモート", "マウント",
        "キャストタイム", "リキャストタイム", "消費MP", "消費GP", "消費CP",
        "射程距離", "範囲", "習得レベル", "習得条件", "発動条件", "効果",
        "Instant", "Cast", "Recast", "MP Cost", "GP Cost", "CP Cost",
        "Range", "Radius", "Weaponskill", "Spell", "Ability", "Trait",
        "Affinity", "Acquired", "Level"
    };

    public ActionTooltipWatcher(
        IGameGui gameGui,
        IDataManager dataManager,
        IPluginLog log,
        Configuration config,
        GeminiTranslator translator)
    {
        this.gameGui = gameGui;
        this.dataManager = dataManager;
        this.log = log;
        this.config = config;
        this.translator = translator;

        Task.Run(LoadLuminaIndex);
    }

    public int CacheCount => translationCache.Count;

    public void ClearCache()
    {
        translationCache.Clear();
        pendingTranslations.Clear();
        failedCooldowns.Clear();
        CurrentHover = null;
        lastHoverKey = null;
    }

    private void LoadLuminaIndex()
    {
        try
        {
            var termSet = new HashSet<string>(StringComparer.Ordinal);

            var actionSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
            if (actionSheet != null)
            {
                foreach (var row in actionSheet)
                {
                    var name = row.Name.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        actionNames[row.RowId] = name;
                        termSet.Add(name);
                    }
                }
            }

            var transientSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.ActionTransient>();
            if (transientSheet != null)
            {
                foreach (var row in transientSheet)
                {
                    var desc = row.Description.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(desc))
                    {
                        actionDescriptions[row.RowId] = desc;
                    }
                }
            }

            var traitSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Trait>();
            if (traitSheet != null)
            {
                foreach (var row in traitSheet)
                {
                    var name = row.Name.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        traitNames[row.RowId] = name;
                        termSet.Add(name);
                    }
                }
            }

            var craftSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.CraftAction>();
            if (craftSheet != null)
            {
                foreach (var row in craftSheet)
                {
                    var name = row.Name.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        craftActionNames[row.RowId] = name;
                        termSet.Add(name);
                    }
                    var desc = row.Description.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(desc))
                    {
                        craftActionDescriptions[row.RowId] = desc;
                    }
                }
            }

            var generalSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.GeneralAction>();
            if (generalSheet != null)
            {
                foreach (var row in generalSheet)
                {
                    var name = row.Name.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        generalActionNames[row.RowId] = name;
                        termSet.Add(name);
                    }
                    var desc = row.Description.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(desc))
                    {
                        generalActionDescriptions[row.RowId] = desc;
                    }
                }
            }

            var statusSheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>();
            if (statusSheet != null)
            {
                foreach (var row in statusSheet)
                {
                    var name = row.Name.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        termSet.Add(name);
                    }
                }
            }

            lock (knownTerms)
            {
                foreach (var t in termSet)
                {
                    knownTerms.Add(t);
                }

                longKnownTerms = termSet
                    .Where(IsSafeLongTerm)
                    .OrderByDescending(t => t.Length)
                    .ToList();
            }

            luminaLoaded = true;
            log.Information($"ActionTooltipWatcher loaded Lumina index: {actionNames.Count} actions, {traitNames.Count} traits, {knownTerms.Count} known skill/status terms.");
        }
        catch (Exception ex)
        {
            log.Warning(ex, "ActionTooltipWatcher failed to load Lumina skill index.");
        }
    }

    private static bool IsSafeLongTerm(string term)
    {
        if (string.IsNullOrWhiteSpace(term)) return false;

        bool hasCjkOrKana = false;
        foreach (var c in term)
        {
            if ((c >= 0x3040 && c <= 0x30FF) || (c >= 0x4E00 && c <= 0x9FFF))
            {
                hasCjkOrKana = true;
                break;
            }
        }

        // Japanese/CJK terms: >= 4 chars avoids common 2-3 char words like 攻撃/回復/回避
        if (hasCjkOrKana)
        {
            return term.Length >= 4;
        }

        // English terms: >= 6 chars avoids common words like Attack/Bind/Slow/Sleep/Heavy
        return term.Length >= 6;
    }

    public unsafe void UpdateHover()
    {
        if (!config.Enabled || !config.ActionHoverTranslate)
        {
            CurrentHover = null;
            lastHoverKey = null;
            return;
        }

        try
        {
            var addonPtr = gameGui.GetAddonByName("ActionDetail");
            if (addonPtr.IsNull)
            {
                CurrentHover = null;
                lastHoverKey = null;
                return;
            }

            var addon = (AtkUnitBase*)addonPtr.Address;
            if (addon == null || !addon->IsVisible || addon->RootNode == null)
            {
                CurrentHover = null;
                lastHoverKey = null;
                return;
            }

            FFXIVClientStructs.FFXIV.Common.Math.Bounds winBounds = default;
            addon->GetWindowBounds(&winBounds);
            if (winBounds.Width <= 0 || winBounds.Height <= 0)
            {
                addon->GetRootBounds(&winBounds);
            }
            if (winBounds.Width <= 0 || winBounds.Height <= 0)
            {
                CurrentHover = null;
                lastHoverKey = null;
                return;
            }

            var addonPos = new Vector2(
                Math.Min(winBounds.Pos1.X, winBounds.Pos2.X),
                Math.Min(winBounds.Pos1.Y, winBounds.Pos2.Y));
            var addonSize = new Vector2(
                Math.Abs(winBounds.Pos2.X - winBounds.Pos1.X),
                Math.Abs(winBounds.Pos2.Y - winBounds.Pos1.Y));

            var hovered = gameGui.HoveredAction;
            uint actionId = hovered?.ActionId ?? 0;
            DetailKind detailKind = hovered?.DetailKind ?? DetailKind.None;

            string skillName = string.Empty;
            string luminaDescFallback = string.Empty;
            string kindLabel = detailKind != DetailKind.None ? detailKind.ToString() : "Action";

            if (luminaLoaded && actionId > 0)
            {
                switch (detailKind)
                {
                    case DetailKind.Action:
                    case DetailKind.ActionComboRoute:
                        actionNames.TryGetValue(actionId, out skillName!);
                        actionDescriptions.TryGetValue(actionId, out luminaDescFallback!);
                        break;
                    case DetailKind.CraftingAction:
                        craftActionNames.TryGetValue(actionId, out skillName!);
                        craftActionDescriptions.TryGetValue(actionId, out luminaDescFallback!);
                        break;
                    case DetailKind.GeneralAction:
                        generalActionNames.TryGetValue(actionId, out skillName!);
                        generalActionDescriptions.TryGetValue(actionId, out luminaDescFallback!);
                        break;
                    case DetailKind.Trait:
                    case DetailKind.PvPSelectTrait:
                        traitNames.TryGetValue(actionId, out skillName!);
                        break;
                    default:
                        if (actionNames.TryGetValue(actionId, out var fallbackName))
                        {
                            skillName = fallbackName;
                            actionDescriptions.TryGetValue(actionId, out luminaDescFallback!);
                        }
                        break;
                }
            }

            // Scan ActionDetail UI text nodes to extract the rendered description (and fallback skillName)
            var (uiTitle, uiDescription) = ExtractActionDetailTexts(addon, skillName);

            if (string.IsNullOrWhiteSpace(skillName))
            {
                skillName = uiTitle;
            }

            string description = !string.IsNullOrWhiteSpace(uiDescription)
                ? uiDescription
                : QuestJournalWatcher.CleanSeStringText(luminaDescFallback ?? string.Empty);

            if (string.IsNullOrWhiteSpace(description) || !ContainsTranslatableCharacters(description))
            {
                CurrentHover = null;
                lastHoverKey = null;
                return;
            }

            string cacheKey = $"{skillName}\n{description}";

            if (lastHoverKey != cacheKey)
            {
                lastHoverKey = cacheKey;
                hoverStartTime = DateTime.UtcNow;
            }

            bool debouncePassed = (DateTime.UtcNow - hoverStartTime).TotalMilliseconds >= HoverDebounceMs;
            if (debouncePassed)
            {
                if (!translationCache.ContainsKey(cacheKey) &&
                    !pendingTranslations.ContainsKey(cacheKey) &&
                    (!failedCooldowns.TryGetValue(cacheKey, out var retryAfter) || DateTime.UtcNow >= retryAfter))
                {
                    if (pendingTranslations.TryAdd(cacheKey, true))
                    {
                        RequestTranslationAsync(cacheKey, skillName, description);
                    }
                }
            }

            translationCache.TryGetValue(cacheKey, out var cachedTranslation);
            bool isPending = pendingTranslations.ContainsKey(cacheKey);

            CurrentHover = new ActionHoverInfo
            {
                ActionId = actionId,
                SkillName = skillName,
                ActionKindLabel = kindLabel,
                CleanDescription = description,
                TranslatedDescription = cachedTranslation,
                IsPending = isPending,
                AddonPos = addonPos,
                AddonSize = addonSize
            };
        }
        catch (Exception ex)
        {
            log.Debug(ex, "技能懸浮提示掃描時發生非致命例外。");
            CurrentHover = null;
        }
    }

    private unsafe (string title, string description) ExtractActionDetailTexts(AtkUnitBase* addon, string knownSkillName)
    {
        var collected = new List<(string text, float y)>();
        var visited = new HashSet<nint>();

        CollectTextNodes(&addon->UldManager, visited, collected);
        if (addon->RootNode != null)
        {
            CollectNodeTexts(addon->RootNode, visited, collected);
        }

        if (collected.Count == 0)
        {
            return (string.Empty, string.Empty);
        }

        // Topmost text node is typically the skill name
        string topTitle = collected
            .OrderBy(c => c.y)
            .Select(c => c.text)
            .FirstOrDefault(t => !IsShortStatOrLabel(t)) ?? string.Empty;

        string effectiveTitle = !string.IsNullOrWhiteSpace(knownSkillName) ? knownSkillName : topTitle;

        // Description is the longest text node that isn't the skill name or a short stat/label
        string bestDesc = string.Empty;
        foreach (var (text, _) in collected)
        {
            if (!string.IsNullOrWhiteSpace(effectiveTitle) &&
                string.Equals(text, effectiveTitle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (IsShortStatOrLabel(text))
            {
                continue;
            }
            if (!ContainsTranslatableCharacters(text))
            {
                continue;
            }
            if (text.Length > bestDesc.Length)
            {
                bestDesc = text;
            }
        }

        return (topTitle, bestDesc);
    }

    private unsafe void CollectTextNodes(AtkUldManager* uldManager, HashSet<nint> visited, List<(string text, float y)> output)
    {
        if (uldManager == null || uldManager->NodeList == null) return;
        for (int i = 0; i < uldManager->NodeListCount; i++)
        {
            var node = uldManager->NodeList[i];
            if (node != null)
            {
                CollectNodeTexts(node, visited, output);
            }
        }
    }

    private unsafe void CollectNodeTexts(AtkResNode* node, HashSet<nint> visited, List<(string text, float y)> output)
    {
        if (node == null || !visited.Add((nint)node)) return;
        if (!node->IsVisible()) return;

        if (node->Type == NodeType.Text)
        {
            var textNode = (AtkTextNode*)node;
            var clean = QuestJournalWatcher.ExtractCleanText(textNode, string.Empty);
            if (!string.IsNullOrWhiteSpace(clean))
            {
                FFXIVClientStructs.FFXIV.Common.Math.Bounds b = default;
                node->GetBounds(&b);
                output.Add((clean, Math.Min(b.Pos1.Y, b.Pos2.Y)));
            }
        }
        else if ((int)node->Type >= 1000)
        {
            var compNode = (AtkComponentNode*)node;
            if (compNode->Component != null)
            {
                CollectTextNodes(&compNode->Component->UldManager, visited, output);
            }
        }

        if (node->ChildNode != null)
        {
            CollectNodeTexts(node->ChildNode, visited, output);
        }
        if (node->PrevSiblingNode != null)
        {
            CollectNodeTexts(node->PrevSiblingNode, visited, output);
        }
        if (node->NextSiblingNode != null)
        {
            CollectNodeTexts(node->NextSiblingNode, visited, output);
        }
    }

    private void RequestTranslationAsync(string cacheKey, string skillName, string description)
    {
        Task.Run(async () =>
        {
            bool acquired = false;
            try
            {
                await translationSemaphore.WaitAsync();
                acquired = true;

                if (translationCache.TryGetValue(cacheKey, out _)) return;

                var (maskedText, maskedTerms) = config.ActionPreserveSkillNames
                    ? MaskSkillAndStatusNames(description, skillName)
                    : (description, new List<string>());

                var (_, translated) = await translator.TranslateAsync(string.Empty, maskedText);

                if (GeminiTranslator.IsAnyTranslationError(translated))
                {
                    failedCooldowns[cacheKey] = DateTime.UtcNow.AddSeconds(5);
                }
                else if (!string.IsNullOrWhiteSpace(translated))
                {
                    var cleaned = CleanFallbackPrefix(translated);
                    if (maskedTerms.Count > 0)
                    {
                        cleaned = UnmaskSkillAndStatusNames(cleaned, maskedTerms);
                    }

                    var finalResult = config.ActionEnableGlyphFolding
                        ? GlyphFolder.Fold(cleaned, config.CustomGlyphEntries)
                        : cleaned;
                    translationCache[cacheKey] = finalResult;

                    if (CurrentHover != null &&
                        $"{CurrentHover.SkillName}\n{CurrentHover.CleanDescription}" == cacheKey)
                    {
                        CurrentHover.TranslatedDescription = finalResult;
                        CurrentHover.IsPending = false;
                    }
                }
            }
            catch (Exception ex)
            {
                failedCooldowns[cacheKey] = DateTime.UtcNow.AddSeconds(5);
                log.Warning(ex, $"技能說明翻譯失敗: {skillName}");
            }
            finally
            {
                if (acquired)
                {
                    translationSemaphore.Release();
                }
                pendingTranslations.TryRemove(cacheKey, out _);
            }
        });
    }

    private (string maskedText, List<string> terms) MaskSkillAndStatusNames(string text, string currentSkillName)
    {
        var terms = new List<string>();
        var termToToken = new Dictionary<string, string>(StringComparer.Ordinal);
        string result = text;

        string GetOrAddToken(string term)
        {
            if (termToToken.TryGetValue(term, out var existing))
            {
                return existing;
            }
            var token = $"⟦SK{terms.Count}⟧";
            terms.Add(term);
            termToToken[term] = token;
            return token;
        }

        // 1. Always preserve the skill's own name if mentioned in its description
        if (!string.IsNullOrWhiteSpace(currentSkillName) && currentSkillName.Length >= 2)
        {
            if (result.Contains(currentSkillName, StringComparison.Ordinal))
            {
                result = result.Replace(currentSkillName, GetOrAddToken(currentSkillName), StringComparison.Ordinal);
            }
        }

        if (luminaLoaded)
        {
            // 2. Preserve Japanese quoted terms 「...」 that match any Lumina Action/Trait/Status name
            result = QuotedJaRegex.Replace(result, m =>
            {
                var inner = m.Groups[1].Value;
                bool isKnown;
                lock (knownTerms)
                {
                    isKnown = knownTerms.Contains(inner);
                }
                if (isKnown)
                {
                    return $"「{GetOrAddToken(inner)}」";
                }
                return m.Value;
            });

            // 3. Preserve longer unquoted Action/Trait/Status names (longest-first)
            List<string> snapshot;
            lock (knownTerms)
            {
                snapshot = longKnownTerms;
            }

            foreach (var term in snapshot)
            {
                if (!result.Contains(term, StringComparison.Ordinal)) continue;

                // For pure ASCII English terms, require word boundaries to avoid partial-word corruption
                if (IsAscii(term))
                {
                    var pattern = $@"\b{Regex.Escape(term)}\b";
                    if (Regex.IsMatch(result, pattern, RegexOptions.CultureInvariant))
                    {
                        result = Regex.Replace(result, pattern, GetOrAddToken(term), RegexOptions.CultureInvariant);
                    }
                }
                else
                {
                    result = result.Replace(term, GetOrAddToken(term), StringComparison.Ordinal);
                }
            }
        }

        return (result, terms);
    }

    private static string UnmaskSkillAndStatusNames(string text, List<string> terms)
    {
        return UnmaskRegex.Replace(text, m =>
        {
            if (int.TryParse(m.Groups[1].Value, out int idx) && idx >= 0 && idx < terms.Count)
            {
                return terms[idx];
            }
            return m.Value;
        });
    }

    private static bool IsAscii(string s)
    {
        foreach (var c in s)
        {
            if (c > 0x7F) return false;
        }
        return true;
    }

    private static bool IsShortStatOrLabel(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (IgnoredTooltipLabels.Contains(text)) return true;
        if (QuestJournalWatcher.IsIgnoredOrSystemLabel(text)) return true;

        // Short numeric/unit strings like "2.50秒", "25m", "30s", "400", "0.00s", "1500"
        if (text.Length <= 10 && (text.EndsWith("秒") || text.EndsWith("m") || text.EndsWith("s") || text.EndsWith("y")))
        {
            return true;
        }

        return false;
    }

    private static bool ContainsTranslatableCharacters(string text)
    {
        int count = 0;
        foreach (var c in text)
        {
            if ((c >= 0x3040 && c <= 0x30FF) || (c >= 0x4E00 && c <= 0x9FFF) || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
            {
                count++;
                if (count >= 4) return true;
            }
        }
        return false;
    }

    private static string CleanFallbackPrefix(string text)
    {
        if (text.StartsWith("[有道備用] ")) return text.Substring("[有道備用] ".Length);
        if (text.StartsWith("[谷歌備用] ")) return text.Substring("[谷歌備用] ".Length);
        return text;
    }

    public void Dispose()
    {
        translationSemaphore.Dispose();
    }
}
