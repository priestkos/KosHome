using System;
using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace KosHome.Apps.WorldClock14;

public sealed class Plugin : IKosApp, IKosWidget
{
    public string Name => "WorldClock14";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;

    private const string CommandName = "/tz";
    private const string ConfigCommandName = "/tzconfig";

    private readonly Configuration configuration;
    private readonly WindowSystem windowSystem = new("WorldClock14");
    private readonly WorldClockWindow mainWindow;
    private readonly ConfigWindow configWindow;

    /// <summary>
    /// Copies land here and are written from the Draw handler instead of a command callback, so the
    /// clipboard write always happens inside a frame. Queueing also means /tz works with the window shut.
    /// </summary>
    private string? pendingCopy;

    public Plugin()
    {
        configuration = AppConfig.Load<Configuration>(PluginInterface, "WorldClock14");
        configuration.Normalize();

        mainWindow = new WorldClockWindow(configuration, QueueCopy, ToggleConfig);
        configWindow = new ConfigWindow(configuration, QueueCopy);

        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(configWindow);

        PluginInterface.UiBuilder.Draw += OnDraw;

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Convert a time into your zones. /tz <time> converts and copies; bare /tz opens the window.",
        });

        CommandManager.AddHandler(ConfigCommandName, new CommandInfo((_, _) => ToggleConfig())
        {
            HelpMessage = "WorldClock14 settings.",
        });

        Log.Info("[WorldClock14] loaded with " + configuration.Zones.Count + " zones, base " + configuration.BaseZone.DisplayLabel + ".");
    }

    public void Dispose()
    {
        CommandManager.RemoveHandler(ConfigCommandName);
        CommandManager.RemoveHandler(CommandName);

        PluginInterface.UiBuilder.Draw -= OnDraw;

        windowSystem.RemoveAllWindows();
        mainWindow.Dispose();
        configWindow.Dispose();
    }

    void IKosApp.ToggleMain() => ToggleMain();

    public bool MainOpen => mainWindow.IsOpen;

    /// <summary>Drawn inside KosHome's window, not by this app's WindowSystem.</summary>
    public IReadOnlyList<IWindow> Windows => windowSystem.Windows;

    public void OpenSettings() => ToggleConfig();

    public void DrawWidget(WidgetFrame frame) => mainWindow.DrawWidget(frame, ToggleMain);

    private void OnDraw()
    {
        var text = pendingCopy;
        if (text is null) return;

        pendingCopy = null;
        try
        {
            ImGui.SetClipboardText(text);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[WorldClock14] could not write to the clipboard.");
        }
    }

    private void OnCommand(string command, string args)
    {
        args = args.Trim();

        if (args.Length == 0)
        {
            ToggleMain();
            return;
        }

        var lowered = args.ToLowerInvariant();

        if (lowered is "config" or "cfg" or "settings")
        {
            ToggleConfig();
            return;
        }

        if (lowered is "help" or "?" or "-h" or "--help")
        {
            foreach (var line in CommandText.Help(DateOrders.Resolve(configuration.DateOrder, CultureInfo.CurrentCulture)))
                Echo(line);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var baseZone = ZoneResolver.ResolveBaseOrLocal(configuration.BaseZone);

        if (lowered == "now")
        {
            var rows = Converter.Convert(now, baseZone, configuration.Zones);
            Deliver(rows, TimeFmt.Full(TimeZoneInfo.ConvertTime(now, baseZone), configuration.Format.Use24Hour), configuration.BaseZone.DisplayLabel);
            return;
        }

        if (!Converter.TryConvert(args, now, configuration.BaseZone, configuration.Zones, configuration.Input(),
                out var result, out var error))
        {
            Log.Warning("[WorldClock14] " + error + " (input: \"" + args + "\")");
            EchoError(CommandText.ParseError(args, error));
            mainWindow.ShowError(error, args);
            return;
        }

        if (result.Ambiguous)
        {
            var warning = Converter.AmbiguityWarning(result.WallClock, result.ReadIn);
            Log.Warning("[WorldClock14] " + warning + " (input: \"" + args + "\")");
            Echo(warning);
        }

        // Always the full date (and the zone it was read in), so a misread date or zone shows where it was typed.
        Deliver(result.Rows, result.Describe(configuration.Format.Use24Hour, withZone: false), result.ZoneName);
    }

    private void Deliver(System.Collections.Generic.List<ConversionRow> rows, string description, string readInLabel)
    {
        var text = ChatFormatter.Build(rows, configuration.Format);
        if (text.Length == 0)
        {
            Log.Warning("[WorldClock14] " + CommandText.NothingToConvert);
            EchoError(CommandText.NothingToConvert);
            return;
        }

        if (configuration.CopyFromCommand) QueueCopy(text);
        if (configuration.LogFromCommand) Log.Info("[WorldClock14] " + description + " -> " + text);
        Echo(CommandText.Result(description, readInLabel, text, configuration.CopyFromCommand));
    }

    /// <summary>Local chat log only (IChatGui.Print queues a message for this client's log; nothing is sent).</summary>
    private static void Echo(string message) => ChatGui.Print(message, "WorldClock14");

    private static void EchoError(string message) => ChatGui.PrintError(message, "WorldClock14");

    private void QueueCopy(string text) => pendingCopy = text;

    private void ToggleMain() => mainWindow.Toggle();

    private void ToggleConfig() => configWindow.Toggle();
}
