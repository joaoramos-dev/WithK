# WithK — Fase 10: Histórico, restauração e esvaziamento da quarentena

Status: **aprovado em 22/12/2026**, com as duas opções recomendadas.

## Objetivo

Mostrar tudo o que já foi movido, devolver só o que você escolher, a qualquer momento, e excluir de vez o que você não quer mais. Só a exclusão libera espaço.

É a primeira fase que **apaga arquivos seus**. Ela só apaga o que já está na quarentena, foi escolhido por você e confirmado em uma tela própria.

## O que você precisa saber antes

- **Excluir da quarentena não tem volta.** Não passa pela Lixeira, que falhou no teste da Fase 09.
- **Nada é apagado por tempo.** A especificação proíbe limpeza silenciosa. O WithK mostra há quantos dias cada item está guardado, e a decisão é sempre sua.
- **Falta um dado para os duplicados.** Hoje o registro não diz qual cópia ficou. Se você apagar essa cópia depois, a da quarentena passa a ser a última. A partir desta fase o registro guarda isso. Nas operações feitas antes, o WithK avisa que não consegue conferir.
- **O registro pode se perder** (por exemplo, se `%LOCALAPPDATA%\WithK` for apagada). A quarentena tem um manifesto próprio, mas hoje nada o lê. Esta fase passa a usá-lo.

## Como funciona

1. O **Histórico** tem duas partes: **Na quarentena**, com os itens guardados, e **Operações**, com tudo o que foi feito.
2. Em **Na quarentena**, você marca itens de qualquer operação. Nada vem marcado.
3. **Devolver** leva os itens ao local de origem.
4. **Excluir de vez…** abre uma revisão com a lista, o espaço e os avisos. O botão final diz o que faz, por exemplo "Excluir 5 itens para sempre".
5. O resultado mostra o que foi feito, o que falhou e quanto espaço livre a unidade ganhou.

A escolha é por item, como na lista de resultados. Um cache com milhares de arquivos é um item só, e os arquivos dele podem ser vistos.

## Passos

1. **Prova da exclusão**, só com arquivos fictícios, antes de qualquer outra coisa
   - Apagar pelo arquivo já aberto e conferido (`FileDispositionInfoEx`), não pelo caminho. Trocar o arquivo no meio não pode ter efeito.
   - Casos: somente leitura, caminho longo, aberto em outro programa, trocado por link, com outro hardlink.
   - Se uma garantia não se confirmar, eu paro e aviso você.
2. **Registro** (`Domain/Cleanup`, `RemovalExecutor`)
   - Novos estados: *excluindo* e *excluído*, com a intenção gravada antes e o resultado depois.
   - Cada arquivo de um duplicado guarda o caminho e a identidade das cópias que ficaram.
   - Os registros da Fase 09 continuam legíveis.
3. **Conteúdo da quarentena** (`Application/Cleanup/QuarantineCatalog`)
   - Junta todas as operações e confere no disco o que existe de fato.
   - Operação sem registro: lida do manifesto. O caminho de origem é validado de novo, e a devolução para áreas protegidas é recusada.
   - Arquivo na quarentena sem registro nem manifesto: aparece no total, mas não pode ser devolvido nem excluído pelo WithK.
4. **Devolver itens escolhidos** (`OperationRecovery`)
   - Mesmas garantias da Fase 09: confere o SHA-256 e nunca substitui um arquivo.
   - Se já existe um arquivo com o mesmo nome, o item continua guardado. A tela oferece devolver com outro nome, por exemplo "Relatório (restaurado).pdf".
5. **Excluir de vez** (`Application/Cleanup/QuarantinePurger`)
   - Exige uma confirmação própria, com as regras da Fase 09: vale uma vez, só para aquela lista, e expira em 10 minutos. Só a tela de revisão pode criá-la.
   - Cada arquivo é conferido de novo: está na quarentena deste usuário, consta no registro, não é link e tem o mesmo tamanho e as mesmas datas. Se algo difere, ele fica.
   - **Última cópia**: em um duplicado, a cópia que ficou é lida e comparada por SHA-256. Se sumiu ou mudou, o item vai para um bloco separado, com outra confirmação.
   - Um arquivo por vez, sem exclusão recursiva. Depois, só o manifesto e a pasta vazia da operação são removidos, ambos criados pelo WithK. O registro permanece no histórico.
   - Cancelar para entre dois arquivos. O que já foi excluído não volta, e a tela diz isso.
6. **Interrupções**: ao abrir, uma exclusão sem resultado é conferida no disco. Se o arquivo ainda está lá, continua guardado; se não está, foi excluído. O WithK não retoma a exclusão sozinho.
7. **Telas**
   - Histórico: quarentena com total por unidade, busca, tamanho, origem e dias guardados; operações com data, situação e detalhes por arquivo.
   - Revisão da exclusão: foco inicial em "Voltar", `Enter` não confirma, e uma caixa "Entendo que não dá para desfazer" libera o botão.
   - Visão geral: uma linha com o espaço ocupado pela quarentena, que leva ao Histórico.
   - Textos da Fase 09 que dizem "ainda não existe nesta versão" são atualizados.

