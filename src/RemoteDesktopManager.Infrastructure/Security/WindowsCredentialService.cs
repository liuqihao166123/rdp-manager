using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.Infrastructure.Security;

public sealed class WindowsCredentialService : ICredentialService
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    public bool IsSupported => OperatingSystem.IsWindows();

    public Task<bool> ExistsAsync(Guid profileId) => Task.FromResult(Read(AppTarget(profileId)) is not null);

    public Task SaveAsync(Guid profileId, string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            throw new ArgumentException("保存凭据需要同时填写用户名和密码。");
        Write(AppTarget(profileId), username.Trim(), password);
        return Task.CompletedTask;
    }

    public Task<bool> ActivateForEndpointAsync(Guid profileId, string host, int port)
    {
        var credential = Read(AppTarget(profileId));
        if (credential is null) return Task.FromResult(false);
        var endpoint = EndpointFormatter.CredentialTarget(new RemoteProfile { Host = host, Port = port });
        Write(endpoint, credential.Value.Username, credential.Value.Password);
        return Task.FromResult(true);
    }

    public Task ClearAsync(Guid profileId, string host, int port)
    {
        var appCredential = Read(AppTarget(profileId));
        var endpointTarget = EndpointFormatter.CredentialTarget(new RemoteProfile { Host = host, Port = port });
        var activeCredential = Read(endpointTarget);
        if (appCredential is not null && activeCredential is not null &&
            string.Equals(appCredential.Value.Username, activeCredential.Value.Username, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(appCredential.Value.Password, activeCredential.Value.Password, StringComparison.Ordinal))
            Delete(endpointTarget);
        Delete(AppTarget(profileId));
        return Task.CompletedTask;
    }

    private static string AppTarget(Guid profileId) => $"RemoteDesktopManager/{profileId:D}";

    private static void Write(string target, string username, string password)
    {
        EnsureWindows();
        var bytes = Encoding.Unicode.GetBytes(password);
        if (bytes.Length > 512) throw new ArgumentException("密码过长，无法写入 Windows 凭据管理器。");
        var blob = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = username
            };
            if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法写入 Windows 凭据管理器。");
        }
        finally
        {
            if (bytes.Length > 0)
            {
                for (var i = 0; i < bytes.Length; i++) Marshal.WriteByte(blob, i, 0);
            }
            Marshal.FreeCoTaskMem(blob);
            Array.Clear(bytes);
        }
    }

    private static (string Username, string Password)? Read(string target)
    {
        EnsureWindows();
        if (!CredRead(target, CredTypeGeneric, 0, out var pointer))
        {
            const int notFound = 1168;
            var error = Marshal.GetLastWin32Error();
            if (error == notFound) return null;
            throw new Win32Exception(error, "无法读取 Windows 凭据管理器。");
        }
        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            var password = credential.CredentialBlobSize == 0
                ? string.Empty
                : Marshal.PtrToStringUni(credential.CredentialBlob, checked((int)credential.CredentialBlobSize / 2)) ?? string.Empty;
            return (credential.UserName ?? string.Empty, password);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    private static void Delete(string target)
    {
        EnsureWindows();
        if (!CredDelete(target, CredTypeGeneric, 0))
        {
            const int notFound = 1168;
            var error = Marshal.GetLastWin32Error();
            if (error != notFound) throw new Win32Exception(error, "无法删除 Windows 凭据。");
        }
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows 凭据管理器仅在 Windows 上可用。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
