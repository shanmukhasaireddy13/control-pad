using System.Text.Json;
using Microsoft.Win32;

namespace TouchpadEdgeControl;

public enum EdgeSide
{
    Left,
    Right
}

public enum CornerTrigger
{
    TopRight,
    TopLeft
}

public sealed class AppSettings
{
    public bool Enabled { get; set; } = true;
    public bool SwapSides { get; set; } = false; // false: Left=Brightness, Right=Volume
    public double EdgeWidthPercent { get; set; } = 8.0; // 5%, 8%, 12%
    public double Sensitivity { get; set; } = 1.25; // 0.9 (Slow), 1.25 (Normal), 1.75 (Fast)
    public bool FreezeCursorWhileSliding { get; set; } = true;
    public bool UnmuteOnVolumeChange { get; set; } = true;

    public bool ClipboardHistoryEnabled { get; set; } = true;
    public CornerTrigger ClipboardCorner { get; set; } = CornerTrigger.TopRight;
    public int CornerHoldMs { get; set; } = 240;

    public string GetFunctionForSide(EdgeSide side)
    {
        bool isBrightness = SwapSides ? side == EdgeSide.Right : side == EdgeSide.Left;
        return isBrightness ? "Brightness" : "Volume";
    }
}

public static class SettingsStore
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "TouchpadEdgeControl";

    private static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TouchpadEdgeControl");

    private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                {
                    loaded.EdgeWidthPercent = Math.Clamp(loaded.EdgeWidthPercent, 4.0, 20.0);
                    loaded.Sensitivity = Math.Clamp(loaded.Sensitivity, 0.5, 3.0);
                    loaded.CornerHoldMs = Math.Clamp(loaded.CornerHoldMs, 150, 600);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings file is unreadable.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore non-fatal persistence errors.
        }
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppRunName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutoStart(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key == null) return;

        if (enable)
        {
            string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
            key.SetValue(AppRunName, $"\"{exePath}\"");
        }
        else
        {
            key.DeleteValue(AppRunName, throwOnMissingValue: false);
        }
    }
}
