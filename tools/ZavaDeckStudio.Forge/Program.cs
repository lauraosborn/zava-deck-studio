using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Engine;
using ZavaDeckStudio.Core.Pptx;

// Zava Deck Studio template forge — Built by Surface AI Factory.
// Generates the pre-loaded Zava templates and runs offline layout QA. No network, no AI model needed.
//
//   forge templates [outFolder]           create Templates\Zava *.pptx (read-only showcase copies)
//   forge sample <template> <out.pptx>    build a deck with the scripted engine (layout QA)
//   forge samples <templatesFolder> <outFolder>
//   forge validate <file.pptx>            Open XML schema validation
//   forge info <file.pptx>                print what the app reads from a template, and how its layouts fit
//   forge preview <template> <out.pptx>   fill a template with the upload preview slides

var command = args.FirstOrDefault()?.ToLowerInvariant() ?? "help";
try
{
    return command switch
    {
        "templates" => Templates(args.ElementAtOrDefault(1) ?? FindTemplatesFolder()),
        "sample" => await Sample(args[1], args[2], Enum.TryParse<DetailLevel>(args.ElementAtOrDefault(3), true, out var d) ? d : DetailLevel.Balanced, 15),
        "samples" => await Samples(args[1], args[2]),
        "validate" => Validate(args[1]),
        "info" => Info(args[1]),
        "preview" => await Preview(args[1], args[2]),
        _ => Help()
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex}");
    return 1;
}

static int Help()
{
    Console.WriteLine("Zava Deck Studio template forge. Built by Surface AI Factory.");
    Console.WriteLine("  templates [outFolder] | sample <template> <out.pptx> [Light|Balanced|Detailed] | samples <templatesFolder> <outFolder> | validate <pptx> | info <pptx> | preview <template> <out.pptx>");
    return 0;
}

static string FindTemplatesFolder()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ZavaDeckStudio.sln")))
        dir = dir.Parent;
    return Path.Combine(dir?.FullName ?? Environment.CurrentDirectory, "Templates");
}

static int Templates(string folder)
{
    Directory.CreateDirectory(folder);
    var failures = 0;
    foreach (var spec in ZavaTemplateSpec.All)
    {
        var path = Path.Combine(folder, spec.FileName);
        TemplateForge.Create(spec, path);
        failures += Validate(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Console.WriteLine($"Created {path}");
    }
    return failures == 0 ? 0 : 1;
}

static async Task<int> Sample(string templatePath, string output, DetailLevel detail, int slides)
{
    var request = new DeckRequest
    {
        Topic = "On-device AI assistants for Zava store teams",
        Brief = "Pitch to a retail customer: a private, offline assistant on store devices that helps staff answer questions, check stock and onboard faster.",
        SlideCount = slides,
        Audience = Audience.External,
        Detail = detail,
        TemplatePath = templatePath,
        IncludeLocalAiAppendix = true
    };
    var builder = new DeckBuilder(new ScriptedEngine(), _ => { });
    var folder = Path.GetDirectoryName(Path.GetFullPath(output))!;
    var result = await builder.BuildAsync(request, folder, CancellationToken.None);
    if (File.Exists(output))
        File.Delete(output);
    File.Move(result.OutputPath, output);
    Console.WriteLine($"{output}: {result.Plan.Slides.Count} slides, {result.Stats.InferenceCalls} calls, fallbacks {result.Stats.FallbackSlides}");
    return Validate(output);
}

static async Task<int> Samples(string templatesFolder, string outFolder)
{
    Directory.CreateDirectory(outFolder);
    var failures = 0;
    foreach (var template in Directory.EnumerateFiles(templatesFolder, "*.pptx"))
    {
        var name = Path.GetFileNameWithoutExtension(template);
        failures += await Sample(template, Path.Combine(outFolder, $"{name} sample.pptx"), DetailLevel.Balanced, 15);
    }
    return failures == 0 ? 0 : 1;
}

static int Validate(string path)
{
    using var doc = PresentationDocument.Open(path, false);
    var validator = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019);
    var errors = validator.Validate(doc).ToList();
    foreach (var error in errors.Take(25))
        Console.WriteLine($"  [{error.ErrorType}] {error.Part?.Uri} {error.Path?.XPath}: {error.Description}");
    Console.WriteLine(errors.Count == 0 ? $"VALID {Path.GetFileName(path)}" : $"INVALID {Path.GetFileName(path)}: {errors.Count} errors");
    return errors.Count == 0 ? 0 : 1;
}

static int Info(string path)
{
    var info = TemplateInfo.Load(path);
    Console.WriteLine($"Name: {info.Name}  Zava family: {info.IsZavaFamily}  Usable: {info.IsUsable} {info.Error}");
    Console.WriteLine($"Size: {info.AspectLabel}  Masters: {info.MasterCount}  Fonts: {info.MajorFont} / {info.MinorFont}  Sample slides: {info.SampleSlideCount}");
    Console.WriteLine($"Layouts: {string.Join(", ", info.LayoutNames)}");
    foreach (var (kind, layout) in info.LayoutForKind)
        Console.WriteLine($"  {kind,-15} -> {layout,-26} {info.FitForKind.GetValueOrDefault(kind),-10} preview {info.PreviewFor(kind)}");
    foreach (var note in info.Notes)
        Console.WriteLine($"  note: {note}");
    return info.IsUsable ? 0 : 1;
}

static async Task<int> Preview(string templatePath, string output)
{
    var info = TemplateInfo.Load(templatePath);
    if (!info.IsUsable)
    {
        Console.WriteLine($"Not usable: {info.Error}");
        return 1;
    }
    await Task.Run(() => PptxDeckWriter.Write(TemplateShowcase.UploadPreview(info.Name), info, output));
    return Validate(output);
}
