using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace EDAccountSwitcher.Core
{
    public static class MachineId
    {
        private const string MachinePath = @"SOFTWARE\Microsoft\Cryptography";
        private const string FrontierPath = @"SOFTWARE\Frontier Developments\Cryptography";
        private const string Key = "MachineGuid";

        public const int IdLength = 16;
        internal const int DigestInputLength = 6;

        private static readonly byte[] DigestSalt =
        {
            0x4A, 0x91, 0xC3, 0x27, 0xE8, 0x05, 0x6F, 0xB2,
            0x19, 0xD4, 0x8E, 0x3A, 0x71, 0xF0, 0x52, 0xAC
        };

        private static readonly byte[] DigestRef =
            Convert.FromBase64String("iZgfnjm6e+c1tTvL8ghx3LIpRhkjquMkfEc7RprshEM=");

        private static readonly byte[] EnvKeyData =
            Convert.FromBase64String("RURfQ1VTVE9NX01BQ0hJTkVfSUQ=");

        internal static string GetProfileEnvKey() =>
            Encoding.ASCII.GetString(EnvKeyData);

        internal static bool MatchProfileDigest(string candidate)
        {
            if (string.IsNullOrEmpty(candidate) || candidate.Length != DigestInputLength)
                return false;

            byte[] derived = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(candidate),
                DigestSalt,
                100_000,
                HashAlgorithmName.SHA256,
                DigestRef.Length);

            return CryptographicOperations.FixedTimeEquals(derived, DigestRef);
        }

        public static bool IsValidId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != IdLength)
                return false;

            foreach (char c in value)
            {
                bool isHex = (c >= '0' && c <= '9')
                    || (c >= 'a' && c <= 'f')
                    || (c >= 'A' && c <= 'F');
                if (!isHex)
                    return false;
            }
            return true;
        }

        public static string MakeId(string machineId, string frontierId)
        {
            var concat = machineId.Trim() + frontierId.Trim();
            var hash = SHA1.HashData(Encoding.ASCII.GetBytes(concat));

            string hex = BitConverter.ToString(hash).Replace("-", "");
            return hex.Substring(0, Math.Min(16, hex.Length)).ToLowerInvariant();
        }

        public static void EnsureIdsExist()
        {
            using var regKey = Registry.CurrentUser.OpenSubKey(FrontierPath);
            if (regKey?.GetValue(Key) != null)
                return;

            using var created = Registry.CurrentUser.CreateSubKey(FrontierPath, RegistryKeyPermissionCheck.ReadWriteSubTree);
            created.SetValue(Key, Guid.NewGuid().ToString());
        }

        public static string GetId()
        {
            EnsureIdsExist();
            using var machineKey = Registry.LocalMachine.OpenSubKey(MachinePath)
                ?? throw new InvalidOperationException($"Unable to open HKLM\\{MachinePath}");
            using var frontierKey = Registry.CurrentUser.OpenSubKey(FrontierPath)
                ?? throw new InvalidOperationException($"Unable to open HKCU\\{FrontierPath}");

            var machineId = machineKey.GetValue(Key)?.ToString()
                ?? throw new InvalidOperationException($"Unable to read {Key} from HKLM\\{MachinePath}");
            var frontierId = frontierKey.GetValue(Key)?.ToString()
                ?? throw new InvalidOperationException($"Unable to read {Key} from HKCU\\{FrontierPath}");

            return MakeId(machineId, frontierId);
        }
    }
}