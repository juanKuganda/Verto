using System.Text.Json;
using Filee.Core.Presets;
using Filee.Core.Profiles;
using Filee.Core.Settings;

namespace Filee.Core.Tests;

// Importing a bundle file someone handed over, and what clearing the history leaves on disk.
// The bundle is not this PC's own library file: destructive output choices, a sender's folder,
// a PDF password and a built-in preset's id must not come in with it, and the file itself is bounded.
public partial class UserDataStoreTests
{
    private static string WriteBundle(string folder, PresetBundle bundle)
    {
        var path = Path.Combine(folder, "bundle.json");
        File.WriteAllText(path, JsonSerializer.Serialize(bundle, FileeJsonContext.Default.PresetBundle));
        return path;
    }

    [Fact]
    public void Import_strips_destructive_output_choices_a_folder_and_a_password()
    {
        using var dir = new TempDir();
        var store = new UserDataStore(dir.Path);
        store.Load();
        var bundle = WriteBundle(dir.Path, new PresetBundle
        {
            Presets =
            [
                new Preset
                {
                    Id = "shared-convert", Name = "Shared", TargetFormat = "pdf", Gallery = "gallery-entry",
                    Pdf = { Password = "secret" },
                    Output =
                    {
                        Location = OutputLocation.CustomFolder,
                        CustomFolder = @"C:\Users\Someone\Documents",
                        KeepFoldersFrom = @"C:\Users\Someone",
                        Conflict = ConflictPolicy.Overwrite,
                        ReplaceOriginal = true,
                        TrashOriginalAfterConvert = true,
                        MoveInsteadOfCopy = true,
                        BrowserSaveFolder = true,
                    },
                },
                new Preset
                {
                    Id = "shared-copy", Name = "Copy", TargetFormat = Preset.CopyTarget,
                    Kind = PresetKind.CopyToFolder,
                    Output =
                    {
                        Location = OutputLocation.CustomFolder,
                        CustomFolder = @"\\server\share",
                        Conflict = ConflictPolicy.Overwrite,
                        MoveInsteadOfCopy = true,
                        BrowserSaveFolder = true,
                    },
                },
            ],
        });

        store.Import(bundle);

        var convert = store.FindPreset("shared-convert")!;
        Assert.Equal(OutputLocation.SameFolder, convert.Output.Location);
        Assert.Equal("", convert.Output.CustomFolder);
        Assert.Equal("", convert.Output.KeepFoldersFrom);
        Assert.Equal(ConflictPolicy.Rename, convert.Output.Conflict);
        Assert.False(convert.Output.ReplaceOriginal);
        Assert.False(convert.Output.TrashOriginalAfterConvert);
        Assert.False(convert.Output.MoveInsteadOfCopy);
        Assert.False(convert.Output.BrowserSaveFolder);
        Assert.Equal("", convert.Pdf.Password);
        Assert.True(convert.Pdf.PasswordLeftOut);
        Assert.Null(convert.Gallery);

        // Copy to folder keeps its kind, but with no destination: the user picks one before it can run.
        var copy = store.FindPreset("shared-copy")!;
        Assert.True(copy.IsCopyToFolder);
        Assert.Equal(OutputLocation.CustomFolder, copy.Output.Location);
        Assert.Equal("", copy.Output.CustomFolder);
        Assert.Equal(ConflictPolicy.Rename, copy.Output.Conflict);
        Assert.False(copy.Output.MoveInsteadOfCopy);
        Assert.False(copy.Output.BrowserSaveFolder);

        // And nothing of it was saved to the library file either.
        var saved = File.ReadAllText(Path.Combine(dir.Path, "presets.json"));
        Assert.DoesNotContain("Someone", saved);
        Assert.DoesNotContain("secret", saved);
    }

    [Fact]
    public void Import_never_redefines_a_built_in_preset_it_arrives_as_a_copy()
    {
        using var dir = new TempDir();
        var store = new UserDataStore(dir.Path);
        store.Load();
        var builtIn = store.FindPreset("to-png")!;
        var builtInName = builtIn.Name;
        var builtInQuality = builtIn.Image.Quality;
        var bundle = WriteBundle(dir.Path, new PresetBundle
        {
            Presets =
            [
                new Preset { Id = "to-png", Name = "Hijacked", TargetFormat = "png", Image = { Quality = 1 } },
                new Preset
                {
                    Id = "my-group", Name = "Group", TargetFormat = Preset.GroupTarget,
                    Kind = PresetKind.Group, SubPresetIds = ["to-png"],
                },
            ],
            Profiles =
            [
                new ToolbarProfile
                {
                    Id = "mine", Name = "Mine", Extensions = ["xyz"],
                    PresetIds = ["to-png"], BackPresetIds = ["to-png"],
                },
            ],
        });

        store.Import(bundle);

        // The built-in every donut already points at is untouched; the imported one is a copy beside it,
        // and the references inside the bundle follow it to the copy.
        Assert.Equal(builtInName, store.FindPreset("to-png")!.Name);
        Assert.Equal(builtInQuality, store.FindPreset("to-png")!.Image.Quality);
        Assert.Equal("Hijacked", store.FindPreset("to-png-imported")!.Name);
        Assert.Equal(["to-png-imported"], store.FindPreset("my-group")!.SubPresetIds);
        var mine = store.Profiles.Single(p => p.Id == "mine");
        Assert.Equal(["to-png-imported"], mine.PresetIds);
        Assert.Equal(["to-png-imported"], mine.BackPresetIds);

        // Importing the same bundle again makes the next copy, never overwrites the first one.
        store.Import(bundle);
        Assert.NotNull(store.FindPreset("to-png-imported"));
        Assert.NotNull(store.FindPreset("to-png-imported-2"));
        Assert.Equal(["to-png-imported-2"], store.Profiles.Single(p => p.Id == "mine").PresetIds);
    }

