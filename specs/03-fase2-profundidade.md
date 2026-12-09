# 03 — Fase 2: Profundidade

**Objetivo:** gerar a máscara do primeiro plano do wallpaper e desenhar o recorte por cima da hora, ou desligar o efeito com aviso quando o recorte não for confiável.

## Requisitos

### Wallpaper

* **F2-01** DEVE obter o caminho do wallpaper e o modo de ajuste do **monitor alvo** via `IDesktopWallpaper::GetWallpaper(monitorId)` e `GetPosition()`.
* **F2-02** DEVE detectar troca de wallpaper por `WM_SETTINGCHANGE` com `SPI_SETDESKWALLPAPER`, e também conferir a cada 60 s (data de modificação + tamanho do arquivo) como reserva.
* **F2-03** DEVE calcular o SHA-256 do **conteúdo** do arquivo (o caminho pode continuar o mesmo com outra imagem).
* **F2-04** Se o modo de ajuste não for **Preencher**, DEVE desligar o efeito (motivo `fit-mode-unsupported`) e seguir para F2-40.
* **F2-05** Se a imagem não puder ser lida (arquivo ausente, formato não suportado), DEVE desligar o efeito com o motivo `wallpaper-unreadable`, sem aviso toast, só no log e no tooltip.

### Mapeamento Preencher (Fill)

* **F2-10** Dada a imagem `Iw × Ih` e o monitor `Mw × Mh` (pixels físicos):
  * `s = max(Mw / Iw, Mh / Ih)`
  * `offset = ((Mw − Iw·s) / 2, (Mh − Ih·s) / 2)`
  * ponto do monitor `p` → ponto da imagem `(p − offset) / s`
* **F2-11** A máscara DEVE ser guardada no **espaço da imagem** e mapeada no momento do render; o mesmo cache serve para qualquer resolução de monitor.
* **F2-12** Erro de alinhamento entre o recorte e o wallpaper DEVE ser ≤ 1 pixel físico.

### Cache

* **F2-20** Chave do cache = `hash + versão do pipeline`. Mudar modelo, limiares ou fórmula de confiança DEVE incrementar a versão do pipeline.
* **F2-21** Cache hit DEVE pular a inferência por completo, inclusive quando o resultado salvo é "efeito desligado".
* **F2-22** A máscara DEVE ser salva com no máximo 4096 px no lado maior (mantendo a proporção da imagem).
* **F2-23** DEVE manter no máximo 50 entradas, removendo as menos usadas recentemente.

### Pipeline híbrido

* **F2-30** DEVE rodar os dois modelos sobre a mesma imagem, em sequência, em background:
  * **Profundidade:** Depth Anything V2 Small, entrada no tamanho nativo do modelo (múltiplo de 14, ~518 px no lado menor). Limiar por **Otsu** sobre o mapa normalizado; primeiro plano = "mais perto que o limiar".
  * **Sujeito:** modelo de recorte de sujeito, entrada no tamanho nativo (1024 × 1024).
* **F2-31** Cada saída DEVE ser redimensionada para o tamanho da máscara (F2-22) com interpolação bilinear e borda suavizada (feather de 1–2 px no tamanho final, *calibrável*).
* **F2-32** **Confiança do sujeito** `Cs = decisão × compacidade`:
  * `decisão` = fração de pixels com alfa < 0.1 ou > 0.9;
  * `compacidade` = área do maior componente conexo (alfa > 0.5) ÷ área total do primeiro plano.
* **F2-33** **Confiança da profundidade** `Cd = separação × nitidez`:
  * `separação` = variância entre classes de Otsu ÷ variância total do mapa;
  * `nitidez` = gradiente médio do mapa de profundidade sobre a borda do limiar ÷ gradiente médio da imagem inteira, limitado a [0, 1].
* **F2-34** A máscara vencedora DEVE ser a de maior confiança. Os dois valores, o vencedor e o tempo de cada modelo DEVEM ir para o `meta.json` e o log.
* **F2-35** As sessões ONNX DEVEM ser criadas só quando há cache miss e descartadas ao terminar (memória volta ao repouso).
* **F2-36** Se a inferência falhar (exceção, modelo ausente), DEVE desligar o efeito com o motivo `inference-failed`.

