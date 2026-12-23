using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using WithK.Application.Assistant;

namespace WithK.Assistant;

/// <summary>
/// Chaves no Gerenciador de Credenciais do Windows, só desta conta e desta máquina. Só mexe em nomes que começam com
/// "WithK/".
/// </summary>
public sealed partial class CredentialStore : ISecretStore
{
    private const string Prefix = "WithK/";
    private const uint Generic = 1;
    private const uint LocalMachine = 2;
    private const int NotFound = 1168;
    private const int MaxSecret = 1200;

    public bool Has(string name) => Read(name) is not null;

    public unsafe string? Read(string name)
    {
        Check(name);
        if (!CredRead(name, Generic, 0, out var pointer))
            return Marshal.GetLastPInvokeError() == NotFound ? null : throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var credential = (Credential*)pointer;
            return credential->BlobSize == 0 ? null : Encoding.Unicode.GetString(credential->Blob, (int)credential->BlobSize);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public unsafe void Save(string name, string secret)
    {
        Check(name);
        ArgumentNullException.ThrowIfNull(secret);
        // Uma chave vai em um cabeçalho: espaço, quebra de linha ou acento é erro de cópia.
        if (secret.Length is 0 or > MaxSecret || secret.Any(c => c is <= ' ' or > '~'))
            throw new AssistantException(AssistantFailure.InvalidKey);
        var bytes = Encoding.Unicode.GetBytes(secret);
        fixed (char* target = name, user = "WithK")
        fixed (byte* blob = bytes)
        {
            var credential = new Credential { Type = Generic, TargetName = target, Blob = blob, BlobSize = (uint)bytes.Length, Persist = LocalMachine, UserName = user };
            if (!CredWrite(&credential, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        Array.Clear(bytes);
    }

    public void Remove(string name)
    {
        Check(name);
        if (!CredDelete(name, Generic, 0) && Marshal.GetLastPInvokeError() is not NotFound and var error)
            throw new Win32Exception(error);
    }

    private static void Check(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || name.Length is <= 6 or > 1000)
            throw new ArgumentException("Nome fora da área do WithK.", nameof(name));
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, uint type, uint flags, out nint credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredWrite(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, uint type, uint flags);

    [LibraryImport("advapi32.dll")]
    private static partial void CredFree(nint credential);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Credential
    {
        public uint Flags;
        public uint Type;
        public char* TargetName;
        public char* Comment;
        public long LastWritten;
        public uint BlobSize;
        public byte* Blob;
        public uint Persist;
        public uint AttributeCount;
        public void* Attributes;
        public char* TargetAlias;
        public char* UserName;
    }
}