## Arquivos

Criados:
- `src/WithK.Domain/Cleanup/{QuarantinedItem,PurgePlan,PurgeApproval}.cs`
- `src/WithK.Application/Cleanup/{QuarantineCatalog,QuarantinePurger}.cs`
- `src/WithK.App/ViewModels/{QuarantineViewModel,PurgeViewModel}.cs`, `src/WithK.App/Views/PurgePage.xaml(.cs)`
- Testes correspondentes em `Domain`, `Application`, `Infrastructure` e `App`

Modificados:
- `OperationRecord`, `RemovalExecutor`, `OperationRecovery`
- `IQuarantineStore`/`QuarantineStore` (listar, ler manifesto, remover pasta vazia), `IFileHolder`/`FileHolder` (excluir pelo arquivo aberto), `NativeFile`, `OperationJournal`
- `HistoryViewModel`, `HistoryPage`, `DashboardViewModel`, `DashboardPage`, `RemovalPage`, `ShellViewModel`, `CompositionRoot`, `App.xaml.cs`
- `ReadOnlyTests`: a lista de exceções ganha só as classes da quarentena que apagam. README.

## Critérios de aceitação

- **Nada fora da quarentena é apagado.** Um teste tenta excluir arquivos comuns, links, junções e a quarentena de outro usuário: todos ficam intactos.
- **Só a confirmação na tela exclui**, garantido por teste de arquitetura. Confirmação expirada, já usada ou de outra lista é recusada.
- **Troca no meio**: trocar o arquivo ou a pasta entre a conferência e a exclusão nunca apaga o arquivo errado.
- **Última cópia**: se a cópia que ficou sumiu ou mudou, a exclusão exige a confirmação separada.
- **Devolver** alguns itens não afeta os outros da mesma operação, e conteúdo, datas e local voltam idênticos.
- **Interrupção em cada etapa** da exclusão: ao reabrir, o estado informado é o real.
- **Falhas parciais**: arquivo aberto, sem permissão, unidade desconectada, registro sem espaço.
- **Sem o registro**, a quarentena é listada e devolvida a partir do manifesto.
- **Registros da Fase 09** são lidos e podem ser devolvidos.
- **Volume**: 50 operações com 100 mil arquivos abrem em até 2 segundos, sem travar a interface.
- **Interface**: foco seguro, teclado, leitor de tela e janela estreita, com revisão por imagem.
- **Eu não movo, devolvo nem excluo nenhum arquivo seu.** A verificação nesta máquina só lista a quarentena.
- Build sem avisos e todos os testes verdes em 3 execuções.

## Decisões (suas)

1. **Onde guardar o histórico.** Na Fase 01 você aprovou SQLite. Depois da Fase 09, recomendo mudar.
   - **(Recomendado) Continuar com os registros atuais**, um arquivo por operação. Eles já resistem a interrupções, e devem bastar para o volume esperado, o que o critério de volume verifica. Nenhum pacote novo e uma só fonte da verdade.
   - SQLite, como aprovado. Facilita buscas em históricos muito grandes, mas acrescenta uma biblioteca nativa e uma segunda cópia dos dados, que pode divergir dos registros. Se o critério de volume falhar, eu volto a esta opção com você.
2. **Quando permitir a exclusão definitiva.**
   - **(Recomendado) A qualquer momento**, com aviso quando o item foi guardado há menos de 7 dias. Sua unidade C: tem pouco espaço livre (4,3 GB na última medição), e um prazo obrigatório atrasaria o ganho.
   - Só depois de 7 dias na quarentena. Protege contra decisões apressadas, mas impede liberar espaço com urgência.

## Riscos

| Risco | Mitigação |
|---|---|
| Apagar o arquivo errado | Exclusão pelo arquivo aberto e conferido, só dentro da quarentena; testes de troca |
| Apagar a última cópia de um duplicado | Conferência por SHA-256 e confirmação separada; aviso nas operações antigas |
| Exclusão por engano | Nada pré-marcado, tela própria, caixa de ciência e foco em "Voltar" |
| Manifesto adulterado levar um arquivo a um local indevido | Origem validada de novo, área protegida recusada, nunca substitui |
| Espaço não aumentar, por outro hardlink ou cópia de sombra | O resultado compara o espaço livre antes e depois e explica a diferença |
| Unidade desconectada parecer arquivo perdido | Situação "não foi possível conferir"; o registro não muda |
| Fase grande | Ordem: prova, registro, catálogo, devolver, excluir, telas, com testes a cada parte |

## Fora desta fase

