using System.Buffers;
using System.Buffers.Binary;
using System.IO.Hashing;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using WithK.Application.Abstractions;
using WithK.Domain.Fingerprinting;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.Fingerprinting;

/// <summary>
/// Hash parcial (XxHash3 do início e do fim) e completo (SHA-256). Abre sem trazer dados da nuvem, sem seguir links,
/// compartilhando tudo, e confere pelo handle que a identidade não mudou antes e depois da leitura.
/// Suspende a atualização do último acesso quando o direito FILE_WRITE_ATTRIBUTES é concedido.
/// </summary>
public sealed class ContentHasher : IContentHasher
{
    /// <summary>Bytes lidos no início e no fim para o hash parcial.</summary>
    public const int EdgeBytes = 64 * 1024;

    private const int BufferSize = 1024 * 1024;
    private const int HResultLockViolation = unchecked((int)0x80070021);
    private const int HResultSharingViolation = unchecked((int)0x80070020);

    public Task<HashResult> HashAsync(string path, FileIdentity expected, HashMode mode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Task.Run(() => Hash(path, expected, mode, cancellationToken), cancellationToken);
    }

    private static HashResult Hash(string path, FileIdentity expected, HashMode mode, CancellationToken ct)
    {
        var preserved = true;
        var handle = NativeFile.Open(path, NativeFile.GenericRead | NativeFile.FileWriteAttributes, sequential: true, out var error);
        if (handle is null && error == NativeFile.ErrorAccessDenied)
        {
            // Sem FILE_WRITE_ATTRIBUTES: lê mesmo assim e registra que o último acesso pode mudar.
            preserved = false;
            handle = NativeFile.Open(path, NativeFile.GenericRead, sequential: true, out error);
        }
        if (handle is null)
            return HashResult.Fail(NativeFile.Classify(error), NativeFile.Describe(error));

        using (handle)
        {
            if (NativeFile.CheckReadable(handle) is { } reason)
                return HashResult.Fail(reason);
            if (NativeFile.ReadIdentity(handle) is not { } before || !before.SameContentStamp(expected))
                return HashResult.Fail(SkipReason.ChangedDuringRead, "O arquivo mudou desde que foi identificado.");
            if (preserved && !NativeFile.SuspendLastAccessUpdate(handle))
                preserved = false;

            long read = 0;
            try
            {
                ulong? partial = null;
                ContentHash? full = null;
                using (var stream = new FileStream(new SafeFileHandle(handle.DangerousGetHandle(), ownsHandle: false), FileAccess.Read, bufferSize: 0, isAsync: false))
                {
                    if (mode == HashMode.Partial)
                        (partial, full, read) = HashPartial(stream, expected.Length, ct);
                    else
                        (full, read) = HashFull(stream, expected.Length, ct);
                }

                if (read != expected.Length && (mode == HashMode.Full || full is not null))
                    return Changed(read, preserved);
                if (NativeFile.ReadIdentity(handle) is not { } after || !after.SameContentStamp(expected))
                    return Changed(read, preserved);

                return new HashResult(partial, full, null, null, read, preserved);
            }
            catch (IOException ex) when (ex.HResult is HResultLockViolation or HResultSharingViolation)
            {
                return HashResult.Fail(SkipReason.InUse, ex.Message, read) with { LastAccessPreserved = preserved };
            }
            catch (IOException ex)
            {
                return HashResult.Fail(SkipReason.IoError, ex.Message, read) with { LastAccessPreserved = preserved };
            }
            catch (UnauthorizedAccessException ex)
            {
                return HashResult.Fail(SkipReason.AccessDenied, ex.Message, read) with { LastAccessPreserved = preserved };
            }
        }
    }

    /// <summary>Arquivos de até 2 × <see cref="EdgeBytes"/> são lidos uma vez só e já recebem o SHA-256.</summary>
    private static (ulong Partial, ContentHash? Full, long Read) HashPartial(FileStream stream, long length, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (length <= 2L * EdgeBytes)
        {
            var all = new byte[length];
            var n = ReadUpTo(stream, all);
            var data = all.AsSpan(0, n);
            return (XxHash3.HashToUInt64(data), ContentHash.FromBytes(SHA256.HashData(data)), n);
        }

        var edge = new byte[EdgeBytes];
        var xx = new XxHash3();
        var head = ReadUpTo(stream, edge);
        xx.Append(edge.AsSpan(0, head));
        stream.Position = length - EdgeBytes;
        var tail = ReadUpTo(stream, edge);
        xx.Append(edge.AsSpan(0, tail));
        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(size, length);
        xx.Append(size);
        return (xx.GetCurrentHashAsUInt64(), null, head + tail);
    }

    private static (ContentHash Full, long Read) HashFull(FileStream stream, long length, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            int n;
            while ((n = stream.Read(buffer, 0, BufferSize)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buffer, 0, n);
                total += n;
                if (total > length)
                    break; // cresceu durante a leitura: a conferência de identidade descarta
            }
            return (ContentHash.FromBytes(sha.GetHashAndReset()), total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static int ReadUpTo(FileStream stream, byte[] buffer)
    {
        var total = 0;
        int n;
        while (total < buffer.Length && (n = stream.Read(buffer, total, buffer.Length - total)) > 0)
            total += n;
        return total;
    }

    private static HashResult Changed(long read, bool preserved) =>
        new(null, null, SkipReason.ChangedDuringRead, "O arquivo mudou durante a leitura.", read, preserved);
}
