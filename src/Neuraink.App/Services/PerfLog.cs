using System.Diagnostics;
using System.Text;

namespace Neuraink.App.Services;

/// <summary>
/// The speed check's stopwatch: while it runs, the steps of a job (opening a document …) note when they end, to find
/// what takes the time. Off otherwise (nothing noted, nothing slowed).
/// </summary>
public static class PerfLog
{
    private static Stopwatch? _sw;
    private static readonly StringBuilder Notes = new();

    public static bool On => _sw != null;

    public static void Start() { Notes.Clear(); _lastFrame = -1; _sw = Stopwatch.StartNew(); }

    public static void Mark(string what)
    {
        if (_sw == null) return;
        Notes.Append(what).Append(' ').Append(_sw.ElapsedMilliseconds).Append(" · ");
    }

    /// <summary>A step that took a while on its own: its own time with it.</summary>
    public static void Took(string what, double ms)
    {
        if (_sw == null || ms < 5) return;
        Notes.Append(what).Append(" (").Append(ms.ToString("0")).Append(" ms) at ").Append(_sw.ElapsedMilliseconds).Append(" · ");
    }

    private static long _lastFrame = -1;

    /// <summary>A frame shown: the first, and any that came long after the one before (the screen stood still).</summary>
    public static void Frame()
    {
        if (_sw == null) return;
        long now = _sw.ElapsedMilliseconds;
        if (_lastFrame < 0) Notes.Append("first frame ").Append(now).Append(" · ");
        else if (now - _lastFrame > 100) Notes.Append("screen still ").Append(now - _lastFrame).Append(" ms until ").Append(now).Append(" · ");
        _lastFrame = now;
    }

    public static string Stop()
    {
        var s = Notes.ToString();
        _sw = null;
        Notes.Clear();
        return s;
    }
}