Exclusão automática ou agendada; excluir direto da lista de resultados, sem passar pela quarentena; apagar o próprio histórico; escolher arquivos avulsos dentro de um item; remover as pastas de origem vazias; histórico de análises; exportar relatórios.

## Desvios do plano

- **Cópias de um duplicado**: o registro guarda o caminho das cópias que ficaram, sem a identidade de cada uma. A conferência usa o SHA-256, que o registro já tinha, e é mais forte que a identidade.
- **`PurgeApproval`** ficou no mesmo arquivo de `PurgePlan`.
- **Devolver** acontece no próprio Histórico, com andamento e cancelamento, sem uma tela separada.
- **As linhas da revisão e do resultado** viraram um componente comum (`OperationRows`), usado também pela tela da Fase 09.
- **Troca por link simbólico**: criar links simbólicos exige um privilégio que esta conta não tem. O caso foi testado com junção de pasta, que passa pela mesma conferência de caminho final.
- **Arquivos de um cache**: aparecem nos detalhes da operação, não na lista da quarentena, que mostra só a quantidade.

## Resultados

527 testes aprovados em cada uma das 3 execuções completas finais (2 ignorados por padrão, como antes). Build sem avisos. Das 6 execuções anteriores a essas, 2 tiveram uma falha cada, ambas em testes de tempo; veja "Testes sensíveis à velocidade".

### Prova da exclusão

Feita antes do resto, com arquivos fictícios em C: e E:. Todas as garantias se confirmaram:

| Caso | Resultado |
|---|---|
| Normal, somente leitura e caminho longo | Excluídos |
| Aberto em outro programa | Recusado, continua guardado |
| Trocar o arquivo ou a pasta depois da conferência | Impossível enquanto o WithK o mantém aberto |
| Com outro hardlink | O outro nome e o conteúdo continuam intactos |
| Interrompido antes da exclusão | Continua guardado |

### Volume

50 operações com 100 mil arquivos abrem em 1,60 s (melhor de três, limite de 2 s), com arquivos fictícios. A folga é pequena. Por isso o SQLite não foi necessário.

### Verificação real, só listando

O app foi aberto nesta máquina e o Histórico foi lido. A quarentena estava vazia, porque nenhuma remoção foi feita até hoje, e não havia operações. **Nenhum arquivo do usuário foi movido, devolvido ou excluído.** Nenhuma pasta `.withk` existia antes nem depois. O app criou apenas o arquivo de trava vazio dos próprios registros.

Por isso, devolver e excluir foram verificados **só com arquivos fictícios**. A primeira remoção e a primeira exclusão reais são do usuário.

### Imagens

Dados fictícios, em [`fase-10/`](fase-10/): [quarentena](fase-10/17-quarentena.png), [nome ocupado](fase-10/19-nome-ocupado.png), [operações](fase-10/21-operacoes.png), [visão geral](fase-10/22-visao-geral.png), [revisão da exclusão](fase-10/23-revisao.png), [em janela estreita](fase-10/24-revisao-estreita.png), [excluindo](fase-10/25-excluindo.png) e [resultado](fase-10/26-resultado.png).

### Falhas encontradas e corrigidas

- **A pasta da operação podia ser removida antes de o último resultado ser gravado.** Ao reabrir, não haveria como saber se o arquivo tinha sido excluído. Agora a pasta fica quando a gravação falha.
- **O botão de desfazer aparecia, desativado, em operações sem nada a devolver.** Agora ele some.

### Testes sensíveis à velocidade

A máquina estava com pouca memória livre e outros programas abertos durante as execuções.

- **Resposta da interface durante a análise** falhou 1 vez em 9 execuções completas: o trabalho da própria interface passou de 100 ms. Comparado com o código da Fase 09, em 7 medições alternadas de cada, o resultado foi o mesmo, de 47 a 78 ms, então esta fase não o piorou. O pico acontece no fim da análise, quando 50 mil itens são entregues às telas de uma vez. **O teste não foi alterado e o problema continua**: em uma máquina lenta, a tela pode travar por pouco mais de 100 ms nesse momento. A correção cabe na Fase 11.
- **Filtro e ordenação de 10 mil itens** falhou 1 vez, com a bateria em paralelo. Sozinho, passou em 10 de 10. Passou a usar a melhor de três medições, com o mesmo limite de 100 ms, como outro teste da Fase 09.

### Limitações

- Excluir da quarentena não apaga outros nomes (hardlinks) do mesmo arquivo nem cópias de sombra do Windows, e nesses casos o espaço livre pode não aumentar. O resultado mostra o espaço antes e depois.
- Nas operações da Fase 09, o registro não diz qual cópia ficou. O WithK avisa e pede a confirmação separada.
- Um arquivo na quarentena sem registro nem manifesto só é contado. O WithK não o devolve nem o exclui.
- As pastas de origem que ficaram vazias continuam no lugar.
- Queda de energia foi simulada interrompendo o código em cada etapa, não desligando a máquina.
