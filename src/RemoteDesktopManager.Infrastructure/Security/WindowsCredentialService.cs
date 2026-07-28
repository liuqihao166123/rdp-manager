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
    private const int ErrorNotFound = 1168; // Win32 ERROR_NOT_FOUND

    public bool IsSupported => OperatingSystem.IsWindows();

    public Task<bool> ExistsAsync(Guid profileId)
    {
        using var credential = Read(AppTarget(profileId));
        return Task.FromResult(credential is not null);
    }

    public Task SaveAsync(Guid profileId, string username, char[] password)
    {
        if (string.IsNullOrWhiteSpace(username) || password is null || password.Length == 0)
            throw new ArgumentException("保存凭据需要同时填写用户名和密码。");
        Write(AppTarget(profileId), username.Trim(), password);
        return Task.CompletedTask;
    }

    public Task<bool> ActivateForEndpointAsync(Guid profileId, string host, int port)
    {
        using var credential = Read(AppTarget(profileId));
        if (credential is null) return Task.FromResult(false);
        var endpoint = EndpointFormatter.CredentialTarget(new RemoteProfile { Host = host, Port = port });
        Write(endpoint, credential.Username, credential.Password);
        return Task.FromResult(true);
    }

    public Task RevokeEndpointAsync(Guid profileId, string host, int port)
    {
        RevokeMatchingEndpoint(profileId, host, port);
        return Task.CompletedTask;
    }

    public Task ClearAsync(Guid profileId, string host, int port)
    {
        RevokeMatchingEndpoint(profileId, host, port);
        Delete(AppTarget(profileId));
        return Task.CompletedTask;
    }

    // 仅当端点上的 TERMSRV 凭据确实来自本应用（用户名与密码都匹配）时才删除，避免误删用户在
    // mstsc 中手工保存的凭据，或另一同地址连接刚写入的凭据。
    private static void RevokeMatchingEndpoint(Guid profileId, string host, int port)
    {
        using var app = Read(AppTarget(profileId));
        var endpointTarget = EndpointFormatter.CredentialTarget(new RemoteProfile { Host = host, Port = port });
        using var active = Read(endpointTarget);
        if (app is not null && active is not null &&
            string.Equals(app.Username, active.Username, StringComparison.OrdinalIgnoreCase) &&
            app.Password.AsSpan().SequenceEqual(active.Password))
            Delete(endpointTarget);
    }

    private static string AppTarget(Guid profileId) => $"RemoteDesktopManager/{profileId:D}";

    private static void Write(string target, string username, ReadOnlySpan<char> password)
    {
        EnsureWindows();
        var byteCount = password.Length * 2;
        if (byteCount > 512) throw new ArgumentException("密码过长，无法写入 Windows 凭据管理器。");
        var bytes = byteCount == 0 ? Array.Empty<byte>() : new byte[byteCount];
        if (byteCount > 0) Encoding.Unicode.GetBytes(password, bytes);
        var blob = Marshal.AllocCoTaskMem(byteCount);
        try
        {
            if (byteCount > 0) Marshal.Copy(bytes, 0, blob, byteCount);
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                CredentialBlobSize = (uint)byteCount,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = username
            };
            if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法写入 Windows 凭据管理器。");
        }
        finally
        {
            for (var i = 0; i < byteCount; i++) Marshal.WriteByte(blob, i, 0);
            Marshal.FreeCoTaskMem(blob);
            Array.Clear(bytes);
        }
    }

    private static Credential? Read(string target)
    {
        EnsureWindows();
        if (!CredRead(target, CredTypeGeneric, 0, out var pointer))
        {
                var error = Marshal.GetLastWin32Error();
            if (error == ErrorNotFound) return null;
            throw new Win32Exception(error, "无法读取 Windows 凭据管理器。");
        }
        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            var byteCount = checked((int)credential.CredentialBlobSize);
            char[] password;
            if (byteCount == 0)
            {
                password = [];
            }
            else
            {
                var bytes = new byte[byteCount];
                Marshal.Copy(credential.CredentialBlob, bytes, 0, byteCount);
                password = new char[byteCount / 2];
                Buffer.BlockCopy(bytes, 0, password, 0, byteCount);
                Array.Clear(bytes);
            }
            return new Credential(credential.UserName ?? string.Empty, password);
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
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound) throw new Win32Exception(error, "无法删除 Windows 凭据。");
        }
    }

    // 承载读出的凭据；释放时清零内存中的明文密码，缩短其可被读取的窗口。
    private sealed class Credential(string username, char[] password) : IDisposable
    {
        public string Username { get; } = username;
        public char[] Password { get; } = password;
        public void Dispose() => Array.Clear(Password);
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
