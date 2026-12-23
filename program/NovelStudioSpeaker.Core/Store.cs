using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NovelStudio.Speaker;

/// <summary>The folders of the program. Data: python, models, cache, logs, worker, settings.json, key.bin.</summary>
public sealed record Folders(string Data, string Install)
{
    public string Python => Path.Combine(Data, "python");
    public string Models => Path.Combine(Data, "models");
    public string Cache => Path.Combine(Data, "cache");
    public string Logs => Path.Combine(Data, "logs");
    public string Worker => Path.Combine(Data, "worker");
    public string SettingsFile => Path.Combine(Data, "settings.json");
    public string KeyFile => Path.Combine(Data, "key.bin");
    public string Exe => Path.Combine(Install, "NovelStudioSpeaker.exe");

    /// <summary>Removes what the program made and nothing else: a folder that still holds something of somebody else stays.</summary>
    public void RemoveData()
    {
        foreach (var folder in new[] { Python, Models, Cache, Logs, Worker })
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        foreach (var file in new[] { SettingsFile, KeyFile }.Where(File.Exists))
            File.Delete(file);
        if (Directory.Exists(Data) && !Directory.EnumerateFileSystemEntries(Data).Any()) Directory.Delete(Data);
    }
}

public sealed class Settings
{
    public string? Address { get; set; }
    public int Port { get; set; }
    public bool Paused { get; set; }
    /// <summary>Start with Windows was switched on once, after the first setup; from then on it is the person's choice.</summary>
    public bool AutostartSet { get; set; }

    public static Settings Load(string file)
    {
        try { return JsonSerializer.Deserialize(File.ReadAllText(file), StoreJson.Default.Settings) ?? new Settings(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new Settings(); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".new", JsonSerializer.Serialize(this, StoreJson.Default.Settings));
        File.Move(file + ".new", file, true);
    }
}

[JsonSerializable(typeof(Settings))]
internal sealed partial class StoreJson : JsonSerializerContext;

/// <summary>How a secret is locked to the Windows user (DPAPI in the program).</summary>
public interface IProtector
{
    byte[] Protect(byte[] plain);
    byte[] Unprotect(byte[] locked);
}

/// <summary>The key of the connected app, encrypted on disk.</summary>
public sealed class KeyStore(string file, IProtector protector)
{
    public string? Read()
    {
        try { return Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(file))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return null; }
    }

    public void Write(string key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, protector.Protect(Encoding.UTF8.GetBytes(key)));
    }

    public void Forget()
    {
        if (File.Exists(file)) File.Delete(file);       // Delete complains when the folder is not there yet
    }
}
