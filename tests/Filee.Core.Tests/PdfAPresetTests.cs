// The "PDF/A" preset (#1367) and the "Sheet Studio" tool are gone (audit konversi 22 Des 2026):
// Verto has no PDF archiver and no spreadsheet renderer, so both promised what they could not do.
// They are out of the built-ins and every donut, an old library loses them (with their slices) in
// settings schema 145, a copy the user renamed stays, and migrating a library saved before either
// existed does not crash looking for a built-in that is no longer shipped.

using Filee.Core.Presets;
using Filee.Core.Settings;

namespace Filee.Core.Tests;

public class PdfAPresetTests
{
    [Fact]
    public void The_orphan_presets_are_not_built_in_and_on_no_donut()
    {
        var presets = BuiltInData.CreatePresets();
        var profiles = BuiltInData.CreateProfiles();

        Assert.DoesNotContain(presets, p => p.Id == BuiltInData.PdfAId);
        Assert.DoesNotContain(presets, p => p.Id == "tool-sheet-studio");
        Assert.DoesNotContain(profiles, p =>
            p.PresetIds.Contains(BuiltInData.PdfAId) || p.BackPresetIds?.Contains(BuiltInData.PdfAId) == true
            || p.PresetIds.Contains("tool-sheet-studio") || p.BackPresetIds?.Contains("tool-sheet-studio") == true);
    }

    [Fact]
    public void An_old_library_loses_both_presets_and_their_slices_but_keeps_a_renamed_copy()
    {
        var presets = BuiltInData.CreatePresets();
        var profiles = BuiltInData.CreateProfiles();
        presets.Add(new Preset
        {
            Id = BuiltInData.PdfAId, NameKey = "preset.pdf_a", TargetFormat = "pdf",
            Document = { PdfA = true }, Output = { FileNamePattern = "{name}_pdfa" },
        });
        presets.Add(new Preset
        {
            Id = "tool-sheet-studio", NameKey = "preset.sheet_studio", TargetFormat = "pdf",
            Kind = PresetKind.Tool, Output = { FileNamePattern = "{name}_prepared" },
        });
        presets.Add(new Preset { Id = "my-pdf-a", Name = "Arsip saya", TargetFormat = "pdf", Document = { PdfA = true } });
        var spreadsheets = profiles.Single(p => p.Id == "spreadsheets");
        spreadsheets.BackPresetIds!.Insert(0, "tool-sheet-studio");

        Assert.True(SettingsMigrations.ApplyToLibrary(144, presets, profiles));

        Assert.DoesNotContain(presets, p => p.Id == BuiltInData.PdfAId);
        Assert.DoesNotContain(presets, p => p.Id == "tool-sheet-studio");
        Assert.Contains(presets, p => p.Id == "my-pdf-a");
        Assert.DoesNotContain(spreadsheets.BackPresetIds!, id => id == "tool-sheet-studio");

        // A library already at the current version is left alone.
        Assert.False(SettingsMigrations.ApplyToLibrary(AppSettings.CurrentSchemaVersion, presets, profiles));
    }

    [Fact]
    public void Migrating_a_library_saved_before_either_preset_existed_does_not_crash()
    {
        // Schema 41 predates Sheet Studio (42) and PDF/A (80): those steps used to add the presets
        // from the built-ins, which no longer contain them.
        var presets = BuiltInData.CreatePresets();
        var profiles = BuiltInData.CreateProfiles();

        SettingsMigrations.ApplyToLibrary(41, presets, profiles);

        Assert.DoesNotContain(presets, p => p.Id == BuiltInData.PdfAId);
        Assert.DoesNotContain(presets, p => p.Id == "tool-sheet-studio");
        Assert.DoesNotContain(profiles, p =>
            p.PresetIds.Contains("tool-sheet-studio") || p.BackPresetIds?.Contains("tool-sheet-studio") == true);
    }
}
