// Windows.Security.Cryptography.Core key derivation and symmetric encryption
// for managed games under Wine, whose cryptowinrt.dll has none of these
// classes. Computed with .NET's own HMAC and AES, which give the same bytes
// as Windows' CNG: Lara Croft GO's save encryption (PBKDF2_SHA1 into
// AES_CBC) failed, the game took its saves for corrupt, and startup stopped.
using System;
using System.Security.Cryptography;
using Windows.Storage.Streams;
using AppxPortable.WinRT;

namespace Windows.Security.Cryptography
{
    public static partial class CryptographicBuffer
    {
        public static void CopyToByteArray(IBuffer buffer, out byte[] value) { value = buffer == null ? null : CryptoBytes.Read(buffer); }
        public static IBuffer CreateFromByteArray(byte[] value) { return ArrayBuffer.Create(value == null ? new byte[0] : (byte[])value.Clone()); }
    }
}

namespace Windows.Security.Cryptography.Core
{
    public sealed class CryptographicKey
    {
        internal readonly byte[] Material;
        internal readonly string Algorithm;
        internal CryptographicKey(string algorithm, byte[] material) { Algorithm = algorithm; Material = material; }
        public uint KeySize { get { return checked((uint)Material.Length * 8); } }
    }

    public sealed class KeyDerivationParameters
    {
        private KeyDerivationParameters(IBuffer salt, uint iterations) { KdfGenericBinary = salt; IterationCount = iterations; }
        public static KeyDerivationParameters BuildForPbkdf2(IBuffer pbkdf2Salt, uint iterationCount)
        {
            if (pbkdf2Salt == null) throw new ArgumentNullException("pbkdf2Salt");
            if (iterationCount == 0) throw new ArgumentException("PBKDF2 needs at least one iteration", "iterationCount");
            return new KeyDerivationParameters(pbkdf2Salt, iterationCount);
        }
        public IBuffer KdfGenericBinary { get; set; }
        public uint IterationCount { get; private set; }
    }

    public sealed class KeyDerivationAlgorithmProvider
    {
        private readonly string name;
        private KeyDerivationAlgorithmProvider(string name) { this.name = name; }
        // KeyDerivationAlgorithmNames' PBKDF2 family; the names match exactly, as Windows'.
        public static KeyDerivationAlgorithmProvider OpenAlgorithm(string algorithm)
        {
            switch (algorithm)
            {
                case "PBKDF2_MD5": case "PBKDF2_SHA1": case "PBKDF2_SHA256": case "PBKDF2_SHA384": case "PBKDF2_SHA512":
                    return new KeyDerivationAlgorithmProvider(algorithm);
            }
            throw new NotSupportedException("Key derivation algorithm is not implemented: " + algorithm);
        }
        public string AlgorithmName { get { return name; } }
        public CryptographicKey CreateKey(IBuffer keyMaterial)
        {
            if (keyMaterial == null) throw new ArgumentNullException("keyMaterial");
            return new CryptographicKey(name, CryptoBytes.Read(keyMaterial));
        }
    }

    public sealed class SymmetricKeyAlgorithmProvider
    {
        private readonly string name;
        private SymmetricKeyAlgorithmProvider(string name) { this.name = name; }
        // SymmetricAlgorithmNames' AES modes without authentication.
        public static SymmetricKeyAlgorithmProvider OpenAlgorithm(string algorithm)
        {
            switch (algorithm)
            {
                case "AES_CBC": case "AES_CBC_PKCS7": case "AES_ECB": case "AES_ECB_PKCS7":
                    return new SymmetricKeyAlgorithmProvider(algorithm);
            }
            throw new NotSupportedException("Symmetric algorithm is not implemented: " + algorithm);
        }
        public string AlgorithmName { get { return name; } }
        public uint BlockLength { get { return 16; } }
        public CryptographicKey CreateSymmetricKey(IBuffer keyMaterial)
        {
            if (keyMaterial == null) throw new ArgumentNullException("keyMaterial");
            byte[] material = CryptoBytes.Read(keyMaterial);
            if (material.Length != 16 && material.Length != 24 && material.Length != 32)
                throw new ArgumentException("AES keys are 128, 192 or 256 bits", "keyMaterial");
            return new CryptographicKey(name, material);
        }
    }

    public static class CryptographicEngine
    {
        public static IBuffer Encrypt(CryptographicKey key, IBuffer data, IBuffer iv) { return Transform(key, data, iv, true); }
        public static IBuffer Decrypt(CryptographicKey key, IBuffer data, IBuffer iv) { return Transform(key, data, iv, false); }

