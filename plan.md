# DepthClockWin — Planejamento e Arquitetura

> As especificações detalhadas estão em [specs/](specs/README.md) e prevalecem sobre este plano em caso de conflito.

Widget de desktop 100% nativo para Windows com relógio dinâmico inspirado no **Depth Effect** (iOS) e **One UI**, oferecendo recorte de profundidade em camadas, drag-and-drop com ajuste fino e sugestão automática de posicionamento.

---

## 1. Visão e Escopo do Projeto

* **Objetivo:** Criar um aplicativo leve de uso pessoal para exibir um relógio integrado ao papel de parede do Windows com efeito de profundidade 3D.
* **Diferenciais principais:**
  * **Efeito de Profundidade em 3 Camadas:** O relógio fica posicionado visualmente atrás do objeto principal do wallpaper e à frente do plano de fundo.
  * **Ajuste Fino Interativo:** Posicionamento livre via *drag-and-drop*, ajuste pixel a pixel pelas setas do teclado e controle de escala.
  * **Sugestão Inteligente de Posição:** Análise automática do wallpaper para indicar onde o relógio apresenta melhor contraste e equilíbrio de oclusão.
  * **Integração Nativa no Desktop:** Sobrevive ao atalho `Win + D` e mantém *click-through* para não interferir nos ícones ou seleção da área de trabalho.

---

## 2. Stack Tecnológica

| Camada | Tecnologia | Motivo da Escolha |
| :--- | :--- | :--- |
| **Linguagem & Runtime** | C# (.NET 10 LTS) | Baixo overhead, acesso direto a APIs Win32 e suporte nativo a inferência local. |
| **Overlay do Relógio** | Janela Win32 crua + Direct2D (`UpdateLayeredWindow`) | Transparência por pixel e ancoragem no `SHELLDLL_DefView` validadas no spike; WinUI 3 é frágil nesses dois pontos. |
| **Janela de Configurações** | WinUI 3 | Usado só na UI de configurações/tray, onde não há transparência nem reparent. |
| **Segmentação / Depth** | ONNX Runtime (CPU) | Inferência só roda quando o wallpaper muda; CPU basta. DirectML fica para depois. |
| **Modelos** | Depth Anything V2 Small + RMBG-1.4 (`.onnx`) | Pipeline híbrido: profundidade cobre paisagens, recorte de sujeito cobre anime/objetos. RMBG-1.4 venceu o BiRefNet-lite na Fase 2 (≈6× mais rápido em CPU, máscaras mais limpas). |
| **Integração Desktop** | Win32 (`Progman` / `SHELLDLL_DefView`) | Janela filha do `DefView`, acima da lista de ícones e click-through (ver seção 5). |

---

## 3. Como Funciona o Efeito de Profundidade

O pipeline visual separa o processamento pesado (feito apenas quando o papel de parede muda) da renderização leve em tempo real:

1. **Detecção:** O app lê o wallpaper ativo e gera um hash SHA-256.
2. **Cache de Máscara:** Verifica se já existe uma máscara recortada em disco para aquele hash.
3. **Inferência (apenas em *Cache Miss*):** Redimensiona a imagem para uma resolução intermediária (ex.: `1280px`), executa o modelo ONNX para extrair o primeiro plano e salva o PNG transparente em cache.
4. **Composição em 3 Planos:**
   * **Plano 1 (Fundo):** Papel de parede original do Windows.
   * **Plano 2 (Meio):** Widget do relógio (hora, data, tipografia e estilo).
   * **Plano 3 (Frente):** Recorte PNG transparente do sujeito sobreposto exatamente acima do relógio.

---

## 4. Algoritmo de Sugestão da Melhor Posição

Para recomendar onde posicionar o relógio automaticamente:

