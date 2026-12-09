# 02 — Fase 1: Relógio ancorado

**Objetivo:** um relógio (hora + data, sem efeito de profundidade) que vive no desktop como se fosse parte do wallpaper.

## Requisitos

### Ancoragem

* **F1-01** DEVE criar a janela do relógio com `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` e estilo `WS_CHILD`.
* **F1-02** DEVE ancorar a janela como **filha do `SHELLDLL_DefView`** que é filho do `Progman`, posicionada com `HWND_BOTTOM` (abaixo do `SysListView32`).
  * Motivo (spike, build 26300): como filha do `Progman`, em qualquer posição do z-order, a janela não aparece na tela.
* **F1-03** NÃO DEVE enviar `0x052C` ao `Progman` (desnecessário nessa abordagem).
* **F1-04** Se o `DefView` não for encontrado como filho do `Progman`, DEVE procurá-lo de novo a cada 2 s por até 30 s; se não encontrar, registra erro no log e mostra o estado "Não foi possível se ancorar ao desktop" no tooltip da bandeja.
* **F1-05** DEVE reancorar quando:
  * receber a mensagem registrada `TaskbarCreated` (Explorer reiniciou);
  * o `DefView` mudar de handle ou de pai (verificação a cada minuto, junto com o tick).
* **F1-06** O manifest DEVE declarar `supportedOS` do Windows 8+ (exigido para janela filha layered) e DPI `PerMonitorV2`.
* **F1-07** Ao sair, DEVE destruir a janela de forma limpa.

### Render

* **F1-10** DEVE desenhar com Direct2D/DirectWrite num bitmap BGRA **pré-multiplicado** do tamanho da caixa do relógio e aplicar com `UpdateLayeredWindow` (`ULW_ALPHA`).
* **F1-11** A janela DEVE ter só o tamanho da caixa do relógio (não a tela inteira).
* **F1-12** DEVE desenhar a hora `HH:mm` (24 h) e a data por extenso no idioma do sistema, no layout de um preset padrão.
* **F1-13** Tamanhos DEVEM ser definidos em DIPs e convertidos com o DPI do monitor alvo.
* **F1-14** Nesta fase, a cor do texto é branca com sombra suave (cor automática vem na Fase 4).

### Tempo

* **F1-20** DEVE redesenhar na virada de cada minuto, com no máximo 1 s de atraso, usando um timer reagendado para o próximo minuto cheio (não um intervalo fixo de 60 s).
* **F1-21** DEVE redesenhar imediatamente e reagendar o timer ao receber `WM_TIMECHANGE`, mudança de fuso, ou ao voltar de suspensão (`WM_POWERBROADCAST` / `PBT_APMRESUMEAUTOMATIC`).

### Tela cheia e desktop coberto

* **F1-30** Antes de cada redesenho, DEVE consultar se o desktop do monitor alvo está coberto:
  * `SHQueryUserNotificationState` retornando `QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN` ou `QUNS_PRESENTATION_MODE`; **ou**
  * a janela em primeiro plano cobre o monitor alvo inteiro.
* **F1-31** Se coberto, DEVE pular o redesenho e marcar o quadro como desatualizado.
* **F1-32** Quando o desktop voltar a ficar visível (`EVENT_SYSTEM_FOREGROUND` ou fim do estado ocupado), DEVE redesenhar imediatamente se o quadro estiver desatualizado.
* **F1-33** Com a sessão bloqueada ou o monitor desligado, DEVE pular o redesenho do mesmo jeito.

### Bandeja

* **F1-40** DEVE mostrar um ícone na bandeja com tooltip "DepthClockWin" + estado.
* **F1-41** Menu de contexto da Fase 1: **Iniciar com o Windows** (marcável), **Sair**. Os itens das fases seguintes são acrescentados depois.
* **F1-42** "Iniciar com o Windows" DEVE criar/remover o valor em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` apontando para o exe atual.
* **F1-43** DEVE permitir uma única instância (mutex nomeado); a segunda instância apenas sai.

### Multi-monitor (base)

* **F1-50** DEVE posicionar o relógio no monitor principal nesta fase, convertendo coordenadas de tela para coordenadas de cliente do `DefView`.
* **F1-51** DEVE reposicionar ao receber `WM_DISPLAYCHANGE` ou `WM_DPICHANGED`.

## Critérios de aceite

Automatizados (teste de integração derivado do `AnchorSpike`, rodando no Windows real):

1. A janela é filha do `DefView` e fica abaixo do `SysListView32` no z-order.
2. `UpdateLayeredWindow` retorna sucesso.
3. Depois de `Win + D`, o pixel amostrado na caixa do relógio tem a cor esperada, em 2 ciclos seguidos.
4. `WindowFromPoint` no centro do relógio **não** retorna a janela do relógio.
5. Depois de matar e reiniciar o `explorer.exe`, o relógio volta a aparecer em até 5 s.

Manuais:

6. Com apps abertos, o relógio fica atrás deles.
7. Com ícones do desktop visíveis, os ícones ficam por cima do relógio, e clicar/arrastar/selecionar ícones sobre o relógio funciona normalmente.
8. O relógio não aparece no `Alt + Tab` nem na barra de tarefas.
9. Ao virar o minuto, a hora atualiza em até 1 s; depois de suspender e voltar, a hora está certa.
10. Com um jogo ou vídeo em tela cheia, o log mostra redesenhos pulados; ao sair da tela cheia, a hora está certa.
11. Em monitor com escala de 150%, o relógio tem o tamanho correto e não fica borrado.
