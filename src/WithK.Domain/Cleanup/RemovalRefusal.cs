namespace WithK.Domain.Cleanup;

/// <summary>Por que um arquivo ou item não foi movido, ou não voltou. Na dúvida, a resposta é sempre não mover.</summary>
public enum RemovalRefusal
{
    NotFound,

    /// <summary>Tamanho, datas, identidade ou conteúdo diferem do que foi visto antes.</summary>
    Changed,

    InUse,

    /// <summary>A aplicação dona do cache está aberta.</summary>
    OwnerRunning,

    Protected,

    /// <summary>A regra que liberava o caminho já não é a mesma.</summary>
    RuleChanged,

    /// <summary>Fora dos locais analisados, ou em uma pasta ignorada.</summary>
    OutOfScope,

    /// <summary>O caminho é um link ou passa por um: o arquivo real está em outro lugar.</summary>
    Link,

    CloudOnly,

    /// <summary>Há outros caminhos para os mesmos dados que a análise não viu.</summary>
    OtherLinks,

    AccessDenied,

    /// <summary>Rede, unidade removível ou sistema de arquivos sem as garantias necessárias.</summary>
    VolumeNotSupported,

    /// <summary>A pasta de quarentena é um link, é de outro usuário ou está aberta a outros.</summary>
    QuarantineUnsafe,

    /// <summary>Nenhuma cópia que ficaria pôde ser confirmada.</summary>
    NoCopyLeft,

    /// <summary>A pasta não tem nada que possa sair.</summary>
    NothingToMove,

    /// <summary>Pelas regras de seleção, o item nem poderia estar marcado.</summary>
    NotSelectable,

    /// <summary>Já existe um arquivo com o mesmo nome no destino. Nada é substituído.</summary>
    DestinationExists,

    ReadError,

    /// <summary>A operação foi cancelada ou parou antes de chegar a este arquivo.</summary>
    NotReached,

    /// <summary>O registro não pôde ser gravado. Sem registro, nada é movido.</summary>
    JournalFailed,

    /// <summary>O arquivo não terminou onde deveria. A operação inteira para.</summary>
    UnexpectedLocation,
}
