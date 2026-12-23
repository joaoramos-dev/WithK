# WithK — Fase 11: Testes, otimização e hardening

Status: **aprovado em 22/12/2026**, com as duas opções recomendadas. Implementado em 23/12/2026, com todos os critérios cumpridos.

## Objetivo

Fechar as lacunas de teste da especificação (seção 11), corrigir o que já se sabe que está lento e procurar falhas de segurança antes de empacotar o app na Fase 12. Nenhuma função nova.

## Situação medida hoje

| Medida | Valor |
|---|---|
| Testes | 527 aprovados, 2 ignorados por padrão |
| Linhas cobertas | Domain 98%, Application 94%, App 89%, Infrastructure 87% |
| Menos cobertos entre os que mexem em arquivos | `RemovalExecutor` 81%, `OperationRecovery` 85%, `QuarantineStore` 85% |
| Pacotes com vulnerabilidade conhecida | Nenhum |
| Maior trabalho seguido da interface | 47 a 78 ms, com uma falha acima de 100 ms em 9 execuções completas |
| Análise real da pasta de usuário (Fase 07) | 4 min 55 s, dos quais 219 s comparando duplicados |
| Abrir a quarentena com 100 mil arquivos | 1,60 s, com limite de 2 s |

A cobertura não inclui três testes de volume, que ficaram fora da medição. Ela mostra o que nunca é executado, e não se o teste é bom.

### Itens da seção 11 da especificação

15 dos 17 já têm testes. Faltam:

- **Diretórios vazios**: não há nenhum teste.
- **Links simbólicos**: o teste existe, mas é ignorado, porque criar esses links exige um privilégio que a conta não tem. As junções estão cobertas.

## Passos

1. **Lacunas de teste**
   - Diretórios vazios, conforme a decisão 1.
   - Links simbólicos, conforme a decisão 2.
   - Os caminhos de falha ainda não executados de `RemovalExecutor`, `OperationRecovery` e `QuarantineStore`. Cada um ganha um teste, ou uma justificativa escrita se não puder ser provocado.
   - Inicialização do app (`CompositionRoot`), hoje sem teste.
2. **Interrupção de verdade**
   - Hoje a queda é simulada por uma exceção no código. Um programa auxiliar de teste passa a mover, devolver e excluir arquivos fictícios, e é encerrado à força em momentos variados.
   - Depois de cada encerramento, todo arquivo precisa estar em um lugar conhecido, e o registro precisa dizer a verdade.
3. **Dados adulterados ou corrompidos**
   - Registro, manifesto, resumo e regras recebem conteúdo aleatório, cortado, gigante ou com caminhos hostis. O app não pode travar, encerrar nem mexer em arquivo fora do permitido.
   - Sequências aleatórias de marcar, mover, devolver e excluir, com semente registrada para repetir uma falha. Regra conferida a cada passo: nenhum arquivo some sem confirmação.
4. **Revisão de segurança**, com cada achado corrigido ou documentado
   - **Regras de cache**: são arquivos JSON ao lado do programa. Se a pasta puder ser alterada, uma regra adulterada poderia liberar um local indevido. Elas passam a ficar dentro do próprio programa.
   - **Bibliotecas do Windows**: carregar só da pasta do sistema, para uma DLL plantada ao lado do app não ser usada.
   - **App aberto como administrador**: hoje isso só aparece no log. A tela passa a avisar que não é necessário.
   - **Mensagens de erro e logs**: conferir se expõem nomes de arquivos sem necessidade.
   - **Rede**: um teste garante que o código do WithK não usa nenhuma API de rede.
   - Releitura de todas as chamadas nativas e dos pontos que movem ou excluem.
5. **Desempenho**, sempre medindo antes e depois
   - **Fim da análise**: preparar as listas fora da interface e entregá-las prontas.
   - **Comparação de duplicados**: medir onde o tempo é gasto e testar leituras simultâneas conforme o tipo de disco. A mudança só fica se o ganho for de pelo menos 20%, sem alterar os resultados.
   - **Abertura da quarentena**: aumentar a folga em relação ao limite.
