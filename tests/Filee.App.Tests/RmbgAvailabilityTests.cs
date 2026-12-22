// "Remove background with AI" availability (audit konversi 22 Des 2026): the preset is judged
// through the RMBG route, not as an ordinary picture-to-PNG conversion. Without the model the
// reason names the download; a file the AI cannot read is unsupported; resize or grayscale with
// the AI cut-out is refused instead of silently ignored.

using Avalonia.Headless.XUnit;
using Filee.App.Services;
using Filee.Core.Ai;
using Filee.Core.Conversion;
using Filee.Core.Formats;
using Filee.Core.Localization;
using Filee.Core.Presets;
using FakeConverter = Filee.App.Tests.PresetAvailabilityTests.FakeConverter;

namespace Filee.App.Tests;

public class RmbgAvailabilityTests
{
    private static Preset AiPreset() => new()
    {
        Id = "remove-background-ai", TargetFormat = "png", Image = { RemoveBackgroundAi = true },
    };

    private static PresetAvailability Availability(ILocalizer loc) => new(
        new ConverterCatalog([
            new FakeConverter("magick", ("jpg", "png"), ("gif", "png")),
            new FakeConverter("pdfsharp", ("pdf", "pdf")),
        ]), loc, []);

    [AvaloniaFact]
    public void Without_the_model_the_reason_names_the_download()
    {
        Assert.SkipWhen(RmbgModel.IsDownloaded,
            "model sudah terunduh di mesin ini; alasan model hilang tidak bisa dinilai");
        TestServices.EnsureInitialized("en");
        var loc = AppHost.Get<ILocalizer>();
        var availability = Availability(loc);

        Assert.Equal(loc["error.rmbg_model_missing"],
            availability.Check(AiPreset(), [FormatRegistry.Get("jpg")]));
        // A GIF is not read by the model directly, but becomes a PNG first: same download reason.
        Assert.Equal(loc["error.rmbg_model_missing"],
            availability.Check(AiPreset(), [FormatRegistry.Get("gif")]));
        Assert.Equal(loc["error.unsupported_source"],
            availability.Check(AiPreset(), [FormatRegistry.Get("pdf")]));
    }

    [AvaloniaFact]
    public void Resize_or_grayscale_with_the_ai_cut_out_is_refused()
    {
        TestServices.EnsureInitialized("en");
        var loc = AppHost.Get<ILocalizer>();
        var availability = Availability(loc);
        var jpg = FormatRegistry.Get("jpg");

        var grayscale = AiPreset();
        grayscale.Image.Grayscale = true;
        Assert.Equal(loc["error.rmbg_options_unsupported"], availability.Check(grayscale, [jpg]));

        var resized = AiPreset();
        resized.Image.Resize = ResizeMode.Percent;
        Assert.Equal(loc["error.rmbg_options_unsupported"], availability.Check(resized, [jpg]));
    }
}
