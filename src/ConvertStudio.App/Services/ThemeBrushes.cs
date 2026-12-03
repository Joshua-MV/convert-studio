using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ConvertStudio.Services;

/// <summary>
/// Looks up a palette brush for the theme an element actually shows. Needed for brushes assigned from code:
/// the user can choose a theme that differs from Windows, and Application.Current.Resources follows Windows.
/// </summary>
public static class ThemeBrushes
{
    public static Brush Get(string key, ElementTheme actualTheme)
    {
        var theme = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast ? "HighContrast"
            : actualTheme == ElementTheme.Dark ? "Dark" : "Light";
        foreach (var d in Application.Current.Resources.MergedDictionaries)
            if (d.ThemeDictionaries.TryGetValue(theme, out var td) && td is ResourceDictionary rd
                && rd.TryGetValue(key, out var value) && value is Brush brush)
                return brush;
        return (Brush)Application.Current.Resources[key];
    }
}
