# WithK — Fase 03: Scanner e metadados

Status: **implementada em 20/12/2026 e aprovada**. Resultado: build sem avisos e 74 testes verdes (11 de Domain, 22 de Application, 6 de arquitetura, 35 de Infrastructure). 2 testes ficam ignorados por padrão: o de 1 milhão de itens (`WITHK_PERF=1`) e o de symlink (sem modo desenvolvedor).

> Correção posterior: placeholders reais da nuvem não eram reconhecidos nesta fase. O defeito foi corrigido na [Fase 05](fase-05-plano.md).

Medições (E:, NTFS, 4 workers):
- 50 mil itens: varredura em 0,10 s (criação: 10 s).
- 1 milhão de itens (1.000 pastas): varredura em 1,09 s, com pico de memória gerenciada de **15,6 MB** acima da base (meta: < 200 MB). A criação levou 3 min 6 s.
- Os tempos são com cache quente: a árvore tinha acabado de ser criada. Em um disco frio, a enumeração é limitada pelo I/O e será bem mais lenta, mas a memória não muda, porque depende de pastas e candidatos.

Desvios do plano:
- `EntryFlags` virou `EntryTraits`, porque o analisador CA1711 proíbe tipos terminados em "Flags". Pelo mesmo motivo (CA1716), `IVolumeInfoProvider.Get` virou `Describe`.
- O scanner não recebe `IProgress`: quem publica o progresso é a `DiscoveryStage`, que é onde as contagens existem.
- Caminhos acima de 260 caracteres não geram problema: o .NET 10 trata caminhos longos sozinho, e o teste confirma que eles são varridos. `PathTooLong` continua disponível para o caso raro em que o sistema recusar.
- **Pastas do OneDrive não são abertas.** No Windows, toda pasta sincronizada é um reparse point. Com atributos de nuvem, ela é registrada como `CloudDirectoryNotEntered`; sem eles (pasta já baixada), como `LinkNotFollowed`. Isso é conservador e coerente com a regra de nunca disparar download, mas significa que o conteúdo do OneDrive não aparece nos totais. Ele só entraria com leitura da tag de reparse, avaliada na Fase 05.
- O teste de "zero escrita" espera a sandbox estabilizar antes da primeira foto, porque o NTFS atualiza a data das pastas com atraso depois que os arquivos recém-criados são fechados. Sem isso, a diferença aparecia mesmo sem nenhuma escrita do scanner.
- `DomainAssembly` foi mantido: os testes de arquitetura ainda o usam como referência.

Objetivo: implementar a etapa 1 do pipeline (Discovery). O scanner enumera os locais escolhidos e coleta os metadados que influenciam decisões. Ele não segue links, roda com memória limitada, pode ser cancelado a qualquer momento e **não escreve nada no disco analisado**. Nesta fase não há UI de análise (Fase 07), hash (Fase 04) nem classificação (Fase 06).

## Passos

1. **Modelo no Domain** (`Domain/Files/`), puro e sem I/O:
   - `FileEntry` (struct `readonly record`): caminho, tamanho, datas de criação, escrita e acesso, atributos e `EntryFlags` derivados.
   - `EntryFlags`: `ReparsePoint`, `CloudPlaceholder` (`RecallOnDataAccess`, `RecallOnOpen`, `Offline`), `Hidden`, `System`, `Temporary`, `Sparse`, `Compressed`.
   - `CloudPlaceholderPolicy`: uma regra pura decide se um item é placeholder pelos atributos. Placeholders nunca são lidos (vale para a Fase 04).
   - `ScanIssue`: caminho, tipo (`AccessDenied`, `PathTooLong`, `NotFound`, `LinkNotFollowed`, `IoError`) e mensagem.
2. **Portas na Application** (`Application/Abstractions/`):
   - `IFileSystemScanner.ScanAsync(ScanRequest, IProgress<ScanProgress>, CancellationToken)` devolve `IAsyncEnumerable<ScanEvent>`, em que cada evento é uma entrada ou um problema. Ela só tem operações de leitura.
   - `IVolumeInfoProvider`: tipo de unidade (fixa, removível, rede), sistema de arquivos e confiabilidade do último acesso (`NtfsDisableLastAccessUpdate`).
   - `ScanRequest`: raízes, grau de paralelismo (padrão 2, máximo 8) e exclusões explícitas.
