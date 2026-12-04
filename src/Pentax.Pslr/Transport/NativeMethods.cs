using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pentax.Pslr.Transport;

/// <summary>
/// P/Invoke declarations for SCSI Pass-Through, ported from pkTriggerCord's pslr_scsi_win.c.
/// Struct layouts and constants are taken verbatim from the Windows DDK / that source file.
/// </summary>
internal static class NativeMethods
{
    public const uint GenericRead = 0x80000000;
    public const uint GenericWrite = 0x40000000;
    public const uint FileShareRead = 0x00000001;
    public const uint FileShareWrite = 0x00000002;
    public const uint OpenExisting = 3;

    public const uint IoctlScsiPassThroughDirect = 0x4D014;
    public const uint IoctlStorageQueryProperty = 0x2D1400;

    /// <summary>GetDriveType() return value for a removable-media drive - confirmed against a real K200D
    /// (audit P1-9/section 9): it always enumerates this way in USB Mass Storage mode.</summary>
    public const uint DriveRemovable = 2;

    public const byte ScsiIoctlDataOut = 0;
    public const byte ScsiIoctlDataIn = 1;

    // Blittable layout (audit 15 Nov 2026 P-04 / DeepSeek P1-3): the fixed-size CDB and sense buffers are
    // [InlineArray] structs rather than [MarshalAs(ByValArray)] byte[] fields, so DeviceIoControl(ref ...) pins
    // the struct in place instead of running the copying marshaller (and allocating two arrays) on every
    // exchange - with AllowUnsafeBlocks still false. The native layout is unchanged: an inline byte array has
    // the same size and 1-byte alignment as the ByValArray it replaces, and Pentax.Pslr.Tests pins the
    // resulting sizes/offsets (NativeLayoutTests) to the SCSI_PASS_THROUGH_DIRECT(_WITH_BUFFER) DDK layout.
    [StructLayout(LayoutKind.Sequential)]
    public struct ScsiPassThroughDirect
    {
        public ushort Length;
        public byte ScsiStatus;
        public byte PathId;
        public byte TargetId;
        public byte Lun;
        public byte CdbLength;
        public byte SenseInfoLength;
        public byte DataIn;
        public uint DataTransferLength;
        public uint TimeOutValue;
        public IntPtr DataBuffer;
        public uint SenseInfoOffset;
        public CdbBuffer Cdb;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ScsiPassThroughWithBuffer
    {
        public ScsiPassThroughDirect Sptd;
        public uint Filler; // re-aligns the sense buffer to a double-word boundary, as in the original C struct
        public SenseBuffer SenseBuf;
    }

    [InlineArray(16)]
    public struct CdbBuffer
    {
        private byte _element0;
    }

    [InlineArray(32)]
    public struct SenseBuffer
    {
        private byte _element0;
    }

    /// <summary>Computed once - Marshal.SizeOf/OffsetOf are reflection-backed and used to run per exchange.</summary>
    public static readonly uint ScsiPassThroughWithBufferSize = (uint)Marshal.SizeOf<ScsiPassThroughWithBuffer>();

    public static readonly ushort ScsiPassThroughDirectSize = (ushort)Marshal.SizeOf<ScsiPassThroughDirect>();

    public static readonly uint SenseBufOffset =
        (uint)Marshal.OffsetOf<ScsiPassThroughWithBuffer>(nameof(ScsiPassThroughWithBuffer.SenseBuf));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern uint GetDriveType(string lpRootPathName);

    // Configuration Manager: the USB device IDs that are present now (no handle is opened, nothing is sent to a device).
    public const uint CmGetIdListFilterEnumerator = 0x00000001;
    public const uint CmGetIdListFilterPresent = 0x00000100;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    public static extern uint CmGetDeviceIdListSize(out uint pulLen, string pszFilter, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
    public static extern uint CmGetDeviceIdList(string pszFilter, [Out] char[] buffer, uint bufferLen, uint ulFlags);

    // Audit F-10: interrupt a blocking DeviceIoControl from another thread (WindowsScsiTransport.SynchronousIoCanceller).
    public const uint ThreadTerminate = 0x0001;

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenThread(uint dwDesiredAccess, bool bInheritHandle, uint dwThreadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CancelSynchronousIo(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref ScsiPassThroughWithBuffer lpInBuffer,
        uint nInBufferSize,
        ref ScsiPassThroughWithBuffer lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        byte[] lpInBuffer,
        uint nInBufferSize,
        byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);
}
