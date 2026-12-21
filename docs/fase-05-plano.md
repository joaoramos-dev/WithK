# WithK — Fase 05: Reconhecimento de aplicações e proteção

Status: **implementada em 21/12/2026, aguardando sua validação**. Aprovada com as recomendações: entrar no OneDrive e proteger tudo, proteger configurações em qualquer lugar, catálogo inicial do passo 3. Resultado: build sem avisos e 251 testes verdes em 3 execuções seguidas (114 de Domain, 34 de Application, 6 de arquitetura, 97 de Infrastructure). 2 testes continuam ignorados por padrão (1 milhão de itens e symlink).

**Defeito encontrado e corrigido (Fases 03 e 04).** O Windows disfarça placeholders de nuvem como arquivos comuns para processos .NET (`PHCM_DISGUISE_PLACEHOLDER`): sem tag de reparse e sem atributos de recall. Por isso, a regra "nunca ler placeholder" não reconhecia arquivos reais que estão só na nuvem, e um hash poderia disparar o download. Os testes antigos não pegavam o problema porque simulavam o placeholder com o atributo `Offline`. Agora a Infrastructure chama `RtlSetProcessPlaceholderCompatibilityMode` antes de qualquer leitura e se recusa a analisar se não conseguir. O teste usa um arquivo realmente desidratado pela Cloud Files API e confirma que ele continua só na nuvem depois da análise.

Verificado nesta máquina, só leitura, em 6 pastas de AppData (127 mil arquivos): contexto e avaliação em 422 ms, 281 registros de aplicações, 9 regras reconhecidas e nenhuma recusada.

Desvios do plano:
- `Unknown` não existe como veredito: o que não pôde ser lido fica em `SystemSnapshot.Gaps`, e caminho não verificável é protegido (`path-safety`).
- As regras ficam em uma única classe, `ProtectionPolicy`, em ordem fixa, em vez de um arquivo por regra. `PathScope` foi para o Domain.
- `Profile*` saiu da lista de nomes persistentes: pastas de perfil contêm os caches do Chrome e do Firefox. Os dados dentro delas continuam protegidos pelos outros nomes, pelos tipos e pela regra padrão de AppData.
- Pasta ampla demais (raiz, perfil, Downloads) como `InstallLocation` é ignorada. Um processo que roda de uma pasta assim protege só o próprio executável.
- `%TEMP%` só é liberado se a pasta se chamar `Temp` ou `Tmp`, para uma variável mal configurada não liberar uma pasta comum.
- Proteções acrescentadas: perfis de outros usuários, `Program Files` e `Windows` em outras unidades, e o destino real de instalações que ficam atrás de junction ou nome curto (8.3).
- Os testes do catálogo ficam em um arquivo só, `CatalogRulesTests`, com um caso de "libera" e um de "não libera" por regra. Um teste falha se uma regra nova não tiver caso.

Limitações conhecidas:
- O cache do Spotify (`Data`) foi confirmado só por relatos de fórum, e o do Yarn não foi confirmado em documentação. Nenhum dos dois existe nesta máquina para conferir.
- Pastas do Google Drive e do iCloud são reconhecidas pelos nomes usuais; uma pasta espelhada em outro local não é detectada.
- `CacheArea.Total` inclui arquivos protegidos individualmente: é um limite superior, não o espaço recuperável.


Objetivo: para cada arquivo encontrado, responder **"isto pode ser removido algum dia?"**, antes de qualquer classificação. O resultado é uma **decisão de proteção explicável**: protegido (nunca selecionável, com o motivo) ou elegível para análise (Fases 06+). A camada também reconhece, de forma verificável, a qual aplicação pertence cada área de AppData. Nesta fase não há classificação de categoria (Fase 06), recomendação (Fase 08) nem remoção (Fase 09).

Princípio: **na dúvida, proteger.** Proteção sempre vence. Uma regra de cache só libera um caminho se nenhuma regra de proteção o bloquear (spec §4.3: "somente quando houver regras verificáveis para aquela aplicação e quando não existir risco de remover dados persistentes").

