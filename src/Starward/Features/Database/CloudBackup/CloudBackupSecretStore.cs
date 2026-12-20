using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Starward.Features.Database.CloudBackup;

/// <summary>
/// DPAPI-backed (Windows CurrentUser) local credential store for cloud backup passwords and S3 secret keys.
/// Stored strictly under %LocalAppData%\Starward\ outside UserDataFolder so database backups never leak secrets.
/// </summary>
internal static class CloudBackupSecretStore
{
    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Starward.CloudBackup.DPAPI.v1");

    private static string SecretsFilePath =>
        Path.Combine(CloudBackupService.ProfileDirectory, "cloud_backup_secrets.dpapi");

    public static CloudBackupSecrets Load()
    {
        return TryLoad(out var secrets, out _) ? secrets : new CloudBackupSecrets();
    }

    public static CloudBackupSecrets LoadStrict()
    {
        if (!TryLoad(out var secrets, out string? error))
        {
            throw new CryptographicException(error ?? Lang.CloudBackup_CannotDecrypt);
        }
        return secrets;
    }

    public static bool TryLoad(out CloudBackupSecrets secrets, out string? errorMessage)
    {
        string path = SecretsFilePath;
        if (!File.Exists(path))
        {
            secrets = new CloudBackupSecrets();
            errorMessage = null;
            return true;
        }
        byte[]? protectedBytes = null;
        byte[]? plainBytes = null;
        try
        {
            protectedBytes = File.ReadAllBytes(path);
            if (protectedBytes.Length == 0)
            {
                secrets = new CloudBackupSecrets();
                errorMessage = Lang.CloudBackup_InvalidCredentials;
                return false;
            }
            plainBytes = Unprotect(protectedBytes);
            var parsed = JsonSerializer.Deserialize(plainBytes, CloudBackupJsonContext.Default.CloudBackupSecrets);
            if (parsed is null)
            {
                secrets = new CloudBackupSecrets();
                errorMessage = Lang.CloudBackup_InvalidCredentials;
                return false;
            }
            secrets = parsed;
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            secrets = new CloudBackupSecrets();
            errorMessage = string.Format(Lang.CloudBackup_DecryptFailed, ex.Message);
            return false;
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
    }

    public static void Save(CloudBackupSecrets secrets)
    {
        string path = SecretsFilePath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        byte[] plainBytes = JsonSerializer.SerializeToUtf8Bytes(secrets, CloudBackupJsonContext.Default.CloudBackupSecrets);
        try
        {
            byte[] protectedBytes = Protect(plainBytes);
            string tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, protectedBytes);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public static void Delete()
    {
        try
        {
            string path = SecretsFilePath;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch { }
    }

    private static unsafe byte[] Protect(byte[] plainBytes)
    {
        fixed (byte* pPlain = plainBytes)
        fixed (byte* pEntropy = Entropy)
        {
            var dataIn = new DATA_BLOB { cbData = plainBytes.Length, pbData = (nint)pPlain };
            var entropyBlob = new DATA_BLOB { cbData = Entropy.Length, pbData = (nint)pEntropy };
            DATA_BLOB dataOut = default;

            if (!CryptProtectData(ref dataIn, null, ref entropyBlob, 0, 0, CRYPTPROTECT_UI_FORBIDDEN, ref dataOut))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptProtectData failed.");
            }
            try
            {
                byte[] result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, dataOut.cbData);
                return result;
            }
            finally
            {
                if (dataOut.pbData != 0)
                {
                    LocalFree(dataOut.pbData);
                }
            }
        }
    }

    private static unsafe byte[] Unprotect(byte[] protectedBytes)
    {
        fixed (byte* pProtected = protectedBytes)
        fixed (byte* pEntropy = Entropy)
        {
            var dataIn = new DATA_BLOB { cbData = protectedBytes.Length, pbData = (nint)pProtected };
            var entropyBlob = new DATA_BLOB { cbData = Entropy.Length, pbData = (nint)pEntropy };
            DATA_BLOB dataOut = default;

            if (!CryptUnprotectData(ref dataIn, 0, ref entropyBlob, 0, 0, CRYPTPROTECT_UI_FORBIDDEN, ref dataOut))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptUnprotectData failed.");
            }
            try
            {
                byte[] result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, dataOut.cbData);
                return result;
            }
            finally
            {
                if (dataOut.pbData != 0)
                {
                    if (dataOut.cbData > 0)
                    {
                        NativeMemory.Clear((void*)dataOut.pbData, (nuint)dataOut.cbData);
                    }
                    LocalFree(dataOut.pbData);
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        ref DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        nint ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        int dwFlags,
        ref DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);
}
