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

## O que fica no computador

| Onde | O quê |
|---|---|
| `%LOCALAPPDATA%\WithK` | Resumo da última análise, registros das operações e logs de diagnóstico (14 dias) |
| `<unidade>\.withk\quarantine` | Arquivos que você mandou para a quarentena |
| `%TEMP%\.net\WithK` | Cinco bibliotecas do .NET, cerca de 8 MB, que o programa extrai ao abrir e refaz se sumirem |

## Atualizar

1. Feche o WithK. Se houver uma operação em andamento, ele espera o arquivo atual terminar.
2. Substitua o `WithK.exe` pelo novo.

Histórico e quarentena continuam, porque ficam fora do programa.

## Remover

1. **Antes, abra o Histórico** e devolva ou exclua o que estiver na quarentena.
2. Feche o WithK e apague o `WithK.exe`.
3. Se quiser, apague também `%LOCALAPPDATA%\WithK` e `%TEMP%\.net\WithK`.

Se você apagou o programa e esqueceu algo na quarentena, nada se perdeu: abra o WithK de novo e devolva pelo Histórico. **Não apague `%LOCALAPPDATA%\WithK` nem `.withk` enquanto houver arquivos guardados.** A primeira pasta tem os registros usados para devolvê-los, e a segunda tem os próprios arquivos.