        private static IBuffer Transform(CryptographicKey key, IBuffer data, IBuffer iv, bool encrypt)
        {
            if (key == null) throw new ArgumentNullException("key");
            if (data == null) throw new ArgumentNullException("data");
            if (!key.Algorithm.StartsWith("AES_", StringComparison.Ordinal)) throw new ArgumentException("Not a symmetric key", "key");
            bool cbc = key.Algorithm.StartsWith("AES_CBC", StringComparison.Ordinal), padded = key.Algorithm.EndsWith("_PKCS7", StringComparison.Ordinal);
            byte[] input = CryptoBytes.Read(data);
            byte[] vector = iv == null ? null : CryptoBytes.Read(iv);
            if (cbc && (vector == null || vector.Length != 16)) throw new ArgumentException("AES_CBC needs a 16-byte IV", "iv");
            // Without padding, as Windows, the data must be whole blocks.
            if (!padded && input.Length % 16 != 0) throw new ArgumentException("Data is not a whole number of AES blocks", "data");
            using (var aes = Aes.Create())
            {
                aes.Mode = cbc ? CipherMode.CBC : CipherMode.ECB;
                aes.Padding = padded ? PaddingMode.PKCS7 : PaddingMode.None;
                aes.Key = key.Material;
                aes.IV = vector ?? new byte[16];
                using (ICryptoTransform transform = encrypt ? aes.CreateEncryptor() : aes.CreateDecryptor())
                {
                    try { return ArrayBuffer.Create(transform.TransformFinalBlock(input, 0, input.Length)); }
                    catch (CryptographicException error) { throw new ArgumentException("Data does not decrypt with this key", "data", error); }
                }
            }
        }

        public static IBuffer DeriveKeyMaterial(CryptographicKey key, KeyDerivationParameters parameters, uint desiredKeySize)
        {
            if (key == null) throw new ArgumentNullException("key");
            if (parameters == null) throw new ArgumentNullException("parameters");
            if (!key.Algorithm.StartsWith("PBKDF2_", StringComparison.Ordinal)) throw new ArgumentException("Not a key derivation key", "key");
            byte[] salt = parameters.KdfGenericBinary == null ? new byte[0] : CryptoBytes.Read(parameters.KdfGenericBinary);
            using (HMAC hmac = Hmac(key.Algorithm.Substring(7), key.Material))
                return ArrayBuffer.Create(Pbkdf2(hmac, salt, parameters.IterationCount, checked((int)desiredKeySize)));
        }

        private static HMAC Hmac(string hash, byte[] secret)
        {
            switch (hash)
            {
                case "MD5": return new HMACMD5(secret);
                case "SHA1": return new HMACSHA1(secret);
                case "SHA256": return new HMACSHA256(secret);
                case "SHA384": return new HMACSHA384(secret);
                case "SHA512": return new HMACSHA512(secret);
            }
            throw new NotSupportedException("PBKDF2 hash is not implemented: " + hash);
        }

        // RFC 8018 PBKDF2: block i is U1 ^ ... ^ Uc, U1 = PRF(salt || INT(i)).
        private static byte[] Pbkdf2(HMAC prf, byte[] salt, uint iterations, int length)
        {
            var output = new byte[length];
            var block = new byte[salt.Length + 4];
            global::System.Buffer.BlockCopy(salt, 0, block, 0, salt.Length);
            int size = prf.HashSize / 8, offset = 0;
            for (uint index = 1; offset < length; ++index)
            {
                block[salt.Length] = (byte)(index >> 24); block[salt.Length + 1] = (byte)(index >> 16);
                block[salt.Length + 2] = (byte)(index >> 8); block[salt.Length + 3] = (byte)index;
                byte[] u = prf.ComputeHash(block), t = (byte[])u.Clone();
                for (uint round = 1; round < iterations; ++round)
                {
                    u = prf.ComputeHash(u);
                    for (int i = 0; i < size; ++i) t[i] ^= u[i];
                }
                int count = Math.Min(size, length - offset);
                global::System.Buffer.BlockCopy(t, 0, output, offset, count);
                offset += count;
            }
            return output;
        }
    }
}

namespace AppxPortable.WinRT
{
    internal static class CryptoBytes
    {
        internal static byte[] Read(IBuffer buffer)
        {
            var bytes = new byte[checked((int)buffer.Length)];
            StorageBuffer.Copy(buffer, bytes, 0, bytes.Length, false);
            return bytes;
        }
    }
}
