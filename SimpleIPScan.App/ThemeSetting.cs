using System.IO;
using System.Windows;

namespace SimpleIPScan.App;

public enum Theme
{
    System,
    Light,
    Dark,
}

/// <summary>Applies the theme and remembers the choice between runs.</summary>
public static class ThemeSetting
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleIPScan", "theme.txt");

    public static Theme Load()
    {
        try
        {
            return Enum.TryParse<Theme>(File.ReadAllText(FilePath), out var theme) && Enum.IsDefined(theme)
                ? theme
                : Theme.System;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Theme.System;
        }
    }

    public static void Save(Theme theme)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, theme.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The theme still applies to this run, so this is not worth interrupting for.
        }
    }

    public static void Apply(Theme theme) =>
        Application.Current.ThemeMode = theme switch
        {
            Theme.Light => ThemeMode.Light,
            Theme.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
}