6. **Uso prolongado**
   - 20 análises seguidas com dados fictícios: memória, arquivos abertos e threads não podem crescer continuamente.
   - Teste de 1 milhão de itens, que é ignorado por padrão.
7. **Testes confiáveis**
   - Os testes de tempo ficam em um grupo próprio, que roda sozinho.
   - `build.ps1` passa a rodar as partes em paralelo, com pouca carga na máquina, e o grupo de tempo no final.
8. **Pacotes**: atualizar só com as correções da versão 10 do .NET, sem mudar para a 11.
9. **Verificação real, somente leitura**: uma análise completa da pasta de usuário, comparada com os números da Fase 07. **Nenhum arquivo seu será movido, devolvido ou excluído.**

## Arquivos

Criados:
- `tests/WithK.CrashHost/` (programa auxiliar, usado só nos testes)
- `tests/WithK.Infrastructure.Tests/Cleanup/{CrashTests,HostileDataTests,RandomSequenceTests}.cs`
- `tests/WithK.Infrastructure.Tests/FileSystem/EmptyDirectoryTests.cs`
- `tests/WithK.App.Tests/{StartupTests,EnduranceTests}.cs`
- `docs/fase-11-seguranca.md`, com os achados da revisão e o que foi feito em cada um

Modificados:
- `JsonAppRuleSource`, `WithK.Infrastructure.csproj` (regras dentro do programa)
- `NativeFile` e as outras classes com chamadas nativas
- `AnalysisViewModel`, `AnalysisSession`, `ResultsViewModel`, `SelectionViewModel`, `DashboardViewModel` (fim da análise)
- `FingerprintStage`, `ContentHasher`, `QuarantineCatalog`, se as medições justificarem
- `ShellWindow` e `ShellViewModel` (aviso de administrador), `App.xaml.cs`
- `ReadOnlyTests`, testes de tempo, `WithK.slnx`, `Directory.Packages.props`, `build.ps1`, README

A revisão pode apontar outros arquivos. Se um achado exigir mudar o comportamento de mover ou excluir, eu paro e apresento antes.

## Critérios de aceitação

- Os 17 itens da seção 11 têm teste, com a situação dos links simbólicos conforme a decisão 2.
- **Encerramento à força**: pelo menos 200 interrupções em pontos variados, sem nenhum arquivo perdido e sem registro falso.
- **Dados adulterados**: pelo menos 10 mil variações, sem travar, encerrar ou tocar em arquivo fora do permitido.
- **Sequências aleatórias**: pelo menos 1.000, sem perda.
- As classes que movem ou excluem têm pelo menos 95% das linhas cobertas, e o restante justificado.
- **Fim da análise** com 50 mil itens: maior trabalho seguido da interface até 50 ms em 20 medições. O limite do teste continua em 100 ms.
- **Quarentena** com 100 mil arquivos: abre em até 1,2 s.
- **Uso prolongado**: depois da 5ª análise, a memória não cresce mais de 10%, e o número de arquivos abertos fica estável.
- 1 milhão de itens com menos de 200 MB acima da base.
- Nenhum achado de segurança alto ou médio em aberto.
- Build sem avisos e todos os testes verdes em **5 execuções seguidas**. Se uma falhar, a contagem recomeça depois da correção, e eu relato a falha.

## Decisões (suas)

1. **O que fazer com pastas vazias.**
   - **(Recomendado) Não recomendar, só testar.** Elas ocupam praticamente nada, e alguns programas esperam encontrá-las. O teste garante que a análise as percorre e nunca as sugere.
   - Mostrar como informação, sem permitir marcar. Dá visibilidade, mas aumenta a lista com itens que não liberam espaço.
2. **Como testar links simbólicos.**
   - **(Recomendado) Você roda um comando uma vez**, em um terminal como administrador, só para esse teste e só com arquivos fictícios. Nada muda no Windows. Eu entrego o comando pronto.
   - Continuar só com junções. Nenhum passo seu, mas o caso fica sem prova nesta máquina.

## Riscos

