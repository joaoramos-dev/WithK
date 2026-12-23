# WithK — Fase 12: Build, empacotamento e distribuição

Status: **aprovado em 23/12/2026**, e depois simplificado com você no mesmo dia: um único `WithK.exe`, com o .NET dentro e **sem instalador**. Implementado em 23/12/2026.

## Objetivo

Entregar o WithK em um arquivo só, que abre em qualquer Windows de 64 bits compatível sem instalar nada, sem administrador e sem internet, e sem nunca pôr em risco os arquivos da quarentena. As regras de análise e de remoção não mudam.

## Situação medida antes

| Ponto | Situação |
|---|---|
| Versão | 0.2.0, sem marcação no Git |
| Ícone | Não há; o Windows mostra o genérico |
| Duas janelas ao mesmo tempo | O app deixa abrir. Uma trava já impede duas operações juntas, mas nada impede atualizar o programa com ele aberto |
| Publicação sem o .NET incluído | 15 arquivos, 1,4 MB |
| Arquivos do .NET 10 a incluir | cerca de 171 MB instalados (soma dos pacotes oficiais) |
| .NET 10 instalado no Windows desta máquina | Não: só as versões 6 e 8. Sem o .NET incluído, o WithK não abriria aqui fora do ambiente de desenvolvimento |
| Certificado de assinatura | Nenhum |
| Criador de instalador | Nenhum. O `signtool`, que assina, já existe |

## Passos

1. **Publicação reproduzível**
   - Um comando, `release.ps1`, faz tudo: confere se não há mudança pendente no Git, compila em Release, roda todos os testes, publica, testa o arquivo publicado e grava o SHA-256.
   - Se um teste falhar, nada é gerado.
   - As versões exatas dos pacotes ficam travadas em arquivo, inclusive as indiretas. Um pacote diferente do esperado interrompe a geração.
   - Só para Windows de 64 bits (x64).
   - Sem reduzir o .NET por remoção de partes não usadas (*trimming*), que pode quebrar aplicações WPF.
2. **Identidade do programa**
   - Versão 1.0.0, igual no app, no executável e no Git.
   - Ícone próprio, a partir do "K" que já aparece no app, nos tamanhos de 16 a 256 pixels.
   - Avisos de licença dos componentes de terceiros.
3. **Uma janela só**
   - Abrir o WithK de novo traz para a frente a janela já aberta, do mesmo usuário.
4. **Verificação do que será entregue**
   - Conferência com o antivírus do Windows, na própria máquina.
   - O arquivo publicado precisa abrir sem usar o .NET de `E:\dotnet`.
5. **Documentação**: guia de uso, atualização e remoção, como gerar uma versão nova e README.

## Arquivos

Criados:
- `release.ps1`
- `src/WithK.App/Assets/WithK.ico`
- `src/WithK.App/Services/SingleInstance.cs`
- `THIRD-PARTY-NOTICES.txt`, `docs/uso.md`, `docs/gerar-versao.md`
- `packages.lock.json` em cada projeto
- Testes: `SingleInstanceTests`, `ReleaseTests` e `tools/test-release.ps1`, que testa o arquivo publicado

Modificados:
- `Directory.Build.props`, `WithK.App.csproj`, `App.xaml.cs`, `ShellWindow.xaml.cs`, README, `docs/fase-11-seguranca.md`

`FileHolder`, `RemovalExecutor`, `OperationRecovery` e `QuarantinePurger` não mudam. Se algo exigir mudar o comportamento de mover ou excluir, eu paro e apresento antes.

## Critérios de aceitação

- Um comando gera o `WithK.exe` e o SHA-256 a partir de um commit limpo, sem avisos e com todos os testes verdes.
- O app abre sem o .NET 10 no Windows, sem pedir administrador e sem internet.
- Uma segunda abertura mostra a janela existente em até 1 s. Dez aberturas simultâneas resultam em uma janela.
- O app abre em até 3 s, na melhor de cinco medições com a máquina livre.
- O pacote não contém arquivos de teste, código-fonte, símbolos de depuração, caminhos desta máquina nem dados pessoais.
- Nenhuma detecção pelo antivírus do Windows.
- As DLLs que o programa extrai para a pasta temporária ficam protegidas na análise do próprio WithK.

## Decisões (suas)

