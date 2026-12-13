# AS RM — mapa de módulos (C#)

Estado de 28/10/2026, depois da fase 2. **Cada módulo é uma pasta.** Para mexer num módulo:
1. leia a linha dele no índice;
2. abra só a sua seção (`Grep "^## A-<MODULO>"`);
3. abra só os arquivos que a seção cita.

As etapas do fluxo de pranchas (scripts PS/Python e os contratos JSON) estão em `ETAPAS.md`; o contrato com o Revit, em
`../CONTRATO_REVIT_AS.md`; a tabela de caminhos antigos → novos, em `_historico/antes-fase2-20261028/MOVIMENTOS.md`.

## Como o código está organizado
- **Uma DLL** (`RMV1.dll`) compila `base/**` (namespace `RMV1.Base.*`; fora `base/runtime`, que são scripts), `Flow/` (`RMV1.Fluxos`), `src/**` e `../RVT_RM/RM_Icones.cs`.
- A ordem de compilação é ordinal pelo caminho e o build é determinístico.
- Classes grandes são `partial`, em vários arquivos da mesma pasta (às vezes de pastas vizinhas, como `Desenhista`). Os nomes dos arquivos mantêm a ordem dos campos estáticos com inicializador: ao criar ou renomear uma parte, prove com `Plugins/Ferramentas/comparar_dll.ps1` (o `.cctor` não pode mudar).
- Os `*.Ensaios.cs` (ensaios e diagnósticos de desenvolvimento, sem chamador no plugin, acionados pelo nome via PAGCH_EXEC/DevLoader) saíram do build em 28/10/2026, com o resto do código sem uso: estão em `_historico/codigo-sem-uso-20261028/` (mesmo caminho relativo), fora do build e das buscas. Ver "Código sem uso".
- Testes acham o código pelo NOME (`Testes/Plugins/AS_RM/tests/Fontes.ps1`: `Fonte`, `TextoClasse`, `TextoNamespace`). Mover ou dividir arquivo não quebra teste; renomear CLASSE ou trecho testado, sim.

