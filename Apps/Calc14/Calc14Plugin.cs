using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Windowing;

namespace KosHome.Apps.Calc14;

public sealed class Calc14Plugin : IKosApp
{
    [PluginService] private static IDalamudPluginInterface PluginInterface { get; set; } = null!;
    [PluginService] private static ICommandManager CommandManager { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;
    [PluginService] private static IChatGui ChatGui { get; set; } = null!;

    private const string CommandName = "/calc";
    private const string ConfigId = "Calc14";
    private readonly Calc14Config config;
    private readonly WindowSystem windowSystem;
    private readonly CalculatorWindow calculatorWindow;

    public Calc14Plugin()
    {
        config = AppConfig.Load<Calc14Config>(PluginInterface, ConfigId);
        config.Normalize();
        calculatorWindow = new CalculatorWindow(config, SaveConfig);
        windowSystem = new WindowSystem("Calc14");
        windowSystem.AddWindow(calculatorWindow);


        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the calculator. Usage: /calc [expression] to evaluate inline.",
        });

        Log.Debug("Calc14 loaded");
    }

    public void Dispose()
    {
        CommandManager.RemoveHandler(CommandName);
        calculatorWindow.Dispose();
        windowSystem.RemoveAllWindows();
    }

    /// <summary>Saves after each history change or History tick. A failed write is logged, never thrown into Draw.</summary>
    private void SaveConfig()
    {
        try
        {
            AppConfig.Save(PluginInterface, ConfigId, config);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Calc14: could not save settings");
        }
    }

    public void ToggleMain() => calculatorWindow.Toggle();

    public bool MainOpen => calculatorWindow.IsOpen;

    /// <summary>Drawn inside KosHome's window, not by this app's WindowSystem.</summary>
    public IReadOnlyList<IWindow> Windows => windowSystem.Windows;

    public void OpenSettings() => calculatorWindow.Toggle();

    private void OnCommand(string command, string args)
    {
        args = args.Trim();
        if (args.Length > 0)
        {
            // Printed to the player's own chat log only (IChatGui.Print never sends to a channel).
            if (CalcCommand.TryRun(args, out var line, out var value))
            {
                calculatorWindow.AddHistory(args, value);
                ChatGui.Print($"[Calc14] {line}");
            }
            else
            {
                ChatGui.PrintError($"[Calc14] {line}");
            }
            return;
        }

        calculatorWindow.Toggle();
    }
}
