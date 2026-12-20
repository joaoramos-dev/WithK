namespace WithK.Domain.Fingerprinting;

/// <summary>SHA-256 do conteúdo completo, em hexadecimal minúsculo. É ele que decide se dois arquivos são idênticos.</summary>
public readonly record struct ContentHash
{
    public ContentHash(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
            throw new ArgumentException("SHA-256 deve ter 64 dígitos hexadecimais.", nameof(hex));
        Hex = hex.ToLowerInvariant();
    }

    public string Hex { get; }

    public static ContentHash FromBytes(ReadOnlySpan<byte> sha256)
    {
        if (sha256.Length != 32)
            throw new ArgumentException("SHA-256 tem 32 bytes.", nameof(sha256));
        return new ContentHash(Convert.ToHexStringLower(sha256));
    }

    public override string ToString() => Hex;
}
