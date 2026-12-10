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
            Assert.Equal(PluginSettings.ViewerTab, store.Current.ActiveTab);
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
                settings.ActiveTab = PluginSettings.ChatTab;
            });

            PluginSettings reloaded = new JsonSettingsStore(_directory).Current;

            Assert.Equal(ThemeMode.Dark, reloaded.Theme);
            Assert.Equal("body { color: red; }", reloaded.CustomCss);
            Assert.Equal("md,markdown", reloaded.FileExtensions);
            Assert.Equal(new[] { 10, 20, 30, 40 }, reloaded.PdfMarginsMm);
            Assert.True(reloaded.AiEnabled);
            Assert.Equal(PluginSettings.ChatTab, reloaded.ActiveTab);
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
        public void Unusable_values_are_normalized()
        {
            File.WriteAllText(SettingsPath,
                "{ \"ActiveTab\": \"nope\", \"PdfMarginsMm\": [1, 2], \"CustomCss\": null, \"Theme\": 99 }");

            PluginSettings settings = new JsonSettingsStore(_directory).Current;

            Assert.Equal(PluginSettings.ViewerTab, settings.ActiveTab);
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
