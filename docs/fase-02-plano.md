# WithK — Fase 02: Estrutura do projeto e infraestrutura

Status: **implementada em 19/12/2026, aguardando sua validação**. Resultado: build sem avisos, 17 testes verdes (5 de arquitetura, 12 de infraestrutura) e app aberto sem elevação, com log gravado.

Desvios do plano:
- A solução usa `WithK.slnx`, o formato padrão do SDK 10, em vez de `WithK.sln`.
- A UI do protótipo nunca foi versionada: a regra `*.app` do `.gitignore` ignorava `src/WithK.App`, porque o Git no Windows não diferencia maiúsculas. A exceção `!/src/WithK.App/` foi adicionada nesta fase.
- `WithK.Domain.Tests` e `WithK.Application.Tests` existem, mas ainda sem testes; o conteúdo chega nas Fases 03+.

Objetivo: criar o esqueleto definitivo da solução (4 camadas + testes), a infraestrutura transversal e um shell WPF vazio. **Nenhuma funcionalidade de análise ou remoção nesta fase.**

## Ambiente (resolvido em 19/12/2026, opção B)

C: estava com 0 GB livres. Por escolha sua, o ambiente roda inteiro em E::

- .NET SDK 10.0.405 (runtimes NETCore, WindowsDesktop e AspNetCore 10.0.16) em `E:\dotnet`, instalado pelo `dotnet-install.ps1` oficial (assinatura Microsoft verificada), sem alterar o PATH do sistema.
- Caches em `E:\.devcache`: `nuget`, `nuget-http`, `temp`, `dotnet-home`.
- `tools/dev-env.ps1` configura só a sessão atual: `. .\tools\dev-env.ps1` antes de qualquer `dotnet`.
- Verificado: restore, build e teste de um projeto xUnit net10.0 descartável, com pacotes baixados para `E:\.devcache\nuget`.

## Passos

1. Fixar o SDK em `global.json` (`10.0.405`, `rollForward: latestFeature`). `build.ps1` carrega `tools/dev-env.ps1` automaticamente.
2. Preservar o protótipo: commit do estado atual como linha de base (`spike: protótipo inicial`), depois removê-lo da solução. O código validado será portado e revisado nas Fases 03 (scanner) e 05 (proteção), com histórico no git.
3. Configuração comum na raiz:
   - `Directory.Build.props`: `net10.0`, Nullable, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, ImplicitUsings, `Deterministic`.
   - `Directory.Packages.props`: versões centralizadas dos pacotes.
   - `.editorconfig`: estilo e severidade de analisadores.
4. Projetos e referências (a direção das dependências é imposta pelas referências):

   | Projeto | TFM | Referencia |
   |---|---|---|
   | `WithK.Domain` | `net10.0` (sem dependência de Windows) | — |
   | `WithK.Application` | `net10.0` | Domain |
   | `WithK.Infrastructure` | `net10.0-windows` | Application, Domain |
   | `WithK.App` | `net10.0-windows` (WPF) | Application, Infrastructure (só na raiz de composição) |
   | `WithK.TestKit` | `net10.0-windows` | Application, Domain |
   | `WithK.Domain.Tests`, `WithK.Application.Tests`, `WithK.Infrastructure.Tests`, `WithK.Architecture.Tests` | `net10.0[-windows]` | conforme a camada |

5. Infraestrutura transversal:
   - Portas mínimas em `Application/Abstractions`: `IClock`, `IAppDataPaths`.
   - Implementações em Infrastructure: `SystemClock`, `AppDataPaths` (`%LOCALAPPDATA%\WithK\{logs,data}`).
   - Logging com `Microsoft.Extensions.Logging` e um provedor de arquivo simples e rotativo em `logs\` (diagnóstico do app; o histórico de operações é a Fase 10).
   - DI com `Microsoft.Extensions.DependencyInjection`; raiz de composição em `App.xaml.cs`.
   - Tratamento global de exceções não observadas (UI, `TaskScheduler`, `AppDomain`), com log e mensagem ao usuário.
6. Shell WPF:
   - `app.manifest`: `requestedExecutionLevel=asInvoker`, `longPathAware`, DPI `PerMonitorV2`.
   - Janela principal com navegação lateral e 4 telas vazias: Dashboard, Análise, Resultados, Histórico.
   - `Design/`: apenas tokens (cores, tipografia, espaçamento, raios). Componentes visuais ficam para a Fase 07.
   - MVVM com `CommunityToolkit.Mvvm`.
7. TestKit: `SandboxBuilder` (árvore de arquivos artificiais fora de AppData, com datas, tamanhos e junctions), portado do protótipo; `FakeClock`.
8. Testes de arquitetura (reflexão sobre referências de assembly, sem pacote extra):
   - Domain não referencia Application, Infrastructure, WPF nem `Microsoft.Win32`.
   - Application não referencia Infrastructure nem WPF.
9. Script `build.ps1` (restore, build, test) e atualização do README.

## Arquivos

Criados: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `build.ps1`, os 9 `.csproj`, `src/WithK.Application/Abstractions/{IClock,IAppDataPaths}.cs`, `src/WithK.Infrastructure/{SystemClock,AppDataPaths,Logging/FileLoggerProvider}.cs`, `src/WithK.App/{app.manifest,Shell/*,Views/*,ViewModels/*,Design/Tokens.xaml}`, `tests/WithK.TestKit/{SandboxBuilder,FakeClock}.cs`, `tests/WithK.Architecture.Tests/LayerDependencyTests.cs`, mais testes de infraestrutura (paths, logger).

Modificados: `WithK.sln`, `README.md`, `.gitignore`.

Removidos da solução (preservados no commit de linha de base): `src/WithK.Core`, `src/WithK.App` atual, `tests/WithK.Core.Tests`.

## Critérios de aceitação

- `dotnet --version` resolve 10.0.4xx via `global.json`.
- `dotnet build` sem erros e sem avisos (avisos tratados como erro).
- `dotnet test` verde, incluindo os testes de arquitetura.
- O app abre sem pedir elevação, navega entre as 4 telas vazias e grava log em `%LOCALAPPDATA%\WithK\logs`.
- Domain e Application não dependem de Windows nem de WPF, verificado por teste.
- Nenhuma funcionalidade de varredura ou remoção presente.

## Riscos

| Risco | Mitigação |
|---|---|
| Esquecer de carregar `dev-env.ps1` faz o `dotnet` usar o SDK 8 em C:, que está cheio | `global.json` exige 10.0.4xx e falha cedo com mensagem clara; `build.ps1` carrega o ambiente sozinho |
| C: continua cheio, o que deixa o Windows instável | Fora do escopo do projeto; recomendo liberar espaço quando puder |
| Pacotes NuGet exigem internet na primeira restauração | Só na primeira vez; depois o app funciona offline |
| Mudanças de analisadores do .NET 10 geram avisos no código portado | Corrigidos na fase em que o código for portado |