## Passos

1. **Contexto do sistema (somente leitura)**, em `Application/Abstractions/ISystemContextProvider` e `Infrastructure/System/`. Capturado uma vez por análise, como foto imutável `SystemSnapshot`:
   - **Áreas do Windows**: `%WINDIR%`, `Program Files` (x64 e x86), `ProgramData`, `System Volume Information`, `$Recycle.Bin`, `Recovery`, `PerfLogs`, arquivos de paginação e hibernação (`pagefile.sys`, `hiberfil.sys`, `swapfile.sys`) e a própria pasta do WithK (`%LOCALAPPDATA%\WithK` e `<volume>\.withk`). Os caminhos vêm de `Environment.GetFolderPath` e `SHGetKnownFolderPath`, nunca escritos à mão.
   - **Aplicações instaladas**: chaves `Uninstall` (HKLM e HKCU, visões de 32 e 64 bits), com nome, fabricante, `InstallLocation` e a pasta deduzida de `DisplayIcon`/`UninstallString`. Também os pacotes AppX/MSIX: nome da família e pasta em `%LOCALAPPDATA%\Packages`.
   - **Processos em execução**: caminho do executável, quando o acesso permitir, e nome.
   - **Serviços**: `ImagePath` de `HKLM\SYSTEM\CurrentControlSet\Services`.
   - **Pastas de sincronização**, quando detectáveis: raízes do OneDrive (`HKCU\Software\Microsoft\OneDrive\Accounts\*\UserFolder`), Dropbox (`info.json`), Google Drive e iCloud.
   - Tudo isso é só lido; nada é escrito no registro nem em disco. Itens sem permissão ficam como "desconhecidos", nunca como "ausentes".
2. **Regras de proteção no Domain** (`Domain/Protection/`), puras e testáveis com um `SystemSnapshot` sintético. Cada regra devolve um `ProtectionVerdict`: `Protected(motivo, regra)`, `Eligible` ou `Unknown`. A primeira regra que protege vence, e `Unknown` vira **protegido** no final.

   | Regra | Protege | Origem na spec |
   |---|---|---|
   | `SystemAreaRule` | Tudo dentro das áreas do Windows e da própria pasta do WithK | §4.4 "Remover arquivos do sistema" |
   | `SystemFileRule` | Atributo `System`, arquivos de paginação e hibernação | §4.4 |
   | `InstalledAppRule` | Tudo dentro do `InstallLocation`, ou da pasta deduzida, de cada app instalado | §4.4 "Desinstalar aplicações", "Excluir pastas inteiras de aplicações" |
   | `RunningAppRule` | Pasta de cada processo em execução e de cada serviço | §4.4 "Remover arquivos em uso" |
   | `SyncFolderRule` | Tudo dentro de pastas de sincronização, e qualquer placeholder | §4.3 "Arquivos de sincronização" |
   | `SensitiveTypeRule` | Binários (`.exe`, `.dll`, `.sys`…), dados de app (`.db`, `.sqlite`, `.pst`, `.ost`…), credenciais e chaves (`.kdbx`, `.pfx`, `.pem`, `.key`…), configurações (`.ini`, `.config`, `.json`, `.xml`, `.reg`…) | §4.3, lista "nunca excluir" |
   | `PersistentAppDataRule` | Em AppData, nomes que indicam dados persistentes: `Preferences`, `Settings`, `Profile*`, `Extensions`, `Plugins`, `Sessions`, `Cookies`, `Login Data`, `Local Storage`, `IndexedDB`, `databases`, `Projects`… | §4.3 |
   | `AppDataDefaultRule` | Todo o resto de AppData **sem regra de aplicação verificável** | §4.3 "somente quando houver regras verificáveis" |
   | `UserDocumentsRule` | Não protege, mas marca Documentos, Imagens, Área de Trabalho etc. como "dados do usuário" para a Fase 06 (risco alto, nunca sugeridos automaticamente) | §4 |

