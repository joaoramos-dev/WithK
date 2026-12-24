# Política de assinatura (code signing policy)

**As versões do WithK ainda não têm assinatura digital.** O Windows pode avisar que o programa é desconhecido. Até a assinatura existir, confira o SHA-256, como mostra o [guia de uso](uso.md#abrir).

## Como cada versão é gerada

- Até a 1.5.0, o `WithK.exe` foi gerado no computador do autor.
- A partir da próxima versão, ele será gerado no GitHub Actions, a partir do código marcado neste repositório. A [receita](../.github/workflows/versao.yml) é pública, e os registros da geração também.
- O resultado é um rascunho. Nenhuma versão é publicada sem aprovação manual.

## Quem responde pelo projeto

| Papel | Pessoa |
|---|---|
| Autoria e revisão das alterações | [joaoramos-dev](https://github.com/joaoramos-dev) |
| Aprovação de cada versão | [joaoramos-dev](https://github.com/joaoramos-dev) |

Alterações propostas por outras pessoas são revisadas antes de entrar.

## Privacidade

O WithK só transfere informações para outros sistemas se você pedir. Veja a [política de privacidade](privacidade.md).
