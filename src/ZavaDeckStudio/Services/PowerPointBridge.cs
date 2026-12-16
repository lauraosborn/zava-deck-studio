using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZavaDeckStudio.Services;

/// <summary>
/// Opens decks and templates in PowerPoint, and renders slide thumbnails with PowerPoint when it is installed.
/// Files are opened read-only and without a window for rendering, and nothing is saved back.
/// </summary>
public static class PowerPointBridge
{
    public static bool IsInstalled => Type.GetTypeFromProgID("PowerPoint.Application") is not null;

    public static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Write($"Could not open {path}: {ex.Message}");
            throw;
        }
    }

    public static void ShowInFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Write($"Could not show {path}: {ex.Message}");
        }
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Write($"Could not open {folder}: {ex.Message}");
        }
    }

    /// <summary>Exports every slide as PNG on a dedicated STA thread. Returns an empty list if PowerPoint is unavailable.</summary>
    public static Task<IReadOnlyList<string>> RenderThumbnailsAsync(string pptxPath, int width = 960, int maxSlides = int.MaxValue, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!IsInstalled)
        {
            tcs.SetResult(Array.Empty<string>());
            return tcs.Task;
        }

        var thread = new Thread(() =>
        {
            try
            {
                tcs.TrySetResult(Render(pptxPath, width, maxSlides, ct));
            }
            catch (Exception ex)
            {
                AppLog.Write($"Thumbnail render failed: {ex.Message}");
                tcs.TrySetResult(Array.Empty<string>());
            }
        }) { IsBackground = true, Name = "PowerPoint thumbnails" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static IReadOnlyList<string> Render(string pptxPath, int width, int maxSlides, CancellationToken ct)
    {
        var folder = Path.Combine(AppPaths.Thumbnails, $"{Path.GetFileNameWithoutExtension(pptxPath).GetHashCode():X8}-{DateTime.Now:HHmmss}");
        Directory.CreateDirectory(folder);
        var results = new List<string>();

        dynamic? app = null;
        dynamic? pres = null;
        var startedEmpty = false;
        try
        {
            app = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application")!)!;
            startedEmpty = (int)app.Presentations.Count == 0;
            // Open(FileName, ReadOnly, Untitled, WithWindow)
            pres = app.Presentations.Open(Path.GetFullPath(pptxPath), -1, 0, 0);
            int count = Math.Min((int)pres.Slides.Count, maxSlides);
            // Keep the slide's own shape (16:9, 4:3 and so on).
            double slideW = pres.PageSetup.SlideWidth, slideH = pres.PageSetup.SlideHeight;
            var height = slideW > 0 ? (int)Math.Round(width * slideH / slideW) : width * 9 / 16;
            for (var i = 1; i <= count; i++)
            {
                if (ct.IsCancellationRequested)
                    break;
                var target = Path.Combine(folder, $"slide-{i:00}.png");
                pres.Slides.Item(i).Export(target, "PNG", width, height);
                results.Add(target);
            }
        }
        finally
        {
            try
            {
                pres?.Close();
                if (pres is not null)
                    Marshal.ReleaseComObject(pres);
                if (app is not null)
                {
                    if (startedEmpty && (int)app.Presentations.Count == 0)
                        app.Quit();
                    Marshal.ReleaseComObject(app);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write($"PowerPoint clean-up: {ex.Message}");
            }
        }
        return results;
    }
}
