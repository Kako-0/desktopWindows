# 04 — Fase 3: Edição, presets e monitor

**Objetivo:** permitir posicionar e dimensionar o relógio, escolher estilo e monitor, e lembrar tudo por wallpaper.

## Requisitos

### Modo Edição

* **F3-01** DEVE entrar no Modo Edição pelo item **Editar posição** do menu da bandeja.
* **F3-02** O Modo Edição DEVE usar uma **janela top-level separada** (`EditorWindow`), e não a janela ancorada:
  * popup layered, topmost, cobrindo o monitor alvo, com fundo escurecido de leve e uma prévia do relógio (com recorte) na posição atual;
  * recebe foco e teclado normalmente.
  * Motivo: a janela ancorada é filha de uma janela do Explorer; dar foco e capturar teclado nela é frágil e liga a entrada ao Explorer. O spike mostrou que popup layered renderiza bem.
* **F3-03** Enquanto o editor estiver aberto, a janela ancorada DEVE ficar oculta.
* **F3-04** Interações:

  | Ação | Efeito |
  | :--- | :--- |
  | Arrastar com o mouse | Move o relógio |
  | Setas | Move 1 px físico |
  | Shift + setas | Move 10 px |
  | Roda do mouse ou `+` / `-` | Escala em passos de 5% |
  | Enter ou botão **Salvar** | Salva e sai |
  | Esc ou botão **Cancelar** | Descarta e sai |

* **F3-05** A escala DEVE ficar entre 50% e 300% do tamanho base do preset.
* **F3-06** A caixa do relógio DEVE ficar sempre dentro da área de trabalho do monitor (sem a barra de tarefas), com margem mínima de 8 px.
* **F3-07** A prévia DEVE mostrar o efeito real (recorte) enquanto arrasta, a pelo menos 30 fps.
* **F3-08** DEVE mostrar a oclusão da caixa da hora em tempo real (ex.: "Oclusão 18%"), em vermelho acima de 45%.
* **F3-09** Se o usuário trocar de app, travar a tela ou o Explorer reiniciar com o editor aberto, DEVE cancelar a edição.

### Persistência por wallpaper

* **F3-20** Ao salvar, DEVE gravar posição (relativa ao monitor, 0..1) e escala na entrada do hash atual, com `source = "user"`.
* **F3-21** Ao carregar um wallpaper que já tem entrada, DEVE usar a posição salva.
* **F3-22** Wallpaper sem entrada: usa a sugestão (Fase 4) ou, antes dela existir, o canto superior esquerdo com margem de 5%.

### Presets

* **F3-30** DEVE oferecer de 3 a 5 presets fixos. Cada preset define família e peso da fonte da hora, fonte e formato da data, posição da data (acima ou abaixo) e tamanho base. Lista inicial (*ajustável*):

  | Id | Hora | Data |
  | :--- | :--- | :--- |
  | `ios-bold` | Segoe UI Variable Display, Bold | abaixo, "terça-feira, 9 de dezembro" |
  | `thin-large` | Segoe UI Variable Display, Light | abaixo, "ter., 9 dez." |
  | `stacked` | hora e minuto em linhas separadas, Semibold | abaixo, "9 dez. · ter." |
  | `compact` | Segoe UI Variable Text, Semibold | acima, "ter. 9" |

* **F3-31** Os presets DEVEM usar só fontes que vêm com o Windows 11.
* **F3-32** O preset é global (vale para todos os wallpapers).
* **F3-33** Cor do texto: **Automática** / **Clara** / **Escura**, global. Antes da Fase 4, "Automática" equivale a "Clara".

### Monitor

* **F3-40** DEVE listar os monitores conectados no submenu **Monitor**, com nome amigável e resolução, e marcar o atual.
* **F3-41** O monitor escolhido DEVE ser salvo pelo device path. Se não estiver conectado, DEVE usar o principal sem apagar a escolha.
* **F3-42** Trocar de monitor DEVE resolver o wallpaper daquele monitor (F2-01) e aplicar a posição salva para o hash dele.

### Menu da bandeja (completo)

```text
Editar posição
Estilo        ▸  ios-bold ✓ / thin-large / stacked / compact
Cor do texto  ▸  Automática ✓ / Clara / Escura
Monitor       ▸  DELL U2723QE (3840×2160) ✓ / ...
──────────────
Configurações…
Iniciar com o Windows ✓
──────────────
Sair
```

### Janela de configurações (WinUI 3)

* **F3-50** DEVE conter: prévia dos presets, cor do texto, monitor, iniciar com o Windows, **Limpar cache de máscaras**, versão e caminho da pasta de dados.
* **F3-51** Toda opção da bandeja DEVE ter o mesmo efeito na janela, e vice-versa (fonte única: `SettingsStore`).

## Critérios de aceite

1. Arrastar o relógio até o lugar desejado, ajustar com as setas e salvar: depois de reiniciar o app, ele está exatamente no mesmo lugar.
2. Trocar para outro wallpaper e voltar: cada um mantém sua posição.
3. Esc descarta as mudanças.
4. Não dá para arrastar o relógio para fora do monitor nem para cima da barra de tarefas.
5. Trocar de preset atualiza o relógio sem reiniciar.
6. Trocar de monitor move o relógio para o outro monitor, com o efeito calculado para o wallpaper daquele monitor.
7. Desconectar o monitor escolhido: o relógio vai para o principal; reconectar: ele volta.
