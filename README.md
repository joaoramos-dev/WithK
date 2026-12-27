<img src="docs/imagens/icone.png" alt="" width="96" />

# WithK

O WithK mostra o que está enchendo o disco do seu Windows e explica por que cada item pode ou não sair. Ele só mexe em um arquivo depois que você confirma.

**[Baixar o WithK.exe](https://github.com/joaoramos-dev/WithK/releases/latest)** · [Como usar, atualizar e remover](docs/uso.md)

![Visão geral do WithK, com o uso das unidades, o espaço por categoria e as recomendações prioritárias](docs/imagens/visao-geral.png)

*As imagens usam dados fictícios.*

## De onde vem o nome

É uma brincadeira com Conká e o meme "limpa, limpa, limpa, limpa". Leia "with K" em português, "com K", e diga em voz alta.

## Como funciona

1. Escolha as pastas e analise. Essa parte só lê, então nenhum arquivo muda.
2. Veja o que apareceu. Cada item traz o motivo da recomendação, os riscos e o nível de confiança.
3. Marque o que pode sair e confira a lista antes de confirmar.
4. Os arquivos vão para uma quarentena. Se mudar de ideia, você os devolve ao lugar de onde saíram.

> **Mover para a quarentena não libera espaço.** Os arquivos continuam no mesmo disco. O espaço só volta quando você os exclui para sempre, no fim da operação ou no Histórico, com outra confirmação. Essa exclusão não pode ser desfeita.

| Por que um item foi sugerido | Revisão antes de mover |
|---|---|
| ![Detalhes de um arquivo duplicado, com evidências e cuidados](docs/imagens/detalhes.png) | ![Lista do que vai sair e do que vai ficar](docs/imagens/revisao.png) |

## O que ele encontra

- Temporários e resíduos, como instaladores antigos e despejos de memória
- Caches de aplicações conhecidas, como Chrome, Edge, Opera GX, Discord, Spotify, Steam, Battle.net, VS Code, npm, NuGet e pip
- Perfis descartáveis que ferramentas de automação de navegador esquecem na pasta temporária, se nenhum programa os usa
- Caches de aplicações que não foram encontradas no computador
- Arquivos duplicados, confirmados pelo conteúdo (SHA-256)
- Arquivos volumosos e pastas sem atividade há muito tempo

Cada recomendação diz se o espaço volta a ser ocupado depois. A tela de resultados também soma o que está quase liberado, como o cache de um programa que ficou aberto, e mostra em que ritmo os perfis descartáveis aparecem.

## IA opcional

Se você não reconhece um item, pode perguntar a uma IA o que ele provavelmente é. A resposta é só uma explicação. A IA não marca nem exclui nada, e a recomendação e a confiança do item continuam as mesmas.

Dá para usar um modelo no seu computador, pelo Ollama ou LM Studio, ou um serviço na nuvem com a sua chave de API. Se o texto pode sair da máquina, o WithK mostra exatamente o que vai enviar e espera a sua autorização, item por item. O conteúdo dos arquivos nunca é enviado.

Quem já usa uma IA por assinatura pode copiar um texto pronto com os itens recomendados e colar nela. Nesse caso, o WithK não envia nada nem lê a resposta.

## Segurança

- Nada sai do lugar sem a sua confirmação, e não há limpeza em segundo plano.
- Arquivos do Windows, programas instalados e dados de aplicações, como perfis, sessões e configurações, são protegidos e não podem ser marcados.
- Nenhuma recomendação se baseia em um único indicador, como a idade do arquivo.
- Cada arquivo é conferido de novo logo antes de sair. Se mudou ou está em uso, ele fica.
- Toda operação fica registrada no Histórico.
- Funciona sem internet e não pede administrador. Só usa a rede se você ligar a [IA opcional](docs/uso.md#ia-opcional), que vem desligada.

Confiança indica a força das evidências, não garantia de segurança. Confira a lista antes de confirmar. Os detalhes estão na [revisão de segurança](docs/fase-11-seguranca.md) e na [política de privacidade](docs/privacidade.md). Para avisar sobre uma falha, veja [SECURITY.md](SECURITY.md).

## Instalação

O WithK não tem instalador. Baixe o `WithK.exe`, coloque-o em uma pasta sua e abra. O .NET já vem dentro.

Precisa de Windows 10 ou 11 de 64 bits, e até agora foi testado só no Windows 11. O programa ainda não tem assinatura digital, então o Windows pode avisar que ele é desconhecido. O [guia de uso](docs/uso.md) mostra como conferir se o arquivo é o original, e a [política de assinatura](docs/assinatura.md) explica como cada versão é gerada.

## Desenvolvimento

C# e .NET 10 com WPF, em camadas. Os testes de arquitetura garantem a direção das dependências.

| Projeto | Papel |
|---|---|
| `src/WithK.Domain` | Regras de proteção, classificação, risco e recomendação, sem acesso a arquivos |
| `src/WithK.Application` | Etapas da análise e casos de uso |
| `src/WithK.Infrastructure` | Acesso ao Windows: varredura, aplicações instaladas, quarentena e registros |
| `src/WithK.Assistant` | IA opcional: a única parte que usa a rede |
| `src/WithK.App` | Interface |
| `rules/apps` | Regras das aplicações conhecidas, em JSON |
| `tests` | Testes por camada, com arquivos artificiais e um computador fictício |

Para compilar e testar, instale o [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0), versão 10.0.405 ou mais recente, e rode no PowerShell:

```powershell
$env:WITHK_SKIP_DEV_ENV = '1'
.\build.ps1
```

Sem essa variável, o script procura o SDK em `E:\dotnet` e guarda os caches em `E:\.devcache`. Para usar outras pastas, defina `WITHK_DOTNET_ROOT` e `WITHK_DEV_CACHE`.

Para abrir o programa a partir do código:

```powershell
dotnet run --project src/WithK.App
```

Para gerar o `WithK.exe`, siga o [roteiro de versão](docs/gerar-versao.md).

<details>
<summary>Planejamento e decisões de cada fase</summary>

- [Fase 01: arquitetura, stack e planejamento](docs/fase-01-arquitetura.md)
- [Fase 02: estrutura do projeto e infraestrutura](docs/fase-02-plano.md)
- [Fase 03: scanner e metadados](docs/fase-03-plano.md)
- [Fase 04: fingerprinting e duplicatas](docs/fase-04-plano.md)
- [Fase 05: aplicações e proteção](docs/fase-05-plano.md)
- [Fase 06: classificação e risco](docs/fase-06-plano.md)
- [Fase 07: interface e dashboard](docs/fase-07-plano.md)
- [Fase 08: recomendações e seleção](docs/fase-08-plano.md)
- [Fase 09: remoção segura e quarentena](docs/fase-09-plano.md)
- [Fase 10: histórico, restauração e esvaziamento da quarentena](docs/fase-10-plano.md)
- [Fase 11: testes, otimização e hardening](docs/fase-11-plano.md)
- [Fase 12: build, empacotamento e distribuição](docs/fase-12-plano.md)
- [Fase 13: IA opcional para explicar itens](docs/fase-13-plano.md)
- [Fase 14: do diagnóstico à decisão](docs/fase-14-plano.md)
- [Fase 15: assinatura digital](docs/fase-15-plano.md)

</details>

## Licenças

O código do WithK usa a [licença MIT](LICENSE). O `WithK.exe` também leva o .NET e outros componentes, cada um com a própria licença. Todas estão em [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
