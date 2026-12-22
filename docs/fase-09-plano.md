# WithK — Fase 09: Remoção segura e quarentena

Status: **implementado em 22/12/2026, só com a quarentena.** A [prova da Lixeira](#prova-da-lixeira) falhou, e a decisão 1 mudou com a sua aprovação. O texto abaixo é o plano original; onde a implementação difere, veja [O que mudou em relação ao plano](#o-que-mudou-em-relação-ao-plano).

## Objetivo

Mover os itens marcados para um lugar de onde possam voltar, só depois de validar cada arquivo de novo e de você confirmar um resumo. Corresponde à etapa 8 (Safe Cleanup) e à seção 6 da especificação.

É a primeira fase que altera seus arquivos. **Ela só move; não apaga nada.**

## O que você precisa saber antes

- **Mover não libera espaço.** A quarentena fica na mesma unidade, e a Lixeira também. O espaço só volta quando uma delas é esvaziada. Hoje sua unidade C: tem cerca de 6 GB livres, então isso pesa (decisão 3).
- **A análise não guarda dados suficientes para revalidar.** Cada item tem tamanho e uma data combinada (criação ou modificação, a mais recente). Para saber se um arquivo mudou, preciso guardar as duas datas separadas.
- **Pastas de cache são guardadas só como total.** Os arquivos dentro delas precisam ser listados e avaliados um a um na hora de mover.
- **A Lixeira do Windows trabalha por caminho.** Entre a validação e a ação, o arquivo poderia ser trocado. Além disso, um arquivo grande demais para a Lixeira, ou uma Lixeira desativada, leva o Windows a apagar de vez. O plano trata os dois casos.

## Como funciona

1. Você marca os itens e escolhe **Revisar**.
2. O WithK valida tudo de novo, sem mover nada.
3. O resumo mostra o que vai, para onde, o que ficou de fora e por quê.
4. Você confirma. Só essa lista exata é autorizada.
5. Cada arquivo é validado outra vez e movido, um a um.
6. O resultado mostra o que foi movido, o que falhou e a opção de desfazer.

## Passos

1. **Dados para revalidar** (`Application`, análise)
   - Guardar tamanho, criação e modificação de cada item marcável, e a identidade do arquivo no volume quando já conhecida.
   - Guardar no resultado os locais analisados e as pastas ignoradas: são o escopo autorizado.
2. **Validação** (`Application/Cleanup/RemovalPlanner`)
   - Captura de novo programas, processos, serviços e pastas sincronizadas, e aplica a mesma política de proteção a **cada arquivo**.
   - Recusa, com motivo, o arquivo que: mudou de tamanho ou data; sumiu; virou link ou só existe na nuvem; está fora do escopo; está aberto; ficou protegido; ou tem outros links que a análise não viu.
   - Cache de aplicação aberta: o item inteiro é recusado.
   - Pasta de cache ou temporária: lista os arquivos agora. Os protegidos, os novos e os alterados depois da análise ficam.
   - **Duplicados**: a cópia que fica é lida e comparada por SHA-256. Se ela sumiu ou mudou, nenhuma cópia do grupo sai.
   - Se a consulta falha, a resposta é não mover.
3. **Resumo e autorização** (`Domain/Cleanup`)
   - O plano validado é imutável. O executor só aceita um plano confirmado por você, que vale uma vez e expira em 10 minutos.
   - Nenhum serviço, regra ou futura IA consegue criar essa confirmação: um teste de arquitetura garante que só a tela a produz.
4. **Quarentena** (`Infrastructure/Cleanup/QuarantineStore`)
   - Local: `<unidade>\.withk\quarantine\<usuário>\<operação>\`, com acesso só para você, o sistema e administradores. Se a pasta já existir como link ou pertencer a outro usuário, a operação é recusada.
   - O arquivo é aberto sem seguir links e sem permitir que outro programa escreva nele. Identidade, caminho final, tamanho e datas são conferidos **pelo próprio arquivo aberto**, o SHA-256 é calculado e o arquivo é renomeado por essa mesma abertura. Trocar o caminho no meio não tem efeito.
   - Nunca substitui um arquivo existente e nunca copia entre unidades.
   - Um manifesto guarda origem, SHA-256, tamanho, datas, item e operação.
   - Só unidades fixas em NTFS ou ReFS. Rede e removíveis são recusadas.
5. **Lixeira — descartada depois da prova** (`Infrastructure/Cleanup/RecycleBin`, via `IFileOperation`)
   - Um arquivo por vez, com a mesma validação e o arquivo mantido aberto durante a operação.
   - Antes de cada exclusão, o Windows informa se o item irá mesmo para a Lixeira. Se não for, a operação é cancelada. Capacidade e Lixeira desativada também são verificadas antes.
   - Depois, confere se foi o arquivo validado que chegou à Lixeira. Se não foi, para tudo e avisa.
   - **Primeiro passo da implementação**: provar isso com arquivos fictícios. Se alguma garantia não se confirmar, tudo vai para a quarentena, e eu aviso você antes de continuar.
6. **Registro e interrupções** (`Infrastructure/Cleanup/OperationJournal`)
   - Grava a intenção antes de cada arquivo e o resultado depois, em `%LOCALAPPDATA%\WithK\data\operations`, com gravação forçada no disco. Se a intenção não puder ser gravada, o arquivo não é movido.
   - Ao abrir, o WithK confere as intenções sem resultado (origem e destino) e informa o que ficou incompleto. Não move nada sozinho.
   - O banco SQLite continua na Fase 10, que lê esses registros.
7. **Falhas e cancelamento**
   - Uma falha em um arquivo não impede os outros, exceto falha de registro, falta de espaço ou quebra de garantia, que param tudo.
   - Cancelar para entre dois arquivos. O que já foi movido continua registrado e pode ser desfeito.
   - Só uma operação por vez, mesmo com duas janelas do WithK abertas, e nunca junto com uma análise.
8. **Desfazer** (decisão 2): devolve os arquivos da quarentena ao local de origem, recriando pastas se preciso. Se já existe um arquivo com o mesmo nome, não substitui: informa e mantém na quarentena. Para a Lixeira, o próprio Windows restaura.
9. **Telas**
   - Barra de marcados: botão **"Revisar…"**, no lugar do aviso de que nada é removido.
   - Revisão: itens agrupados por destino, tamanho, recusados com motivo e aviso claro de que o espaço só volta ao esvaziar.
   - Itens de confiança baixa em bloco próprio, com uma confirmação separada.
   - O botão final diz o que faz, por exemplo "Mover 5 itens para a quarentena". O foco inicial fica em "Voltar", e `Enter` não confirma.
   - Progresso com arquivos concluídos e total, que aqui são conhecidos, e cancelar sempre disponível.
   - Resultado: movidos, falhas com motivo e em linguagem simples, desfazer. Os itens movidos saem da lista.

## Arquivos

Criados:
- `src/WithK.Domain/Cleanup/{RemovalPlan,RemovalRefusal,Approval,OperationResult}.cs`
- `src/WithK.Application/Cleanup/{RemovalPlanner,RemovalExecutor,OperationReconciler}.cs`
- `src/WithK.Application/Abstractions/{IQuarantineStore,IRecycleBin,IOperationJournal,IRemovalFileGuard}.cs`
- `src/WithK.Infrastructure/Cleanup/{QuarantineStore,RecycleBin,OperationJournal,RemovalFileGuard}.cs`
- `src/WithK.App/ViewModels/RemovalViewModel.cs`, `src/WithK.App/Views/RemovalPage.xaml(.cs)`
- Testes correspondentes em `Domain`, `Application`, `Infrastructure` e `App`

Modificados:
- `ItemFacts`, `ClassifiedItem`, `ClassificationStage`, `CacheMeasureStage`, `AnalysisReport` e `AnalysisRunner` (passo 1)
- `NativeFile` (abertura para mover e renomear pelo arquivo aberto)
- `ResultsPage`, `SelectionViewModel`, `AnalysisSession`, `ShellViewModel`, `CompositionRoot`, `App.xaml.cs`
- `ReadOnlyTests`: a lista de exceções ganha só as classes da quarentena e da Lixeira. README.

Nenhum pacote novo.

## Critérios de aceitação

- **Nada se move sem confirmação**: abrir, analisar, marcar e revisar deixam a pasta de testes idêntica.
- **Nada é apagado**: em todo teste, inclusive nos de falha, cada arquivo está na origem ou no destino, com o mesmo SHA-256. Nenhum código da fase chama uma API de exclusão definitiva.
- **Cada motivo de recusa tem teste**: alterado, sumido, link, nuvem, fora do escopo, em uso, protegido, aplicação aberta, outros links.
- **Troca no meio**: testes trocam o arquivo e a pasta de cima entre a validação e o movimento. O arquivo errado nunca é movido.
- **Duplicados**: apagar ou alterar a cópia que fica, em qualquer momento antes do movimento, mantém todas as outras.
- **Protegidos dentro de um cache** ficam onde estão.
- **Interrupção em cada etapa** (antes da intenção, depois dela, depois de mover, antes do resultado): ao reabrir, o estado informado é o real.
- **Falhas parciais**: sem permissão, arquivo bloqueado, nome já existente, caminho longo e registro sem espaço.
- **Desfazer** devolve conteúdo, datas e local idênticos e nunca substitui um arquivo.
- **Lixeira (descartada)**: teste com arquivo fictício próprio, fora da execução padrão porque usa a Lixeira real. Limpa só o que criou. Arquivo grande demais ou Lixeira desativada: recusado, nunca apagado.
- **Autorização**: plano alterado, expirado ou já usado é recusado.
- **Interface**: foco inicial em "Voltar", `Enter` não confirma, leitor de tela anuncia progresso e resultado, resposta dentro do limite atual.
- **Verificação real**: a revisão roda nesta máquina **sem confirmar**, com contagens de aceitos e recusados. **Eu não movo nenhum arquivo seu**: a primeira remoção real é sua.
- Build sem avisos e todos os testes verdes em 3 execuções.

## Prova da Lixeira

Feita em 22/12/2026, só com arquivos fictícios, na unidade E:, cuja Lixeira tem limite de 49.741 MB.

| Situação | O que o Windows avisou antes | O que aconteceu |
|---|---|---|
| Arquivo comum, com acentos ou somente leitura | Vai para a Lixeira | Foi para a Lixeira |
| 40 GB | Vai para a Lixeira | Foi para a Lixeira |
| **60 GB e 100 GB** | **Vai para a Lixeira** | **Apagado de vez** |
| Caminho de 349 caracteres | Não vai para a Lixeira | Operação cancelada, arquivo intacto |
| Arquivo trocado no meio | Vai para a Lixeira | O arquivo trocado foi reciclado; a conferência posterior percebeu |

O aviso do Windows antes de cada exclusão, em que o plano se apoiava, **não é confiável** para arquivos maiores que a Lixeira. A conferência posterior percebe a perda, mas tarde demais. Também não foi testado o que o Windows faz com itens antigos quando a Lixeira enche.

**Decisão tomada:** só quarentena. A especificação pede a Lixeira "quando aplicável", e aqui ela não atende à regra de nunca excluir de vez por padrão.

## Decisões (suas)

1. **Para onde vão os itens.**
   - **(Recomendado) Os dois**: arquivos avulsos vão para a Lixeira, que você já conhece; pastas de cache e temporárias vão para a quarentena, porque são milhares de arquivos avaliados um a um. Segue a especificação. Custo: dois lugares para esvaziar.
   - Só quarentena. Garantia mais forte e um lugar só, mas se afasta da especificação, que pede a Lixeira quando aplicável.
2. **Desfazer.**
   - **(Recomendado) Já nesta fase**, na tela de resultado. Assim nada vai para a quarentena sem um caminho de volta. A Fase 10 acrescenta o histórico e a restauração a qualquer momento.
   - Só na Fase 10. Fase menor, mas até lá a volta seria manual.
3. **Esvaziar a quarentena**, que é exclusão definitiva e o que libera o espaço.
   - **(Recomendado) Na Fase 10**, junto com o histórico e a restauração completa. Custo: até lá, mover caches não libera espaço em C:.
   - Já nesta fase, com confirmação própria. Libera espaço antes, mas traz a exclusão definitiva para a mesma fase que estreia a movimentação.

## Riscos

| Risco | Mitigação |
|---|---|
| Mover o arquivo errado | Validação pelo arquivo aberto, não pelo caminho; testes de troca no meio |
| Windows apagar em vez de reciclar | Conferência antes de cada item; na dúvida, recusa |
| Perder a última cópia de um duplicado | A cópia que fica é conferida por SHA-256 no momento da operação |
| Aplicação falhar sem o cache | Aplicação aberta bloqueia o item; protegidos ficam; desfazer |
| Queda de energia no meio | Intenção gravada antes; conferência ao abrir |
| Você esperar espaço livre imediato | Aviso na revisão e no resultado |
| Outro usuário ler a quarentena | Pasta com acesso restrito; os arquivos mantêm as permissões que tinham |
| Cálculo de SHA-256 demorado em caches grandes | Progresso e cancelamento; tempo medido e informado |
| Pastas vazias ficarem para trás | Aceito: nenhuma pasta é removida nesta fase |
| Fase grande | Ordem: prova da Lixeira, validação, quarentena, registro, desfazer, telas, com testes a cada parte |

## Fora desta fase

Histórico navegável, restauração posterior e SQLite (Fase 10); remover pastas vazias; unidades de rede e removíveis; elevação de privilégio; qualquer limpeza agendada ou automática.

## O que mudou em relação ao plano

- **Sem Lixeira.** `IRecycleBin` e `RecycleBin` não existem. Tudo vai para a quarentena.
- **Nomes dos arquivos.** `IRemovalFileGuard` virou `IFileHolder`/`FileHolder`, `Approval` virou `RemovalApproval`, `OperationResult` virou `OperationRecord`. `OperationReconciler` e o desfazer ficaram juntos em `OperationRecovery`. As condições comuns à revisão e à execução ficam em `RemovalCheck`.
- **Histórico ganhou um caminho de volta.** A página mostra a última operação que pode ser desfeita. Sem isso, fechar o WithK deixaria os arquivos sem volta pela interface até a Fase 10.
- **A quarentena não entra na análise.** Isso não estava no plano (veja as falhas corrigidas).
- **Itens movidos só em parte também saem da lista**, porque os números deles já não valem. Uma nova análise mostra o que ficou.

## Resultados

482 testes aprovados em cada uma de 3 execuções completas (2 ignorados por padrão, como antes). Build sem avisos.

### Revisão real, sem confirmar

Pasta de usuário desta máquina. O programa usado só analisa e revisa: ele nem cria o executor. **Nenhum arquivo foi movido.** Depois da revisão, não existia pasta de quarentena em nenhuma unidade nem registro de operação.

| Marcados | Revisão | Sairiam | Recusados |
|---|---|---|---|
| Grupos seguros: 5 caches | 7,9 s | 5 itens, 352 arquivos, 1,7 GB | 0 |
| Os 60 maiores de cada confiança (100 ao todo) | 9,0 s | 93 itens, 440 arquivos, 2,6 GB | 7, porque a aplicação dona estava aberta |
| 150 duplicados | 1,3 s | 150 arquivos, 925 MB | 0 |

- 238 arquivos avulsos foram comparados antes e depois da revisão: tamanho, datas e atributos iguais.
- A análise levou 12 min 34 s, contra 3 min 42 s na Fase 08. A máquina estava ocupada por outros programas e pelos testes desta fase, então a medição **não serve para comparar** velocidade.
- Mover não foi medido com arquivos reais. Com 2.000 arquivos fictícios pequenos: revisão em 1,5 s e movimento em 9,3 s, cerca de 5 ms por arquivo, por causa da gravação forçada no disco. Arquivos grandes dependem da leitura completa para o SHA-256.

### Imagens

Dados fictícios, em [`fase-09/`](fase-09/): [marcados](fase-09/11-marcados.png), [revisão](fase-09/13-revisao.png), [revisão em janela estreita](fase-09/14-revisao-estreita.png), [movendo](fase-09/15-movendo.png), [resultado](fase-09/16-resultado.png), [histórico](fase-09/17-historico-com-operacao.png) e [operação desfeita](fase-09/18-desfeita.png).

### Falhas encontradas e corrigidas

- **A quarentena podia ser analisada.** Ao analisar uma unidade inteira, os arquivos já movidos apareceriam de novo, e a cópia guardada contaria como "a que fica" de um duplicado. A última cópia de verdade poderia sair. Agora a análise não entra na quarentena, a política protege o que está lá, e a revisão não aceita uma cópia de lá.
- **Pasta de quarentena que não pode ser criada** interrompia a operação inteira. Agora o arquivo é recusado com o motivo e os outros seguem.
- **Barra de marcados alta demais** em janela estreita, escondendo a lista. O texto foi encurtado, e "Desmarcar tudo" virou "Desmarcar".
- **Resultado parcial aparecia como "Operação concluída".** Agora diz "Operação concluída em parte".

### Testes sensíveis à velocidade

- O teste de resposta da interface durante a análise falhou uma vez no limite de relógio, com as outras partes da bateria e um jogo ocupando o processador. O trabalho da própria interface ficou abaixo de 100 ms. O teste **não foi alterado**: passou a rodar sozinho, depois dos outros.
- O teste de marcação com 50 mil itens também falhou uma vez, com a bateria em paralelo. Ele passou a usar a melhor de três medições, com o mesmo limite de 100 ms.
- Um teste do desfazer falhou em uma rodada porque a análise recusou o arquivo recém-criado. Por eliminação, a causa foi outro programa, provavelmente o antivírus, com o arquivo aberto por um instante; a abertura não foi flagrada ao repetir o teste. Recusar é o comportamento seguro, e o WithK não mudou. O ambiente de teste agora espera até 2 segundos, e a mensagem de erro mostra o motivo.
- As 3 execuções finais foram feitas depois desses ajustes.

### Limitações

- **Mover não libera espaço.** Isso só virá com o esvaziamento da quarentena, na Fase 10.
- Pela interface, só a operação mais recente que ainda pode ser desfeita está acessível. As anteriores continuam guardadas e registradas; a lista completa vem na Fase 10.
- Desfazer devolve a operação inteira, não um arquivo escolhido.
- A quarentena não muda as permissões de cada arquivo, só as da pasta. Administradores conseguem ler o conteúdo.
- Pastas vazias ficam no lugar.
- Queda de energia foi simulada interrompendo o código em cada etapa, não desligando a máquina.
