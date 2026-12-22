# WithK — Fase 07: Interface e dashboard

Status: **implementada em 21/12/2026 e aprovada**. As quatro decisões foram aprovadas como recomendado.

## Resultado

- Build sem avisos e 393 testes verdes em 3 execuções; 2 continuam ignorados por padrão (o de 1 milhão de arquivos, sob demanda, e o de links simbólicos, que exige privilégio).
- Imagens com dados fictícios: [visão geral](fase-07/5-visao-geral.png), [análise concluída](fase-07/4-analise-concluida.png), [resultados](fase-07/6-resultados.png), [detalhes](fase-07/7-detalhes.png), [item protegido](fase-07/8-protegido.png). Para gerar todas de novo, em 100% e 200%, defina `WITHK_SCREENSHOTS` com uma pasta existente e rode `WithK.App.Tests`.

Análise real da pasta de usuário desta máquina, somente leitura e com duplicatas:

| Medida | Valor |
|---|---|
| Arquivos e espaço | 994.050 arquivos, 109 GB |
| Tempo total | 4 min 55 s |
| Varredura | 64 s |
| Comparação de duplicados | 219 s, 1.935 grupos confirmados |
| Demais etapas | 12 s |
| Memória de pico do processo | 227 MB |
| Confiança alta | 0 MB |
| Confiança moderada | 1,7 GB, tudo em caches |
| Confiança baixa | 5,2 GB, fora do total recuperável |
| Atraso máximo da interface | 126 ms; 7 medições acima de 100 ms |

## Diferenças em relação ao plano

- **Resposta da interface.** O limite de 100 ms vale no teste com 50 mil arquivos, descontadas as pausas do coletor de memória. Na análise real, sem descontar nada, houve 7 medições entre 100 e 126 ms em quase 5 minutos.
- Cancelar lança `OperationCanceledException` em vez de devolver um relatório "cancelado": assim não existe relatório parcial que alguém possa mostrar por engano.
- Grupos do mesmo tamanho formados só por arquivos protegidos não são mais lidos para comparação: nunca gerariam um item utilizável.
- A etapa de duplicados mostra grupos concluídos e tempo, sem os bytes lidos citados nos riscos.
- Pastas de cache mostram o nome da aplicação ("Cache (App)"): muitas se chamam apenas "Cache".
- A evidência de tamanho passou a usar GB a partir de 1 GB.
- Os testes de tela usam a janela real fora da área visível, e não telas só em memória. Precisam de uma sessão do Windows aberta.

## Limitações

- A comparação de duplicados é a parte mais lenta, e os resultados dela aqui ficaram todos em confiança baixa.
- A lista guarda até 1.000 arquivos antigos por análise (os maiores); o corte é informado na tela.
- Leitor de tela e alto contraste foram verificados por testes de nomes e cores, não por uso com o Narrador nem com o tema ligado.
- O alto contraste e a preferência de animações são lidos ao abrir o aplicativo.

## Objetivo

Dar ao WithK uma interface utilizável sobre o que já existe: escolher o que analisar, acompanhar a análise real, ver a situação da unidade e entender cada item encontrado. Corresponde à seção 7 da especificação.

A análise continua somente leitura. Esta fase **não recomenda, não permite selecionar e não remove**: recomendação e seleção são da Fase 08, e remoção, da Fase 09. Nenhum botão desativado promete essas funções antes da hora.

## O que falta hoje

- As quatro páginas são só texto provisório.
- As etapas da análise existem separadas; nada na aplicação as executa em sequência. A ordem correta (contexto **antes** da varredura, correção da Fase 06) só existe nos testes.
- A medição de caches e a classificação não informam progresso.
- Espaço total e livre da unidade não é lido, e nenhum resumo da análise é guardado.
- O texto terciário atual tem contraste de 3,4 a 3,8:1, e o texto branco sobre o acento, 3,6:1. O mínimo da WCAG AA para texto normal é 4,5:1.

## Passos

1. **Execução da análise** (`Application/Analysis/AnalysisRunner`).
   - Ordem: contexto, varredura, duplicatas, proteção, medição de caches e classificação. Usa o filtro de candidatos da Fase 06.
   - Publica um único progresso, `AnalysisProgress`: etapa atual, contadores reais, pasta atual e tempo decorrido. No máximo 10 atualizações por segundo.
   - Resultado `AnalysisReport`: concluída ou cancelada, itens, totais, problemas de leitura e cortes aplicados.
   - **Cancelar** descarta a classificação e volta à análise anterior. Um resultado parcial pareceria completo e daria uma visão errada do disco.
   - Só uma análise por vez. Fechar a janela durante a análise cancela e espera o término das leituras.
