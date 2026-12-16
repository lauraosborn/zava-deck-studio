using System.Diagnostics;
using System.Text.Json;

namespace ZavaDeckStudio.Services;

/// <summary>
/// Detects the NPU and GPU and stores inference telemetry locally (never sent anywhere).
/// NPUs (Intel AI Boost, Qualcomm Hexagon, AMD Ryzen AI) register under the ComputeAccelerator device class.
/// </summary>
public sealed class NpuTelemetryService
{
    private readonly string _logPath;
    private bool _detected;

    public NpuTelemetryService(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);
        _logPath = Path.Combine(logDirectory, $"telemetry_{DateTime.UtcNow:yyyyMMdd}.jsonl");
    }

    public bool NpuDetected { get; private set; }
    public bool NpuAccessible { get; private set; }
    public string NpuName { get; private set; } = "No NPU detected";
    public string GpuName { get; private set; } = "GPU";
    public string CpuName { get; private set; } = "CPU";

    public async Task DetectNpuAsync()
    {
        if (_detected)
            return;
        await Task.Run(() =>
        {
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher(
                           "SELECT Name, Status FROM Win32_PnPEntity WHERE PNPClass = 'ComputeAccelerator'"))
                {
                    foreach (var device in searcher.Get())
                    {
                        NpuName = device["Name"]?.ToString() ?? "NPU";
                        NpuDetected = true;
                        NpuAccessible = string.Equals(device["Status"]?.ToString(), "OK", StringComparison.OrdinalIgnoreCase);
                        break;
                    }
                }
                using (var gpu = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                {
                    foreach (var g in gpu.Get())
                    {
                        var name = g["Name"]?.ToString()?.Trim();
                        if (!string.IsNullOrEmpty(name) && !name.Contains("NPU", StringComparison.OrdinalIgnoreCase))
                        {
                            GpuName = name;
                            break;
                        }
                    }
                }
                using (var cpu = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
                {
                    foreach (var p in cpu.Get())
                    {
                        CpuName = p["Name"]?.ToString()?.Trim() ?? CpuName;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write($"Hardware detection failed: {ex.Message}");
            }
        });
        _detected = true;
    }

    public void RecordInference(string modelId, string device, double latencyMs, int tokens, double tokensPerSecond, double firstTokenMs)
    {
        try
        {
            var record = new
            {
                Timestamp = DateTime.UtcNow,
                ModelId = modelId,
                Device = device,
                LatencyMs = Math.Round(latencyMs),
                Tokens = tokens,
                TokensPerSecond = Math.Round(tokensPerSecond, 1),
                FirstTokenMs = Math.Round(firstTokenMs)
            };
            File.AppendAllText(_logPath, JsonSerializer.Serialize(record) + Environment.NewLine);
        }
        catch
        {
            // Telemetry must never break the demo.
        }
    }
}

/// <summary>
/// Live NPU and GPU utilisation from the Windows "GPU Engine" performance counters, the same source
/// Task Manager uses. The NPU is the adapter that exposes only compute engines; the GPU figure is this
/// app's own use of its busiest GPU engine.
/// </summary>
public sealed class UtilisationMonitor
{
    private const string Category = "GPU Engine";
    private const string Counter = "Utilization Percentage";
    private readonly string _pidTag = $"pid_{Environment.ProcessId}_";
    private Dictionary<string, CounterSample> _previous = new();
    private string? _npuLuid;
    private DateTime _lastLuidScan = DateTime.MinValue;

    public double NpuPercent { get; private set; }
    public double GpuPercent { get; private set; }
    public double PeakNpu { get; private set; }
    public double PeakGpu { get; private set; }
    public bool Available { get; private set; } = true;

    public void ResetPeaks() => PeakNpu = PeakGpu = 0;

    public void Sample()
    {
        if (!Available)
            return;
        try
        {
            var data = new PerformanceCounterCategory(Category).ReadCategory();
            var counter = data[Counter];
            if (counter is null)
            {
                Available = false;
                return;
            }
            var instances = counter.Values.Cast<InstanceData>().ToList();
            if (DateTime.UtcNow - _lastLuidScan > TimeSpan.FromSeconds(30))
            {
                _npuLuid = FindNpuLuid(instances.Select(i => i.InstanceName));
                _lastLuidScan = DateTime.UtcNow;
            }

            var current = new Dictionary<string, CounterSample>();
            double npu = 0;
            var gpuEngines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var instance in instances)
            {
                var name = instance.InstanceName;
                var isNpu = _npuLuid is not null && name.Contains(_npuLuid, StringComparison.OrdinalIgnoreCase);
                var isOurs = name.StartsWith(_pidTag, StringComparison.OrdinalIgnoreCase);
                if (!isNpu && !isOurs)
                    continue;
                current[name] = instance.Sample;
                if (!_previous.TryGetValue(name, out var prev))
                    continue;
                var value = CounterSample.Calculate(prev, instance.Sample);
                if (isNpu)
                {
                    npu += value;
                }
                else
                {
                    var engine = EngineKey(name);
                    gpuEngines[engine] = gpuEngines.GetValueOrDefault(engine) + value;
                }
            }
            _previous = current;
            NpuPercent = Math.Clamp(npu, 0, 100);
            GpuPercent = Math.Clamp(gpuEngines.Count > 0 ? gpuEngines.Values.Max() : 0, 0, 100);
            PeakNpu = Math.Max(PeakNpu, NpuPercent);
            PeakGpu = Math.Max(PeakGpu, GpuPercent);
        }
        catch
        {
            Available = false;
        }
    }

    private static string EngineKey(string name)
    {
        var luid = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        var eng = name.IndexOf("_eng_", StringComparison.OrdinalIgnoreCase);
        return luid >= 0 && eng > luid ? name[luid..] : name;
    }

    private static string? FindNpuLuid(IEnumerable<string> instances)
    {
        var engines = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in instances)
        {
            var luidStart = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            var engStart = name.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
            if (luidStart < 0 || engStart < 0)
                continue;
            var luidEnd = name.IndexOf("_phys", luidStart, StringComparison.OrdinalIgnoreCase);
            if (luidEnd < 0)
                continue;
            var luid = name[luidStart..luidEnd];
            var engine = name[(engStart + 8)..].Trim();
            if (!engines.TryGetValue(luid, out var set))
                engines[luid] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (engine.Length > 0)
                set.Add(engine);
        }
        return engines
            .Where(kv => kv.Value.Count > 0 && kv.Value.All(e => e.Equals("compute", StringComparison.OrdinalIgnoreCase)))
            .Select(kv => kv.Key)
            .FirstOrDefault();
    }
}
