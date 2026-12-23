# Revisão da elegibilidade e da confiança

Motivo: em uma unidade `C:` quase cheia, a análise lia 232 GB e sugeria só 1,95 GB. A medição foi feita com as etapas reais de varredura, proteção e classificação, apenas lendo.

## O que segurava o espaço

| Causa | Medido |
|---|---|
| Itens de `%TEMP%` com menos de 7 dias ficavam em confiança baixa, mesmo sem nenhum programa usando | 93 perfis descartáveis de navegador, 27,8 GB; 4 em uso |
| Só 12 aplicações tinham regra, e o resto de AppData é protegido por padrão | Vários caches de navegador embutido, shaders e despejos de falhas |
| Qualquer `node.exe` aberto contava como npm em execução | 2,3 GB |

A cobertura da análise e a leitura da lista de aplicações foram conferidas e não eram o problema.

## O que mudou

1. **Perfis descartáveis.** Pastas que o Puppeteer e o Playwright criam em `%TEMP%` são sugeridas, com confiança moderada, se quatro condições valem juntas: nome exato da ferramenta, local, 24 horas sem atividade e nenhum programa aberto usando a pasta. As outras pastas de `%TEMP%` continuam esperando 7 dias.
2. **Uso por processo.** A análise lê os argumentos dos processos e guarda só a pasta de perfil e o nome de scripts. O resto é descartado na leitura, porque pode ter senhas. Se um navegador aberto não deixa ler os argumentos, nenhum perfil descartável é sugerido. A conferência é repetida na revisão e antes de mover.
3. **Regras novas.** Todas têm `reviewFirst`: nunca passam de confiança moderada. Regras com `diagnostics` tratam despejos de falhas como resíduo, e não como cache.
4. **npm.** Só `npm-cli.js` conta como npm em execução. O `npx` fica aberto enquanto a ferramenta que ele iniciou funciona, então ele não conta. Se um `npx` estiver baixando algo no mesmo instante, os arquivos abertos seguram a pasta, e o que faltar é baixado de novo.
5. **"Grande, mas não sugerido".** A visão geral mostra os maiores locais protegidos, com o motivo e o caminho oficial para liberar espaço. É só informação: não há ação sobre eles.

## O que ficou de fora de propósito

- **`_npx`, cache do uv e cache do Yarn 1.** Eles guardam pacotes inteiros. Como `.json`, `.dll` e `.exe` são sempre protegidos, sairia só uma parte, e a ferramenta continuaria usando um pacote quebrado. A regra do Yarn, que existia desde a Fase 05, foi retirada por isso.
- **Service Worker, cookies, sessões e `Local Storage`.** Continuam protegidos em qualquer aplicação.
- **Pastas do Windows, Program Files e ProgramData.** Continuam intocadas.

## Resultado

Mesma unidade, mesma medição, sem a busca de duplicados: de 1,95 GB para **19,38 GB** sugeridos. Os 4 perfis em uso não foram sugeridos, e nenhum item das regras novas ficou em confiança alta. Caches de programas abertos (Opera GX, Steam, Edge, Spotify e outros) continuaram de fora.

## Depois da 1.2.0

- **Perfis descartáveis têm um grupo seguro próprio.** Só entram perfis de confiança moderada, parados há mais de 24 horas e fora da lista de pastas que os navegadores abertos usam. A análise não procura arquivos abertos dentro deles. A revisão confere cada arquivo antes de liberar a confirmação.
- **A lista abre pelo que pode sair**, e não mais pelos maiores itens. Dentro de cada recomendação, a ordem continua do maior para o menor.
- **Programas são conferidos também no meio de uma pasta.** Se a aplicação abrir durante a operação, o WithK percebe em até 30 segundos, no próximo arquivo, e o resto da pasta fica no lugar. O que já saiu pode ser desfeito.
