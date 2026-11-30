using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System.Profile;
class StorageIoProjectionTest
{
    [DllImport("combase.dll")] static extern int RoInitialize(uint apartment);
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static async Task Run()
    {
        byte[] shared = new byte[] { 1, 2, 3 };
        IBuffer sharedBuffer = shared.AsBuffer(); shared[0] = 9;
        Check(sharedBuffer.ToArray()[0] == 9, "AsBuffer must share array storage");
        var capacity = new Windows.Storage.Streams.Buffer(3);
        Check(capacity.Capacity == 3 && capacity.Length == 0, "native buffer capacity/default length");
        try { capacity.Length = 4; throw new Exception("buffer length overflow accepted"); } catch (ArgumentException) { }
        try { new Windows.Storage.Streams.Buffer(uint.MaxValue); throw new Exception("oversized buffer accepted"); } catch (OutOfMemoryException) { }
        string path = Path.GetFullPath("payload-đá.bin");
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes("native bytes 💎\0tail\n");
        File.WriteAllBytes(path, bytes);
        var lookup = StorageFile.GetFileFromPathAsync(path);
        Check(lookup.Id != 0, "native async ID");
        StorageFile file = await lookup;
        Check(file.Path == path && file.Name == Path.GetFileName(path), "StorageFile metadata");
        using (IRandomAccessStreamWithContentType native = await file.OpenReadAsync())
        {
            IBuffer written = await native.ReadAsync(sharedBuffer, 3, InputStreamOptions.None);
            Check(ReferenceEquals(written, sharedBuffer) && shared[0] == bytes[0] && shared[2] == bytes[2], "native read updates the original array");
        }
        using (IRandomAccessStreamWithContentType native = await file.OpenReadAsync())
        using (Stream stream = native.AsStream())
        {
            Check(stream.CanRead && stream.CanSeek && !stream.CanWrite, "read-only stream capabilities");
            Check(stream.Length == bytes.Length && stream.Position == 0, "stream size/position");
            byte[] actual = new byte[bytes.Length + 7];
            int first = stream.Read(actual, 2, 3);
            Check(first == 3 && actual[2] == bytes[0] && stream.Position == 3, "offset read and native position");
            stream.Seek(-2, SeekOrigin.End);
            Check(stream.ReadByte() == bytes[bytes.Length - 2] && stream.ReadByte() == bytes[bytes.Length - 1] && stream.ReadByte() == -1, "seek and EOF");
            stream.Seek((1L << 33) + 7, SeekOrigin.Begin);
            Check(stream.Position == (1L << 33) + 7 && stream.ReadByte() == -1, "64-bit stream position on x86");
            stream.Seek(0, SeekOrigin.Begin);
            int read = await stream.ReadAsync(actual, 1, bytes.Length);
            Check(read == bytes.Length, "async read length");
            for (int i = 0; i < read; ++i) Check(actual[i + 1] == bytes[i], "native file bytes");
            stream.Seek(0, SeekOrigin.Begin);
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true, 128, true))
                Check(await reader.ReadToEndAsync() == System.Text.Encoding.UTF8.GetString(bytes), "StreamReader UTF8/NUL");
            try { stream.WriteByte(1); throw new Exception("write accepted"); } catch (NotSupportedException) { }
            try { stream.Seek(-1, SeekOrigin.Begin); throw new Exception("negative seek accepted"); } catch (IOException) { }
        }
        // Lara Croft GO encrypts its saves with PBKDF2_SHA1 keys and AES_CBC.
        {
            var kdf = Windows.Security.Cryptography.Core.KeyDerivationAlgorithmProvider.OpenAlgorithm("PBKDF2_SHA1");
            var rfc6070 = Windows.Security.Cryptography.Core.CryptographicEngine.DeriveKeyMaterial(
                kdf.CreateKey(System.Text.Encoding.UTF8.GetBytes("password").AsBuffer()),
                Windows.Security.Cryptography.Core.KeyDerivationParameters.BuildForPbkdf2(System.Text.Encoding.UTF8.GetBytes("salt").AsBuffer(), 2), 20);
            Check(BitConverter.ToString(rfc6070.ToArray()) == "EA-6C-01-4D-C7-2D-6F-8C-CD-1E-D9-2A-CE-1D-41-F0-D8-DE-89-57", "PBKDF2_SHA1 RFC 6070 vector");
            var aes = Windows.Security.Cryptography.Core.SymmetricKeyAlgorithmProvider.OpenAlgorithm("AES_CBC");
            Func<string, byte[]> hex = h => Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray();
            var key = aes.CreateSymmetricKey(hex("2b7e151628aed2a6abf7158809cf4f3c").AsBuffer());
            var iv = hex("000102030405060708090a0b0c0d0e0f").AsBuffer();
            var cipher = Windows.Security.Cryptography.Core.CryptographicEngine.Encrypt(key, hex("6bc1bee22e409f96e93d7e117393172a").AsBuffer(), iv);
            Check(BitConverter.ToString(cipher.ToArray()) == "76-49-AB-AC-81-19-B2-46-CE-E9-8E-9B-12-E9-19-7D", "AES_CBC SP 800-38A vector");
            byte[] plain;
            Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(Windows.Security.Cryptography.Core.CryptographicEngine.Decrypt(key, cipher, iv), out plain);
            Check(plain.SequenceEqual(hex("6bc1bee22e409f96e93d7e117393172a")), "AES_CBC decrypts its own output");
            // Lara's shape: a derived 256-bit key over whole blocks.
            var derived = Windows.Security.Cryptography.Core.CryptographicEngine.DeriveKeyMaterial(kdf.CreateKey(bytes.AsBuffer()),
                Windows.Security.Cryptography.Core.KeyDerivationParameters.BuildForPbkdf2(hex("0102030405060708").AsBuffer(), 1000), 32);
            var save = aes.CreateSymmetricKey(derived);
            Check(save.KeySize == 256, "derived key size");
            var block = new byte[32]; block[0] = 42;
            byte[] back;
            Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(Windows.Security.Cryptography.Core.CryptographicEngine.Decrypt(save,
                Windows.Security.Cryptography.Core.CryptographicEngine.Encrypt(save, block.AsBuffer(), iv), iv), out back);
            Check(back.SequenceEqual(block), "derived AES_CBC round trip");
            try { Windows.Security.Cryptography.Core.CryptographicEngine.Encrypt(save, new byte[5].AsBuffer(), iv); throw new Exception("partial block accepted"); }
            catch (ArgumentException) { }
        }
        // Unity Store games read and write StorageFile streams as .NET streams.
        using (IRandomAccessStreamWithContentType native = await file.OpenReadAsync())
        using (Stream stream = native.AsStreamForRead(4096))
        {
            byte[] actual = new byte[bytes.Length];
            Check(await stream.ReadAsync(actual, 0, actual.Length) == bytes.Length && actual.SequenceEqual(bytes), "buffered AsStreamForRead");
        }
        try { using (var native = await file.OpenReadAsync()) native.AsStreamForRead(-1); throw new Exception("negative buffer size accepted"); }
        catch (ArgumentOutOfRangeException) { }
        string savePath = Path.GetFullPath("save-đá.bin");
        File.WriteAllBytes(savePath, new byte[] { 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7 });
        StorageFile saveFile = await StorageFile.GetFileFromPathAsync(savePath);
        using (Stream stream = await saveFile.OpenStreamForWriteAsync())
        {
            Check(stream.CanWrite && stream.CanSeek && stream.Position == 0, "write stream capabilities");
            stream.SetLength(0);
            await stream.WriteAsync(bytes, 0, bytes.Length);
            stream.Write(bytes, 0, 3);
            Check(stream.Position == bytes.Length + 3 && stream.Length == bytes.Length + 3, "written length");
        }
        byte[] onDisk = File.ReadAllBytes(savePath);
        Check(onDisk.Length == bytes.Length + 3 && onDisk.Take(bytes.Length).SequenceEqual(bytes) && onDisk.Skip(bytes.Length).SequenceEqual(bytes.Take(3)), "OpenStreamForWriteAsync bytes on disk");
        using (Stream stream = await saveFile.OpenStreamForReadAsync())
        {
            byte[] actual = new byte[onDisk.Length];
            int total = 0, read;
            while ((read = await stream.ReadAsync(actual, total, actual.Length - total)) > 0) total += read;
            Check(total == onDisk.Length && actual.SequenceEqual(onDisk) && !stream.CanWrite, "OpenStreamForReadAsync bytes");
        }
        // The game's pak and saved-device-ID paths use DataReader over a native stream.
        using (var native = await file.OpenReadAsync())
        using (var reader = new DataReader(native))
        {
            DataReaderLoadOperation load = reader.LoadAsync((uint)bytes.Length + 8);
            Check(load.Id != 0 && await load == bytes.Length, "DataReader.LoadAsync returns bytes actually loaded");
            Check(reader.UnconsumedBufferLength == bytes.Length, "loaded bytes are available");
            byte[] actual = new byte[bytes.Length];
            reader.ReadBytes(actual);
            Check(actual.SequenceEqual(bytes) && reader.UnconsumedBufferLength == 0, "DataReader reads the native stream bytes");
            Check(await reader.LoadAsync(8) == 0, "DataReader EOF");
        }
        using (var native = await file.OpenReadAsync())
        using (var reader = new DataReader(native))
        {
            Check(await reader.LoadAsync((uint)bytes.Length) == bytes.Length, "device-ID load length");
            Check(reader.ReadString((uint)bytes.Length) == System.Text.Encoding.UTF8.GetString(bytes), "ReadString UTF8/NUL");
            Check(ReferenceEquals(reader.DetachStream(), native), "detached stream identity");
            reader.Dispose();
            Check(native.Size == (ulong)bytes.Length, "detached stream remains open");
        }
        using (var native = await file.OpenReadAsync())
        using (var reader = new DataReader(native))
        {
            DataReaderLoadOperation load = reader.LoadAsync((uint)bytes.Length);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Windows.Foundation.AsyncOperationCompletedHandler<uint> handler = (sender, status) =>
            {
                try
                {
                    Check(ReferenceEquals(sender, load), "load callback preserves operation identity");
                    Check(status == Windows.Foundation.AsyncStatus.Completed && sender.GetResults() == bytes.Length, "load callback result");
                    completed.SetResult(true);
                }
                catch (Exception error) { completed.SetException(error); }
            };
            load.Completed = handler;
            await completed.Task;
            Check(ReferenceEquals(load.Completed, handler) && load.ErrorCode == null, "load completion delegate round trip");
        }
        // Device-ID reads use OpenAsync(Read), rather than OpenReadAsync.
        using (IRandomAccessStream native = await file.OpenAsync(FileAccessMode.Read))
        using (var reader = new DataReader(native.GetInputStreamAt(0)))
        {
            Check(native.CanRead && !native.CanWrite && native.Size == (ulong)bytes.Length, "OpenAsync read-only stream");
            Check(await reader.LoadAsync((uint)bytes.Length) == bytes.Length &&
                reader.ReadString((uint)bytes.Length) == System.Text.Encoding.UTF8.GetString(bytes), "OpenAsync device-ID text");
        }
        // Saves open their file for ReadWrite, as Bejeweled does when pausing.
        using (IRandomAccessStream writable = await file.OpenAsync(FileAccessMode.ReadWrite))
            Check(writable.CanRead && writable.CanWrite && writable.Size == (ulong)bytes.Length, "OpenAsync read-write stream");
        string gonePath = Path.GetFullPath("open-vanished.bin");
        File.WriteAllBytes(gonePath, bytes);
        StorageFile gone = await StorageFile.GetFileFromPathAsync(gonePath);
        File.Delete(gonePath);
        var failedOpen = gone.OpenAsync(FileAccessMode.Read);
        try { await failedOpen; throw new Exception("deleted file opened"); } catch (FileNotFoundException) { }
        Check(failedOpen.Status == Windows.Foundation.AsyncStatus.Error && failedOpen.ErrorCode is FileNotFoundException, "OpenAsync native failure");
        var local = Windows.Storage.ApplicationData.Current.LocalFolder;
        string localPath = Path.Combine(local.Path, "saved.bin"); File.WriteAllBytes(localPath, bytes);
        StorageFile saved = await local.GetFileAsync("saved.bin");
        Check(saved.Path == localPath, "LocalFolder native lookup");
        Directory.CreateDirectory(Path.Combine(local.Path, "sub"));
        File.WriteAllBytes(Path.Combine(local.Path, "sub", "nested.bin"), bytes);
        Check((await local.GetFileAsync(@"sub\nested.bin")).Name == "nested.bin", "relative subfolder lookup");
        // Practical English Usage keeps its favorites and history in RoamingFolder.
        var roaming = Windows.Storage.ApplicationData.Current.RoamingFolder;
        Check(!string.Equals(Path.GetFullPath(roaming.Path), Path.GetFullPath(local.Path), StringComparison.OrdinalIgnoreCase),
            "RoamingFolder is separate from LocalFolder");
        string roamingPath = Path.Combine(roaming.Path, "roamed.bin"); File.WriteAllBytes(roamingPath, bytes);
        Check((await roaming.GetFileAsync("roamed.bin")).Path == roamingPath, "RoamingFolder native lookup");
        try { await local.GetFileAsync("roamed.bin"); throw new Exception("roaming file visible in LocalFolder"); } catch (FileNotFoundException) { }
        try { await local.GetFileAsync("absent.bin"); throw new Exception("missing local file accepted"); } catch (FileNotFoundException) { }
        try { await local.GetFileAsync(@"..\escape.bin"); throw new Exception("parent traversal accepted"); } catch (ArgumentException) { }
        try { await StorageFile.GetFileFromPathAsync(path + "\0tail"); throw new Exception("NUL path accepted"); } catch (ArgumentException) { }
        var missing = StorageFile.GetFileFromPathAsync(path + ".absent");
        try { await missing; throw new Exception("missing file accepted"); }
        catch (FileNotFoundException) { }
        Check(missing.Status == Windows.Foundation.AsyncStatus.Error && missing.ErrorCode != null, "native async ErrorCode");
        // The game's tips path: package folder, file lookup, then FileIO text.
        StorageFolder installed = Windows.ApplicationModel.Package.Current.InstalledLocation;
        Check(string.Equals(Path.GetFullPath(installed.Path).TrimEnd('\\'), Path.GetFullPath(".").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
            "InstalledLocation is the package folder");
        Check((await installed.GetFileAsync(Path.GetFileName(path))).Path == path, "InstalledLocation file lookup");
        string text = "tips 💎 é\r\nsecond line\r\n";
        var encodings = new[] {
            new { Name = "text-plain.txt", Bytes = System.Text.Encoding.UTF8.GetBytes(text) },
            new { Name = "text-utf8.txt", Bytes = new byte[] { 0xef, 0xbb, 0xbf }.Concat(System.Text.Encoding.UTF8.GetBytes(text)).ToArray() },
            new { Name = "text-utf16le.txt", Bytes = new byte[] { 0xff, 0xfe }.Concat(System.Text.Encoding.Unicode.GetBytes(text)).ToArray() },
            new { Name = "text-utf16be.txt", Bytes = new byte[] { 0xfe, 0xff }.Concat(System.Text.Encoding.BigEndianUnicode.GetBytes(text)).ToArray() } };
        foreach (var encoded in encodings)
        {
            File.WriteAllBytes(encoded.Name, encoded.Bytes);
            Check(await FileIO.ReadTextAsync(await installed.GetFileAsync(encoded.Name)) == text, "FileIO text decoding " + encoded.Name);
        }
        // Windows (windows.storage.dll CEncodingHelpers) checks for a byte-order mark only when
        // at least 3 bytes exist, and decodes UTF-16 as ReadString(bytes / 2).
        File.WriteAllBytes("text-short-bom.txt", new byte[] { 0xff, 0xfe });
        try { await FileIO.ReadTextAsync(await installed.GetFileAsync("text-short-bom.txt")); throw new Exception("2-byte BOM decoded as UTF-16"); }
        catch (Exception error) { if (error.HResult != unchecked((int)0x80070459)) throw; }
        File.WriteAllBytes("text-odd.txt", new byte[] { 0xff, 0xfe, 0x41, 0x00, 0x42 });
        Check(await FileIO.ReadTextAsync(await installed.GetFileAsync("text-odd.txt")) == "A", "odd UTF-16 trailing byte is dropped");
        File.WriteAllBytes("text-empty.txt", new byte[0]);
        Check(await FileIO.ReadTextAsync(await installed.GetFileAsync("text-empty.txt")) == "", "FileIO empty text");
        // Windows rejects bytes that are not UTF-8 when no BOM names another encoding.
        File.WriteAllBytes("text-invalid.txt", new byte[] { 0x41, 0xff, 0x42 });
        try { await FileIO.ReadTextAsync(await installed.GetFileAsync("text-invalid.txt")); throw new Exception("invalid UTF-8 accepted"); }
        catch (Exception error) { if (error.HResult != unchecked((int)0x80070459)) throw; }
        StorageFile vanished = await installed.GetFileAsync("text-empty.txt");
        File.Delete("text-empty.txt");
        try { await FileIO.ReadTextAsync(vanished); throw new Exception("deleted file read"); } catch (FileNotFoundException) { }
        // Windows fails a null file synchronously with E_POINTER.
        try { GC.KeepAlive(FileIO.ReadTextAsync(null)); throw new Exception("null file accepted"); } catch (NullReferenceException) { }
        // The game's first-run device ID: create a LocalFolder file, then write a buffer to it.
        StorageFile created = await local.CreateFileAsync("created.txt");
        Check(created.Path == Path.Combine(local.Path, "created.txt") && new FileInfo(created.Path).Length == 0, "CreateFileAsync makes an empty file");
        try { await local.CreateFileAsync("created.txt"); throw new Exception("existing file replaced by default"); }
        catch (Exception error) { if (error.HResult != unchecked((int)0x800700B7)) throw; }
        await FileIO.WriteBufferAsync(created, System.Text.Encoding.UTF8.GetBytes("device id 💎").AsBuffer());
        Check(File.ReadAllText(created.Path) == "device id 💎", "WriteBufferAsync writes a managed buffer");
        await FileIO.WriteBufferAsync(created, System.Text.Encoding.ASCII.GetBytes("ab").AsBuffer());
        Check(File.ReadAllText(created.Path) == "ab", "WriteBufferAsync replaces the contents with the buffer's Length bytes");
        Check(File.ReadAllText((await local.CreateFileAsync("created.txt", CreationCollisionOption.OpenIfExists)).Path) == "ab", "OpenIfExists keeps the file");
        var idBuffer = new Windows.Storage.Streams.Buffer(3);
        StorageFile emptied = await local.CreateFileAsync("emptied.txt");
        File.WriteAllText(emptied.Path, "old contents");
        await FileIO.WriteBufferAsync(emptied, idBuffer);
        Check(new FileInfo(emptied.Path).Length == 0, "an empty native buffer empties the file");
        StorageFile unique = await local.CreateFileAsync("created.txt", CreationCollisionOption.GenerateUniqueName);
        Check(unique.Name == "created (2).txt" && new FileInfo(unique.Path).Length == 0, "GenerateUniqueName numbers before the extension");
        Check(new FileInfo((await local.CreateFileAsync("created.txt", CreationCollisionOption.ReplaceExisting)).Path).Length == 0, "ReplaceExisting empties the file");
        foreach (string invalid in new[] { "", @"sub\created.txt", "sub/created.txt" })
        {
            try { await local.CreateFileAsync(invalid); throw new Exception("invalid file name accepted: " + invalid); }
            catch (Exception error) { if (error.HResult != unchecked((int)0x8007007B)) throw; }
        }
        try { GC.KeepAlive(FileIO.WriteBufferAsync(created, null)); throw new Exception("null buffer accepted"); } catch (NullReferenceException) { }
        try { GC.KeepAlive(FileIO.WriteBufferAsync(null, idBuffer)); throw new Exception("null file accepted"); } catch (NullReferenceException) { }
        // First-run device-ID generation uses a native memory stream and writer, then detaches its buffer.
        using (var memory = new InMemoryRandomAccessStream())
        using (var writer = new DataWriter(memory))
        {
            Check(memory.CanRead && memory.CanWrite && memory.Size == 0, "native memory-stream capabilities");
            string identifier = "synthetic device 💎\0id";
            uint encoded = writer.WriteString(identifier);
            IBuffer detached = writer.DetachBuffer();
            Check(encoded == System.Text.Encoding.UTF8.GetByteCount(identifier) && detached.Length == encoded, "writer UTF8 byte count");
            using (var reader = DataReader.FromBuffer(detached))
                Check(reader.ReadString(encoded) == identifier, "detached writer buffer contents");
            var target = await local.CreateFileAsync("synthetic-device-id.txt");
            await FileIO.WriteBufferAsync(target, detached);
            Check(File.ReadAllText(target.Path) == identifier, "native writer buffer persists to disk");
        }
        // The game's device token: an unbound package token, read four bytes at a time.
        HardwareToken token = HardwareIdentification.GetPackageSpecificToken(null);
        IBuffer id = token.Id;
        Check(id.Length == 16 && token.Signature.Length == 16 && token.Certificate.Length == 16, "hardware token buffers");
        var groups = new List<byte>();
        using (DataReader reader = DataReader.FromBuffer(id))
        {
            Check(reader.UnconsumedBufferLength == id.Length, "DataReader starts at the buffer's Length");
            for (int i = 0; i < id.Length; i += 4)
            {
                byte[] group = new byte[4];
                reader.ReadBytes(group);
                groups.AddRange(group);
            }
            Check(groups.SequenceEqual(new byte[] { 1, 0, 65, 80, 2, 0, 80, 88, 3, 0, 48, 48, 9, 0, 48, 49 }), "ReadBytes fills the caller's array");
            string deviceToken = "";
            for (int i = 0; i < groups.Count; i += 4)
                if ((groups[i] == 1 || groups[i] == 2 || groups[i] == 3 || groups[i] == 9) && groups[i + 1] == 0)
                    deviceToken += string.Format("{0}{1}", groups[i + 2], groups[i + 3]);
            Check(deviceToken.Length != 0, "the game's hardware-record filter must yield a synthetic device ID");
            Check(reader.UnconsumedBufferLength == 0, "ReadBytes consumes the buffer");
            reader.ReadBytes(new byte[0]);
            try { reader.ReadBytes(new byte[1]); throw new Exception("read past the buffer"); }
            catch (Exception error) { if (error.HResult != unchecked((int)0x8000000B)) throw; }
            IDisposable closable = reader;
            closable.Dispose();
            try { GC.KeepAlive(reader.UnconsumedBufferLength); throw new Exception("closed reader used"); }
            catch (Exception error) { if (error.HResult != unchecked((int)0x80000013)) throw; }
        }
        using (DataReader reader = DataReader.FromBuffer(new byte[] { 7, 8, 9 }.AsBuffer()))
        {
            byte[] managedBytes = new byte[3];
            reader.ReadBytes(managedBytes);
            Check(managedBytes[0] == 7 && managedBytes[2] == 9, "DataReader reads a managed buffer");
        }
        try { HardwareIdentification.GetPackageSpecificToken(new byte[] { 1 }.AsBuffer()); throw new Exception("nonce-bound token accepted"); }
        catch (NotImplementedException) { }
        // The game's device ID digest: UTF-8 bytes, SHA1, then Base64.
        string deviceId = "1234-\u0111\u00e1 \U0001F48E";
        IBuffer binary = Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(deviceId, Windows.Security.Cryptography.BinaryStringEncoding.Utf8);
        var sha1 = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm(Windows.Security.Cryptography.Core.HashAlgorithmNames.Sha1);
        Check(sha1.AlgorithmName == "SHA1" && sha1.HashLength == 20, "SHA1 provider");
        string digest = Windows.Security.Cryptography.CryptographicBuffer.EncodeToBase64String(sha1.HashData(binary));
        using (var managedSha1 = System.Security.Cryptography.SHA1.Create())
            Check(digest == Convert.ToBase64String(managedSha1.ComputeHash(System.Text.Encoding.UTF8.GetBytes(deviceId))), "device ID digest");
        Check(Windows.Security.Cryptography.CryptographicBuffer.EncodeToBase64String(
            Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary("", Windows.Security.Cryptography.BinaryStringEncoding.Utf16BE)) == "",
            "empty string converts to an empty buffer");
        // Windows matches algorithm names exactly.
        try { Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm("sha1"); throw new Exception("lower-case algorithm name accepted"); }
        catch (Exception error) { if (error.HResult != unchecked((int)0x80070490)) throw; }
        byte[] copied = bytes.AsBuffer().ToArray();
        Check(copied.Length == bytes.Length && copied[0] == bytes[0], "buffer extensions");
        // StatsModelView's rank table: a package file read as lines.
        File.WriteAllText("ranks.txt", "Novice\r\nApprentice\nExpert\rMaster\n");
        StorageFile ranks = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///ranks.txt"));
        Check(ranks.Path == Path.GetFullPath("ranks.txt"), "ms-appx resolves in the package: " + ranks.Path);
        IList<string> lines = await FileIO.ReadLinesAsync(ranks);
        Check(lines.Count == 4 && lines[0] == "Novice" && lines[1] == "Apprentice" && lines[2] == "Expert" && lines[3] == "Master",
              "ReadLinesAsync ends lines at CR, LF and CRLF: " + string.Join("|", lines));
        // Saved stats: integers over a sequential stream, little-endian by default.
        File.WriteAllBytes("stats.dat", new byte[] { 1, 0, 0, 0, 0x34, 0x12, 0, 0, 0, 2 });
        StorageFile stats = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///stats.dat"));
        using (IInputStream input = await stats.OpenSequentialReadAsync())
        using (var reader = new DataReader(input))
        {
            Check(await reader.LoadAsync(10) == 10, "sequential stream loads");
            Check(reader.ReadInt32() == 1 && reader.ReadUInt16() == 0x1234 && reader.ReadUInt32() == 0x02000000, "DataReader integers");
            try { reader.ReadInt32(); throw new Exception("read past the end accepted"); }
            catch (Exception error) { Check(error.HResult == unchecked((int)0x8000000B), "E_BOUNDS past the end: " + error.HResult.ToString("x8")); }
        }
        // XboxWrapper's caches: whole-file text (UTF-8, no BOM) and bytes.
        await FileIO.WriteTextAsync(ranks, "xuid \u2713");
        byte[] cachedText = File.ReadAllBytes(ranks.Path);
        Check(System.Text.Encoding.UTF8.GetString(cachedText) == "xuid \u2713" && cachedText[0] == (byte)'x', "WriteTextAsync replaces the text without a BOM");
        await FileIO.WriteBytesAsync(stats, new byte[] { 9, 8 });
        Check(File.ReadAllBytes(stats.Path).Length == 2, "WriteBytesAsync replaces the bytes");
        try { await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///missing-ranks.txt")); throw new Exception("missing package file opened"); }
        catch (Exception error) { Check(error.HResult == unchecked((int)0x80070002), "missing package file fails with file-not-found: " + error.HResult.ToString("x8")); }
        // XboxWrapper.ClearCredentialsForFreshInstall: an empty local folder means a fresh install.
        StorageFolder listed = ApplicationData.Current.LocalFolder;
        foreach (var stale in Directory.GetFileSystemEntries(listed.Path))
            if (Directory.Exists(stale)) Directory.Delete(stale, true); else File.Delete(stale);
        Check((await listed.GetItemsAsync()).Count == 0, "an empty folder lists nothing");
        File.WriteAllText(Path.Combine(listed.Path, "xuid.txt"), "x");
        Directory.CreateDirectory(Path.Combine(listed.Path, "Cache"));
        IReadOnlyList<IStorageItem> items = await listed.GetItemsAsync();
        Check(items.Count == 2 && items.Any(i => i is StorageFile && i.Name == "xuid.txt") && items.Any(i => i is StorageFolder && i.Name == "Cache"),
              "GetItemsAsync lists files and folders as their storage types");
        Console.WriteLine("PASS: managed storage awaits native files and reads seekable streams and buffers");
    }
    [MTAThread]
    static int Main()
    {
        try { Marshal.ThrowExceptionForHR(RoInitialize(1)); Run().GetAwaiter().GetResult(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
