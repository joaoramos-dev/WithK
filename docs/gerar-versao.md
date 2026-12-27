# Gerar uma versão nova

1. Mude `<Version>` em `Directory.Build.props`.
2. Atualize o .NET para a última correção da versão 10: o SDK em `global.json` e os pacotes em `Directory.Packages.props`. O .NET vai dentro do programa, então as correções de segurança dele só chegam assim.
3. Confira se algum pacote tem falha conhecida (precisa de internet):

   ```powershell
   dotnet list WithK.slnx package --vulnerable --include-transitive
   ```

4. Se os pacotes mudaram, rode `.\build.ps1`, que atualiza os `packages.lock.json`, e revise a diferença. Confira também se `THIRD-PARTY-NOTICES.txt` continua correto.
5. Faça o commit. O `release.ps1` recusa mudanças pendentes, porque a versão precisa corresponder a um commit.
6. Feche o WithK, deixe a máquina livre e gere:

   ```powershell
   .\release.ps1
   ```

   Ele roda todos os testes em Release, publica e testa o arquivo publicado. Janelas do WithK abrem e fecham sozinhas no final. O resultado fica em `artifacts\release`: `WithK.exe`, `WithK.exe.sha256` e `THIRD-PARTY-NOTICES.txt`.
7. Marque a versão no Git, com o mesmo número de `Directory.Build.props`:

   ```powershell
   git tag -a v1.0.0 -m "WithK 1.0.0"
   ```

8. Envie a `master` e depois a marca. O GitHub Actions gera o programa de novo em uma máquina limpa, com os mesmos testes, e cria um **rascunho** com os três arquivos ([versao.yml](../.github/workflows/versao.yml)).
9. Baixe o `WithK.exe` do rascunho e confira o SHA-256. O arquivo do GitHub é o que vai ser publicado. O gerado aqui serve para conferir antes e tem outro SHA-256.
10. Escreva as novidades no rascunho e publique. O `.exe` não entra no repositório.

Para experimentar sem os testes e com mudanças pendentes, use `.\release.ps1 -Preview`, que grava em `artifacts\preview`. Não distribua esse arquivo.

## Pacote da Microsoft Store

A mesma marca também prova o pacote da loja em máquinas do GitHub ([loja.yml](../.github/workflows/loja.yml)). Se `store/identity.json` estiver preenchido, a execução guarda o artefato **WithK-loja**, pronto para enviar. O envio é manual e está em [loja.md](loja.md). Uma falha nessa parte não impede o rascunho do `WithK.exe`, mas o pacote não pode ser enviado.

## Assinatura digital

As versões ainda não são assinadas. O caminho está no [plano da Fase 15](fase-15-plano.md), e a situação atual, na [política de assinatura](assinatura.md). A chave e a senha nunca entram no repositório.
