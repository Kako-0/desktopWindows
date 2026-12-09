# 06 — Requisitos não funcionais

## Desempenho e recursos

| Id | Requisito | Meta |
| :--- | :--- | :--- |
| **NF-01** | CPU em repouso (média de 5 min, desktop visível) | < 0,1% |
| **NF-02** | Inferência completa (2 modelos + pós-processamento) para wallpaper 4K, em CPU | < 15 s |
| **NF-03** | Memória em repouso, depois da inferência (sessões ONNX descartadas) | < 120 MB de working set |
| **NF-04** | Pico de memória durante a inferência | < 1,5 GB |
| **NF-05** | Redesenho do minuto (texto + recorte em cache) | < 16 ms |
| **NF-06** | Da inicialização ao relógio visível, com cache hit | < 2 s |
| **NF-07** | A thread do overlay nunca bloqueia | > 50 ms |
| **NF-08** | Inferência roda com prioridade de thread abaixo do normal | — |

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

* **NF-40** Publish self-contained x64 numa pasta única (exe + dependências + `models\`), sem instalador.
* **NF-41** Funciona sem privilégios de administrador.
* **NF-42** Não exige o runtime do .NET nem o Windows App SDK instalados na máquina.

## Estratégia de testes

| Nível | O que cobre | Onde roda |
| :--- | :--- | :--- |
| Unitário (`DepthClockWin.Core.Tests`) | Mapeamento Fill, confiança, regras de desligamento, pontuação, NMS, cor automática, layout dos presets, migração de settings | Qualquer máquina (inclusive WSL) |
| Integração (`DepthClockWin.IntegrationTests`) | Ancoragem real, `Win + D`, click-through, reinício do Explorer, pixel esperado na tela | Windows real com sessão interativa |
| Calibração | Confiança e desligamento com os wallpapers do usuário | Manual, com relatório em tabela |
| Checklist manual | Critérios marcados como manuais em cada fase | Antes de fechar cada fase |

Os testes de integração pressionam `Win + D` e minimizam/restauram janelas, então só rodam quando chamados explicitamente. Capturas de tela ficam desligadas por padrão e só são salvas com uma opção de diagnóstico, como no spike.
