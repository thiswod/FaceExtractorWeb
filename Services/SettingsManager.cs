using System.Text.Json;
using FaceExtractorWeb.Models;

namespace FaceExtractorWeb.Services;

public class SettingsManager
{
    private readonly string _filePath;
    private SettingsDto _settings;

    public SettingsManager(string settingsDir)
    {
        _filePath = Path.Combine(settingsDir, "settings.json");
        _settings = Load();
    }

    private SettingsDto Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                return JsonSerializer.Deserialize<SettingsDto>(json) ?? new SettingsDto();
            }
        }
        catch { }

        return new SettingsDto
        {
            OutputDir = Path.Combine(Directory.GetCurrentDirectory(), "output"),
        };
    }

    public SettingsDto GetSettings() => _settings;

    public void UpdateSettings(SettingsDto dto)
    {
        _settings = dto;
        Save();
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (dir != null) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_filePath, json);
        }
        catch { }
    }
}
