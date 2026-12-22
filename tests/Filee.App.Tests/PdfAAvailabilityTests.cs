// PDF/A (#1367): the built-in preset is gone (Verto has no PDF archiver and does not offer
// Ghostscript), but a renamed copy can still ask for PDF/A. For PDFs that is refused with the
// honest reason instead of a download offer that does not exist; other files still convert
// (with a notice that the PDF isn't PDF/A), and a grayscale PDF is refused the same way.

using Avalonia.Headless.XUnit;
using Filee.App.Services;
using Filee.Core.Conversion;
using Filee.Core.Formats;
using Filee.Core.Localization;
using Filee.Core.Presets;
using FakeConverter = Filee.App.Tests.PresetAvailabilityTests.FakeConverter;

namespace Filee.App.Tests;

public class PdfAAvailabilityTests
{
    [AvaloniaFact]
    public void Pdf_a_of_pdfs_is_refused_honestly_and_other_files_are_not()
    {
        TestServices.EnsureInitialized("en");
        var loc = AppHost.Get<ILocalizer>();
        var pdf = FormatRegistry.Get("pdf");
        var docx = FormatRegistry.Get("docx");
        var preset = new Preset
        {
            Id = "my-pdf-a", Name = "Arsip saya", TargetFormat = "pdf",
            Document = { PdfA = true }, Output = { FileNamePattern = "{name}_pdfa" },
        };
        var ghostscript = new FakeConverter("ghostscript", ("eps", "pdf")) { Available = false };
        var catalog = new ConverterCatalog([new FakeConverter("pdfsharp", ("pdf", "pdf")), new FakeConverter("ooxml", ("docx", "pdf")), ghostscript]);
        var availability = new PresetAvailability(catalog, loc, []);

        Assert.Equal(loc["notice.pdfa_needs_ghostscript"], availability.Check(preset, [pdf]));
        Assert.Null(availability.Check(preset, [docx]));
        Assert.Null(availability.Check(preset, [pdf, docx]));
        Assert.Null(availability.Check(new Preset { TargetFormat = "pdf" }, [pdf])); // without the box, a plain copy

        ghostscript.Available = true;
        catalog.Refresh();
        Assert.Null(availability.Check(preset, [pdf]));
    }

    [AvaloniaFact]
    public void Grayscale_of_a_pdf_is_refused_before_the_job_without_ghostscript()
    {
        TestServices.EnsureInitialized("en");
        var loc = AppHost.Get<ILocalizer>();
        var pdf = FormatRegistry.Get("pdf");
        var jpg = FormatRegistry.Get("jpg");
        var preset = new Preset { TargetFormat = "pdf", Image = { Grayscale = true } };
        var catalog = new ConverterCatalog([
            new FakeConverter("pdfsharp", ("pdf", "pdf")),
            new FakeConverter("magick", ("jpg", "pdf")),
        ]);
        var availability = new PresetAvailability(catalog, loc, []);

        Assert.Equal(loc["error.grayscale_needs_ghostscript"], availability.Check(preset, [pdf]));
        Assert.Null(availability.Check(preset, [jpg])); // a picture becomes a grayscale PDF as before
    }
}
