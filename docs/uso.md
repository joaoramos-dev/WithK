# Usar, atualizar e remover o WithK

## Abrir

Baixe o `WithK.exe` em [Releases](https://github.com/joaoramos-dev/WithK/releases), coloque-o em uma pasta sua e abra. Não há instalação, e ele não precisa de administrador nem de internet. Funciona em Windows 10 e 11 de 64 bits e foi testado só no Windows 11.

- **Aviso de programa desconhecido.** O programa ainda não tem assinatura digital, então o Windows pode avisar ao abrir. Antes de seguir, confira se o arquivo é o original:

  ```powershell
  Get-FileHash .\WithK.exe -Algorithm SHA256
  ```

  O resultado precisa ser igual ao do arquivo `WithK.exe.sha256`, publicado com a versão. Maiúsculas e minúsculas não importam. Se for diferente, não abra.
- **Atalho.** Clique com o botão direito no `WithK.exe` e fixe-o em Iniciar ou na barra de tarefas.
- **Uma janela só.** Abrir de novo traz para a frente a que já está aberta.

## Decidir o que vale a pena

Em **Resultados**, quatro informações ajudam a escolher. Nenhuma marca itens nem muda a recomendação.

- **Se o espaço volta.** Cada item recomendado diz "Não volta", "Volta com o uso" ou "Pode voltar", que é o caso de uma ferramenta que você continua usando. O filtro **Só o que não volta** mostra apenas os primeiros.
- **Quase liberado.** Soma o que ficou de fora só porque um programa estava aberto ou porque o item é recente demais. Feche o programa ou espere, e analise de novo. A nova análise confere tudo outra vez e pode chegar a outro resultado.
- **Ritmo dos perfis descartáveis.** Em **Grupos seguros**, mostra quantos surgiram em 24 horas e em 7 dias. Se um navegador está usando um deles, mostra também o programa que o abriu, quando o Windows permite confirmar.
- **Duplicados pequenos.** Os que têm menos de 1 MB e devem ficar aparecem em uma linha só. **Mostrar** abre todos.

## Copiar a lista para a sua IA

Serve para quem já usa uma IA por assinatura, no navegador ou em um aplicativo. Não precisa de chave, e a IA opcional pode ficar desligada.

1. Em **Resultados**, clique em **Copiar para a sua IA…** e leia o texto.
2. Clique em **Copiar** e cole na sua IA.

O texto tem só os itens recomendados, com caminho, tamanho, data, evidências e riscos. O nome do usuário e o do computador são trocados, mas o nome de um arquivo ou de uma pasta ainda pode revelar algo pessoal. O conteúdo dos arquivos nunca entra.

O WithK não envia o texto e não lê a resposta. Ele também pede ao Windows que não guarde o texto no histórico da área de transferência nem o mande a outros aparelhos. Outros programas que guardam o que você copia podem ignorar esse pedido.

## IA opcional

A IA explica o que um item provavelmente é e o que conferir antes de decidir. Ela vem desligada. Pode errar, e nada no WithK muda com a resposta.

1. Abra a página **IA (opcional)** e marque "Usar a IA nos detalhes dos itens".
2. Escolha o serviço:

   | Serviço | Do que precisa | O texto sai do computador? |
   |---|---|---|
   | Ollama | O Ollama aberto, com um modelo baixado por ele | Não, se o modelo roda aqui. Com um modelo na nuvem, o WithK avisa e pergunta antes. |
   | LM Studio | O servidor local dele ligado | O WithK não consegue confirmar, então pergunta antes. |
   | Claude | Chave de API do Claude Console | Sim, para a Anthropic. O uso é cobrado lá. |
   | Outro serviço | Endereço `https` compatível com o da OpenAI e a chave | Sim, para o endereço informado. |

   Planos de assinatura, como Claude Pro ou ChatGPT Plus, não servem aqui: é preciso uma chave de API. Com um plano, use [a cópia da lista](#copiar-a-lista-para-a-sua-ia).
3. Escolha o modelo e clique em **Testar**, que envia um item inventado.
4. Em **Resultados**, abra um item e clique em **Perguntar à IA**. Se o texto pode sair do computador, leia o que será enviado e clique em **Enviar** ou **Não enviar**.

O WithK envia o caminho, o tipo, o tamanho, a data, a categoria, as evidências e os riscos de um item por vez. Troca o nome do usuário e o do computador, mas o nome de um arquivo ou de uma pasta ainda pode revelar algo pessoal. Nunca envia o conteúdo dos arquivos, a lista de itens ou o histórico. O que o serviço faz com o texto depende das regras dele. O Claude Opus 5.6, por exemplo, exige que a Anthropic guarde os dados por 30 dias.

A chave fica no Gerenciador de Credenciais do Windows, e as respostas somem ao fechar o programa.

## O que fica no computador

| Onde | O quê |
|---|---|
| `%LOCALAPPDATA%\WithK` | Resumo da última análise, registros das operações, escolhas da IA (sem a chave) e logs de diagnóstico (14 dias) |
| `<unidade>\.withk\quarantine` | Arquivos que você mandou para a quarentena |
| Gerenciador de Credenciais do Windows | Chaves da IA, se você guardou alguma, com nomes que começam com `WithK/` |
| `%TEMP%\.net\WithK` | Cinco bibliotecas do .NET, cerca de 8 MB, que o programa extrai ao abrir e refaz se sumirem |

## Atualizar

1. Feche o WithK. Se houver uma operação em andamento, ele espera o arquivo atual terminar.
2. Substitua o `WithK.exe` pelo novo.

Histórico e quarentena continuam, porque ficam fora do programa.

## Remover

1. **Antes, abra o Histórico** e devolva ou exclua o que estiver na quarentena.
2. Se guardou uma chave da IA, use **Remover chave** na página IA.
3. Feche o WithK e apague o `WithK.exe`.
4. Se quiser, apague também `%LOCALAPPDATA%\WithK` e `%TEMP%\.net\WithK`.

Se você apagou o programa e esqueceu algo na quarentena, nada se perdeu: abra o WithK de novo e devolva pelo Histórico. **Não apague `%LOCALAPPDATA%\WithK` nem `.withk` enquanto houver arquivos guardados.** A primeira pasta tem os registros usados para devolvê-los, e a segunda tem os próprios arquivos.
