// A copy of an optional engine the user already has (Settings → Engines → "Use my copy…") is found from the program
// they picked, wins over Filee's download, and is refused when its folder lacks a program the engine needs.

using Filee.Engines.Infrastructure;

namespace Filee.Engines.Tests;

[Collection("EngineEnvironment")] // OwnCopies is process-wide
public sealed class OwnCopyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("filee-own-").FullName;

    public void Dispose()
    {
        EngineEnvironment.OwnCopies = new Dictionary<string, string>();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private string Program(string relative)
    {
        var path = Path.Combine(_folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x4D, 0x5A]);
        return path;
    }

    [Fact]
    public void The_users_own_copy_wins_over_filees_download()
    {
        // Ghostscript is the one external program Verto still takes from the user or the PC; FFmpeg
        // went with the Fase 1 scope cut.
        var ghostscript = Program(Path.Combine("ghostscript", "bin", EngineEnvironment.ProgramName("gswin64c.exe")));

        EngineEnvironment.OwnCopies = new Dictionary<string, string>
        {
            ["ghostscript"] = Path.Combine(_folder, "ghostscript"), // the install folder: its bin\ is found
        };

        Assert.Equal(Path.GetDirectoryName(ghostscript), EngineEnvironment.OwnCopyFolder("ghostscript"));
    }

    [Fact]
    public void A_folder_without_the_program_is_not_used()
    {
        var other = Program(Path.Combine("tools", EngineEnvironment.ProgramName("other.exe")));

        Assert.Null(EngineEnvironment.FolderWithPrograms("ghostscript", other));
        EngineEnvironment.OwnCopies = new Dictionary<string, string> { ["ghostscript"] = other };
        Assert.Null(EngineEnvironment.OwnCopyFolder("ghostscript"));
    }

}

/// <summary>Runs alone: while OwnCopies points at fake programs, no other engine test may convert.</summary>
[CollectionDefinition("EngineEnvironment", DisableParallelization = true)]
public sealed class EngineEnvironmentCollection;

