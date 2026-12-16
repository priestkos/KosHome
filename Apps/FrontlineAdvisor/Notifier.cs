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
/// Every chat line goes out through <see cref="Local"/>, pinned to a client-only channel: Echo (the default, which
/// Discord Bridge can forward to Discord) or Debug. Never a bare <c>IChatGui.Print</c>, which follows Dalamud's General
/// chat type setting and so could land in any channel, and never anything that sends to the server.
/// Anything the game throws here is logged, never propagated - a notification must not take the session down.
/// </summary>
public sealed class Notifier(IChatGui chatGui, IToastGui toastGui, IPluginLog log)
{
    /// <summary>Prints one line to Echo (56) or Debug (1) only, with the same optional "[tag] " prefix Dalamud's Print adds.
    /// Printing never sends anything to the server, and a bool can only ever name one of those two channels.</summary>
    internal static void Local(IChatGui chat, bool echo, SeString message, string? tag = null, ushort? tagColour = null)
    {
        var builder = new SeStringBuilder();
        if (!string.IsNullOrEmpty(tag))
        {
            if (tagColour is { } colour)
                builder.AddUiForeground($"[{tag}] ", colour);
            else
                builder.AddText($"[{tag}] ");
        }

        chat.Print(new XivChatEntry { Type = echo ? XivChatType.Echo : XivChatType.Debug, Message = builder.Build().Append(message) });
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

                Local(chatGui, configuration.ChatToEcho, builder.Build(), "FLINE", configuration.AccentColourKey);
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
