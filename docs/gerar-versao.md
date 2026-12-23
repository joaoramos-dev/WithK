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
7. Marque a versão no Git:

   ```powershell
   git tag -a v1.0.0 -m "WithK 1.0.0"
   ```

8. No GitHub, crie a versão a partir dessa marca e anexe os três arquivos. O `.exe` não entra no repositório.

Para experimentar sem os testes e com mudanças pendentes, use `.\release.ps1 -Preview`, que grava em `artifacts\preview`. Não distribua esse arquivo.

## Assinatura digital

A versão 1.0.0 não é assinada. Com um certificado, a assinatura entra no `release.ps1` entre a publicação e o teste do arquivo, com o `signtool` do Windows SDK. A chave e a senha nunca entram no repositório.
