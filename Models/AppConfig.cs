using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoDuck.Models;

public enum DuckActionMode
{
    DuckVolume = 0,
    PauseMedia = 1
}

public sealed class AppConfig
{
    public bool Enabled { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DuckActionMode ActionMode { get; set; } = DuckActionMode.DuckVolume;

    public bool FallbackToDuckWhenNoSmtc { get; set; } = true;

    public List<string> TriggerProcesses { get; set; } = new()
    {
        "aviutl",
        "aviutl2",
        "resolve",
        "yukkurimoviemaker"
    };

    public List<string> ExcludedProcesses { get; set; } = new()
    {
        "discord",
        "line",
        "zoom"
    };

    /// <summary>
    /// 元の音量に対する倍率（0.0〜1.0）。例: 0.15 は元の音量の15%まで下げる。
    /// </summary>
    public float DuckVolumeRatio { get; set; } = 0.15f;

    /// <summary>
    /// 音が出ていると判定するピーク音量の閾値（0.0005〜0.5）。
    /// </summary>
    public float PeakThreshold { get; set; } = 0.005f;

    /// <summary>
    /// ピーク音量だけでなくセッション状態がActiveのときも発音中とみなすか。
    /// </summary>
    public bool UseSessionActiveForTrigger { get; set; } = false;

    /// <summary>
    /// 発音を検知してから実際に制御を始めるまでの待機時間（ミリ秒）。
    /// </summary>
    public int AttackDelayMs { get; set; } = 0;

    /// <summary>
    /// 音が止まってから元の音量・再生状態へ戻すまでの待機時間（ミリ秒）。
    /// </summary>
    public int ReleaseHoldMs { get; set; } = 1500;

    /// <summary>
    /// 音量を下げるときのフェード時間（ミリ秒）。
    /// </summary>
    public int FadeDownMs { get; set; } = 120;

    /// <summary>
    /// 音量を戻すときのフェード時間（ミリ秒）。
    /// </summary>
    public int FadeUpMs { get; set; } = 450;

    /// <summary>
    /// Windowsシステム音を制御対象から外すか。
    /// </summary>
    public bool IgnoreSystemSounds { get; set; } = true;

    /// <summary>
    /// Windowsサインイン時に自動起動するか。
    /// </summary>
    public bool RunAtStartup { get; set; } = false;

    public AppConfig Clone()
    {
        var json = JsonSerializer.Serialize(this);
        return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
    }

    public void Normalize()
    {
        TriggerProcesses = NormalizeList(TriggerProcesses);
        ExcludedProcesses = NormalizeList(ExcludedProcesses);
        DuckVolumeRatio = Math.Clamp(DuckVolumeRatio, 0f, 1f);
        PeakThreshold = Math.Clamp(PeakThreshold, 0.0005f, 0.5f);
        AttackDelayMs = Math.Clamp(AttackDelayMs, 0, 2000);
        ReleaseHoldMs = Math.Clamp(ReleaseHoldMs, 100, 10000);
        FadeDownMs = Math.Clamp(FadeDownMs, 0, 2000);
        FadeUpMs = Math.Clamp(FadeUpMs, 0, 3000);
    }

    public static string NormalizeProcessName(string name)
    {
        var trimmed = name.Trim().ToLowerInvariant();
        if (trimmed.EndsWith(".exe", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^4];
        }
        return trimmed;
    }

    private static List<string> NormalizeList(IEnumerable<string>? items)
    {
        if (items is null) return new List<string>();
        return items
            .Select(NormalizeProcessName)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public static class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnryoJidoChoseiKun");

    private static string LegacyConfigFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoDuck", "config.json");

    public static string ConfigFilePath => Path.Combine(AppDataDirectory, "config.json");

    public static AppConfig Load()
    {
        try
        {
            var pathToRead = File.Exists(ConfigFilePath)
                ? ConfigFilePath
                : (File.Exists(LegacyConfigFilePath) ? LegacyConfigFilePath : null);

            if (pathToRead is not null)
            {
                var json = File.ReadAllText(pathToRead);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch
        {
            // 読み込みに失敗した場合は初期設定を使用する
        }

        var defaults = new AppConfig();
        defaults.Normalize();
        return defaults;
    }

    public static void Save(AppConfig config)
    {
        config.Normalize();
        Directory.CreateDirectory(AppDataDirectory);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigFilePath, json);
    }
}
