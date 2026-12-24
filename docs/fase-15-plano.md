# WithK — Fase 15: assinatura digital

Status: **Parte 1 implementada**, com a licença MIT. A Parte 2 aguarda uso comprovado do programa. Os [resultados](#resultados-da-parte-1) estão no fim.

## Objetivo

Publicar o `WithK.exe` assinado, para o Windows mostrar quem o publicou e perceber qualquer alteração no arquivo.

A assinatura não tira o aviso do SmartScreen de imediato. Ele diminui à medida que o programa ganha reputação, com qualquer certificado.

## O que a conferência mostrou

Condições lidas em 24/12/2026, no site da SignPath Foundation.

| Exigência da SignPath | Situação do WithK |
|---|---|
| Licença de código aberto aprovada pela OSI | **Falta.** O repositório é público, mas não tem licença |
| Mostrar que o projeto é usado ou confiável: notícias, downloads, discussões | **Falta, e é o maior obstáculo.** O repositório foi criado em 23/12/2026, não tem estrelas e tem de 2 a 4 downloads por versão, parte deles das nossas conferências |
| Gerar em máquinas do GitHub, a partir do código publicado | **Falta.** Hoje o arquivo é gerado neste computador |
| Política de assinatura na página do projeto | **Falta** |
| Política de privacidade | **Falta** como página própria. O comportamento já está descrito no guia de uso |
| Verificação em duas etapas no GitHub e na SignPath | **A confirmar por você** |
| Nenhuma parte proprietária, exceto bibliotecas de sistema | **Dúvida.** Veja abaixo |
| Já publicado, documentado e mantido | Atendido |
| Nome e versão preenchidos no arquivo | Atendido. O número do commit junto da versão pode precisar sair |

**Partes da Microsoft.** O `WithK.exe` leva o .NET dentro. Quase tudo nele é MIT, mas a Microsoft distribui algumas partes sob licenças próprias: o motor do .NET em programas de arquivo único, três bibliotecas do WPF e a `D3DCompiler_47_cor3.dll`. A SignPath aceita "bibliotecas de sistema", e não encontrei uma resposta dela sobre este caso. É preciso perguntar.

O `THIRD-PARTY-NOTICES.txt` apresenta o .NET só como MIT. Ele precisa citar essas partes, com ou sem assinatura.

## Caminho proposto

A inscrição na SignPath hoje tem boa chance de ser recusada, por falta de uso comprovado. Por isso a fase tem duas partes. A primeira vale a pena de qualquer forma, e a segunda depende de resposta externa.

### Parte 1: preparar o projeto

1. **Licença.** Arquivo `LICENSE`, menção no README e correção do `THIRD-PARTY-NOTICES.txt`.
2. **Prova no GitHub Actions, antes do resto.** Rodar a compilação e todos os testes em uma máquina do GitHub. É grátis em repositório público. Pontos a verificar:
   - As máquinas do GitHub rodam como administrador, e o WithK é testado como usuário comum.
   - Os testes abrem janelas e medem tempo. Lá são 4 processadores e 16 GB de memória.
   - O antivírus pode estar desligado. Nesse caso, a conferência continua neste computador.
   - Nenhum teste é removido nem afrouxado para passar. Se algum não puder rodar lá, eu mostro qual e por quê, e ele continua obrigatório aqui.
3. **Geração da versão no GitHub.** Uma marca `v*` gera o `WithK.exe`, testa e cria um **rascunho** de versão. Publicar continua sendo um clique seu.
   - As ações de terceiros ficam presas a um commit exato, com o mínimo de permissões.
   - Pedidos de alteração feitos por outras pessoas não acessam segredos nem geram versões.
4. **Páginas.** `docs/privacidade.md` e `docs/assinatura.md`, com quem aprova cada versão. Os textos só dirão que o programa é assinado quando for verdade.

### Parte 2: assinar

1. **Você** pergunta à SignPath sobre as partes da Microsoft e envia a inscrição quando houver uso para mostrar. Eu deixo os textos prontos. O formulário pede nome, e-mail e um captcha.
2. Aprovado, **você** cria a chave de envio e a guarda nos segredos do GitHub. Ela não passa por esta conversa nem pelo repositório.
3. Eu ligo a assinatura: gerar, assinar, **testar o arquivo já assinado**, calcular o SHA-256 e criar o rascunho.
4. A geração falha se a assinatura não for válida, se não tiver carimbo de tempo ou se o editor não for o esperado. Nunca publica um arquivo sem assinatura por engano.
5. **Você** aprova cada assinatura no site da SignPath.

### Plano B: Certum

Certificado para código aberto, na nuvem, por € 49 (preço visto em 24/12/2026; confirme a validade antes de comprar). Também precisa da licença da Parte 1. A assinatura é feita neste computador, com o `signtool`, e não depende do GitHub Actions nem de aprovação da SignPath.

O certificado sai em seu nome, que fica visível para quem baixar, e a Certum confere sua identidade. A compra e o envio de documentos são só seus.

## Critérios de aceitação

- O comportamento do programa não muda: nenhuma regra de análise, proteção ou remoção é alterada.
- Todos os testes que hoje são obrigatórios continuam obrigatórios.
- O arquivo assinado passa por todas as conferências do `tools/test-release.ps1`.
- `Get-AuthenticodeSignature` responde `Valid`, com carimbo de tempo. Alterar um byte do arquivo faz a conferência falhar.
- Nenhuma chave, senha ou dado pessoal no repositório ou nos registros da geração.
- `release.ps1` continua funcionando neste computador.

## Decisões (suas)

1. **Licença do código.**
   - **(Recomendado) MIT.** Curta e conhecida. Qualquer pessoa pode usar, modificar e vender, mantendo o aviso de autoria.
   - GPL v3. Quem distribuir uma versão modificada precisa publicar o código dela.
   - Nos dois casos, a permissão dada para uma versão publicada não pode ser retirada depois.
2. **Quando assinar.**
   - **(Recomendado) Fazer a Parte 1 agora e tentar a SignPath quando houver uso.** Sem custo. O programa segue sem assinatura até lá, com o SHA-256 para conferência.
   - Fazer a licença e ir direto para o Certum. Assina antes, com custo e com o seu nome no certificado.

## Riscos

| Risco | Mitigação |
|---|---|
| A SignPath recusar | A Parte 1 continua útil, e o Certum é o plano B |
| Os testes não funcionarem nas máquinas do GitHub | Prova na etapa 2, antes de investir no resto |
| Partes da Microsoft não serem aceitas | Perguntar antes. A alternativa seria exigir o .NET instalado, o que piora a instalação e só seria feito com seu acordo |
| Alguém usar a geração automática para assinar outro código | Segredos fora dos pedidos externos, aprovação manual e permissões mínimas |
| O certificado da SignPath mostrar "SignPath Foundation", e não WithK | Explicar no README e no guia de uso |

## Fora desta fase

- Microsoft Store, instalador e atualização automática.
- Mudanças nas funções do programa.
- Assinar as versões já publicadas.

O envio ao GitHub, a publicação de versões, a inscrição e qualquer compra dependem de um pedido seu.

## Fontes

- [Condições da SignPath Foundation](https://signpath.org/terms) e [formulário de inscrição](https://signpath.org/apply)
- [SignPath com GitHub Actions](https://docs.signpath.io/trusted-build-systems/github)
- [Máquinas do GitHub Actions](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)
- [Licenças do .NET no Windows](https://github.com/dotnet/core/blob/main/license-information-windows.md)
- [Opções de assinatura, Microsoft Learn](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- [Certum Open Source Code Signing na nuvem](https://shop.certum.eu/open-source-code-signing-on-simplysign.html)

## Resultados da Parte 1

Medidos em 24/12/2026.

| Item | Resultado |
|---|---|
| Testes neste computador | 861 aprovados, 4 ignorados por padrão |
| Testes no GitHub | 865 aprovados, 1 ignorado por padrão, em cerca de 4 minutos. Lá também rodam os 4 testes de links simbólicos, que aqui dependem do modo desenvolvedor |
| Geração do `WithK.exe` no GitHub | Todas as conferências do `tools/test-release.ps1` passaram, incluindo o antivírus e a abertura das janelas |

### Desvios e observações

- Dois testes falharam na primeira execução no GitHub, e só os testes mudaram. Um supunha uma tela maior que 1024×768. O outro media a memória antes de o .NET soltar os vetores que guarda para reutilizar. O limite de 10% continua o mesmo, e um vazamento de 0,6 MB por análise, plantado para conferir, ainda reprova.

### Não verificado

- O `versao.yml` completo, com a marca e a criação do rascunho. Só a próxima versão vai mostrar. Se falhar, nenhuma versão é publicada.
- Se a SignPath aceita as partes da Microsoft que vão dentro do programa.