* **Candidatos de Grade:** Avalia zonas estratégicas do monitor (ex.: topo esquerdo, topo central, topo direito, terços superiores).
* **Pontuação de Oclusão:** Calcula o percentual da caixa do relógio coberto pela máscara de primeiro plano:
  * **Ideal (`5%` a `30%`):** Cria o efeito 3D sem comprometer a leitura dos números.
  * **Penalizado (`> 45%`):** Evita esconder os dígitos e prejudicar a legibilidade.
* **Contraste e Ruído Visual:** Mede a luminância média e a variância de bordas atrás do relógio para priorizar áreas limpas e definir automaticamente a cor (clara/escura) do texto.

---

## 5. Ancoragem Nativa no Windows (Win32)

Para que o relógio se comporte como parte do papel de parede:

* **Estilos de Janela (`WS_EX_*`):**
  * `WS_EX_LAYERED`: Habilita transparência por pixel.
  * `WS_EX_TRANSPARENT`: Ativa *click-through* no **Modo Visualização** e é removido no **Modo Edição**.
  * `WS_EX_NOACTIVATE` e `WS_EX_TOOLWINDOW`: Evitam roubo de foco e ocultam a janela do `Alt + Tab` e da barra de tarefas.
* **Hierarquia no Windows 11 24H2+ (validada no build 26300 / 26H2 pelo spike `spikes/AnchorSpike`):**
  * O `Progman` tem `WS_EX_NOREDIRECTIONBITMAP` (desenha o wallpaper por DirectComposition) e contém `SHELLDLL_DefView` (layered, tela inteira) e, depois do `0x052C`, um `WorkerW` filho.
  * ❌ Filho do `Progman` (abaixo **ou** acima do `DefView`, com ou sem `0x052C`, via `UpdateLayeredWindow` ou `SetLayeredWindowAttributes`): a janela existe e fica visível pela API, mas **nunca aparece na tela**.
  * ⚠️ **Filho do `SHELLDLL_DefView`, no fundo do z-order (`HWND_BOTTOM`), abaixo do `SysListView32`** (vale só com os ícones ocultos; ver revisão abaixo): aparece, transparência por pixel com `UpdateLayeredWindow` funciona, sobrevive a ciclos repetidos de `Win + D`, fica atrás das janelas de apps, os ícones ficam por cima, e é click-through (`WindowFromPoint` devolve o `DefView`).
  * ✅ **Filho do `SHELLDLL_DefView`, no topo do z-order (`HWND_TOP`), acima do `SysListView32`:** abordagem adotada; aparece com os ícones visíveis ou ocultos, e é click-through (`WindowFromPoint` devolve o `SysListView32`).
  * O `0x052C` **não é necessário** nessa abordagem.
  * Requer manifest declarando compatibilidade com Windows 8+ (janela filha layered).
* **Pendências da ancoragem (Fase 1):**
  * Reancorar quando o Explorer reiniciar (mensagem `TaskbarCreated`) ou quando o `DefView` for recriado/movido.
  * ~~Ícones por cima confirmados só pelo z-order~~ → **revisto em 2026-12-10:** com os ícones visíveis, a janela abaixo do `SysListView32` some (a lista cobre o `DefView` inteiro), e como filha do `WorkerW` do `0x052C` também não aparece. A janela passa a ficar **acima** do `SysListView32` (`HWND_TOP`), click-through; o usuário arruma os ícones. O Explorer traz a lista para cima ao mostrar os ícones, então o app a recoloca no topo ao ver `EVENT_OBJECT_SHOW`/`EVENT_OBJECT_REORDER` do Explorer.
  * Manter fallback legado (filho do `WorkerW` top-level) só se um dia houver suporte a < 24H2.

---

## 6. Estrutura de Pastas do Projeto

