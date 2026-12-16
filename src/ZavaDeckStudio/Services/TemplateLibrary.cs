using System.Security.Cryptography;
using ZavaDeckStudio.Core.Pptx;

namespace ZavaDeckStudio.Services;

public sealed record TemplateImport(TemplateInfo? Template, string? Error, bool AlreadyAdded = false);

/// <summary>
/// Your own templates. An uploaded template is checked, then copied into Templates\My templates next to the Zava
/// templates, so it keeps working if the original is moved or edited. The original file is never changed.
/// Previews are rendered by PowerPoint (read-only) from a short sample deck written with the template.
/// </summary>
public static class TemplateLibrary
{
    public static readonly string[] Extensions = { ".pptx", ".potx" };

    public static string Folder => AppPaths.MyTemplates;

    private static string PreviewFolder => Path.Combine(Folder, "Previews");

    public static IReadOnlyList<string> List() =>
        Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder)
                .Where(IsSupported)
                .OrderBy(File.GetCreationTimeUtc)
                .ToList()
            : Array.Empty<string>();

    public static bool IsSupported(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static bool IsMine(string path) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static TemplateInfo Load(string path) => TemplateInfo.Load(path);

    public static Task<TemplateImport> ImportAsync(string source) => Task.Run(() => Import(source));

    private static TemplateImport Import(string source)
    {
        try
        {
            if (!File.Exists(source))
                return new(null, "The file could not be found.");
            var ext = Path.GetExtension(source).ToLowerInvariant();
            if (ext is ".ppt" or ".pot" or ".pps")
                return new(null, "This is an older PowerPoint file. Open it in PowerPoint and save it as a .pptx (or .potx) first.");
            if (ext is ".pptm" or ".potm" or ".ppsm")
                return new(null, "Macro-enabled files aren't supported. Save a copy as .pptx (or .potx) without macros.");
            if (ext is ".thmx")
                return new(null, "Theme files only hold colours and fonts. Apply the theme in PowerPoint and save it as a .pptx or .potx.");
            if (!IsSupported(source))
                return new(null, "Choose a PowerPoint template: a .pptx or .potx file.");

            var probe = TemplateInfo.Load(source);
            if (!probe.IsUsable)
                return new(null, probe.Error ?? "The template could not be read.");

            Directory.CreateDirectory(Folder);
            var hash = Hash(source);
            foreach (var existing in List())
            {
                if (new FileInfo(existing).Length == new FileInfo(source).Length && Hash(existing) == hash)
                    return new(TemplateInfo.Load(existing), null, AlreadyAdded: true);
            }

            var target = UniquePath(Path.GetFileNameWithoutExtension(source), ext);
            File.Copy(source, target);
            File.SetAttributes(target, FileAttributes.Normal);
            File.SetCreationTimeUtc(target, DateTime.UtcNow);
            AppLog.Write($"Template uploaded: {source} -> {target}");
            return new(TemplateInfo.Load(target), null);
        }
        catch (IOException ex)
        {
            return new(null, $"The file couldn't be copied ({ex.Message}). If it's open in PowerPoint, close it and try again.");
        }
        catch (UnauthorizedAccessException)
        {
            return new(null, "Zava Deck Studio doesn't have permission to read that file.");
        }
        catch (Exception ex)
        {
            AppLog.Write($"Template upload failed: {ex}");
            return new(null, ex.Message);
        }
    }

    public static void Remove(TemplateInfo template)
    {
        if (!IsMine(template.Path))
            throw new InvalidOperationException("Only templates you uploaded can be removed.");
        DeletePreviews(template.Path);
        File.SetAttributes(template.Path, FileAttributes.Normal);
        File.Delete(template.Path);
        AppLog.Write($"Template removed: {template.Path}");
    }

    public static bool HasPreviews(TemplateInfo template) => template.PreviewImagePath is { } p && File.Exists(p);

    /// <summary>
    /// Writes a short sample deck with the template, renders it with PowerPoint and stores the slides as the
    /// template's previews. Returns the reloaded template, or the same one if PowerPoint is not available.
    /// </summary>
    public static async Task<TemplateInfo> RenderPreviewsAsync(TemplateInfo template)
    {
        if (!PowerPointBridge.IsInstalled || !template.IsUsable)
            return template;
        var deck = Path.Combine(AppPaths.Thumbnails, $"preview-{Guid.NewGuid():N}.pptx");
        try
        {
            await Task.Run(() => PptxDeckWriter.Write(TemplateShowcase.UploadPreview(template.Name), template, deck));
            var images = await PowerPointBridge.RenderThumbnailsAsync(deck, 1280);
            if (images.Count == 0)
                return template;

            Directory.CreateDirectory(PreviewFolder);
            DeletePreviews(template.Path);
            var stem = Path.GetFileNameWithoutExtension(template.Path);
            for (var i = 0; i < images.Count; i++)
                File.Copy(images[i], Path.Combine(PreviewFolder, $"{stem}-{i + 1:00}.png"), true);
            File.Copy(images[0], Path.Combine(PreviewFolder, $"{stem}.png"), true);
            return TemplateInfo.Load(template.Path);
        }
        catch (Exception ex)
        {
            AppLog.Write($"Preview render failed for {template.Name}: {ex.Message}");
            return template;
        }
        finally
        {
            try { File.Delete(deck); } catch { }
        }
    }

    private static void DeletePreviews(string templatePath)
    {
        if (!Directory.Exists(PreviewFolder))
            return;
        var stem = Path.GetFileNameWithoutExtension(templatePath);
        foreach (var file in Directory.EnumerateFiles(PreviewFolder, $"{stem}*.png"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name == stem || (name.Length == stem.Length + 3 && name.StartsWith(stem + "-", StringComparison.OrdinalIgnoreCase)))
                try { File.Delete(file); } catch { }
        }
    }

    private static string UniquePath(string stem, string ext)
    {
        var clean = new string(stem.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c).ToArray()).Trim();
        if (clean.Length == 0)
            clean = "My template";
        var path = Path.Combine(Folder, clean + ext);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(Folder, $"{clean} ({i}){ext}");
        return path;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
