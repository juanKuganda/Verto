// DOCX / DOCM / DOC → PDF with the user's own Microsoft Word, through COM automation (late binding, no
// interop assembly and no extra package). This is the opt-in "Word accuracy" mode (Fase 2): Word itself lays
// the document out, so pagination, fields, headers/footers and fonts match what the author saw, where the
// built-in route (DOCX → HWPX → rhwp → PDF) approximates them. It is only registered/selected when the user
// turned that mode on and Word is installed (see IsWordInstalled); every failure throws, so the caller can
// fall back to the built-in route with a notice.
//
// Safety fences, in order:
//  * Windows only. Every COM touch is behind OperatingSystem.IsWindows(); the class loads and reports
//    itself unavailable on other platforms, and nothing here is a static COM reference.
//  * One Word at a time in the whole app (a static gate), on a dedicated STA thread, because Word's COM
//    apartment is single-threaded and two automations racing one WINWORD process corrupt each other's work.
//  * A hard timeout per conversion. On timeout or cancellation only the WINWORD process this converter
//    started is killed, identified by the new PID that appeared when the instance was created (cross-checked
//    with the instance's window handle). A Word the user already had open is never quit, never reconfigured
//    and never killed: if COM hands back that instance, the conversion refuses and releases it untouched.
//  * Macros cannot run: AutomationSecurity is forced to msoAutomationSecurityForceDisable before any
//    document is opened, alerts are off, links are not updated at open, and the document is opened
//    read-only from a private temp copy, so the user's file is never touched (no lock file, no save, no
//    recent-documents entry). A .docm is opened exactly like that, with its macros disabled.
//  * The instance is invisible, exports to a temp PDF, then quits without saving and every COM object is
//    released in reverse order. If documents the user opened appeared in the process meanwhile, Quit is
//    skipped so their work is not closed under them.
//  * The three Options values changed below (UpdateLinksAtOpen, ConfirmConversions, SaveNormalPrompt)
//    are the user's persistent Word settings, shared by every Word instance on this profile, so a fresh
//    automation instance does not isolate them: left changed, they would outlive the conversion. Their
//    original values are read before anything is changed and restored in the finally, after the document
//    is closed and before Quit (Quit is when Word persists them), or before the instance is left running
//    for the user. That finally also runs on the timeout/kill path, once the STA thread unwinds; if the
//    killed server is already gone the restore attempt fails, is logged with the original value, and
//    cannot be verified, because there is no live instance left to restore through.
//  * Known debt, not closed: UpdateLinksAtOpen=false is not proof that every external reference in the
//    document is inert. An attached template can still be loaded from its stored path, INCLUDETEXT
//    fields can still be refreshed when fields update, and linked OLE objects can still reach their
//    source. None of those paths has been verified shut here, so do not claim they are.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Filee.Core.Conversion;
using Microsoft.Extensions.Logging;

namespace Filee.Engines.Word;

/// <summary>
/// Renders Word documents to PDF with Microsoft Word itself (COM automation, Windows only).
/// </summary>
/// <param name="logger">Records timeouts, refused existing instances and COM teardown problems.</param>
public sealed class WordComConverter : IConverter
{
    /// <summary>
    /// Hard limit for one conversion, Word start-up included. A thesis of a hundred-odd pages exports in
    /// seconds on a healthy Word; two minutes is generous headroom for a cold start, a slow disk and field
    /// updates, and still bounds a Word stuck on a modal dialog nobody can see (the instance is invisible,
    /// so a hang would otherwise wait forever).
    /// </summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

    /// <summary>How long the STA thread gets to unwind after its WINWORD process was killed.</summary>
    private static readonly TimeSpan KillGracePeriod = TimeSpan.FromSeconds(15);

    /// <summary>One Word automation at a time, across every instance of this converter in the app.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    // Word enum values, spelled out because late binding has no interop assembly to name them with.
    private const int MsoAutomationSecurityForceDisable = 3; // MsoAutomationSecurity: no macro runs, ever
    private const int MsoFeatureInstallNone = 0; // MsoFeatureInstall: never offer to install a feature
    private const int WdAlertsNone = 0; // WdAlertLevel
    private const int WdDoNotSaveChanges = 0; // WdSaveOptions
    private const int WdExportFormatPdf = 17; // WdExportFormat
    private const int WdExportOptimizeForPrint = 0; // WdExportOptimizeFor
    private const int WdExportAllDocument = 0; // WdExportRange
    private const int WdExportDocumentContent = 0; // WdExportItem
    private const int WdExportCreateHeadingBookmarks = 1; // WdExportCreateBookmarks
    private const int WdFormatPdf = 17; // WdSaveFormat, for the SaveAs2 fallback