2. **Design system** (`App/Design`), com os tokens existentes:
   - Correção dos dois contrastes. Um teste passa a calcular o contraste de cada par de texto e fundo.
   - Componentes: botão (primário, secundário, discreto), campo de busca, filtro, etiqueta de categoria e de confiança, cartão de métrica, barra de uso, lista, painel de detalhes, barra de rolagem, dica e estado vazio ou de erro.
   - A confiança usa **texto e forma**, nunca só cor. O bloqueado usa cadeado e "Protegido" ou "Em uso".
   - Ícones são vetores próprios em XAML. Nenhum pacote novo.
   - Animações de 120 a 180 ms, desligadas quando o Windows está com animações desativadas.
3. **Visão geral** (dashboard):

   ```
   Visão geral                                        [Nova análise]
   C:  ███████████████░░░░░   usado · livre · total
   ─────────────────────────────────────────────────────────────────
   Potencialmente recuperável        Arquivos       Última análise
   Alta X · Moderada Y               N              há 2 dias · locais
   Baixa: Z, só com revisão
   ─────────────────────────────────────────────────────────────────
   Por categoria                     Maiores itens
   Cache        ██████  4,2 GB       pasta · categoria · confiança
   Temporários  ███     …            …
   ```

   - Uma linha por unidade fixa, com valores do sistema.
   - "Potencialmente recuperável" soma só **Alta e Moderada**. Baixa aparece separada e nunca entra no número principal: na medição real da Fase 06, 9,9 GB estavam em Baixa, e somá-los venderia espaço que não se deve prometer.
   - "Maiores itens" lista só Alta e Moderada, e **não** se chama "Recomendações": estas chegam na Fase 08 e ocupam esse lugar.
   - Barras simples, sem pizza, medidor nem "nota de saúde".
4. **Análise**:
   - Antes: locais a analisar (decisão 2), adicionar e remover pastas, pastas ignoradas.
   - Durante: diretório, etapa atual entre as seis, arquivos examinados, espaço analisado, tempo e **Cancelar**.
   - **Sem percentual.** A varredura não sabe o total. Na etapa de duplicatas, há um total real de grupos: aparece como "120 de 480 grupos", sem virar porcentagem da análise.
   - Depois: resumo, e o que **não** pôde ser analisado (sem permissão, em nuvem, cortes), com contagem visível.
5. **Resultados** (decisão 1), somente leitura:
   - Colunas: nome, local, tamanho, categoria, confiança e motivo principal.
   - Filtro por categoria e por confiança, busca por nome ou caminho, ordenação por tamanho, nome e confiança. Protegidos ficam ocultos por padrão, com a contagem e um filtro para mostrá-los.
   - Painel de detalhes: todas as evidências, todos os riscos, regra de proteção, outras cópias e outros caminhos do mesmo arquivo.
   - Aviso fixo no painel: "Confiança indica a força das evidências, não garantia de segurança."
   - **Abrir no Explorer**: porta `IFileRevealer`, com `SHOpenFolderAndSelectItems`. Mostra o item na pasta e nunca o abre nem o executa. Não monta linha de comando, então nomes com aspas ou vírgulas não viram argumentos.
   - Lista virtualizada.
6. **Resumo da última análise** (decisão 3), porta `ILastAnalysisStore`: gravação em arquivo temporário seguida de troca, em `%LOCALAPPDATA%\WithK\data`. Arquivo ausente, corrompido ou de outra versão equivale a "nenhuma análise".
7. **Histórico**: estado vazio que explica que as operações aparecerão ali. Conteúdo na Fase 10.
8. **Acessibilidade e tela**:
   - Tudo acessível por teclado, com foco visível e ordem lógica; `F5` abre a análise, `Ctrl+F` busca, `Esc` fecha os detalhes.
   - Nomes de automação em todos os controles, e anúncio da mudança de etapa ao leitor de tela.
   - Alto contraste do Windows respeitado. Funciona de 900×560 a 4K, em escala de 100% a 200%.

## Arquivos

Criados:
- `src/WithK.Application/Analysis/{AnalysisRunner,AnalysisProgress,AnalysisReport,AnalysisSummary}.cs`
- `src/WithK.Application/Abstractions/{IDriveSpaceProvider,IFileRevealer,ILastAnalysisStore}.cs`
- `src/WithK.Infrastructure/Windows/{DriveSpaceProvider,FileRevealer}.cs`, `src/WithK.Infrastructure/Persistence/LastAnalysisStore.cs`
- `src/WithK.App/Design/{Controls,Icons,HighContrast}.xaml`, `src/WithK.App/Design/Formatting.cs` (tamanhos, datas e nomes em português)
- `src/WithK.App/ViewModels/{Dashboard,Analysis,Results,ResultItem,History}ViewModel.cs`
- `src/WithK.App/Views/{Dashboard,Analysis,Results,History}Page.xaml` e `.xaml.cs`
- `tests/WithK.App.Tests` (projeto novo), `Application.Tests/Analysis/*` e testes das três portas em `Infrastructure.Tests`

