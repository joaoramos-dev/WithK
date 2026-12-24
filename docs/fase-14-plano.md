# WithK — Fase 14: do diagnóstico à decisão

Status: **aprovada e implementada**, com as três opções recomendadas. Os [resultados](#resultados) estão no fim.

## Objetivo

Responder, na tela, às quatro perguntas que ficaram sem resposta na limpeza de 23/12/2026:

1. O que vale a pena tirar, na opinião da IA que eu já uso?
2. O que está enchendo o disco?
3. O que falta para liberar o resto?
4. O que volta depois, e o que muda se eu tirar?

São informações novas sobre a mesma análise. A proteção, a confiança, os grupos seguros, a quarentena e a exclusão não mudam.

## De onde veio cada ideia

| O que aconteceu | O que falta no WithK |
|---|---|
| A lista inteira foi avaliada por uma IA de assinatura, fora do app | O app pergunta um item por vez e exige chave de API ou modelo local |
| 36 perfis de navegador criados em um dia, cerca de 430 MB cada | O app mostra os perfis, mas não que são novos nem quem os cria |
| 2,9 GB retidos porque o programa estava aberto, e 8,5 GB em perfis, quase todos por serem recentes | O motivo só aparece em cada item |
| Caches misturados com sobras que não voltam | "Efeito" aparece só nos detalhes, um por um |
| 3.590 dos 3.934 duplicados em "Melhor manter" têm menos de 1 MB | A lista mostra todos com o mesmo peso |

## O que entra

### 1. Copiar a lista para a sua IA

- Botão "Copiar para a sua IA…" em Resultados. Abre uma prévia com o texto exato, e só então copia.
- O texto traz instruções fixas e, por item: caminho, tamanho, datas, categoria, recomendação, evidências e riscos. Perfis e caches parecidos entram como uma linha só, com a quantidade e o total.
- Os nomes do usuário e do computador são trocados, como na Fase 13. O nome de um arquivo ainda pode revelar algo pessoal, e a prévia avisa. Nunca entra o conteúdo dos arquivos.
- O WithK não usa a rede para isso e não lê a resposta. Funciona com a IA desligada e sem chave.
- O Windows pode guardar o que é copiado no histórico da área de transferência e enviá-lo a outros aparelhos. O WithK pede ao Windows que não faça isso com este texto.
- Limite de tamanho: os maiores itens primeiro, e o texto diz quantos ficaram de fora.

### 2. O que está enchendo o disco

- No grupo de perfis descartáveis: quantos surgiram nas últimas 24 horas e nos últimos 7 dias, e o tamanho médio.
- Se um perfil está em uso agora, o programa que abriu o navegador, quando o Windows permitir confirmar. Exemplo: "Aberto por `threejs-devtools-mcp`, pelo Node.js". Sem confirmação, o app diz que não sabe. O nome nunca é deduzido.
- Só informa. O WithK não fecha programas nem muda configurações.

### 3. Quase liberado

- Um bloco em Resultados soma o que ficou de fora por um motivo que o tempo ou você resolve: "Feche o Overwolf e analise de novo: 0,9 GB" ou "Perfis recentes, de menos de 24 horas: 6 GB".
- Só entram itens que teriam confiança alta ou moderada sem esse motivo. O cálculo usa a mesma regra da análise. Item protegido, pessoal ou com outro risco alto não entra.
- O bloco não marca nada. É preciso analisar de novo.

### 4. Vale a pena?

- Uma etiqueta curta nos itens recomendados: "Não volta", "Volta com o uso" ou "Volta se a ferramenta continuar em uso". Vem do tipo do item, sem nota nem estimativa.
- Filtro para ver só o que não volta.
- Avisos próprios para alguns programas. No npm: "Ferramentas abertas pelo npx podem demorar mais para abrir ou precisar de internet."

### 5. Duplicados pequenos

- Os duplicados em "Melhor manter" com menos de 1 MB ficam recolhidos em uma linha, com a quantidade e o total. Um clique mostra todos.

## Etapas

1. **Provas, antes das telas.** Confirmar que dá para identificar, sem administrador, quem abriu o navegador, e que a exclusão do histórico da área de transferência funciona. Se a origem não puder ser confirmada com segurança, ela sai da fase e eu aviso.
2. Regras puras, com testes: quase liberado, etiquetas, contagem por data.
3. Texto para copiar, reusando a troca de nomes da Fase 13.
4. Telas, com os componentes que já existem.
5. Análise real de `C:`, só leitura, comparando os itens antes e depois.
6. Testes completos, documentação e commit local.

## Critérios de aceitação

- **Nada muda na decisão.** Com os mesmos arquivos, recomendação, confiança, riscos, grupos e seleção são iguais aos da 1.4.0, item a item.
- **O que é copiado é o que foi mostrado**, sem o nome do usuário nem o do computador. Nada é copiado sem clique.
- **Nenhuma conexão** nas partes novas, garantido pelo teste de arquitetura que já existe.
- **Origem**: aparece só quando confirmada. Processo encerrado, número de processo reaproveitado e acesso negado resultam em "não identificado".
- **Quase liberado** nunca inclui item protegido, dado pessoal ou item com outro impedimento.
- **Nomes de arquivo com instruções** não mudam nada no app. No texto copiado, ficam dentro dos dados, e as instruções fixas mandam ignorá-las.
- Teclado, leitor de tela e contraste conferidos nas partes novas.
- Análise com a mesma duração, com tolerância de 5%, build sem avisos e todos os testes verdes.

## Decisões (suas)

1. **O que entra no texto copiado.**
   - **(Recomendado) Só os itens recomendados** ("Pode sair" e "Revise antes").
   - Também os de confiança baixa. Ajuda a descobrir o que são, mas expõe mais nomes pessoais, e a IA pode sugerir tirar algo que o WithK não garante.
2. **Comparar com análises anteriores.**
   - **(Recomendado) Não guardar nada novo.** As datas dos itens bastam para mostrar o que é recente.
   - Guardar os totais por programa a cada análise, sem caminhos. Permite dizer "cresceu 6 GB desde ontem".
3. **Relatórios de falha de um programa aberto.** O Overwolf aberto reteve dois relatórios de março e julho.
   - **(Recomendado) Manter a regra** e mostrá-los em "Quase liberado".
   - Aceitar relatórios com mais de 30 dias e sem uso, mesmo com o programa aberto. Libera mais, mas muda uma regra de segurança.

## Riscos

| Risco | Mitigação |
|---|---|
| Expor nomes pessoais ao colar em uma IA | Prévia, troca de nomes, aviso e só itens recomendados |
| Seguir uma resposta errada da IA | A resposta não entra no WithK; revisão, quarentena e confirmações continuam |
| Apontar o programa errado como origem | Só mostrar o que foi confirmado; prova na etapa 1 |
| "Quase liberado" parecer uma promessa | Título e texto deixam claro que é preciso analisar de novo |
| Resultados ficar carregada | Blocos recolhidos e sem componentes novos; conferir em janela estreita |

## Fora desta fase

- Limpeza automática ou agendada, e aviso em segundo plano.
- Excluir sem passar pela quarentena.
- IA que marca itens, ou colar a resposta de volta no WithK.
- Limpar imagens, contêineres ou volumes do Docker.
- Fechar programas ou desativar plugins.

A versão 1.5.0 e a publicação dependem de um novo pedido seu.

## Resultados

Medidos em 23/12/2026.

| Critério | Resultado |
|---|---|
| Nada muda na decisão | Cumprido. Em `C:`, com cerca de 8.570 itens, só mudaram de recomendação perfis que completaram 24 horas entre uma leitura e outra. Os outros itens diferentes são arquivos protegidos em que a varredura escolheu outra cópia do mesmo grupo, o que também acontece comparando a 1.4.0 com ela mesma |
| O que é copiado é o que foi mostrado | Cumprido. Na análise real, o texto trouxe 168 itens em 33.601 letras, sem o nome do usuário nem o do computador |
| Nenhuma conexão nas partes novas | Cumprido, pelo teste de arquitetura |
| Origem só quando confirmada | Cumprido. Nesta máquina, 13 dos 14 perfis em uso foram abertos por `threejs-devtools-mcp`, e 1 ficou como não identificado. Um teste com processos reais confere que a origem some quando ela é encerrada |
| Ritmo dos perfis | 56 de 63 surgiram em 24 horas |
| Quase liberado | 10,5 GB em itens recentes e cerca de 3 GB em caches de programas abertos. Itens protegidos, pessoais ou com outro impedimento ficam de fora |
| Teclado e leitor de tela | Cumprido: todo controle dos painéis tem nome, e Esc fecha o painel. As cores são as que já existiam |
| Duração da análise | Cumprido, perto do limite: 82,0 s contra 78,7 s da 1.4.0, 4,2% a mais. Média de três análises de `C:` com cada versão, em ordem alternada |
| Testes | 861 aprovados, 4 ignorados por padrão, nenhum aviso |

### Desvios e observações

- A primeira versão contava o ritmo pela data dos arquivos e encontrava 10 perfis em 24 horas, quando eram dezenas. O navegador copia para o perfil arquivos com a data original, de anos atrás. Agora vale a data da própria pasta, que o Windows já informa ao listá-la.
- O npx abre a ferramenta por um caminho que passa por `.bin\..`, e o nome aparecia como `.bin`. O caminho agora é resolvido antes, e nomes que começam com ponto são recusados.
- Na lista, "Volta se a ferramenta continuar em uso" aparece como "Pode voltar", para caber na coluna. Os detalhes mostram o texto inteiro.
- O filtro "Só o que não volta" soma temporários comuns, porque o arquivo removido não é refeito. O programa ainda pode criar outros.

### Não verificado

- O efeito do pedido no histórico da área de transferência do Windows. Os testes conferem que os três formatos documentados pela Microsoft são entregues com o valor certo, sem usar a área de transferência real. A prova em uma área separada foi recusada pelo Windows nesta máquina.
- A resposta de uma IA ao texto copiado.
- A leitura das telas novas com um leitor de tela real.
