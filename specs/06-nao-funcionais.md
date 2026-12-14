# 06 — Requisitos não funcionais

## Desempenho e recursos

| Id | Requisito | Meta |
| :--- | :--- | :--- |
| **NF-01** | CPU em repouso (média de 5 min, desktop visível) | < 0,1% |
| **NF-02** | Inferência completa (2 modelos + pós-processamento) para wallpaper 4K, em CPU | < 15 s |
| **NF-03** | Memória em repouso, depois da inferência (sessões ONNX descartadas) | < 120 MB de working set |
| **NF-04** | Pico de memória durante a inferência | < 1,5 GB |
| **NF-05** | Redesenho do minuto (texto + recorte em cache) | < 16 ms |
| **NF-06** | Da inicialização ao relógio pronto (e ao efeito pronto, com cache hit) | < 2 s |
| **NF-07** | A thread do overlay nunca bloqueia | > 50 ms |
| **NF-08** | Inferência roda com prioridade de thread abaixo do normal | — |

**Como medir NF-06.** O tempo conta a partir do início do processo. O relógio está *pronto* quando o primeiro quadro é desenhado. Ele é desenhado mesmo com o desktop coberto (exceção do F1-31), então a medida não depende de haver uma janela por cima. O efeito pronto também não depende disso: o recorte é pedido mesmo com o desktop coberto. O efeito está *pronto* quando o recorte da caixa do relógio fica disponível para o overlay. No logon (`--autostart`, F1-42), o log também registra quanto o Windows levou para abrir o app, contado do boot e do início do Explorer. Esse atraso é do Windows, que pode segurar os apps de inicialização de propósito, e fica fora da meta. O que você percebe é a soma dos dois.

## Robustez

* **NF-10** O app NÃO DEVE travar nem deixar o Explorer lento em nenhuma situação; exceções em background são registradas e viram "efeito desligado", nunca encerram o app.
* **NF-11** Exceções não tratadas na thread do overlay DEVEM ser registradas; o app tenta recriar a janela uma vez antes de encerrar.
* **NF-12** DEVE sobreviver a: reinício do Explorer, troca de resolução/DPI, conectar e desconectar monitores, suspensão e hibernação, bloqueio de sessão, troca rápida de usuário.
* **NF-13** Arquivos de cache ou settings corrompidos DEVEM ser descartados com registro no log, sem erro visível.

## Privacidade

* **NF-20** Nenhum dado sai da máquina: sem telemetria, sem downloads em tempo de execução (os modelos vêm na pasta do app).
* **NF-21** O app NÃO DEVE capturar a tela. Toda análise usa apenas o arquivo do wallpaper.
* **NF-22** O log NÃO DEVE conter conteúdo de imagens; apenas hashes, caminhos, tempos, confianças e motivos.

## Logs

* **NF-30** Log de texto diário em `%LOCALAPPDATA%\DepthClockWin\logs`, mantendo 7 dias.
* **NF-31** Níveis: `Info` (ancoragem, troca de wallpaper, cache hit/miss, desligamento e motivo, tempos de inferência), `Warn`, `Error`.
* **NF-32** Um log por linha, com horário e componente.

## Distribuição

