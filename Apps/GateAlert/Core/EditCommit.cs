namespace KosHome.Apps.GateAlert.Core;

/// <summary>When a text or number box writes the settings file: once per edit, not per keystroke.</summary>
public static class EditCommit
{
    /// <summary>
    /// Save when the user leaves a box they edited, or when the value changed while the box is not being typed in
    /// (a +/- step click on a number box).
    /// </summary>
    public static bool ShouldSave(bool changed, bool itemActive, bool deactivatedAfterEdit) =>
        deactivatedAfterEdit || (changed && !itemActive);
}
