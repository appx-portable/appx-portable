// Read adapters over real WinRT streams and IBufferByteAccess. No shadow files.
using System;
using System.Threading;
using System.Threading.Tasks;

using Windows.Storage.Streams;

using AppxPortable.WinRT;
namespace System.IO
{
    public static class WindowsRuntimeStreamExtensions
    {
        // A random-access stream reads, and writes when the WinRT stream can.
        public static Stream AsStream(this IRandomAccessStream source)
        {
            if (source == null) throw new ArgumentNullException("source");
            return new WinRtStream(source.CanRead ? source : null, source.CanWrite ? source : null, source);
        }
        // The buffer size tunes .NET's own buffering; reads and writes go straight to the WinRT stream.
        public static Stream AsStream(this IRandomAccessStream source, int bufferSize) { BufferSize(bufferSize); return AsStream(source); }
        public static Stream AsStreamForRead(this IInputStream source)
        {
            if (source == null) throw new ArgumentNullException("source");
            return new WinRtStream(source, null, source as IRandomAccessStream);
        }
        public static Stream AsStreamForRead(this IInputStream source, int bufferSize) { BufferSize(bufferSize); return AsStreamForRead(source); }
        public static Stream AsStreamForWrite(this IOutputStream source)
        {
            if (source == null) throw new ArgumentNullException("source");
            return new WinRtStream(null, source, source as IRandomAccessStream);
        }
        public static Stream AsStreamForWrite(this IOutputStream source, int bufferSize) { BufferSize(bufferSize); return AsStreamForWrite(source); }
        private static void BufferSize(int value) { if (value < 0) throw new ArgumentOutOfRangeException("bufferSize"); }

