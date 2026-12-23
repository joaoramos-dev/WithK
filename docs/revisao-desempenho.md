# Revisão do desempenho da análise

Medido em uma unidade `C:` em SSD SATA, com 1,36 milhão de arquivos e 233 GB. Todas as medições foram só de leitura.

## Onde o tempo ia

A análise completa levou 444 s, dos quais 349 s na comparação de duplicados. A maior parte dessa etapa era leitura inútil: 29,8 GB de arquivos de cache e de `%TEMP%`, que a classificação descartava depois, porque eles já estão no item da pasta. O gargalo é a espera pelo disco, e não o código.

## O que mudou

1. **Cache não é lido na busca de duplicados.** As pastas de cache são reconhecidas antes da comparação. Um grupo só é lido se tiver duas cópias fora delas e ao menos uma não protegida.
2. **Quatro grupos comparados ao mesmo tempo em SSD.** Em partes sorteadas e disjuntas, arquivos menores que 1 MB ficaram cerca de 3 vezes mais rápidos. Oito grupos não ajudaram de forma consistente. A ordem do resultado não depende do paralelismo.
3. **Quatro pastas lidas ao mesmo tempo em SSD.** Em ordem alternada e com parte dos dados em memória, a varredura caiu de cerca de 40 s para 22 s.

O tipo de disco é perguntado ao Windows por um handle sem direito de leitura ou escrita. Em discos com partes móveis, ou se a resposta não vier, vale o comportamento anterior: um grupo e duas pastas por vez.

## Resultado

| | Antes | Depois |
|---|---|---|
| Análise completa | 444 s | 73 e 81 s |
| Varredura | 75 s | 41 e 49 s |
| Duplicados | 349 s | 20 s |
| Itens sugeridos | 212 (19,331 GB) | 212 (19,331 GB) |

As passagens "depois" encontraram parte dos dados em memória. A primeira análise depois de ligar o computador pode levar mais tempo.

Cerca de 2.100 itens deixaram de aparecer nos resultados. São arquivos protegidos ou de confiança baixa que só entravam na lista por terem o mesmo conteúdo de algo em cache. Nenhum era sugerido.

## O que não foi medido

- Disco com partes móveis: o comportamento não mudou, mas a análise não foi cronometrada em um.
- Consultas de arquivo em uso em paralelo: economizariam de 2 a 3 s e ficaram de fora.
