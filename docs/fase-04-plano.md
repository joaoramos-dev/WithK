# WithK — Fase 04: Fingerprinting e duplicatas

Status: **implementada em 20/12/2026 e aprovada**. Aprovada com as três recomendações: preservar o último acesso, mínimo de 64 KB, não hashear unidades de rede ou removíveis. Resultado: build sem avisos e 98 testes verdes em 3 execuções seguidas (15 de Domain, 30 de Application, 6 de arquitetura, 47 de Infrastructure). 2 testes continuam ignorados por padrão (1 milhão de itens e symlink).

> Correção posterior: placeholders reais da nuvem não eram reconhecidos nesta fase. O defeito foi corrigido na [Fase 05](fase-05-plano.md).

Verificado nesta máquina: o rastreamento de último acesso está ligado (`DisableLastAccess = 2`) e uma leitura comum atualiza a data. Por isso o teste de "zero escrita", que inclui o último acesso, prova de fato que a suspensão via `SetFileTime(-1)` funciona.

Desvios do plano:
- `IContentHasher` tem um único método, `HashAsync(path, identity, HashMode)`, no lugar de `PartialAsync` e `FullAsync`. No modo parcial, arquivos de até 128 KB já devolvem o SHA-256, então são lidos uma única vez.
- `FingerprintProgress` fica no mesmo arquivo de `FingerprintResult`.
- O hash parcial inclui o tamanho do arquivo no XxHash3, além do início e do fim.
- Os arquivos são abertos com `FILE_FLAG_SEQUENTIAL_SCAN` para leitura sequencial.
- Abrir uma junction pelo leitor de identidade dá `AccessDenied` (é uma pasta), não `ReparsePoint`. O destino não é seguido em nenhum dos dois casos. Na prática isso não ocorre, porque o scanner só entrega arquivos.
- O progresso também é publicado no início de cada leitura, não só no fim. Arquivos grandes demoram, e a etapa atual precisa aparecer antes.

Objetivo: transformar os grupos de mesmo tamanho da Fase 03 em **grupos de duplicatas confirmadas**, lendo o mínimo de dados possível. Hardlinks e placeholders de nuvem nunca são tratados como duplicatas. Nesta fase não há classificação, recomendação nem remoção: só a constatação de que "estes N arquivos têm conteúdo idêntico".

## Passos

1. **Modelo no Domain** (`Domain/Fingerprinting/`), puro:
   - `FileIdentity`: número de série do volume, file ID de 128 bits (funciona em NTFS e ReFS), contagem de hardlinks, tamanho e data de escrita lidos pelo handle.
   - `ContentHash`: SHA-256 (32 bytes), com igualdade por valor.
   - `DuplicateGroup`: tamanho, hash e os arquivos. `RecoverableBytes = tamanho × (cópias físicas − 1)`, contando cópias físicas distintas, não caminhos.
   - `HardlinkSet`: caminhos que apontam para os mesmos dados. Excluí-los não libera espaço enquanto restar um link, por isso são informados à parte e nunca entram em `RecoverableBytes`.
   - `FingerprintSkip`: arquivo descartado e o motivo (`InUse`, `AccessDenied`, `NotFound`, `ChangedDuringRead`, `CloudPlaceholder`, `IoError`).
2. **Portas na Application** (`Application/Abstractions/`), só leitura:
   - `IFileIdentityReader.Read(path)`: abre o arquivo **sem acesso a dados** (só atributos) e devolve a `FileIdentity` ou o motivo da falha.
   - `IContentHasher.PartialAsync(path, identity, ct)` e `FullAsync(path, identity, ct)`: leem o conteúdo e conferem, pelo mesmo handle, que tamanho e data de escrita continuam iguais à identidade lida antes. Se mudaram, o resultado é `ChangedDuringRead` e o arquivo sai do grupo.
3. **Etapa na Application** (`Application/Pipeline/Fingerprinting/FingerprintStage`), que recebe o `DiscoverySnapshot`:
   1. Para cada grupo de mesmo tamanho, lê as identidades e junta caminhos com o mesmo (volume, file ID) em um `HardlinkSet`; cada conjunto vale como uma única cópia física.
   2. Grupos com menos de 2 cópias físicas são descartados.
   3. **Hash parcial**: XxHash3 dos primeiros e dos últimos 64 KB. Subgrupos com hash parcial único são descartados.
   4. **Hash completo**: SHA-256 de todo o conteúdo, só para quem sobrou. Arquivos de até 128 KB são lidos uma única vez, porque o "parcial" já cobre o arquivo inteiro.
   5. Os grupos são ordenados por espaço recuperável.
   - O I/O é limitado: padrão de 2 leituras simultâneas, buffer de 1 MB, leitura sequencial. A etapa pode ser cancelada entre blocos e devolve o resultado parcial.
   - O progresso é real: bytes lidos de um total conhecido (a soma dos candidatos), arquivos processados e etapa atual.
