using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Filee.App.Controls;
using Filee.App.Services;
using Filee.App.ViewModels;
using Filee.App.ViewModels.Pages;
using Filee.App.Views;
using Filee.Core.Formats;
using Filee.Core.Presets;
using Filee.Core.Profiles;
using Filee.Core.Settings;

namespace Filee.App.Tests;

[Collection("Motion")]
public class FieldSwitchTests
{
    private sealed class Fixture : IDisposable
    {
        public UserDataStore Store { get; }
        public LocalizationService Loc { get; }
        public RadialViewModel Vm { get; }
        public RadialWindow Window { get; }
        private readonly List<string> _off;
        private readonly List<Preset> _presets;
        private readonly List<(ToolbarProfile Profile, List<string> Front, List<string>? Back)> _faces;

        public Fixture()
        {
            TestServices.EnsureInitialized("en");
            Store = AppHost.Get<UserDataStore>();
            Loc = AppHost.Get<LocalizationService>();
            _off = [.. Store.Settings.TurnedOffFields];
            _presets = [.. Store.Presets];
            _faces = Store.Profiles.Select(p => (p, p.PresetIds.ToList(), p.BackPresetIds?.ToList())).ToList();
            Store.Settings.TurnedOffFields = [];
            Vm = new RadialViewModel(Store, Loc, AppHost.Get<PresetAvailability>());
            Window = new RadialWindow { DataContext = Vm };
            Window.Show();
        }

        public ToolbarProfile Profile(params string[] files) => Assert.IsType<ToolbarProfile>(ProfileSelector.Select(Store.Profiles, files));

        public Preset Add(string format)
        {
            var preset = new Preset { Id = $"test-field-{format}", Name = format, TargetFormat = format };
            Store.Presets.Add(preset);
            return preset;
        }

        public Preset Group(string name, params string[] children)
        {
            var preset = new Preset { Id = $"test-field-{name}", Name = name, Kind = PresetKind.Group, SubPresetIds = [.. children] };
            Store.Presets.Add(preset);
            return preset;
        }

        public void Load(params string[] files)
        {
            Vm.Load(files, clickMode: true);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(Vm.Items, Window.DonutControl.Items);
        }

        public void Face(IEnumerable<string> ids)
        {
            Dispatcher.UIThread.RunJobs();
            var expected = ids.ToArray();
            Assert.Equal(expected, Vm.Presets.Select(p => p.Id));
            Assert.Equal(expected, Vm.Items.Select(p => p.Id));
            Assert.Equal(expected, Window.DonutControl.Items!.Select(p => p.Id));
        }

        public void Dispose()
        {
            Vm.ResetForDrag();
            Dispatcher.UIThread.RunJobs();
            Window.Close();
            Store.Settings.TurnedOffFields = _off;
            Store.Presets.Clear();
            Store.Presets.AddRange(_presets);
            foreach (var (profile, front, back) in _faces)
                (profile.PresetIds, profile.BackPresetIds) = (front, back);
        }
    }

    [AvaloniaFact]
    public void A_default_slot_of_a_turned_off_field_leaves_the_donut_and_comes_back()
    {
        using var f = new Fixture();
        // No default donut slice targets a switchable field any more, so put a Design one (PSD) on the
        // images donut: turning Design off leaves it out, turning it back on brings it back in place.
        var psd = f.Add("psd");
        var profile = f.Profile("/p/a.jpg");
        profile.PresetIds = ["to-png", psd.Id, "to-jpg"];
        var saved = profile.PresetIds.ToArray();
        f.Load("/p/a.jpg");
        f.Face(saved);
        f.Store.Settings.TurnedOffFields = ["design"];
        f.Load("/p/a.jpg");
        f.Face(["to-png", "to-jpg"]);
        Assert.Equal(saved, profile.PresetIds);
        f.Store.Settings.TurnedOffFields.Clear();
        f.Load("/p/a.jpg");
        f.Face(saved);
    }

    [AvaloniaFact]
    public void Every_slot_of_a_turned_off_field_leaves_and_the_rest_keep_their_order()
    {
        using var f = new Fixture();
        string[] order = ["png", "psd", "jpg", "dds", "webp"];
        var ids = order.Select(format => f.Add(format).Id).ToArray();
        var profile = f.Profile("/p/a.png");
        profile.PresetIds = [.. ids];
        f.Store.Settings.TurnedOffFields = ["design", "game"];
        f.Load("/p/a.png");
        f.Face([ids[0], ids[2], ids[4]]);
        RenderTests.Save(f.Window, "donut-fields-design-game-off.png");
        Assert.Equal(ids, profile.PresetIds);
        f.Store.Settings.TurnedOffFields.Clear();
        f.Load("/p/a.png");
        f.Face(ids);
        RenderTests.Save(f.Window, "donut-fields-design-game-on.png");
    }

