using System;
using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using KosHome.Apps.FrontlineAdvisor.Core;

namespace KosHome.Apps.FrontlineAdvisor;

/// <summary>
/// Emits advisor notices as a loud chat line and (optionally) a screen toast.
/// Every chat line goes out through <see cref="Local"/>, pinned to the client-only Debug channel. Not Echo: Discord
/// Bridge forwards Echo when a channel is set to it (plugin prints raise the same ChatMessage event), and a bare
/// <c>IChatGui.Print</c> follows Dalamud's General chat type setting, which can be set to any channel.
/// Anything the game throws here is logged, never propagated - a notification must not take the session down.
/// </summary>
public sealed class Notifier(IChatGui chatGui, IToastGui toastGui, IPluginLog log)
{
    /// <summary>Prints one line to Debug (1) only, with the same optional "[tag] " prefix Dalamud's Print adds.
    /// Printing never sends anything to the server; the fixed channel keeps the line out of chat forwarders.</summary>
    internal static void Local(IChatGui chat, SeString message, string? tag = null, ushort? tagColour = null)
    {
        var builder = new SeStringBuilder();
        if (!string.IsNullOrEmpty(tag))
        {
            if (tagColour is { } colour)
                builder.AddUiForeground($"[{tag}] ", colour);
            else
                builder.AddText($"[{tag}] ");
        }

        chat.Print(new XivChatEntry { Type = XivChatType.Debug, Message = builder.Build().Append(message) });
    }

    public void Emit(Notice notice, Configuration configuration)
    {
        try
        {
            if (configuration.ShowInChat)
            {
                var builder = new SeStringBuilder();
                builder.AddIcon(notice.Urgent ? BitmapFontIcon.GoldStar : BitmapFontIcon.GreenDot);
                builder.AddUiForeground(configuration.AccentColourKey);
                builder.AddText($" FRONTLINE {TagFor(notice.Kind)} ");
                builder.AddUiForegroundOff();
                builder.AddText(notice.Message);

                Local(chatGui, builder.Build(), "FLINE", configuration.AccentColourKey);
            }

            if (configuration.ShowToast)
            {
                toastGui.ShowNormal($"[Frontline] {notice.Message}", new ToastOptions
                {
                    Position = ToastPosition.Bottom,
                    Speed = notice.Urgent ? ToastSpeed.Fast : ToastSpeed.Slow,
                });
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "FrontlineAdvisor: failed to emit a notice");
        }
    }

    private static string TagFor(NoticeKind kind) => kind switch
    {
        NoticeKind.LeadChange => "LEAD CHANGE",
        NoticeKind.FirstLead => "FIRST LEAD",
        NoticeKind.EmergingThreat => "THREAT",
        NoticeKind.WinImminent => "WIN CLOSE",
        NoticeKind.PlayCall => "CALL",
        _ => "NOTICE",
    };
}