        private sealed class WinRtStream : Stream
        {
            private IInputStream input;
            private IOutputStream output;
            private readonly IRandomAccessStream random;
            private readonly SemaphoreSlim gate = new SemaphoreSlim(1);
            internal WinRtStream(IInputStream input, IOutputStream output, IRandomAccessStream random) { this.input = input; this.output = output; this.random = random; }
            private bool Disposed { get { return input == null && output == null; } }
            private void Open() { if (Disposed) throw new ObjectDisposedException("WinRT stream"); }
            public override bool CanRead { get { return input != null; } }
            public override bool CanSeek { get { return !Disposed && random != null; } }
            public override bool CanWrite { get { return output != null; } }
            public override long Length { get { Open(); if (random == null) throw new NotSupportedException("WinRT stream cannot seek"); return checked((long)random.Size); } }
            public override long Position
            {
                get { Open(); if (random == null) throw new NotSupportedException("WinRT stream cannot seek"); return checked((long)random.Position); }
                set { Seek(value, SeekOrigin.Begin); }
            }
            public override void Flush()
            {
                Open();
                if (output != null) output.FlushAsync().AsTask().GetAwaiter().GetResult();
            }
            public override void SetLength(long value)
            {
                Open();
                if (output == null || random == null) throw new NotSupportedException("WinRT stream cannot change its length");
                if (value < 0) throw new ArgumentOutOfRangeException("value");
                random.Size = (ulong)value;
            }
            public override void Write(byte[] buffer, int offset, int count) { WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult(); }
            public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                if (buffer == null) throw new ArgumentNullException("buffer");
                if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException("offset");
                Open(); if (output == null) throw new NotSupportedException("Read-only WinRT stream");
                cancellationToken.ThrowIfCancellationRequested();
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    Open();
                    // Each call writes all its bytes, as Stream.Write requires.
                    while (count > 0)
                    {
                        byte[] chunk = new byte[count];
                        global::System.Buffer.BlockCopy(buffer, offset, chunk, 0, count);
                        uint written = await output.WriteAsync(ArrayBuffer.Create(chunk)).AsTask(cancellationToken).ConfigureAwait(false);
                        if (written == 0 || written > (uint)count) throw new IOException("WinRT stream wrote " + written + " of " + count + " bytes");
                        offset += (int)written; count -= (int)written;
                    }
                }
                finally { gate.Release(); }
            }
            public override async Task FlushAsync(CancellationToken cancellationToken)
            {
                Open();
                if (output != null) await output.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);
            }
            public override int Read(byte[] buffer, int offset, int count) { return ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult(); }
            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                if (buffer == null) throw new ArgumentNullException("buffer");
                if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException("offset");
                Open(); if (input == null) throw new NotSupportedException("Write-only WinRT stream");
                cancellationToken.ThrowIfCancellationRequested();
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    Open();
                    if (count == 0) return 0;
                    var target = new global::Windows.Storage.Streams.Buffer((uint)count);
                    IBuffer result = await input.ReadAsync(target, (uint)count, InputStreamOptions.Partial).AsTask(cancellationToken).ConfigureAwait(false);
                    if (result == null || result.Length > (uint)count) throw new IOException("WinRT returned an invalid read buffer");
                    int length = checked((int)result.Length);
                    StorageBuffer.Copy(result, buffer, offset, length, false);
                    return length;
                }
                finally { gate.Release(); }
            }
            public override long Seek(long offset, SeekOrigin origin)
            {
                Open(); if (random == null) throw new NotSupportedException("WinRT stream cannot seek");
                gate.Wait();
                try
                {
                    Open(); long basis;
                    switch (origin) { case SeekOrigin.Begin: basis = 0; break; case SeekOrigin.Current: basis = Position; break; case SeekOrigin.End: basis = Length; break; default: throw new ArgumentException("Invalid seek origin", "origin"); }
                    long position;
                    try { position = checked(basis + offset); } catch (OverflowException error) { throw new IOException("Invalid stream position", error); }
                    if (position < 0) throw new IOException("Cannot seek before the start of the stream");
                    random.Seek((ulong)position); return position;
                }
                finally { gate.Release(); }
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    gate.Wait();
                    try
                    {
                        if (output != null) { try { output.FlushAsync().AsTask().GetAwaiter().GetResult(); } catch (NotImplementedException) { } }
                        IDisposable value = (IDisposable)input ?? output;
                        input = null; output = null;
                        if (value != null) value.Dispose();
                    }
                    finally { gate.Release(); }
                }
                base.Dispose(disposing);
            }
        }
    }

    // Opening StorageFile streams as .NET streams, as System.Runtime.WindowsRuntime does.
    public static class WindowsRuntimeStorageExtensions
    {
        private static global::Windows.Storage.StorageFile File(global::Windows.Storage.IStorageFile file)
        {
            if (file == null) throw new ArgumentNullException("windowsRuntimeFile");
            var storage = file as global::Windows.Storage.StorageFile;
            if (storage == null) throw new NotSupportedException("Only StorageFile objects open as .NET streams");
            return storage;
        }
        public static async Task<Stream> OpenStreamForReadAsync(this global::Windows.Storage.IStorageFile windowsRuntimeFile)
        {
            var stream = await File(windowsRuntimeFile).OpenAsync(global::Windows.Storage.FileAccessMode.Read).AsTask().ConfigureAwait(false);
            return stream.AsStreamForRead();
        }
        public static async Task<Stream> OpenStreamForWriteAsync(this global::Windows.Storage.IStorageFile windowsRuntimeFile)
        {
            var stream = await File(windowsRuntimeFile).OpenAsync(global::Windows.Storage.FileAccessMode.ReadWrite).AsTask().ConfigureAwait(false);
            return stream.AsStream();
        }
    }
}
namespace System.Runtime.InteropServices.WindowsRuntime
{
    public static class WindowsRuntimeBufferExtensions
    {
        public static IBuffer AsBuffer(this byte[] source)
        {
            if (source == null) throw new ArgumentNullException("source");
            return ArrayBuffer.Create(source);
        }
        public static byte[] ToArray(this IBuffer source)
        {
            if (source == null) throw new ArgumentNullException("source");
            byte[] result = new byte[checked((int)source.Length)];
            StorageBuffer.Copy(source, result, 0, result.Length, false);
            return result;
        }
    }
}
