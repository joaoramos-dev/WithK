# WithK — Fase 01: Arquitetura, stack e planejamento técnico

Status: **aprovada em 19/12/2026**, com todas as recomendações da seção 9: .NET 10 SDK, WPF com design system próprio, migração do código validado do protótipo, SQLite (`Microsoft.Data.Sqlite`) e quarentena por volume.

---

## 1. Situação atual

Antes da especificação completa chegar, foi criado um **protótipo** (solução `WithK.sln`, 3 projetos, 28 testes verdes). Ele violou a metodologia da seção 13, pois implementou tudo de uma vez, e tem não conformidades com as seções 4.3, 4.4, 6 e 7:

| Não conformidade no protótipo | Regra violada |
|---|---|
| Detecta cache em AppData por nome genérico de pasta (`Cache`, `GPUCache`…) | 4.3: só com regras verificáveis por aplicação |
| Recomenda pastas "órfãs" inteiras em `AppData\<App>` | 4.4: não excluir pastas inteiras de aplicações; 4.3: dados de aplicações |
| Considera hardlinks como duplicatas (remover não libera espaço) | 3.2 / 12: classificação correta |
| Detecção de arquivo em uso por tentativa de abertura, sem identificar o processo | 4.2 |
| Usa `SHFileOperation` (API legada), sem quarentena, histórico ou restauração | 6, 10 |
| Sem recuperação de operação interrompida | 10 |
| UI sem dashboard de unidade, etapas da análise ou seleção por grupos | 7 |
| Camadas misturadas (domínio + Win32 + regras no mesmo projeto) | 8 |

**Proposta:** tratar o protótipo como *spike* de validação técnica. Na Fase 02 a estrutura é refeita conforme este documento, e o código validado (canonicalização de caminhos, regras de proteção, revalidação pré-remoção, testes com sandbox) é migrado para o módulo correto e revisado. O restante é descartado.

## 2. Ambiente de desenvolvimento

| Item | Encontrado | Observação |
|---|---|---|
| SO | Windows 11 Pro 10.0.26300 | |
| .NET SDK | **8.0.202 apenas** | .NET 8 saiu de suporte em 10/11/2026. **Requer instalar o .NET 10 SDK (LTS)** |
| Node.js | 26.x | Disponível, não é necessário |
| Rust | ausente | Elimina Tauri sem instalação extra |
| Python | ausente | |
| Git | repositório iniciado, sem commits | |
| Visual Studio | não verificado | Tudo funciona via `dotnet` CLI |

## 3. Avaliação de stacks

| Critério | **.NET 10 + WPF** | .NET 10 + WinUI 3 | .NET + Avalonia | Tauri (Rust + Web) | Electron |
|---|---|---|---|---|---|
| Integração nativa Windows (Win32, Shell, Restart Manager, registro) | Excelente (P/Invoke) | Excelente | Excelente (mesmo .NET) | Boa, via Rust | Fraca (node-ffi/sidecar) |
| Desempenho em varredura grande | Excelente | Excelente | Excelente | Excelente | Médio |
| Memória ociosa | ~60–90 MB | ~80–120 MB | ~70–100 MB | ~40–80 MB | 200+ MB |
| Visual estilo Linear/Raycast | Exige design system próprio (viável, controle total) | Fluent pronto, menos controle fino | Muito bom, estilização tipo CSS | Mais fácil (HTML/CSS) | Mais fácil |
| Maturidade / estabilidade | Muito alta | Média (bugs de tooling, empacotamento) | Alta | Alta | Alta |
| Build sem Visual Studio | Sim | Parcial | Sim | Requer Rust | Sim |
| Testabilidade | Alta (MVVM) | Alta | Alta | Média (duas linguagens) | Média |
| Executável sem empacotamento MSIX | Sim | Possível, com ressalvas | Sim | Sim | Sim |
| Dependências externas | Nenhuma obrigatória | Windows App SDK | Pacote Avalonia | Rust toolchain, WebView2 | Chromium embutido |

**Recomendação: C# / .NET 10 + WPF**, com design system próprio e minimalista (tokens de cor, tipografia e espaçamento, controles reescritos). Motivos: integração nativa máxima, uma linguagem só, núcleo e UI testáveis, executável simples, sem runtime web. A estética pedida é alcançável em WPF com templates próprios. É mais trabalho que HTML/CSS, mas sem custo de memória ou de segurança.

Alternativa válida: **WinUI 3**, se você preferir aparência Fluent nativa (Mica, controles Windows 11) em troca de mais atrito de tooling e empacotamento.

