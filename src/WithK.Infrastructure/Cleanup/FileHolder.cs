using System.Buffers;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.Cleanup;

/// <summary>Prende arquivos para a remoção. É a única classe que move ou apaga arquivos do usuário.</summary>
public sealed class FileHolder : IFileHolder
{
    private const int BufferSize = 1024 * 1024;

    /// <summary>Antivírus e indexador abrem arquivos por instantes: vale tentar de novo antes de dizer que está em uso.</summary>
    private static readonly int[] RetryDelays = [30, 100, 250, 500];

    public HoldResult Hold(string path, HoldMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var handle = Open(path, mode, out var error);
        foreach (var delay in RetryDelays)
        {
            if (handle is not null || error != NativeFile.ErrorSharingViolation)
                break;
            Thread.Sleep(delay);
            handle = Open(path, mode, out error);
        }
        if (handle is null)
            return HoldResult.Fail(Map(NativeFile.Classify(error)));

        var refusal = NativeFile.CheckReadable(handle) is { } reason ? Map(reason) : (RemovalRefusal?)null;
        if (refusal is null
            && NativeFile.FinalPath(handle) is { } final
            && NativeFile.ReadIdentity(handle) is { } identity
            && NativeFile.ReadStamp(handle) is not null
            && NativeFile.ReadAttributes(handle) is { } attributes)
        {
            NativeFile.SuspendLastAccessUpdate(handle); // só tem efeito com FILE_WRITE_ATTRIBUTES
            return HoldResult.Ok(new HeldFile(handle, final, identity, attributes));
        }
        handle.Dispose();
        return HoldResult.Fail(refusal ?? RemovalRefusal.ReadError);
    }

    private static SafeFileHandle? Open(string path, HoldMode mode, out int error)
    {
        var (access, share) = mode == HoldMode.Move
            ? (NativeFile.GenericRead | NativeFile.AccessDelete, NativeFile.ShareNone)
            : (NativeFile.GenericRead, NativeFile.ShareRead);
        var handle = NativeFile.OpenExclusive(path, access | NativeFile.FileWriteAttributes, share, out error);
        // Sem o direito de preservar o último acesso, a operação ainda vale.
        return handle is null && error == NativeFile.ErrorAccessDenied ? NativeFile.OpenExclusive(path, access, share, out error) : handle;
    }

    private static RemovalRefusal Map(SkipReason reason) => reason switch
    {
        SkipReason.InUse => RemovalRefusal.InUse,
        SkipReason.AccessDenied => RemovalRefusal.AccessDenied,
        SkipReason.NotFound => RemovalRefusal.NotFound,
        SkipReason.CloudPlaceholder => RemovalRefusal.CloudOnly,
        SkipReason.ReparsePoint => RemovalRefusal.Link,
        SkipReason.ChangedDuringRead => RemovalRefusal.Changed,
        _ => RemovalRefusal.ReadError,
    };

    private sealed class HeldFile(SafeFileHandle handle, string finalPath, FileIdentity identity, FileAttributes attributes) : IHeldFile
    {
        public string FinalPath { get; } = finalPath;

        public FileIdentity Identity { get; } = identity;

        public FileAttributes Attributes { get; } = attributes;

        /// <summary>Lido de novo a cada consulta: confirma que nada mudou depois do cálculo do hash.</summary>
        public FileStamp Stamp => NativeFile.ReadStamp(handle) ?? default;

        public ContentHash ComputeHash(IProgress<long>? bytesRead, CancellationToken cancellationToken)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long total = 0;
                int n;
                while ((n = RandomAccess.Read(handle, buffer.AsSpan(0, BufferSize), total)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sha.AppendData(buffer, 0, n);
                    total += n;
                    bytesRead?.Report(total);
                }
                return ContentHash.FromBytes(sha.GetHashAndReset());
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        public RemovalRefusal? MoveTo(string destination)
        {
            // Trava final: nada é movido entre dois lugares comuns, seja qual for o erro de quem chama.
            if (QuarantineArea.Contains(FinalPath) == QuarantineArea.Contains(destination) || PathSafety.Problem(destination) is not null)
                throw new InvalidOperationException("Só é permitido mover para a quarentena ou de volta dela.");
            var error = NativeFile.Rename(handle, destination);
            if (error == 0)
                return string.Equals(NativeFile.FinalPath(handle), destination, StringComparison.OrdinalIgnoreCase) ? null : RemovalRefusal.UnexpectedLocation;
            return error is NativeFile.ErrorAlreadyExists or NativeFile.ErrorFileExists ? RemovalRefusal.DestinationExists : Map(NativeFile.Classify(error));
        }

        public RemovalRefusal? Delete()
        {
            // Trava final: fora da quarentena nada é apagado, seja qual for o erro de quem chama.
            if (!QuarantineArea.Contains(FinalPath) || !FinalPath.EndsWith(QuarantineStore.Extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Só é permitido apagar arquivos da quarentena.");
            var error = NativeFile.Delete(handle);
            return error == 0 ? null : Map(NativeFile.Classify(error));
        }

        public void Dispose() => handle.Dispose();
    }
}