3. **Catálogo declarativo de aplicações** (`rules/apps/*.json`, copiado para a saída e validado na inicialização):
   - Formato da Fase 01: `app`, `match` (`installed`, `process`, `package`), `caches` (padrões de caminho com `%LOCALAPPDATA%` e similares, e `*` valendo um segmento), `neverTouch` (padrões que sempre vencem) e `version`.
   - Uma regra só vale se o app for **reconhecido**: instalado, pacote ou processo correspondente. Sem reconhecimento, a regra fica inerte.
   - Um caminho só fica `Eligible` por regra de cache se estiver dentro de um padrão `caches`, **e** fora de todos os `neverTouch`, **e** nenhuma regra de proteção do passo 2 o bloquear. A exceção é a `AppDataDefaultRule`, que é justamente o que a regra verificada libera.
   - O catálogo inicial é pequeno, com teste por regra: Chrome, Edge, Firefox, Discord, Spotify, Teams (novo), VS Code, caches de pacotes do usuário (npm, yarn, pip, NuGet) e os temporários do Windows do usuário (`%TEMP%`). Cada regra tem testes de "libera" e "não libera" com caminhos sintéticos.
   - O validador recusa padrões perigosos:
     - padrão que cobre a raiz de um perfil inteiro;
     - `**` sem âncora;
     - caminho fora de AppData e TEMP;
     - padrão `caches` que contenha um `neverTouch` do mesmo app ou nomes da lista "nunca excluir".
