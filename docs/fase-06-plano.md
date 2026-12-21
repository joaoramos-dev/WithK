# WithK — Fase 06: Classificação e risco

Status: **implementada em 21/12/2026, aguardando sua validação**. Aprovada com as recomendações: cache de app desinstalado liberado com no máximo Moderada, `.exe` sempre protegido, limites de 30, 7 e 365 dias e 500 MB. Resultado: build sem avisos e 314 testes verdes em 3 execuções seguidas (155 de Domain, 52 de Application, 6 de arquitetura, 101 de Infrastructure). 2 testes continuam ignorados por padrão (1 milhão de itens e symlink).

Desempenho: o teste de 1 milhão de itens levou 1,72 s, com pico de 17,1 MB, contra 1,09 s e 15,6 MB na Fase 03. Como a máquina estava mais lenta (a criação dos arquivos levou o dobro), as duas versões foram comparadas lado a lado, em Release: a coleta nova custa cerca de 45 ms por milhão de arquivos, perto de 4% da varredura (meta: até 15%), e em uma pasta real não houve diferença mensurável.


Verificado nesta máquina, só leitura, em AppData, Downloads e `E:\Projetos` (611 mil arquivos): medição dos caches em 5,3 s e classificação em 0,4 s. Nenhum arquivo comum chegou a Alta. O cache do npm (2 GB) ficou em Baixa porque o `node` estava em execução, e o do VS Code (1,6 GB), em Moderada, por ter atividade recente.

**Problema encontrado e corrigido.** Na primeira medição real, os arquivos protegidos de AppData ocupavam todo o limite de 1.000 candidatos por tipo e expulsavam os elegíveis: nenhum arquivo avulso era classificado. Agora o contexto do sistema é capturado **antes** da varredura (`ContextStage.PrepareAsync`), e ela descarta candidatos protegidos antes que ocupem o limite. A avaliação definitiva continua depois, com as pastas de nuvem encontradas.

Desvios do plano:
- As evidências de Cache são regra do catálogo + **aplicação reconhecida** (família Associação), e não regra + local: o local já faz parte da regra e mediria o mesmo sinal.
- "Pasta também parada" virou uma família própria, **Vizinhança**, e só conta se a pasta tiver outros arquivos. Sem isso, "Antigos" teria duas evidências da mesma família.
- Cada cópia de um duplicado é um item. Uma delas é a **referência** provisória (a protegida, ou a que não parece cópia, ou a mais antiga), que não soma espaço. Assim, nunca aparecem todas as cópias como excedentes.
- Hardlinks só somam espaço se todos os links forem conhecidos; o risco é o pior entre todos os caminhos.
- Temporário com atividade nos últimos 7 dias aparece em "Outros", com Baixa, porque ainda não há evidência de abandono.
- Pasta abandonada com menos de 10 MB não é listada. Com a varredura cancelada, nenhuma é listada.
- Parte da árvore sem permissão, ou excluída pelo usuário, faz a pasta que a contém nunca parecer parada. As exclusões também valem para a medição dos caches.
- O último acesso recente limita a confiança a Moderada nos arquivos avulsos.

Limitações conhecidas:
- O marcador de projeto só é visto dentro das pastas analisadas: ao analisar só uma subpasta de um projeto, o risco "dentro de um projeto" não aparece.
- Itens compostos não têm cada arquivo consultado quanto ao uso; a Fase 09 precisa verificar cada um antes de mover.
- Hardlinks só são conhecidos nos arquivos que passaram pelo fingerprint. Nos demais, o espaço é uma estimativa.


## Objetivo

Dizer, para cada candidato, **o que ele é** (categoria), **o que pode quebrar** se sair (risco) e **quanto as evidências sustentam a remoção** (confiança), com tudo registrado. Corresponde às etapas 4 e 5 da especificação (Risk Assessment e Classification).

Tudo é somente leitura. Esta fase não recomenda, não seleciona e não remove nada: a recomendação é da Fase 08, e a remoção, da Fase 09.

## O que falta hoje