    private readonly ILogger? _logger;
    private readonly TimeSpan _timeout;

    public WordComConverter(ILogger? logger = null)
        : this(logger, DefaultTimeout)
    {
    }

    /// <summary>Test seam: the same converter with a shorter hard limit, so timeout handling is testable.</summary>
    internal WordComConverter(ILogger? logger, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The Word conversion timeout must be positive.");
        _logger = logger;
        _timeout = timeout;
    }

    public string Id => "word-com";
    public string DisplayName => "Microsoft Word";

    /// <summary>Serial: the static gate admits one Word automation at a time, however many jobs queue up.</summary>
    public int MaxParallelism => 1;

    // Cost 5, below every built-in route to PDF (DOCX → HWPX → PDF costs 20), so when this converter is
    // registered at all it is the route taken. Registration is the opt-in: only register/select it when the
    // user enabled Word accuracy mode and IsWordInstalled() is true, or it will win every Word → PDF route.
    public IReadOnlyList<ConversionEdge> Edges { get; } =
    [
        new("docx", "pdf", Cost: 5, DirectOnly: true),
        new("docm", "pdf", Cost: 5, DirectOnly: true),
        new("doc", "pdf", Cost: 5, DirectOnly: true),
    ];

    /// <summary>
    /// Whether Microsoft Word is installed on this machine, without starting it and without any network:
    /// the Word.Application ProgID is registered exactly when Word's COM server is. False off Windows.
    /// </summary>
    public static bool IsWordInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            return Type.GetTypeFromProgID("Word.Application", throwOnError: false) is not null;
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    public EngineStatus GetStatus()
    {
        if (!OperatingSystem.IsWindows())
            return EngineStatus.Unavailable("engine.reason.unsupported_platform");
        if (!IsWordInstalled())
            return EngineStatus.Unavailable("engine.reason.not_installed", "Microsoft Word (Word.Application)");
        // The version comes from the registry, never from starting Word just to ask, which
        // GetStatus must never do.
        return EngineStatus.Available("DOCX, DOCM, DOC → PDF (Microsoft Word)", WordVersion());
    }

    /// <summary>
    /// The installed Word version without starting Word: the Click-to-Run configuration reports
    /// the full build ("16.0.17928.20156"); the COM registration's CurVer ("Word.Application.16")
    /// is the fallback for MSI installs. Null when neither can be read.
    /// </summary>
    private static string? WordVersion()
    {
        if (RegistryString(HkeyLocalMachine, @"SOFTWARE\Microsoft\Office\ClickToRun\Configuration", "VersionToReport") is { Length: > 0 } reported)
            return $"Microsoft Word {reported}";
        var curVer = RegistryString(HkeyClassesRoot, @"Word.Application\CurVer", null);
        var suffix = curVer is null ? null : curVer[(curVer.LastIndexOf('.') + 1)..];
        return suffix is { Length: > 0 } && suffix.All(char.IsAsciiDigit) ? $"Microsoft Word {suffix}.0" : null;
    }

    private static readonly nint HkeyClassesRoot = unchecked((nint)0x80000000);
    private static readonly nint HkeyLocalMachine = unchecked((nint)0x80000002);