[Collection("EngineEnvironment")] // changes PATH and the system-copy cache
public sealed class SystemCopyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("filee-path-").FullName;
    private readonly string? _path = Environment.GetEnvironmentVariable("PATH");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _path);
        EngineEnvironment.ForgetSystemCopies();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    [Fact]
    public void A_tool_on_the_path_is_found_when_filee_has_no_copy()
    {
        File.WriteAllBytes(Path.Combine(_folder, EngineEnvironment.ProgramName("gswin64c.exe")), [0x4D, 0x5A]);
        Environment.SetEnvironmentVariable("PATH", _folder + Path.PathSeparator + _path);
        EngineEnvironment.ForgetSystemCopies();

        Assert.Equal(_folder, EngineEnvironment.SystemCopyFolder("ghostscript"));
        Assert.Equal(Path.Combine(_folder, EngineEnvironment.ProgramName("gswin64c.exe")), EngineEnvironment.SystemProgram("ghostscript", "gswin64c.exe"));
    }


    [Theory]
    [InlineData("ffmpeg", "ffmpeg version 7.1.1-full_build-www.gyan.dev Copyright (c) 2000-2025", "7.1")]
    [InlineData("ffmpeg", "ffmpeg version n8.0 Copyright (c) 2000-2025", "8.0")]
    [InlineData("ffmpeg", "ffmpeg version 2025-06-02-git-688f3944ce-full_build", null)]
    [InlineData("pandoc", "pandoc.exe 3.6.4\nFeatures: +server +lua", "3.6")]
    [InlineData("weasyprint", "WeasyPrint version 70.0", "70.0")]
    [InlineData("ghostscript", "10.04.0\r\n", "10.4")]
    [InlineData("ghostscript", "99999999999.1\n", null)]
    [InlineData("libreoffice", "[Version]\nAllLanguages=en-US\nMsiProductVersion=25.2.4.3\n", "25.2")]
    [InlineData("libreoffice", "LibreOffice 26.2.6.2 98d5f8\n", "26.2")]
    // LibreOffice 26.8's version.ini has no MsiProductVersion; Installed adds soffice.exe's product version to it.
    [InlineData("libreoffice", "[Version]\nUpdateID=LibreOffice_26_en-US_de\nVendor=The Document Foundation\n", null)]
    [InlineData("libreoffice", "[Version]\nUpdateID=LibreOffice_26_en-US_de\nVendor=The Document Foundation\nLibreOffice 26.8.1.1", "26.8")]
    public void Versions_are_read_from_each_program(string id, string output, string? expected) =>
        Assert.Equal(expected is null ? null : Version.Parse(expected), CopyVersions.ParseVersion(id, output));

    [Fact]
    public void A_libreoffice_without_msi_version_is_told_by_its_program()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "version.ini is read on Windows only");
        // Any program with a version resource stands in for soffice.exe.
        var program = Environment.ProcessPath!;
        var folder = Directory.CreateTempSubdirectory("filee-lo-version-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "version.ini"), "[Version]\nVendor=The Document Foundation\n");
            File.Copy(program, Path.Combine(folder, "soffice.exe"));
            var product = System.Diagnostics.FileVersionInfo.GetVersionInfo(program);

            Assert.Equal(new Version(product.ProductMajorPart, product.ProductMinorPart), CopyVersions.Installed("libreoffice", folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_rhwp_on_the_pc_is_never_reported_since_verto_only_runs_its_bundled_copy()
    {
        // rhwp and 7-Zip are never taken from the PC (EngineEnvironment.NeverFromSystem): only the
        // copy bundled with Verto runs, so a rhwp on the PATH is not reported either. WeasyPrint,
        // which this test used to cover, went with the Fase 1 scope cut.
        File.WriteAllBytes(Path.Combine(_folder, EngineEnvironment.ProgramName("rhwp.exe")), [0x4D, 0x5A]);
        Environment.SetEnvironmentVariable("PATH", _folder + Path.PathSeparator + _path);
        EngineEnvironment.ForgetSystemCopies();
        var root = Directory.CreateTempSubdirectory("filee-download-").FullName;
        try
        {
            Assert.Null(EngineEnvironment.SystemCopyFolder("rhwp"));
            Assert.Null(EngineEnvironment.SystemProgram("rhwp", "rhwp.exe"));
            var component = new EngineComponent("rhwp", "0.8.7", "https://example.test/rhwp.zip", new string('a', 64), 1, "zip");
            var installer = new EngineInstaller(new HttpClient(), root, new Dictionary<string, EngineComponent> { ["rhwp"] = component });
            var package = new EnginePackage("rhwp", ["rhwp"], 1000, ["rhwp"]);

            // Without Verto's copy it is missing (Install stays on its card), not "On this computer".
            Assert.Equal(EngineCopyStatus.NotInstalled, installer.StatusOf(package).Status);
            Assert.Null(installer.StatusOf(package).Folder);

            // With it, no copy is offered in its place ("Use this one instead" would remove the one that works).
            Directory.CreateDirectory(Path.Combine(root, "rhwp"));
            File.WriteAllText(Path.Combine(root, "rhwp", ".filee-component"), component.Sha256);
            Assert.Equal(new EngineCopy(EngineCopyStatus.Installed, null, false, false), installer.StatusOf(package));

            // A Ghostscript in the same folder is still found: only the engines Verto never takes from the PC are left out.
            File.WriteAllBytes(Path.Combine(_folder, EngineEnvironment.ProgramName("gswin64c.exe")), [0x4D, 0x5A]);
            EngineEnvironment.ForgetSystemCopies();
            Assert.Equal(_folder, EngineEnvironment.SystemCopyFolder("ghostscript"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_copy_on_the_pc_hidden_by_filees_download_is_reported_but_not_used()
    {
        File.WriteAllBytes(Path.Combine(_folder, EngineEnvironment.ProgramName("gswin64c.exe")), [0x4D, 0x5A]);
        Environment.SetEnvironmentVariable("PATH", _folder + Path.PathSeparator + _path);
        EngineEnvironment.ForgetSystemCopies();
        var root = Directory.CreateTempSubdirectory("filee-download-").FullName;
        try
        {
            var component = new EngineComponent("ghostscript", "10.4", "https://example.test/ghostscript.zip", new string('a', 64), 1, "zip");
            var installer = new EngineInstaller(new HttpClient(), root, new Dictionary<string, EngineComponent> { ["ghostscript"] = component });
            var package = new EnginePackage("ghostscript", ["ghostscript"], 1000, ["ghostscript"]);

            // Without Filee's download the copy on the PC is the one used.
            Assert.Equal(new EngineCopy(EngineCopyStatus.OwnCopy, _folder, true, false), installer.StatusOf(package));

            // With it, the download comes first and the copy on the PC is only reported.
            Directory.CreateDirectory(Path.Combine(root, "ghostscript"));
            File.WriteAllText(Path.Combine(root, "ghostscript", ".filee-component"), component.Sha256);
            Assert.Equal(new EngineCopy(EngineCopyStatus.Installed, null, false, false, _folder), installer.StatusOf(package));

            // The user's own copy comes first of all: nothing else is reported.
            var own = Directory.CreateTempSubdirectory("filee-own-").FullName;
            File.WriteAllBytes(Path.Combine(own, EngineEnvironment.ProgramName("gswin64c.exe")), [0x4D, 0x5A]);
            EngineEnvironment.OwnCopies = new Dictionary<string, string> { ["ghostscript"] = own };
            try
            {
                Assert.Equal(new EngineCopy(EngineCopyStatus.OwnCopy, own, false, false), installer.StatusOf(package));
            }
            finally
            {
                EngineEnvironment.OwnCopies = new Dictionary<string, string>();
                Directory.Delete(own, true);
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Filees_download_reached_by_another_path_is_not_reported_as_another_copy()
    {
        var root = Directory.CreateTempSubdirectory("filee-download-").FullName;
        try
        {
            var component = new EngineComponent("ghostscript", "10.4", "https://example.test/ghostscript.zip", new string('a', 64), 1, "zip");
            var installer = new EngineInstaller(new HttpClient(), root, new Dictionary<string, EngineComponent> { ["ghostscript"] = component });
            var package = new EnginePackage("ghostscript", ["ghostscript"], 1000, ["ghostscript"]);
            var download = Directory.CreateDirectory(Path.Combine(root, "ghostscript")).FullName;
            File.WriteAllText(Path.Combine(download, ".filee-component"), component.Sha256);
            var bin = Directory.CreateDirectory(Path.Combine(download, "bin")).FullName;
            var programs = new[] { "gswin64c.exe" }.Select(EngineEnvironment.ProgramName).ToList();
            File.WriteAllBytes(Path.Combine(bin, programs[0]), [0x4D, 0x5A, 1]);

            // A link to the download, a link to its bin folder (also written with separators at the end, as PATH
            // entries may be), and links to its programs in a folder of their own (a user putting Filee's Ghostscript on the
            // PATH).
            var toDownload = Path.Combine(_folder, "to-download");
            var toBin = Path.Combine(_folder, "to-bin");
            var programLinks = Directory.CreateDirectory(Path.Combine(_folder, "program-links")).FullName;
            try
            {
                Directory.CreateSymbolicLink(toDownload, download);
                Directory.CreateSymbolicLink(toBin, bin);
                foreach (var program in programs)
                    File.CreateSymbolicLink(Path.Combine(programLinks, program), Path.Combine(bin, program));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Skip("Making a link needs Developer Mode or an administrator here.");
            }
            // And a link to a folder above the programs, as a user linking Filee's LibreOffice.app into /Applications.
            var app = Directory.CreateDirectory(Path.Combine(download, "app", "Contents", "MacOS")).FullName;
            foreach (var program in programs)
                File.Copy(Path.Combine(bin, program), Path.Combine(app, program));
            Directory.CreateSymbolicLink(Path.Combine(_folder, "app-link"), Path.Combine(download, "app"));
            var throughApp = Path.Combine(_folder, "app-link", "Contents", "MacOS");
            var sep = Path.DirectorySeparatorChar;
            foreach (var entry in new[] { toDownload, toBin, $"{toBin}{sep}", $"{toBin}{sep}{sep}", programLinks, throughApp })
            {
                Environment.SetEnvironmentVariable("PATH", entry + Path.PathSeparator + _path);
                EngineEnvironment.ForgetSystemCopies();
                Assert.NotNull(EngineEnvironment.SystemCopyFolder("ghostscript"));
                // Removing "Filee's download" to use this copy would remove the copy itself.
                Assert.Equal(new EngineCopy(EngineCopyStatus.Installed, null, false, false), installer.StatusOf(package));
            }

            // A copy of its own is reported, even one unpacked from the same archive (the same files and times).
            var other = Directory.CreateDirectory(Path.Combine(_folder, "other")).FullName;
            foreach (var program in programs)
            {
                File.Copy(Path.Combine(bin, program), Path.Combine(other, program));
                File.SetLastWriteTimeUtc(Path.Combine(other, program), File.GetLastWriteTimeUtc(Path.Combine(bin, program)));
            }
            Environment.SetEnvironmentVariable("PATH", other + Path.PathSeparator + _path);
            EngineEnvironment.ForgetSystemCopies();
            Assert.Equal(new EngineCopy(EngineCopyStatus.Installed, null, false, false, other), installer.StatusOf(package));
        }
        finally
        {
            foreach (var link in new[] { "to-download", "to-bin", "app-link" }.Select(l => Path.Combine(_folder, l)))
                if (Directory.Exists(link))
                    Directory.Delete(link);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")] // skips there
    public void A_copy_runs_when_it_answers_and_a_start_that_failed_is_tried_again()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in programs are shell scripts.");
        var program = Path.Combine(_folder, "gs");
        File.WriteAllText(program, "#!/bin/sh\necho '10.04.0'\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Assert.True(CopyVersions.Runs("ghostscript", _folder));
        Assert.Equal(new Version(10, 4), CopyVersions.Installed("ghostscript", _folder));

        // It stopped working (a library it needs was removed): the same file, but it fails.
        var time = File.GetLastWriteTimeUtc(program);
        File.WriteAllText(program, "#!/bin/sh\nexit 134\n");
        File.SetLastWriteTimeUtc(program, time);
        Assert.False(CopyVersions.Runs("ghostscript", _folder));

        // Not startable at first (no execute permission), then fixed with the same file time: the version is read then.
        var folder = Directory.CreateTempSubdirectory("filee-path-fixed-").FullName;
        try
        {
            var fixedProgram = Path.Combine(folder, "gs");
            File.WriteAllText(fixedProgram, "#!/bin/sh\necho '10.04.0'\n");
            File.SetUnixFileMode(fixedProgram, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Null(CopyVersions.Installed("ghostscript", folder));
            Assert.False(CopyVersions.Runs("ghostscript", folder));
            File.SetUnixFileMode(fixedProgram, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Assert.Equal(new Version(10, 4), CopyVersions.Installed("ghostscript", folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Forgetting_a_package_searches_again_for_it()
    {
        // Ghostscript is the only package Verto searches the PC for (rhwp and 7-Zip are never taken
        // from it), so there is no second package whose cached answer could stay behind; what is
        // covered here is the cache itself and forgetting it per package.
        File.WriteAllBytes(Path.Combine(_folder, EngineEnvironment.ProgramName("gswin64c.exe")), [0x4D, 0x5A]);
        Environment.SetEnvironmentVariable("PATH", _folder + Path.PathSeparator + _path);
        EngineEnvironment.ForgetSystemCopies();
        Assert.Equal(_folder, EngineEnvironment.SystemCopyFolder("ghostscript"));

        // It moves: the cached folder is still reported until this package is forgotten.
        var moved = Directory.CreateTempSubdirectory("filee-path-moved-").FullName;
        try
        {
            File.Move(Path.Combine(_folder, EngineEnvironment.ProgramName("gswin64c.exe")),
                Path.Combine(moved, EngineEnvironment.ProgramName("gswin64c.exe")));
            Environment.SetEnvironmentVariable("PATH", moved + Path.PathSeparator + _path);
            Assert.Equal(_folder, EngineEnvironment.SystemCopyFolder("ghostscript"));
            EngineEnvironment.ForgetSystemCopy("ghostscript");
            Assert.Equal(moved, EngineEnvironment.SystemCopyFolder("ghostscript"));
        }
        finally
        {
            Directory.Delete(moved, true);
        }
    }

    [Fact]
    public void Expected_versions_come_from_engines_json()
    {
        // engines.json pins rhwp (and vcruntime) only since the Fase 1 scope cut; Ghostscript has
        // no pinned download, so no expected version is reported for it.
        Assert.NotNull(CopyVersions.Expected("rhwp"));
        Assert.Null(CopyVersions.Expected("ghostscript"));
    }

}