## 4. Arquitetura proposta

Clean Architecture em 4 camadas. Dependências apontam para dentro: a UI depende de Application, Application depende de Domain, Infrastructure implementa as interfaces de Application. Interfaces só onde há teste ou substituição real.

```
┌─────────────────────────────────────────────────────┐
│ WithK.App (WPF)        Application Shell + UI         │
├─────────────────────────────────────────────────────┤
│ WithK.Application      Pipeline (8 etapas), casos de  │
│                        uso, portas (interfaces)       │
├─────────────────────────────────────────────────────┤
│ WithK.Domain           Entidades, regras de proteção, │
│                        classificação, risco — puro,   │
│                        sem I/O                        │
├─────────────────────────────────────────────────────┤
│ WithK.Infrastructure   Win32/Shell/Registro/RM,       │
│                        SQLite, quarentena             │
└─────────────────────────────────────────────────────┘
```

### Mapeamento dos módulos (seção 8)

| Módulo | Projeto | Responsabilidade | Interface (porta) |
|---|---|---|---|
| Application Shell | App | Janela, navegação, DI, ciclo de vida | — |
| File System Scanner | Infrastructure | Enumeração sem seguir reparse points, concorrência limitada | `IFileSystemScanner` |
| Metadata Collector | Infrastructure | Tamanho, datas, atributos, file ID, contagem de links, placeholder de nuvem | (parte do scanner) |
| File Fingerprinting | Application + Infra | Tamanho → hash parcial → hash completo | `IContentHasher` |
| Application Recognition | Domain + Infra | Catálogo de apps instalados, processos, serviços, regras por aplicação | `IInstalledAppCatalog`, `IProcessInspector` |
| Protection Rules | Domain | Áreas protegidas, tipos sensíveis, regras inegociáveis | — (puro) |
| Classification Engine | Domain | Categoria + evidências | — (puro) |
| Risk Assessment Engine | Domain | Fatores de risco → nível de risco | — (puro) |
| Recommendation Engine | Domain | Confiança final + justificativa + ação recomendada | — (puro) |
| Cleanup Manager | Application + Infra | Revalidação, Lixeira, resultados parciais | `IRecycleBin`, `ILockInspector` |
| Quarantine Manager | Infrastructure | Mover com manifesto, restaurar | `IQuarantineStore` |
| Operation History | Infrastructure | Diário de operações, recuperação após falha | `IOperationJournal` |
| User Interface | App | Dashboard, análise, resultados, histórico | — |

### Pipeline (seção 5)

```
Discovery ─▶ Fingerprinting ─▶ Context Analysis ─▶ Risk Assessment
   ─▶ Classification ─▶ Recommendation ─▶ [User Approval] ─▶ Safe Cleanup
```

- Etapas 1–6 são **somente leitura**. Isso é garantido por construção: as portas usadas nessas etapas não expõem nenhuma operação de escrita.
- Etapas comunicam-se por `System.Threading.Channels` **limitados**, o que dá contrapressão e controle de memória.
- Cada etapa publica progresso real (itens/bytes, etapa atual), sem percentual artificial.

## 5. Decisões técnicas principais

**Scanner.** `FileSystemEnumerable<T>` com transformação própria, sem alocar `FileInfo` por item. Nunca segue symlinks/junctions, que são registrados como "link não seguido". Paralelismo limitado e configurável (padrão 2–4 workers). Caminhos longos são suportados.

**Metadados que mudam decisões:**
- *File ID + contagem de hardlinks*: hardlinks não são duplicatas e não liberam espaço.
- *Placeholders de nuvem* (OneDrive, atributos `RecallOnDataAccess`/`Offline`): **nunca lidos nem hasheados**, pois isso dispararia o download. Ficam sempre como "Arquivos de sincronização", protegidos.
- *Último acesso*: só usado se `NtfsDisableLastAccessUpdate` permitir.

**Fingerprinting progressivo.** (1) agrupar por tamanho → (2) descartar mesmo file ID → (3) XxHash3 dos primeiros e últimos 64 KB → (4) SHA-256 completo só dos que sobraram. Leitura sequencial, concorrência de I/O limitada, cancelável.

**Reconhecimento de aplicações.** Instalados vêm do registro (Uninstall HKLM/HKCU, 32/64 bits) e de pacotes AppX/MSIX. Ativos vêm de processos (caminho do executável) e serviços (ImagePath). Para AppData, um **catálogo declarativo de regras por aplicação** (JSON versionado, cada regra com testes), por exemplo:

