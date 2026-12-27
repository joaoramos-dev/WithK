# Fase 16: Microsoft Store

Status: **Parte 1 concluída, e um dos dois tipos de pacote passou**. A Parte 2 aguarda aprovação. Os [resultados](#resultados-da-parte-1) estão no fim.

## Objetivo

Oferecer o WithK assinado e sem custo. A Microsoft assina os pacotes MSIX que publica na loja, e o cadastro individual não tem taxa. Regras lidas em 27/12/2026.

A assinatura vale só para a versão da loja. O `WithK.exe` do GitHub continua sem ela, e a SignPath segue como caminho para ele.

## O que pode impedir

Um programa MSIX não grava em `AppData` como os outros. Segundo a Microsoft, arquivos e pastas novos nas pastas `Local` e `Roaming` vão para uma área privada do programa. Só ele os vê ali, e o Windows os apaga ao desinstalar.

| Parte do WithK | O que pode acontecer |
|---|---|
| Devolver um arquivo da quarentena para `AppData` | O arquivo vai para a área privada. O programa dono não o encontra, e ele some ao desinstalar o WithK |
| Mover um arquivo de `AppData` para a quarentena | A documentação permite excluir. Mover entre pastas não está descrito |
| Registros e histórico em `%LOCALAPPDATA%\WithK` | São apagados ao desinstalar. A quarentena fica no disco com o próprio registro, e é preciso provar que ele basta para devolver tudo |
| Chave da IA no Gerenciador de Credenciais | Não está descrito |

O primeiro caso é o decisivo. O WithK promete que dá para desfazer, e a maior parte dos caches que ele recomenda fica em `AppData`.

A permissão que desliga esse desvio, `unvirtualizedResources`, é restrita, e a Microsoft a destina a certos jogos. O plano não conta com ela.

## Parte 1: provar que é seguro

Nada é publicado, nenhuma conta é criada, e o programa não muda.

1. Montar um pacote MSIX de teste com o WithK atual e um programa auxiliar, que usa o mesmo código de mover e devolver.
2. Instalar em uma máquina descartável do GitHub, com um certificado de teste criado e descartado ali.
3. Com arquivos artificiais, mover para a quarentena e devolver em `Local`, `Roaming`, `LocalLow`, Documentos e outra pasta do disco. Repetir com a pasta de origem existente e apagada.
4. Conferir cada resultado com **outro programa, fora do pacote**: caminho real, conteúdo, datas e permissões.
5. Desinstalar o pacote. Conferir que os arquivos devolvidos continuam no lugar e que o `WithK.exe` comum devolve o que ficou na quarentena.
6. Repetir com os dois tipos de pacote que a Microsoft documenta para programas de área de trabalho, `packagedClassicApp` e `win32App`, sem a permissão restrita.
7. Conferir a abertura, a janela única, a leitura dos programas instalados e a chave da IA.

### Critério

- **Segue** se todos os arquivos voltarem ao caminho real, visíveis para outros programas, e continuarem lá após desinstalar.
- **Para** se um único arquivo falhar. A Store sai da lista, o motivo fica registrado aqui, e a SignPath volta a ser o caminho gratuito.

Se a falha for só em `AppData`, existe a opção de a versão da loja não recomendar nada dessa pasta. Não a recomendo: a loja teria um WithK que encontra bem menos, com o mesmo nome.

## Parte 2: publicar

Só começa se a Parte 1 passar e você aprovar de novo.

**Você:**

1. Cria a conta em [storedeveloper.microsoft.com](https://storedeveloper.microsoft.com), como desenvolvedor individual. A Microsoft pede documento oficial e selfie.
2. Reserva o nome WithK, se estiver livre.
3. Envia o pacote e responde ao formulário. A decisão é da Microsoft e pode ser uma recusa.

**Eu:**

1. Gero o pacote MSIX junto com o `WithK.exe`, a partir do mesmo código, com as mesmas conferências e a prova da Parte 1.
2. Preparo descrição, imagens, política de privacidade e a justificativa da permissão `runFullTrust`, exigida de programas de área de trabalho.
3. Declaro o uso opcional de IA, como a loja pede para conteúdo gerado.
4. Atualizo README e guia, explicando a diferença entre as duas versões.

## Decisões (suas)

1. **Onde fazer a prova.**
   - **(Recomendado) Em uma máquina descartável do GitHub.** Não muda nada no seu computador. Usa um branch temporário e público, que apago ao terminar. É um Windows Server, então a Parte 2 ainda pediria uma conferência no Windows 11.
   - Neste computador. É o Windows de quem vai usar, mas exige ligar o modo desenvolvedor ou confiar em um certificado de teste. As duas opções reduzem uma proteção do Windows, e só você pode fazê-las.

## Riscos

| Risco | Mitigação |
|---|---|
| Arquivo devolvido ficar escondido ou sumir | É o que a Parte 1 testa, e uma falha encerra a fase |
| Windows 10 anterior à versão 1903 desviar também as exclusões | Exigir uma versão mais nova no pacote |
| A Microsoft recusar o programa | O `WithK.exe` do GitHub não depende da loja |
| Seu nome aparecer na loja | Conferir o nome público antes de enviar |
| Manter duas versões diferentes | Um só código e uma só geração |

## Fora desta fase

- Novas funções e tradução.
- Assinar o `WithK.exe` do GitHub.
- Qualquer mudança nas regras de recomendação ou de remoção.

## Fontes

- [Cadastro individual sem taxa](https://learn.microsoft.com/en-us/windows/apps/publish/whats-new-individual-developer)
- [Opções de assinatura](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- [Como programas empacotados funcionam no Windows](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-behind-the-scenes)
- [Exceções ao desvio de gravação](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization)
- [Antes de empacotar um programa](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-prepare)
- [Políticas da Microsoft Store](https://learn.microsoft.com/en-us/windows/apps/publish/store-policies)
- [Tipos de programas empacotados, blog da equipe do MSIX](https://devblogs.microsoft.com/insidemsix/types-of-packaged-applications)

## Resultados da Parte 1

Medidos em 27/12/2026, no Windows Server 2025 (10.0.26100) do GitHub, com o código de mover e devolver do WithK 1.5.0. Cada rodada usou 28 arquivos artificiais em 7 lugares: `Local`, `Local\Microsoft`, `Local\Temp`, `Roaming`, `LocalLow`, Documentos e uma pasta solta no disco. Um programa fora do pacote conferiu caminho, conteúdo, datas e permissões.

| Conferência | Sem pacote (controle) | `packagedClassicApp` | `win32App` |
|---|---|---|---|
| Mover para a quarentena | 28 de 28 | 8 de 28 confirmados | 28 de 28 |
| Devolver pelo próprio programa | 14 de 14 | 4 de 14 | 14 de 14 |
| Continuar no lugar depois de desinstalar | não se aplica | 4 de 14 | 14 de 14 |
| Devolver o resto com o `WithK.exe` comum | 14 de 14 | 14 de 14 | 14 de 14 |
| Arquivo novo em `AppData` vai para o lugar real | sim | **não** | sim |
| Abrir, manter uma janela e fechar | não se aplica | passou | passou |
| Ler os programas instalados e a chave da IA | passou | passou | passou |

O `win32App` cumpre o critério. A equipe do MSIX confirma o motivo: esse tipo não desvia gravações. Ele só pede `runFullTrust`, exigida de qualquer programa de área de trabalho, e o Windows 10 versão 2004 ou mais novo.

O `packagedClassicApp` está descartado. Nele, os arquivos de `AppData` chegaram à quarentena, mas o Windows informou outro caminho. O WithK trata isso como local inesperado e pararia no primeiro arquivo. Nenhum se perdeu: depois de desinstalar, o programa comum viu os 24 que restavam na quarentena e devolveu os 14 que faltava testar, mesmo sem os registros do pacote.

### Consequência para a Parte 2

A geração precisa recusar qualquer pacote que não seja `win32App` e repetir esta prova a cada versão. Trocar o tipo por engano quebraria a remoção.

### Não verificado

- Se a loja aceita um pacote `win32App`. Não encontrei regra que o proíba nem confirmação de que é aceito. Só o envio responde.
- Windows 10 e Windows 11 de uso comum. A máquina do GitHub é um servidor, com conta de administrador.
- Uma remoção completa pelas telas do WithK empacotado. A prova usou um programa auxiliar com os mesmos componentes.
- Unidades além de `C:`.