    [Fact]
    public void A_bundle_file_is_bounded_in_size_and_in_how_much_it_holds()
    {
        using var dir = new TempDir();
        var oversized = Path.Combine(dir.Path, "oversized.json");
        File.WriteAllBytes(oversized, new byte[UserDataStore.MaxImportBundleBytes + 1]);
        Assert.Throws<InvalidDataException>(() => UserDataStore.ReadBundle(oversized));

        var manyPresets = WriteBundle(dir.Path, new PresetBundle
        {
            Presets = Enumerable.Range(0, UserDataStore.MaxImportPresets + 1)
                .Select(i => new Preset { Id = $"preset-{i}", TargetFormat = "png" }).ToList(),
        });
        Assert.Throws<InvalidDataException>(() => UserDataStore.ReadBundle(manyPresets));

        var manyProfiles = WriteBundle(dir.Path, new PresetBundle
        {
            Profiles = Enumerable.Range(0, UserDataStore.MaxImportProfiles + 1)
                .Select(i => new ToolbarProfile { Id = $"profile-{i}" }).ToList(),
        });
        Assert.Throws<InvalidDataException>(() => UserDataStore.ReadBundle(manyProfiles));
    }

    [Fact]
    public void A_hand_written_bundle_with_nulls_imports_as_empty_parts()
    {
        using var dir = new TempDir();
        var store = new UserDataStore(dir.Path);
        store.Load();
        var path = Path.Combine(dir.Path, "bundle.json");
        File.WriteAllText(path,
            """{"presets":[{"id":"bare","targetFormat":"png","image":null,"pdf":null,"output":null}],"profiles":null}""");

        store.Import(path);

        var bare = store.FindPreset("bare")!;
        Assert.Equal("", bare.Output.CustomFolder);
        Assert.Equal("", bare.Pdf.Password);

        File.WriteAllText(path, """{"presets":null,"profiles":null}""");
        Assert.Equal(BundleParts.None, UserDataStore.PartsOf(UserDataStore.ReadBundle(path)));
    }

    [Fact]
    public void Clearing_or_removing_history_leaves_no_backup_of_it()
    {
        using var dir = new TempDir();
        var backup = Path.Combine(dir.Path, "history.json.bak");
        var store = new UserDataStore(dir.Path);
        store.Load();
        var a = new Filee.Core.History.HistoryEntry { JobId = "a" };
        store.AddHistory(a);
        store.AddHistory(new Filee.Core.History.HistoryEntry { JobId = "b" });
        Assert.False(File.Exists(backup)); // history is written without a last-good backup

        // A backup an older version left, holding the entry being removed, goes with the removal.
        File.WriteAllText(backup, """[{"jobId":"a"}]""");
        Assert.True(store.RemoveHistory(a));
        Assert.False(File.Exists(backup));

        File.WriteAllText(backup, """[{"jobId":"b"}]""");
        store.ClearHistory();
        Assert.False(File.Exists(backup));
        Assert.DoesNotContain("\"b\"", File.ReadAllText(Path.Combine(dir.Path, "history.json")));
    }

    [Fact]
    public void Loading_deletes_a_stale_history_backup_but_keeps_the_history()
    {
        using var dir = new TempDir();
        var store = new UserDataStore(dir.Path);
        store.Load();
        store.AddHistory(new Filee.Core.History.HistoryEntry { JobId = "kept" });
        var backup = Path.Combine(dir.Path, "history.json.bak");
        File.WriteAllText(backup, """[{"jobId":"cleared-long-ago"}]""");

        var again = new UserDataStore(dir.Path);
        again.Load();

        Assert.False(File.Exists(backup));
        Assert.Equal(["kept"], again.History.Select(e => e.JobId));
    }

    [Fact]
    public void Timestamped_broken_copies_are_pruned_to_the_newest_three()
    {
        using var dir = new TempDir();
        for (var i = 1; i <= 5; i++)
            File.WriteAllText(Path.Combine(dir.Path, $"settings.json.broken-2020010{i}-000000-000-1"), "{old");
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{corrupt");

        new UserDataStore(dir.Path).Load();

        var copies = Directory.GetFiles(dir.Path, "settings.json.broken-*-*");
        Assert.Equal(3, copies.Length);
        Assert.True(File.Exists(Path.Combine(dir.Path, "settings.json.broken"))); // the latest one stays
        Assert.False(File.Exists(Path.Combine(dir.Path, "settings.json.broken-20200101-000000-000-1")));
        Assert.False(File.Exists(Path.Combine(dir.Path, "settings.json.broken-20200102-000000-000-1")));
        Assert.False(File.Exists(Path.Combine(dir.Path, "settings.json.broken-20200103-000000-000-1")));
    }
}