## Índice
| Módulo | Pasta / arquivos | Teste rápido (offline) |
|---|---|---|
| A-HOST | `src/Host/` (RMV1_App.cs = App+Ribbon; RMV1_Comandos*.cs = Commands; RMV1_PrepararSmlx.cs; RMV1_SalvarModelo.cs; RMV1_Release.cs; RMV1_RegistroCom.cs = AS no ROT pelo PID) | test-command-scope, test-painel-ligacoes, test-smlx-mensagem, test-lote1-ensaio, test-as-instancia, test-instalador-pendente |
| A-TRAVA | `src/Job/RMV1_PlatformExecutor.Trava.cs` | test-revisao-111 |
| A-API | `src/Api/` + `mcp/rmv1_mcp.py` | test-rmv1-mcp.py, test-file-hash-cache |
| A-MCP (2.0) | `src/Mcp/` + `mcp/asrm_mcp.py`, `mcp/ferramentas.json`, `mcp/conhecimento/` | test-mcp.py (lista única C#×JSON, protocolo, pipe com AS falso, folhas) |
| A-FLUXO-HOST | `src/FluxoHost/` (RMV1_Runtime.*.cs, RMV1_ModelGeometry.cs) | test-materials-integration (texto) |
| A-FLUXOS | `Flow/` + `src/Fluxos/` (+ `PlatformSettings` em `src/Job/RMV1_JobPolicy.cs`) | test-snapshot-safety, test-platform-options, test-simulado-fluxos |
| A-JOB | `src/Job/` (PlatformExecutor.*, JobPolicy, Platform, NativeReview) | test-job-policy, test-numbering, test-job-recovery.py, test-platform-delivery.py |
| A-ANDAMENTO | `src/Andamento/` | test-progress |
| A-MATERIAIS | `src/Materiais/` | test-materials, test-materials-integration |
| A-EMISSAO | `src/Emissao/` + `scripts/emissao_rmv1.py` | test-emission-host-compile, test_emissao_rmv1.py |
| A-PLANO-REVIT | `src/PlanoRevit/` | test-revisao-111 |
| A-CHAPAS | `src/Chapas/` (+ `../Comum`) | test-chapas-geometria, test-cone-calibracao, test-furos-contrato, test-regras-duplicadas |
| A-PLANIFICACAO | `src/Planificacao/` + `scripts/gerar_folhas_planificacao.py` | test-planificacao, test-folhas-planificacao.py, test-regras-duplicadas |
| A-FUROS | `src/Furos/` (+ `../Comum`) | test-furos-serie, test-furos-contrato, test-regras-duplicadas |
| A-MARINHEIRO | `src/Marinheiro/` (+ `../Comum`) | test-regras-duplicadas (só as regras) |
| A-DESENHO | `base/Desenho/` | nenhum (host) |
| A-COTAS | `base/Cotas/` | test-folhas-acabadas-dentro (só o "camadas" do MEDIR_DETALHES, por texto; o resto é host) |
| A-REVISAO | `base/Revisao/` | nenhum (host) |
| A-PRANCHAS-API | `base/Pranchas/PAG_ASTools.cs` | nenhum (host) |
| A-FABRICACAO | `base/Fabricacao/` | test-numbering, test-first-fabrication |
| A-MODELO | `base/Modelo/` | nenhum (host) |
| A-GUARDA-CORPO | `base/GuardaCorpo/` (+ `../Comum`) | test-revisao-111 (texto), test-regras-duplicadas (constantes, balaústres da escada, CH01) |
| A-PAINEL | `base/Painel/` | test-revisao-111, test-simulado-fluxos (texto) |
Os testes ficam em `Testes/Plugins/AS_RM/tests/` (bateria: `Testar_Tudo.ps1` ou `Plugins\Testar_AS_RM.cmd`). As regras
partilhadas com o Revit (`../Comum`, ver `Comum/LEIA-ME.md`) têm a rodada rápida `Testar_Tudo.ps1 -Modulo COMUM`.

## A-HOST — inicialização, faixa "AS RM 1.1" e roteamento dos comandos (`src/Host/`)
- **Arquivos:**
  - `RMV1_App.cs`: `App` (Initialize liga `FlowPolicy.PlateDevelopmentHandles`; o Idle chama `Ribbon.Create` e `ApiBridge.Poll` em try separados) e `Ribbon` (27 botões, 7 painéis); leva os `[assembly:]`.
    Desde 28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`, item 10) o painel **Revisão** (Próximo problema, Linha da cota, Número no meio, Mover marca de corte,
    Emitir PDF final = `RMV1P_ETAPA pdf,dwg,qualidade,revisao_manual`): a aba antiga "BIM Engineering Suite" nunca aparece. Botão com argumento: o
    `test-painel-ligacoes.ps1` lê o comando como a 1ª palavra.
  - `RMV1_RegistroCom.cs` (06/11/2026): registra o `AcadApplication` deste processo no ROT como `!RMV1.AcadApplication.<pid>` (item moniker, registro fraco) no Initialize/Idle (até 20 tentativas) e revoga no Terminate/BeginQuit. Os scripts acham o AS do job por esse nome (`TP/ferramentas/as_instancia.ps1`, ETAPAS.md E-HELPERS) mesmo com o Plant 3D/AutoCAD abertos. O prefixo é o mesmo nos dois lados (`test-as-instancia.ps1`).
  - Instalador (06/11/2026, `Instalar_RMV1.ps1` + `scripts/Instalar_RMV1.Funcoes.ps1` + `scripts/Atualizar_Carga_RMV1.ps1`): `Platform="ADVS"` (só o Advance Steel carrega; a carga do registro no AutoCAD/Plant 3D sai, com backup); pasta por versão em `Contents\`; `-Instalar` só recusa com o pacote EM USO (módulo carregado, job/python dele); `-Pendente` com o AS aberto acrescenta a versão e troca o PackageContents.xml sem mover nada em uso (a DLL carregada fica: a ponte de API não perde o próprio arquivo); `-Limpar` arquiva o antigo depois de reiniciar. Teste: `test-instalador-pendente.ps1`.
  - `RMV1_SalvarModelo.cs` (28/10/2026, pura; item 1): `SalvarModelo.Decidir/Fila/SalvarNoFim` e os textos; `ComandoInterrompido`.
    Os botões que exigiam modelo salvo perguntam "O modelo tem alterações não salvas. Salvar agora (QSAVE) e continuar?" (`Commands.Salvo`,
    chamado por `Profile(comando)` e pelos comandos que chamavam `GuardSaved`): Sim = QSAVE e segue (comando de sessão: `_.QSAVE <comando>`
    na fila, o comando repete); Não = nada feito (só a linha de comando). A API continua recusando o modelo sujo. Chapas do Revit e
    Detalhar chapas salvam no fim o que eles mesmos alteraram (`SalvarNoFim`: só se o modelo estava salvo antes).
  - `RMV1_Comandos.cs`: parte comum de `Commands` (Platform, Profile, Legacy, Run, Summary, Report, Python, Panel, Options, NextStep, Register, ChooseParts).
  - `RMV1_Comandos.GuardaCorpo.cs`: RMV1_GUARDA_VIGA/ESCADA/PLANO.
  - `RMV1_Comandos.Caldeiraria.cs`: RMV1_CHAPAS(_POS), RMV1_PREPARAR_SMLX, RMV1_CHAPAS_DETALHAR, RMV1_MARINHEIRO(_POS).
    Desde 28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`): os planos abrem na pasta do DWG (`PlanoDialogo`, item 7); Chapas do Revit recusa DWG nunca salvo (item 15)
    e termina com o resumo por ITEM (`FimChapas` → `PAGold.Chapas.ResumoChapas`, item 6); marinheiro com resumo em janela (item 5);
    Preparar SMLX confere o plano logo depois de escolhido (`PrepararSmlx.ConferePlano`: sem chapa anel/cone = "Este plano não tem
    chapas de anel/cone (virola, cone): não há nada a preparar no SMLX. Importe o SMLX original.", item 20).
  - `RMV1_PrepararSmlx.cs` (28/10/2026, pura): `PrepararSmlx.Mensagens(arquivo, stdout, stderr)` monta o diálogo e o texto do
    histórico de comandos do RMV1_PREPARAR_SMLX a partir da saída do `scripts/corrigir_smlx_chapas.py`: contagens e os `avisos`
    (chapa anel/cone do plano fora da conferência dos arcos; até `AVISOS_NO_DIALOGO` = 10 no diálogo, todos no histórico; sem a
    chave no JSON, as linhas "AVISO: " do stderr). Sem aviso, o diálogo é o de antes. Teste: `test-smlx-mensagem.ps1` (com a saída
    real do script). Fecha o E-FRAGIL "chapa ignorada sem aviso" (`ETAPAS.md`).
  - 29/10/2026: o `corrigir_smlx_chapas.py` também tira do SMLX os **parafusos soltos** (`CGREXBoltPattern` sem peça ligada,
    `m_tabConnectedObjects_SIZE = 0`, que nenhum objeto cita; chave `parafusos_removidos` no JSON, dita no diálogo). Motivo: furo
    oblongo feito com parafuso no Revit (gambiarra) virava parafuso solto ao lado do tubo no AS. O SMLX traz os rasgos do tubo
    (`CGREXHole` tipo 1, Ø42,7 x 680 mm, 4 a 90°) e o AS os importa (`AstConnHoleBeamRepr`). Teste: `test-smlx-chapas.py` bloco 8.
  - 30/10/2026, REVISÃO DOS DEPENDENTES do mapeamento de tubos (`GTCMapping.Profile_Exports_Conversion`):
    - nativos e explícitos agora: 1-1/4" (22001, 22009), 1" (22026, 22029, 22030, 22032), 3" (22025, 22027), 4" (22031), 6" (22024);
    - **LIDO DO REVIT (30/10, cópia do projeto REV01.1; família `TUBO REDONDO` com 12 tipos e `Tubo redondo1` com 2)**: sem linha
      própria ficaram `10"SCH.40`, `2" SCH.40S`, `1.1/2" SCH.40S`, `2.1/2" SCH.40S`, `3/4"SCH.40S`, `1.1/4"SCH.40` (sem espaço) e, em
      `Tubo redondo1`, `1.1/4"SCH.40` e `1"SCH.40`. APLICADO em 30/10/2026 (autorizado pelo usuário; backup
      `gtcmapping-20261030081753`; chaves 22037-22044) e conferido por importação de um SMLX de teste com esses tipos (2"→`Pipe2STD`,
      10"→`Pipe10STD`, 3/4"→`Pipe3/4STD`); **atenção:** na 1ª importação do 3/4" o AS abriu uma janela "Conversão de seção" (3/4"SCH.40S)
      e, numa 2ª importação igual, não abriu; o perfil final foi o nativo. Se aparecer, pode escolher Ignorar e conferir o perfil: `Plugins/Ferramentas/Adicionar_Mapeamento_Tubos_Revit.ps1 -Aplicar|-Reverter` (8 linhas novas, chaves a partir de 22037, destino
      `AISC 15.0 Pipe Std`). Tamanhos fora desta lista (5", 8", 12" etc.) continuam caindo na regra geral;
    - **NÃO mapeados** (1/2", 3/4", 1-1/2", 2", 2-1/2", 3-1/2", 5", 8" e maiores) caem na regra geral `^(.+)$` → `PAG Tubo SCH`
      (linhas 22018-22020), a tabela `EXT_PAG_Tubo_SCH` inserida por SQL (54 perfis, os mesmos nomes também duplicados em
      `EXT_AISC15_Pipe_Std`): mesmo risco do 3" (corte e geometria; causa provável nas notas de 13/10: perfil de tubo inserido por SQL não
      ganha geometria direito). Falta saber como o Revit nomeia esses tipos para escrever as linhas;
    - código do plugin (C#, Python, scripts do AS): **nada depende** dos nomes antigos (`TUBO n” SCH40`, `Pipe 4 Std`); marinheiro e
      guarda-corpo já usam `AISC 15.0 Pipe Std` (`Pipe1STD`, `Pipe1-1/4STD`, `Pipe1-1/2STD`);
    - desenhos já importados ficam com o perfil antigo; U/cantoneira/barra chata PAG (22003-22022) não foram revisados quanto a furo.
  - 29/10/2026, **o furo não cortava por causa do PERFIL**, não da importação: a tabela do AS `GTCMapping.Profile_Exports_Conversion`
    (linhas 22025 e 22027) mandava o tubo 3" (`Tubo redondo` + `3"SCH.40`) para o perfil PAG `PAG Tubo SCH / TUBO 3” SCH40`; com o nativo
    `AISC 15.0 Pipe Std / Pipe3STD` a furação cortou de primeira (confirmado pelo usuário). Trocado por
    `Plugins/Ferramentas/Aplicar_Mapeamento_Tubo3STD.ps1 -Aplicar` (backup do .mdf em `AS_RM/instalacao_backup/gtcmapping-*`; `-Reverter`
    desfaz; só com todos os acad.exe fechados). Só vale para importações novas. O 6" e o 1" ainda mapeiam para `PAG Tubo SCH`
    (linhas 22024, 22026, 22029..): mesmo risco se receberem furo. APLICADO em 30/10/2026 (autorizado pelo usuário; backup gtcmapping-20261030073436): `Plugins/Ferramentas/Aplicar_Mapeamento_Tubos_Nativos.ps1 -Aplicar|-Reverter` (6", 4", 1" -> `Pipe6STD`/`Pipe4STD`/`Pipe1STD`, que existem no catálogo; precisa de autorização do usuário nomeando o script).
  - `RMV1_Comandos.Fluxo.cs`: Verificar/Gerar/Lista/Importar/Entregar/Completo, Marcas, Tags, Andamento, Retomar, Pasta, `RMV1_API`.
    Dados de emissão (RMV1_OBRA): finalidade pela tabela N-381 da lista única `RMV1.Base.Painel.Finalidades` e botão Cancelar (item 9).
  - `RMV1_Release.cs`: versão 1.1.1.
- **Usa:** quase todos os módulos; `Obra.Achar` (A-PAINEL); os comandos legados RMV1GC/RMV1CE/RMV1PLANO/RMV1P_CONFIG, enviados por SendStringToExecute.
- **Dados:** `<dwg>.rmv1.obra.json`.
- **Cuidado:**
  - ciclo com A-JOB (`Ribbon.Requery`);
  - `RMV1_API` é uma 2ª API, sem GuardIdle e sem conferir modelo salvo;
  - `RMV1_CHAPAS_POS` e `RMV1_MARINHEIRO_POS` não têm trava;
  - "PLATAFORMA_GUARDA_CORPO" aparece literal em ≈15 lugares.

## A-TRAVA — exclusão mútua de execuções
- **Arquivos:**
  - `src/Job/RMV1_PlatformExecutor.Trava.cs`: `LegacyRunning`, `HostBusy`, `BusyReason`, `GuardIdle`, `Refuse`, `StartFromLegacy`, `LockHost/Unlock`;
  - o estado (campos) fica em `RMV1_PlatformExecutor.Estado.cs`;
  - a trava fica em `%LOCALAPPDATA%\R.M.V1\platform-<pid>.lock`.
- **Usado por:**
  - App (≈18 handlers e `CanExecute`), ApiBridge, FurosAS, PlanoRevit;
  - `Flow/PAG_FluxosNative.cs`;
  - `base/Painel` (`Executor.Rodando`).
- **Cuidado:**
  - os comandos `RMV1T_*` **não podem** ter a trava: o job os chama por COM, e o test-revisao-111 exige isso;
  - as cadeias por SendStringToExecute (cones, marinheiro) não contam como "ocupado".

## A-API — ponte local por fila de arquivos + cliente MCP
- `src/Api/RMV1_ApiBridge.cs`, `src/Api/RMV1_FileHashCache.cs`, `mcp/rmv1_mcp.py`.
- **Ações:**
  - leitura: inspect, plan, materials-plan, verify, drawing-data, platform-status;
  - escrita: configure, adopt, generate, materials-apply, deliver, fill-missing-marks, platform-*.
  - Escrita é recusada com o modelo não salvo (dirty).
- **Dados:** `%LOCALAPPDATA%\R.M.V1\API\<pid>-<guid>\` (session.json, requests/, running/, results/, bridge-error.json); contratos `rmv1.api.session/request/result` v1.
- **Cuidado:**
  - ações e esquema do `configure` duplicados em C# e Python;
  - `PROFILES` duplica `FlowPolicy.Profiles`;
  - SHA ora em maiúsculas, ora em minúsculas.

## A-MCP — o plugin como servidor MCP para o Claude Code (AS RM 2.0, 07/11/2026; `src/Mcp/` + `mcp/`)
- **Caminho:** Claude Code ⇄ `mcp/asrm_mcp.py` (stdio, só biblioteca padrão + PyMuPDF do runtime) ⇄ pipe `\\.\pipe\asrm2-<pid>`
  (`PipeOptions.CurrentUserOnly`; 4 bytes de tamanho + JSON UTF-8; `protocolo` = 1 nos dois lados) ⇄ `McpHost` dentro do AS.
- **Arquivos:**
  - `RMV2_McpHost.cs`: pipe (fio próprio), fila, `Drenar` no fio principal (Idle + `BeginInvoke` de um Control oculto); só executa com o
    AS livre (`IsQuiescent`, sem `CommandInProgress`, sem janela modal, sem job — salvo `DuranteJob`); pedido que não começou a tempo
    volta com "nada foi feito"; arquivo de sessão `%LOCALAPPDATA%\R.M.V1\MCP\sessao-<pid>.json`; auditoria `auditoria.jsonl`.
  - `RMV2_McpFerramentas.cs`: `[Ferramenta(nome, Escrita, Contexto, EsperaMaximaS, DuranteJob)]`, `Executar` (padrão Aplicacao =
    `LockDocument` no fio principal; Comando = `ExecuteInCommandContextAsync`, que **travou a fila no ensaio de 07/11/2026** — não usar
    sem novo ensaio), `A` (argumentos), `Guardas.ModeloSalvo`.
  - `RMV2_McpModelo.cs`: estado, resumo_modelo, listar_pecas, conjuntos, objeto, folhas, fluxo_plano/verificar/job (leituras; usam
    `Runtime.Inventory`, as mesmas massas da lista).
  - `RMV2_McpImagem.cs`: imagem_do_modelo (GraphicsSystem off-screen; não mexe na vista do usuário). Ensaiado no host 07/11/2026
    (Plataforma_e15: 431 objetos, 1,4 s); enquadra pelas peças (AtomicElement) e oculta câmeras/pontos/planos do AS.
  - `RMV2_McpCodigo.cs`: csharp_leitura (acesso descartado + transação abortada) e csharp_escrita (só com modelo salvo); Roslyn do
    AutoCAD 2027 (referenciado no `build.ps1`), assembly em contexto descartável; trechos em `%LOCALAPPDATA%\R.M.V1\MCP\codigo\`.
  - `RMV2_McpComandos.cs`: RMV1_MCP_ESTADO/LIGAR/DESLIGAR/AUDITORIA/CONECTAR (aba "AS RM MCP", em `RMV1_App.cs`).
  - **Ferramentas de 11/11/2026 (31 no total; FONTES compiladas e testadas offline, NÃO instaladas nem ensaiadas como ferramenta no host):**
    - `RMV2_McpDocumentos.cs`: `abrir_modelo` (Sessão, PodeSemSalvar; `DocumentManager.Open` + `MdiActiveDocument`; só ativa se já
      estiver aberto; recusa com job). É a ÚNICA ferramenta que troca o documento ativo.
    - `RMV2_McpInterferencias.cs`: `interferencias` (leitura). `ModelerBody.GetUnderlyingModeler()` devolve **null** no AS 2027 (não há
      `IModeler.Intersect`): o método é caixas dos sólidos → sementes (arestas de um sólido que atravessam o outro, pelo
      `IntersectWith(LineSeg3d)` filtrado ao segmento — a API trata como reta infinita —, e vértices dentro) → amostragem em grade com
      `Body.Contains` (inclui a fronteira; ~20 µs). Volume aproximado; filtra por `volume_min_mm3` (500) e `espessura_min_mm` (1,0).
      Só `StraightBeam` e `Plate` exata (ler corpo de outros tipos já derrubou o AS). O algoritmo foi provado no host por
      `csharp_leitura` (plataforma 1010: 121 peças, 139 pares de caixas, ~5 s).
    - `RMV2_McpPecas.cs`: `cortar_peca` (escrita; `simular` desfaz e não exige modelo salvo). `BeamShortening.Set(ponto, normal, ponta)`;
      ponta sem corte ganha `new BeamShortening(ponta,0)` + `AddFeature`; confere o plano nos vértices do sólido (viga reta) e não grava
      se a conferência falhar. O sinal da normal não importa.
    - `RMV2_McpFolhas.cs` (11/11/2026): `folha_corrigir` ganhou `apagar_marca` (rótulo de peça REPETIDO; `PAG_RevCorrigir.cs`), texto de
      marca até 120 mm (cota continua em 40 mm) e 40 ajustes por chamada.
    - `RMV2_McpFluxoEtapas.cs` + `src/Job/RMV1_EtapasAvulsas.cs` + `PlatformExecutor.StartStages`: `fluxo_etapas` roda etapas avulsas
      como job (`operation` = `stages` no `job.json`). `EtapasAvulsas` decide etapa por etapa do switch de `Fluxo_Pranchas_PAGold.ps1`
      (permitida ou recusada com motivo; `test-mcp.py` falha com etapa do fluxo sem decisão) e respeita `JobPolicy.Enabled`.
      `JobPolicy` não mudou.
    - `mcp/asrm_mcp.py`: `publicar_entrega` (servidor; não toca no AS): backup datado da emissão (pasta irmã `<emissão>_backup_AAAAMMDD`
      ou `pasta_backup`, uma vez por dia), espelho por robocopy `/MIR`, `copias`, `simular`, resumo de conferência (caderno, pesos
      totais lidos do PDF, NC/DXF) e registro em `%LOCALAPPDATA%\R.M.V1\MCP\publicacoes.jsonl`. Sem caminho de projeto fixo.
  - `mcp/ferramentas.json`: **fonte única** de nomes, descrições e esquemas (o C# só tem os nomes; `test-mcp.py` confere os dois lados).
  - `mcp/conhecimento/*.md`: recursos (`asrm://conhecimento/...`) com o modo de trabalhar e os critérios de revisão de sênior.
- **Cuidado:** ferramenta nova = método `[Ferramenta]` + entrada em `ferramentas.json` (com `sessao`). Leituras seguem A-4
  (FilerObject descartado dentro do `DocumentAccess`; derivados num acesso só com `DiscardAllChanges`). A antiga A-API continua.

## A-FLUXO-HOST — adaptador nativo do fluxo por perfil (`src/FluxoHost/`, partial `Runtime`)
- **Arquivos:**
  - `RMV1_Runtime.Ambiente.cs`: Model, Home, Hash, Save, Output, Issue, GuardSaved, `WorkingDatabaseScope`; `IssueSettings`; leva os campos estáticos.
  - `RMV1_Runtime.Config.cs`: SyncModelPath, EnsureConfig, DraftConfig, Configure.
  - `RMV1_Runtime.Pranchas.cs`: RegisteredSheets, NativeIssues, ActiveSheets, Adopt, Plan, DrawingDiagnostics, Paper, DrawingCode.
  - `RMV1_Runtime.Materiais.cs`: Inventory, ReadTable, Measure, MeasureDatabase, Required, Materials, MaterialsGlobalOnly; `CadState`.
  - `RMV1_Runtime.Geracao.cs`: GenerateStart/GenerateFinish (Generate), Verify, Deliver.
  - `RMV1_Runtime.ArranjoTanque.cs`: arranjo geral do tanque (GenerateArranjo, ArranjoPendencias, GerarDiag); script `base/runtime/Scripts_Claude/arranjo_tanque.ps1`.
  - `RMV1_ModelGeometry.cs`.
- **Dados:** `<dwg>.rmv1.fluxo.json` (+ `.origem.json`), `<dwg>.pagfluxo.json`, `<dwg>.rmv1.obra.json`, `Automacao_RMV1/<dwg>/<perfil>/` (estado, indice_pranchas, adocao, plano, conferencia-rmv1).
- **Cuidado:**
  - `Runtime.Model` (documento ativo) funciona como contexto global, e `Measure` troca o `MdiActiveDocument`;
  - `Hash` devolve maiúsculas;
  - `Issue` é chamado por **reflexão** pelo Detalhamento (A-CHAPAS).

## A-FLUXOS — política e detalhamento nativo por perfil (`RMV1F_*`)

- **Folha única de peças (31/10/2026):** chapas e vigas numa folha DP só, quando o projeto é pequeno (decisões do usuário: AUTOMÁTICO se couber numa A1, código DP-01, volta para DP e DV se não couber).
  Código: `src/Fluxos/RMV1_FlowSafety.cs` (`FlowPolicy.MergePartJobs`, `FitsOneSheet`, `PartsKind = "pecas"`, `FlowSettings.SeparatePartSheets`, `FlowPart.Footprint*`) e `Flow/PAG_FluxosCore.cs`
  (`Plan` troca os jobs "chapas" e "vigas" por UM job "pecas"; `AssignCodes` dá à folha "pecas" o prefixo e a numeração do grupo chapas; `CheckSheetLimit` e `CoverageIssues` a tratam como peças).
  Tamanho das peças vem do AS (`PAG_FluxosNative.cs`: menor retângulo da chapa, comprimento da viga, quadrado da viga curva). A decisão olha o `estado.json` anterior: projeto já detalhado
  NÃO muda de formato sozinho. Desligar: caixa "Chapas e vigas em folhas separadas" em Perfil e opções, ou `configure` com `"mergePartSheets": false`. Outros pontos que aceitam "pecas":
  `RMV1_Materials.cs` (lista e tipo de prancha), `RMV1_EmissionHost.cs`, `emissao_rmv1.py`, `RMV1_Runtime.Pranchas.cs` (adoção), `RMV1_Runtime.Geracao.cs` (ordem), `RMV1_PlanificacaoPolicy.cs` (FP depois das peças).
  Testes: `test-snapshot-safety.ps1` (plano, códigos, limite, cobertura).
- **`Flow/PAG_FluxosCore.cs`:** DTOs e FlowPolicy.
  - 28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`; testes em `PlatformOptionsRegression.cs`): item 2 — com "Modelo completo" o `Validate` não exige a lista guardada e o
    `Plan` usa as peças do modelo ATUAL (`ScopeWithDevelopments`: tanque só com chapas do Revit passa a gerar); o `FlowRunner.Plan` regrava a
    lista; lote escolhido com peças que sumiram = UMA pendência (`LoteSumido`: "N de M peça(s) do lote escolhido não existem mais…");
    item 19 — `Summary`/`BlockerSummary`: conjuntos sem principal e peças sem marca viram uma linha cada, em linguagem do usuário (nomes das
    peças por `FlowPart.Nome`, nunca gravado), a ordem certa (principal antes de Completar ITEM) e o caminho completo do `plano.json`
    (`PendenciasArquivo`); o Completar ITEM recusa com o mesmo texto.
  - item 3 (`RMV1_OptionsPolicy.cs`, `PAG_FluxosForm.cs`, `Runtime.DraftConfig`): DWG sem perfil salvo = perfil sugerido pelo atributo 9 das
    peças (`SuggestProfile`: guarda-corpo do plugin → Plataforma; PAGCH → Tanque), com aviso no topo; sem sugestão, Salvar pede confirmação.
- **`Flow/PAG_FluxosNative.cs`:** FlowStore, NativeModel, FlowRunner (`DrawingDetails`), FlowCommands, FlowQueue, FlowApplication.
- **`Flow/PAG_FluxosForm.cs`:** FlowOptionsForm.
- **`Flow/Ler_Processos.ps1`.**
- **Partes `partial` em src:**
  - `src/Fluxos/RMV1_FlowSafety.cs`: DevelopmentKind, PlateDevelopmentHandles, UnsavedObjectChanges, ScopeWithDevelopments, ResolveShopTopology, AssemblyTopologyIssues;
  - `src/Fluxos/RMV1_OptionsPolicy.cs`;
  - `src/Job/RMV1_JobPolicy.cs` (`PlatformSettings`).
- **Dados:** esquema de `<modelo>.rmv1.fluxo.json`, lido de 6 formas (FlowStore, `Fabricacao.ExigirFluxoLegado`, Painel, Fluxo PS, `opcoes_execucao_rmv1.ps1`, `emissao_rmv1.py`).
  - Os nomes de `PlatformSettings` viram chaves JSON lidas por reflexão.
- **Cuidado:** o Core **não compila sozinho** (precisa das partes de src).

## A-JOB — job da plataforma (etapas PS/Python) → detalhes em `ETAPAS.md` (`src/Job/`)
- 28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`, item 13): `RMV1_ArquivoRepetido.cs` (pura): leitura/gravação do job.json e a gravação do job.log repetem
  "Acesso negado"/arquivo em uso (6 vezes, 0,05–1,6 s, como o `emissao_rmv1.py`); o `Check` do Idle virou `try{CheckNow()}`: falha vira
  aviso único na linha de comando e nova tentativa em 5 s, nunca exceção no AutoCAD.
- **Arquivos:**
  - `RMV1_PlatformExecutor.Estado.cs`: campos/estado;
  - `RMV1_PlatformExecutor.Execucao.cs`: Config, Latest, Geometry, ConfigSnapshot, Start, Launch, Check, RunPython, Status, Cancel, Resume;
  - `RMV1_JobPolicy.cs`: Stages, Recoverable, Enabled;
  - `RMV1_Platform.cs`: marcas — `PlatformJob.ReadMarks/CaptureNumberingMarks/RequireNumberingMarksUnchanged`;
  - `RMV1_NativeReview.cs`.
- **Usa:**
  - de `base`: `Obra.Achar`, `FormGerar.GenerationStages` (internal), `Desenhista.RevisarCotas`;
  - scripts `Legacy/.../Executar_Job_RMV1.ps1` e `entrega_rmv1.py`.
- **Cuidado:**
  - os ids das etapas existem em 6 lugares (`ETAPAS.md` E-HELPERS);
  - o job.json é escrito em C#, PS e Python;
  - a trava do snapshot (`snapshotSha256`, conferida pelo `Resume` e pelo `Executar_Job_RMV1.ps1`): desde 28/10/2026 o diário
    (`job_state_rmv1.py`) a re-arma no fim da etapa arranjo, que grava `pranchas`/`ga_tabelas` no `obra.json`, só se nada mais mudou
    (`ETAPAS.md`, E-FRAGIL; registro em `snapshotRearmes`). Teste: `test-job-recovery.py` (classe `SnapshotDoArranjo`, com o script
    real do arranjo e o `Executar_Job_RMV1.ps1` real).

## A-ANDAMENTO — janela de progresso (`src/Andamento/`)
- `RMV1_Progress.cs`, `RMV1_ProgressState.cs`, `RMV1_ProgressWindow.cs`.
- 28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`):
  - item 4: `ProgressState.CleanLog` tira da janela as linhas `RMV1_PROGRESS {json}` e o registro cru do PowerShell ("No …ps1:171
    caractere:3", `+ CategoryInfo`, `+ FullyQualifiedErrorId`, PT e EN); vale também para a causa do erro (`Read`). O job.log fica completo
    (teste: `ProgressRegression.cs`, com o trecho real do ensaio);
  - item 5: `RMV1_ResumoResultado.cs` (pura) + `RMV1_Janelas.cs` (`ResultadoJanela`, `PlanoDialogo`): resumo em janela de Plano do Revit,
    Painel na viga, Corrimão escada e Escada marinheiro (1ª linha, N erros/avisos, os primeiros, "Texto completo no histórico de
    comandos (tecla F2)."); diálogo de plano do Revit na pasta do DWG (item 7). Usados por `src/Host` e `base/GuardaCorpo`.
  - Lê job.json, os últimos 64 KiB do job.log e cancel.json.
  - Mostra "Concluído com N pendência(s)".
  - `PlatformOptionsDialog` (sem uso) saiu em 28/10/2026.

## A-MATERIAIS — lista de materiais (`src/Materiais/`)
- `RMV1_Materials.cs` (DTOs + MaterialsAdapter), `RMV1_PaperGeometry.cs`; a parte que toca o host está em `src/FluxoHost/RMV1_Runtime.Materiais.cs`.
- **Usa:** `Desenhista.DesenharTabelas`, `PlanificacaoFlow.FillMasses`, `FlowRunner.DrawingDetails`.
- **Dados:** `<saída>/materiais/` (materiais.json, 2 CSV, materiais-tabelas.json no formato table spec, estado-cad.json, readback.json).
- **Cuidado:** o ProofHash serializa o pacote inteiro: propriedade nova muda a prova.

## A-EMISSAO — emissão PDF/DWG das pranchas conferidas (`src/Emissao/`)
- `RMV1_EmissionHost.cs`, `Runtime.Deliver` (`RMV1_Runtime.Geracao.cs`), `scripts/emissao_rmv1.py`, `scripts/Emitir_RMV1.ps1`.
- O `RMV1_BridgeCore.cs` (não ligado a nada; só o teste usava) saiu em 28/10/2026 para `_historico/codigo-sem-uso-20261028/src/Emissao/`;
  a suíte `test-bridge-core.ps1` foi aposentada (`Testes/Plugins/AS_RM/testes_antigos/`). O `EmissionHost.LastRunDirectory` (só gravado) também saiu.
- **Dados:** emissao.config.json → host-request.json → run.json → host-result.json (`rmv1.emission.*`).
- **Gravação dos JSON (decisão do usuário, 28/10/2026):** `write_json` grava num temporário `.rmv1-*.tmp` e troca pelo destino
  (`retry_on_permission_error`): um `PermissionError` ("Acesso negado" passageiro do OneDrive ou do antivírus; no Windows também a
  violação de compartilhamento) é repetido 6 vezes, com esperas de 0,05 a 1,6 s (`REPLACE_WAITS`, ~3,2 s no total). Se não passar,
  a etapa falha com o erro original e o temporário é apagado. É a única troca atômica do módulo (o `archive_update_sidecars` só
  move o `.upd` do AS, sem temporário). Testes: `test_emissao_rmv1.py` (falha passageira; falha que não passa).
- **Cuidado:** a lista de permissões é por **texto** (`RMV1T_PUBLICAR`, `RMV1T_DWG_AUTOCAD`, `RMV1.Base.Desenho.Desenhista`).

## A-PLANO-REVIT — consentimento antes de apagar guarda-corpo importado (`src/PlanoRevit/`)
- `RMV1_PlanoRevit.cs` + `RMV1_PlanoRevitPolicy.cs` (pura).
- Usado por `base/GuardaCorpo/GuardaCorpo.PlanoRevit.cs`.
- Grava `<dwg>.rmv1.plano-revit.json`; usa o atributo 9 (`RMV1CE:`).
- Desde 28/10/2026 o corrimão que o `ExecutaPlano` gera (`Escada.Executa`) tira as estações dos balaústres e a largura da CH01 do
  `../Comum` (`CorrimaoEscada.Balaustres`, `PadraoGuardaCorpo.LarguraCh01`): as mesmas que o Revit desenha e grava em
  `escadas[].balaustres` (2 casas). O consentimento e o registro de origem não mudaram.

## A-CHAPAS — caldeiraria do Revit: chapas, cone nativo calibrado, furos de tubo, folhas (`src/Chapas/`)
- **Arquivos:**
  - `Chapas.Geometria.cs`: V3, Ref3, Facetado, ConeGeo, VirolaGeo, PerfilGeo (geometria pura). Ø médio e poligonal média vêm do
    Comum (`LinhaMedia.Medio`, `LadosPerfil`, `DirecoesPerfil`; o `Facetado.Medio` saiu em 28/10/2026);
  - `Chapas.FuroTubo.cs`;
  - `Chapas.FurosPlano.cs` (28/10/2026, pura): antes de cortar, revalida os furos **em série** do plano do Revit (virola e perfil) com a
    regra do AS (`RegraFuros` do Comum: ponte e folga ≥ espessura, na fibra média, tolerância 0,002 mm). Furo da série = eixo normal à
    chapa e trecho de 2e centrado na fibra média (como o Revit grava); furo de tubo (PAG_Furos) não entra. A chapa é montada com os
    eixos `ex`/`ez` do plano (`Gerador.Eixos`), que o Revit grava com 6 casas desde 28/10/2026 (antes 3: numa peça girada, um
    furo exatamente no limite podia ser recusado por centésimos de mm). As tolerâncias não mudaram (ver `regras-duplicadas.md`).
    Desde 28/10/2026 (decisão do usuário: "A regra mais exigente nos dois, como no marinheiro") a virola também recusa o furo maior
    que o raio médio e a virola pequena demais (`RegraFuros.FuroMaiorQueORaio`/`VirolaPequena`, as mensagens do Revit, tolerância
    `TOL`; sufixo "regra comum com o Revit"). A volta com 1 furo não: o plano não grava o modo da série;
  - `Chapas.PlanoChapa.cs` (28/10/2026, pura): `ref` (toda forma menos anel plano/disco) e `raio` (curva de gomos) **obrigatórios** no
    plano — `Falta`, `Ref`, `Raio`; sem a chave a chapa não é criada (antes "medio"/"externo"/750 escondidos). Desde 28/10/2026
    (decisão do usuário: "Hoje 'Externo' (com maiúscula) ou um erro de digitação vira 'medio' sem aviso, no AS e no Python. Passa a
    recusar a chapa com mensagem, igual à falta de ref.") `ref` fora de "medio", "externo", "interno" (`LinhaMedia.RefConhecida`, do
    Comum) também: `RefDesconhecida` ("ref" "Externo" desconhecido no plano (só medio, externo ou interno, em minúsculas e sem
    acento): ...; chapa não criada) e `EhRecusa` (as três recusas, para o `catch` do `GeraArquivo`);
  - `Chapas.Loft.cs`;
  - `Chapas.ConeNativo.cs` (com `ConePos`; o `Cria` sem uso e os ensaios `Chapas.ConeNativo.Ensaios.cs` saíram em 28/10/2026);
  - `Chapas.Gerador.cs` (produção: ProcessaPlano, GeraArquivo, ExportaDetalhe, MedePlanificacao, Cone/Virola/Perfil/Anel, Dobrada…; o
    `Planificar`, sem chamador, saiu em 28/10/2026, ver "Código sem uso"); os ensaios `Chapas.Gerador.Ensaios.cs` e o desvio `ConeAninhado` saíram em 28/10/2026;
  - `Chapas.FuroVirola.cs` (`FuraTubos`, `FuraPlana`; `FuraVirola`/`SelaBocaLobo` sem uso saíram em 28/10/2026), `Chapas.Detalhamento.cs`;
  - `RMV1_CalibracaoCone.cs` (`NaOrdemDoPlano`).
- **Entradas:** comandos em `src/Host/RMV1_Comandos.Caldeiraria.cs`; `Gerador.ProcessaPlano(plano,"RMV1_CHAPAS_POS")`, `ConeNativo.ConePos`, `Detalhamento.Executa`.
- **Usa:**
  - comandos nativos `_AstM4CommCrConicalFoldedPlate` / `...TwistedFoldedPlate`, com uma thread Win32 que clica OK no diálogo;
  - **reflexão** em `RMV1.Base.Desenho.Desenhista` e `RMV1.Runtime.Issue`;
  - `gerar_folhas_planificacao.py`, `qa_pranchas.py`;
  - `../Comum` (`PAGold.Comum`: `LinhaMedia`, `RegraFuros`, `Furo2D`), partilhado com o Revit.
- **Dados:** `<plano>.cones.json`, `<dwg>.pagchapas.json`, `<modelo>/Planificacao/`, `<modelo>/DSTV/NC/*.nc.dxf`; atributo 9 `PAGCH:<id>`.
- **28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`):**
  - item 6: `Chapas.Resumo.cs` (pura, `ResumoChapas`): resumo final por ITEM do plano e tipo ("N chapa(s) no plano: x criada(s), y com
    aviso, z com erro"), sem UniqueId nem iterações do cone (essas vão para o `.fim.txt`, que agora também leva as chapas da API e as recusas:
    `EstadoCones.api`, `ConeNativo.Fim`);
  - item 12: `Chapas.Processo.cs` (`Processo.RodaPython`): o Detalhar lê stdout e stderr juntos, com tempo limite (gerador 20 min, QA
    10 min); estourou = processo encerrado e mensagem "<script> não terminou em N min e foi encerrado. …";
  - item 15: `Gerador.ArquivoPlanoModelo` recusa DWG nunca salvo (`ArquivoNaoSalvo`); falha ao gravar o `.pagchapas.json` vira AVISO.
- **Cuidado:**
  - a reflexão escolhe com `LastOrDefault` entre os assemblies carregados;
  - `Detalhamento.Roda` foi trocado por `Processo.RodaPython` (tempo limite) em 28/10/2026;
  - lista de furos inválida → **recusa inteira** (contrato); desde 28/10/2026 também a série fora da regra (ponte/folga < e):
    a chapa sai sem furos e o resultado diz "furos ERRO" com a medida e o mínimo (`Gerador.Furos` → `FurosPlano.Revalida`);
  - chapa sem `ref`/`raio` no plano ou com `ref` desconhecido: `GeraArquivo` (`catch ... when (PlanoChapa.EhRecusa(...))`) e
    `ConeIniciarCom` (`PlanoChapa.Falta`) registram "ERRO falta ..." / "ERRO "ref" "x" desconhecido ..." e seguem com o resto do plano.
    O `test-regras-duplicadas.ps1` lê os `catch` do `GeraArquivo` pelo nome: mudar o filtro exige atualizar o teste.

## A-PLANIFICACAO — grupo "planificacao" (folhas FP) (`src/Planificacao/`)
- `RMV1_Planificacao.cs` + `RMV1_PlanificacaoPolicy.cs` (pura).
- Usa `Detalhamento.Executa(..., false)`, EqualParts e QSAVE. Grava `<saída>/planificacao.json`.
- `scripts/gerar_folhas_planificacao.py`: desde 28/10/2026 `ref`/`raio` faltando na chapa do plano **reprovam a marca**
  (`faltas_do_plano` → erro bloqueante em `_planificacao_erros.json`, lido por `ReadErrors`) e `descricao` escreve o que falta
  ("CALANDRAR Ø MÉDIO ? - FALTA "ref" NO PLANO"; antes "medio" e "R0"). `medio()` segue igual ao `LinhaMedia.Medio` do Comum.
  Desde 28/10/2026 (decisão do usuário) `ref` fora de `REFS` ("medio", "externo", "interno"; cópia do `LinhaMedia.RefConhecida`,
  conferida pelo `test-regras-duplicadas.ps1`) também reprova a marca ("Marca 3 (chapa V1): "ref" "médio" desconhecido no plano (só
  medio, externo ou interno) - não emitir") e `descricao` escreve "CALANDRAR Ø MÉDIO ? - "ref" "médio" DESCONHECIDO NO PLANO".
- **Cuidado:**
  - `Atrib=9` e `"PAGCH:"` estão copiados de A-CHAPAS;
  - `PlanificacaoFlow.DrawingCode` (sem uso) saiu em 28/10/2026 (o `Runtime.DrawingCode`, usado, fica).

## A-FUROS — furos em série no AS (experimental; o módulo mais isolado) (`src/Furos/`)
- `RMV1_FurosAS.cs` (`[assembly:CommandClass]` próprio; comando RMV1_FUROS_SERIE), `RMV1_FurosGeometria.cs` (pura; limite 2000), `RMV1_FurosJanela.cs`, `RMV1_FurosPreview.cs`.
- 28/10/2026 (ensaio, item 16): a trava da virola (`FurosSerie.AvisoVirolaSoPrevia`) é avisada ANTES da janela (OK = só prévia; Cancelar = sai);
  depois da prévia sai sem gravar e sem erro (antes: exceção depois de montar a série). Teste: `test-furos-serie.ps1` (5 → 7).
- Usa só `GuardIdle` e o Comum (`../Comum`, `PAGold.Comum`).
- Desde 28/10/2026 o passo (pelo comprimento, da volta), as posições (início + k·passo) e a regra de aceite (mínimos = espessura
  ou o escolhido na janela; ponte e folga comparadas com tolerância 1e-9) vêm do Comum (`SerieFuros`, `RegraFuros`), os mesmos
  do `FurosSerie` do Revit.
- **Medida na linha média (decisão do usuário, 28/10/2026):** "O comando de furos do AS passa a medir na linha média, como o Revit e a
  revalidação: é o comprimento da chapa plana que vai para o corte."
  - folga, ponte e o N máximo que sai delas usam o furo EXATO (`FuroExato` → `Furo2D`, `RegraFuros.Ponte`; antes o polígono do
    contorno, até 0,02 mm mais longe da borda) na chapa reta e na virola;
  - na virola, no desenvolvimento da FIBRA MÉDIA: S x `EscalaFibraMedia` (= `RaioFibraMedia` / `RaioDesenvolvido`), perímetro
    π·Dm (antes o da superfície de definição: na virola do gerador, a de dentro, −e/2);
  - o lado da espessura vem de cada dobra: `RMV1_FurosAS.FibraMedia` mede as faces de cima e de baixo (`UpperPlane`/`LowerPlane`)
    contra o plano de definição (`FaceInfo.FibraMedia`), como o R.M.V1 já faz nas chapas (não supõe a convenção do `Portioning`).
    Na virola do gerador a espessura cresce para fora (face de definição a −e/2, fibra média em Rm; medido em 22/10/2026). Sem
    leitura, ou dobras discordantes: mede na superfície de definição, como antes, com aviso;
  - as POSIÇÕES não mudaram (passo, ângulos e recortes seguem no desenvolvimento da superfície de definição);
  - efeito: N máximo igual ao do Revit nos 4 casos medidos (Ø500 e4,75 furo Ø14: 65 → 66; Ø1000 e6,35 Ø22: 89; Ø2000 e9,5 Ø22:
    151 → 152; Ø3000 e12,7 Ø50: 123 → 124); ângulo inicial mínimo 2,014° → 2,001°; altura mínima do centro 17,331 → 17,35 mm;
  - a leitura de `UpperPlane`/`LowerPlane` em dobra de chapa dobrada NÃO foi ensaiada no AS (só depois de reinstalar);
  - testes: `test-furos-serie.ps1` (TestesFuros: 67 → 76; fibra média lida ou não, N máximo 66 × 65, posições iguais com e sem
    ela, furo exato na virola e na chapa reta) e `test-regras-duplicadas.ps1` (R3: N máximo, superfície de medida, limites).
- **Recusas que eram só do Revit (decisão do usuário, 28/10/2026):** "A regra mais exigente nos dois, como no marinheiro. O limite de
  quantidade continua de cada plugin (Revit 720, AS 2000)." O `PlanejarVirola` recusa, com as mensagens do Revit
  (`RegraFuros.FuroMaiorQueORaio`/`VirolaPequena`/`VoltaComUmFuro` do Comum):
  - furo maior que o raio médio da virola (o furo ao longo da volta, `ExtensaoNaLinha`, contra o `RaioFibraMedia`): "furo de 60 mm
    grande demais para a virola (raio médio 48.5 mm)";
  - virola pequena demais (2 x raio médio − e < e + 60): "virola pequena demais para furo radial sem atingir a parede oposta";
  - volta completa com 1 furo: "volta completa precisa de 2 furos ou mais" (antes aceita, com o aviso "N = 1 na volta completa: um
    único furo."; no "Arco escolhido" 1 furo continua valendo).
  - O limite de 2000 (`MaxFuros`) não mudou. Testes: `test-furos-serie.ps1` (TestesFuros 76 → 80), `TestesArcosVirola.cs` do
    `test-furos-contrato.ps1` (73 → 74) e `test-regras-duplicadas.ps1` (R3: veredito, mensagem e limites iguais aos do Revit).

## A-MARINHEIRO — escada marinheiro (CageLadder nativo) (`src/Marinheiro/`)
- `PAG_MarinheiroGerador.cs` (`Le`, `Regras` NR-12), `PAG_MarinheiroPecas.cs`.
- 28/10/2026 (Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`):
  - item 8: `PAG_MarinheiroRemocao.cs` (pura, `Remocao`): plano sem a chave "marinheiros" = nada criado/alterado/removido; plano de outro
    projeto do Revit (`origem.documento` × `<dwg>.rmv1.marinheiro.json`, gravado a cada importação) = recusa; escada que sumiu do plano =
    pergunta (padrão Não); lance a mais de escada que continua no plano sai sem perguntar;
  - item 18: `PAG_MarinheiroPrincipal.cs` (pura, `PrincipalMontagem`): `Pecas.Principais` marca UMA peça principal (`IsMainPart`, como o
    tubo do guarda-corpo) por conjunto soldado na oficina: o montante do joint quando ele está no conjunto, senão a viga. As soldas e peças
    criadas pelo plugin entram no grafo; os 2 montantes contam como um conjunto (os degraus do joint os ligam). Só vale para escadas
    geradas de novo; a principal no joint nativo NÃO foi ensaiada no AS.
- Entradas: `GeraPlano(plano,"RMV1_MARINHEIRO_POS")`, `Pos`. Dados: `<plano>.marinheiro.json`; atributo 9 `PAGEM:`.
- **Alçapão (06/11/2026, usuário: o de antes "é impossível abrir")**: `Pecas.Alcapao` agora faz o do PRJ0001:
  - folha horizontal LOGO ABAIXO do 1º aro (`FOLGA_ALC` 15), do tamanho da gaiola (raio `RC`);
  - eixo VERTICAL em 2 gonzos comerciais (`ALÇAPÃO - GONZO`, tubo 3/4" x 80) soldados no montante do lado `alc_gonzo` (dir/esq, padrão dir);
  - escora tubo 1" do gonzo de baixo (`ALT_ESCORA` 350) até o aro da folha;
  - abre para o lado, para fora da gaiola;
  - cadeado no outro montante (chapa da folha sobre a chapa do montante, furos Ø 14).
  - Saíram a articulação de orelhas com parafuso-eixo de 31/10 (eixo horizontal: a folha subia e ficava em pé na frente dos degraus) e as chapas do cadeado no aro da gaiola.
  - `RMV1_MARINHEIRO_ALCAPAO` (`Gerador.RefazAlcapao(plano)`, `Pecas.RefazAlcapao`) refaz SÓ o alçapão de uma escada que já está no modelo. Ele apaga as peças etiquetadas pela Nota ("ALÇAPÃO...", "...DO ALÇAPÃO", "GAIOLA - CHAPA DO CADEADO"), os parafusos-eixo e as soldas delas, sem mexer na gaiola nem nas marcas das outras peças.
  - O gonzo só aparece na lista: é item comercial pela Nota "GONZO" (ver a curva comercial).
  - No Revit o alçapão continua uma placa de coordenação no nível do 1º aro (`Marinheiro.Forma.cs`).
- **Regras no `../Comum` desde 28/10/2026** (as mesmas do Revit; ver `Comum/LEIA-ME.md`):
  - `Regras.TemGaiola`, `Regras.Lances` e `Regras.Confere` chamam `RegraMarinheiro`. O `Lances` só monta as cópias da `Escada`
    (id#k, marca-Lk, modelo "lance", base, plataforma);
  - `Regras.Itens` (1º degrau) e `Pecas` (`XM/RC/YC`, aros, verticais, fixações) chamam `FormaMarinheiro`/`GaiolaMarinheiro`;
  - `T_BC`, `H_BC`, `R_MONT` e os padrões `pesc_raio`/`saida_larg` são apelidos das constantes do Comum; desde 28/10/2026 o padrão
    `degrau_d` = 2 x `FormaMarinheiro.RD` (= 33,4 exato; raio 16,7, o mesmo que o Revit desenha).
  - Resultado provado igual ao de antes (bit a bit) em grades densas: lances, itens do joint, peças da gaiola e fixações.
- **Conferência NR-12 (decisão do usuário, 28/10/2026): a mesma do Revit, somada à do AS.** Passou a recusar:
  - valor ≤ 0 em `h, larg, passo, afast, gaiola_ini, gaiola_d, aro_max, gaiola_topo, ext` ("EM1: aro_max sem valor"; antes só `h`);
    desde 28/10/2026 (decisão do usuário) também `sup_max` ≤ 0 (todos os modelos) e `lance_max` ≤ 0 (só no "descanso"):
    "EM1: sup_max sem valor", "EM1: lance_max sem valor" (com 0 o `Lances`/`NiveisFixacoes` tentariam ~2 bilhões de lances/níveis);
    desde 28/10/2026 (decisão do usuário: "Igual ao espaçamento: nos dois plugins, valor ≤ 0 é 'sem valor' e a escada não é gerada.
    Vazio ou ausente continua 150.") também `fix_alt` ≤ 0, a altura das chapas de fixação ("EM1: fix_alt sem valor"; sem a chave no
    plano vale o padrão 150 da `Escada`);
  - topo da gaiola fora de 1100–1200, com gaiola;
  - plataforma de descanso < 600 (sem `plataforma` no plano vale a padrão, 890);
  - afastamento < 150 + 21,1 = 171,1 (antes 150 + `montante_larg`/2 = 171,08; com `montante_larg` maior vale o dele);
  - modelo "lance" vindo do plano. O `GeraPlano` confere os lances que ele mesmo divide com `Confere(e, lanceInterno: true)`.
  - Ø do degrau 25–38 (13 k): continua só no AS (o Revit não tem o parâmetro).
- **Cuidado:**
  - as cópias de desenvolvimento antigas (`PAG_Marinheiro*.cs` de 22/10, sem o Comum, regras antigas) saíram de
    `Plugins/Ferramentas/EscadaMarinheiro/AS/` para `_historico/escada-marinheiro-dev-20261028/AS/` em 28/10/2026 (decisão do
    usuário; nada apagado; aviso em `Ferramentas/EscadaMarinheiro/LEIA-ME.md`). O `Ferramentas/AS_dev/Compilar.ps1` para com uma
    mensagem se receber essas fontes (DLLs `PAG_Marinheiro_Dev*` velhas continuam em `AS_dev/bin`);
  - só as regras têm teste (`test-regras-duplicadas.ps1`); a geração nativa não tem teste offline.

- **Fixação com vigas (29/10/2026, pedido do usuário):** o plano ganhou `fix_vigas[]` (alturas, mm acima do piso de partida da escada inteira, do MEIO das vigas onde também há fixação; o Revit manda, botão Fixar na viga) e o Revit passa a exportar `fix_ini`, `fix_esp`, `fix_larg`. `Escada.fix_vigas`; `Regras.Lances` converte as vigas para o pé de cada lance (`v - l.Z`); `Pecas.Fixacoes` usa `FormaMarinheiro.NiveisFixacoes(h, fix_alt, sup_max, fix_ini, fix_vigas)` (a mesma regra do Revit, no Comum: vigas somam ao espaçamento); `Regras.Confere` passa `FixacaoInicio/Espessura/Largura` à regra comum. Ausentes = padrões (300, 9,525, 100, sem vigas). Teste: `Testes\Plugins\RVT_RM\test-fixacao-vigas.ps1`.

## A-DESENHO — `base/Desenho/` (partial `Desenhista`, partilhado com `base/Cotas` e `base/Revisao`)
- **`Desenho.Nucleo.cs`:** Ctx, Caixa e o núcleo (ComBanco, Contexto, estilos, camadas, blocos PAG_TAG/PAG_NIVEL, conferência de sobreposição, Str/Num/P/LargTexto; o `MoverRegiao` sem uso saiu em 28/10/2026).
  - Os helpers `private static` são usados pelos outros arquivos do partial.
  - Troca global de `WorkingDatabase`.
- **`Desenho.Ops.cs` — `RMV1T_DESENHAR`:** ops spec / notas.
- **`Desenho.Tabelas.cs`:** Tabela, Atributos (carimbo), Revisao (table spec).
- **`Desenho.Exportacao.cs`:** `RMV1T_PUBLICAR` (PDF), `RMV1T_DWG_AUTOCAD`, `RMV1T_DXF`. Altera `BACKGROUNDPLOT`; "DWG To PDF.pc3" é fixo.
- **`Desenho.CotasParasitas.cs` — `RMV1T_COTAS`:** LimparCotas, CotasPrancha, BaixarTitulos, EscalasDeCorte.
- **`Desenho.Vistas.cs`:** Vistas, RegioesDeCorte, Espacar. Camadas PAG-MASCARA/VISTAS/VISTAS-FIXO/ESC-CORTE.
- **`Desenho.Comandos.cs`:** `ComandosDesenho` (os `RMV1T_*` de desenho, cotas e revisão).

## A-COTAS — `base/Cotas/` (partial `Desenhista`)
- `Cotas.Tipos2D.cs`: Bx, Sg, Vw, Cx, Fil, SegDeCota, AgruparVistas — também usados pela A-REVISAO.
- `Cotas.Organizar.cs`: `RMV1T_ORGANIZAR_COTAS`.
- `Cotas.Medir.cs`: `RMV1T_MEDIR_DETALHES`, saída lida por `aproveitamento.py`. Desde 06/11/2026 o spec aceita `camadas` (opcional): objetos dessas camadas entram no detalhe mais perto (folha acabada: o detalhe anda com nome da vista, máscaras, ajustes e marcas de corte; `Medir-ParaDentro` do Fluxo). Sem `camadas`, a medida de antes.
- `Cotas.Posicionar.cs`.

## A-REVISAO — revisão geométrica, correção e edição manual (`base/Revisao/`)
- `PAG_Revisao.cs`: `RMV1T_REVISAR_COTAS`, também chamado por `src/Job/RMV1_NativeReview.cs`.
- `PAG_RevCorrigir.cs`: `RMV1T_REV_CORRIGIR`; procura deslocamentos até 6 mm — **cota 30 x R=20 pendente**.
- `PAG_EdicaoManual.cs`: RMV1T_REV_PROXIMO/COTA_LINHA/COTA_TEXTO/MARCA_MOVER; desde 28/10/2026 também no painel Revisão da aba AS RM 1.1.
- `PAG_EdicaoJanela.cs` (02/11/2026, edição manual protegida): janela RMV1T_EDICAO (PaletteSet; botão "Janela de edição" nas duas abas),
  RMV1T_TAG_MOVER (rótulo do AS: só o texto; tag do plugin PAG-MARCAS/PAG-ELEV/PAG-MANUAL: número + octógono, a chamada estica),
  RMV1T_MARCA_ADICIONAR (octógono + chamada na camada PAG-MANUAL), RMV1T_FOLHA_PROTEGER/LIBERAR. `ProtecaoFolhas` lê e grava
  `<Details>\_rmv1_folhas_protegidas.json` e `_rmv1_folhas_estado.json` - os mesmos do fluxo (Fluxo_Pranchas_PAGold.ps1, "PROTEÇÃO DAS
  FOLHAS EDITADAS À MÃO"; teste `test-protecao-folhas.ps1` confere nomes e a conta do hash: SHA-1 hexa maiúsculo sem traços).
- `PAG_RevCorrigir.cs` (02/11/2026): ajuste da IA com lugar ocupado → o livre mais perto até 6 mm; `mover_texto` também nas tags do plugin.
- `PAG_RevisaoPonteiro.cs` (28/10/2026, pura; Lote 1 do ensaio de interface, 28/10/2026 noite; teste `test-lote1-ensaio.ps1`, item 11): apontador da revisão manual POR MODELO
  (`%APPDATA%\RMV1_AdvanceSteel\revisao\<16 hex do SHA-256 do caminho do modelo em minúsculas>.json`, gravado pela etapa revisao_manual
  com a mesma conta); achado pelo documento ativo (o modelo ou uma folha da lista). Sem lista = mensagem; nenhuma exceção sai do comando.
- **Cuidado:** o texto do campo `txt` (Revisao) é interpretado por **regex** em RevCorrigir.

## A-PRANCHAS-API — `base/Pranchas/PAG_ASTools.cs`
- Comandos usados pelo fluxo:
  - `RMV1T_POSPRANCHAS`;
  - `RMV1T_INSPECIONAR` (`insp/<prancha>.json` → `ler_quadros.py`);
  - `RMV1T_PROPS` (log `h|Tipo` + `Prop = v` → `parse_props.py`);
  - `RMV1T_EDITAR`.
- Sem chamador: `RMV1T_FUNCOES/PARAFUSOS/VERSAO`. Os formatos de saída são contrato com o Python.

## A-FABRICACAO — `base/Fabricacao/` (`PAG_Fabricacao.cs`, `PAG_EscalaChapas.cs`, `PAG_Encaixe.cs`)
- **Comandos:** NUMERAR, PROJETO, DESENHOS, NC, SITUACAO (`"marcas": true` grava `marcas_conjunto`/`marcas_peca` por folha), POLIVIGAS, ESCALA_CHAPAS (via SendCommand), ENCAIXE,
  COMPRIMENTO (03/11/2026: `{"itens":[{"h","ponta":"ini"|"fim","delta"}]}` de pecas_iguais.py; `Beam.SetLengthOffset` com o sinal medido - aplica, mede `GetLength()`, inverte se encurtou; qualquer erro = nada gravado).
  - Cada spec traz `modelo` (trava do documento ativo).
- **DESENHOS `sem_curvas_comerciais: <chave>`** (05/11/2026): a curva comercial ASME B16.9 (`CurvaComercial.cs`, puro, cópia da regra de
  `Tabelas_PAGold/curvas_comerciais.py`; casos partilhados em `tests/dados/curva-comercial-casos.json`, testados em `test-materials.ps1`) sai da
  seleção do processo de peças, que passa a ser o da chave dada (52 = peças SELECIONADAS; o 42 ignora a seleção). Sem curva: processo do padrão.
  Desde 06/11/2026 (usuário) sai também o GONZO do alçapão, item comercial comprado: `ItemComercial` (mesmo arquivo) = StraightBeam com
  `GONZO` na Nota (sem diferenciar maiúsculas e acentos) ou a curva; mesma regra de `curvas_comerciais.avaliar_item` (casos do gonzo no
  mesmo JSON, campo `item`). Chave do JSON e nome do método (`SemCurvasComerciais`) mantidos.
- **Usa:** `RMV1.PlatformJob` (marcas), `GuardaCorpo.Gerador.OrientarPolibarras`, `<modelo>.rmv1.fluxo.json`.
- **Cuidado:**
  - `[ThreadStatic] specAtual`;
  - o Encaixe é puro mas fica preso à trava de modelo;
  - `encaixe_conjuntos.py` diverge (não tem o modo "estantes" nem, desde 08/11/2026, a busca de menos folhas);
  - **grupos (08/11/2026, 2.0):** depois do sequencial/primeiro-encaixe, `BuscarEmK` procura com volta atrás uma divisão em MENOS folhas
    (cada folha conferida pelo encaixe rápido, com a faixa embaixo das tabelas; limite de área e 3 s). Caso real em
    `tests/dados/encaixe_conjuntos` (plataforma 1010 com o anel 1:10: 3 -> 2 folhas), teste `test-encaixe-conjuntos.ps1`.

## A-MODELO — `base/Modelo/` (`PAG_Arranjo.cs`, `PAG_Geometria.cs`)
- `RMV1T_ARRANJO`, `RMV1T_EIXOS` (log `EIXO|nome|handle`), `RMV1T_GEOMETRIA` (`geometria_modelo.json` + `.caixapreta`). Sem teste.

## A-GUARDA-CORPO — `base/GuardaCorpo/`
- **Arquivos:**
  - `GuardaCorpo.Geometria.cs`: V3, Ref, Padrao, InfoViga, Trans;
  - `GuardaCorpo.Construtor.cs`: ATRIB=9;
  - `GuardaCorpo.Escada.cs`: Longarina, Escada, Cortes;
  - `GuardaCorpo.Gerador.cs`: AbreViga, OrientarPolibarras (usado pela fabricação), ApagaTag, Executa;
  - `GuardaCorpo.PlanoRevit.cs`: ExecutaPlano e auxiliares;
  - (`GuardaCorpo.Gerador.Ensaios.cs`, ensaios sem chamador, saiu em 28/10/2026; a conferência do plano que lia `topo_lo`, `ch01`,
    `ch01_topo` e `vigas` — `ComparaPlanoArquivo` — estava nele e foi junto; `../CONTRATO_REVIT_AS.md` registra que o AS não
    lê mais esses campos);
  - `GuardaCorpo.Comandos.cs`: RMV1GC, RMV1CE, RMV1PLANO; RMV1PES/RMV1LIG manuais;
  - `PAG_Ligacoes.cs` (modelo de demonstração).
- **No `../Comum` desde 28/10/2026** (os mesmos valores e contas do Revit; ver `Comum/LEIA-ME.md`):
  - as 34 constantes iguais às do Revit: `PadraoGuardaCorpo` (16, PRJ0001) e `CorrimaoEscada` (18, PRJ0001). `Padrao.X` e `Escada.X`
    continuam existindo, como apelidos (`Padrao.CHL = PadraoGuardaCorpo.CHL`). As só do AS ficam em `Padrao`, com o número
    (H, RC, ZSUP, ZINF, RODF, LT, CHTOPO, PMAX, TDESL = 11,2 do painel, CHANF_X/Z, PARAF_D, FURO_D);
  - as estações dos balaústres da escada (`Escada.Executa` → `CorrimaoEscada.Balaustres`);
  - a largura da CH01 (`Trans.Calcula` e `Escada.Executa` → `PadraoGuardaCorpo.LarguraCh01`).
  - Resultado provado igual ao de antes (bit a bit) em grades densas.
- **Cuidado:**
  - estado estático `ultimoPiso`/`ultimoModoEsc`;
  - caminho fixo do usuário em `PagPlano`;
  - mudar um valor do padrão no Comum muda também o Revit (rodar as duas baterias e reinstalar os dois);
  - os balaústres dos PAINÉIS (`Construtor.PosMontantes`) não foram para o Comum: no Revit são fórmulas da família `.rfa`.

## A-PAINEL — aba antiga "BIM Engineering Suite", comandos `RMV1P_*` (`base/Painel/`)
- **Arquivos:**
  - `Painel.App.cs`: App, Obra, Executor — contrato com src;
  - `Painel.Fita.cs`: Fita, Comandos;
  - `Painel.Forms.cs`: Ui, FormPainel, FormConfig, FormRevisao;
  - `Painel.Verificacao.cs`: ItemVerif, Verificacao, FormVerificar;
  - `Painel.FormGerar.cs`: `GenerationStages`/`PassosGerar` e `Mostrar` (só a rota `StartFromLegacy`); `static class` desde 28/10/2026;
  - `Painel.Finalidade.cs` (28/10/2026, pura; item 9): `Finalidades`, a lista N-381 (A Preliminar … H Cancelado) usada pelo Cadastro e pelos
    Dados de emissão;
  - `Painel.AbrirAlvos.cs` (28/10/2026, pura; item 14): RMV1P_ABRIR acha a planilha (`<T>\Lista_Materiais_RMV1.xlsx`), o caderno
    (`<código>_REV<rev>.pdf` dos Dados de emissão, `pdf_unico`, `*PRANCHAS*.pdf`) e a entrega (`Entrega_REV<rev>_<job>`).
- Roda o Fluxo PS direto (rota B do `ETAPAS.md`).
- **Cuidado:**
  - a UI do FormGerar (janela e `PassosEntrega`, inalcançável desde a 1.1.1) saiu em 28/10/2026;
  - a aba só aparece via `RMV1P_ABA`;
  - `RMV1P_AJUDA` abre arquivos que não existem.

## Dependências (medidas; ciclos marcados)

- **07/11/2026 (AS RM 2.0, módulo A-MCP; aceitas de propósito com `-Atualizar`):** `src/Mcp` → `Flow` (`FlowStore`, `FlowRunner.DrawingDetails`),
  `src/FluxoHost` (`Runtime.Inventory/Plan/Verify/Hash/DrawingCode`), `src/Fluxos` (`FlowPolicy.UnsavedObjectChanges`), `src/Host` (`Release`),
  `src/Job` (`PlatformExecutor`, `PlatformJob.Status`) e `src/Materiais` (`MaterialInstance`): o MCP só LÊ pelo que esses módulos já expõem
  (mesmas massas da lista, mesmas regras A-4). `src/Host` → `src/Mcp` (App liga/desliga `McpHost` e drena a fila no Idle; botões da aba
  "AS RM MCP" por texto). Entra no ciclo grande como a A-API (Host ↔ Api).
- **08/11/2026 (A-MCP, fase F2 — fluxo pelo MCP):** `src/Mcp` → `base/Painel` (`Obra.Achar/Nome/Gravar`: `fluxo_preparar` confere e copia o
  cadastro da plataforma trocando os caminhos). Aceita de propósito.
- **08/11/2026 (A-MCP, fase F3 — correções finas nas folhas):** `src/Mcp` → `base/Revisao` e `base/Desenho` (`Desenhista.CorrigirRevisao`,
  o motor dos ajustes da revisão do Claude; `Desenhista.Publicar`; `ProtecaoFolhas.Proteger`): `folha_corrigir`, `folha_pdf`,
  `folha_desfazer` usam o mesmo código do fluxo, sem regra nova. Aceitas de propósito.

- **31/10/2026 (revisão de código do tanque):** `src/Materiais` → `../Comum` e `base/Desenho` → `../Comum` (2 usos cada, `PerfilBr`). A tradução de nome nativo
  do AS para português BR (Pipe3STD -> TUBO 3" SCH 40; L1 1/2X.. -> CANTONEIRA ...; Pl 4.8x.. -> CH 4,8x..) estava em 3 cópias; agora é uma só em
  `Plugins/Comum/PerfilBr.cs` (a cópia em Python, `cortes_tanque.desc_perfil`, é travada pelos mesmos casos: `tests/dados/perfil-br-casos.json`).
  Aceito de propósito; linha de base regravada.
Medidas pelo Roslyn (`Plugins/Ferramentas/dependencias_modulos.ps1`), pasta → pasta, com exemplo, em
`Testes/Plugins/AS_RM/tests/dependencias-modulos.json` (28/10/2026: 64 arestas + 12 ligações por texto, 24 pastas com `../Comum`).
`test-dependencias-modulos.ps1` (roda sempre) falha com dependência nova: se for de propósito, anote aqui e rode o teste
com `-Atualizar`. **Antes de mexer num módulo, veja quem depende dele** (`"para": "<pasta>"` no JSON).
- **28/10/2026 (código sem uso removido):** linha de base regravada com `-Atualizar` — 90 fontes, as mesmas 64 arestas e 12 ligações
  por texto (nenhuma sumiu, nenhuma nova). Mudaram só usos e exemplos: `src/Emissao` → `src/Materiais` 22 → 13 e, por texto,
  `src/Emissao` → `base/Desenho` 8 → 5 (o `RMV1_BridgeCore.cs` saiu; o `EmissionHost` mantém as duas); `src/Chapas` → `../Comum`
  53 → 49 (`ConeNativo.Cria`); `src/Andamento` → `src/Job` 15 → 14 (`PlatformOptionsDialog` usava `PlatformSettings`).
- **Ciclo grande** (10 pastas): A-FLUXOS (`Flow`, `src/Fluxos`), A-JOB/A-TRAVA, A-HOST, A-API, A-ANDAMENTO, A-FLUXO-HOST,
  A-PLANIFICACAO, A-EMISSAO, A-PAINEL.
  - Flow ↔ Fluxos ↔ Job: partials `FlowPolicy`/`FlowPart`/`FlowSettings` (este tem parte em `src/Job`) e `GuardIdle`;
  - JOB ↔ HOST (Ribbon), ↔ ANDAMENTO, ↔ FLUXO-HOST (`Runtime`; `FlowSettings.Platform`), ↔ PAINEL (`Obra`/`PlatformExecutor`);
  - API ↔ HOST (`ApiBridge`/`Release`); FLUXO-HOST ↔ PLANIFICACAO; EMISSAO → PLANIFICACAO → FLUXO-HOST → EMISSAO.
- **Desenho/Cotas/Revisao:** ciclo pelo partial `Desenhista` (dona: `base/Desenho`) e por uso real (Revisao usa os tipos 2D de Cotas).
- **A-GUARDA-CORPO ↔ A-PLANO-REVIT.**
- **28/10/2026 (lote 1 do ensaio de interface; aceitas de propósito com `-Atualizar`):**
  - `base/GuardaCorpo` → `src/Andamento` (`ResultadoJanela`, `PlanoDialogo`: resumo em janela e diálogo na pasta do DWG, itens 5 e 7);
  - por texto: `src/Host` → `base/Revisao` (botões RMV1T_REV_PROXIMO/COTA_LINHA/COTA_TEXTO/MARCA_MOVER do painel Revisão, item 10);
  - por texto: `src/Fluxos` → `base/GuardaCorpo` (prefixos "RMV1GC:"/"RMV1CE:" do atributo 9 na sugestão do perfil, item 3; contrato do
    atributo 9, como o PLANO-REVIT). Só por texto, mas fecha o ciclo Fluxos → GuardaCorpo → Andamento → Job → Fluxos.
- **Sem ciclo:**
  - FABRICACAO → GUARDA-CORPO e JOB (marcas);
  - FUROS → JOB (`GuardIdle`); PLANO-REVIT → JOB;
  - HOST → CHAPAS, MARINHEIRO; PLANIFICACAO → CHAPAS (`Detalhamento`);
  - A-MATERIAIS só é usado (FLUXO-HOST, EMISSAO, PLANIFICACAO);
  - A-MODELO e A-PRANCHAS-API sem aresta (só comandos, chamados pelo fluxo PS).
- **`../Comum`** (regras partilhadas com o Revit, `PAGold.Comum`; aceitas de propósito em 28/10/2026): `src/Chapas` → `../Comum`
  (`LinhaMedia`, `RegraFuros`, `Furo2D`; desde 28/10/2026 também `LinhaMedia.RefConhecida`, no `PlanoChapa`: mesma aresta, sem
  dependência nova) e `src/Furos` → `../Comum` (`SerieFuros`, `RegraFuros`; desde 28/10/2026 também `Furo2D`, na folga e na ponte com o furo exato: mesma aresta, sem dependência nova); na segunda leva (28/10/2026)
  `src/Marinheiro` → `../Comum` (`RegraMarinheiro`, `EscadaNr12`, `FormaMarinheiro`, `GaiolaMarinheiro`) e `base/GuardaCorpo` →
  `../Comum` (`PadraoGuardaCorpo`, `CorrimaoEscada`). O Comum não depende de nada (C# puro); mudar uma regra lá muda as duas DLLs.
- **src → base:** HOST/FLUXO-HOST/JOB → PAINEL (`Obra`); EMISSAO, FLUXO-HOST (`DesenharTabelas`, em
  `RMV1_Runtime.Materiais.cs`) e JOB → DESENHO; JOB → REVISAO.
- **Só por texto** (quebram sem erro de compilação):
  - CHAPAS → DESENHO/FLUXO-HOST (reflexão); EMISSAO → DESENHO (lista de permissões);
  - HOST → GUARDA-CORPO, PAINEL, FUROS; PAINEL → FLUXOS, GUARDA-CORPO, REVISAO (botões);
  - PLANO-REVIT → GUARDA-CORPO (`"RMV1CE:"`, o atributo 9).
- **Pelo fluxo PS** (`ETAPAS.md`, não medido): A-JOB → Executar_Job → Fluxo → `RMV1T_*` (base).

## Onde uma mudança mais quebra outra (ler antes de mexer)
1. **Partials e tipos `internal` atravessando pastas** (FlowPolicy/FlowSettings em Flow+src; `Desenhista` em Desenho/Cotas/Revisao; NativeModel, RunState, Obra, Executor, GenerationStages): só funcionam porque tudo vira uma DLL.
2. **Helpers privados da `Desenhista`** usados por várias partes; o texto de `txt` é contrato com a regex de RevCorrigir.
3. **A-TRAVA** espalhada por ≈30 pontos em src, base e Flow.
4. **Ligações por texto ou reflexão:**
   - `GetType("RMV1.Base.Desenho.Desenhista")` + nomes de método;
   - `typeName` da emissão;
   - comandos por SendStringToExecute;
   - regex de `Send-Native`;
   - atributo 9 (PAGCH/PAGEM/RMV1CE/RMV1GC);
   - camadas PAG-*.
5. **Testes que procuram trechos literais** (agora pelo nome da classe):
   - test-revisao-111 (desde 28/10/2026, o corpo inteiro do `FormGerar.Mostrar` tem de ser só a chamada `StartFromLegacy`), test-painel-ligacoes, test-materials-integration;
   - SimuladoFluxos (lê `PassosGerar =`);
   - test-numbering (extrai `Numerar`/`Situacao` com Roslyn);
   - test-furos-contrato (extrai FuroTubo/V3);
   - test-regras-duplicadas (desde 28/10/2026 também extrai o `Gerador.Le` do marinheiro e lê os `catch` do `Chapas.Gerador.GeraArquivo`).

   **Renomear uma classe, um método ou um trecho testado exige atualizar o teste no mesmo passo.**
6. **Regras duplicadas AS × Revit × Python** (furos em série, marinheiro NR-12, guarda-corpo, Ø médio, `ref`/`raio`):
   - o `test-regras-duplicadas.ps1` EXECUTA as regras dos dois lados;
   - mudar uma regra de um lado só faz o teste falhar;
   - se a mudança for intencional, rode o teste com `-Mostrar`, atualize o `$registro` dele e o `regras-duplicadas.md`.
   - Desde 28/10/2026 o Ø/lado médio, a poligonal média e o passo/posições/aceite dos furos em série ficam em `../Comum` (uma cópia
     só, nas duas DLLs); na segunda leva, também o marinheiro (lances, conferência NR-12, estações, constantes) e o guarda-corpo
     (34 constantes, balaústres da escada, CH01). O teste (R0) falha se uma cópia voltar para um dos plugins (método com o nome da
     regra, constante escrita como número, ou a conta refeita à mão).

## Fase 2 — feito (28/10/2026) e o que fica para depois
Cada passo foi provado com `comparar_dll.ps1` (mesmo código compilado) e com a bateria inteira, conferindo que nenhuma
suíte perdeu verificações. Originais em `_historico/antes-fase2-20261028/`.
- [x] build/testes leem subpastas; ordem de compilação ordinal; testes acham fontes pelo nome (`Fontes.ps1`);
- [x] arquivos gigantes divididos: PAG_Chapas, PAG_Desenho, PAG_CotasOrg, PAG_GuardaCorpo, RMV1_App, RMV1_Runtime, RMV1_PlatformExecutor, PAG_Painel;
- [x] todo `src/` e `base/` em pastas de módulo; `src/plot.log` (não era fonte) foi para o histórico.

Ficou para depois (muda o código, então não é divisão pura; conferir caso a caso):
- [x] remover código sem uso (lista abaixo) — 28/10/2026, aprovado pelo usuário; provado com o comparador (só saíram os tipos e
  membros da lista, mais a mensagem do log com o nome corrigido) e com a bateria inteira; vale ao reinstalar (o instalado é o `BB9FBEB34F68`);
- [ ] Detalhamento por chamada direta em vez de reflexão;
- [ ] unificar duplicações (abaixo).

## Código sem uso (candidatos a remover; conferir chamadas por nome/reflexão antes)
Removidos em 28/10/2026 (aprovação do usuário): cada item conferido por chamada em C#, reflexão e texto (`.ps1`, `.py`, `.json`,
`.lsp`, testes que leem trechos das fontes); arquivo inteiro foi para `_historico/codigo-sem-uso-20261028/<mesmo caminho>`
(fora do build e das buscas), membro foi apagado (o original está no git). Nenhum privado ficou órfão (medido pelo Roslyn).
- **src:**
  - ~~`RMV1_BridgeCore.cs` (só o teste usa)~~ (28/10/2026: `RMV1.Bridge.*`, 7 tipos; a suíte `test-bridge-core.ps1`, 26 verificações,
    saiu do `Testar_Tudo.ps1` e do `modulos-testes.json` e está em `Testes/Plugins/AS_RM/testes_antigos/`);
  - ~~`PlatformOptionsDialog`~~ (removido em 28/10/2026);
  - ~~`PlanificacaoFlow.DrawingCode`~~ (removido em 28/10/2026; o `Runtime.DrawingCode` fica: é usado);
  - ~~`FuroVirola.FuraVirola/SelaBocaLobo` e privados~~ (removidos em 28/10/2026: sem chamador por nome, reflexão ou texto);
  - ~~`ConeNativo.Cria` e o desvio `ConeAninhado` (sempre false)~~ (removidos em 28/10/2026: campo privado escrito só pelo
    inicializador, conferido no IL, e sem reflexão; o cone nativo segue pela etapa encadeada, como já seguia);
  - ~~`EmissionHost.LastRunDirectory`~~ (removido em 28/10/2026: só era gravado);
  - ~~todos os `*.Ensaios.cs` (ensaios de desenvolvimento)~~ (28/10/2026: `Chapas.ConeNativo.Ensaios.cs`, `Chapas.Gerador.Ensaios.cs`
    e `GuardaCorpo.Gerador.Ensaios.cs`; nenhum tinha `[CommandMethod]`).
  - ~~**Novos candidatos (28/10/2026, terceira leva):** `Poli.Folga` e `Poli.Ponte` (Furos)~~ — removidos em 28/10/2026 (aprovação do
    usuário): ficaram sem chamador quando a folga e a ponte passaram para o furo exato (`FuroExato`/`RegraFuros.Ponte`); o `FolgaFace`
    privado já tinha sido substituído (`FolgaVirola`). `Poli.Dentro` e `Poli.DistBorda`, que eles usavam, continuam em uso.
  - ~~**Novos candidatos (28/10/2026):** `Gerador.Planificar` (Chapas) e os privados `ApiBridge.Json`, `Arranjo.CI` e
    `Pecas.SuporteViga` (Marinheiro)~~ — removidos em 28/10/2026 (aprovação do usuário). O `Planificar` ficou sem chamador quando o
    `PlanificarArquivo` dos ensaios saiu; os três privados já não tinham referência (Roslyn).
  - **Prova da remoção dos seis itens acima (28/10/2026):** cada um conferido por chamada em C#, reflexão (`GetType`/`GetMethod` só
    alcançam `RMV1.Runtime` e `Desenhista`) e texto (`.ps1`, `.py`, `.json`, `.lsp`, testes, incluindo o `TestesFuros.cs` e os
    trechos lidos pelo `test-regras-duplicadas.ps1`). O `comparar_dll.ps1` (`2F7B8511C475…` → `5696989393E4…`) acusou 20 diferenças,
    todas desses membros: os seis, os auxiliares que o compilador gerou para eles (3 lambdas e 3 caches de delegate do `SuporteViga`;
    a closure e as 2 lambdas do `Ponte`) e os inicializadores estáticos dos dois campos (`ApiBridge..cctor` perdeu só as 5 instruções
    do `Json`; o `Arranjo..cctor` existia só para o `CI`). 744 → 743 tipos, 4639 → 4628 métodos. As dependências entre módulos não
    mudaram (77 verificações, mesmas 64 arestas e 12 ligações por texto). Vale ao reinstalar; nada ensaiado no AS.
  - ~~**Novos candidatos (28/10/2026):** as constantes públicas `Pecas.T_SUP` e `Pecas.T_ORE` (Marinheiro)~~ — removidas em 28/10/2026
    (aprovação do usuário): ficaram sem leitor com a saída do `SuporteViga` (Roslyn: nenhum identificador com esses nomes nas fontes do
    AS; texto: nenhum `.ps1`/`.py`/`.json`/teste). `Pecas.VigaTeste` fica: a opção `viga_teste` do plano o alcança
    (`Gerador.VigasTeste`). Prova: `comparar_dll.ps1` (`5696989393E4…` → `53311DBD8465…`, só esta remoção) acusou 2 diferenças, os
    dois campos (`F PAGold.Marinheiro.Pecas::T_ORE/T_SUP:Double` só em A); 743 tipos, 4628 métodos e 169419 instruções IL iguais
    (constante é copiada no uso, então nenhum IL mudou). O `test-regras-duplicadas.ps1` (R0) passou a medir "constante do
    marinheiro do AS sem leitor" (antes "Pecas.T_ORE, Pecas.T_SUP"; agora nenhuma).
- **base:**
  - ~~UI de FormGerar e `PassosEntrega`~~ (removidos em 28/10/2026; `FormGerar` virou `static class` com `Mostrar`, `PassosGerar` e
    `GenerationStages`);
  - `Painel.App`, `FlowApplication`/`FlowIcons`, `FlowQueue.Poll` (não confirmado no host) — ficam;
  - ~~`Desenhista.MoverRegiao`, `FlowStore.Hybrid`, `EscalaChapas.Teste`, `Arranjo.Listar`~~ (removidos em 28/10/2026);
  - `RMV1T_FUNCOES/PARAFUSOS/VERSAO` (são comandos: alguém pode digitá-los) — ficam.
- **Nomes errados herdados do rename:** ~~`Config_Escala_Chapas_RMV1.Base.ps1`~~ (o arquivo real é `..._PAGold.ps1`),
  ~~`Tabelas_RMV1.Base`~~ (a pasta real é `Tabelas_PAGold`) — corrigidos em 28/10/2026. Eram só texto: comentários (`PAG_EscalaChapas.cs`,
  `PAG_Encaixe.cs`, `Painel.App.cs`, `Config_Escala_Chapas_PAGold.ps1`, `Config_Funcoes_Chapas_PAGold.ps1`), o `_comentario` do
  `padrao_PAGold.json` e duas mensagens (o log do `EscalaChapas.Aplicar` e o `throw` do `Config_Funcoes_Chapas_PAGold.ps1`);
  nenhum caminho ou chamada usava esses nomes.
  - Restam do mesmo rename (fora desta lista, não mexidos): `Config_Funcoes_Chapas_RMV1.Base.ps1`, `Config_Processo_Livre_RMV1.Base.ps1`,
    `Config_Escalas_RMV1.Base.ps1`, `Config_Vistas_Topo_RMV1.Base.ps1` (comentários e mensagens em `base/runtime` e no
    `PAG_EscalaChapas.cs`), `Abrir_AdvanceSteel_RMV1.Base.cmd` (mensagem PARAR do `Fluxo_Pranchas_PAGold.ps1`) e
    `Guia_rapido_RMV1.Base.pdf` — este é CAMINHO em execução (`RMV1P_AJUDA`, `Painel.Fita.cs`): corrigir muda comportamento.

## Duplicações a unificar (fase 3)
- **AS × Revit × Python, medido em 28/10/2026** (`test-regras-duplicadas.ps1`: 150 verificações — 104 regras iguais, 7
  divergências registradas com valores, 39 de cobertura/informação; antes da quinta leva 134 = 88 + 10 + 36; antes da quarta
  123 = 82 + 10 + 31; antes da terceira 110 = 67 + 16 + 27; tabela completa e decisões em `Testes/Plugins/AS_RM/tests/regras-duplicadas.md`):
  - **já no núcleo comum (`../Comum`, 28/10/2026):** Ø médio e lado médio do retângulo; poligonal média do perfil; passo e
    posições dos furos em série; a regra de aceite dos furos (a do AS, decidida pelo usuário: ponte e folga ≥ espessura também no
    Revit, e o AS revalida o plano importado); marinheiro (TemGaiola, lances, estações, constantes e a conferência NR-12 única,
    decidida pelo usuário: a união das duas); guarda-corpo (34 constantes, balaústres da escada, largura da CH01);
  - **decidido:** `ref`/`raio` obrigatórios no plano (sem valor escondido no AS e no Python);
  - **divergentes que ficam:**
    - furos em série: limites 720 × 2000 (decisão do usuário, 28/10/2026: "O limite de quantidade continua de cada plugin");
    - marinheiro: Ø do degrau (13 k) só no AS (o Revit não tem o parâmetro);
  - **decidido e aplicado na quinta leva (28/10/2026):** as recusas de furos que eram só do Revit (furo maior que o raio, virola
    pequena, volta com 1 furo) valem no AS interativo e, menos a volta com 1 furo, na revalidação do plano (`RegraFuros`, Comum);
    `fix_alt`/`PAG_Fixacao_Altura` ≤ 0 = "sem valor" nos dois (vazio ou ausente = 150);
  - **decidido e aplicado na terceira leva (28/10/2026):** superfície de medida dos furos (o AS interativo também na fibra média,
    com o furo exato: 65 → 66 etc.); raio do degrau desenhado 16,7 nos dois (`FormaMarinheiro.RD`); `lance_max`/`sup_max` ≤ 0 =
    "sem valor"; direções `ex`/`ez` do plano com 6 casas; cópias antigas do marinheiro para o histórico.
  - **decidido e aplicado na quarta leva (28/10/2026):** `ref` fora de "medio"/"externo"/"interno" recusado no AS (`PlanoChapa`, lista
    `LinhaMedia.RefConhecida` do Comum) e no Python (`faltas_do_plano`, cópia `REFS`), e o Revit confere o `PAG_Ref` ao exportar
    (`Exportacao.ConfereRef`; antes valia "medio" sem aviso nos três); no Revit, `PAG_Fixacao_Espacamento` ≤ 0 chega à conferência
    (antes o `Le` o trocava por 2000; vazio ou ausente continua 2000).
- `ATRIB=9` em 4 lugares; dimensões de tabela e larguras Arial em 7 lugares (C#, PS, Python).
- Helpers `Str/Num/Int` em 6 arquivos, com semânticas diferentes.
- Carimbo escrito em 4 lugares.
- Preservação de marcas: `FlowRunner.CaptureMarks` × `PlatformJob`.
- Marcas por detalhe: `Fabricacao.Situacao` × `FlowRunner.DrawingDetails`.
- `LinhasDe` ≡ `LinhasDaCota`; `ASTools.Notas` ≡ `Desenhista.GravarNotas`.
- Caminho `Legacy\AdvanceSteel\Tabelas_PAGold` em `Obra.Raiz` e em `PlatformExecutor.Engine`.
- Nomes repetidos: `Gerador` ×3, `Comandos` ×3, `App` ×2.