1. **Para quem é a versão 1.0**: uso próprio e pessoas próximas, sem assinatura digital por enquanto. Em outros computadores, o Windows deve mostrar um aviso de programa desconhecido, e alguns podem bloquear.
2. **.NET**: vai dentro do programa. As correções de segurança do .NET só chegam com uma versão nova do WithK.
3. **Formato**: um único `WithK.exe`, sem instalador e sem Inno Setup. Se o antivírus acusasse algo ou a abertura passasse de 3 s, a saída seria um ZIP; nenhum dos dois aconteceu.
4. **GitHub**: o `.exe` entra como anexo da versão, em Releases, e não no meio do código. O repositório será público, por escolha sua. Criá-lo e publicar dependem do seu OK final.

Para divulgação ao público em geral, valeria rever as decisões 1 e 3. Segundo a Microsoft, um certificado OV custa de US$ 150 a 300 por ano e os avisos continuam até o programa ganhar reputação; a Microsoft Store assina de graça, mas exige outro formato de pacote.

## Riscos

| Risco | Mitigação |
|---|---|
| Apagar o programa e esquecer arquivos na quarentena | Quarentena e registros ficam fora do arquivo: baixar o WithK de novo permite devolvê-los |
| Antivírus desconfiar de um programa sem assinatura | Conferência local em cada versão e SHA-256 publicado junto |
| Falha de segurança no .NET incluído | `docs/gerar-versao.md` traz a conferência de pacotes vulneráveis antes de cada versão |
| Máquina ocupada durante medições e testes | Partes leves e em baixa prioridade; medições de tempo só com a máquina livre |
| Só há esta máquina para testar | O limite fica documentado. O Windows Sandbox não está ativado, e não vou ativá-lo |

## Fora desta fase

Instalador, atualização automática (exigiria acesso à internet, que o app não tem), publicação em loja ou site, compra de certificado, versão para ARM64, outros idiomas e qualquer função nova. Nada será publicado nem enviado para fora desta máquina.

## Resultados

Medidos em 23/12/2026, com `release.ps1` e `tools/test-release.ps1`.

| Critério | Resultado |
|---|---|
| Testes em Release | 644 aprovados, 4 ignorados por padrão (3 de link simbólico e o de 1 milhão de itens), nenhum aviso |
| Pacotes com falha de segurança conhecida | Nenhum |
| Geração repetida do mesmo commit | Mesmo SHA-256 |
| Tamanho | 65,0 MB, com o .NET dentro |
| Abertura (3 s) | 0,93 s na melhor de cinco; 1,2 a 1,8 s na primeira, que extrai 5 DLLs (7,8 MB) |
| Sem o .NET da máquina | Cumprido, em uma pasta com espaço e acento no nome |
| Dez aberturas simultâneas | Uma janela |
| Abrir de novo com a janela minimizada (1 s) | Restaurada em 0,4 a 0,6 s |
| Antivírus do Windows | Nenhuma detecção |
| Dados desta máquina no programa | Nenhum: pasta do projeto, usuário e nome do computador não aparecem nas partes do WithK |
| DLLs extraídas | Protegidas: a análise nunca sugere arquivos `.dll`. Se outra ferramenta as apagar, o programa as refaz |

### Desvios

- Sem instalador, conforme a decisão 3.
- A primeira geração parou: o teste da quarentena com 100 mil arquivos levou 2,28 s, com limite de 2 s. Repetido três vezes com a máquina livre, levou de 1,01 a 1,06 s. O limite foi mantido, e a geração foi refeita desde o começo.
- A segunda passou, mas a publicação acrescentou um pacote de compilação da Microsoft (`ILLink.Tasks`) às listas travadas. Agora a compilação comum e a publicação usam a mesma lista, a publicação também recusa diferenças, e `release.ps1` para se algum arquivo do repositório mudar. A versão foi gerada de novo.
- Se o WithK já estiver aberto como administrador, o Windows não deixa uma segunda abertura comum chamar aquela janela. Nesse caso, o app explica isso em uma mensagem. Esse caso não foi testado, porque exige administrador.
- A cópia extraída e os testes ficaram só nesta máquina, com Windows 11. O Windows 10 não foi testado.

## Fontes

- [Opções de assinatura de código, Microsoft Learn](https://learn.microsoft.com/pt-br/windows/apps/package-and-deploy/code-signing-options)
