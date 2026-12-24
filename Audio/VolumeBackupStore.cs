using System.IO;
using System.Text.Json;
using AutoDuck.Models;

namespace AutoDuck.Audio;

public static class VolumeBackupStore
{
    private static readonly string RecoveryPath = Path.Combine(ConfigStore.AppDataDirectory, "recovery.json");

    public static void SaveBackup(Dictionary<string, float> originalVolumes)
    {
        try
        {
            if (originalVolumes.Count == 0)
            {
                ClearBackup();
                return;
            }

            Directory.CreateDirectory(ConfigStore.AppDataDirectory);
            var json = JsonSerializer.Serialize(originalVolumes);
            File.WriteAllText(RecoveryPath, json);
        }
        catch
        {
            // バックアップ保存失敗時は動作を継続する
        }
    }

    public static Dictionary<string, float> LoadBackup()
    {
        try
        {
            if (!File.Exists(RecoveryPath)) return new Dictionary<string, float>();
            var json = File.ReadAllText(RecoveryPath);
            return JsonSerializer.Deserialize<Dictionary<string, float>>(json) ?? new Dictionary<string, float>();
        }
        catch
        {
            return new Dictionary<string, float>();
        }
    }

    public static void ClearBackup()
    {
        try
        {
            if (File.Exists(RecoveryPath))
            {
                File.Delete(RecoveryPath);
            }
        }
        catch
        {
            // 削除失敗時は次回起動時に再処理する
        }
    }
}