    [AvaloniaFact]
    public void User_added_slots_follow_the_switch_on_both_faces()
    {
        using var f = new Fixture();
        var custom = f.Add("psd");
        var dds = f.Add("dds");
        var profile = f.Profile("/p/a.jpg");
        profile.PresetIds = ["to-png", "to-psd", custom.Id];
        // PNG keeps the back usable even when Design and Games outputs are hidden.
        profile.BackPresetIds = ["to-png", dds.Id];
        f.Store.Settings.TurnedOffFields = ["design", "game"];
        f.Load("/p/a.jpg");
        f.Face(["to-png"]);
        Assert.True(f.Vm.ToggleFace());
        f.Face(["to-png"]);
        f.Store.Settings.TurnedOffFields.Clear();
        f.Load("/p/a.jpg");
        f.Face(["to-png", "to-psd", custom.Id]);
        Assert.True(f.Vm.ToggleFace());
        f.Face(["to-png", dds.Id]);
    }

    [AvaloniaFact]
    public void A_format_that_also_belongs_to_a_field_that_is_on_stays()
    {
        using var f = new Fixture();
        // TGA belongs to Image (always on) and Games; DDS to Games only.
        var dds = f.Add("dds");
        f.Profile("/p/a.png").PresetIds = ["to-tga", dds.Id];
        f.Store.Settings.TurnedOffFields = ["game"];
        f.Load("/p/a.png");
        f.Face(["to-tga"]);
    }

    [AvaloniaFact]
    public void Group_children_of_a_turned_off_field_leave_the_ring()
    {
        using var f = new Fixture();
        var png = f.Add("png");
        var jpg = f.Add("jpg");
        var webp = f.Add("webp");
        var psd = f.Add("psd");
        var dds = f.Add("dds");
        var b = f.Group("B", psd.Id, dds.Id);
        var a = f.Group("A", png.Id, psd.Id);
        var c = f.Group("C", "test-missing");
        var d = f.Group("D", jpg.Id, webp.Id);
        Preset[] groups = [b, a, c, d];
        var saved = groups.Select(p => p.SubPresetIds.ToArray()).ToArray();
        f.Profile("/p/a.jpg").PresetIds = groups.Select(p => p.Id).ToList();
        f.Store.Settings.TurnedOffFields = ["design", "game"];
        f.Load("/p/a.jpg");
        f.Face([a.Id, c.Id, d.Id]);
        Assert.Single(f.Window.DonutControl.Items![0].Children!);
        Assert.Same(png, f.Vm.PresetShownAt(0, 0));
        Assert.Null(f.Vm.PresetShownAt(0, 1));
        Assert.Empty(f.Window.DonutControl.Items[1].Children!);
        Assert.Equal(f.Loc["donut.group_empty"], f.Window.DonutControl.Items[1].DisabledReason);
        Assert.Equal(2, f.Window.DonutControl.Items[2].Children!.Count);
        Assert.Same(jpg, f.Vm.PresetShownAt(2, 0));
        Assert.Same(webp, f.Vm.PresetShownAt(2, 1));
        Assert.Same(jpg, f.Vm.PresetAt(2, 0));
        f.Vm.FitToThisDonut();
        var donut = f.Window.DonutControl;
        donut.SetExternalHit(new DonutHit(DonutHitKind.Segment, 0));
        donut.ExpandPendingGroup(); // as after resting on ring A
        RenderTests.Pump();
        RenderTests.Save(f.Window, "donut-fields-groups.png");
        f.Store.Settings.TurnedOffFields.Clear();
        f.Load("/p/a.jpg");
        f.Face(groups.Select(p => p.Id));
        Assert.Same(dds, f.Vm.PresetShownAt(0, 1));
        Assert.Same(psd, f.Vm.PresetShownAt(1, 1));
        for (var i = 0; i < groups.Length; i++)
            Assert.Equal(saved[i], groups[i].SubPresetIds);
    }

    [AvaloniaFact]
    public void Outputs_in_the_dropped_files_fields_stay_in_all_three_cases()
    {
        using var f = new Fixture();
        var psd = f.Add("psd");
        var psb = f.Add("psb");
        var png = f.Add("png");
        var group = f.Group("group", psd.Id, png.Id);
        var profile = f.Profile("/d/a.psd");
        profile.PresetIds = ["to-png", psd.Id, psb.Id, group.Id];
        var saved = profile.PresetIds.ToArray();
        f.Load("/d/a.psd");
        var baseline = f.Vm.Presets.ToArray();
        f.Store.Settings.TurnedOffFields = ["design", "legacy"];
        Assert.False(FormatFields.IsShown("psd", f.Store.Settings.TurnedOffFieldSet()));
        Assert.False(FormatFields.IsShown("psb", f.Store.Settings.TurnedOffFieldSet()));
        f.Load("/d/a.psd");
        var effectiveOff = new HashSet<string>(["legacy"], StringComparer.OrdinalIgnoreCase);
        f.Face(baseline.Where(p => FormatFields.IsShown(p.TargetFormat, effectiveOff)).Select(p => p.Id));
        foreach (var preset in new[] { psd, psb, group })
            Assert.Contains(f.Vm.Items, item => item.Id == preset.Id);
        var shown = Assert.Single(f.Window.DonutControl.Items!, item => item.Id == group.Id);
        Assert.Equal(new[] { psd.Id, png.Id }, shown.Children!.Select(p => p.Id));
        Assert.Equal(saved, profile.PresetIds);
        Assert.Equal(new[] { psd.Id, png.Id }, group.SubPresetIds);
    }