3. **Scanner na Infrastructure** (`Infrastructure/FileSystem/`):
   - `FileSystemEnumerable<FileEntry>` com transformação própria, sem alocar `FileInfo`. A recursão é feita por uma fila de diretórios processada por N workers, não pela recursão do .NET, para controlar links e erros por pasta.
   - Reparse points (junctions, symlinks, pontos de montagem, placeholders de diretório) são registrados como `LinkNotFollowed` e **nunca** viram alvo de enumeração.
   - Não cruza volumes. Pastas sem permissão viram `AccessDenied` e a varredura continua.
   - Saída por `Channel` **limitado** (capacidade padrão de 4096), que dá contrapressão: se o consumidor for lento, o scanner espera e a memória não cresce.
   - Caminhos longos usam o prefixo `\\?\` quando necessário; o manifesto já declara `longPathAware`.
   - O cancelamento é verificado por diretório e por lote; ao cancelar, o enumerador termina limpo, sem exceção vazando para fora do `await foreach`.
   - `VolumeInfoProvider`: `DriveInfo` mais leitura **somente leitura** do registro.
4. **Etapa Discovery na Application** (`Application/Pipeline/Discovery/`):
   - `DiscoveryStage` consome os eventos e produz um `DiscoverySnapshot` compacto: totais (itens, bytes, pastas), tamanho agregado por pasta, os N maiores arquivos, grupos por tamanho (≥ 2 arquivos, insumo da Fase 04), contagem de placeholders e a lista de problemas.
   - Progresso real: itens, bytes e pasta atual, com publicação limitada a cerca de 10 por segundo e sem percentual.
   - A memória é proporcional ao número de pastas e de candidatos, não ao número total de arquivos.
   - `FileId` e contagem de hardlinks **não** são coletados aqui: exigiriam abrir cada arquivo. A Fase 04 coleta esses dados só para os candidatos a duplicata.
5. **Porte do protótipo**: aproveita a lógica de reparse points e de erros do `StorageAnalyzer` (commit `5cac051`), revisada e adaptada ao modelo novo. O restante do protótipo continua só no histórico.
6. **TestKit**: `SandboxBuilder.Symlink` (só quando o modo desenvolvedor permitir; senão o teste é ignorado com motivo), pasta sem permissão de leitura via ACL e geração em massa (`Bulk(count)`).

## Arquivos

Criados:
- `src/WithK.Domain/Files/{FileEntry,EntryFlags,CloudPlaceholderPolicy,ScanIssue}.cs`
- `src/WithK.Application/Abstractions/{IFileSystemScanner,IVolumeInfoProvider,ScanRequest,ScanEvent,ScanProgress}.cs`
- `src/WithK.Application/Pipeline/Discovery/{DiscoveryStage,DiscoverySnapshot}.cs`
- `src/WithK.Infrastructure/FileSystem/{FileSystemScanner,VolumeInfoProvider}.cs`
- Testes: `Domain.Tests/Files/*`, `Application.Tests/Discovery/*` (com scanner falso), `Infrastructure.Tests/FileSystem/*`

Modificados: `ServiceCollectionExtensions.cs`, `SandboxBuilder.cs`, `LayerDependencyTests.cs`.

Remove: o marcador `DomainAssembly`, se ficar sem uso; os testes de arquitetura passam a usar um tipo real.

## Critérios de aceitação

- **Sem seguir links**: junction e symlink apontando para fora da raiz, e um ciclo (junction para um ancestral), aparecem como `LinkNotFollowed`; nada do destino é listado.
- **Zero escrita**: o teste tira uma foto da sandbox antes e depois da varredura (caminhos, tamanhos, datas de escrita e de criação, atributos) e as fotos são idênticas. O scanner nunca abre arquivos para leitura de conteúdo.
- **Cancelamento**: cancelar no meio termina em menos de 1 s, sem exceção não tratada, sem handle aberto (a sandbox pode ser apagada logo depois) e com o resultado parcial marcado como cancelado.
- **Erros não interrompem**: pasta sem permissão e caminho acima de 260 caracteres geram problemas registrados, e a varredura continua.
- **Placeholders**: itens com atributos de nuvem são marcados e nunca abertos.
- **Escala**: o teste padrão usa 50 mil itens sintéticos e roda no `build.ps1`. O teste de **1 milhão de itens** é opcional (`WITHK_PERF=1`), porque cria cerca de 1 GB de MFT em E:. Ele mede o pico de memória gerenciada (meta: < 200 MB) e o tempo, e o resultado é registrado neste documento.
- Build sem avisos, todos os testes verdes e testes de arquitetura mantidos.

## Riscos

| Risco | Mitigação |
|---|---|
| Criar 1M arquivos é lento e ocupa espaço em E: | Teste opcional; a sandbox é apagada ao final; o padrão usa 50 mil |
| Symlink exige modo desenvolvedor ou administrador | Junctions cobrem o caso principal sem privilégio; o teste de symlink é ignorado com motivo quando não puder criar |
| Antivírus deixa a enumeração lenta | Só a enumeração é afetada (não há leitura de conteúdo); paralelismo configurável |
| Pasta removida durante a varredura | Tratada como `NotFound`, sem abortar |
| `FileSystemEnumerable` não expõe file ID | Adiado conscientemente para a Fase 04, só para candidatos |
| Datas de último acesso enganosas | `IVolumeInfoProvider` informa a confiabilidade; o uso fica para a Fase 06 |
