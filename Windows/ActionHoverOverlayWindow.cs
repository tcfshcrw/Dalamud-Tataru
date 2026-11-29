using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using DalamudTataru.Services;

namespace DalamudTataru.Windows;

public class ActionHoverOverlayWindow : Window
{
    private readonly Configuration config;
    private readonly ActionTooltipWatcher actionWatcher;
    private readonly IFontHandle? fontHandle;
    private Vector2 lastWindowSize = new(360f, 160f);

    public ActionHoverOverlayWindow(
        Configuration config,
        ActionTooltipWatcher actionWatcher,
        IFontHandle? fontHandle = null)
        : base("Tataru 技能說明懸浮翻譯視窗###TataruActionHoverOverlay",
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav |
            ImGuiWindowFlags.NoInputs |
            ImGuiWindowFlags.NoMove)
    {
        this.config = config;
        this.actionWatcher = actionWatcher;
        this.fontHandle = fontHandle;

        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        IsOpen = true;
    }

    public override void PreOpenCheck()
    {
        IsOpen = true;

        if (!config.Enabled || !config.ActionHoverTranslate)
        {
            return;
        }

        actionWatcher.UpdateHover();
    }

    public override bool DrawConditions()
    {
        return config.Enabled && config.ActionHoverTranslate && actionWatcher.CurrentHover != null;
    }

    public override void PreDraw()
    {
        var hover = actionWatcher.CurrentHover;
        if (hover == null)
        {
            return;
        }

        var viewport = ImGui.GetMainViewport();
        var dispPos = viewport.Pos;
        var dispSize = viewport.Size;

        float estW = lastWindowSize.X > 40f ? lastWindowSize.X : 360f;
        float estH = lastWindowSize.Y > 40f ? lastWindowSize.Y : 160f;
        const float gap = 10f;

        float addonLeft = hover.AddonPos.X;
        float addonRight = hover.AddonPos.X + hover.AddonSize.X;
        float rightSpace = (dispPos.X + dispSize.X) - addonRight;
        float leftSpace = addonLeft - dispPos.X;

        // Place on the right if there is enough room; otherwise place on the left (or whichever side has more space)
        float targetX;
        if (rightSpace >= estW + gap)
        {
            targetX = addonRight + gap;
        }
        else if (leftSpace >= estW + gap || leftSpace > rightSpace)
        {
            targetX = addonLeft - estW - gap;
        }
        else
        {
            targetX = addonRight + gap;
        }

        targetX = Math.Clamp(targetX, dispPos.X + 8f, Math.Max(dispPos.X + 8f, dispPos.X + dispSize.X - estW - 8f));
        float targetY = Math.Clamp(hover.AddonPos.Y, dispPos.Y + 8f, Math.Max(dispPos.Y + 8f, dispPos.Y + dispSize.Y - estH - 8f));

        Position = new Vector2(targetX, targetY);
        PositionCondition = ImGuiCond.Always;

        BgAlpha = 0.78f;
        ImGui.SetNextWindowBgAlpha(0.78f);
    }

    public override void Draw()
    {
        var hover = actionWatcher.CurrentHover;
        if (hover == null) return;

        IDisposable? fontScope = null;
        if (fontHandle?.Available == true)
        {
            fontScope = fontHandle.Push();
        }

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8.0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14f, 12f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.05f, 0.06f, 0.09f, 0.78f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.35f, 0.45f, 0.65f, 0.65f));

        try
        {
            float maxWrapWidth = Math.Clamp(ImGui.GetIO().DisplaySize.X * 0.28f, 280f, 440f);
            ImGui.PushTextWrapPos(maxWrapWidth);

            // Preserve original skill name in the header
            string headerName = !string.IsNullOrWhiteSpace(hover.SkillName) ? hover.SkillName : "技能說明";
            ImGui.TextColored(new Vector4(1.0f, 0.85f, 0.4f, 1.0f), $"⚔ {headerName}");
            ImGui.SameLine();
            ImGui.TextDisabled("(技能翻譯)");
            ImGui.Separator();
            ImGui.Spacing();

            if (hover.IsPending)
            {
                ImGui.TextColored(new Vector4(0.95f, 0.75f, 0.3f, 1.0f), "⏳ 正在翻譯技能說明中...");
            }
            else if (!string.IsNullOrEmpty(hover.TranslatedDescription))
            {
                ImGui.TextColored(new Vector4(0.95f, 0.95f, 0.98f, 1.0f), hover.TranslatedDescription);
            }
            else
            {
                ImGui.TextColored(new Vector4(1.0f, 0.45f, 0.45f, 1.0f), "⚠️ 翻譯暫時無法取得，稍後請重試");
            }

            ImGui.PopTextWrapPos();
            lastWindowSize = ImGui.GetWindowSize();
        }
        finally
        {
            ImGui.PopStyleColor(2);
            ImGui.PopStyleVar(2);
            fontScope?.Dispose();
        }
    }
}