    [AvaloniaFact]
    public void A_new_install_opens_the_design_donut_with_design_conversions()
    {
        using var f = new Fixture();
        f.Store.Settings.TurnedOffFields = FormatFields.All.Where(x => x.CanTurnOff && !x.OnByDefault).Select(x => x.Id).ToList();
        var off = f.Store.Settings.TurnedOffFieldSet();
        var psd = f.Add("psd");
        var psb = f.Add("psb");
        var profile = f.Profile("/d/a.psd");
        Assert.False(profile.IsFallback);
        Assert.Contains("psd", profile.Extensions);
        profile.PresetIds = ["to-png", psd.Id, psb.Id];
        var design = new[] { psd, psb };
        Assert.Contains(design, p => !FormatFields.IsShown(p.TargetFormat, off));
        f.Load("/d/a.psd");
        foreach (var preset in design)
            Assert.Contains(f.Window.DonutControl.Items!, item => item.Id == preset.Id);
        RenderTests.Save(f.Window, "donut-fields-design-new-install.png");
        Assert.Equal(f.Loc.Format("donut.files_same", 1, FormatRegistry.Get("psd").DisplayName), f.Window.DonutControl.CenterTitle);
    }

    [AvaloniaFact]
    public void Several_dropped_files_keep_the_fields_of_every_file()
    {
        using var f = new Fixture();
        var dds = f.Add("dds");
        var profile = f.Profile("/p/a.png", "/p/b.tga");
        Assert.False(profile.IsFallback);
        Assert.Same(f.Profile("/p/a.png"), profile);
        profile.PresetIds.Add(dds.Id);
        f.Store.Settings.TurnedOffFields = ["game"];
        f.Load("/p/a.png", "/p/b.tga");
        Assert.Contains(f.Window.DonutControl.Items!, item => item.Id == dds.Id);
        f.Load("/p/a.png");
        Assert.DoesNotContain(f.Window.DonutControl.Items!, item => item.Id == dds.Id);
    }

    [AvaloniaFact]
    public void The_mixed_donut_keeps_the_fields_of_every_dropped_file()
    {
        using var f = new Fixture();
        f.Store.Settings.TurnedOffFields = FormatFields.All.Where(x => x.CanTurnOff && !x.OnByDefault).Select(x => x.Id).ToList();
        // A PSD (Design), a DOCX (Document) and a DDS (Games): the mixed donut keeps Design and Games
        // outputs although both fields are off by default, and leaves out a Writing one (RST).
        var psd = f.Add("psd");
        var dds = f.Add("dds");
        var rst = f.Add("rst");
        string[] files = ["/m/a.psd", "/m/b.docx", "/m/c.dds"];
        var profile = f.Profile(files);
        Assert.True(profile.IsFallback);
        profile.PresetIds = [psd.Id, dds.Id, rst.Id];
        f.Load(files);
        f.Face([psd.Id, dds.Id]);
        RenderTests.Save(f.Window, "donut-fields-mixed.png");
    }

    [AvaloniaFact]
    public void A_file_of_a_turned_off_field_is_still_recognized()
    {
        using var f = new Fixture();
        f.Store.Settings.TurnedOffFields = ["design"];
        Assert.Equal("psd", FormatRegistry.Detect("/s/a.psd")?.Id);
        Assert.Equal("images", f.Profile("/s/a.psd").Id);
        f.Load("/s/a.psd");
        Assert.Equal(f.Loc.Format("donut.files_same", 1, "PSD"), f.Vm.CenterTitle);
        Assert.Equal(f.Vm.CenterTitle, f.Window.DonutControl.CenterTitle);
    }

