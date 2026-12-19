using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using Pdfmark.Core;

namespace Pdfmark;

/// <summary>A message at the bottom of the window: what was saved, or what went wrong.</summary>
public sealed record Banner(string Text, string? Note = null, IReadOnlyList<string>? Reveal = null, bool IsError = false);

/// <summary>Choices kept between launches, in %LOCALAPPDATA%\Pdfmark\settings.json.</summary>
public sealed class Settings
{
    public string Language { get; set; } = "system";
    public List<string> Recent { get; set; } = [];

    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pdfmark", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception) { }
    }
}

/// <summary>What the whole app shares: the shared files, the text in the chosen language, where the
/// window is, recent files, passwords typed this session, and the busy and banner state.</summary>
public sealed class AppState
{
    public SharedFiles Files { get; }
    public Strings Strings { get; private set; }
    public Settings Settings { get; }
    public string WorkDir { get; }
    readonly Dictionary<string, string> passwords = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"home", "viewer" or a tool id.</summary>
    public string Screen { get; private set; } = "home";
    public string? ViewerFile { get; private set; }
    /// <summary>Files waiting for the tool that is about to open.</summary>
    public List<string> Incoming { get; set; } = [];

    public event Action? ScreenChanged;
    public event Action<Banner?>? BannerChanged;
    public event Action<bool>? BusyChanged;
    public Window? Owner { get; set; }

    public AppState(SharedFiles files)
    {
        Files = files;
        Settings = Settings.Load();
        Strings = new Strings(files.Strings, Resolve(Settings.Language));
        WorkDir = Path.Combine(Path.GetTempPath(), $"Pdfmark-{Environment.ProcessId}");
        Directory.CreateDirectory(WorkDir);
        PdfRender.WorkDir = WorkDir;
        Settings.Recent = Settings.Recent.Where(File.Exists).ToList();
    }

    static string Resolve(string choice) =>
        SharedFiles.Languages.Contains(choice) ? choice
        : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ta" ? "ta" : "en";

    public string T(string key, params (string Name, string Value)[] values) => Strings.T(key, values);

    public string Language
    {
        get => Strings.Language;
        set
        {
            Settings.Language = value;
            Settings.Save();
            Strings = new Strings(Files.Strings, Resolve(value));
            ScreenChanged?.Invoke();
        }
    }

    public void CleanUp()
    {
        try { Directory.Delete(WorkDir, true); } catch (Exception) { }
    }

    public string TempFile(string ext) => Path.Combine(WorkDir, Guid.NewGuid().ToString("N") + "." + ext);

    // Moving around

    public void Go(string screen, IEnumerable<string>? files = null, string? viewerFile = null)
    {
        Incoming = files?.ToList() ?? [];
        Screen = screen;
        ViewerFile = viewerFile;
        BannerChanged?.Invoke(null);
        ScreenChanged?.Invoke();
    }

    /// <summary>Files dropped or opened: one PDF opens to read; pictures go to Pictures to PDF;
    /// several PDFs go to Merge. On a tool's page the tool takes them.</summary>
    public void Open(List<string> paths)
    {
        var pdfs = paths.Where(SharedFiles.IsPdf).ToList();
        var images = paths.Where(Files.IsImage).ToList();
        if (Screen != "home" && Screen != "viewer")
        {
            Incoming = paths;
            ScreenChanged?.Invoke();
            return;
        }
        if (pdfs.Count == 1 && images.Count == 0)
        {
            AddRecent(pdfs[0]);
            Go("viewer", null, pdfs[0]);
        }
        else if (pdfs.Count == 0 && images.Count > 0) Go("imagesToPdf", images);
        else if (pdfs.Count > 0) Go("merge", pdfs.Concat(images));
    }

    public IReadOnlyList<string> Recent => Settings.Recent;

    public void AddRecent(string path)
    {
        Settings.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Settings.Recent.Insert(0, path);
        if (Settings.Recent.Count > 8) Settings.Recent.RemoveRange(8, Settings.Recent.Count - 8);
        Settings.Save();
    }