4. **Infrastructure** (`Infrastructure/Fingerprinting/`):
   - Abertura via `CreateFileW` com `FILE_FLAG_OPEN_NO_RECALL` (nunca traz dados da nuvem), `FILE_FLAG_OPEN_REPARSE_POINT` (não segue links) e compartilhamento total (`READ | WRITE | DELETE`), para não bloquear outros programas.
   - Antes de ler, os atributos são **conferidos de novo pelo handle** (`FileAttributeTagInfo`). Se o arquivo virou placeholder ou reparse point depois da varredura, ele é descartado sem leitura.
   - A identidade vem de `GetFileInformationByHandleEx` (`FileIdInfo` e `FileStandardInfo`).
   - Hash: `System.IO.Hashing.XxHash3` e `SHA256` do .NET.
   - **Último acesso preservado** (ver decisão 1): `SetFileTime` com `0xFFFFFFFF` no handle desliga a atualização da data de último acesso para as leituras daquele handle, sem alterar nenhuma data.
5. **TestKit**: `Hardlink(relativo, alvo)` (via `mklink /H`, sem administrador), arquivos com o mesmo início e fim mas o meio diferente, e arquivo bloqueado por outro handle.
6. **Dependência nova**: `System.IO.Hashing` (Microsoft), já prevista na Fase 01.

## Arquivos

Criados:
- `src/WithK.Domain/Fingerprinting/{FileIdentity,ContentHash,DuplicateGroup,HardlinkSet,FingerprintSkip}.cs`
- `src/WithK.Application/Abstractions/{IFileIdentityReader,IContentHasher}.cs`
- `src/WithK.Application/Pipeline/Fingerprinting/{FingerprintStage,FingerprintResult,FingerprintProgress}.cs`
- `src/WithK.Infrastructure/Fingerprinting/{FileIdentityReader,ContentHasher}.cs` e `src/WithK.Infrastructure/Windows/NativeFile.cs` (P/Invoke)
- Testes: `Domain.Tests/Fingerprinting/*`, `Application.Tests/Fingerprinting/*` (com portas falsas), `Infrastructure.Tests/Fingerprinting/*`

Modificados: `Directory.Packages.props`, `WithK.Infrastructure.csproj`, `ServiceCollectionExtensions.cs`, `CompositionRoot.cs`, `SandboxBuilder.cs`, `LayerDependencyTests.cs`.

## Critérios de aceitação

- **Duplicatas reais**: arquivos idênticos em pastas diferentes formam um grupo com o `RecoverableBytes` correto.
- **Mesmo tamanho, conteúdo diferente**: arquivos com início e fim iguais e o meio diferente passam pelo hash parcial e são separados pelo SHA-256. Nenhum falso positivo.
- **Hardlinks**: dois caminhos para os mesmos dados formam um `HardlinkSet`, não uma duplicata, e não somam espaço recuperável. Um hardlink com mais uma cópia independente gera um grupo com 2 cópias físicas.
- **Placeholders**: nunca abertos para leitura, nem quando passam a ser placeholder depois da varredura.
- **Arquivo alterado durante a leitura**: sai do grupo com `ChangedDuringRead`.
- **Arquivo em uso ou sem permissão**: descartado com o motivo, e o restante continua.
- **Zero escrita**: conteúdo, tamanho e datas de criação, escrita **e último acesso** iguais antes e depois.
- **Leitura mínima**: um teste conta os bytes lidos e confirma que grupos resolvidos pelo hash parcial nunca chegam à leitura completa.
- **Cancelamento**: termina em menos de 1 s, mesmo no meio de um arquivo grande, e libera os handles.
- Build sem avisos, todos os testes verdes e testes de arquitetura mantidos (as portas novas só têm operações de leitura).

## Decisões (suas)

1. **Data de último acesso.** Ler o conteúdo de um arquivo faz o Windows atualizar essa data, quando o recurso está ligado. Para evitar isso, o handle precisa do direito `FILE_WRITE_ATTRIBUTES` e de uma chamada `SetFileTime(-1)`, que não muda nenhuma data: só suspende a atualização.
   - **(Recomendado) Preservar**: abre com `FILE_WRITE_ATTRIBUTES` e suspende a atualização. Se o direito for negado, abre só para leitura e registra que o último acesso daquele arquivo pode ter mudado.
   - Não preservar: abre só para leitura e aceita a atualização. É mais simples, mas contraria "nenhuma alteração durante a análise".
2. **Tamanho mínimo dos candidatos**: 64 KB, como na Fase 03. Abaixo disso o espaço recuperável é irrelevante e o número de arquivos explode. Ajustável depois.
3. **Unidades de rede e removíveis**: **(recomendado)** não hashear por padrão, porque seria lento e possivelmente caro; esses grupos ficam como "mesmo tamanho, não verificado". A Fase 07 pode oferecer a opção.

## Riscos

| Risco | Mitigação |
|---|---|
| Arquivos de vários GB deixam a etapa longa | Hash parcial elimina a maioria; progresso por bytes; cancelável entre blocos |
| Antivírus inspeciona cada leitura | Concorrência limitada (2), leitura sequencial, o mínimo de bytes |
| Arquivo alterado entre a varredura e o hash | Identidade conferida pelo handle antes e depois da leitura |
| Hidratação acidental do OneDrive | `FILE_FLAG_OPEN_NO_RECALL` e nova conferência dos atributos pelo handle antes de ler |
| Colisão de hash | O XxHash3 só filtra; a igualdade é decidida pelo SHA-256 |
| Hardlinks em volumes diferentes com o mesmo file ID | A chave é (número de série do volume, file ID) |
| `FILE_WRITE_ATTRIBUTES` negado em pastas do sistema | Recai para leitura simples e registra que o último acesso pode ter mudado (decisão 1) |
