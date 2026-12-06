using System.Windows.Input;
using Neuraink.Core;

namespace Neuraink.App.Services;

/// <summary>
/// The keys of the tools, like Illustrator's Edit ▸ Keyboard Shortcuts: each tool has a default key (V, P, B …, none for some
/// Shape tools) and the user can give it another one in Settings. A key is written "Shift+Oem3" (modifiers, then the key's
/// name); Ctrl stays for the menus' shortcuts.
/// </summary>
public static class ToolKeys
{
    public sealed record ToolKey(string Id, string TitleKey, string Default);

    public static readonly ToolKey[] Tools =
    [
        new("select", "ToolName.select", "V"),
        new("pen", "ToolName.pen", "P"),
        new("brush", "ToolName.brush", "B"),
        new("curvature", "ToolName.curvature", "Shift+Oem3"),
        new("scissors", "ToolName.scissors", "C"),
        new("knife", "ToolName.knife", "K"),
        new("artboard", "ToolName.artboard", "Shift+O"),
        new("eyedropper", "ToolName.eyedropper", "I"),
        new(ShapeBuilder.Rectangle, "ToolName.rectangle", "M"),
        new(ShapeBuilder.Rounded, "ToolName.rounded", ""),
        new(ShapeBuilder.Ellipse, "ToolName.ellipse", "L"),
        new(ShapeBuilder.Polygon, "ToolName.polygon", ""),
        new(ShapeBuilder.Star, "ToolName.star", ""),
    ];

    /// <summary>Keys the studio uses for something else (they cannot be given to a tool).</summary>
    private static readonly HashSet<Key> Reserved =
    [
        Key.X, Key.S, Key.Space, Key.Enter, Key.Escape, Key.Back, Key.Delete, Key.Tab,
        Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.D7, Key.D8,
        Key.NumPad1, Key.NumPad2, Key.NumPad3, Key.NumPad4, Key.NumPad5, Key.NumPad6, Key.NumPad7, Key.NumPad8,
        Key.OemOpenBrackets, Key.OemCloseBrackets, Key.Left, Key.Right, Key.Up, Key.Down, Key.F2,
    ];

    private static readonly HashSet<Key> Modifiers =
    [
        Key.LeftShift, Key.RightShift, Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.LWin, Key.RWin, Key.System,
        Key.CapsLock, Key.NumLock,
    ];

    public static string Default(string id) => Tools.FirstOrDefault(t => t.Id == id)?.Default ?? "";

    /// <summary>The key of a tool (the user's, else the default; "" = none).</summary>
    public static string Get(AppSettings s, string id) => s.ToolKeys.TryGetValue(id, out var k) ? k ?? "" : Default(id);

    /// <summary>The tool a key press starts (null: none).</summary>
    public static string? ToolFor(AppSettings s, string gesture) =>
        gesture.Length == 0 ? null : Tools.FirstOrDefault(t => Get(s, t.Id) == gesture)?.Id;

    /// <summary>A key press as text: "Shift+Alt+M" (null for a modifier alone, or with Ctrl).</summary>
    public static string? Gesture(Key key, ModifierKeys mods)
    {
        if (Modifiers.Contains(key) || (mods & ModifierKeys.Control) != 0) return null;
        return ((mods & ModifierKeys.Shift) != 0 ? "Shift+" : "") + ((mods & ModifierKeys.Alt) != 0 ? "Alt+" : "") + key;
    }

    public static bool IsReserved(Key key) => Reserved.Contains(key);

    /// <summary>How a key reads: "Shift+~", "M", "—" for none.</summary>
    public static string Display(string gesture)
    {
        if (string.IsNullOrEmpty(gesture)) return "—";
        var parts = gesture.Split('+');
        var key = parts[^1];
        key = key switch
        {
            "Oem3" => "~", "OemMinus" => "-", "OemPlus" => "=", "Oem5" => "\\", "Oem1" => ";", "Oem7" => "'", "OemComma" => ",",
            "OemPeriod" => ".", "Oem2" => "/", "D0" => "0", "D9" => "9",
            _ => key,
        };
        return string.Join("+", parts[..^1].Append(key));
    }

    /// <summary>Gives a tool a key ("" = none). Returns the tool that had it (it loses it), or null.</summary>
    public static string? Assign(AppSettings s, string id, string gesture)
    {
        string? other = gesture.Length == 0 ? null : Tools.FirstOrDefault(t => t.Id != id && Get(s, t.Id) == gesture)?.Id;
        if (other != null) s.ToolKeys[other] = "";
        if (gesture == Default(id)) s.ToolKeys.Remove(id); else s.ToolKeys[id] = gesture;
        return other;
    }
}
