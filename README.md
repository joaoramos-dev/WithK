# WithK — Intelligent Storage Analyzer

Aplicação desktop para Windows (.NET 8 / WPF) que analisa diretórios e recomenda o que pode ser removido, priorizando segurança sobre espaço liberado.

## Estrutura

| Projeto | Conteúdo |
|---|---|
| `src/WithK.Core` | Varredura, proteção, classificação, duplicatas e remoção (sem UI) |
| `src/WithK.App` | Interface WPF (MVVM) |
| `tests/WithK.Core.Tests` | Testes xUnit com árvores de arquivos descartáveis |

```powershell
dotnet build WithK.sln
dotnet test
dotnet run --project src/WithK.App
```

## Como a segurança é garantida

- **Áreas protegidas** (`SystemContext.BuildProtectedRoots`): `Windows`, `Program Files`, `ProgramData`, inicialização, boot/recuperação/EFI, arquivos de paginação, `AppData\Local\Programs` e o `InstallLocation` de toda aplicação registrada em `Uninstall` (HKLM/HKCU, 32/64 bits).
- **Comparação canônica**: caminhos são resolvidos com `GetFinalPathNameByHandle` (symlinks, junctions, nomes 8.3, SUBST) e comparados nas formas textual e canônica, respeitando o limite de diretório.
- **Varredura não segue reparse points**: sem loops, sem contagem dupla, sem escapar para áreas protegidas.
- **Atividade**: diretórios de processos em execução e de serviços registrados ficam protegidos; arquivos bloqueados ou modificados recentemente (padrão 14 dias) nunca passam de confiança Baixa. A data de último acesso só é usada se o NTFS a atualiza (`NtfsDisableLastAccessUpdate`).
- **Classificação por evidências**: idade, extensão ou tamanho sozinhos dão no máximo confiança Baixa. Binários (`.exe`, `.dll`, `.sys`…) fora de pastas temporárias nunca são recomendados. Duplicatas (SHA-256) nunca passam de Moderada.
- **Remoção**: só itens marcados pelo usuário, após confirmação. Cada item é revalidado na hora (proteção, existência, tamanho/data, bloqueio, virou link?) e vai para a **Lixeira**, nunca exclusão permanente. Unidades de rede/removíveis são recusadas, pois podem não ter Lixeira. Tudo é registrado em `%LOCALAPPDATA%\WithK\removal-log.jsonl`.

## Níveis de confiança

| Nível | Significado |
|---|---|
| Alta | Evidência forte (ex.: temporário sem atividade há 7+ dias; cache de app que não está em execução) |
| Moderada | Indícios, mas exige revisão (instaladores em Downloads, duplicatas, artefatos de build de projeto parado, pastas órfãs em AppData) |
| Baixa | Sem evidência suficiente (arquivos antigos, volumosos, pastas abandonadas) |
| Protegido | Nunca exibido como recomendação nem removível |

A confiança indica a força das evidências, não garantia de segurança.