- Os candidatos são só os 100 maiores arquivos e os grupos de mesmo tamanho. Instaladores, logs, despejos de memória, temporários e pastas abandonadas não chegam à classificação.
- O tamanho dos caches é um limite superior, porque inclui arquivos protegidos individualmente.
- Não há sinal de "arquivo aberto agora" nem de atividade por pasta.

## Passos

1. **Coleta de sinais no Discovery**, na mesma varredura, com memória limitada:
   - Data de atividade mais recente de cada pasta, incluindo subpastas (novo campo em `DirectoryTotal`).
   - Pastas que são projetos, pelos marcadores: `.git`, `.svn`, `.hg`, `*.sln`, `*.slnx`, `*.csproj`, `package.json`, `pyproject.toml`, `Cargo.toml`, `go.mod`, `pom.xml`, `build.gradle`.
   - Novos candidatos, limitados aos 1.000 maiores de cada tipo: instaladores e imagens (`.msi`, `.msix`, `.iso`), logs (`.log`, `.etl`), despejos (`.dmp`, `.mdmp`), temporários e downloads parciais (`.tmp`, `.crdownload`, `.part`, `.partial`) e arquivos sem atividade há mais de 365 dias. O corte aparece no resultado; nunca é silencioso.
2. **Medição real dos caches** (`CacheMeasureStage`): percorre de novo só as pastas reconhecidas, usando o scanner existente, e avalia cada arquivo com a `ProtectionPolicy`. O resultado separa bytes elegíveis de protegidos e substitui o limite superior da Fase 05. Uma pasta de cache vira **um item**, com a contagem de arquivos; `%TEMP%` é dividido por arquivo ou pasta de primeiro nível.
3. **Evidências** (`Domain/Classification/Evidence`). Cada evidência tem código estável, texto em português, valor observado e uma **família**:

   | Família | Exemplos |
   |---|---|
   | Regra | dentro de cache com regra verificada |
   | Conteúdo | SHA-256 idêntico a outro arquivo |
   | Identidade física | a cópia ocupa espaço próprio (não é hardlink) |
   | Nome | `(1)`, `cópia`, `setup`; extensão de log, despejo ou temporário |
   | Local | TEMP, Downloads, fora de projeto |
   | Atividade | sem modificação nem criação há N dias; pasta inteira parada |
   | Tamanho | acima do limite de "volumoso" |
   | Associação | aplicação não encontrada; já existe versão instalada |

   - Data de atividade é a **mais recente** entre criação e modificação. O último acesso só entra se o volume o registra, e só para **adiar** (acesso recente aumenta o risco); a falta de acesso nunca conta como evidência de abandono.
   - Data no futuro ou inválida é tratada como atividade recente.
4. **Categorias** (`ClassificationEngine`, puro). Regra geral: **pelo menos duas famílias diferentes**; sem isso, o item vai para "Outros" com confiança Baixa. A primeira categoria que se aplica vence, e as demais ficam registradas como secundárias.

   | Categoria | Evidências mínimas | Confiança máxima |
   |---|---|---|
   | Temporários | regra de TEMP + sem atividade há 7 dias | Alta |
   | Cache | regra verificada + local de cache do app | Alta |
   | Órfãos | padrão de cache conhecido + aplicação não encontrada (decisão 1) | Moderada |
   | Resíduos | tipo (instalador, log, despejo, download parcial) + local ou inatividade | Moderada |
   | Duplicados | conteúdo + identidade física | Moderada, só com sinal de cópia no nome ou no local; senão, Baixa |
   | Antigos | inatividade há 365 dias + pasta também parada | Baixa |
   | Volumosos | tamanho a partir de 500 MB + outra família | Baixa |
   | Pastas abandonadas | pasta inteira sem atividade há 365 dias + fora de projeto e de app | Baixa |
   | Outros | sem evidência suficiente | Baixa |

   Pasta abandonada é um item **só informativo**: a spec proíbe excluir pastas inteiras de aplicações e exclusão recursiva indiscriminada.