    [AvaloniaFact]
    public void The_preset_library_leaves_out_turned_off_fields()
    {
        using var f = new Fixture();
        f.Store.Settings.TurnedOffFields = ["design"];
        var off = f.Store.Settings.TurnedOffFieldSet();
        var page = new PresetsPageViewModel(f.Store, f.Loc, AppHost.Get<WindowService>());
        Assert.All(page.Presets, p => Assert.True(FormatFields.IsShown(p.Preset.TargetFormat, off), p.Preset.Id));
        Assert.Contains(page.Presets, p => p.Preset.Id == "to-tga");
        page.Search = "psd";
        Assert.Empty(page.VisiblePresets);
        Assert.All(page.PlacePresets, p => Assert.True(FormatFields.IsShown(p.Preset.TargetFormat, off)));
        f.Store.Settings.TurnedOffFields.Clear();
        var enabled = new PresetsPageViewModel(f.Store, f.Loc, AppHost.Get<WindowService>());
        Assert.Contains(enabled.Presets, p => p.Preset.Id == "to-psd");
    }

    [AvaloniaFact]
    public void The_editor_target_box_leaves_out_turned_off_fields()
    {
        using var f = new Fixture();
        f.Store.Settings.TurnedOffFields = FormatFields.All.Where(x => x.CanTurnOff && !x.OnByDefault).Select(x => x.Id).ToList();
        var off = f.Store.Settings.TurnedOffFieldSet();
        var page = new PresetsPageViewModel(f.Store, f.Loc, AppHost.Get<WindowService>());
        page.SelectedPreset = page.Presets.Single(p => p.Preset.Id == "to-png");
        var window = new PresetEditorWindow { DataContext = page.Editor, Height = 900 };
        window.Show();
        try
        {
            RenderTests.Pump();
            var box = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "TargetBox");
            var targets = box.Items.OfType<Choice<string>>().Select(c => c.Value).ToList();
            Assert.NotEmpty(targets);
            Assert.All(targets, t => Assert.True(FormatFields.IsShown(t, off), t));
            Assert.Contains("png", targets);
            Assert.Contains("*", targets);
            RenderTests.Save(window, "field-switch-targets.png");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task A_preset_whose_target_is_hidden_keeps_it_through_an_edit()
    {
        using var f = new Fixture();
        f.Store.Settings.TurnedOffFields = ["design"];
        var off = f.Store.Settings.TurnedOffFieldSet();
        var preset = f.Add("psd");
        var editor = new PresetEditorViewModel(preset, f.Loc, off);
        Assert.All(editor.Targets, t => Assert.True(FormatFields.IsShown(t.Value, off), t.Value));
        Assert.DoesNotContain(editor.Targets, t => t.Value is "psd" or "psb" or "xcf");
        var name = FormatRegistry.Get("psd").DisplayName;
        Assert.Equal("psd", editor.Target.Value);
        Assert.Null(editor.TargetSelection);
        Assert.Equal(name, editor.HiddenTarget);
        Assert.Equal(f.Loc.Format("presets.target_hidden", name), editor.HiddenTargetNote);
        editor.Name = "Renamed design";
        Assert.True(editor.Apply());
        Assert.Equal("psd", preset.TargetFormat);

        var window = new PresetEditorWindow { DataContext = editor, Width = 440, Height = 900 };
        window.Show();
        try
        {
            RenderTests.Pump();
            var box = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "TargetBox");
            Assert.DoesNotContain(box.Items.OfType<Choice<string>>(), t => t.Value == "psd");
            Assert.Null(box.SelectedItem);
            Assert.Equal(name, box.PlaceholderText);
            var note = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == editor.HiddenTargetNote);
            Assert.True(note.IsVisible);
            Assert.Equal("psd", editor.Target.Value);
            Assert.True(editor.Apply());
            Assert.Equal("psd", preset.TargetFormat);
            RenderTests.Save(window, "preset-editor-hidden-target.png");
        }
        finally
        {
            window.Close();
        }
        var editing = AppHost.Get<WindowService>().EditPresetAsync(preset, f.Window);
        var popup = Assert.Single(f.Window.OwnedWindows.OfType<PresetEditorWindow>());
        try
        {
            RenderTests.Pump();
            var popupEditor = Assert.IsType<PresetEditorViewModel>(popup.DataContext);
            var box = popup.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "TargetBox");
            Assert.DoesNotContain(box.Items.OfType<Choice<string>>(), t => t.Value == "psd");
            Assert.Null(box.SelectedItem);
            Assert.Equal(name, box.PlaceholderText);
            Assert.Equal("psd", popupEditor.Target.Value);
            RenderTests.Save(popup, "field-switch-hidden-target-popup.png");
        }
        finally
        {
            popup.Close(false);
        }
        Assert.False(await editing.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        var changed = new PresetEditorViewModel(preset, f.Loc, off);
        changed.TargetSelection = changed.Targets.Single(t => t.Value == "png");
        Assert.True(changed.Apply());
        Assert.Equal("png", preset.TargetFormat);
        Assert.Null(changed.HiddenTarget);
        Assert.Null(changed.HiddenTargetNote);
    }
}
