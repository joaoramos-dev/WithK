namespace WithK.Application.Abstractions;

/// <summary>Diretórios próprios do WithK. Nenhum outro local do disco é escrito pela aplicação.</summary>
public interface IAppDataPaths
{
    /// <summary>Raiz dos dados do usuário (ex.: %LOCALAPPDATA%\WithK).</summary>
    string Root { get; }

    /// <summary>Logs de diagnóstico da aplicação.</summary>
    string Logs { get; }

    /// <summary>Banco de histórico e manifestos (a partir da Fase 10).</summary>
    string Data { get; }

    /// <summary>Cria os diretórios se ainda não existirem.</summary>
    void EnsureCreated();
}
