using ECommons.Logging;
using System.IO;
using System.Reflection;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

public static class YamlConfig
{
    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static T Load<T>(string path) where T : new()
    {
        if (!File.Exists(path))
        {
            var defaultConfig = new T();
            Save(defaultConfig, path);
            return defaultConfig;
        }

        var yaml = File.ReadAllText(path);
        try
        {
            return Deserializer.Deserialize<T>(yaml) ?? new T();
        }
        catch (YamlException ex)
        {
            // 讀不懂就用預設值讓插件照樣載入；原檔先另存，下次存檔蓋掉的只是壞掉的那份。
            var backup = $"{path}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, backup, overwrite: true);
            PluginLog.Warning($"[{typeof(T).Name}] 設定檔讀不懂（{ex.Message}），改用預設值；原檔另存為 {backup}");
            PendingNotice = $"設定檔 {Path.GetFileName(path)} 讀不懂，已改用預設值；原檔另存為 {Path.GetFileName(backup)}。";
            return new T();
        }
    }

    /// <summary>載入時要給使用者看的提示（登入後由插件 Tick 印到聊天欄一次）。</summary>
    public static volatile string? PendingNotice;

    /// <summary>先寫暫存檔、確認寫滿並落盤，再換名取代原檔：寫到一半當掉不會留下半截設定檔。</summary>
    public static void Save<T>(T config, string path)
    {
        var yaml = Serializer.Serialize(config);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Dalamud.Utility.FilesystemUtil.WriteAllTextSafe(path, yaml);
    }

    public static T LoadFromResource<T>(string resourceName) where T : new()
    {
        var assembly = Assembly.GetExecutingAssembly();

        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            PluginLog.Warning($"Could not find embedded resource: {resourceName}");
            return new T();
        }

        using var reader = new StreamReader(stream);
        var yaml = reader.ReadToEnd();

        return Deserializer.Deserialize<T>(yaml) ?? new T();
    }
}