| Risco | Mitigação |
|---|---|
| A otimização mudar um resultado | Comparar os itens encontrados antes e depois, um a um |
| Mexer no código de exclusão e criar uma falha | Só com teste que mostre o problema antes; mudança de comportamento é apresentada a você |
| O programa auxiliar tocar em arquivos reais | Ele só aceita pastas de teste criadas por ele, e recusa qualquer outra |
| Testes longos demais | Testes pesados em grupo separado, com semente e quantidade ajustáveis |
| Pouco espaço em C: (2,5 GB livres hoje) e pouca memória | Dados de teste em E:, no máximo duas compilações simultâneas |
| A fase crescer sem fim | Só entram correções dos critérios acima; o resto é anotado |

## Fora desta fase

Instalador, assinatura digital e atualização (Fase 12); qualquer função nova; uso real com o Narrador e desligamento físico da máquina, que dependem de você; suporte a outros idiomas.

## Desvios do plano

- **Leitura paralela na comparação de duplicados: descartada.** Foi feita e medida em `%LOCALAPPDATA%` (497 mil arquivos, 31 GB lidos), alternando com o código anterior. Com os dados já em memória, o código anterior levou 65 a 69 s, e o novo, 62 a 77 s. Nas passagens com o disco frio, os tempos não são comparáveis entre si. Os grupos encontrados foram os mesmos nas duas leituras feitas em seguida. Sem o ganho de 20% exigido, o código anterior foi mantido.
- **`ContentHasher`** não mudou.
- **`EnduranceTests`** existe em dois projetos: um com o sistema simulado e a interface, outro com arquivos de verdade.
- **Falhas raras** ficaram em `RareFailureTests`, e as recusas ao prender um arquivo ou criar um registro, em `FileHolderTests`.
- **Sequências aleatórias**: a consulta de uso por outros programas é dispensada nesse teste. Ela leva dezenas de milissegundos por arquivo e fazia 1.000 sequências passarem de 45 minutos; agora levam cerca de 2. A consulta tem testes próprios, e a remoção continua conferindo se o arquivo está em uso.

## Resultados

| Critério | Resultado | |
|---|---|---|
| Itens da seção 11 com teste | 17 de 17; os de link simbólico rodaram como administrador, com o comando abaixo: 4 de 4 | Cumprido |
| Encerramento à força (200) | 240, sem perda e sem registro falso (semente 410508093) | Cumprido |
| Dados adulterados (10 mil) | 12 mil variações | Cumprido |
| Sequências aleatórias (1.000) | 1.000, sem perda (semente 14197031) | Cumprido |
| Cobertura das classes que movem ou excluem (95%) | 95,9% a 100% | Cumprido |
| Fim da análise com 50 mil itens (50 ms) | Trabalho seguido da interface de até 15,6 ms nas 20 medições, que é a resolução do contador do Windows; maior espera, 32,7 ms | Cumprido |
| Quarentena com 100 mil arquivos (1,2 s) | 1,13 e 1,15 s, contra 1,60 s antes. A folga é pequena | Cumprido |
| Uso prolongado (10%) | 20 análises: 52,1 MB na 5ª e 52,6 MB na 20ª. 20 ciclos com arquivos: 8,3 e 8,2 MB. Arquivos abertos estáveis | Cumprido |
| 1 milhão de itens (200 MB) | 16,5 MB acima da base; varredura em 1,3 s com os dados em memória | Cumprido |
| Achados de segurança altos ou médios | Nenhum em aberto; ver [a revisão](fase-11-seguranca.md) | Cumprido |
| 5 execuções seguidas | 5 de 5, com 637 testes aprovados em cada uma, 3 ignorados por padrão e nenhum aviso | Cumprido |

Cobertura por camada: Domain 98,8%, Application 97,8%, App 91,1%, Infrastructure 89,7%.

### Links simbólicos

Criar esses links exige um privilégio que a conta comum não tem. O comando abaixo roda só os testes de link, com arquivos fictícios, em um PowerShell aberto como administrador. Nada muda no Windows.

```powershell
$env:DOTNET_ROOT = 'E:\dotnet'; $env:DOTNET_CLI_HOME = 'E:\.devcache\dotnet-home'; & 'E:\dotnet\dotnet.exe' test 'E:\Projetos\WithK\tests\WithK.Infrastructure.Tests\bin\Debug\net10.0-windows\WithK.Infrastructure.Tests.dll' --filter 'FullyQualifiedName~symlink'
```

