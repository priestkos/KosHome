using Dalamud.Game.Command;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace KosHome;

public sealed class KosHomePlugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;

    private const string CommandName = "/koshome";
    private readonly WindowSystem windowSystem = new("KosHome");
    private readonly MainWindow mainWindow;
    private bool disposed;

    internal Configuration Config { get; }

    /// <summary>The big clock on the home screen: the game's own Axis font at 36 px, built by Dalamud's font atlas.</summary>
    internal IFontHandle ClockFont { get; }

    /// <summary>The /xlplugins cog: KosHome Settings is a page of the tablet.</summary>
    internal void ToggleSettings() => mainWindow.ToggleSettings();

    internal List<AppSlot> Apps { get; } = AppCatalog.All.Select(a => new AppSlot(a)).ToList();

    public KosHomePlugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.Sanitize()) PluginInterface.SavePluginConfig(Config);
        ClockFont = PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamilyAndSize.Axis36));
        mainWindow = new MainWindow(this);
        windowSystem.AddWindow(mainWindow);
        KosLib.Kos.Mono = PluginInterface.UiBuilder.MonoFontHandle; // section tags; Dalamud owns the handle
        PluginInterface.UiBuilder.Draw += OnDraw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleSettings;
        CommandManager.AddHandler(CommandName, new CommandInfo((_, _) => mainWindow.Toggle())
        {
            HelpMessage = "Open KosHome: every app opens inside it; the dock has the Apps page and KosHome Settings.",
        });

        PluginInterface.ActivePluginsChanged += OnActivePluginsChanged;
        foreach (var app in Apps.Where(a => !Config.DisabledApps.Contains(a.Info.Id)))
            Start(app);
    }

    public void Dispose()
    {
        disposed = true;
        PluginInterface.ActivePluginsChanged -= OnActivePluginsChanged;
        for (var i = Apps.Count - 1; i >= 0; i--)
            Stop(Apps[i]);
        CommandManager.RemoveHandler(CommandName);
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleSettings;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.Draw -= OnDraw;
        windowSystem.RemoveAllWindows();
        ClockFont.Dispose(); // ours (unlike MonoFontHandle), and no window can draw with it any more
        KosLib.Kos.Mono = null; // not disposed: the handle is Dalamud's
    }

    /// <summary>The apps' windows open and close by command even while the tablet is shut, so they are watched every frame.</summary>
    private void OnDraw()
    {
        DrawOverlays(); // first, so the tablet draws over an overlay rather than under it
        mainWindow.TrackAppWindows();
        windowSystem.Draw();
    }

    /// <summary>On-screen overlays live outside the tablet. One that throws is logged once and hidden until its app restarts,
    /// so a drawing bug cannot flood the log every frame.</summary>
    private void DrawOverlays()
    {
        foreach (var app in Apps)
        {
            if (app.Instance is not IKosOverlay overlay || app.OverlayFaulted)
                continue;
            try
            {
                overlay.DrawOverlay();
            }
            catch (Exception ex)
            {
                app.OverlayFaulted = true;
                Log.Error(ex, "{App} overlay threw; hidden until the app is switched off and on", app.Info.Id);
            }
        }
    }

    internal void SetEnabled(AppSlot app, bool on)
    {
        if (on) Config.DisabledApps.Remove(app.Info.Id); else Config.DisabledApps.Add(app.Info.Id);
        PluginInterface.SavePluginConfig(Config);
        if (on) Start(app); else Stop(app);
    }

    internal void Start(AppSlot app)
    {
        if (app.Instance is not null)
            return;

        // Two copies would double every command handler and, for NameplateOffset, fight over the same game memory.
        if (OldPluginLoaded(app.Info.Id))
        {
            app.Status = $"The old {app.Info.Id} plugin is still loaded. Disable it in /xlplugins, then press Retry.";
            return;
        }

        app.OverlayFaulted = false;
        app.Instance = app.Info.Create(PluginInterface); // Create logs the exception and returns null on failure
        app.Status = app.Instance is null ? "Failed to start; the reason is in /xllog." : null;
        if (app.Instance is not null)
            Log.Information("{App} started", app.Info.Id);
    }

    /// <summary>The start-up check misses an old plugin that loads after KosHome (load order, or re-enabled later), so
    /// stop the app then. Dalamud may raise this off the framework thread; stopping touches game state, so marshal.</summary>
    private void OnActivePluginsChanged(IActivePluginsChangedEventArgs args) =>
        Framework.RunOnFrameworkThread(() =>
        {
            if (disposed)
                return;
            try
            {
                foreach (var app in Apps.Where(a => a.Instance is not null && OldPluginLoaded(a.Info.Id)))
                {
                    Stop(app);
                    app.Status = $"Stopped: the old {app.Info.Id} plugin was loaded. Disable it in /xlplugins, then press Retry.";
                    Log.Warning("{App} stopped because the old plugin of the same name loaded", app.Info.Id);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Checking for old plugins failed"); // the returned Task is never observed
            }
        });

    private static bool OldPluginLoaded(string id) =>
        PluginInterface.InstalledPlugins.Any(p => p.InternalName == id && p.IsLoaded);

    internal void Stop(AppSlot app)
    {
        var instance = app.Instance;
        app.Instance = null;
        app.Status = null;
        if (instance is null)
            return;

        try
        {
            instance.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{App} threw while stopping", app.Info.Id);
        }
    }
}

internal sealed class AppSlot(AppInfo info)
{
    public AppInfo Info { get; } = info;

    public IKosApp? Instance { get; set; }

    public string? Status { get; set; }

    /// <summary>The app's overlay threw once; it stays hidden until the app starts again.</summary>
    public bool OverlayFaulted { get; set; }
}
