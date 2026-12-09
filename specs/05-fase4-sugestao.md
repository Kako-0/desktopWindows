# 05 — Fase 4: Sugestão de posição e cor automática

**Objetivo:** escolher sozinho uma boa posição para um wallpaper novo, oferecer alternativas no Modo Edição e escolher a cor do texto pelo contraste.

## Requisitos

### Busca

* **F4-01** DEVE rodar em background quando um wallpaper sem entrada salva tiver a máscara pronta (ou o efeito desligado), e quando o usuário trocar de preset ou monitor.
* **F4-02** **Candidatos:** varredura livre sobre a área de trabalho do monitor alvo:
  * passo de 2% da largura do monitor nos dois eixos;
  * escalas `{0.8, 1.0, 1.25, 1.5, 2.0}` do tamanho base do preset (*calibrável*);
  * só caixas inteiras dentro da área de trabalho com margem de 8 px (mesma regra de F3-06).
* **F4-03** A busca DEVE usar versões reduzidas da máscara e da luminância do wallpaper (lado maior ≤ 512 px) e imagens integrais, terminando em menos de 1 s em CPU.

### Pontuação

Para cada candidato, com tudo calculado na caixa **da hora** (a data não é ocultada):

* **F4-10** **Oclusão** `o` = média do alfa da máscara na caixa da hora.
  * `Socl = 1` se `0.05 ≤ o ≤ 0.30`;
  * subindo linearmente de 0 a 1 entre `o = 0` e `o = 0.05`;
  * descendo linearmente de 1 a 0 entre `o = 0.30` e `o = 0.45`;
  * candidato **descartado** se `o > 0.45`.
  * Com o efeito desligado, `Socl = 1` para todos (a oclusão não se aplica).
* **F4-11** **Contraste** `Scon`: razão de contraste WCAG entre a cor do texto escolhida (F4-30) e a luminância média do fundo **visível** (pixels fora da máscara), normalizada como `min(razão / 7, 1)`.
* **F4-12** **Limpeza** `Slim` = 1 − densidade de bordas (Sobel) no fundo visível da caixa, normalizada pela densidade de bordas do monitor inteiro e limitada a [0, 1].
* **F4-13** **Preferência de posição** `Spos` = 1 na metade de cima do monitor, decaindo linearmente até 0.5 na borda de baixo (estilo tela de bloqueio).
* **F4-14** **Pontuação final:** `S = 0.40·Socl + 0.30·Scon + 0.20·Slim + 0.10·Spos` (*calibrável*).
* **F4-15** Se nenhum candidato sobrar depois do descarte de F4-10, DEVE acionar o desligamento `no-readable-position` (F2-40) e repetir a busca com o efeito desligado.

### Resultado

* **F4-20** DEVE aplicar sozinho o melhor candidato em wallpaper novo e salvar com `source = "suggested"`.
* **F4-21** NÃO DEVE sobrescrever uma posição com `source = "user"`.
* **F4-22** DEVE guardar as **3 melhores alternativas distintas** (supressão de não máximos: IoU entre caixas < 0.3) para o Modo Edição.
* **F4-23** No Modo Edição, as alternativas DEVEM aparecer como contornos numerados; clicar em um move o relógio para lá (ainda é preciso salvar).
* **F4-24** O Modo Edição DEVE ter o botão **Sugerir de novo**, que reaplica o melhor candidato.

### Cor automática

* **F4-30** Com cor "Automática", DEVE escolher entre texto claro (`#FFFFFF`) e escuro (`#1A1A1A`) o que tiver maior razão de contraste com o fundo visível da caixa da hora.
* **F4-31** A cor automática DEVE ser recalculada ao mover o relógio (inclusive durante a edição) e ao trocar de wallpaper.
* **F4-32** A sombra do texto DEVE usar a cor oposta, com opacidade baixa, para garantir leitura em fundos mistos.

## Critérios de aceite

1. Em um wallpaper com sujeito à direita, a sugestão coloca a hora parcialmente atrás do sujeito, com oclusão entre 5% e 30%.
2. Em um wallpaper de céu claro, a cor automática escolhe texto escuro; em um fundo noturno, texto claro.
3. Uma posição ajustada pelo usuário nunca é trocada pela sugestão.
4. No Modo Edição aparecem até 3 alternativas sem sobreposição relevante, e clicar em uma move o relógio.
5. A busca completa leva menos de 1 s.
6. Testes unitários de `PositionScoring` com máscaras e imagens sintéticas: faixas de oclusão, descarte acima de 45%, NMS e escolha de cor.
