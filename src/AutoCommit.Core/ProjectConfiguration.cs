using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace AutoCommit.Core;

public static class ProjectConfiguration
{
    public static string Folder(string root) => Path.Combine(root, ".auto");
    public static string RulesPath(string root) => Path.Combine(Folder(root), "commit-rules.md");
    public static string ModelPath(string root) => Path.Combine(Folder(root), "model.json");

    public static void Initialize(string root, ModelSettings defaults)
    {
        Directory.CreateDirectory(Folder(root));
        WriteIfMissing(ModelPath(root), JsonConvert.SerializeObject(defaults, Formatting.Indented));
        var legacy = Path.Combine(root, ".commit-rules.md");
        if (!File.Exists(RulesPath(root))) {
            if (File.Exists(legacy) && new FileInfo(legacy).Length > 65536)
                throw new InvalidOperationException("旧提交规范超过 64KB，请缩小文件后重试。");
            WriteIfMissing(RulesPath(root), File.Exists(legacy) ? File.ReadAllText(legacy) : DefaultRules.Text);
        }
        WriteIfMissing(Path.Combine(Folder(root), ".gitignore"), "# Local secrets must not be shared\n*.local.*\n*.key\n*.dat\n");
        WriteIfMissing(Path.Combine(Folder(root), "README.md"),
            "# AutoCommit 项目配置\n\n- model.json：模型地址、名称、HTTP 开关和输入字符预算，可通过插件设置保存。支持思考开关的模型可在文件中设置 EnableThinking。API Key 只在本机保存。\n" +
            "- commit-rules.md：项目提交规范，可编辑并纳入版本控制。\n" +
            "- API Key：在插件设置中填写，按 Windows 用户加密保存在本机，不写入项目。\n" +
            "- 切换电脑或用户后需重新填写 Key；同一服务地址默认使用本机共享 Key，也可设置项目专用 Key 或选择不发送 Key。\n" +
            "- 支持 Git 和 TFVC；TFVC 需在 Visual Studio 的 Team Explorer 中连接并映射工作区。\n");
    }

    public static ModelSettings Load(string root)
    {
        return ParseModel(ReadModelText(root));
    }

    public static string? TryReadModelText(string root)
    {
        try { return ReadModelText(root); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public static string ReadModelText(string root)
    {
        var path = ModelPath(root);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > 65536) throw new InvalidOperationException("模型配置超过 64KB，请缩小文件后重读：" + path);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    public static ModelSettings ParseModel(string json)
    {
        return JsonConvert.DeserializeObject<ModelSettings>(json)
            ?? throw new InvalidOperationException(".auto/model.json 不是有效的模型配置。");
    }

    public static ModelSettings LoadOrDefault(string root, ModelSettings defaults) =>
        File.Exists(ModelPath(root)) ? Load(root) : defaults;

    public static void Save(string root, ModelSettings settings)
    {
        Directory.CreateDirectory(Folder(root));
        File.WriteAllText(ModelPath(root), JsonConvert.SerializeObject(settings, Formatting.Indented), new UTF8Encoding(false));
    }

    private static void WriteIfMissing(string path, string content)
    {
        if (File.Exists(path)) return;
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(content);
    }
}
