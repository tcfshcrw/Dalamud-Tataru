using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Plugin;
using DalamudTataru.Models;
using Newtonsoft.Json;

namespace DalamudTataru;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // Master Enable Toggle
    public bool Enabled { get; set; } = true;
    public bool ShowDtrStatus { get; set; } = true;
    public DtrStatusStyle DtrStyle { get; set; } = DtrStatusStyle.EmojiText;
    public string DtrCustomEmoji { get; set; } = "文";

    // Translation Engine
    public TranslationEngine PrimaryEngine { get; set; } = TranslationEngine.Gemini;
    public bool EnableFallback { get; set; } = true;
    public bool EnableYoudaoFallback
    {
        get => EnableFallback;
        set => EnableFallback = value;
    }

    // Gemini API
    public string GeminiApiKey { get; set; } = string.Empty;
    public string GeminiModel { get; set; } = "gemini-3.8-flash";
    public SourceLanguage SourceLang { get; set; } = SourceLanguage.Auto;
    public TargetLanguage TargetLang { get; set; } = TargetLanguage.TraditionalChinese;
    public string CustomSystemPrompt { get; set; } = string.Empty;
    public int DefaultPromptPreset { get; set; } = 0;

    // LM Studio (Local LLM)
    public string LmStudioEndpoint { get; set; } = "http://192.168.1.101:1234";
    public string LmStudioModel { get; set; } = string.Empty;
    public string LmStudioApiKey { get; set; } = string.Empty;
    public float LmStudioTemperature { get; set; } = 0.2f;

    // Player Character Name Protection
    public bool ProtectPlayerName { get; set; } = true;
    public string CustomPlayerNameReplacement { get; set; } = string.Empty;
    public string ManualPlayerCharacterName { get; set; } = string.Empty;
    public bool ReplaceHideNativeSpeaker { get; set; } = false;

    // Glossary & Custom Terminology
    public bool AutoUpdateGlossary { get; set; } = true;
    public bool ShowStartupNotification { get; set; } = true;
    public bool EnableCustomGlossary { get; set; } = true;
    private List<CustomGlossaryEntry>? customGlossaryEntries;
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [System.Text.Json.Serialization.JsonObjectCreationHandling(System.Text.Json.Serialization.JsonObjectCreationHandling.Replace)]
    public List<CustomGlossaryEntry> CustomGlossaryEntries
    {
        get => customGlossaryEntries ??= new();
        set => customGlossaryEntries = value ?? new();
    }

    // Chat & System Translation
    public bool EnableChatTranslation { get; set; } = false;
    public bool ChatOutputToChatLog { get; set; } = true;
    public bool ChatSuppressOriginal { get; set; } = false;
    public bool ChatHideOriginal { get; set; } = false;
    public bool ChatUseEchoChannel { get; set; } = false;
    public bool ChatShowColoredPrefix { get; set; } = true;
    public string ChatPrefix { get; set; } = "[Tataru]";
    public bool ChatIgnoreOwnMessages { get; set; } = true;
    public bool ChatEnabledInDuty { get; set; } = true;
    public bool ChatFilterMacros { get; set; } = true;
    public bool ChatFilterLinks { get; set; } = true;
    public bool ChatEnableGlyphFolding { get; set; } = true;
    private List<DalamudTataru.Models.CustomGlyphEntry>? customGlyphEntries;
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [System.Text.Json.Serialization.JsonObjectCreationHandling(System.Text.Json.Serialization.JsonObjectCreationHandling.Replace)]
    public List<DalamudTataru.Models.CustomGlyphEntry> CustomGlyphEntries
    {
        get => customGlyphEntries ??= new();
        set => customGlyphEntries = value ?? new();
    }
    private List<Dalamud.Game.Text.XivChatType>? selectedChatTypes;
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [System.Text.Json.Serialization.JsonObjectCreationHandling(System.Text.Json.Serialization.JsonObjectCreationHandling.Replace)]
    public List<Dalamud.Game.Text.XivChatType> SelectedChatTypes
    {
        get => selectedChatTypes ??= new List<Dalamud.Game.Text.XivChatType>(ChatChannelHelper.DefaultSelectedTypes);
        set => selectedChatTypes = value != null
            ? value.Distinct().ToList()
            : new List<Dalamud.Game.Text.XivChatType>(ChatChannelHelper.DefaultSelectedTypes);
    }

    // Hook Toggles
    public bool TranslateTalk { get; set; } = true;
    public bool TranslateBattleTalk { get; set; } = true;
    public bool TranslateSubtitle { get; set; } = true;
    public bool TranslateSelectString { get; set; } = true;
    public bool SelectStringShowOriginal { get; set; } = false;
    public bool SelectStringLockToRight { get; set; } = true;
    public Vector2 SelectStringOffset { get; set; } = Vector2.Zero;
    public float SelectStringScale { get; set; } = 1.0f;

    // Quest Journal & Addon Translation Toggles
    public bool QuestHoverTranslate { get; set; } = true;
    public bool TranslateJournalDetail { get; set; } = true;
    public bool TranslateJournalAccept { get; set; } = true;
    public bool TranslateJournalResult { get; set; } = true;
    public bool TranslateJournalRecap { get; set; } = true;
    public bool QuestEnableGlyphFolding { get; set; } = true;

    // Action / Skill Tooltip Hover Translation
    public bool ActionHoverTranslate { get; set; } = true;
    public bool ActionPreserveSkillNames { get; set; } = true;
    public bool ActionEnableGlyphFolding { get; set; } = true;

    // UI Overlay Settings
    public bool ReplaceGameTalkAddon { get; set; } = false;
    public float ReplaceFontScale { get; set; } = 1.0f;
    public bool ReplaceUseNativeBubble { get; set; } = false;
    public bool ReplaceUseParchmentTheme { get; set; } = true;
    public bool ReplaceAutoSyncSize { get; set; } = false;
    public bool ReplaceShowSpeaker { get; set; } = false;
    public Vector2 ReplaceOverlayPosition { get; set; } = new Vector2(400, 750);
    public Vector2 ReplaceOverlaySize { get; set; } = new Vector2(650, 180);
    public bool ReplaceFollowTalkAddonPosition { get; set; } = true;
    public Vector2 ReplacePositionOffset { get; set; } = Vector2.Zero;
    public Vector2 ReplaceSizeOffset { get; set; } = Vector2.Zero;
    public bool ShowOriginalText { get; set; } = false;
    public bool ReplaceShowOriginalText { get; set; } = true;
    public float OriginalFontScaleRatio { get; set; } = 0.75f;
    public bool ShowSpeaker { get; set; } = true;
    public float FontScale { get; set; } = 1.0f;
    public float WindowOpacity { get; set; } = 0.85f;
    public float AutoHideSeconds { get; set; } = 8.0f;
    public bool ClickThrough { get; set; } = false;
    public bool LockOverlay { get; set; } = false;
    public Vector4 BackgroundColor { get; set; } = new Vector4(0.08f, 0.08f, 0.1f, 0.85f);
    public Vector4 SpeakerColor { get; set; } = new Vector4(1.0f, 0.85f, 0.35f, 1.0f);
    public Vector4 TextColor { get; set; } = new Vector4(0.95f, 0.95f, 0.95f, 1.0f);
    public Vector4 OriginalTextColor { get; set; } = new Vector4(0.65f, 0.65f, 0.65f, 0.85f);
    public Vector2 CustomOverlayPosition { get; set; } = new Vector2(400, 750);
    public Vector2 CustomOverlaySize { get; set; } = new Vector2(600, 140);

    [NonSerialized]
    [JsonIgnore]
    private IDalamudPluginInterface? pluginInterface;

    public void Initialize(IDalamudPluginInterface pluginInterface)
    {
        this.pluginInterface = pluginInterface;
        if (this.selectedChatTypes != null)
        {
            this.selectedChatTypes = this.selectedChatTypes.Distinct().ToList();
        }
    }

    public void Save()
    {
        this.pluginInterface?.SavePluginConfig(this);
    }
}
