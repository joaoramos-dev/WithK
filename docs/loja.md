# Enviar o WithK à Microsoft Store

O WithK ainda não está na loja. Aqui estão os passos e os textos para o envio. O motivo de cada escolha está no [plano da Fase 16](fase-16-plano.md).

## Antes de tudo

A versão da loja só vale para o **Windows 11 24H2 ou mais novo**. No Windows 10, esse tipo de pacote exige uma permissão restrita, que a Microsoft destina a certos jogos. Quem usa outra versão continua com o `WithK.exe` do GitHub.

## 1. Criar a conta e reservar o nome

1. Entre em [storedeveloper.microsoft.com](https://storedeveloper.microsoft.com) e escolha **Individual developer**. Não tem taxa. A Microsoft pede um documento oficial e uma selfie.
2. No Partner Center, crie um produto do tipo **MSIX or PWA app** e reserve o nome **WithK**.
3. Abra **Product identity** e copie três valores para `store/identity.json`. Eles são públicos: todo pacote da loja os mostra.

   | Partner Center | `identity.json` |
   |---|---|
   | Package/Identity/Name | `name` |
   | Package/Identity/Publisher | `publisher` |
   | Package/Properties/PublisherDisplayName | `publisherDisplayName` |

4. Troque `reserved` para `true` e faça o commit.

O nome público do desenvolvedor aparece na página da loja. Confira-o antes de seguir.

## 2. Gerar o pacote

Gere uma versão como sempre ([passo a passo](gerar-versao.md)). Depois que a marca chega ao GitHub, a execução **Versão** prova o pacote no Windows Server 2025 e no Windows 11. Se a prova passar, ela guarda o artefato **WithK-loja** por 30 dias, com o `.msix` e o ícone da página.

O pacote sai sem assinatura. A Microsoft assina depois de aprovar.

## 3. Enviar para poucas pessoas primeiro

Em **Pricing and availability**:

- **Markets:** só países de língua portuguesa, porque o programa está todo em português.
- **Visibility:** **Private audience**, com um grupo que tenha a sua conta Microsoft pessoal. Só essas pessoas veem a página. Essa escolha só existe antes do primeiro envio público.
- **Price:** Free.

Quando a Microsoft aprovar, instale pela loja e confira neste computador:

1. O WithK abre, analisa e mostra o histórico que já existia.
2. Mova um arquivo de teste de `%LOCALAPPDATA%` para a quarentena e devolva. Confira no Explorador se ele voltou.
3. Desinstale. O arquivo devolvido continua no lugar, e o `WithK.exe` comum ainda vê a quarentena.

Só então mude para **Public audience**, em um novo envio.

## 4. Preencher os formulários

### Properties

- **Category:** Utilities & tools.
- **Privacy policy URL:** `https://github.com/joaoramos-dev/WithK/blob/master/docs/privacidade.md`
- **Website:** `https://github.com/joaoramos-dev/WithK`
- **Support contact info:** `https://github.com/joaoramos-dev/WithK/issues`

### Age ratings

Responda ao questionário com a verdade sobre o programa: sem violência, compras, anúncios, conversa entre usuários ou localização. Se perguntarem sobre conteúdo gerado por IA, a resposta é sim, opcional e desligado de início.

### Store listing (português do Brasil)

**Short description**

> Veja o que está enchendo o disco e por que cada item pode ou não sair. O WithK só mexe em um arquivo depois que você confirma.

**Description**

> O WithK analisa as pastas que você escolher, mostra o que ocupa espaço e explica cada recomendação: o motivo, os riscos e o nível de confiança. A análise só lê. Nenhum arquivo muda.
>
> Você marca o que pode sair e confere a lista antes de confirmar. Os arquivos vão para uma quarentena, e dá para devolvê-los ao lugar de onde saíram.
>
> Mover para a quarentena não libera espaço, porque os arquivos continuam no mesmo disco. O espaço só volta quando você os exclui para sempre, com outra confirmação. Essa exclusão não pode ser desfeita.
>
> O QUE ELE ENCONTRA
> Temporários e resíduos, caches de aplicações conhecidas, arquivos duplicados confirmados pelo conteúdo, arquivos volumosos e pastas sem atividade há muito tempo.
>
> O QUE ELE PROTEGE
> Arquivos do Windows, programas instalados e dados de aplicações, como perfis, sessões e configurações, não podem ser marcados. Cada arquivo é conferido de novo logo antes de sair. Se mudou ou está em uso, ele fica.
>
> IA OPCIONAL
> Você pode pedir a uma IA que explique um item. O recurso vem desligado e precisa de um modelo no seu computador ou da sua própria chave de um serviço. As respostas são geradas por IA e podem estar erradas. A IA não marca nem exclui nada. Antes de enviar qualquer texto para fora do computador, o WithK mostra o que será enviado e espera a sua autorização. O conteúdo dos arquivos nunca é enviado. Se uma resposta tiver conteúdo impróprio, avise em github.com/joaoramos-dev/WithK/issues.
>
> O WithK funciona sem internet, não pede administrador, não tem conta nem anúncios e não coleta dados. O código é aberto.
>
> Confiança indica a força das evidências, não garantia de segurança. Confira a lista antes de confirmar.
>
> Antes de desinstalar, abra o Histórico e devolva ou exclua o que estiver na quarentena.

**Product features**

- Explica o motivo, os riscos e a confiança de cada recomendação
- Quarentena com devolução ao lugar de origem
- Duplicados confirmados pelo conteúdo
- Diz se o espaço volta a ser ocupado depois
- Histórico de todas as operações
- Funciona sem internet e sem administrador

**Search terms:** espaço em disco, limpar disco, arquivos duplicados, cache, armazenamento

**Screenshots:** `visao-geral.png`, `detalhes.png` e `revisao.png`, em `docs/imagens`. Os dados são fictícios, e vale dizer isso na legenda.

| Imagem | Legenda |
|---|---|
| `visao-geral.png` | Uso das unidades e recomendações prioritárias. Dados fictícios. |
| `detalhes.png` | Por que um item foi recomendado, com evidências e cuidados. Dados fictícios. |
| `revisao.png` | A lista do que sai e do que fica, antes de confirmar. Dados fictícios. |

### Submission options

Estes dois textos vão em inglês, porque são lidos pela equipe de certificação.

**Restricted capabilities, runFullTrust**

> WithK is a WPF desktop application that analyzes disk usage in the folders the user selects. It needs runFullTrust because it is a full trust Win32 process: it reads the file system, the list of installed programs and the list of running processes to decide what must be protected. After explicit confirmation, it moves the files the user selected to a quarantine folder on the same drive, and it can move them back. It never requests elevation.

**Notes for certification**

> No account is needed. The interface is in Brazilian Portuguese.
>
> To test: select a folder and click "Iniciar análise". The analysis is read-only. In "Resultados", check an item, review the list and confirm. The files go to a hidden quarantine folder on the same drive ("\.withk\quarantine"). In "Histórico" you can restore them ("Devolver ao local de origem") or delete them permanently, which needs a second confirmation. Nothing is removed in the background.
>
> The package uses RuntimeBehavior="win32App" on purpose. The app moves files that belong to other programs, including caches under AppData, and must return them to the exact original location. With "packagedClassicApp", AppData writes are redirected to a private location, so a restored file would be invisible to its owner. The package does not declare unvirtualizedResources, and MinVersion is 10.0.26100.
>
> Optional generative AI: off by default. The user can connect a local model or their own API key to get an explanation of one item. It never selects or deletes files. Text that may leave the computer is shown first and sent only after the user clicks "Enviar".

## Se a Microsoft recusar

Dois pontos podem gerar perguntas:

- **O tipo do pacote.** Não encontrei regra que o proíba nem confirmação de que é aceito.
- **O aviso sobre respostas da IA.** A loja exige um meio de avisar o desenvolvedor sobre conteúdo impróprio. Hoje ele está na descrição e no contato de suporte, e não dentro do programa.

Guarde a mensagem e não mude o tipo do pacote para fazê-lo passar: os testes e o `tools/package-store.ps1` recusam outro tipo, porque a devolução de arquivos deixaria de funcionar. O `WithK.exe` do GitHub não depende da loja.
