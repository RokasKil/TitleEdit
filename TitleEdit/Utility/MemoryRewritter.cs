using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TitleEdit.Utility;

public class MemoryRewriter : IDisposable
{
    private const uint PageExecuteReadwrite = 0x40;

    [DllImport("kernel32.dll")]
    private static extern bool VirtualProtect(IntPtr lpAddress, nuint dwSize, uint flNewProtect, out uint lpflOldProtect);

    [DllImport("kernel32.dll")]
    private static extern bool FlushInstructionCache(IntPtr hProcess, IntPtr lpBaseAddress, nuint dwSize);


    private readonly IntPtr address;
    private readonly byte[] originalValue;
    private readonly bool instructionCode;

    public MemoryRewriter(string signature, string value, bool instructionCode = true)
    {
        this.instructionCode = instructionCode;
        address = Services.SigScanner.ScanModule(signature);
        Services.Log.Debug($"Rewriting {address:X} ({signature}) with '{value}'");
        var byteValue = Convert.FromHexString(value.Replace(" ", ""));
        originalValue = new byte[byteValue.Length];
        Marshal.Copy(address, originalValue, 0, originalValue.Length);
        Write(address, byteValue, instructionCode);
    }

    private static void Write(IntPtr address, byte[] bytes, bool instructionCode)
    {
        if (!VirtualProtect(address, (nuint)bytes.Length, PageExecuteReadwrite, out uint oldProtect))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            Marshal.Copy(bytes, 0, address, bytes.Length);
        }
        finally
        {
            VirtualProtect(address, (nuint)bytes.Length, oldProtect, out _);
            if (instructionCode)
                FlushInstructionCache(Process.GetCurrentProcess().Handle, address, (nuint)bytes.Length);
        }
    }

    public void Dispose()
    {
        Write(address, originalValue, instructionCode);
    }
}