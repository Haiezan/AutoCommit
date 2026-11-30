using System;
using System.IO;
using AutoCommit.Core;
using Xunit;

public class ProjectConfigurationTests
{
    [Theory]
    [InlineData("https://example.test/v1", false, true)]
    [InlineData("http://example.test/v1", false, false)]
    [InlineData("http://example.test/v1", true, true)]
    [InlineData("https://user@example.test/v1", true, false)]
    [InlineData("https://example.test/v1?key=a", true, false)]
    [InlineData("https://example.test/v1#fragment", true, false)]
    public void RequestValidationUsesSameRulesAsSettings(string url, bool allowHttp, bool valid)
    {
        var settings = new ModelSettings { BaseUrl = url, Model = "example", AllowHttp = allowHttp };
        Assert.Equal(valid, CommitGenerator.ValidateSettings(settings, true).Length == 0);
        if (url.StartsWith("http://")) Assert.Empty(CommitGenerator.ValidateSettings(settings, false));
    }

    [Fact]
    public void OversizedConfigurationIsRejectedBeforeParsing()
    {
        var root = Directory.CreateTempSubdirectory("AutoCommit-config-");
        try {
            Directory.CreateDirectory(ProjectConfiguration.Folder(root.FullName));
            File.WriteAllBytes(ProjectConfiguration.ModelPath(root.FullName), new byte[65537]);
            Assert.Throws<InvalidOperationException>(() => ProjectConfiguration.ReadModelText(root.FullName));
        } finally { root.Delete(true); }
    }

    [Fact]
    public void ReadingMissingProjectConfigurationKeepsDirectoryUnchanged()
    {
        var root = Path.Combine(Path.GetTempPath(), "AutoCommit-config-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            var defaults = new ModelSettings { Model = "local-default" };
            Assert.Same(defaults, ProjectConfiguration.LoadOrDefault(root, defaults));
            Assert.False(Directory.Exists(ProjectConfiguration.Folder(root)));
        } finally { Directory.Delete(root); }
    }

    [Fact]
    public void InitializationMigratesRulesAndPreservesExistingProjectEdits()
    {
        var root = Path.Combine(Path.GetTempPath(), "AutoCommit-config-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            File.WriteAllText(Path.Combine(root, ".commit-rules.md"), "原项目规范");
            ProjectConfiguration.Initialize(root, new ModelSettings { Model = "initial" });
            Assert.Equal("原项目规范", File.ReadAllText(ProjectConfiguration.RulesPath(root)));
            ProjectConfiguration.Save(root, new ModelSettings { Model = "project", MaxInputCharacters = 12000 });
            File.WriteAllText(ProjectConfiguration.RulesPath(root), "自定义规范");
            ProjectConfiguration.Initialize(root, new ModelSettings { Model = "other" });
            Assert.Equal("project", ProjectConfiguration.Load(root).Model);
            Assert.Equal(12000, ProjectConfiguration.Load(root).MaxInputCharacters);
            Assert.Equal("自定义规范", File.ReadAllText(ProjectConfiguration.RulesPath(root)));
            Assert.DoesNotContain("ApiKey", File.ReadAllText(ProjectConfiguration.ModelPath(root)), StringComparison.OrdinalIgnoreCase);
        } finally {
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(root));
            Assert.StartsWith("AutoCommit-config-", Path.GetFileName(root));
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InitializationWithoutLegacyRulesUsesCompleteDefault()
    {
        var root = Path.Combine(Path.GetTempPath(), "AutoCommit-config-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try {
            ProjectConfiguration.Initialize(root, new ModelSettings());
            Assert.Equal(DefaultRules.Text, File.ReadAllText(ProjectConfiguration.RulesPath(root)));
            Assert.True(File.Exists(Path.Combine(ProjectConfiguration.Folder(root), ".gitignore")));
        } finally {
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(root));
            Assert.StartsWith("AutoCommit-config-", Path.GetFileName(root));
            Directory.Delete(root, true);
        }
    }
}