4. **Resolução de caminho segura** (porte revisado do `PathUtil` do protótipo):
   - Normalização com `Path.GetFullPath`, rejeitando `..`, fluxos alternativos (`arquivo:fluxo`), nomes de dispositivo (`CON`, `NUL`…) e prefixos `\\.\`.
   - Comparação por segmento, sem diferenciar maiúsculas (`PathScope`).
   - Uma regra nunca casa por meio de um link: o scanner já não segue links, e os padrões são avaliados sobre o caminho real enumerado.
5. **Pastas do OneDrive (pendência da Fase 03)**: a **tag de reparse** da pasta é lida pelo handle (`FileAttributeTagInfo`, que não dispara download).
   - Com tag de nuvem (`IO_REPARSE_TAG_CLOUD_*`), o scanner passa a **entrar** na pasta. Os arquivos dentro dela são listados, mas sempre ficam protegidos pela `SyncFolderRule`, e placeholders continuam nunca lidos. Assim o espaço do OneDrive aparece nos totais sem risco.
   - Junctions, symlinks e pontos de montagem continuam nunca seguidos.
6. **Etapa Context Analysis** (`Application/Pipeline/Context/ContextStage`): recebe o `DiscoverySnapshot` e o `FingerprintResult` e anota cada arquivo candidato com o `ProtectionVerdict` e, quando houver, o app dono. Candidatos são os maiores arquivos, os membros de grupos de duplicatas e os arquivos em caches reconhecidos. A saída é um `ContextResult`. Somente leitura.

## Arquivos

Criados:
- `src/WithK.Domain/Protection/{ProtectionVerdict,IProtectionRule,ProtectionPolicy,SystemSnapshot,InstalledApp,Rules/*}.cs`
- `src/WithK.Domain/Apps/{AppRule,AppRuleCatalog,PathPattern,AppRuleValidator}.cs`
- `src/WithK.Application/Abstractions/{ISystemContextProvider,IAppRuleSource}.cs`
- `src/WithK.Application/Pipeline/Context/{ContextStage,ContextResult}.cs`
- `src/WithK.Infrastructure/System/{SystemContextProvider,InstalledAppReader,ProcessReader,ServiceReader,SyncFolderReader}.cs`
- `src/WithK.Infrastructure/Apps/JsonAppRuleSource.cs`
- `rules/apps/*.json`
- Testes: `Domain.Tests/Protection/*`, `Domain.Tests/Apps/*` (um arquivo de teste por regra do catálogo), `Application.Tests/Context/*`, `Infrastructure.Tests/System/*`

Modificados: `FileSystemScanner.cs` e `NativeFile.cs` (tag de reparse de nuvem), `ServiceCollectionExtensions.cs`, `CompositionRoot.cs`, `WithK.Infrastructure.csproj` (copiar `rules/`), `LayerDependencyTests.cs`.

## Critérios de aceitação

- **Precedência**: um caminho dentro de um cache reconhecido, mas com sinal de dado persistente (ex.: `...\Cache\Login Data`, ou um `.db` dentro de `Cache`), fica protegido. Teste de propriedade: para todo caminho sintético, se alguma regra de proteção dispara, o veredito final é `Protected`.
- **Sem regra, sem liberação**: qualquer caminho em AppData de app sem regra verificada fica protegido, com o motivo "sem regra verificável".
- **App não reconhecido**: a regra de cache de um app que não está instalado nem em execução não libera nada.
- **Pastas inteiras**: nenhuma regra torna elegível a raiz de uma pasta de aplicação, de AppData ou de perfil; só o conteúdo de padrões de cache.
- **Traversal e nomes perigosos**: `..`, fluxos alternativos, nomes de dispositivo e `\\.\` ficam protegidos.
- **Junction**: um caminho que chega a uma área do sistema por junction nunca é avaliado como fora dela. Há teste de regressão com junction para uma pasta "sistema" sintética.
- **ACL restrita**: pasta sem permissão fica `Unknown`, portanto protegida, e não interrompe a análise.
- **OneDrive**: uma pasta com tag de nuvem é listada, seus arquivos aparecem nos totais, todos protegidos pela `SyncFolderRule`, e nenhum é aberto para leitura. O teste usa um provedor sintético (`cfapi`) se o ambiente permitir; senão, testa a decisão sobre a tag isoladamente e registra a limitação.
- **Catálogo**: todas as regras passam no validador, cada uma tem testes de "libera" e "não libera", e o validador recusa os padrões perigosos listados.
- **Contexto real**: em teste de integração que não depende de conteúdo específico, o provedor captura ao menos `%WINDIR%`, `Program Files`, 1 app instalado e o próprio processo de teste, sem exceção e sem elevação.
- Build sem avisos, todos os testes verdes e portas novas só de leitura (teste de arquitetura).

## Decisões (suas)

1. **Pastas do OneDrive**:
   - **(Recomendado) Entrar e proteger**: a pasta com tag de nuvem é listada, sem leitura de conteúdo, o espaço aparece nos totais e tudo fica protegido. Ajuda a explicar "onde está o meu espaço" sem risco.
   - Não entrar: mantém o comportamento atual, com o OneDrive fora dos totais.
2. **Configurações (`.json`, `.xml`, `.ini`, `.config`) fora de AppData**, por exemplo em Downloads:
   - **(Recomendado) Proteger sempre**, como na lista "nunca excluir" da spec. Gera alguns falsos protegidos, mas nunca apaga configuração.
   - Proteger só dentro de pastas de aplicações e AppData.
3. **Catálogo inicial**: os itens listados no passo 3. Outros apps entram depois, sempre com testes. Se quiser incluir algum que você usa, diga agora.

## Riscos

| Risco | Mitigação |
|---|---|
| Regra de cache errada libera dados persistentes | `neverTouch` e regras de proteção sempre vencem; validador do catálogo; teste por regra; regras só ativas com app reconhecido |
| Catálogo desatualizado (app muda a estrutura) | Na dúvida, protege; `version` por regra; regras inertes sem reconhecimento |
| Registro com caminhos malformados ou variáveis não expandidas | Expansão controlada, normalização e descarte do que não for caminho absoluto válido |
| Processos elevados sem acesso ao caminho do executável | Fica só o nome; pasta desconhecida não libera nada |
| Muitos apps e processos deixam a avaliação lenta | Foto única por análise; índice de prefixos por segmento; avaliação só dos candidatos |
| Listar dentro do OneDrive dispara download | Só listagem, sem abrir arquivos; placeholders nunca lidos; teste específico |
| Falsos protegidos demais | Preferível a falso positivo (spec §12); a Fase 06 explica o motivo de cada proteção |
