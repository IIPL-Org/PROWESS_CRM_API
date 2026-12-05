using System.Security.Cryptography;
using System.Text;

namespace PROWESS_CRM.Helpers
{
    /// <summary>
    /// AES-256 symmetric encryption helper for sensitive dbo.Client_Technical_Config fields
    /// (Server_Host, Database_Name, DB_User, DB_Password, Connection_String).
    /// Encrypted values are prefixed with "ENC:" to distinguish them from legacy plain-text rows
    /// and prevent accidental double encryption.
    /// </summary>
    public static class TechnicalConfigEncryptionHelper
    {
        private const string EncryptedPrefix = "ENC:";
        private const string DefaultSecretKey = "ProwessCRM_TechConfig_AES256_Key_2026!";

        /// <summary>
        /// Encrypts a plain-text configuration value into an "ENC:" prefixed Base64 AES-256 string.
        /// Returns null/whitespace values unchanged.
        /// </summary>
        public static string? Encrypt(string? plainText, string? secretKey = null)
        {
            if (string.IsNullOrWhiteSpace(plainText))
            {
                return plainText;
            }

            string trimmed = plainText.Trim();
            if (trimmed.StartsWith(EncryptedPrefix, StringComparison.Ordinal) &&
                TryDecryptInternal(trimmed, secretKey, out _))
            {
                return trimmed;
            }

            byte[] keyBytes = DeriveAes256Key(secretKey);
            byte[] plainBytes = Encoding.UTF8.GetBytes(trimmed);

            using var aes = Aes.Create();
            aes.KeySize = 256;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = keyBytes;
            aes.GenerateIV();

            using var encryptor = aes.CreateEncryptor(aes.Key, aes.IV);
            byte[] cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

            byte[] combined = new byte[aes.IV.Length + cipherBytes.Length];
            Buffer.BlockCopy(aes.IV, 0, combined, 0, aes.IV.Length);
            Buffer.BlockCopy(cipherBytes, 0, combined, aes.IV.Length, cipherBytes.Length);

            return EncryptedPrefix + Convert.ToBase64String(combined);
        }

        /// <summary>
        /// Decrypts an "ENC:" prefixed AES-256 value back to plain text.
        /// Legacy plain-text values without the "ENC:" prefix are returned as-is.
        /// </summary>
        public static string? Decrypt(string? storedValue, string? secretKey = null)
        {
            if (string.IsNullOrWhiteSpace(storedValue))
            {
                return storedValue;
            }

            string candidate = storedValue.Trim();
            if (!candidate.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
            {
                return storedValue;
            }

            if (TryDecryptInternal(candidate, secretKey, out string? decrypted))
            {
                return decrypted;
            }

            throw new InvalidOperationException(
                "Failed to decrypt Client_Technical_Config value. Verify TechnicalConfigEncryption:Key matches the key used to encrypt the data.");
        }

        public static bool IsEncrypted(string? value)
        {
            return !string.IsNullOrWhiteSpace(value) &&
                   value.TrimStart().StartsWith(EncryptedPrefix, StringComparison.Ordinal);
        }

        private static bool TryDecryptInternal(string prefixedCipherText, string? secretKey, out string? plainText)
        {
            plainText = null;
            try
            {
                string base64Payload = prefixedCipherText.Substring(EncryptedPrefix.Length);
                byte[] fullCipher = Convert.FromBase64String(base64Payload);

                using var aes = Aes.Create();
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = DeriveAes256Key(secretKey);

                int ivLength = aes.BlockSize / 8;
                if (fullCipher.Length <= ivLength)
                {
                    return false;
                }

                byte[] iv = new byte[ivLength];
                byte[] cipherBytes = new byte[fullCipher.Length - ivLength];
                Buffer.BlockCopy(fullCipher, 0, iv, 0, ivLength);
                Buffer.BlockCopy(fullCipher, ivLength, cipherBytes, 0, cipherBytes.Length);
                aes.IV = iv;

                using var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
                byte[] plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
                plainText = Encoding.UTF8.GetString(plainBytes);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] DeriveAes256Key(string? secretKey)
        {
            string effectiveKey = string.IsNullOrWhiteSpace(secretKey) ? DefaultSecretKey : secretKey.Trim();
            return SHA256.HashData(Encoding.UTF8.GetBytes(effectiveKey));
        }
    }
}

