using System;
using System.IO;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    public sealed class JsonSettingsStoreTests : IDisposable
    {
        private readonly string _directory;

        public JsonSettingsStoreTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "aimdpp-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        public void Dispose()
        {
            try { Directory.Delete(_directory, true); } catch (IOException) { }
        }

        private string SettingsPath => Path.Combine(_directory, JsonSettingsStore.FileName);

        [Fact]
        public void Starts_with_defaults_when_there_is_no_file()
        {
            var store = new JsonSettingsStore(_directory);

            Assert.Equal(ThemeMode.FollowNpp, store.Current.Theme);
            Assert.True(store.Current.SyncScroll);
            Assert.False(store.Current.AiEnabled);
            Assert.Equal(PluginSettings.CurrentSchemaVersion, store.Current.SchemaVersion);
            Assert.Equal(new[] { 5, 5, 5, 5 }, store.Current.PdfMarginsMm);
            Assert.False(File.Exists(SettingsPath));
        }

        [Fact]
        public void Update_saves_and_a_new_store_reads_the_same_values()
        {
            var store = new JsonSettingsStore(_directory);
            store.Update(settings =>
            {
                settings.Theme = ThemeMode.Dark;
                settings.CustomCss = "body { color: red; }";
                settings.FileExtensions = "md,markdown";
                settings.PdfMarginsMm = new[] { 10, 20, 30, 40 };
                settings.AiEnabled = true;
            });

            PluginSettings reloaded = new JsonSettingsStore(_directory).Current;

            Assert.Equal(ThemeMode.Dark, reloaded.Theme);
            Assert.Equal("body { color: red; }", reloaded.CustomCss);
            Assert.Equal("md,markdown", reloaded.FileExtensions);
            Assert.Equal(new[] { 10, 20, 30, 40 }, reloaded.PdfMarginsMm);
            Assert.True(reloaded.AiEnabled);
            Assert.False(File.Exists(SettingsPath + ".tmp"));
        }

        [Fact]
        public void Update_raises_Changed_with_the_new_settings()
        {
            var store = new JsonSettingsStore(_directory);
            PluginSettings seen = null;
            store.Changed += settings => seen = settings;

            store.Update(settings => settings.SyncScroll = false);

            Assert.NotNull(seen);
            Assert.False(seen.SyncScroll);
        }

        [Theory]
        [InlineData("{ this is not json")]
        [InlineData("")]
        [InlineData("null")]
        [InlineData("[1,2]")]
        public void A_broken_file_is_backed_up_and_defaults_are_used(string content)
        {
            File.WriteAllText(SettingsPath, content);

            var store = new JsonSettingsStore(_directory);

            Assert.Equal(ThemeMode.FollowNpp, store.Current.Theme);
            Assert.False(File.Exists(SettingsPath));
            Assert.Equal(content, File.ReadAllText(SettingsPath + ".bak"));
        }

        [Fact]
        public void Unknown_fields_are_ignored_and_missing_fields_keep_defaults()
        {
            File.WriteAllText(SettingsPath, "{ \"Theme\": \"Light\", \"SomethingFromTheFuture\": 1 }");

            var store = new JsonSettingsStore(_directory);

            Assert.Equal(ThemeMode.Light, store.Current.Theme);
            Assert.True(store.Current.SyncScroll);
            Assert.True(File.Exists(SettingsPath));
        }

        [Fact]
        public void A_version_1_file_with_the_removed_tab_setting_is_read_and_upgraded()
        {
            // Design Ref: workspace-chat §3.3 — ActiveTab은 없어졌다. 이관 코드 없이 읽을 때 버려진다.
            File.WriteAllText(SettingsPath,
                "{ \"SchemaVersion\": 1, \"ActiveTab\": \"chat\", \"AiEnabled\": true, \"CustomCss\": \"h1{}\" }");

            var store = new JsonSettingsStore(_directory);
            Assert.True(store.Current.AiEnabled);
            Assert.Equal("h1{}", store.Current.CustomCss);
            Assert.Equal("", store.Current.WorkFolder);

            store.Update(settings => settings.SyncScroll = false);

            string saved = File.ReadAllText(SettingsPath);
            Assert.DoesNotContain("ActiveTab", saved);
            Assert.Equal(PluginSettings.CurrentSchemaVersion, new JsonSettingsStore(_directory).Current.SchemaVersion);
            Assert.True(new JsonSettingsStore(_directory).Current.AiEnabled);
        }

        [Fact]
        public void The_work_folder_is_trimmed_but_not_checked_when_read()
        {
            // 폴더가 잠시 없을 수 있다(연결이 끊긴 드라이브). 쓸 수 있는지는 쓸 때 본다. Design Ref: workspace-chat §3.3
            File.WriteAllText(SettingsPath, "{ \"WorkFolder\": \"  Z:\\\\gone\\\\notes  \" }");
            Assert.Equal(@"Z:\gone\notes", new JsonSettingsStore(_directory).Current.WorkFolder);

            File.WriteAllText(SettingsPath, "{ \"WorkFolder\": null }");
            Assert.Equal("", new JsonSettingsStore(_directory).Current.WorkFolder);
        }

        [Fact]
        public void Unusable_values_are_normalized()
        {
            File.WriteAllText(SettingsPath,
                "{ \"PdfMarginsMm\": [1, 2], \"CustomCss\": null, \"Theme\": 99 }");

            PluginSettings settings = new JsonSettingsStore(_directory).Current;

            Assert.Equal(new[] { 5, 5, 5, 5 }, settings.PdfMarginsMm);
            Assert.Equal("", settings.CustomCss);
            Assert.Equal(ThemeMode.FollowNpp, settings.Theme);
        }

        [Fact]
        public void Margins_are_clamped_on_update()
        {
            var store = new JsonSettingsStore(_directory);

            store.Update(settings => settings.PdfMarginsMm = new[] { -5, 500, 10, 0 });

            Assert.Equal(new[] { 0, 100, 10, 0 }, store.Current.PdfMarginsMm);
        }
    }
}
