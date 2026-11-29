using System.Numerics;

namespace DalamudTataru.Models;

public class ActionHoverInfo
{
    public uint ActionId { get; set; }
    public string SkillName { get; set; } = string.Empty;
    public string ActionKindLabel { get; set; } = string.Empty;
    public string CleanDescription { get; set; } = string.Empty;
    public string? TranslatedDescription { get; set; }
    public bool IsPending { get; set; }
    public Vector2 AddonPos { get; set; }
    public Vector2 AddonSize { get; set; }
}