    private static string? RegistryString(nint hive, string subKey, string? valueName)
    {
        // RRF_RT_REG_SZ: only a plain string counts, never another registry type reinterpreted.
        const uint rrfRtRegSz = 0x00000002;
        var buffer = new char[256];
        var size = (uint)(buffer.Length * sizeof(char));
        try
        {
            if (RegGetValueW(hive, subKey, valueName, rrfRtRegSz, IntPtr.Zero, buffer, ref size) != 0 || size < sizeof(char))
                return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        var text = new string(buffer, 0, (int)(size / sizeof(char))).TrimEnd('\0');
        return text.Length > 0 ? text : null;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegGetValueW(nint hive, string subKey, string? valueName, uint flags,
        IntPtr type, char[] buffer, ref uint size);

    public async Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var from = step.From.ToLowerInvariant();
        if (from is not ("docx" or "docm" or "doc") || !string.Equals(step.To, "pdf", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"Microsoft Word accuracy mode converts DOCX, DOCM and DOC to PDF, not {step.From} to {step.To}.");
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Microsoft Word accuracy mode is only available on Windows.");
        if (!IsWordInstalled())
            throw new InvalidOperationException("Microsoft Word is not installed, so Word accuracy mode cannot run.");

        progress?.Report(0.05);

        // Private scratch inside the job's work directory (deleted afterwards by the caller, and by us
        // below). Names are ours, never the user's file name: no path surprises, no name leaking into
        // Word's recent documents or a lock file beside the original.
        var tempDirectory = Path.Combine(step.WorkDirectory, $"word-com-{Guid.NewGuid():N}");
        var tempInput = Path.Combine(tempDirectory, $"input.{from}");
        var tempPdf = Path.Combine(tempDirectory, "output.pdf");

        var gateHeld = false;
        var gateDeferred = false;
        try
        {
            Directory.CreateDirectory(tempDirectory);
            await CopyInputAsync(step.InputPath, tempInput, cancellationToken);

            // Queue for the one Word slot; waiting honours cancellation, so a cancelled job never starts Word.
            await Gate.WaitAsync(cancellationToken);
            gateHeld = true;
            progress?.Report(0.1);

            var run = new WordRun();
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    ConvertOnStaThread(from, tempInput, tempPdf, run, progress);
                    completion.TrySetResult();
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            })
            {
                IsBackground = true,
                Name = "Verto Word COM",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var finished = await Task.WhenAny(completion.Task, Task.Delay(_timeout, delayCancellation.Token));
            if (finished != completion.Task)
            {
                var cancelled = cancellationToken.IsCancellationRequested;
                _logger?.LogWarning(
                    "Microsoft Word {Reason} while converting {From} to PDF; stopping only the WINWORD process this conversion started.",
                    cancelled ? "was cancelled" : $"did not finish within {_timeout.TotalSeconds:0} seconds", from);
                KillOwnWordProcess(run);

                var unwound = await Task.WhenAny(completion.Task, Task.Delay(KillGracePeriod));
                if (unwound != completion.Task)
                {
                    // The STA thread is still stuck in a COM call (its process could not be identified, or
                    // would not die). The gate and the temp folder stay held until it does unwind, so no
                    // second Word automation starts alongside it; this conversion still fails now, so the
                    // caller can fall back to the built-in route.
                    gateDeferred = true;
                    _logger?.LogError(
                        "The Microsoft Word automation thread did not unwind after its process was stopped; " +
                        "the Word gate stays held until it does, so Word conversions queue behind it.");
                    _ = completion.Task.ContinueWith(
                        _ =>
                        {
                            TryDeleteDirectory(tempDirectory);
                            Gate.Release();
                        },
                        CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                }
                else if (completion.Task.IsFaulted)
                {
                    _logger?.LogWarning(completion.Task.Exception?.InnerException,
                        "The Microsoft Word automation thread faulted while being stopped, as expected when its process is killed.");
                }

                if (cancelled)
                    throw new OperationCanceledException(cancellationToken);
                throw new TimeoutException(
                    $"Microsoft Word did not finish converting {from} to PDF within {_timeout.TotalSeconds:0} seconds.");
            }
            delayCancellation.Cancel();

            await completion.Task; // propagates the wrapped COM failure, so the caller can fall back
            cancellationToken.ThrowIfCancellationRequested();

            var target = step.Output.Allocate("pdf");
            if (target is null)
                return [];
            File.Move(tempPdf, target, overwrite: true);
            progress?.Report(1);
            return [target];
        }
        finally
        {
            if (gateHeld && !gateDeferred)
                Gate.Release();
            if (!gateDeferred)
                TryDeleteDirectory(tempDirectory);
        }
    }

    /// <summary>
    /// The whole automation, on the STA thread: start Word, fence it in, open the temp copy read-only,
    /// export the PDF, close without saving, quit, release. Throws a clear
    /// <see cref="InvalidOperationException"/> on any failure; nothing is swallowed.
    /// </summary>
    private void ConvertOnStaThread(string from, string tempInput, string tempPdf, WordRun run, IProgress<double>? progress)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Microsoft Word accuracy mode is only available on Windows.");
        object? word = null;
        object? documents = null;
        object? document = null;
        object? options = null;
        var existingInstance = false;
        // The user's original Options values, read before any of them is changed (see the header). Null
        // means the value could not be read; that option is then left untouched rather than changed
        // without a way back. A restore flag is set only when the original differs from the value this
        // converter forces, so an option that was already off needs no restore on a dead instance.
        bool? originalUpdateLinksAtOpen = null;
        bool? originalConfirmConversions = null;
        bool? originalSaveNormalPrompt = null;
        var restoreUpdateLinksAtOpen = false;
        var restoreConfirmConversions = false;
        var restoreSaveNormalPrompt = false;
        object missing = Type.Missing;

        try
        {
            var winwordBefore = WinwordProcessIds();
            var wordType = Type.GetTypeFromProgID("Word.Application", throwOnError: false)
                ?? throw new InvalidOperationException("Microsoft Word is not installed, so Word accuracy mode cannot run.");
            word = Activator.CreateInstance(wordType)
                ?? throw new InvalidOperationException("Microsoft Word could not be started.");
            dynamic app = word;

            // COM can hand back the Word the user already has open. That instance is theirs: refuse before
            // changing a single setting on it, and release it without quitting (see the finally below).
            // A fresh automation instance is invisible and holds no documents.
            documents = app.Documents;
            dynamic docs = documents;
            if ((bool)app.Visible || (int)docs.Count > 0)
            {
                existingInstance = true;
                throw new InvalidOperationException(
                    "Microsoft Word is already open with the user's own instance, so Word accuracy mode will not use it.");
            }
            if (IdentifyOwnProcess(app, winwordBefore, run))
            {
                existingInstance = true;
                throw new InvalidOperationException(
                    "Microsoft Word returned the process that was already running, so Word accuracy mode will not use it.");
            }

            // Read the user's Options values before changing a single setting, so every change below can
            // be undone in the finally. UpdateLinksAtOpen must be readable as well as settable: changing
            // it without knowing the original would leave the user's setting altered with no way back,
            // so an unreadable value refuses the conversion here, before anything was changed. The other
            // two are best-effort in both directions: unreadable means left exactly as the user has them.
            options = app.Options;
            dynamic wordOptions = options;
            try
            {
                originalUpdateLinksAtOpen = (bool)wordOptions.UpdateLinksAtOpen;
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
                or InvalidComObjectException)
            {
                throw new InvalidOperationException(
                    "Microsoft Word would not report its link-update setting, so Word accuracy mode will not open the document.", ex);
            }
            originalConfirmConversions = TryReadOption(
                () => (bool)wordOptions.ConfirmConversions, "Options.ConfirmConversions");
            originalSaveNormalPrompt = TryReadOption(
                () => (bool)wordOptions.SaveNormalPrompt, "Options.SaveNormalPrompt");

            // Fence the instance in before any document is opened. AutomationSecurity first and
            // unconditionally: with ForceDisable no macro in the document (AutoOpen included) can run,
            // which is what makes opening a .docm acceptable at all.
            app.Visible = false;
            app.DisplayAlerts = WdAlertsNone;
            app.AutomationSecurity = MsoAutomationSecurityForceDisable;
            TrySet(() => app.ScreenUpdating = false, "ScreenUpdating");
            TrySet(() => app.FeatureInstall = MsoFeatureInstallNone, "FeatureInstall");

            // No link updates at open (no network, no prompt): mandatory, not best-effort. A document with
            // external links must never make Word fetch them, so if this cannot be set and read back as off,
            // the conversion refuses here and the caller falls back to the built-in rhwp route.
            try
            {
                // Armed before the assignment: if the set throws after partly applying, the finally
                // still puts the original back.
                restoreUpdateLinksAtOpen = originalUpdateLinksAtOpen == true;
                wordOptions.UpdateLinksAtOpen = false;
                if ((bool)wordOptions.UpdateLinksAtOpen)
                    throw new InvalidOperationException(
                        "Microsoft Word would not turn off link updates at open, so Word accuracy mode will not open the document.");
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
                or InvalidComObjectException)
            {
                throw new InvalidOperationException(
                    "Microsoft Word would not turn off link updates at open, so Word accuracy mode will not open the document.", ex);
            }
            // No conversion prompt, no Normal-template save prompt on the way out. Only when the original
            // was read above: an option whose original is unknown is never changed (see TryReadOption).
            if (originalConfirmConversions is not null)
            {
                restoreConfirmConversions = originalConfirmConversions.Value;
                TrySet(() => wordOptions.ConfirmConversions = false, "Options.ConfirmConversions");
            }
            if (originalSaveNormalPrompt is not null)
            {
                restoreSaveNormalPrompt = originalSaveNormalPrompt.Value;
                TrySet(() => wordOptions.SaveNormalPrompt = false, "Options.SaveNormalPrompt");
            }

            progress?.Report(0.3);

            // Documents.Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument,
            // PasswordTemplate, Revert, WritePasswordDocument, WritePasswordTemplate, Format, Encoding,
            // Visible, OpenAndRepair, DocumentDirection, NoEncodingDialog, XMLTransform), positionally:
            // late binding resolves positional arguments reliably on every Word version. Read-only, not in
            // recent documents, invisible, no encoding dialog. A password-protected document fails here
            // (alerts are off, so no prompt) and the caller falls back.
            document = docs.Open(
                tempInput, false, true, false,
                missing, missing, false, missing,
                missing, missing, missing, false,
                false, missing, true, missing);
            dynamic doc = document;

            progress?.Report(0.6);

            // ExportAsFixedFormat is the purpose-built PDF export: it does not change the document's own
            // path or format the way SaveAs2 does, and it carries heading bookmarks, document properties
            // and structure tags, like Word's own Save As PDF. SaveAs2 stays as a fallback for a Word
            // whose export entry point misbehaves, only when no PDF was written.
            try
            {
                doc.ExportAsFixedFormat(
                    tempPdf, WdExportFormatPdf, false, WdExportOptimizeForPrint,
                    WdExportAllDocument, missing, missing, WdExportDocumentContent,
                    true, true, WdExportCreateHeadingBookmarks, true,
                    true, false, missing);
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                _logger?.LogWarning(ex,
                    "Word's ExportAsFixedFormat failed for {From}; retrying the export with SaveAs2.", from);
                TryDeleteFile(tempPdf);
                doc.SaveAs2(tempPdf, WdFormatPdf);
            }

            if (!IsWrittenPdf(tempPdf))
                throw new InvalidOperationException($"Microsoft Word did not write a PDF for the {from} document.");
            progress?.Report(0.9);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Microsoft Word could not convert {From} to PDF.", from);
            if (ex is InvalidOperationException)
                throw;
            throw new InvalidOperationException($"Microsoft Word could not convert {from} to PDF: {ex.Message}", ex);
        }
        finally
        {
            if (document is not null)
            {
                try
                {
                    dynamic doc = document;
                    doc.Close(WdDoNotSaveChanges, missing, missing);
                }
                catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
                    or InvalidComObjectException)
                {
                    _logger?.LogWarning(ex, "Closing the document in Microsoft Word failed; quitting without saving instead.");
                }
            }

            // Put the user's persistent Options values back on every path that changed them: success,
            // exception, and timeout/kill (the STA thread unwinds through this finally after its process
            // is killed, and the restore is attempted against whatever is left of the instance). After
            // the document closes, so the fences stay up while it is open, and before Quit, because Quit
            // is when Word persists these settings; likewise before the instance is left running for the
            // user below, so they never inherit this converter's settings. An existing instance was
            // refused before anything was changed, so there is nothing to restore on it. Each value is
            // restored independently and read back; a failure (above all a server already killed) is
            // logged with the original value instead of being swallowed or claimed as done.
            if (!existingInstance && options is not null)
            {
                RestoreWordOptions(
                    options,
                    (originalUpdateLinksAtOpen, restoreUpdateLinksAtOpen),
                    (originalConfirmConversions, restoreConfirmConversions),
                    (originalSaveNormalPrompt, restoreSaveNormalPrompt));
            }

            if (word is not null && !existingInstance)
            {
                try
                {
                    dynamic app = word;
                    var remaining = documents is null ? 0 : (int)((dynamic)documents).Count;
                    if (remaining > 0 || (bool)app.Visible)
                    {
                        // Documents appeared in this process while we worked (the user opened one and
                        // Windows routed it here). Quitting would close their work without saving, so the
                        // process is left running and only our document was closed above.
                        run.LeftRunningForUser = true;
                        _logger?.LogWarning(
                            "Microsoft Word holds {Count} document(s) that are not this conversion's, so it is left running instead of being quit.",
                            remaining);
                    }
                    else
                    {
                        app.Quit(WdDoNotSaveChanges, missing, missing);
                        run.QuitIssued = true;
                    }
                }
                catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
                    or InvalidComObjectException)
                {
                    _logger?.LogWarning(ex, "Quitting Microsoft Word failed; its process is checked and stopped if it lingers.");
                }
            }

            // Reverse order of creation: document, documents, options, application.
            ReleaseComObject(document);
            ReleaseComObject(documents);
            ReleaseComObject(options);
            ReleaseComObject(word);
            if (word is not null)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            if (run.QuitIssued)
                EnsureOwnWordExited(run);

            TryDeleteFile(tempInput);
        }
    }

    /// <summary>Sets a non-critical Word property; a Word too old to have it is logged, not fatal.</summary>
    private void TrySet(Action set, string property)
    {
        try
        {
            set();
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or InvalidComObjectException)
        {
            _logger?.LogWarning(ex, "Microsoft Word would not set {Property}; continuing without it.", property);
        }
    }

    /// <summary>
    /// Reads one of the user's Options values before this converter changes it. Null when it cannot be
    /// read; the caller then leaves that option untouched, because a change without a known original
    /// could never be put back.
    /// </summary>
    private bool? TryReadOption(Func<bool> read, string property)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or InvalidComObjectException)
        {
            _logger?.LogWarning(ex,
                "Microsoft Word would not report {Property}; leaving the user's setting unchanged.", property);
            return null;
        }
    }

    /// <summary>
    /// Restores the user's original Options values (only the ones this converter actually changed),
    /// each independently, so one failure cannot block the others. Late binding against an instance
    /// that is already gone, above all one killed after a timeout, throws here; that is logged with
    /// the original value, never silently treated as restored.
    /// </summary>
    private void RestoreWordOptions(
        object options,
        (bool? Original, bool Changed) updateLinksAtOpen,
        (bool? Original, bool Changed) confirmConversions,
        (bool? Original, bool Changed) saveNormalPrompt)
    {
        dynamic wordOptions = options;
        RestoreOption("Options.UpdateLinksAtOpen", updateLinksAtOpen,
            () => wordOptions.UpdateLinksAtOpen = updateLinksAtOpen.Original!.Value,
            () => (bool)wordOptions.UpdateLinksAtOpen);
        RestoreOption("Options.ConfirmConversions", confirmConversions,
            () => wordOptions.ConfirmConversions = confirmConversions.Original!.Value,
            () => (bool)wordOptions.ConfirmConversions);
        RestoreOption("Options.SaveNormalPrompt", saveNormalPrompt,
            () => wordOptions.SaveNormalPrompt = saveNormalPrompt.Original!.Value,
            () => (bool)wordOptions.SaveNormalPrompt);
    }

    private void RestoreOption(
        string property, (bool? Original, bool Changed) option, Action restore, Func<bool> readBack)
    {
        if (!option.Changed || option.Original is not { } original)
            return;
        try
        {
            restore();
            if (readBack() != original)
            {
                _logger?.LogError(
                    "Microsoft Word did not restore {Property} to {Original}; the user's Word setting may be left changed.",
                    property, original);
            }
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or InvalidComObjectException)
        {
            _logger?.LogError(ex,
                "Restoring {Property} to {Original} failed, as it does when the Word instance is already " +
                "gone (for example killed after a timeout); the user's Word setting may be left changed.",
                property, original);
        }
    }

    /// <summary>
    /// Works out which WINWORD process this automation owns: the new PID that appeared when the instance
    /// was created, cross-checked against the instance's window handle. Returns true when the instance
    /// lives in a process that was already running (the user's Word), which the caller refuses. When no
    /// PID can be pinned down, the run records none and a timeout will kill nothing rather than guess.
    /// </summary>
    private bool IdentifyOwnProcess(dynamic app, HashSet<int> winwordBefore, WordRun run)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        int? windowProcessId = null;
        try
        {
            var handle = (IntPtr)(int)app.Hwnd;
            if (handle != IntPtr.Zero && GetWindowThreadProcessId(handle, out var processId) != 0)
                windowProcessId = (int)processId;
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            _logger?.LogWarning(ex, "Microsoft Word would not report its window handle; identifying its process by elimination instead.");
        }

        if (windowProcessId is { } existing && winwordBefore.Contains(existing))
            return true;

        var appeared = WinwordProcessIds();
        appeared.ExceptWith(winwordBefore);
        int? own = windowProcessId is { } fromWindow && appeared.Contains(fromWindow)
            ? fromWindow
            : appeared.Count == 1 ? appeared.Single() : null;
        if (own is not { } ownProcessId)
        {
            _logger?.LogWarning(
                "The WINWORD process for this conversion could not be identified with certainty, so a timeout will not kill any process.");
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(ownProcessId);
            run.OwnProcessStartTime = process.StartTime;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _logger?.LogWarning(ex, "The WINWORD process {ProcessId} for this conversion could not be inspected.", ownProcessId);
        }
        // Written last: the timeout path reads the PID as the signal that the start time above is ready.
        run.OwnProcessId = ownProcessId;
        return false;
    }

    /// <summary>
    /// Kills only the WINWORD process this conversion started, after re-checking that the PID still names
    /// a WINWORD process started when we recorded it (a reused PID is never killed). With no identified
    /// PID, kills nothing and says so.
    /// </summary>
    private void KillOwnWordProcess(WordRun run)
    {
        var processId = run.OwnProcessId;
        if (processId < 0)
        {
            _logger?.LogError(
                "No WINWORD process was identified for this conversion, so nothing was killed; " +
                "a stuck invisible Word may be left running for the user to close.");
            return;
        }
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited)
                return;
            if (!string.Equals(process.ProcessName, "WINWORD", StringComparison.OrdinalIgnoreCase)
                || (run.OwnProcessStartTime is { } started && process.StartTime != started))
            {
                _logger?.LogError(
                    "Process {ProcessId} no longer matches the WINWORD process this conversion started, so it was not killed.",
                    processId);
                return;
            }
            process.Kill();
            _logger?.LogWarning("Stopped the WINWORD process {ProcessId} started by this conversion.", processId);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _logger?.LogWarning(ex, "Stopping the WINWORD process {ProcessId} started by this conversion failed.", processId);
        }
    }

    /// <summary>
    /// After a clean Quit, gives Word a moment to actually exit; a WINWORD that lingers invisible would
    /// otherwise accumulate one process per conversion and be mistaken for the user's Word next time.
    /// Only the identified own process is ever stopped here.
    /// </summary>
    private void EnsureOwnWordExited(WordRun run)
    {
        var processId = run.OwnProcessId;
        if (processId < 0)
            return;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (process.HasExited)
                    return;
            }
            catch (ArgumentException)
            {
                return; // already gone
            }
            Thread.Sleep(100);
        }
        _logger?.LogWarning("Microsoft Word did not exit after Quit; stopping the process this conversion started.");
        KillOwnWordProcess(run);
    }

    private static HashSet<int> WinwordProcessIds()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("WINWORD"))
        {
            using (process)
                ids.Add(process.Id);
        }
        return ids;
    }

    private void ReleaseComObject(object? comObject)
    {
        if (!OperatingSystem.IsWindows() || comObject is null || !Marshal.IsComObject(comObject))
            return;
        try
        {
            Marshal.FinalReleaseComObject(comObject);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            _logger?.LogWarning(ex, "Releasing a Microsoft Word COM object failed.");
        }
    }

    private static async Task CopyInputAsync(string inputPath, string tempInput, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var copy = new FileStream(tempInput, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(copy, cancellationToken);
    }

    /// <summary>True when the export left a non-empty file that at least starts like a PDF.</summary>
    private static bool IsWrittenPdf(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> header = stackalloc byte[5];
            return stream.Length > header.Length
                && stream.Read(header) == header.Length
                && header.SequenceEqual("%PDF-"u8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Deleting a temporary Word conversion file failed; the job's work directory cleanup will retry.");
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Deleting the temporary Word conversion folder failed; the job's work directory cleanup will retry.");
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

    /// <summary>What the STA thread and the timeout path share about one run.</summary>
    private sealed class WordRun
    {
        /// <summary>The WINWORD PID this conversion started, or -1 when it could not be identified.</summary>
        public volatile int OwnProcessId = -1;

        /// <summary>When that process started, so a reused PID is never mistaken for it.</summary>
        public DateTime? OwnProcessStartTime;

        /// <summary>Quit was issued to the instance (false when it was left running for the user).</summary>
        public volatile bool QuitIssued;

        /// <summary>The process was left running because the user's documents appeared in it.</summary>
        public volatile bool LeftRunningForUser;
    }
}
