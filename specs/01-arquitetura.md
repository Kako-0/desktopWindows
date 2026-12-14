# 01 — Arquitetura

## Stack

| Camada | Tecnologia | Observação |
| :--- | :--- | :--- |
| Runtime | C# / **.NET 10 (LTS)**, self-contained, x64 | .NET 8 e .NET 9 saíram de suporte em novembro de 2026. |
| Overlay do relógio | Janela Win32 crua + Direct2D/DirectWrite (via Vortice.Windows) + `UpdateLayeredWindow` | Validado no spike. WinUI 3 não é usado no overlay. |
| Janela de configurações | WinUI 3 (`Microsoft.WindowsAppSDK.WinUI`, unpackaged, self-contained, sem XAML) | Sem transparência nem reparent. Thread STA própria. Ver [04](04-fase3-edicao.md#implementação-da-janela-2026-12-10). |
| Bandeja | `Shell_NotifyIcon` (Win32) | Na thread do overlay. |
| Notificações | `Shell_NotifyIcon` com `NIF_INFO` (balão da bandeja) | Toast do desligamento automático; no Windows 11 vira notificação. `AppNotificationManager` quando a UI WinUI 3 existir. |
| Inferência | ONNX Runtime, execution provider CPU | Sessões criadas sob demanda e descartadas depois. |
| Modelos | Depth Anything V2 Small + RMBG-1.4 (recorte de sujeito; escolhido na Fase 2) | Ver [03](03-fase2-profundidade.md#calibração). |
| Wallpaper | `IDesktopWallpaper` (COM) | Caminho e modo de ajuste por monitor. |

## Componentes

```text
┌───────────────────────────── processo DepthClockWin ─────────────────────────────┐
│                                                                                  │
│  Thread do overlay (STA, loop de mensagens Win32)        Thread de UI WinUI 3     │
│  ┌───────────────────┐  ┌──────────────┐                 ┌────────────────────┐   │
│  │ DesktopAnchor     │  │ TrayIcon     │ ───abre───────▶ │ SettingsWindow     │   │
│  │ ClockOverlayWindow│  │ EditorWindow │                 └────────────────────┘   │
│  │ ClockRenderer     │  │ MinuteTicker │                                          │
│  └─────────▲─────────┘  └──────────────┘                                          │
│            │ estado imutável (ClockFrameState)                                    │
│  ┌─────────┴──────────────────────────────────────────────────────────────┐       │
│  │ AppController (orquestra; mantém o estado; despacha para as threads)   │       │
│  └──▲──────────────▲──────────────────────────────────────▲───────────────┘       │
│     │              │                                      │                       │
│  WallpaperWatcher  DepthPipeline                        SettingsStore             │
│  (eventos Win32)   (Task em background,                 (JSON em disco)           │
│                     ONNX + MaskCache)                                             │
└──────────────────────────────────────────────────────────────────────────────────┘
```

| Componente | Responsabilidade |
| :--- | :--- |
| `DesktopAnchor` | Encontra o `DefView`, ancora/reancora a janela, detecta reinício do Explorer. |
| `ClockOverlayWindow` | Janela filha layered, click-through. Recebe um bitmap pronto e chama `UpdateLayeredWindow`. |
| `ClockRenderer` | Desenha hora → recorte → data num bitmap BGRA pré-multiplicado com Direct2D. |
| `MinuteTicker` | Dispara na virada de cada minuto; trata suspensão, troca de hora e fuso. |
| `FullscreenDetector` | Diz se o desktop do monitor alvo está coberto. |
| `TrayIcon` | Ícone, tooltip e menu de contexto. |
| `EditorWindow` | Janela top-level temporária do Modo Edição (ver [04](04-fase3-edicao.md)). |
| `WallpaperWatcher` | Detecta troca de wallpaper, de modo de ajuste e de monitores. |
| `DepthPipeline` | Gera máscara + confiança a partir de uma imagem; usa `MaskCache`. |
| `MaskCache` | Lê/grava máscaras por hash. |
| `SettingsStore` | Lê/grava `settings.json` de forma atômica. |
| `AppController` | Junta tudo: reage a eventos, decide o que recalcular e publica o `ClockFrameState`. |

## Fluxo principal

1. Inicialização: carrega settings → ancora overlay → desenha o relógio **sem** efeito → em paralelo, resolve o wallpaper do monitor alvo.
2. Wallpaper resolvido: calcula hash → `MaskCache` hit? usa : roda `DepthPipeline` em background.
3. Máscara pronta (ou efeito desligado): usa a posição salva para o hash ou, sem ela, a posição padrão (F3-22).
4. Publica `ClockFrameState` → overlay redesenha.
5. A cada minuto: `MinuteTicker` → se o desktop não estiver coberto, redesenha só o texto (o recorte fica em memória).

## Regras de thread

* A thread do overlay **NUNCA** bloqueia por mais de 50 ms. Como a janela é filha de uma janela do Explorer, a fila de entrada dela fica ligada à do Explorer: travar o overlay pode travar o desktop.
* Inferência, hash e leitura de imagem rodam em background e devolvem resultados por mensagem para a thread do overlay.
* O estado de render (`ClockFrameState`) é imutável e trocado por referência.

## Arquivos em disco

```text
<pasta do app>\                       (portátil, somente leitura em uso normal)
├── DepthClockWin.exe
├── models\
│   ├── depth_anything_v2_small.onnx
│   └── subject_segmentation.onnx
└── ...

%LOCALAPPDATA%\DepthClockWin\
├── settings.json
├── cache\
│   └── <hash>\
│       ├── mask.png                 (8 bits, espaço da imagem)
│       └── meta.json                (versão do pipeline, modelo vencedor, confianças, cobertura, motivo de desligamento)
└── logs\
    └── depthclock-YYYYMMDD.log
```

### settings.json (esboço)

```jsonc
{
  "schemaVersion": 1,
  "monitorDevicePath": "\\\\?\\DISPLAY#...",   // monitor alvo; ausente = principal
  "presetId": "ios-bold",
  "textColor": "auto",                          // auto | light | dark
  "startWithWindows": true,
  "wallpapers": {
    "<sha256>": {
      "x": 0.12, "y": 0.08,                     // canto superior esquerdo da caixa do relógio, relativo ao monitor (0..1)
      "scale": 1.0,
      "source": "suggested",                    // suggested | user
      "depthNoticeShown": true
    }
  }
}
```

* Gravação atômica: escreve em `settings.json.tmp` e renomeia.
* Arquivo corrompido: renomeia para `settings.json.bad-<data>` e começa com padrões (registrado no log).

## Estrutura da solução

```text
DepthClockWin/
├── DepthClockWin.sln
├── src/
│   ├── DepthClockWin/                 # exe: composição, Win32, Direct2D, ONNX, WinUI 3
│   │   ├── App/                       # Program.cs, AppController, ClockFrameState
│   │   ├── Native/                    # P/Invoke, DesktopAnchor, IDesktopWallpaper, DisplayMonitors
│   │   ├── Overlay/                   # ClockOverlayWindow, ClockRenderer, MinuteTicker, FullscreenDetector
│   │   ├── Editor/                    # EditorWindow, EditorBackdrop (camadas da prévia)
│   │   ├── Tray/                      # TrayIcon
│   │   ├── Depth/                     # DepthCoordinator, DepthPipeline, OnnxModels, WallpaperSource/Image, Calibration
│   │   ├── Settings/                  # SettingsUi (thread do WinUI), SettingsWindow (WinUI 3)
│   │   ├── Build/WinUI.targets        # manifesto, resources.pri e ajustes para compilar no WSL
│   │   └── app.manifest               # Win8+ supportedOS, PerMonitorV2
│   └── DepthClockWin.Core/            # lógica pura, sem Win32/ONNX: testável
│       ├── Depth/                     # FillMapping, MaskConfidence (Otsu, Cs, Cd), DepthDecision (vencedor +
│       │                              # regras de desligamento), DepthAnalysis, MaskOps, MaskCache, GrayPng
│       ├── Diagnostics/               # ResourceLimits, ResourceMonitor, OverlayRecoveryPolicy (spec 06)
│       ├── Clock/                     # ClockPreset(s), ClockLayout (caixas por preset e escala), ClockText,
│       │                              # ClockPlacement, ClockEditSession (regras do Modo Edição)
│       └── SettingsModel.cs
├── tests/
│   ├── DepthClockWin.Core.Tests/
│   └── DepthClockWin.IntegrationTests/   # ancoragem real (derivado do AnchorSpike)
├── scripts/
│   ├── fetch-models.ps1               # baixa os .onnx para desenvolvimento (não versionados)
│   ├── run-app.sh                     # compila e roda no Windows a partir do WSL
│   ├── run-integration.sh             # testes de integração no Windows real (pressiona Win + D)
│   └── publish.sh                     # pasta portátil em dist/DepthClockWin (NF-40)
└── spikes/
    └── AnchorSpike/
```

Os `.onnx` **não** vão para o git; o script os baixa e o publish os copia para `models\`. Imagens do conjunto de calibração também ficam fora do git.
