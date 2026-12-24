using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;

namespace QuanLyHangHoa.Localization;

/// <summary>UI-only language state. Never changes identifiers, user data, the DB or the navigation state.</summary>
public sealed class Localizer : INotifyPropertyChanged
{
    private readonly IReadOnlyDictionary<string, Entry> _keys;
    private readonly IReadOnlyDictionary<string, Entry> _sources;
    private readonly IReadOnlyDictionary<string, Entry> _englishSources;
    private readonly List<MessagePattern> _messagePatterns = new();
    private readonly Dictionary<string, Entry> _display;
    private readonly string? _preferenceFile;
    private string _language;

    internal Localizer(string? preferenceFile, Assembly? assembly = null)
    {
        _preferenceFile = preferenceFile;
        _language = LoadLanguage(preferenceFile);
        var keys = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var sources = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var englishSources = new Dictionary<string, Entry>(StringComparer.Ordinal);
        _display = new Dictionary<string, Entry>(StringComparer.Ordinal);
        assembly ??= typeof(Localizer).Assembly;
        foreach (var name in assembly.GetManifestResourceNames()
                     .Where(n => n.StartsWith("QuanLyHangHoa.Localization.Catalogs.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
                     .OrderBy(n => n, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var catalog = JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream) ?? throw new InvalidDataException($"Empty catalog {name}");
            foreach (var (key, entry) in catalog)
            {
                if (string.IsNullOrEmpty(entry.Vietnamese) || string.IsNullOrEmpty(entry.English))
                    throw new InvalidDataException($"Missing translations for {key}");
                keys.Add(key, entry);
                sources.TryAdd(entry.Vietnamese, entry);
                englishSources.TryAdd(entry.English, entry);
                if (key.StartsWith("error.", StringComparison.Ordinal))
                {
                    AddPattern(entry.Vietnamese, entry);
                    AddPattern(entry.English, entry);
                }
                // Explicitly curated entries with the raw ID as key. This is used only by opt-in display bindings.
                if (key.StartsWith("display.", StringComparison.Ordinal))
                    _display.Add(key.Substring("display.".Length), entry);
            }
        }
        _keys = keys;
        _sources = sources;
        _englishSources = englishSources;
        _messagePatterns.Sort((a, b) => b.LiteralLength.CompareTo(a.LiteralLength));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;
    public string Language
    {
        get => _language;
        set
        {
            if (value is not ("vi" or "en") || value == _language) return;
            _language = value;
            SaveLanguage(_preferenceFile, value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    public CultureInfo DisplayCulture => CultureInfo.GetCultureInfo(Language == "en" ? "en-US" : "vi-VN");
    public string this[string key] => _keys.TryGetValue(key, out var entry) ? Choose(entry) : key;
    public string Translate(string source) => _sources.TryGetValue(source, out var entry) || _englishSources.TryGetValue(source, out entry) ? Choose(entry) : source;
    public string Display(object? value)
    {
        if (value is null || value == DependencyProperty.UnsetValue) return string.Empty;
        var raw = value.ToString() ?? string.Empty;
        return _display.TryGetValue(raw, out var entry) ? Choose(entry) : Translate(raw);
    }
    private static readonly Regex Placeholder = new(@"(?<!\{)\{(\d+)(?:[^{}]*)\}(?!\})", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(30));
    private sealed record MessagePattern(Regex Pattern, Entry Entry, int LiteralLength);
    private void AddPattern(string source, Entry entry)
    {
        var fields = Placeholder.Matches(source);
        if (fields.Count == 0) return;
        var body = "\\A";
        int cursor = 0;
        int literalLength = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match field in fields)
        {
            var literal = source[cursor..field.Index];
            body += Regex.Escape(literal);
            literalLength += literal.Length;
            var id = field.Groups[1].Value;
            body += seen.Add(id) ? $"(?<arg{id}>[\\s\\S]*?)" : $"\\k<arg{id}>";
            cursor = field.Index + field.Length;
        }
        body += Regex.Escape(source[cursor..]) + "\\z";
        literalLength += source.Length - cursor;
        // Reject completely generic patterns such as {0} (would match arbitrary user data).
        if (literalLength < 6) return;
        _messagePatterns.Add(new MessagePattern(new Regex(body, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(30)), entry, literalLength));
    }
    public string Message(string source)
    {
        if (_sources.TryGetValue(source, out var exact) || _englishSources.TryGetValue(source, out exact)) return Choose(exact);
        // Only catalog entries explicitly marked error.* may reconstruct a composite message.
        // Captured values are inserted literally, never translated or parsed as another format string.
        if (source.Length > 4096) return source;
        foreach (var item in _messagePatterns)
        {
            try
            {
                var match = item.Pattern.Match(source);
                if (!match.Success) continue;
                return Placeholder.Replace(Choose(item.Entry), p =>
                {
                    var group = match.Groups["arg" + p.Groups[1].Value];
                    return group.Success ? group.Value : p.Value;
                });
            }
            catch (RegexMatchTimeoutException) { }
        }
        return source;
    }
    private string Choose(Entry entry) => Language == "en" ? entry.English : entry.Vietnamese;
    private static string LoadLanguage(string? file)
    {
        try { return file is not null && File.Exists(file) && File.ReadAllText(file).Trim() == "en" ? "en" : "vi"; }
        catch (IOException) { return "vi"; }
        catch (UnauthorizedAccessException) { return "vi"; }
    }
    private static void SaveLanguage(string? file, string language)
    {
        if (file is null) return;
        var temp = file + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(temp, language);
            File.Move(temp, file, overwrite: true);
        }
        catch (IOException) { /* preference storage is best effort; the current session remains usable */ }
        catch (UnauthorizedAccessException) { }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private sealed record Entry([property: JsonPropertyName("vi")] string Vietnamese,
                                [property: JsonPropertyName("en")] string English);
}

public static class Loc
{
    public static Localizer Current { get; internal set; } = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WarePro", "language.txt"));
    public static event EventHandler? LanguageChanged
    {
        add => Current.LanguageChanged += value;
        remove => Current.LanguageChanged -= value;
    }
    public static void ObserveLanguage(EventHandler<PropertyChangedEventArgs> handler) => PropertyChangedEventManager.AddHandler(Current, handler, nameof(Localizer.Language));
    public static string T(string source) => Current.Translate(source);
    public static string Format(string source, params object?[] args) => string.Format(Current.DisplayCulture, T(source), args);
    public static string Display(object? value) => Current.Display(value);
    public static string Message(string source) => Current.Message(source);
}