### Desligamento automático

* **F2-40** O efeito DEVE ser desligado para aquele wallpaper (o relógio continua, sem recorte) quando qualquer regra valer:

  | Motivo | Regra | Valor inicial (*calibrável*) |
  | :--- | :--- | :--- |
  | `low-confidence` | confiança vencedora < `Cmin` | `Cmin = 0.5` |
  | `mask-too-small` | cobertura da máscara no monitor < 2% | 2% |
  | `mask-too-large` | cobertura da máscara no monitor > 60% | 60% |
  | `no-readable-position` | oclusão da caixa da hora > 45% em **todas** as posições candidatas | 45% |
  | `fit-mode-unsupported` | F2-04 | — |
  | `inference-failed` | F2-36 | — |

  A regra `no-readable-position` só pode ser avaliada quando o `PositionAdvisor` existe (Fase 4). Antes disso, ela é ignorada.
* **F2-41** Ao desligar (exceto `wallpaper-unreadable`), DEVE mostrar **um** toast por wallpaper (`depthNoticeShown`), com o motivo em português claro. Exemplo: "Profundidade desativada neste wallpaper: o recorte do primeiro plano não ficou confiável."
* **F2-42** Enquanto o efeito estiver desligado, o tooltip da bandeja DEVE dizer "Profundidade desativada neste wallpaper (<motivo>)".

### Composição

* **F2-50** Ordem de desenho dentro da caixa do relógio:
  1. **hora**;
  2. **recorte**: pixels do wallpaper × máscara, mapeados por F2-10, recortados para a caixa do relógio;
  3. **data** (nunca é ocultada).
* **F2-51** O recorte da caixa DEVE ser calculado uma vez por (wallpaper, posição, escala) e reaproveitado a cada minuto.
* **F2-52** Os pixels do wallpaper usados no recorte DEVEM vir da mesma imagem que o Windows exibe (arquivo de F2-01), redimensionada com a mesma escala `s`.

## Calibração

* Conjunto: 5 a 10 wallpapers reais do usuário (anime/ilustração, paisagens/cidades, objetos/animais), numa pasta fora do git.
* Para cada imagem, registrar `Cs`, `Cd`, vencedor, cobertura e um veredito manual ("efeito bom" / "efeito ruim").
* Ajustar `Cmin`, os limites de cobertura e o feather até que as imagens "ruins" sejam desligadas e as "boas" não.
* **Escolha do modelo de sujeito:** comparar RMBG-1.4 e BiRefNet-lite nesse conjunto (qualidade de borda em cabelo/anime, tempo em CPU, tamanho). Registrar a decisão aqui.

## Critérios de aceite

1. Wallpaper novo: a máscara é gerada em background sem travar o desktop; o relógio continua atualizando durante a inferência.
2. Reiniciar o app com o mesmo wallpaper: não há inferência (log mostra cache hit) e o efeito aparece em menos de 2 s.
3. Trocar o wallpaper pelas Configurações do Windows: o efeito é atualizado em até 5 s mais o tempo de inferência.
4. Em um wallpaper com sujeito claro, a hora aparece atrás do sujeito, o recorte se alinha ao wallpaper sem deslocamento visível, e a data fica por cima.
5. Em um wallpaper sem primeiro plano definido, o efeito é desligado, aparece um toast uma única vez, e o tooltip mostra o motivo.
6. Mudar o modo de ajuste para Ajustar: o efeito desliga com o motivo `fit-mode-unsupported`.
7. Testes unitários: mapeamento Fill (imagens mais largas, mais altas e de mesma proporção que o monitor), `Cs`, `Cd` e regras de desligamento com máscaras sintéticas.
8. Inferência completa de um wallpaper 4K em CPU em menos de 15 s (ver [NF-02](06-nao-funcionais.md)).