**Resultado em 23/12/2026: 4 aprovados, nenhum ignorado.** Com links simbólicos reais:

- Link de pasta: o scanner não entra no destino.
- Link de arquivo na análise: é listado e contado como link, com o tamanho dele e não o do destino, e não entra em nenhuma lista de candidatos.
- Link de arquivo na remoção: `FileHolder` o recusa nos dois modos, para mover e para manter uma cópia. O link e o destino ficam intactos.

Na primeira execução, o teste do link de arquivo falhou. O erro era do teste, que exigia que o link nem fosse listado; o código do WithK não mudou. O teste foi corrigido e separado em dois, porque a falha impedia a conferência da remoção. Sem o privilégio, esses testes aparecem como 3 ignorados; com o de 1 milhão de itens, são 4 ignorados por padrão, e não mais 3.

### Linhas sem teste nas classes que movem ou excluem

| Classe | Cobertura | O que falta, e por quê |
|---|---|---|
| `RemovalExecutor` | 98,5% | Arquivo que muda durante o cálculo do hash. O WithK o mantém preso, e o Windows não deixa ninguém alterá-lo. É uma segunda barreira. |
| `OperationRecovery` | 96,6% | Interrupção entre dois arquivos, link no lugar do arquivo guardado, mais de um nome alternativo ocupado e unidade que não responde. Em todos, o arquivo fica onde está. |
| `QuarantineStore` | 97,7% | Falha do disco ao conferir a pasta. O resultado é recusar a quarentena. |
| `QuarantinePurger` | 98,9% | Caminho estranho no registro e cópia que some entre a revisão e a exclusão. Nos dois, a cópia não conta como confirmada. |
| `FileHolder` | 97,5% | Link simbólico (testado pelo comando acima, fora desta medição) e um motivo de recusa que essa etapa não produz. |
| `NativeFile` | 96,8% | Falhas internas do Windows, que não dá para provocar. Todas resultam em recusa. |
| `OperationJournal` | 95,9% | Pasta de registros ilegível. O resultado é uma lista vazia. |
| `DurableLines`, `QuarantineCatalog` | 100% | |

### Verificação real, somente leitura

| Medida | Fase 07 | Agora |
|---|---|---|
| Arquivos e espaço | 994.050, 109 GB | 1.034.548, 124,7 GB |
| Tempo | 4 min 55 s | 2 min 47 s; repetida logo depois, 38 s |
| Pico de memória | 227 MB | 283 MB; na repetição, 236 MB |

A diferença de tempo **não é um ganho desta fase**: parte dos dados já estava em memória por causa das medições anteriores. **Nenhum arquivo do usuário foi movido, devolvido ou excluído**, e nenhuma pasta `.withk` foi criada.

Em uma amostra de 61 arquivos pessoais, tamanho, datas de criação e de modificação e atributos continuaram iguais. Em 5 deles, a data de **último acesso** mudou durante a primeira análise. Para saber a origem:

- 60 arquivos fictícios com data antiga passaram pela análise inteira, e nenhum mudou. A leitura por outro programa foi detectada no mesmo teste.
- Em mais duas análises, da pasta Downloads e da pasta de usuário inteira, nenhum arquivo da amostra mudou. Essa evidência é mais fraca, porque o Windows pode adiar essa data em até uma hora.

A conclusão mais provável é que outro programa leu os arquivos. Ele não foi identificado.

### Falhas encontradas e corrigidas

- **Registro refeito pela metade**, **registro adulterado que impedia abrir a quarentena** e **resumo impossível aceito**: ver [a revisão de segurança](fase-11-seguranca.md), itens 3 a 5.
- **Abrir a quarentena comparava o conteúdo inteiro de cada registro** sem necessidade. A mesma lista sai agora com menos trabalho.
- **O teste de arquivo em uso falhou uma vez**: o antivírus ainda lia o arquivo recém-criado, e o WithK o viu, corretamente. O teste agora espera o arquivo ser liberado.
- **Duas baterias de 240 encerramentos falharam por falta de memória da máquina**, que derrubou o programa auxiliar, sem perda de arquivos. O teste ficou mais leve e passou.