5. **Risco** (`RiskEngine`, puro). Cada fator tem código, motivo e nível; o risco do item é o do **pior** fator, sem compensação entre eles.

   | Fator | Nível |
   |---|---|
   | Protegido pela Fase 05 | Bloqueado |
   | Arquivo aberto por um processo agora | Bloqueado |
   | Aplicação dona do cache em execução | Alto |
   | Dentro de um projeto (inclusive `node_modules`, `bin`, `obj`) | Alto |
   | Dado pessoal (Documentos, Imagens, Área de Trabalho…) | Alto; Médio em Downloads para resíduos e duplicados |
   | Atividade nos últimos 30 dias (nos temporários, 7) | Alto; Médio em cache verificado, que é sempre recente por natureza |
   | Uso não verificado, ou leitura incompleta do sistema que afete o item | Médio |
   | Nenhum dos anteriores | Baixo |

6. **Confiança**: tabela fixa, não pontuação. O resultado é o **menor** entre o máximo da categoria e o que o risco permite: Baixo permite Alta, Médio permite Moderada, Alto permite Baixa, e Bloqueado não recebe confiança e nunca é selecionável. Não há percentual: a spec proíbe mostrar um sem estimativa confiável.
7. **Verificação de uso** (porta `IFileUsageProbe`, só leitura):
   - Usa `NtQueryInformationFile` com `FileProcessIdsUsingFileInformation`, em um handle que só lê atributos. Não bloqueia outros programas.
   - **Testado nesta máquina**: detectou o processo tanto com o arquivo aberto em modo exclusivo quanto compartilhado. O custo foi de cerca de **113 ms por arquivo**.
   - Por isso, só é consultada para itens de arquivo único que chegariam a Alta ou Moderada, do maior para o menor, com limite de 30 s. O que não couber fica "uso não verificado" e, pelo passo 5, não passa de Moderada.
   - Item composto (pasta de cache ou de TEMP) não é consultado arquivo a arquivo. No cache vale o processo do app. Em pasta de TEMP valem os 7 dias sem atividade, mas ela fica no máximo em Moderada.
   - O Restart Manager, previsto na Fase 01, **não** é usado na análise: abrir uma sessão dele grava no registro, e a spec exige nenhuma alteração durante a análise. A escolha para a remoção fica para o plano da Fase 09, que revalida tudo.
8. **Etapa `ClassificationStage`** (Application): junta Discovery, Fingerprint e Context e devolve `ClassificationResult`, com itens, totais por categoria e por confiança e os cortes aplicados.
   - Cada arquivo conta **uma vez** nos totais: um duplicado dentro de um cache é somado só no cache.
   - O espaço de um grupo de duplicados é o das cópias excedentes. A escolha de qual cópia manter fica para a Fase 08.

## Arquivos

Criados:
- `src/WithK.Domain/Classification/{Category,Evidence,ClassifiedItem,ClassificationEngine,ClassificationThresholds}.cs`
- `src/WithK.Domain/Risk/{RiskFactor,RiskEngine,Confidence}.cs`
- `src/WithK.Domain/Files/ProjectMarkers.cs`
- `src/WithK.Application/Abstractions/IFileUsageProbe.cs`
- `src/WithK.Application/Pipeline/Context/CacheMeasureStage.cs`
- `src/WithK.Application/Pipeline/Classification/{ClassificationStage,ClassificationResult}.cs`
- `src/WithK.Infrastructure/Windows/FileUsageProbe.cs`
- Testes: `Domain.Tests/Classification/*`, `Domain.Tests/Risk/*`, `Application.Tests/Classification/*`, `Infrastructure.Tests/Windows/FileUsageProbeTests.cs`

Modificados: `DiscoverySnapshot.cs` e `DiscoveryStage.cs` (sinais e candidatos), `ContextStage.cs` (novos candidatos), `ProtectionPolicy.cs` (só se a decisão 1 for aprovada), `ServiceCollectionExtensions.cs`, `CompositionRoot.cs`, `LayerDependencyTests.cs`.

## Critérios de aceitação

