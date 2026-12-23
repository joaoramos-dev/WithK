# WithK — Intelligent Storage Analyzer

Aplicação desktop para Windows que analisa o armazenamento, identifica desperdício real de espaço e recomenda remoções explicáveis, com segurança acima do espaço recuperado.

**Versão 1.0.0.** Um único `WithK.exe`, sem instalação, sem administrador e sem internet: veja [como usar, atualizar e remover](docs/uso.md).

A interface mostra o uso das unidades, executa a análise e lista os itens com a recomendação e o motivo de cada um. Você pode marcar itens, um a um ou por grupos seguros, revisar o que sairia e, depois de confirmar, mover para uma quarentena recuperável. Por trás dela estão a varredura somente leitura (Discovery), a confirmação de duplicatas por hash (Fingerprinting), a decisão de proteção por arquivo (Context Analysis) e a classificação com categoria, risco e confiança explicados. Depois da sua confirmação, o app move os arquivos para `<unidade>\.withk\quarantine`, com registro e opção de devolver. Isso não libera espaço. No Histórico, você escolhe o que devolver e o que excluir para sempre. A exclusão definitiva só alcança o que já está na quarentena, exige uma confirmação própria e nunca é automática. Planejamento e decisões em [`docs/`](docs/):

- [Fase 01: arquitetura, stack e planejamento](docs/fase-01-arquitetura.md) (aprovada)
- [Fase 02: estrutura do projeto e infraestrutura](docs/fase-02-plano.md)
- [Fase 03: scanner e metadados](docs/fase-03-plano.md)
- [Fase 04: fingerprinting e duplicatas](docs/fase-04-plano.md)
- [Fase 05: aplicações e proteção](docs/fase-05-plano.md)
- [Fase 06: classificação e risco](docs/fase-06-plano.md)
- [Fase 07: interface e dashboard](docs/fase-07-plano.md)
- [Fase 08: recomendações e seleção](docs/fase-08-plano.md)
- [Fase 09: remoção segura e quarentena](docs/fase-09-plano.md)
- [Fase 10: histórico, restauração e esvaziamento da quarentena](docs/fase-10-plano.md)
- [Fase 11: testes, otimização e hardening](docs/fase-11-plano.md), com a [revisão de segurança](docs/fase-11-seguranca.md)
- [Fase 12: build, empacotamento e distribuição](docs/fase-12-plano.md)

## Stack

C# / .NET 10 (LTS) + WPF, Clean Architecture em 4 camadas.

| Projeto | TFM | Papel |
|---|---|---|
| `src/WithK.Domain` | `net10.0` | Entidades e regras puras (proteção, classificação, risco, recomendação), sem I/O |
| `src/WithK.Application` | `net10.0` | Pipeline de análise, casos de uso e portas (`Abstractions/`) |
| `src/WithK.Infrastructure` | `net10.0-windows` | Implementações Windows: relógio, pastas, log; depois scanner, Shell, Restart Manager, SQLite, quarentena |
| `src/WithK.App` | `net10.0-windows` | Shell WPF (MVVM), design system em `Design/`, raiz de composição |
| `tests/WithK.TestKit` | | `SandboxBuilder` (árvores de arquivos artificiais), `FakeSystem` (computador fictício em memória), `FakeClock` |
| `tests/WithK.CrashHost` | | Programa auxiliar, encerrado à força pelos testes de interrupção. Só aceita pastas criadas por eles |
| `tests/WithK.*.Tests` | | Testes por camada e testes de arquitetura |

A direção das dependências (App → Application → Domain; Infrastructure implementa Application) é garantida por `tests/WithK.Architecture.Tests`.

## Ambiente de desenvolvimento

O SDK e os caches ficam em E: (C: estava sem espaço):

- .NET SDK 10.0.405 em `E:\dotnet`, fixado por `global.json`;
- NuGet, temporários e home da CLI em `E:\.devcache`.

```powershell
.\build.ps1                       # restore + build + test (carrega o ambiente sozinho)
.\build.ps1 -Heavy                # inclui os testes de volume, bem mais demorados
```

Para gerar o `WithK.exe` de uma versão, siga [este roteiro](docs/gerar-versao.md).

Para usar `dotnet` diretamente, carregue o ambiente na sessão:

```powershell
. .\tools\dev-env.ps1
```

```powershell
dotnet run --project src/WithK.App
```

Logs de diagnóstico: `%LOCALAPPDATA%\WithK\logs\withk-yyyyMMdd.log` (14 dias).

## Regras inegociáveis (resumo da especificação)

- Segurança acima de espaço recuperado; nenhuma exclusão sem autorização explícita.
- Nenhuma exclusão permanente por padrão (Lixeira ou quarentena restaurável).
- Nenhuma alteração no Windows durante a análise; nenhuma remoção de recursos em uso.
- Nenhuma classificação baseada em um único indicador; toda recomendação tem justificativa.
- Toda remoção é auditável; funciona sem internet; IA nunca autoriza exclusões.
