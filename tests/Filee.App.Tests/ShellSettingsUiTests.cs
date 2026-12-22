// Shell, settings and empty-state fixes: plain path arguments, the Verto orange accent, honest integration
// switches, and buttons that disable themselves when there is nothing for them to do.

using Avalonia.Headless.XUnit;
using Filee.App.Services;
using Filee.App.ViewModels.Pages;
using Filee.Core.Localization;
using Filee.Core.Platform;
using Filee.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace Filee.App.Tests;

public sealed class ShellSettingsUiTests
{
    private sealed class Texts : ILocalizer
    {
        public string Language => "en";
        public string this[string key] => key;
        public string Format(string key, params object[] args) => key;
        public event EventHandler? LanguageChanged { add { } remove { } }
    }

    private static UserDataStore TempStore()
    {
        var store = new UserDataStore(Directory.CreateTempSubdirectory("verto-shell-ui-").FullName);
        store.Load();
        return store;
    }

    [Fact]
    public void Plain_file_and_folder_arguments_are_a_conversion_request()
    {
        var dir = Directory.CreateTempSubdirectory("verto-plain-args-");
        try
        {
            var file = Path.Combine(dir.FullName, "photo.png");
            File.WriteAllText(file, "x");
            // "Open with" and dragging onto the exe pass paths only, no --convert.
            var parsed = CommandLine.Parse([file, dir.FullName]);
            Assert.Equal([Path.GetFullPath(file), Path.GetFullPath(dir.FullName)], parsed.ConvertFiles);
            Assert.False(parsed.Clean);
            // Unknown options and paths that do not exist are still ignored.
            Assert.Empty(CommandLine.Parse(["--from-the-future", Path.Combine(dir.FullName, "missing.png")]).ConvertFiles);
            // --clean still applies to the plain paths after it.
            var clean = CommandLine.Parse(["--clean", file]);
            Assert.True(clean.Clean);
            Assert.Equal([Path.GetFullPath(file)], clean.ConvertFiles);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void The_default_accent_is_verto_orange_and_the_first_swatch()
    {
        Assert.Equal("#FF4D00", SoftPalette.DefaultAccent);
        Assert.Equal(SoftPalette.DefaultAccent, ThemeService.Swatches[0]);
    }

    [AvaloniaFact]
    public void Theme_preview_slices_are_common_formats()
    {
        TestServices.EnsureInitialized("en");
        using var vm = new ThemePageViewModel(TempStore(), AppHost.Get<ILocalizer>(), new NullPlatformServices());
        var labels = vm.PreviewItems.Select(i => i.Label).ToList();
        Assert.Contains("DOCX", labels);
        Assert.Contains("XLSX", labels);
        Assert.DoesNotContain("HWPX", labels);
    }

    [AvaloniaFact]
    public void General_switches_are_disabled_when_registration_is_off()
    {
        TestServices.EnsureInitialized("en");
        var integration = new SystemIntegrationService(new NullPlatformServices(), new Texts(),
            NullLogger<SystemIntegrationService>.Instance)
        {
            RegistrationEnabled = false,
            SeparateDataDirectory = false,
            ExecutablePath = Path.Combine(Path.GetTempPath(), "Verto.exe"),
        };
        using var vm = new GeneralPageViewModel(TempStore(), new Texts(), new NullPlatformServices(),
            NullLogger<GeneralPageViewModel>.Instance, integration);
        Assert.False(vm.CanChangeSystemIntegration);
        Assert.False(vm.CanAddModernMenu);
        Assert.False(vm.CanRemoveModernMenu);
        Assert.Equal("general.integration_disabled_build", vm.IntegrationMessage);
        Assert.False(vm.HasHistory);
        Assert.False(vm.ClearHistoryCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void General_switches_are_disabled_with_a_separate_data_folder()
    {
        TestServices.EnsureInitialized("en");
        var integration = new SystemIntegrationService(new NullPlatformServices(), new Texts(),
            NullLogger<SystemIntegrationService>.Instance)
        {
            RegistrationEnabled = true,
            SeparateDataDirectory = true,
            ExecutablePath = Path.Combine(Path.GetTempPath(), "Verto.exe"),
        };
        using var vm = new GeneralPageViewModel(TempStore(), new Texts(), new NullPlatformServices(),
            NullLogger<GeneralPageViewModel>.Instance, integration);
        Assert.False(vm.CanChangeSystemIntegration);
        Assert.Equal("general.integration_separate_data", vm.IntegrationMessage);
    }

    [AvaloniaFact]
    public void Preset_buttons_need_a_selection_and_search_says_when_nothing_matches()
    {
        TestServices.EnsureInitialized("en");
        var vm = new PresetsPageViewModel(TempStore(), AppHost.Get<ILocalizer>(), AppHost.Get<WindowService>());
        vm.SelectedPreset = null;
        Assert.False(vm.DuplicateCommand.CanExecute(null));
        Assert.False(vm.DeleteCommand.CanExecute(null));
        Assert.False(vm.ShowNoSearchResults);
        vm.Search = "zzz-no-such-preset";
        Assert.True(vm.ShowNoSearchResults);
        vm.Search = "";
        Assert.False(vm.ShowNoSearchResults);
    }

    [AvaloniaFact]
    public void Triggers_page_knows_when_it_is_empty()
    {
        TestServices.EnsureInitialized("en");
        var store = TempStore();
        store.Settings.Triggers.Clear();
        using var vm = new TriggersPageViewModel(store, new Texts(), new NullPlatformServices());
        Assert.False(vm.HasGestures);
        vm.AddCommand.Execute(null);
        Assert.True(vm.HasGestures);
    }
}
