using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ChecklistBridge.Core.Configuration;

/// <summary>
/// Защита конфиденциальных данных (паролей и строк подключения) средствами Windows DPAPI.
/// </summary>
public static class DpapiSecretProtector
{
    private const string Prefix = "dpapi:";
    private const int CryptprotectUiForbidden = 0x1;
    private const int CryptprotectLocalMachine = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static string Protect(string? plainText, bool localMachineScope = true)
    {
        if (string.IsNullOrEmpty(plainText))
            return string.Empty;

        if (plainText.StartsWith(Prefix, StringComparison.Ordinal))
            return plainText;

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI поддерживается только в Windows.");

        byte[] raw = Encoding.UTF8.GetBytes(plainText);
        var inBlob = new DataBlob { cbData = raw.Length, pbData = Marshal.AllocHGlobal(raw.Length) };
        DataBlob outBlob = default;

        try
        {
            Marshal.Copy(raw, 0, inBlob.pbData, raw.Length);
            int flags = CryptprotectUiForbidden | (localMachineScope ? CryptprotectLocalMachine : 0);
            if (!CryptProtectData(ref inBlob, AppBranding.TechnicalName, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, out outBlob))
            {
                throw new InvalidOperationException($"Не удалось зашифровать секрет через DPAPI (код Win32: {Marshal.GetLastWin32Error()}).");
            }

            byte[] encrypted = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, encrypted, 0, outBlob.cbData);
            return Prefix + Convert.ToBase64String(encrypted);
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    public static string Unprotect(string? storedValue)
    {
        if (string.IsNullOrEmpty(storedValue))
            return string.Empty;

        if (!storedValue.StartsWith(Prefix, StringComparison.Ordinal))
            return storedValue;

        if (!OperatingSystem.IsWindows())
            return string.Empty;

        byte[] encrypted = Convert.FromBase64String(storedValue.Substring(Prefix.Length));
        var inBlob = new DataBlob { cbData = encrypted.Length, pbData = Marshal.AllocHGlobal(encrypted.Length) };
        DataBlob outBlob = default;

        try
        {
            Marshal.Copy(encrypted, 0, inBlob.pbData, encrypted.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out outBlob))
            {
                return string.Empty;
            }

            byte[] plain = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plain, 0, outBlob.cbData);
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}
