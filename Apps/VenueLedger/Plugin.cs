using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.VenueLedger;

public sealed class Plugin : IKosApp
{
    public string Name => "Venue Ledger";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;

    private const string CommandName = "/venue";

    private readonly Configuration configuration;
    private readonly WindowSystem windowSystem = new("VenueLedger");
    private readonly MainWindow mainWindow;

    /// <summary>
    /// Clipboard writes are queued and flushed inside the Draw handler, so they always land in a frame -
    /// the same reason /venue copy works with the window shut.
    /// </summary>
    private string? pendingCopy;

    /// <summary>Favourite "opens soon" alerts: checked at most once a second, and only while alerts are on. Remembers
    /// alerted sessions in the saved config, so a restart inside the warning window does not repeat one.</summary>
    private readonly AlertPlanner alertPlanner;

    /// <summary>The Doorbell14 link (lookups, adds, its opens per venue).</summary>
    private readonly LedgerIpc ledgerIpc;

    /// <summary>The World sheet, read once on first use.</summary>
    private WorldBook? worldBook;

    public Plugin()
    {
        configuration = AppConfig.Load<Configuration>(PluginInterface, "VenueLedger");
        configuration.Normalize();
        alertPlanner = new AlertPlanner(configuration.AlertedSessions);

        mainWindow = new MainWindow(configuration, SaveConfig, QueueCopy, ExportToFile, Worlds, CurrentWorldName);
        windowSystem.AddWindow(mainWindow);
        ledgerIpc = new LedgerIpc(PluginInterface, configuration, () =>
        {
            SaveConfig();
            mainWindow.ExternalChange();
        });
        mainWindow.DoorbellStats = ledgerIpc.TryGetStats;

        PluginInterface.UiBuilder.Draw += OnDraw;
        Framework.Update += OnFrameworkUpdate;

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the venue ledger. /venue copy copies the list, /venue export writes it to a file, " +
                          "/venue list echoes today's hours into chat.",
        });

        Log.Info("[VenueLedger] loaded with " + configuration.Venues.Count.ToString(CultureInfo.InvariantCulture) +
                 " venues, board clock " + ZoneBook.Describe(ZoneBook.Resolve(configuration.BoardZone), DateTimeOffset.UtcNow) + ".");
    }

    public void Dispose()
    {
        ledgerIpc.Dispose();
        SaveConfig();

        CommandManager.RemoveHandler(CommandName);

        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw -= OnDraw;

        windowSystem.RemoveAllWindows();
        mainWindow.Dispose();
    }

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
            Log.Error(ex, "[VenueLedger] could not write to the clipboard.");
        }
    }

    /// <summary>
    /// Per frame this is one bool test while alerts are off, and one second compare while they are on; the venue
    /// check itself runs once a second. Alerts are shown locally (toast and/or chat echo); nothing is sent.
    /// </summary>
    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!configuration.AlertsEnabled) return;

        var now = DateTimeOffset.UtcNow;
        if (!alertPlanner.ShouldCheck(now)) return;

        try
        {
            var due = alertPlanner.Check(configuration.Venues, now, configuration.AlertMinutes, configuration.BoardZone,
                configuration.Use24Hour);
            foreach (var alert in due) ShowAlert(alert);
            if (alertPlanner.Changed) SaveConfig(); // at most once per alert and once per opening, never per frame
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[VenueLedger] the opens-soon check failed.");
        }
    }

    private void ShowAlert(VenueAlert alert)
    {
        var channel = configuration.AlertChannel;
        if (channel is AlertChannel.Toast or AlertChannel.Both)
        {
            NotificationManager.AddNotification(new Notification
            {
                Title = "Venue Ledger",
                Content = alert.Text,
                Type = NotificationType.Info,
                InitialDuration = TimeSpan.FromSeconds(30),
            });
        }

        if (channel is AlertChannel.Chat or AlertChannel.Both)
            ChatGui.Print("[Venue Ledger] " + alert.Text, "VenueLedger");
    }

    /// <summary>
    /// Public worlds and their data centre. The data centre is the sheet's <c>Unknown0</c> column, not <c>DataCenter</c>,
    /// which still lists pre-split data centres; see <see cref="WorldRow"/>.
    /// </summary>
    private WorldBook Worlds()
    {
        if (worldBook is not null) return worldBook;

        try
        {
            var dataCentres = DataManager.GetExcelSheet<WorldDCGroupType>();
            var rows = DataManager.GetExcelSheet<World>()
                .Select(w => new WorldRow(w.RowId, w.Name.ExtractText(), w.IsPublic, w.Unknown0,
                    dataCentres.TryGetRow(w.Unknown0, out var dc) ? dc.Name.ExtractText() : string.Empty))
                .ToList();
            worldBook = WorldBook.From(rows);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[VenueLedger] could not read the World sheet; the world field stays free text.");
            worldBook = WorldBook.From(Array.Empty<WorldRow>());
        }

        return worldBook;
    }

    /// <summary>The world the character stands on now, or null when not logged in.</summary>
    private static string? CurrentWorldName()
    {
        if (!PlayerState.IsLoaded) return null;

        var world = PlayerState.CurrentWorld;
        return world.IsValid ? world.Value.Name.ExtractText() : null;
    }

    private void OnCommand(string command, string args)
    {
        args = args.Trim();
        var lowered = args.ToLowerInvariant();

        if (args.Length == 0)
        {
            ToggleMain();
            return;
        }

        var options = new ExportOptions
        {
            IncludeTravel = configuration.IncludeTravelInExport,
            IncludeNotes = configuration.IncludeNotesInExport,
        };

        var board = Board.Build(configuration.Venues, configuration.BoardZone, DateTimeOffset.UtcNow, configuration.Use24Hour);

        switch (lowered)
        {
            case "copy":
            {
                if (board.Rows.Count == 0)
                {
                    ChatGui.Print("[Venue Ledger] the ledger is empty.", "VenueLedger");
                    return;
                }

                QueueCopy(Exporter.Build(board, options));
                ChatGui.Print("[Venue Ledger] copied " + board.Rows.Count.ToString(CultureInfo.InvariantCulture) +
                              " venues to the clipboard.", "VenueLedger");
                return;
            }

            case "export":
            {
                if (board.Rows.Count == 0)
                {
                    ChatGui.Print("[Venue Ledger] the ledger is empty.", "VenueLedger");
                    return;
                }

                var path = ExportToFile(Exporter.Build(board, options));
                ChatGui.Print(path is null
                    ? "[Venue Ledger] the export failed - see /xllog."
                    : "[Venue Ledger] saved " + path, "VenueLedger");
                return;
            }

            case "list":
            {
                if (board.Rows.Count == 0)
                {
                    ChatGui.Print("[Venue Ledger] the ledger is empty.", "VenueLedger");
                    return;
                }

                foreach (var row in board.Rows)
                    ChatGui.Print(Board.ListLine(row), "VenueLedger");

                return;
            }

            case "help":
            case "?":
                ChatGui.Print("/venue opens the ledger. /venue copy copies the list. /venue export writes a .txt. " +
                              "/venue list prints today's hours to chat.", "VenueLedger");
                return;

            default:
                ChatGui.Print("[Venue Ledger] unknown argument \"" + args + "\". Try /venue help.", "VenueLedger");
                return;
        }
    }

    /// <summary>Writes the exported text beside the plugin's own config, so it survives plugin updates.</summary>
    private string? ExportToFile(string text)
    {
        try
        {
            var directory = ExportDirectory();

            var path = Exporter.UniquePath(directory, Exporter.FileName(DateTimeOffset.UtcNow));
            File.WriteAllText(path, text, new UTF8Encoding(false));

            Log.Info("[VenueLedger] exported to " + path);
            return path;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[VenueLedger] could not write the export file.");
            return null;
        }
    }

    private void SaveConfig()
    {
        try
        {
            AppConfig.Save(PluginInterface, "VenueLedger", configuration);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[VenueLedger] could not save the configuration.");
        }
    }

    /// <summary>pluginConfigs/KosHome/VenueLedger; the first time, takes a copy of the old plugin's pluginConfigs/VenueLedger exports.</summary>
    private static string ExportDirectory()
    {
        var directory = Path.Combine(PluginInterface.GetPluginConfigDirectory(), "VenueLedger");
        var oldDirectory = Path.Combine(PluginInterface.ConfigFile.DirectoryName!, "VenueLedger");
        if (!Directory.Exists(directory) && Directory.Exists(oldDirectory))
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.GetFiles(oldDirectory))
                File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        }

        Directory.CreateDirectory(directory);
        return directory;
    }

    private void QueueCopy(string text) => pendingCopy = text;

    private void ToggleMain() => mainWindow.Toggle();

    void IKosApp.ToggleMain() => ToggleMain();

    public bool MainOpen => mainWindow.IsOpen;

    /// <summary>Drawn inside KosHome's window, not by this app's WindowSystem.</summary>
    public IReadOnlyList<IWindow> Windows => windowSystem.Windows;

    /// <summary>Settings opens the window on its Settings tab; it never closes an open window (ToggleMain did).</summary>
    public void OpenSettings() => mainWindow.OpenSettings();
}
