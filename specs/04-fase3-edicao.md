# 04 — Fase 3: Edição, presets e monitor

**Objetivo:** permitir posicionar e dimensionar o relógio, escolher estilo e monitor, e lembrar tudo por wallpaper.

## Requisitos

### Modo Edição

* **F3-01** DEVE entrar no Modo Edição pelo item **Editar posição** do menu da bandeja.
* **F3-02** O Modo Edição DEVE usar uma **janela top-level separada** (`EditorWindow`), e não a janela ancorada:
  * popup layered, topmost, cobrindo o monitor alvo, com fundo escurecido de leve e uma prévia do relógio (com recorte) na posição atual;
  * recebe foco e teclado normalmente.
  * Motivo: a janela ancorada é filha de uma janela do Explorer; dar foco e capturar teclado nela é frágil e liga a entrada ao Explorer. O spike mostrou que popup layered renderiza bem.
  * Implementado (2026-12-10): fora da caixa do relógio, a janela é um véu escuro translúcido sobre a tela (os ícones continuam visíveis para escolher o lugar); dentro da caixa, a prévia é desenhada a partir do **arquivo** do wallpaper (NF-21), opaca: wallpaper → hora → camada da frente → data. Assim a prévia fica fiel mesmo com janelas de apps por baixo. O wallpaper no tamanho do monitor, a camada da frente (wallpaper × máscara) e o alfa da máscara são montados uma vez, em background (~250 ms num monitor 1920×1080); arrastar só recorta retângulos prontos.
  * Cada quadro atualiza só o retângulo que mudou (`UpdateLayeredWindowIndirect` com `prcDirty`). Medido no notebook de teste: 74 quadros num arraste, o mais lento com 23 ms (o de tela cheia, quando a prévia chega).
  * Uma barra (embaixo; em cima quando a caixa está embaixo) mostra a oclusão, o controle de tamanho (**−** `100%` **+**), as teclas e os botões **Cancelar**/**Salvar**.
* **F3-03** Enquanto o editor estiver aberto, a janela ancorada DEVE ficar oculta.
* **F3-04** Interações:

  | Ação | Efeito |
  | :--- | :--- |
  | Arrastar com o mouse | Move o relógio |
  | Setas | Move 1 px físico |
  | Shift + setas | Move 10 px |
  | Roda do mouse ou `+` / `-` | Escala em passos de 5% |
  | Botões **−** / **+** da barra | Escala em passos de 5% (desativados nos limites) |
  | Clique no percentual da barra | Volta a escala para 100% |
  | Arrastar uma alça (cantos da caixa) | Redimensiona com o canto oposto fixo, em passos de 1% |
  | Enter ou botão **Salvar** | Salva e sai |
  | Esc ou botão **Cancelar** | Descarta e sai |

  * Controle de tamanho (2026-12-10): na barra, logo depois da oclusão, fica **Tamanho [−] 100% [+]**. Os botões **−** / **+** ficam desativados quando a escala chega a 50% / 300%. O percentual só reage ao clique quando a escala não é 100%. Ao mudar a escala por roda, teclas ou botões, o centro da caixa fica no lugar e depois a caixa é limitada à área de trabalho (F3-06).
  * Alças (2026-12-10): quatro quadrados de 10 DIPs nos cantos da caixa, brancos com contorno escuro; a alça arrastada fica na cor de destaque. O clique pega até 9 DIPs do canto. Em cima da alça o cursor vira a seta diagonal (`IDC_SIZENWSE` / `IDC_SIZENESW`). Ao arrastar, o canto oposto fica fixo e a escala é a menor (em passos de 1%) cuja caixa cobre a distância do ponteiro ao canto fixo nos dois eixos; a proporção da caixa é sempre a do preset. A distância entre o ponteiro e o canto no momento do clique é descontada, para a caixa não "pular".
  * As regras ficam em `ClockEditSession` (`ScaleBy`, `ScaleTo`, `AnchorFor`, `ResizeFromCorner`), sem Win32, cobertas por `ClockEditSessionTests`.

* **F3-05** A escala DEVE ficar entre 50% e 300% do tamanho base do preset.
* **F3-05a** A data DEVE acompanhar a escala do relógio só até **110%** do tamanho base do preset; acima disso só a hora cresce (a data fica com fonte e altura de linha em 110%). Abaixo de 110% a data acompanha a escala normalmente (até 50%).
  * Motivo: com a data crescendo junto até 300%, ela fica grande demais e disputa atenção com a hora.
  * Margem, largura do conteúdo e espaço entre hora e data continuam seguindo a escala do relógio. Por isso a caixa do relógio deixa de ser proporcional à escala acima de 110% (a altura cresce menos), e o redimensionamento pelas alças busca a escala pelo tamanho real da caixa.
  * Implementado em `ClockLayout.Compute` (`MaxDateScale = 1.1`, `DatePixelsPerDip`); o renderer usa `DatePixelsPerDip` para a fonte e a sombra da data.
  * **Próximo MVP:** controle de tamanho da data independente do da hora (ver [Fora do escopo da v1](README.md#fora-do-escopo-da-v1)).
* **F3-06** A caixa do relógio DEVE ficar sempre dentro da área de trabalho do monitor (sem a barra de tarefas), com margem mínima de 8 px.
* **F3-07** A prévia DEVE mostrar o efeito real (recorte) enquanto arrasta, a pelo menos 30 fps.
* **F3-08** DEVE mostrar a oclusão da caixa da hora em tempo real (ex.: "Oclusão 18%"), em vermelho acima de 45%.
  * Sem máscara ativa, a barra mostra o estado no lugar da porcentagem ("Calculando…", "Sem profundidade"). Se a profundidade ficar pronta com o editor aberto, a prévia é refeita.
* **F3-09** Se o usuário trocar de app, travar a tela ou o Explorer reiniciar com o editor aberto, DEVE cancelar a edição.
  * Também cancela quando os monitores mudam (`WM_DISPLAYCHANGE`) e quando o Explorer destrói a janela do relógio.

### Persistência por wallpaper

* **F3-20** Ao salvar, DEVE gravar posição (relativa ao monitor, 0..1) e escala na entrada do hash atual, com `source = "user"`.
* **F3-21** Ao carregar um wallpaper que já tem entrada, DEVE usar a posição salva.
* **F3-22** Wallpaper sem entrada: o relógio fica no canto superior esquerdo, com margem de 5%.
  * A posição padrão da Fase 1 (centralizado, a 12% do topo) foi trocada por esta.
  * **Salvar** precisa do hash do wallpaper. Se o wallpaper não pôde ser lido (sem hash), o botão fica desativado e a barra explica por quê.

### Presets

* **F3-30** DEVE oferecer de 3 a 5 presets fixos. Cada preset define família e peso da fonte da hora, fonte e formato da data, posição da data (acima ou abaixo) e tamanho base. Lista inicial (*ajustável*):

  | Id | Hora | Data |
  | :--- | :--- | :--- |
  | `ios-bold` | Segoe UI Variable Display, Bold | abaixo, "terça-feira, 9 de dezembro" |
  | `thin-large` | Segoe UI Variable Display, Light | abaixo, "ter., 9 dez." |
  | `stacked` | hora e minuto em linhas separadas, Semibold | abaixo, "9 dez. · ter." |
  | `compact` | Segoe UI Variable Text, Semibold | acima, "ter. 9" |

  Medidas finais (DIPs, escala 1.0; data com os nomes abreviados da cultura do sistema):

  | Id | Hora | Data | Caixa do conteúdo |
  | :--- | :--- | :--- | :--- |
  | `ios-bold` | Display 700, 104 | Text 600, 20, abaixo | 400 × (120 + 30) |
  | `thin-large` | Display 300, 128 | Text 400, 22, abaixo | 440 × (146 + 32) |
  | `stacked` | Display 600, 112, duas linhas de 112 | Text 600, 20, abaixo | 240 × (224 + 4 + 30) |
  | `compact` | Text 600, 72 | Text 600, 18, acima | 240 × (26 + 84) |

  No `stacked`, a caixa da hora (oclusão) cobre as duas linhas.
* **F3-31** Os presets DEVEM usar só fontes que vêm com o Windows 11.
* **F3-32** O preset é salvo por wallpaper (campo `presetId` da entrada do hash), como a posição e a escala. Wallpaper sem preset próprio usa o preset global (`presetId` da raiz), que só muda quando o wallpaper ainda não foi resolvido.
* **F3-33** Cor do texto: **Automática** / **Clara** / **Escura**, global. Na v1, "Automática" equivale a "Clara" (a escolha pelo contraste ficou fora da v1).
  * Clara = texto branco com sombra escura; Escura = texto quase preto com sombra clara.

### Monitor

* **F3-40** DEVE listar os monitores conectados no submenu **Monitor**, com nome amigável e resolução, e marcar o atual.
* **F3-41** O monitor escolhido DEVE ser salvo pelo device path. Se não estiver conectado, DEVE usar o principal sem apagar a escolha.
* **F3-42** Trocar de monitor DEVE resolver o wallpaper daquele monitor (F2-01) e aplicar a posição salva para o hash dele.
  * Implementado: device path e nome vêm do `QueryDisplayConfig` (`DISPLAYCONFIG_TARGET_DEVICE_NAME`); a geometria vem do `HMONITOR` casado pelo nome GDI da origem. Painel interno sem nome no EDID aparece como "Tela integrada"; sem nome e externo, "Monitor N". O lado do wallpaper acha o monitor no `IDesktopWallpaper` pelo retângulo (não depende de os dois formatos de device path baterem).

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

#### Implementação da janela (2026-12-10)

* WinUI 3 **sem XAML**: a janela é montada em código (`Settings/SettingsWindow.cs`). O `Application` implementa `IXamlMetadataProvider` (o que o compilador de XAML geraria), senão os temas dos controles não carregam.
* Roda numa thread STA própria, criada na primeira vez que a janela é aberta; a thread do overlay só agenda e nunca espera (NF-07). O `Application` do WinUI só inicia uma vez por processo, então a thread fica viva sem janela até o app sair (`DispatcherShutdownMode.OnExplicitShutdown`).
* Pacote `Microsoft.WindowsAppSDK.WinUI` 2.7.2 (traz Foundation e Base), self-contained e sem MSIX. O metapacote `Microsoft.WindowsAppSDK` não é usado: ele traz também AI/ML, com outro `onnxruntime.dll`. O TFM passou a `net10.0-windows10.0.22621.0`. A pasta do app cresce cerca de 100 MB.
* Para compilar também no WSL, `src/DepthClockWin/Build/WinUI.targets`: (1) mescla o manifesto de ativação com o `app.manifest` em C# no lugar do `mt.exe`; (2) corrige um asset do pacote citado com outra caixa de letras; (3) gera o `resources.pri` com o `makepri.exe` usando caminhos relativos, que funcionam no Windows e pelo interop do WSL. Só os PRIs do framework entram (o app não tem recursos próprios).
* Gravar só quando o valor muda de fato: o `RadioButtons` avisa a seleção depois da sincronização, e sem essa checagem abrir a janela regravava o `settings.json`.
* "Limpar cache de máscaras" roda na thread de profundidade (não disputa com uma gravação), cancela a inferência em andamento e recalcula o wallpaper atual.

### Diagnóstico

* `DepthClockWin.exe --edit` abre o Modo Edição assim que o relógio ancora; `--open-settings` abre a janela de configurações.
* A janela oculta do host aceita `WM_APP + 4` para abrir o Modo Edição, como o item do menu. O teste de integração `EditorTests` usa isso.

## Critérios de aceite

1. Arrastar o relógio até o lugar desejado, ajustar com as setas e salvar: depois de reiniciar o app, ele está exatamente no mesmo lugar.
2. Trocar para outro wallpaper e voltar: cada um mantém sua posição.
3. Esc descarta as mudanças.
4. Não dá para arrastar o relógio para fora do monitor nem para cima da barra de tarefas.
5. Trocar de preset atualiza o relógio sem reiniciar.
6. Trocar de monitor move o relógio para o outro monitor, com o efeito calculado para o wallpaper daquele monitor.
7. Desconectar o monitor escolhido: o relógio vai para o principal; reconectar: ele volta.

### Verificação (2026-12-10)

Notebook de teste, um monitor 1920×1080 a 125%, Windows build 26300.

| Critério | Como foi verificado | Resultado |
| :--- | :--- | :--- |
| 1 | Unitário: ida e volta posição de tela → relativa → JSON → tela dá o mesmo pixel (`ToRelative_IdaEVolta_DaOMesmoPixel`); gravação com `source = "user"` sobrevive ao recarregar. | Ok no unitário; falta a conferência manual com reinício. |
| 2 | Unitário: entradas por hash independentes (`WithUserPosition`). | Falta a conferência manual com dois wallpapers. |
| 3 | Integração (`EditorTests`): Esc fecha, o relógio volta no mesmo retângulo e o `settings.json` não muda. Manual: setas, Shift+seta, `+` e Esc por teclado. | Ok |
| 4 | Unitário (`ClockEditSessionTests`) e manual: arrastar para baixo do monitor para a 8 px da área de trabalho. | Ok |
| 5 | Troca de preset republica o estado e o overlay redesenha com o novo layout. | Falta a conferência manual. |
| 6, 7 | Só um monitor disponível no teste. | Pendente (precisa de um segundo monitor). |
| F3-09 | Manual: Alt+Tab com o editor aberto cancela a edição. | Ok |
| F3-04 (controle de tamanho e alças) | Unitário (`ClockEditSessionTests`): `ScaleTo` mantém o centro e os limites; `ResizeFromCorner` mantém o canto oposto, usa o eixo maior e respeita escala e área de trabalho. | Ok no unitário; falta a conferência manual dos botões e das alças. |
| F3-05a | Unitário (`ClockLayoutTests`): a 200% a hora dobra e a data fica em 110%; a 50% a data acompanha; a 300% e 150% de DPI a data fica em 20 × 1,1 × 1,5. | Ok no unitário; falta a conferência visual. |
