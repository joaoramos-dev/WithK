# WithK — Fase 13: IA opcional para explicar itens

Status: **aprovado em 23/12/2026**, com as quatro opções recomendadas. Implementado em 23/12/2026.

## Objetivo

Um botão "Perguntar à IA" nos detalhes de um item. A IA diz o que o arquivo ou a pasta provavelmente é, de qual programa e o que conferir antes de decidir. Ajuda mais nos itens em "Melhor manter", que as regras do WithK não reconhecem.

A IA não valida, não marca, não libera e não exclui nada. A resposta é só texto: recomendação, confiança, riscos, grupos seguros e seleção ficam iguais, qualquer que seja ela.

## O que você precisa saber antes

- **O WithK deixa de ser um programa sem rede.** Hoje um teste garante que nenhuma parte dele usa a internet. Esse código passa a existir em uma parte isolada, desligada por padrão. As outras continuam proibidas pelo mesmo teste.
- **O Ollama já está instalado e ativo nesta máquina, mas sem nenhum modelo.** Para usar a opção local, você teria que baixar um, com alguns GB. A placa é uma RX 6600, e a memória livre costuma ficar entre 1 e 2,5 GB, então só modelos pequenos são realistas. Eles erram mais.
- **"Local" pode não ser local.** O Ollama também oferece modelos que rodam na nuvem, pelo mesmo endereço da máquina. O WithK precisa tratá-los como nuvem.
- **A IA pode errar com convicção.** Ela recebe só os dados que a tela já mostra. O texto aparece como opinião da IA, separado da recomendação.

### Assinaturas