Substituída pela estrutura em [specs/01-arquitetura.md](specs/01-arquitetura.md#estrutura-da-solução). A versão anterior usava WinUI 3 no overlay e o MODNet, que foram descartados.

---

## 7. Decisões do Grill (2026-12-09)

### Escopo e ambiente
* **SO alvo:** Windows 11 24H2+ (build 26100+). Ancoragem validada no build 26300 (ver seção 5).
* **Monitores:** vários monitores, mas **um relógio só**; o usuário escolhe o monitor.
* **Origem do wallpaper:** imagem fixa trocada manualmente. Slideshow, Spotlight e Wallpaper Engine ficam fora da v1.
* **Modo de ajuste:** só **Preencher (Fill)** na v1. A máscara é mapeada para a tela com o mesmo recorte/escala do Fill.
* **Hardware:** inferência em CPU. Sem DirectML na v1.

### Profundidade
* **Pipeline híbrido:** Depth Anything V2 Small (mapa de profundidade + limiar) e RMBG/BiRefNet (recorte de sujeito) rodam os dois; vence a máscara com **maior confiança**.
  * **Confiança do recorte de sujeito:** quão decidida é a máscara (fração de pixels com alfa < 0.1 ou > 0.9) × compacidade (área do maior componente conexo / área total do primeiro plano).
  * **Confiança da profundidade:** separabilidade do histograma de profundidade (variância entre classes de Otsu normalizada) × nitidez da borda no limiar escolhido (Otsu define o limiar).
  * Pesos e limiares serão calibrados com 5 a 10 wallpapers reais na Fase 2.
* **Correção manual:** nenhuma na v1.
* **Desligamento automático + aviso:** o efeito é desligado para aquele wallpaper (o relógio continua, sem oclusão) quando:
  * a confiança vencedora fica abaixo do limiar mínimo; **ou**
  * a cobertura da máscara é < 2% ou > 60% da tela; **ou**
  * a máscara cobre > 45% da caixa da hora em todas as posições candidatas.
  * Ao desligar, mostra uma notificação do Windows (toast) com o motivo, e o tooltip da bandeja indica "Profundidade desativada neste wallpaper".
* **Modelos:** vão **junto do app** na pasta portátil (funciona offline).

### Ordem das camadas
1. Wallpaper (desenhado pelo Windows)
2. **Hora** (HH:mm), a única parte que participa do efeito de profundidade
3. Recorte da camada da frente (só na área do relógio)
4. **Data**, sempre por cima do recorte
5. ~~Ícones do desktop (sempre por cima de tudo)~~ → no 24H2+ não há como pôr o relógio entre o wallpaper e os ícones (ver seção 5). O relógio fica **acima** dos ícones, click-through; o usuário arruma os ícones para não ficarem sob ele.

### Relógio e interação
* **Conteúdo:** hora `HH:mm` + data. Sem segundos, então o redesenho é 1x por minuto.
* **Visual:** 3 a 5 presets fixos (fonte, peso, layout) + cor automática (pelo contraste) ou manual.
* **Modo Edição:** entra pelo **ícone na bandeja** (arrastar, setas pixel a pixel, escala).
* **Persistência:** posição e escala salvas **por wallpaper** (chave = hash SHA-256).
* **Tela cheia:** pausar render/timer quando o desktop estiver coberto.

### Sugestão de posição
* **Busca livre:** varre a tela em passos e em várias escalas (não só a grade fixa).
* **Comportamento:** aplica a melhor posição sozinha em wallpaper novo **e** mostra as alternativas no Modo Edição.
* A oclusão é calculada **só sobre a caixa da hora** (a data não é ocultada).

### Distribuição
* Pasta portátil self-contained + opção "Iniciar com o Windows" (registro `Run`).

### Fases
1. **Relógio ancorado:** janela Win32 layered filha do `SHELLDLL_DefView`, click-through, sobrevive ao `Win + D`, tray, pausa em tela cheia.
2. **Profundidade:** watcher do wallpaper, hash/cache, pipeline híbrido ONNX, mapeamento Fill, composição em camadas.
3. **Edição:** Modo Edição pela bandeja, drag/setas/escala, persistência por wallpaper, presets, seleção de monitor.
4. **Sugestão:** busca livre por oclusão + contraste, auto-aplicar + alternativas, cor automática.
