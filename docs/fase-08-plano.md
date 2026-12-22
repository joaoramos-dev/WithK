# WithK — Fase 08: Recomendações e seleção

Status: **implementada em 22/12/2026, com as três opções recomendadas. Aguardando aprovação.** Os [resultados](#resultados) estão no final.

## Objetivo

Dizer, para cada item, **o que fazer e por quê**, e deixar você escolher o que sairia. Corresponde às etapas 6 (Recommendation) e 7 (User Approval) da especificação, e ao que falta da seção 7: situação de proteção, recomendação, seleção individual, seleção de grupos seguros, espaço da seleção e recomendações prioritárias.

A aplicação continua somente leitura. **Nada é removido nesta fase**: a última validação, o resumo da operação e a remoção recuperável são da Fase 09. A seleção existe só em memória.

## O que falta hoje

- A lista mostra categoria, motivo e confiança, mas não diz o que fazer nem o que acontece se o item sair.
- Não há seleção. O domínio tem `IsSelectable`, sem uso.
- **Somar itens não basta para duplicados.** A cópia de referência vale zero no total. Se você marcar justamente ela e mantiver a outra, a soma simples mostraria 0, e não o espaço real. Marcar todas as cópias apagaria o arquivo inteiro, e nada impede isso hoje.
- **Falha encontrada no código atual**: quando um arquivo tem uma cópia dentro de uma pasta de cache ou temporária, essa cópia é escolhida como referência (`ClassificationStage.AddDuplicates`). O arquivo de fora passa a ser o "excedente", embora a cópia que o garantiria seja descartável. Sem remoção isso não causa dano, mas precisa ser corrigido antes de haver seleção.
- Na análise real, nenhum item teve confiança Alta. Um atalho "selecionar os de confiança alta" ficaria vazio nesta máquina (decisão 1).

## Passos

1. **Correção dos duplicados** (`ClassificationStage`).
   - Uma cópia em cache ou em área temporária nunca é a referência nem conta como cópia que fica.
   - Se só resta uma cópia fora dessas áreas, ela é tratada como arquivo comum, e não como excedente.
2. **Recommendation Engine** (`Domain/Recommendations`), função pura que parte do `ClassifiedItem` e não cria confiança nova:

   | Recomendação | Quando |
   |---|---|
   | **Pode sair** | Confiança Alta |
   | **Revise antes** | Confiança Moderada |
   | **Melhor manter** | Confiança Baixa, cópia de referência, item que não libera espaço |
   | **Não mexer** | Protegido ou em uso |
   | **Só informativo** | Pasta abandonada: o conteúdo é avaliado arquivo a arquivo |

   - Cada recomendação traz três textos: **por quê** (evidência principal), **o que acontece se sair** (por exemplo, "O Chrome recria este cache; os primeiros acessos podem ficar mais lentos") e **o que conferir antes** (derivado dos riscos, como "Feche o Chrome").
   - "Melhor manter" não afirma que o arquivo é útil: o texto diz que faltam evidências para recomendar a remoção.
   - Os textos são fixos e determinísticos. Sem IA e sem rede.
3. **Seleção** (`Domain/Recommendations/RemovalSelection`), com as regras no domínio e não na tela:
   - Começa **sempre vazia**. Uma nova análise a esvazia.
   - Protegido, em uso e pasta informativa são recusados, com o motivo.
   - **Pelo menos uma cópia de cada grupo de duplicados fica.** Marcar a última é recusado com explicação. Você escolhe qual manter: para trocar, desmarque a outra.
   - Uma cópia protegida conta como a que fica. Uma cópia em cache, não.
   - O espaço é calculado por cópia física: nos duplicados, tamanho vezes cópias marcadas. Hardlinks com caminhos fora da análise somam zero, com aviso.
   - É a única entrada que a Fase 09 vai aceitar. Estar na seleção não autoriza nada: a Fase 09 revalida cada item.
4. **Grupos seguros** (decisão 1). O atalho mostra quais itens entram e quanto espaço somam **antes** de marcar. Itens órfãos, duplicados, resíduos, dados pessoais e confiança Baixa nunca entram por grupo. Não existe "selecionar tudo".
5. **Tela de resultados**:
   - Caixa de seleção em cada linha. Protegidos e em uso mostram um cadeado no lugar dela.
   - Coluna de recomendação, que substitui a coluna de motivo quando a janela é estreita; o motivo continua nos detalhes. Filtro por recomendação.
   - Detalhes: a recomendação vem primeiro, com os três textos. Depois, evidências, riscos e proteção, como hoje.
   - Nos duplicados, os detalhes listam todas as cópias, com data e local, para escolher qual fica.
   - Barra inferior, visível só com algo marcado: quantidade, espaço estimado separado por confiança, quantos marcados estão ocultos pelo filtro, "Ver selecionados" e "Limpar".
   - A barra informa que esta versão ainda não remove. Nenhum botão de remoção aparece, nem desativado.
   - `Espaço` marca a linha com foco. Clicar na linha só abre os detalhes, então ninguém marca um item sem querer.
6. **Visão geral**: "Maiores itens" vira **"Recomendações prioritárias"**, com "Pode sair" antes de "Revise antes" e, dentro de cada um, o maior espaço primeiro. Mostra o motivo de cada item. Sem nenhum, a tela diz isso, sem preencher com itens fracos.

## Arquivos

Criados:
- `src/WithK.Domain/Recommendations/{Recommendation,RecommendationEngine,RemovalSelection,SafeGroups}.cs`
- `src/WithK.App/ViewModels/SelectionViewModel.cs`
- `tests/WithK.Domain.Tests/Recommendations/{RecommendationEngineTests,RemovalSelectionTests,SafeGroupsTests}.cs`
- `tests/WithK.App.Tests/SelectionViewModelTests.cs`

Modificados:
- `src/WithK.Application/Pipeline/Classification/ClassificationStage.cs` e seus testes (passo 1)
- `src/WithK.App/ViewModels/{ResultItem,Results,Dashboard}ViewModel.cs`, `src/WithK.App/Services/AnalysisSession.cs`
- `src/WithK.App/Views/{Results,Dashboard}Page.xaml`, `src/WithK.App/Design/{Controls,Icons,HighContrast}.xaml`, `src/WithK.App/Design/Formatting.cs`, `src/WithK.App/CompositionRoot.cs`
- `tests/WithK.App.Tests/{ResultsViewModel,ShellWindow}Tests.cs`, `tests/WithK.TestKit/FakeSystem.cs`, `README.md`

Nenhum pacote novo.

## Critérios de aceitação

- **Toda recomendação tem justificativa**: teste percorre todas as combinações de categoria, tipo e risco e confirma textos não vazios.
- **A recomendação nunca é mais forte que a confiança**: acrescentar um risco nunca a melhora. Bloqueado é sempre "Não mexer".
- **Protegido nunca entra na seleção** por nenhum caminho: clique, teclado, grupo ou chamada direta ao domínio.
- **Duplicados**: em sequências aleatórias de marcar e desmarcar, sempre resta uma cópia que não está em cache; o espaço é o mesmo qualquer que seja a cópia mantida.
- **Correção do passo 1**: teste com cópia em cache, em `%TEMP%`, e com uma e com duas cópias fora.
- **Seleção vazia** ao abrir, depois de uma nova análise e depois de cancelar a primeira análise. Cancelar uma análise posterior mantém os itens e a seleção anteriores.
- **Grupo seguro** marca exatamente o que mostrou antes e nada de confiança Baixa.
- **Filtrar, buscar e ordenar** não alteram a seleção, e a barra informa os marcados ocultos.
- **Desempenho**: marcar um item em até 100 ms com 50 mil itens na lista. O teste de resposta da interface da Fase 07 continua passando.
- **Acessibilidade**: caixas com nome, estado e motivo de bloqueio para o leitor de tela; contraste de 4,5:1 nos elementos novos.
- **Somente leitura**: o teste de sandbox idêntica continua passando, e um teste de arquitetura confirma que nenhum código chama APIs de apagar ou mover arquivos, exceto os que gravam os dados do próprio WithK (`LastAnalysisStore` e logs).
- **Verificação visual**: imagens de cada estado novo, com dados fictícios, apresentadas ao final.
- **Verificação real**: uma análise desta máquina, com a contagem por recomendação e o tamanho de cada grupo seguro. Sem listar nomes de arquivos pessoais no relatório.
- Build sem avisos e todos os testes verdes em 3 execuções.

## Decisões (suas)

1. **O que é um "grupo seguro".** A especificação pede o atalho, mas não o define.
   - **(Recomendado) Dois grupos**: "Confiança alta" e "Caches de aplicações fechadas". O segundo aceita confiança Moderada só quando a regra do catálogo foi verificada, a aplicação foi reconhecida e está fechada, e o único cuidado é o uso recente, normal em um cache. Custo: inclui itens que a especificação manda revisar; por isso a relação aparece antes de marcar.
   - Só confiança Alta. Mais rígido, mas na última análise real o atalho não teria nenhum item.
2. **Itens de confiança Baixa.**
   - **(Recomendado) Podem ser marcados um a um**, com o aviso de que faltam evidências e o espaço somado à parte. O controle é seu, e todos os 1,8 GB de duplicados da última análise estão nessa faixa.
   - Não podem ser marcados. Mais protegido, mas a tela só serviria para caches.
3. **Qual cópia de um duplicado fica.**
   - **(Recomendado) Você escolhe**, e a tela apenas aponta a sugerida (protegida, sem nome de cópia, mais antiga). Nada vem marcado.
   - Botão que marca todas as cópias, menos a sugerida, em um grupo. Mais rápido, porém a data mais antiga não prova qual cópia você usa.

## Riscos

| Risco | Mitigação |
|---|---|
| "Pode sair" soar como garantia | Aviso fixo de confiança nos detalhes; texto do que acontece e do que conferir; seleção sempre vazia |
| Perder todas as cópias de um arquivo | Regra no domínio, com teste de sequências aleatórias; cópia em cache não conta |
| Marcar algo e esquecer, por causa do filtro | A barra mostra os marcados ocultos e "Ver selecionados" |
| Situação muda depois da análise (app aberto, arquivo alterado) | A tela mostra a data da análise; a Fase 09 revalida cada item |
| Grupo seguro incluir cache de app aberto depois da análise | Mesma revalidação; o grupo considera só o estado no momento da análise, e o texto diz isso |
| Tela carregada demais | Uma coluna nova, que ocupa o lugar do motivo em janelas estreitas; revisão por imagem |
| Expectativa de que já remove | Texto na barra, sem botão de remoção |

## Fora desta fase

Remover, mover para a Lixeira, quarentena, resumo final da operação e revalidação (Fase 09); histórico e restauração (Fase 10); regras ou limites editáveis pela interface; guardar a seleção entre execuções.

## Resultados

423 testes aprovados em cada uma de 3 execuções completas (2 ignorados por padrão, como antes). Build sem avisos.

### Análise real

Pasta de usuário desta máquina, somente leitura: 1.004.946 arquivos em 3 min 42 s.

| Recomendação | Itens | Espaço recuperável |
|---|---|---|
| Pode sair | 0 | 0 |
| Revise antes | 41 | 1,8 GB, quase todo em 5 caches |
| Melhor manter | 5.033 | 5,8 GB, fora do total principal |
| Só informativo | 4 | 0 |
| Não mexer | 3.646 | 0 |

- Grupo "Confiança alta": nenhum item. Grupo "Caches de aplicações fechadas": 5 itens, 1,7 GB.
- Ao tentar marcar todos os itens, um a um, 4.531 foram aceitos e 4.193 recusados. Nenhum protegido entrou, e nenhum dos 1.775 grupos de duplicados ficou sem cópia.
- Nesta máquina, portanto, a interface recomenda pouco. É o efeito esperado das regras conservadoras da Fase 06.

### Imagens

Dados fictícios, em [`fase-08/`](fase-08/): [marcados](fase-08/11-marcados.png), [grupos seguros](fase-08/10-grupos-seguros.png), [detalhes de um duplicado](fase-08/7-detalhes.png), [item protegido](fase-08/8-protegido.png), [visão geral](fase-08/5-visao-geral.png) e [janela estreita com a última cópia recusada](fase-08/12-ultima-copia-estreita.png).

### Falhas encontradas e corrigidas

- **Menu, filtros e caixas não respondiam a leitores de tela.** A automação muda o estado sem gerar um clique, e as ações dependiam do clique. O defeito vinha da Fase 07 no menu e nos filtros. Agora a ação acompanha a mudança de estado.
- **Linhas cortadas ao abrir o painel lateral**, também da Fase 07. O painel virtualizado do WPF nunca reduz a largura que já teve. A linha agora segue a largura visível.
- **Barra de marcados cobria a lista em janela estreita.** Os botões descem para baixo do texto, e os filtros se recolhem enquanto o painel lateral está aberto sem espaço para eles.
- **Interface parada ao receber uma análise grande**, causada pela montagem dos grupos seguros. Passou para segundo plano.

### Desvios do plano

- O filtro por recomendação **substitui** o filtro por confiança. As duas informações quase coincidem, e a ordenação por confiança continua.
- "Limpar" virou "Desmarcar tudo", e "Ver selecionados" virou "Ver marcados", para não sugerir remoção.
- Em janela estreita, a coluna de recomendação também se recolhe. Nome, caixa, símbolo de confiança e tamanho ficam; a recomendação aparece nos detalhes.
- **O teste de resposta da interface mudou.** Com a máquina ocupada por outros programas, a mesma versão media 55, 138 e 606 ms no mesmo ponto, porque o relógio inclui a espera por processador. O teste agora exige: trabalho da interface sempre abaixo de 100 ms por evento, 99% das respostas abaixo de 100 ms no relógio e nenhuma parada de 2 s. É menos rígido no relógio do que o "nunca" da Fase 07.

### Limitações

- A situação dos aplicativos é a do momento da análise. A Fase 09 precisa revalidar cada item.
- O teste de somente leitura procura chamadas conhecidas de apagar e mover no código do WithK. Não cobre chamadas por reflexão nem dentro de bibliotecas de terceiros.
- Leitores de tela foram verificados pela automação do Windows em teste, não com o Narrador em uso.
