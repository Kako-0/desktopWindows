# DepthClockWin — Especificações

Relógio de desktop nativo para Windows 11 que fica **atrás** do objeto principal do wallpaper e **à frente** do fundo (efeito de profundidade estilo iOS/One UI).

Estas specs consolidam o [plan.md](../plan.md), as decisões do grill de 2026-12-09 e o resultado do spike [spikes/AnchorSpike](../spikes/AnchorSpike/). Quando houver conflito entre os dois, **as specs valem**.

## Documentos

| Arquivo | Conteúdo |
| :--- | :--- |
| [01-arquitetura.md](01-arquitetura.md) | Componentes, fluxo de dados, threads, arquivos em disco, estrutura da solução |
| [02-fase1-ancoragem.md](02-fase1-ancoragem.md) | Fase 1: relógio ancorado no desktop, render, bandeja, tela cheia |
| [03-fase2-profundidade.md](03-fase2-profundidade.md) | Fase 2: wallpaper, cache, pipeline híbrido ONNX, confiança, desligamento automático |
| [04-fase3-edicao.md](04-fase3-edicao.md) | Fase 3: Modo Edição, persistência por wallpaper, presets, monitor |
| [06-nao-funcionais.md](06-nao-funcionais.md) | Desempenho, robustez, privacidade, logs, testes |

## Escopo da v1

* Windows 11 **24H2 ou mais recente** (validado no build 26300 / 26H2).
* Um relógio só, em um monitor escolhido pelo usuário (vários monitores suportados).
* Posição escolhida pelo usuário no Modo Edição; wallpaper novo começa na posição padrão (F3-22).
* Wallpaper **estático**, trocado manualmente, no modo de ajuste **Preencher (Fill)**.
* Inferência em **CPU**, modelos embutidos na pasta do app.
* Uso pessoal, distribuição como pasta portátil.

## Fora do escopo da v1

* Windows 10 e Windows 11 anterior ao 24H2.
* Slideshow, Windows Spotlight, Wallpaper Engine e wallpapers animados.
* Modos de ajuste Ajustar, Esticar, Centralizar, Lado a lado e Estender.
* Correção manual da máscara (pincel, importar PNG).
* DirectML/GPU.
* Segundos, clima, bateria e outros widgets.
* Um relógio por monitor.
* Sugestão automática de posição, alternativas no Modo Edição e cor do texto escolhida pelo contraste (a antiga Fase 4, removida das specs em 2026-12-11). Na v1, a cor "Automática" equivale a "Clara" (F3-33).
* Tamanho da data independente do da hora (fica para o próximo MVP). Na v1 a data acompanha a escala do relógio só até 110% ([F3-05a](04-fase3-edicao.md)).

## Convenções

* Requisitos são numerados por fase: `F1-xx`, `F2-xx`, `F3-xx`, `NF-xx`.
* **DEVE** é obrigatório para a fase fechar; **PODE** é desejável e não bloqueia.
* Cada fase lista **critérios de aceite** verificáveis. Uma fase só está pronta quando todos passam.
* Valores marcados como *calibrável* são iniciais e serão ajustados com o conjunto de calibração (ver [03](03-fase2-profundidade.md#calibração)).

## Glossário

| Termo | Significado |
| :--- | :--- |
| **Caixa da hora** | Retângulo que envolve o texto `HH:mm`. Só ele participa da oclusão. |
| **Caixa do relógio** | Retângulo que envolve hora + data + margem. É o tamanho da janela overlay. |
| **Máscara** | Imagem em tons de cinza, no espaço da imagem do wallpaper, onde 1 = primeiro plano (fica na frente da hora). |
| **Recorte** | Pixels do wallpaper multiplicados pela máscara; desenhados por cima da hora. |
| **Oclusão** | Fração da caixa da hora coberta pela máscara (média do alfa da máscara na caixa). |
| **Hash do wallpaper** | SHA-256 do conteúdo do arquivo de imagem. Chave do cache e das configurações por wallpaper. |
| **Modo Visualização** | Estado normal: relógio click-through, sem interação. |
| **Modo Edição** | Estado em que o usuário move e redimensiona o relógio. |
| **DefView** | Janela `SHELLDLL_DefView` do Explorer, que hospeda os ícones do desktop. |