| Serviço | Situação |
|---|---|
| Claude (Free, Pro, Max, Ultra) | A Anthropic não permite que outros programas ofereçam o login do Claude.ai nem usem o plano em nome do usuário. O caminho indicado é a API key ([regras](https://code.claude.com/docs/en/legal-and-compliance)). |
| ChatGPT | Existe um caminho oficial, o "Sign in with ChatGPT", que usa o limite do plano ([termos](https://openai.com/policies/sign-in-with-chatgpt-terms/), [documentação](https://developers.openai.com/siwc/token-sharing-open-source/sign-in)). A documentação é voltada a projetos de código aberto, e o WithK ainda não tem licença. As fontes divergem sobre quem já pode usar. |

## Como funciona

1. Em uma tela de configuração, você liga a IA, escolhe o serviço e o modelo e, se for o caso, informa a chave. "Testar" envia uma frase fixa, sem dados seus.
2. Nos detalhes de um item, você clica em "Perguntar à IA".
3. **Se o serviço é na nuvem**, aparece o texto exato que será enviado, com o destino. Nada sai antes de você clicar em "Enviar". Isso vale para cada item.
4. A resposta aparece em um bloco "Opinião da IA", com o serviço e o modelo usados. Dá para cancelar durante a espera.

O que é enviado: caminho com o nome do usuário e o do computador trocados, tipo, tamanho, datas, categoria, evidências e riscos. **Nunca** o conteúdo de um arquivo, a lista completa de itens ou o histórico. O nome de um arquivo pode revelar algo pessoal, e por isso o texto é mostrado antes.

## Passos

1. **Provas**, antes das telas
   - Reconhecer com segurança se um modelo do Ollama roda na nuvem. Se não der para confirmar, o WithK o trata como nuvem.
   - Efeito do pacote oficial `Anthropic` no `WithK.exe`: tamanho, abertura e dependências. Se for ruim, eu trago a alternativa para você decidir.
2. **Pergunta e resposta** (`Domain` e `Application`)
   - Montagem do texto com só os campos permitidos, em um único lugar, com a troca dos nomes.
   - Resposta com formato fixo: o que é, programa provável, o que conferir e o grau de certeza. Fora do formato, a resposta é descartada com um aviso.
   - A porta recebe o texto pronto e devolve texto. Ela não conhece a seleção, a quarentena nem a remoção.
3. **Serviços** (projeto novo `WithK.Assistant`, o único que usa a rede)
   - Local: Ollama e LM Studio, pelo endereço compatível com a OpenAI que os dois oferecem. Só `127.0.0.1` e `::1`.
   - Claude: API key, pelo pacote oficial.
   - Outros com API key: endereço `https` compatível com a OpenAI, informado por você.
   - Sem redirecionamento para outro endereço, com tempo limite, tamanho máximo de resposta e uma pergunta por vez.
4. **Chave**: guardada no Gerenciador de Credenciais do Windows. Não vai para o registro de eventos, para mensagens de erro nem para arquivos do WithK. "Remover chave" a apaga.
5. **Telas**: configuração, prévia do envio e bloco da resposta, com teclado, leitor de tela e janela estreita. O texto da IA é mostrado puro, sem links clicáveis.
6. **Textos**: o README e o guia de uso passam a dizer que o WithK só usa a rede se a IA for ligada, para onde envia e o quê.

As respostas ficam só na memória e somem ao fechar o programa.

## Arquivos

Criados:
- `src/WithK.Assistant/` (serviços e chave) e `tests/WithK.Assistant.Tests/`
- `src/WithK.Application/Assistant/` (`IExplanationProvider`, reservada desde a Fase 01, e a montagem da pergunta)
- `src/WithK.App/ViewModels/AssistantViewModel.cs` e a tela de configuração

Modificados:
- `ResultsPage`, `ResultsViewModel`, `ShellViewModel`, `CompositionRoot`
- `HardeningTests` e `LayerDependencyTests`: a rede é liberada só em `WithK.Assistant`
- `release.ps1` (confere as partes do programa), `THIRD-PARTY-NOTICES.txt`, `README.md`, `docs/uso.md`

`RemovalExecutor`, `QuarantinePurger`, `OperationRecovery` e as regras de proteção não mudam.

## Critérios de aceitação

- **Desligada, nenhuma conexão é aberta**, em nenhuma tela. Ligada, só depois de um clique.
- **Nada muda com a resposta.** Um teste compara ação, confiança, riscos, grupos e seleção antes e depois, inclusive com respostas como "pode apagar tudo".
- **Isolamento**: um teste de arquitetura garante que `WithK.Assistant` não acessa seleção, aprovação, quarentena nem remoção, e que só ele usa a rede.
- **O que sai é o que foi mostrado**: o corpo enviado, capturado por um servidor falso, tem os mesmos dados da prévia, sem o nome do usuário nem o do computador.
- **Instruções no nome de um arquivo** não mudam nada além do texto da resposta.
- **Chave**: não aparece em registros, erros nem arquivos, com busca automática. Redirecionamento não a leva a outro endereço.
- **Falhas**: sem internet, chave inválida, sem crédito, limite atingido, recusa do modelo, resposta cortada ou fora do formato, serviço local desligado. Cada uma com mensagem própria, e o resto do WithK continua funcionando.
- **Testes sem serviço real**: servidor falso na própria máquina, sem chave e sem custo.
- Análise com a mesma duração, build sem avisos e todos os testes verdes.

A qualidade das respostas não é garantida por esses testes. Para medi-la, eu usaria cerca de 20 itens fictícios em um modelo local ou, com a sua chave e a sua autorização, em um serviço pago.

## Decisões (suas)

1. **Serviços da primeira versão.**
   - **(Recomendado) Local, Claude por API key e outros compatíveis por API key.**
   - Só local. Nada sai da máquina, e a fase fica menor, mas aqui as respostas dependem de um modelo pequeno.
2. **Assinatura.**
   - **(Recomendado) Deixar para depois.** A do Claude não é permitida neste formato. A do ChatGPT exige esclarecer quem pode usar e provavelmente escolher uma licença para o WithK.
   - Incluir a do ChatGPT já nesta fase, se a prova inicial confirmar que o WithK pode usá-la.
3. **Quanto do caminho vai para a nuvem.**
   - **(Recomendado) O caminho inteiro, com os nomes do usuário e do computador trocados.** É o que mais ajuda a reconhecer o programa.
   - Só as duas últimas pastas e o nome. Expõe menos, e a resposta tende a ser mais vaga.
4. **Quantos itens por vez.**
   - **(Recomendado) Um por vez**, com a prévia de cada um.
   - Vários marcados de uma vez. Mais rápido, porém a prévia fica longa e fácil de aprovar sem ler.

**Custo na API do Claude**, por estimativa de cerca de 1.500 tokens de entrada e 600 de saída por pergunta: US$ 0,02 no Claude Opus 5.6 e menos de US$ 0,001 no Claude Haiku 5.5. A cobrança é na sua conta, e o modelo é escolha sua. O Opus 5.6 exige retenção de dados por 30 dias na Anthropic.

## Riscos

| Risco | Mitigação |
|---|---|
| Confiar na IA e apagar algo importante | Bloco separado, rótulo de opinião, nenhuma mudança na recomendação; quarentena e confirmações iguais |
| Expor nomes pessoais | Troca de nomes, prévia por item e IA desligada por padrão |
| Modelo "local" que envia para a nuvem | Prova no passo 1; na dúvida, tratado como nuvem |
| Outro programa responder no endereço local | O WithK não consegue provar quem responde; mostra o endereço e envia só os campos permitidos |
| Vazar a chave | Gerenciador de Credenciais, só `https`, sem redirecionamento |
| Regras e APIs mudarem | Serviços isolados em um projeto; conferência antes de cada versão |

## Fora desta fase

IA que marca, libera ou exclui; perguntas automáticas ou em segundo plano; conversa livre; envio de conteúdo de arquivos; baixar ou instalar modelos; executar outros programas, como Claude Code ou Codex; guardar respostas.

## Resultados

Medidos em 23/12/2026.

| Critério | Resultado |
|---|---|
| Desligada, nenhuma conexão | Cumprido: nenhuma chamada em nenhum item, e o serviço recusa antes de abrir conexão |
| Nada muda com a resposta | Cumprido: recomendação, confiança, riscos, grupos e seleção iguais, inclusive com "Pode apagar tudo" |
| Isolamento | Cumprido: `WithK.Assistant` só conhece o contrato da IA, não usa arquivos, e é a única parte com rede |
| O que sai é o que foi mostrado | Cumprido no Claude e no formato da OpenAI, com o corpo capturado por um servidor falso |
| Chave | Só no Gerenciador de Credenciais. Não aparece nos erros nem no arquivo de configuração, e um redirecionamento não é seguido |
| Falhas | 17 motivos, cada um com o próprio texto |
| Modelo do Ollama na nuvem | Reconhecido pelo que o Ollama informa (`remote_host`, `remote_model`) e pelo tamanho em disco. Na dúvida, vale como nuvem |
| Testes | 829 aprovados, 4 ignorados por padrão, nenhum aviso. Uma falha no caminho, uma caixa sem nome para leitores de tela, foi corrigida |
| Duração da análise | O código da análise não mudou, e os testes de tempo passaram |
| Pacotes com falha de segurança conhecida | Nenhum |
| Tamanho do `WithK.exe` | 71,8 MB, contra 65,4 MB na 1.3.0 |

### Desvios e observações

- Com o pacote da Anthropic pré-compilado, o programa chegaria a 111 MB. Ele agora entra sem essa etapa e é compilado na primeira pergunta.
- O LM Studio não informa onde o modelo roda. Por isso, a prévia aparece sempre.
- O pacote da Anthropic lê endereço, chave e telemetria de variáveis de ambiente. O WithK define os três por conta própria, e um teste confere endereço e chave.
- Uma pergunta ao Claude nunca é repetida sozinha. Nos outros serviços da nuvem, se o formato da resposta for recusado, o mesmo texto vai mais uma vez, sem essa exigência.

### Não verificado

- Nenhum serviço ou modelo real foi usado: o Ollama desta máquina não tem modelos, e não há chave. A qualidade das respostas não foi medida.
- O tempo de abertura do `WithK.exe` novo, porque havia um WithK aberto na máquina. O `release.ps1` o mede ao gerar a versão.
