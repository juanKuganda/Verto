// The one consented RMBG-1.4 download, against a fake handler (no network): a download that is too
// large, hashes wrong, or is cancelled half way must leave neither the model nor its .part file behind.
// The fake content generates its bytes, so the pinned 176 MB never sits in memory at once.

using System.Net;
using Filee.Core.Ai;

namespace Filee.Core.Tests;

public sealed class RmbgModelDownloadTests
{
    [Fact]
    public async Task A_download_larger_than_the_pinned_size_is_discarded()
    {
        using var dir = new TempDir();
        var destination = Path.Combine(dir.Path, "model.onnx");
        using var http = new HttpClient(new FakeHandler(RmbgModel.ExpectedSizeBytes + 1));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            RmbgModel.DownloadAsync(http, destination, null, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));
    }

    [Fact]
    public async Task A_download_with_the_wrong_hash_is_discarded()
    {
        using var dir = new TempDir();
        var destination = Path.Combine(dir.Path, "model.onnx");
        // Exactly the pinned size, all zeros: the size check passes, the SHA-256 does not.
        using var http = new HttpClient(new FakeHandler(RmbgModel.ExpectedSizeBytes));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            RmbgModel.DownloadAsync(http, destination, null, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));
    }

    [Fact]
    public async Task Cancelling_half_way_leaves_nothing_behind()
    {
        using var dir = new TempDir();
        var destination = Path.Combine(dir.Path, "model.onnx");
        using var http = new HttpClient(new FakeHandler(RmbgModel.ExpectedSizeBytes));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        // Synchronous, unlike Progress<T>: the cancel must land while the download is still running.
        var progress = new CancelOnProgress(cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RmbgModel.DownloadAsync(http, destination, progress, cancel.Token));

        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));
    }

    private sealed class CancelOnProgress(CancellationTokenSource cancel) : IProgress<double>
    {
        public void Report(double fraction)
        {
            if (fraction > 0)
                cancel.Cancel();
        }
    }

    /// <summary>Answers every request with <paramref name="length"/> generated zero bytes.</summary>
    private sealed class FakeHandler(long length) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new GeneratedContent(length) });
    }

    private sealed class GeneratedContent(long length) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new GeneratedStream(length));

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            new GeneratedStream(length).CopyToAsync(stream);

        protected override bool TryComputeLength(out long computedLength)
        {
            computedLength = length;
            return true;
        }
    }

    /// <summary>A read-only stream of <paramref name="length"/> zero bytes, honouring cancellation.</summary>
    private sealed class GeneratedStream(long length) : Stream
    {
        private long _remaining = length;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => length - _remaining; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = (int)Math.Min(buffer.Length, _remaining);
            buffer[..read].Clear();
            _remaining -= read;
            return read;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
