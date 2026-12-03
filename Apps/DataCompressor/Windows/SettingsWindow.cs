using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using KosLib;

namespace KosHome.Apps.DataCompressor.Windows;

/// <summary>Rules per texture role, body protection, new installs, redraw, backup cap, and where the settings came from.</summary>
internal sealed class SettingsWindow : Window
{
    private static readonly string[] FormatNames = ["Keep as it is", "BC7 (plain BGRA only)"];
    private static readonly string[] SideNames = ["Any size", "4096", "2048", "1024", "512"];
    private static readonly string[] InstallNames = ["Do nothing", "Ask (notify, preview on request)", "Automatic (backs up, then compresses)"];
    private static readonly string[] RedrawNames = ["Nobody", "Me", "Everyone"];

    private readonly DataCompressorPlugin app;
    private bool confirmAutomatic;

    public SettingsWindow(DataCompressorPlugin app)
        : base("DataCompressor Settings###DataCompressorSettings")
    {
        this.app = app;
        Size = new Vector2(560, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var c = app.Config;
        Kos.Section("Rules");
        ImGui.TextWrapped("Plain BGRA can become BC7 (a quarter of the size). Textures that are already compressed are never re-encoded. " +
                          "A size limit drops the largest stored mip levels, so the smaller copies the author shipped are kept byte for byte.");
        if (ImGui.BeginTable("##rules", 3, ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Texture");
            ImGui.TableSetupColumn("Format");
            ImGui.TableSetupColumn("Largest side");
            ImGui.TableHeadersRow();
            Rule("Diffuse (_d, _base)", c.Diffuse!, p => app.EditRules(x => x.Diffuse = p));
            Rule("Normal (_n, _norm)", c.Normal!, p => app.EditRules(x => x.Normal = p));
            Rule("Mask (_m, _mask, _s)", c.Mask!, p => app.EditRules(x => x.Mask = p));
            ImGui.EndTable();
        }

        if (c.Normal!.Format == TargetFormat.Bc7)
            Kos.Callout("Normal maps keep data in blue and alpha on some shaders; BC7 keeps all four channels but is lossy. Check a few in game.", ImGuiColors.DalamudOrange);
        ImGui.TextDisabled("ID maps (_id), UI, VFX and world textures are never touched.");

        var protect = c.ProtectBody;
        if (ImGui.Checkbox("Protect body, skin, face and hair", ref protect))
            app.EditRules(x => x.ProtectBody = protect);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Leaves chara/human/... and custom body paths (chara/bibo..., other body projects) alone.\nOnly equipment, accessory, weapon, monster and demihuman textures are compressed.");

        Kos.Section("New installs");
        var mode = (int)c.OnInstall;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##install", ref mode, InstallNames, InstallNames.Length))
        {
            if ((InstallMode)mode == InstallMode.Automatic && c.OnInstall != InstallMode.Automatic)
                confirmAutomatic = true;
            else
                app.EditRules(x => x.OnInstall = (InstallMode)mode);
        }

        if (confirmAutomatic)
        {
            Kos.Callout("Automatic compresses every new mod about 15 seconds after Penumbra installs it, with the rules above and no preview. " +
                        "Originals are still backed up first.", ImGuiColors.DalamudOrange);
            if (ImGui.Button("Turn on Automatic"))
            {
                app.EditRules(x => x.OnInstall = InstallMode.Automatic);
                confirmAutomatic = false;
            }

            ImGui.SameLine();
            if (ImGui.Button("Keep it off"))
                confirmAutomatic = false;
        }

        Kos.Section("After a change");
        var redraw = (int)c.Redraw;
        ImGui.TextUnformatted("Redraw");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        if (ImGui.Combo("##redraw", ref redraw, RedrawNames, RedrawNames.Length))
            app.EditRules(x => x.Redraw = (RedrawMode)redraw);
        ImGui.TextDisabled("Penumbra always reloads each changed mod; the redraw shows the new textures at once.");

        Kos.Section("Backups");
        var cap = c.BackupCapGb;
        ImGui.TextUnformatted("Cap (GB)");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(140);
        if (ImGui.InputInt("##cap", ref cap, 5, 50))
            app.EditRules(x => x.BackupCapGb = cap);
        ImGui.TextDisabled($"A run that would take the backups past the cap is refused. Store: {app.Store.Root}");

        if (c.ImportedFrom is not null)
        {
            Kos.Section("Imported");
            ImGui.TextWrapped($"Settings imported from {c.ImportedFrom}. {c.ImportNote}");
        }

        Kos.Section("About");
        ImGui.TextDisabled("Based on AetherPress by ShaalaXIV (MIT), rewritten. Conversion is done by Penumbra; nothing is bundled.");
    }

    private static void Rule(string label, RolePolicy policy, Action<RolePolicy> set)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(label);
        ImGui.TableNextColumn();
        var f = (int)policy.Format;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo($"##f{label}", ref f, FormatNames, FormatNames.Length))
        {
            var p = policy.Clone();
            p.Format = (TargetFormat)f;
            set(p);
        }

        ImGui.TableNextColumn();
        var s = Math.Max(0, Array.IndexOf(Configuration.SideChoices, policy.MaxSide));
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo($"##s{label}", ref s, SideNames, SideNames.Length))
        {
            var p = policy.Clone();
            p.MaxSide = Configuration.SideChoices[s];
            set(p);
        }
    }
}