Modificados: `Tokens.xaml`, `Base.xaml`, `App.xaml`, `ShellWindow.xaml` e `.cs`, `ShellViewModel.cs`, `PageViewModel.cs`, `CompositionRoot.cs`, `ServiceCollectionExtensions.cs`, `CacheMeasureStage.cs` e `ClassificationStage.cs` (progresso), `LayerDependencyTests.cs`, `WithK.slnx`, `README.md`.

Removido: `Views/PlaceholderPage.xaml` e `.xaml.cs`, sem uso após esta fase.

## Critérios de aceitação

- **Ordem e progresso**: teste confirma a ordem das etapas; os contadores nunca diminuem dentro de uma etapa; nenhum texto da análise contém "%".
- **Cancelamento** em cada uma das seis etapas: a interface volta a responder, nenhuma leitura continua e a análise anterior permanece.
- **Interface sempre responsiva**: durante uma análise de 50 mil arquivos sintéticos, a thread da interface nunca fica bloqueada por mais de 100 ms.
- **Números corretos**: os totais da tela são iguais aos do resultado; Baixa nunca soma no recuperável; bloqueado soma zero.
- **Protegidos** aparecem identificados, com motivo, e nenhum controle de seleção existe para eles nem para outros itens.
- **Lista** com 10 mil itens: filtrar e ordenar em até 100 ms, com virtualização confirmada por teste (só as linhas visíveis são criadas).
- **Explorer**: teste com nomes que contêm espaço, vírgula, aspas simples e acento; item inexistente gera mensagem, não exceção.
- **Somente leitura**: sandbox idêntica antes e depois de uma análise completa pelo `AnalysisRunner`. A única gravação é na pasta do WithK.
- **Telas carregam sem erro de binding**: cada página é criada em teste, nos estados vazio, em andamento, com dados e com erro, e qualquer erro de binding reprova.
- **Contraste** de pelo menos 4,5:1 em todo texto, calculado por teste.
- **Verificação visual**: imagens das telas geradas com dados fictícios, em 100% e 200% de escala, revisadas por mim e apresentadas a você ao final.
- **Verificação real**: uma análise completa nesta máquina, somente leitura e **com duplicatas**, o que ficou pendente na Fase 06. Relato tempo e memória.
- Build sem avisos e todos os testes verdes em 3 execuções.

## Decisões (suas)

1. **Lista de resultados.** A Fase 01 a previa para a Fase 08.
   - **(Recomendado) Antecipar a lista somente leitura.** Sem ela, o dashboard mostra totais que você não consegue conferir. A Fase 08 acrescenta recomendação e seleção sobre a mesma tela.
   - Manter tudo na Fase 08; a página de resultados fica provisória.
2. **Local analisado por padrão.**
   - **(Recomendado) Sua pasta de usuário**, onde está a maior parte do que pode ser liberado, sem exigir administrador. Outras pastas e unidades inteiras podem ser adicionadas.
   - Todas as unidades fixas: visão mais ampla, porém mais lenta e cheia de áreas protegidas.
3. **O que guardar da última análise.**
   - **(Recomendado) Só o resumo**: data, locais, contagens e totais. Ao reabrir, a visão geral mostra os números, e a lista pede nova análise. Itens antigos podem não existir mais, e a lista de caminhos não fica gravada no disco.
   - Guardar também a lista de itens, marcada como possivelmente desatualizada.
4. **Tema.**
   - **(Recomendado) Só escuro agora**, mais o alto contraste do Windows. Um tema bem acabado vale mais que dois pela metade; os tokens permitem acrescentar o claro depois.
   - Escuro e claro, seguindo o Windows. Aumenta o trabalho e a verificação visual desta fase.

## Riscos

| Risco | Mitigação |
|---|---|
| Interface trava com muitas atualizações | Progresso limitado a 10 por segundo, etapas fora da thread da interface, teste de bloqueio |
| Usuário entende "recuperável" como promessa | Baixa separada, a palavra "potencialmente", aviso de confiança nos detalhes |
| Etapa de duplicatas longa parece travada | Grupos concluídos, bytes lidos e tempo sempre visíveis; cancelar responde em até 1 s |
| Aparência genérica do WPF | Todos os controles usados têm template próprio; revisão por imagem de cada tela e estado |
| Testes de interface instáveis | Lógica testada nos ViewModels; telas criadas em memória, sem automação de mouse |
| Resultado muda depois da análise | A tela mostra data e hora da análise; a Fase 09 revalida tudo antes de mover |
| Arquivo de resumo corrompido | Troca atômica; leitura inválida equivale a nenhuma análise |
| Fase grande | Implementação em ordem: execução, componentes, análise, resultados, visão geral, com testes a cada parte |