```json
{ "app": "Google Chrome", "match": { "process": "chrome", "installed": "Google Chrome" },
  "caches": ["%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Cache",
             "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Code Cache"],
  "neverTouch": ["**\\Login Data*", "**\\Cookies*", "**\\Extensions\\**", "**\\Preferences"] }
```

Sem regra verificável, o conteúdo de AppData **nunca passa de Baixa** e nunca é sugerido como pasta inteira (seção 4.3).

**Risco separado de classificação.** A classificação responde "o que é isto". O risco responde "o que pode quebrar". Fatores de risco: em uso, atividade recente, binário, tipo sensível, dentro de diretório de app, pasta de sincronização, regra ausente. A confiança final é uma função determinística (evidências, risco), e **toda evidência e todo fator ficam registrados** no item, o que serve de base para a justificativa na UI.

**Detecção de uso.** Restart Manager (`RmGetList`) identifica *qual* processo usa o arquivo, sem privilégio de administrador. Quando falha, recorre à tentativa de abertura com compartilhamento restrito.

**Remoção segura e TOCTOU:**
- *Quarentena*: abre o arquivo por handle (`FILE_FLAG_OPEN_REPARSE_POINT`, acesso `DELETE`, sem compartilhar escrita), valida pelo handle (file ID, caminho final, tamanho, data, ainda dentro do escopo) e move com `SetFileInformationByHandle(FileRenameInfo)` para `<volume>\.withk\quarantine\` no mesmo volume. É atômico e imune a troca de caminho entre validação e ação. O manifesto guarda origem, SHA-256, tamanho, datas, operação e data.
- *Lixeira*: `IFileOperation` com `FOFX_RECYCLEONDELETE`, precedido de revalidação imediata. Limitação documentada: a API do Shell trabalha por caminho, então existe uma janela mínima de TOCTOU. A quarentena é o modo indicado para máxima garantia.
- Nunca exclusão recursiva indiscriminada: pastas são processadas item a item, com revalidação, e falhas parciais são reportadas por item.

**Histórico e recuperação.** SQLite local (`Microsoft.Data.Sqlite`) em `%LOCALAPPDATA%\WithK\`. Cada operação grava a *intenção* antes de executar e o *resultado* depois. Na inicialização, intenções sem resultado são reconciliadas contra o disco e a quarentena, e o usuário vê o que ficou incompleto.

**Privilégios.** Manifesto `asInvoker`, sem elevação. Áreas sem permissão são registradas como inacessíveis. Elevação fica fora do escopo inicial; se surgir caso legítimo, é pedida com explicação.

**IA (seção 9).** Fora das fases atuais. A arquitetura reserva uma porta `IExplanationProvider`, opcional, desligada por padrão, só para texto explicativo, **sem acesso ao Cleanup Manager**. Nenhum dado sai da máquina sem autorização explícita.

**Dependências NuGet previstas:** `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Data.Sqlite`, `System.IO.Hashing`, e para testes `xunit` e `FluentAssertions` (opcional). Todas da Microsoft ou da .NET Foundation, exceto FluentAssertions, que pode ser dispensada.

## 6. Estrutura de diretórios

```
WithK/
├─ WithK.sln
├─ Directory.Build.props          # TFM net10.0-windows, nullable, analyzers, warnings como erro
├─ docs/
│  ├─ fase-01-arquitetura.md
│  └─ adr/                        # decisões arquiteturais registradas
├─ rules/apps/*.json              # catálogo de regras por aplicação
├─ src/
│  ├─ WithK.Domain/
│  │  ├─ Files/                   # FileItem, FileIdentity, metadados
│  │  ├─ Protection/              # áreas protegidas, regras inegociáveis
│  │  ├─ Classification/
│  │  ├─ Risk/
│  │  └─ Recommendations/
│  ├─ WithK.Application/
│  │  ├─ Abstractions/            # portas (interfaces)
│  │  ├─ Pipeline/                # etapas 1–6
│  │  ├─ Cleanup/                 # etapas 7–8
│  │  └─ History/
│  ├─ WithK.Infrastructure/
│  │  ├─ Windows/                 # P/Invoke, Shell, Restart Manager, registro
│  │  ├─ FileSystem/              # scanner, coletor de metadados
│  │  ├─ Fingerprinting/
│  │  ├─ Quarantine/
│  │  └─ Persistence/             # SQLite
│  └─ WithK.App/
│     ├─ Design/                  # tokens, tipografia, estilos, controles
│     ├─ Views/                   # Dashboard, Analysis, Results, History
│     └─ ViewModels/
└─ tests/
   ├─ WithK.Domain.Tests/         # puros, rápidos
   ├─ WithK.Application.Tests/    # com fakes das portas
   ├─ WithK.Infrastructure.Tests/ # integração em sandbox isolado (junctions, locks, ACLs)
   └─ WithK.TestKit/              # construtor de sandbox, fakes compartilhados
```

## 7. Riscos e limitações

| Risco | Impacto | Mitigação |
|---|---|---|
| .NET 8 fora de suporte | Sem correções de segurança | Migrar para .NET 10 LTS na Fase 02 |
| TOCTOU na Lixeira (API por caminho) | Item trocado entre validação e ação | Revalidação imediata; quarentena por handle como modo seguro |
| Hidratação de arquivos OneDrive | Downloads massivos, uso de banda | Nunca ler placeholders; detectar atributos antes de qualquer leitura |
| Regras de AppData desatualizadas | Falso positivo em dados de app | Catálogo versionado e testado; sem regra fica Baixa; `neverTouch` vence sempre |
| Varreduras de milhões de arquivos | Memória e tempo | Channels limitados, structs compactos, só candidatos retidos, resultados persistidos em SQLite |
| Antivírus inspecionando cada leitura | Hash lento | Hash progressivo, concorrência limitada, cancelamento |
| Último acesso não confiável | Classificação errada de "antigo" | Detecção da configuração; nunca usado como indicador único |
| Restart Manager sem visibilidade de processos elevados | Arquivo em uso não detectado | Recorre à tentativa de abertura; na dúvida, Baixa |
| Unidades de rede/removíveis sem Lixeira | Exclusão permanente acidental | Remoção recusada nelas; só quarentena, se aprovada |
| Estética refinada em WPF | Esforço de UI | Design system próprio desde a Fase 07, poucos componentes bem feitos |
| Falsa sensação de segurança | Usuário confia demais em "Alta" | Texto explícito: confiança não é garantia; seleção padrão vazia |

## 8. Fases

| Fase | Entrega | Critério de aceitação resumido |
|---|---|---|
| 01 | Este documento | Aprovação da stack, arquitetura e fases |
| 02 | Estrutura do projeto e infraestrutura | Solução .NET 10 com 4 camadas + TestKit; DI; logging; build e testes verdes; protótipo migrado ou removido |
| 03 | Scanner e metadados | Varre sandbox de 1M itens sintéticos com memória limitada; não segue links; cancela com segurança; zero escrita |
| 04 | Fingerprinting e duplicatas | Hash progressivo; hardlinks e placeholders excluídos; testes de colisão/tamanho igual |
| 05 | Reconhecimento de apps e proteção | Catálogo instalado/processos/serviços; regras JSON; testes de junction, traversal, ACL restrita |
| 06 | Classificação e risco | Nenhuma classificação com indicador único (teste de propriedade); evidências em todo item |
| 07 | Interface e dashboard | Design system; dashboard de unidade; tela de análise com etapa real, sem percentual falso |
| 08 | Recomendações | Lista com motivo, proteção e recomendação; filtros, busca, seleção por grupo seguro |
| 09 | Remoção segura e quarentena | Revalidação; Lixeira; quarentena por handle; falhas parciais tratadas |
| 10 | Histórico e restauração | Diário com intenção/resultado; recuperação após interrupção; restauração da quarentena |
| 11 | Testes, otimização e hardening | Toda a lista da seção 11 coberta; perfil de memória/desempenho; revisão de segurança |
| 12 | Build e distribuição | Executável assinado (se houver certificado), instalador (MSIX ou Inno Setup), sem admin |

Antes de cada fase vem o plano detalhado, a lista de arquivos, os critérios de aceitação e os riscos. Depois vem a aprovação.

## 9. Decisões pendentes (suas)

1. **.NET 10 SDK**: autoriza instalar? (`winget install Microsoft.DotNet.SDK.10`)
2. **UI**: WPF com design system próprio (recomendado) ou WinUI 3?
3. **Protótipo atual**: migrar o código validado na Fase 02 (recomendado) ou descartar tudo?
4. **SQLite** para histórico e quarentena: aceita a dependência `Microsoft.Data.Sqlite`?
5. **Local da quarentena**: por volume (`<unidade>\.withk\quarantine`, atômico, recomendado) ou central em `%LOCALAPPDATA%` (exige cópia entre volumes)?
