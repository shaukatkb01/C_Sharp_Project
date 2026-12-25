using System.Security.Cryptography;
using System.Text;

namespace SupplyBranchWeb.Helpers
{
    public static class PasswordCredential
    {
        private const int Iterations = 600000;
        private const int SaltSize = 16;
        private const int KeySize = 16;
        private const string Prefix = "P1:";

            public static string Hash(string password)
            {
                if (string.IsNullOrEmpty(password))
                    throw new ArgumentException("Password cannot be empty.", nameof(password));

                byte[] salt = new byte[SaltSize];
                using (RandomNumberGenerator random = RandomNumberGenerator.Create())
                    random.GetBytes(salt);

                byte[] key = DeriveKey(password, salt);
                return Prefix + ToBase64Url(salt) + ":" + ToBase64Url(key);
            }

            public static bool Verify(string storedCredential, string password, out bool needsUpgrade)
            {
                needsUpgrade = false;
                if (storedCredential == null || password == null)
                    return false;

                if (!storedCredential.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    needsUpgrade = FixedTimeEquals(Encoding.UTF8.GetBytes(storedCredential), Encoding.UTF8.GetBytes(password));
                    return needsUpgrade;
                }

                string[] parts = storedCredential.Substring(Prefix.Length).Split(':');
                if (parts.Length != 2)
                    return false;

                try
                {
                    byte[] salt = FromBase64Url(parts[0]);
                    byte[] expected = FromBase64Url(parts[1]);
                    if (salt.Length != SaltSize || expected.Length != KeySize)
                        return false;

                    byte[] actual = DeriveKey(password, salt);
                    return FixedTimeEquals(expected, actual);
                }
                catch (FormatException)
                {
                    return false;
                }
            }

            public static bool IsHashed(string credential) =>
                credential != null && credential.StartsWith(Prefix, StringComparison.Ordinal);

            private static string ToBase64Url(byte[] value) =>
                Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

            private static byte[] FromBase64Url(string value)
            {
                string base64 = value.Replace('-', '+').Replace('_', '/');
                base64 = base64.PadRight(base64.Length + ((4 - base64.Length % 4) % 4), '=');
                return Convert.FromBase64String(base64);
            }

            private static byte[] DeriveKey(string password, byte[] salt)
            {
    #if NET6_0_OR_GREATER
                return Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
    #else
                using (var derive = new Rfc2898DeriveBytes(password, salt, Iterations, HashAlgorithmName.SHA256))
                    return derive.GetBytes(KeySize);
    #endif
            }

            private static bool FixedTimeEquals(byte[] left, byte[] right)
            {
                if (left.Length != right.Length)
                    return false;

                int difference = 0;
                for (int i = 0; i < left.Length; i++)
                    difference |= left[i] ^ right[i];

                return difference == 0;
            }
    }
}
