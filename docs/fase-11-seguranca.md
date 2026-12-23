# WithK — Fase 11: revisão de segurança

Revisão feita em 22/12/2026, sobre todo o código de `src/`: chamadas nativas, pontos que movem ou excluem, leitura de arquivos que alguém pode alterar, mensagens e logs. Gravidade: **alta** (perda de arquivos ou acesso indevido), **média** (depende de outra condição), **baixa** (incômodo ou exposição pequena).

Nenhuma correção mudou o que pode ser movido ou excluído.

## Achados corrigidos

| # | Gravidade | Achado | Correção | Teste |
|---|---|---|---|---|
| 1 | Média | As regras de cache eram arquivos JSON ao lado do programa. Quem pudesse alterar essa pasta poderia ampliar o que o app considera cache. | As regras ficam dentro do próprio programa. Só os testes conseguem usar outra pasta. | `HardeningTests.Cache_rules_are_inside_the_program` |
| 2 | Média | As bibliotecas do Windows podiam ser procuradas primeiro na pasta do programa, onde uma DLL plantada seria usada. | Só a pasta do sistema é consultada. | `HardeningTests.Windows_libraries_come_only_from_system32` |
| 3 | Média | Se o registro de uma operação se perdesse e a recriação a partir do manifesto fosse interrompida no meio, os arquivos que faltavam apareciam como desconhecidos, sem opção de devolver. Eles continuavam na quarentena. | O registro recriado só passa a valer depois de completo. | `RareFailureTests`, `RandomSequenceTests` |
| 4 | Baixa | Um registro adulterado, com um caminho de quarentena inválido, impedia a tela de quarentena de abrir. Nenhum arquivo era tocado. | Entradas danificadas são ignoradas, e o arquivo delas aparece como desconhecido. | `HostileDataTests` |
| 5 | Baixa | Um resumo danificado, com números impossíveis, era aceito e mostrado. | O resumo é conferido ao abrir e descartado se não fizer sentido. | `HostileDataTests` |
| 6 | Baixa | O app aberto como administrador só registrava isso no log. | Um aviso na janela diz que não é necessário. | `ShellWindowTests.Opened_as_administrator_says_so` |
| 7 | Baixa | A mensagem de encerramento por erro mostrava o texto interno da falha. | Ela aponta para a pasta de logs, sem o texto interno. | Leitura do código |

## O que foi conferido e está correto

- **Mover e excluir.** Os arquivos do usuário só são movidos ou excluídos por um caminho no código, `FileHolder`, que age sobre o arquivo já aberto e conferido, e não sobre o nome dele. A lista de pontos permitidos é verificada por `ReadOnlyTests`: qualquer ponto novo faz o teste falhar.
- **As outras exclusões do programa** alcançam só arquivos do próprio WithK: logs com mais de 14 dias, o manifesto e a pasta já vazia de uma operação. A remoção da pasta não é recursiva.
- **Rede e outros programas.** O código compilado não usa nenhuma API de rede e não inicia outros programas. Mostrar um arquivo no Explorer usa a API do Windows, sem linha de comando. `HardeningTests` confere isso.
- **Privilégios.** O app é declarado para rodar sem elevação.
- **Pacotes.** Nenhum tem vulnerabilidade conhecida em 22/12/2026, incluindo os indiretos.

## O que permanece, e por quê

| Ponto | Gravidade | Por que foi aceito |
|---|---|---|
| Logs e registros podem conter caminhos de arquivos. | Baixa | Ficam só na pasta do usuário, que outras contas comuns não leem, e nada é enviado. Os registros precisam do caminho para devolver o arquivo. As mensagens escritas pelo WithK no log trazem só contagens; um caminho só aparece dentro do detalhe de uma falha. |
| Mensagens de falha nas telas incluem o texto do Windows. | Baixa | Aparecem só para quem está usando o app e ajudam a entender o que houve, como falta de permissão. |
| Um programa malicioso rodando na mesma conta pode alterar os registros. | Baixa | Ele já poderia alterar os próprios arquivos. O app confere os caminhos, o tamanho e o conteúdo antes de devolver ou excluir, então um registro adulterado não faz o WithK tocar em um arquivo fora da quarentena. |
| O executável ainda não é assinado. | Baixa | Decisão da Fase 12: a versão 1.0 é para uso próprio e pessoas próximas. O SHA-256 permite conferir o arquivo. |

## Linhas sem teste nas classes que movem ou excluem

Ver a seção de resultados em [`fase-11-plano.md`](fase-11-plano.md).