    public void ClearRecent()
    {
        Settings.Recent.Clear();
        Settings.Save();
    }

    // Dialogs

    public List<string> Choose(bool pdf, bool images, bool multiple)
    {
        var filters = new List<string>();
        if (pdf) filters.Add("PDF|*.pdf");
        if (images) filters.Add(T("tool.imagesToPdf.title") + "|" + string.Join(";", Files.ImageExtensions.Select(e => "*." + e)));
        var dialog = new OpenFileDialog { Filter = string.Join("|", filters), Multiselect = multiple };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames.ToList() : [];
    }

    public string? ChooseFolder(string? start = null)
    {
        var dialog = new OpenFolderDialog();
        if (start != null && Directory.Exists(start)) dialog.InitialDirectory = start;
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    /// <summary>Asks where to save, suggesting a name that doesn't overwrite anything.</summary>
    public string? SaveAs(string suggested, string? nextTo, string extension = "pdf")
    {
        var dir = nextTo != null ? Path.GetDirectoryName(nextTo) : null;
        var existing = dir != null && Directory.Exists(dir) ? Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>() : [];
        var name = Naming.OutputName(suggested, "", extension, existing, ExistingPolicy.Number) ?? suggested;
        var dialog = new SaveFileDialog
        {
            FileName = name,
            Filter = extension == "pdf" ? "PDF|*.pdf" : $"{extension.ToUpperInvariant()}|*.{extension}",
            OverwritePrompt = true,
        };
        if (dir != null) dialog.InitialDirectory = dir;
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string SuggestedName(string original, string tool) =>
        Naming.Stem(Path.GetFileName(original)) + (Files.Find(tool)?.Suffix ?? "") + ".pdf";

    // Passwords

    /// <summary>The password that opens the file: null for files without one, or after the person
    /// typed it. Throws OperationCanceledException when they cancel.</summary>
    public string? Password(string path)
    {
        passwords.TryGetValue(path, out var known);
        var info = PdfInfo.Read(path, known);
        if (!info.NeedsPassword) return known;
        var wrong = false;
        while (true)
        {
            var dialog = new PasswordDialog(this, Path.GetFileName(path), wrong) { Owner = Owner };
            if (dialog.ShowDialog() != true) throw new OperationCanceledException();
            var typed = dialog.Password;
            try
            {
                if (!PdfInfo.Read(path, typed).NeedsPassword)
                {
                    passwords[path] = typed;
                    return typed;
                }
            }
            catch (EngineException) { }
            wrong = true;
        }
    }

    public string? KnownPassword(string path) => passwords.TryGetValue(path, out var p) ? p : null;

    // Messages

    public void Show(Banner banner) => BannerChanged?.Invoke(banner);

    public void ShowError(Exception e)
    {
        if (e is OperationCanceledException) return;
        Show(new Banner(Strings.Error(e), IsError: true));
    }

    public void ShowSaved(IReadOnlyList<string> paths, bool passwordRemoved = false)
    {
        if (paths.Count == 0) return;
        foreach (var p in paths.Where(SharedFiles.IsPdf)) AddRecent(p);
        var text = paths.Count == 1 ? T("common.saved", ("name", Path.GetFileName(paths[0]))) : T("common.savedMany", ("count", paths.Count.ToString()));
        Show(new Banner(text, passwordRemoved ? T("common.passwordRemovedNote") : null, paths));
    }

    public bool Busy { get; private set; }

    /// <summary>Runs a job with the busy bar showing; failures become a banner.</summary>
    public async Task<T?> Work<T>(Func<Task<T>> job)
    {
        Busy = true;
        BusyChanged?.Invoke(true);
        try { return await job(); }
        catch (Exception e)
        {
            ShowError(e);
            return default;
        }
        finally
        {
            Busy = false;
            BusyChanged?.Invoke(false);
        }
    }
}
