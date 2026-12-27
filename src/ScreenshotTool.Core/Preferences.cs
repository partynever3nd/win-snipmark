using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ScreenshotTool.Core;

public sealed class Preferences
{
    public string CaptureKey { get; set; } = "Alt+A";
    public string OcrKey { get; set; } = "Alt+Q";
    public string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ScreenshotTool");
    public string Pattern { get; set; } = "Screenshot_{date}_{time}";
    public string Format { get; set; } = "PNG";
    public bool AutoCopy { get; set; } = true;
    public bool Magnifier { get; set; } = true;
    public bool Glass { get; set; } = true;
    public bool Animate { get; set; } = true;
    public bool LowResourceMode { get; set; } = true;
    public bool CheckForUpdates { get; set; }
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }
    public string Ink { get; set; } = "#FFFF4D52";
    public double PenWidth { get; set; } = 5;
    public List<string> History { get; set; } = [];
    public Preferences Clone() => (Preferences)MemberwiseClone();

    public string FileStem(DateTime at)
    {
        var name = Pattern.Trim().Replace("{date}", at.ToString("yyyyMMdd"))
            .Replace("{time}", at.ToString("HHmmss")).Replace("{ms}", at.ToString("fff"));
        if (name.Length is 0 or > 150 || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('{') || name.Contains('}'))
            throw new ArgumentException("文件名无效。可使用 {date}、{time}、{ms}。");
        return name;
    }

    public void Record(string file)
    {
        History.RemoveAll(p => string.Equals(p, file, StringComparison.OrdinalIgnoreCase));
        History.Insert(0, file);
    }
}

public sealed class PreferenceStore(string path)
{
    public Preferences Read()
    {
        if (!File.Exists(path)) return new();
        var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new();
        p.History ??= [];
        p.History = p.History.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        return p;
    }

    public void Write(Preferences p)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(p, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
    }
}
