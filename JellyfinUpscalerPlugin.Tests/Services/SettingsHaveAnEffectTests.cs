using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>
    /// A third of all settings once did nothing: they were stored, exported and documented, but no
    /// code read them. A setting needs a reader outside of backup and restore.
    /// </summary>
    public class SettingsHaveAnEffectTests
    {
        [Fact]
        public void EverySettingIsReadByTheCode()
        {
            var root = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (!File.Exists(Path.Combine(root!.FullName, "JellyfinUpscalerPlugin.csproj"))) root = root.Parent;

            var code = string.Join('\n', new[] { "Controllers", "Models", "ScheduledTasks", "Services" }
                .SelectMany(folder => Directory.GetFiles(Path.Combine(root.FullName, folder), "*.cs"))
                .Append(Path.Combine(root.FullName, "Plugin.cs"))
                .Where(file => Path.GetFileName(file) != "SettingsTransfer.cs")
                .Select(File.ReadAllText));

            var unread = typeof(PluginConfiguration)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(setting => setting.Name)
                .Where(name => !Regex.IsMatch(code, $@"(?i:config|configuration)(?:!|\?)?\.{name}\b(?!\s*=[^=])"));

            string.Join(", ", unread).Should().BeEmpty("a setting without a reader promises something the plugin does not do");
        }
    }
}