- **Nenhum indicador único**: teste de propriedade com combinações geradas de sinais. Todo item fora de "Outros" tem duas ou mais famílias de evidência; idade, extensão ou tamanho sozinhos sempre resultam em "Outros" com Baixa.
- **Proteção vence sempre**: para qualquer combinação, item protegido fica Bloqueado, sem confiança.
- **Risco só reduz**: acrescentar um fator de risco nunca aumenta a confiança (teste de propriedade).
- **Exemplos da spec viram testes**: temporário parado e sem processo → Alta; instalador antigo → Moderada; DLL em pasta de aplicação → protegida; arquivo grande de projeto antigo → Baixa; cache de app desinstalado → conforme a decisão 1.
- **App em execução**: o cache dele nunca passa de Baixa.
- **Explicação completa**: todo item tem ao menos uma evidência ou um fator, com texto não vazio. O mesmo resultado sai com os candidatos em qualquer ordem.
- **Datas**: futura, inválida ou de cópia recente (criação nova, modificação antiga) não conta como antiga.
- **Totais sem repetição**: a soma por categoria nunca passa do espaço ocupado pelos arquivos distintos.
- **Uso**: arquivo aberto por outro processo é detectado, em modo exclusivo e compartilhado; a consulta não impede outro processo de abrir ou apagar o arquivo; esgotado o limite, o item fica "não verificado".
- **Somente leitura**: comparação da sandbox antes e depois, e porta nova sem operação de escrita (teste de arquitetura).
- **Desempenho**: a coleta de sinais aumenta em no máximo 15% o tempo da varredura do teste de 1 milhão de itens, com memória ainda limitada.
- Build sem avisos e todos os testes verdes em 3 execuções.

## Decisões (suas)

1. **Cache de aplicação desinstalada.** A spec cita "potencialmente alta confiança", mas a Fase 05 não libera nada de app não reconhecido.
   - **(Recomendado) Liberar com no máximo Moderada**, como "Órfãos": só em padrões de cache do catálogo, só se a lista de aplicações foi lida por completo e nenhum processo do app existe. `neverTouch` e os nomes persistentes continuam vencendo. O limite existe porque um app portátil não aparece como instalado.
   - Manter protegido, como hoje.
2. **Instaladores `.exe`.** Hoje todo `.exe` é protegido em qualquer lugar.
   - **(Recomendado) Manter protegidos** e classificar só `.msi`, `.msix` e `.iso`. Um `.exe` em Downloads pode ser um programa portátil em uso, e o nome não prova o contrário. Custo: muitos instaladores aparecerão só como protegidos.
   - Abrir exceção para `.exe` diretamente em Downloads, com nome de instalador, parado há 365 dias e sem processo aberto, no máximo Moderada.
3. **Limites padrão**: recente 30 dias, antigo 365 dias, temporário 7 dias, volumoso 500 MB.
   - **(Recomendado) Estes valores**, ajustáveis no código agora e na interface depois.
   - Outros valores, se preferir.

## Riscos

| Risco | Mitigação |
|---|---|
| Confiança Alta em algo útil | Só Temporários e Cache com regra verificada chegam a Alta; risco só reduz; nada é selecionado nem removido nesta fase |
| Famílias que na prática medem o mesmo sinal | Famílias fixas no código; extensão e nome são a mesma família; teste de propriedade |
| Datas enganosas (cópia, extração de zip, relógio errado) | Usa a data mais recente; data futura conta como recente; idade nunca basta |
| Consulta de uso lenta | Limite de tempo; só para finalistas; o que sobra fica no máximo em Moderada |
| Arquivo passa a ser usado depois da análise | O resultado é uma foto; a Fase 09 revalida tudo antes de mover |
| `FileProcessIdsUsingFileInformation` falha em algum volume (ex.: rede) | Falha vira "uso não verificado", nunca "livre" |
| Mudança entre a varredura e a medição do cache | Vale a segunda leitura; diferenças não geram erro |
| Projeto sem marcador conhecido é visto como pasta abandonada | Pasta abandonada é sempre Baixa e só informativa |