* **NF-40** Publish self-contained x64 numa pasta única (exe + dependências + `models\`), sem instalador. O código do app e do .NET DEVE ir pré-compilado (ReadyToRun), para a inicialização e os primeiros usos de cada caminho de código não dependerem do JIT (NF-06, NF-07).
* **NF-41** Funciona sem privilégios de administrador.
* **NF-42** Não exige o runtime do .NET nem o Windows App SDK instalados na máquina.

## Estratégia de testes

| Nível | O que cobre | Onde roda |
| :--- | :--- | :--- |
| Unitário (`DepthClockWin.Core.Tests`) | Mapeamento Fill, confiança, regras de desligamento, layout dos presets, migração de settings, média de CPU do relatório de recursos, política de recriação do overlay | Qualquer máquina (inclusive WSL) |
| Integração (`DepthClockWin.IntegrationTests`) | Ancoragem real, `Win + D`, click-through, reinício do Explorer, pixel esperado na tela | Windows real com sessão interativa |
| Calibração | Confiança e desligamento com os wallpapers do usuário | Manual, com relatório em tabela |
| Checklist manual | Critérios marcados como manuais em cada fase | Antes de fechar cada fase |

Os testes de integração pressionam `Win + D` e minimizam/restauram janelas, então só rodam quando chamados explicitamente. Capturas de tela ficam desligadas por padrão e só são salvas com uma opção de diagnóstico, como no spike.

## Implementação (2026-12-11)

As metas de desempenho são medidas pelo próprio app e vão para o log; nada é cortado em tempo de execução. Os limites ficam num lugar só (`Core/Diagnostics/ResourceLimits`).

| Id | Como é atendido | Onde ver |
| :--- | :--- | :--- |
| NF-01, NF-03 | Uma amostra por minuto (tempo de CPU e working set, leituras baratas). Uma vez por hora, o log traz a CPU média dos últimos 5 min, o working set, o pico, as threads e os handles. Em repouso (desktop visível, sem inferência, sem Modo Edição), passar de 0,1% ou 120 MB vira `Warn`. | `[Overlay] recursos: ...` |
| NF-02 | Tempo de cada modelo e o total, em toda inferência. Acima de 15 s vira `Warn`. | `[Depth] <hash>: inferência em ...` |
| NF-03, NF-04 | Depois de cada inferência: GC com compactação do LOH (F2-35), depois working set e pico do processo. Acima das metas vira `Warn`. | `[Depth] <hash>: memória depois da inferência` |
| NF-05 | Cada redesenho é cronometrado. Acima de 16 ms vira `Warn`, exceto o primeiro quadro e o quadro que cria o bitmap de um recorte novo. | `[Overlay] redesenho levou ...` |
| NF-06 | Tempo desde o início do processo até o primeiro quadro (relógio pronto) e até o recorte chegar ao overlay (efeito pronto). Só o efeito com máscara do cache entra na meta. Acima de 2 s vira `Warn`. O primeiro quadro é desenhado mesmo com o desktop coberto (F1-31) e o recorte é pedido mesmo coberto, então a medida não depende de haver uma janela por cima. | `[Overlay] relógio pronto ...`, `efeito de profundidade pronto ...` |
| NF-07 | Cada mensagem das janelas Win32 é cronometrada (`NativeWindow`). Acima de 50 ms vira `Warn`. O tempo em loops modais (menu da bandeja) é descontado, porque neles a thread continua despachando mensagens. Disco, hash, inferência e recortes ficam fora da thread do overlay (spec 01). | `[Overlay] <janela> ficou N ms na mensagem 0x...` |
| NF-08 | A thread de trabalho, a de inferência e a do `--calibrate` são `BelowNormal`. O pool de threads nativo do ONNX Runtime nasce com a sessão em prioridade normal, e a API não tem opção de prioridade. Por isso o app compara as threads do processo antes e depois de criar a sessão e baixa a prioridade das novas. O pós-processamento da máscara (`MaskOps`, `Parallel.For`) usa o `BelowNormalTaskScheduler` em vez do ThreadPool do .NET, que é normal. **Verificado em 2026-12-14** (Windows, 20 núcleos, 3 inferências de um wallpaper 3840×2160, prioridade das threads lida de fora do processo): 99,7% da CPU em threads `BelowNormal` (54 do ONNX Runtime, 10 do pós-processamento e a thread que chama). O 0,3% restante em prioridade normal vem da inicialização do processo. | `... N threads do ONNX Runtime abaixo do normal` |
| NF-10 | A thread de profundidade não deixa nenhuma exceção escapar. Um erro inesperado na verificação do wallpaper, no resultado da inferência ou no recorte desliga o efeito (`inference-failed`) em vez de deixar o estado preso. `TaskScheduler.UnobservedTaskException` é registrada. Uma exceção fatal de outra thread é registrada e a fila do log é gravada antes de o processo cair. | `[Depth] erro em ...`, `[App] exceção não ...` |
| NF-11 | O WndProc nunca deixa exceção escapar. Quando uma chega a ele, o app registra a exceção, sai do loop de mensagens, destrói o relógio inteiro (janelas, bandeja, renderer, hooks) e cria outro. Se o relógio recriado falhar em menos de 10 min, o app encerra com código 1. Depois de 10 min estável, a tentativa volta (`OverlayRecoveryPolicy`). | `[App] recriando o relógio ...` |
| NF-12 | Reinício do Explorer (`TaskbarCreated`, janela destruída), resolução, DPI e monitores (`WM_DISPLAYCHANGE`, `WM_DPICHANGED`), suspensão e hibernação (`PBT_APMRESUME*`), bloqueio (`WTS_SESSION_LOCK/UNLOCK`) e troca rápida de usuário (`WTS_CONSOLE_*`/`WTS_REMOTE_*`). Com a sessão desconectada, o desktop conta como coberto. Ao reconectar, o app confere a ancoragem, os monitores e o wallpaper. | `[Overlay] sessão desconectada ...` |
| NF-13 | `settings.json` corrompido é renomeado para `.bad-<data>`; entrada de cache ilegível é apagada (spec 03). | `[Settings]`, `[Cache]` |
| NF-20, NF-21 | Sem código de rede. O app não captura a tela: `GetDC(0)` só serve de destino do `UpdateLayeredWindow`. | — |
| NF-40, NF-42 | `scripts/publish.sh` publica em `dist/DepthClockWin` (Release, self-contained, win-x64, Windows App SDK self-contained, ReadyToRun) e confere o runtime, o WinUI, o `resources.pri`, o ONNX Runtime e os dois modelos. Com ReadyToRun, a pasta passa de 478 para 524 MB (263 MB são os modelos). | — |
| NF-41 | O manifesto declara `requestedExecutionLevel asInvoker`. "Iniciar com o Windows" usa `HKCU\...\Run`, e os dados ficam em `%LOCALAPPDATA%`. O script de publish confere o manifesto. | — |

### Medições

**2026-12-14:** Windows build 26300, 20 núcleos, monitor 1920×1080 a 125%. Wallpaper 3840×2160 lido da cópia do Windows (F2-06). Pastas publicadas em Release, já abertas uma vez. Tempos desde o início do processo, 4 execuções de cada build:

| Build | Relógio pronto | Efeito pronto (cache hit) |
| :--- | :--- | :--- |
| Sem ReadyToRun | 243–526 ms (mediana ~420 ms) | 271–644 ms |
| ReadyToRun | 335–454 ms (mediana ~350 ms) | 372–537 ms |

* Tudo fica abaixo da meta de 2 s (NF-06). O ReadyToRun ganha uns 70 ms na mediana e varia menos.
* O primeiro quadro leva 66–224 ms para ser desenhado, quase tudo na inicialização do Direct2D e das fontes.
* A primeira execução de uma pasta recém-copiada leva de 1 s a 8 s: 4,5 a 6 s se passam antes de o código do app começar. O provável é o antivírus examinando os arquivos novos. Isso acontece uma vez por versão copiada, não a cada inicialização.
* Sem cache, o efeito aparece depois da inferência: 4,6 s neste wallpaper (NF-02).
* Nenhuma mensagem acima de 50 ms (NF-07) nessas execuções, inclusive nas que passaram por uma virada de minuto. Um aviso de 110 ms na primeira virada de minuto, visto numa execução anterior sem ReadyToRun, não se repetiu nelas.
* **Avisos vistos depois, fora das medições acima** (execução das 16:32, já com ReadyToRun): `EditorWindow ficou 246 ms na mensagem 0x202` ao salvar no Modo Edição, `MessageWindow ficou 92 ms na mensagem 0x113` na virada de minuto das 16:35 (desktop coberto) e `redesenho levou 55,9 ms` quando o desktop voltou a ficar visível às 16:38 (NF-05). Ainda não investigados.

**Logon, 2026-12-14** (mesma máquina, reinício completo, versão ReadyToRun instalada em `%LOCALAPPDATA%\Programs\DepthClockWin`, máscara no cache):

| Atraso do Windows (desde o Explorer) | Desde o boot | Relógio pronto | Efeito pronto (cache hit) |
| :--- | :--- | :--- | :--- |
| 26,2 s | 82,0 s | 346 ms | 383 ms |

* O tempo do app fica dentro da meta de 2 s (NF-06) e igual ao de uma inicialização comum: disco frio e antivírus não pesaram. O app começou a escrever no log 106 ms depois do início do processo, e foram mais 240 ms até o relógio pronto.
* Quase todo o tempo que você percebe é do Windows, que abriu o app 26 s depois de o Explorer iniciar. Isso fica fora da meta.
* O app abriu com a tela de bloqueio na frente (`Windows.UI.Core.CoreWindow`, notificação `Busy`). O primeiro quadro foi desenhado por baixo dela (F1-31) e o desktop ficou visível 30 s depois, com o efeito já pronto.
* Ancorou na primeira tentativa: o `DefView` já existia. Nenhum aviso de NF-07 nessa execução.
* Foi um logon só. As execuções das 16:16 (5,7 s) e 16:32 (7,8 s) que aparecem no mesmo log não são logons: a das 16:16 foi aberta à mão com `--autostart` (146 818 s depois do boot), e a das 16:32 foi a primeira execução da pasta copiada para `Programs` às 16:23, o caso do antivírus descrito acima.

### Checklist manual (Windows real)

1. Publicar com `scripts/publish.sh`, copiar `dist/DepthClockWin` para uma máquina sem o .NET e sem o Windows App SDK, e abrir como usuário comum: o app abre sem pedido de UAC (NF-40 a NF-42).
2. Trocar para um wallpaper 4K novo: no log, a inferência leva menos de 15 s e a linha de memória não traz `Warn` (NF-02 a NF-04).
3. Deixar o desktop visível por mais de 1 h: a linha `recursos:` não traz `Warn` (NF-01, NF-03). Conferir também no Gerenciador de Tarefas.
4. Reiniciar o app com o cache pronto: o efeito aparece em menos de 2 s, pela linha `efeito de profundidade pronto ... (máscara do cache)` (NF-06).
5. Usar o app por um dia: nenhuma linha `ficou N ms na mensagem` nem `redesenho levou` (NF-05, NF-07).
6. Ligar "Iniciar com o Windows", sair da conta e entrar de novo: o relógio aparece sozinho e o log traz `iniciado com o Windows` (F1-42, NF-06).
7. Reiniciar o Explorer, trocar a resolução e a escala, conectar e desconectar um monitor, suspender, hibernar, bloquear e trocar de usuário: o relógio volta em todos os casos (NF-12). O reinício do Explorer também tem teste de integração (`scripts/run-integration.sh --explorer`).

### Como medir no logon

1. Abrir o log do dia em `%LOCALAPPDATA%\DepthClockWin\logs\depthclock-YYYYMMDD.log`.
2. Achar a execução do logon pela linha `[App] iniciado com o Windows (F1-42): processo aberto X s depois do boot, Y s depois de o Explorer iniciar`. `Y` é o atraso do Windows até abrir o app; fica fora da meta. Um `X` muito maior que o tempo de um boot indica que o app foi aberto à mão com `--autostart`, não por um logon.
3. Na mesma execução, ler `relógio pronto N ms após o início do processo` e `efeito de profundidade pronto N ms ... (máscara do cache)`. Esses são os tempos do app, contra a meta de 2 s do NF-06.
4. Conferir também `cache hit`, `ancorado:` (se o `DefView` não existisse ainda, apareceriam tentativas de ancoragem, F1-04) e se houve algum `ficou N ms na mensagem` (NF-07).
5. Se o tempo do app passar de 2 s, separar o que é disco frio ou antivírus (o tempo até o log `iniciando`, a primeira linha escrita pelo app) do que é do app (de `iniciando` até `relógio pronto`). Só a segunda parte se resolve no código.

Para desfazer a instalação de teste: desmarcar "Iniciar com o Windows" na bandeja (remove o valor do `Run`), fechar o app e apagar `%LOCALAPPDATA%\Programs\DepthClockWin`.
