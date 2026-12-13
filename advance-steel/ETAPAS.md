# AS RM — fluxo de pranchas: etapas, scripts e contratos de dados

Estado de 28/10/2026; as linhas são aproximadas nessa data. Leia só a seção da etapa ou do contrato que vai mexer.

Abreviações:
- **RT** = `base/runtime/` (empacotado em `Legacy/` no bundle)
- **TP** = `RT/AdvanceSteel/Tabelas_PAGold/`
- **F** = `TP/ferramentas/`
- **Q** = `RT/AdvanceSteel/Qualidade/`
- **SC** = `RT/Scripts_Claude/`
- `<T>` = pasta de trabalho da obra (`cfg.trabalho`, normalmente `dados/`)
- `<D>` = pasta das pranchas (`cfg.detalhes`)

## E-ENTRADA — como o C# dispara as etapas

### Rota A — job AS RM 1.1 (a usada hoje)
- **Início:** `src/Job/RMV1_PlatformExecutor.Execucao.cs` `Start(mode)`.
  - Modos `generate|full|materials|deliver|verify|refine|tags`. As etapas de cada modo estão em `src/Job/RMV1_JobPolicy.cs` `Stages`.
  - `generate`/`full` usam `FormGerar.GenerationStages` (`base/Painel/Painel.FormGerar.cs`).
  - Cria `<T>/.RMV1_Jobs/<jobId>/` com `job.json` (`rmv1.platform.job` v2), `obra.json` (snapshot da obra + `rmv1_options`), `marks-before.json` e `geometry-before.json`, mais o ponteiro `latest.json`.
- **Processo:** `powershell.exe` 5.1 roda `Legacy/.../TP/Executar_Job_RMV1.ps1 -Job <job.json>`.
  - O PSModulePath é fixado; stdout e stderr vão para `job.log`, com o stderr prefixado por `ERRO: `.
  - O executor define `RMV1_JOB_FILE`, `RMV1_AS_PID`, `RMV1_MODEL_PATH`, `RMV1_TABLE_PYTHON`, `PATH` (python empacotado primeiro), `PYTHONUTF8=1` e `PAG_CORPO=0`.
  - Em seguida chama o Fluxo com `-Config <snapshot> -Etapas "<etapas a partir de nextIndex>"`.
- **Etapa a etapa:** `TP/job_state_rmv1.py <job> begin|skip|end <etapa>`.
  - Saídas: 0 = ok, 3 = cancelado (`cancel.json`), 2 = diário inconsistente.
  - `$LASTEXITCODE≠0` derruba a etapa; o fim de cada uma imprime `== <etapa> concluída em N s`.
- **Andamento:** `src/Andamento/RMV1_Progress.cs` relê `job.json` a cada 1 s e os últimos 64 KiB de `job.log`. A linha `RMV1_PROGRESS {...}` não é lida por ninguém; desde 28/10/2026 (ensaio de interface, item 4) a janela não a mostra, nem o registro cru
  do PowerShell (`ProgressState.CleanLog`); o job.log continua completo. Desde a mesma data o job.json/job.log são lidos e gravados com repetição
  em "Acesso negado" passageiro (OneDrive) e o `Check` do Idle não deixa exceção escapar (item 13).
- **Encerramento (`Check()` no Idle):**
  - exit≠0 → `failed`, com a causa tirada do log por `ProgressState.Explain`;
  - exit=0 → `awaiting_model_verification` → `awaiting_native_verification` (marcas, geometria, `NativeReview.Run` → `native-drawing-review.json`, `review-hashes.json`, `native-proof.json`) → se existir `entrega_<jobId>.json`, `entrega_rmv1.py finalizar` (60 s) → `completed_for_review`.
- **Retomada (`Resume()`):** exige hashes iguais. A próxima etapa precisa estar em `JobPolicy.Recoverable` (= `SAFE` em `job_state_rmv1.py`).

### Rota B — painel antigo
- Em `base/Painel/` (Painel.App.cs, `Executor`; Painel.Fita.cs, comandos): comandos `RMV1P_PAINEL/ETAPA/REVISAO`; executa o Fluxo direto, sem variáveis `RMV1_*`, com o python do PATH.
- Lê as opções de `<modelo>.rmv1.fluxo.json` e as copia para `<T>/.RMV1_Opcoes/<guid>/obra.json`. A etapa `entrega` recusa rodar sem job.

### Outros pontos de entrada
- `src/Planificacao/RMV1_Planificacao.cs` chama `Q/qa_pranchas.py`.
- `Instalar_RMV1.ps1` (≈31) roda `resumo_materiais_rmv1.mjs --check-deps`. Desde 06/11/2026 o pacote instalado tem uma pasta por versão (`Contents\<RMV1_..._hash12>_<hash8>\` com DLL + Legacy/Flow/scripts/mcp/dependencias.json; `Contents\runtime` comum): RT fica em `Contents\<versão>\Legacy\`. Modos `-Instalar`, `-Pendente` (AS aberto), `-Limpar` (`scripts/Instalar_RMV1.Funcoes.ps1`).
- Rota B (painel antigo) e o arranjo do tanque passam `RMV1_AS_PID` = PID do AS (desde 06/11/2026 no painel).

### Saída dos scripts
- Fluxo: `exit 2` = PARAR, `throw` = erro.
- `exit 2` também em `conferir.py`, `entrega_rmv1.py`, `gerar_folha_bases.py` e `pdf_tools.py separar`.

## E-TABELA — etapas (`switch` de `TP/Fluxo_Pranchas_PAGold.ps1`)
Os arquivos ficam em `<T>`, salvo indicação. Na coluna Obs., "N" = etapa não retomável.

| Etapa | Scripts/funções | Comandos RMV1T_* | Lê | Grava | Obs. |
|---|---|---|---|---|---|
| projeto | Fabricar | PROJETO | cfg.projeto_dados | fab_projeto.json | altera modelo; N |
| fabricar | Fabricar, Preparar-EscalaInicial, Salvar-ModeloAntesDaNumeracao, Compactar-Conjuntos | SITUACAO, POLIVIGAS, ESCALA_CHAPAS, NUMERAR, DESENHOS, ENCAIXE, NC | `fabricacao.*`, `compactar_conjuntos`, rmv1_options | situacao_pre_fabricar/apos_numerar.json, fab_*.json, numeracao/, conjuntos_desenhados.json, encaixe_*.json, backup do modelo | altera modelo, cria pranchas e NC; N |
| numerar · desenhos · polivigas · nc · situacao · refazer_* | Fabricar (+Compactar) | homônimos | padrao+cfg.fabricacao | fab_*.json, situacao_as.json, `<D>/_descartes` | fora do GenerationStages |
| pecas_iguais | `Unificar-PecasIguais` (também dentro de fabricar, logo depois de numerar): `Ler-PropsModelo`, `TP/pecas_iguais.py` candidatos/comparar | PROPS (ler e gravar), GEOMETRIA (`corpo: true` só das candidatas), SITUACAO | props_modelo_parsed.json, `pecas_iguais` (ativo, tolerancia_mm 1.0, conjuntos) | pecas_iguais_geo.json, pecas_iguais_corpos.json, pecas_iguais.json (relatório), pecas_iguais_props.json(.log) | desde 02/11/2026: peça igual (corpo real a menos da tolerância, nas rotações que levam a peça nela mesma: espelhada, virada de ponta) com outro número → o menor número; conjunto que fica igual → a menor marca (MainPartNumber na principal). Altera modelo + QSAVE; a numeração do AS continua em dia (ensaio e1: 1027 → 1016). Fora do fabricar: depois refazer_conjuntos, refazer_pecas, dados, arranjo!... `RMV1_PECAS_IGUAIS_SIMULAR=1` só relata. Desde 03/11/2026 (usuário: "mesmo corte que muda até 4 mm de comprimento ... um desenho só"; decisão: mesma marca, um comprimento): perfil reto igual a outro a menos de até `comprimento_mm` (4) - as duas pontas iguais, cada uma com o que tem perto, a diferença no meio - vira `pecas_iguais_comprimento.json`; `RMV1T_COMPRIMENTO` (`Beam.SetLengthOffset`, nunca BeamShortening) prolonga a classe mais curta na ponta LIVRE (a metade sem furo, recorte nem peça soldada; senão encurta a mais comprida na dela; nenhuma = fica), QSAVE, renumera (preservar_marcas false) e compara de novo com `sem_comprimento`. e2: 1007 x 1037 NÃO entram - o topo da 1037 tem um degrau de 3 mm (corte diferente) |
| quadro | Lisp | POSPRANCHAS | folhas 1xx | lote_quadro.json(+log) | explode o BOM na camada LISTS |
| dados | Lisp, ChamarNet, Fabricar, LerEixos, `F/ler_quadros.py`, `F/parse_props.py` | INSPECIONAR, SITUACAO(`marcas:true`), PROPS, GEOMETRIA | `<D>`, modelo (COM), corpo_pular.txt | insp/<folha>.json, quadros_as.json, **detalhes_nativos.json**, props_modelo*.json, bbox_modelo.json, geometria_modelo.json, props/bbox_bases* | só leitura |
| eixos | `TP/eixos_auto.py`, LerEixos | EIXOS | props, bbox, eixos_auto/criados.json | eixos_spec.json(.log), eixos_auto.json, eixos_criados.json | Grid1D + QSAVE; N |
| arranjo | `SC/as_arranjo_geral_auto.ps1` → `SC/anotar_arranjo.py`; EsconderCameras | ARRANJO, DESENHAR | props/bbox, tabelas.json, arranjo_cameras/vistas.json | `<D>/Sheet NNN GA*`, arranjo_*.json; **reescreve o `-Config`** (pranchas, ga_tabelas; no job o diário re-arma a trava do snapshot no fim, desde 28/10/2026) | câmeras + QSAVE; N. Desde 06/11/2026 só os CONJUNTOS DE DF ganham balão com chamada (`TP/conjuntos_df.py <obra> --itens itens_marcas.json` grava `so_marcas`; `scripts/marcas_tanque.py` desenha só essas, as outras peças continuam obstáculo e `apagar_marcas_as` continua com todas; a mesma regra do QUADRO DE MARCAS; opt-out `arranjo_so_conjuntos_df: false`). Desde 03/11/2026 (marcas com chamada do fluxo, fora do tanque): balão do AS do tamanho de uma marca (até 8 x 6 mm, mais alto que 4,25 mm) e FORA das caixas das grades vai para PAG-AS-OCULTO (o apagar_marcas_as não lê o texto deles pelo .NET; a letra/número dos eixos, 4,0 mm e dentro da grade, fica) Desde 12/11/2026 (plataforma 1010): nível da base = chapa horizontal atravessada por CHUMBADOR (a escada marinheiro desce abaixo das bases e a regra "até 60 mm do aço mais baixo" não achava nenhuma; sem chumbadores vale a regra antiga); frontal com corrente ENTRE NÍVEIS + altura total, do lado OPOSTO ao da escada marinheiro; escada no terço de fora da vista = correntes para FORA da vista (iam pelo meio do desenho); `marcas_tanque.py`: chamada de balão que risca cota/texto/bolha custa 25 mm por anotação. As anotações das folhas GA existentes são refeitas pela etapa `elevacoes` (`-Anotar`) **Balões ALINHADOS** (12/11/2026, usuário: "está muito mal organizado as marcas dos itens"): `marcas_tanque.py --otimizar --alinhar` põe os balões em fileiras e colunas em volta da vista (cada marca no lado de que a peça GRANDE do conjunto está mais perto; uma linha por lado, no 1º afastamento de 7 a 29 mm em que todos cabem; chamada saindo do meio da peça que corre ao longo do lado; chamada que riscaria cota tira a marca da fileira; peça a mais de 30 mm do contorno e lado sem lugar = lugar livre mais perto, como antes; duas marcas no mesmo ponto = uma aponta um ponto só dela). Perfil reto sem malha ganhou pontos ao longo do eixo (era só o centro da caixa). Opt-out `marcas_alinhadas: false` na obra. A corrente entre níveis da frontal deixa 13 mm para a coluna de balões. `-Anotar` limpa a PAG-AJUSTE da folha (números órfãos das cotas antigas) |
| elevacoes | montar_tabelas.py (cálculo), `TP/folhas_montagem.ps1` → `gerar_folhas_montagem.py` | ARRANJO (câmeras "PAG ELEV"), DESENHAR | props/bbox, geometria_modelo, tabelas.json, bases_folha.json, montagem_elev_folhas.json | montagem_elev_*.json (+ _cameras, _ops_croqui), `<D>/0NN.dwg` | desde 01/11/2026 o aço é vista do AS (câmera cortada na fila/eixo, estilo 93), renomeada de "Sheet NNN GA" para 0NN.dwg; eixos e textos do AS vão para PAG-AS-OCULTO (apagar eixo apaga a vista); falha → croqui; opt-out `folhas_montagem.vistas_as: false`; move órfãs para _descartes. Desde 02/11/2026 são as MARCAS GERAIS: folha própria "PLANTA DA ESTRUTURA (SEM PISO)" (câmera de cima cortada abaixo do piso, estilo 99) + folha das elevações; só a estrutura - escada marinheiro, guarda-corpo, piso e degraus ficam de fora (`folhas_montagem.excluir`): o AS desenha tudo e o PS manda para PAG-AS-OCULTO cada peça cuja caixa no papel bate com a de uma peça de fora (`ocultar` da câmera); cada ocorrência leva marca, peça solta "5 (1016)"; uma chamada RMV1T_ARRANJO por folha (duas na mesma chamada: a 2ª saía vazia); escala também cabe na fileira do AS (`largura_fileira_as` 700). Filtro de objetos da câmera e câmera justa = vista VAZIA (não usar). Desde 02/11/2026 (tarde, usuário: "quero algo profissional... coloca um isométrico... só a marca, tipo 1010"): estilos PAG 143 planta / 144 elevação / 145 isométrico (`ferramentas/Config_Estilos_MarcasGerais_PAGold.ps1`: guarda-corpo, escada e chapa E40 desligados no mapa de representação); planta com o olho ACIMA de tudo (cortada abaixo do piso o AS pintava as vigas de preto) + VISTA ISOMÉTRICA na mesma folha; marca = número da PEÇA principal num octógono (`poli` com `marca: true`, desenhado também sobre a vista do AS), chamada até o centro do perfil (curva: meio do eixo; anel fechado pelo comprimento); planta/isométrica: cada marca no lugar livre mais perto do perfil (sem encostar em linha, sapata, texto ou outra marca e sem chamada cruzando outra); elevações: fileiras fora do desenho. Desde 03/11/2026 o parafuso/furo/chumbador dentro da caixa de uma peça de fora (`ocultar`, mesmo que o estilo PAG nem desenhe a peça) e fora de qualquer peça visível também vai para PAG-AS-OCULTO (parafuso da escada solto no meio da Elevação da Fila B). Desde 03/11/2026 (usuário: "DM-04 não precisa e junte a DM-02 e DM-03 em só uma folha, pode colocar a escala 1:25 e não precisa de todas as elevações"): FOLHA ÚNICA de marcas gerais a 1:25 (`escala_folha_unica`) com planta, isométrica e UMA elevação de fila e UMA de eixo (as com mais peças no plano); opt-out `folhas_montagem.folha_unica: false` volta à planta+isométrica numa folha e às elevações em outra. A folha de VISTAS ISOMÉTRICAS dos outros cantos (iso:SE/NE, `EIXOS_ISO`) ficou desligada por padrão (`isometricas: true` liga). Nas isométricas a marca de peça em pé aponta para 1/4 da altura (abaixo do piso; o pilar de trás parecia apontar o anel) e o parafuso de peça de fora só fica se estiver dentro de uma CHAPA visível (`manter` da câmera) Desde 12/11/2026: ANTES das folhas de montagem a etapa refaz as anotações das folhas de arranjo que já existem (`SC/as_arranjo_geral_auto.ps1 -Anotar`: níveis, cotas, correntes da escada e balões com chamada; folha GA protegida fica como está; falha vira AVISO e a etapa segue; respeita a opção Arranjo). Nível da base pela chapa com chumbador (como no arranjo); com 2+ níveis na elevação a fileira de marcas da ESQUERDA fica junto da vista (7 mm) e a cota entre níveis + os níveis vão por fora dela (as chamadas cruzavam a cota e o texto do nível); a marca que cairia na linha tracejada de um nível sobe para logo acima dela Planta e isométrica das marcas gerais: chamadas só a 0/45/90 graus na 1ª passada (`range(24 if frouxo else 8)`). O job `tags` roda `tabelas` depois de `elevacoes` (o carimbo da folha recriada saía com PÁGINA 002 e sem a linha de revisão) **Planta das marcas gerais com as marcas em FILEIRAS** (12/11/2026, usuário: "Sim" a levar as marcas da planta para fora do desenho; `ALINHAR_PL`, opt-out `folhas_montagem.marcas_alinhadas: false`): cada peça a até 30 mm do contorno vai para a fileira/coluna do lado mais perto (canto e mão-francesa: o lado mais vazio dos dois), na ordem das peças (`_atribui`, a mesma do marcas_tanque.py), chamada reta até o centro do perfil; a cota entre eixos e as bolhas vão para fora das fileiras de baixo e da esquerda (`kx`, `ky`; a planta cresce `FAIXA_ALINHAR_PL` embaixo); marca que cairia em linha de eixo, bolha, outra marca ou cuja chamada cruzaria a de outro lado fica para a procura livre (também o anel, no miolo). O job `tags` termina em `pdf, ajustes, pdf, qualidade` (a reanotação do arranjo limpa a PAG-AJUSTE da folha). **Mão-francesa na elevação (12/11/2026, tarde):** peça inclinada da estrutura ganha a cota vertical do nível logo acima (topo do piso) até o ponto de trabalho de baixo, medido pelo EIXO (`ini`/`fim`; a vista do AS corta a ponta de cima na profundidade da câmera); a linha fica 7 mm além da ponta real, dentro do vão; peça NO plano da vista leva também a horizontal do eixo do pilar ao ponto de cima. Opt-out `folhas_montagem.cotas_maos_francesas: false`. **13/11/2026:** a etapa tabelas (`montar_tabelas.py`) põe o RESUMO POR PERFIL (COMPRA) (`resumo_perfis.py`) na folha de arranjo, embaixo da planta |
| bases | `TP/folha_bases.ps1` → `gerar_folha_bases.py` | DESENHAR | props/bbox, montagem_elev_folhas.json, bases_folha.json | bases_ops/_tabelas/_folha.json, `<D>/0NN.dwg` | |
| tabelas | `TP/montar_tabelas.py` | DESENHAR (PAG-LISTA) | quadros_as, props, bbox, detalhes_nativos, bases_folha, arranjo_vistas, cfg, geometria_modelo (corpo) | tabelas.json, tabelas_fixacoes_log.txt | apaga LISTS; carimbo/revisão; desde 02/11/2026 o comprimento das peças fora dos quadros do AS é o REAL (extensão do corpo ao longo do eixo; SysLength só sem corpo, PAG_CORPO=0) - a linha de sistema não conta prolongamento/corte das pontas (U 3" 1017: lista 811, desenho 1340); desde 03/11/2026 o grupo de parafusos vai primeiro para um conjunto com DESENHO DE CONJUNTO (quadro numa folha 1xx, a única com tabela FIXAÇÕES), depois a `prioridade_fixacao` - o parafuso do capitel ia para a mão-francesa (só na folha de peças) e sumia das tabelas por folha. Desde 06/11/2026 (usuário: "na folha DM-01 não quero que apareça as marcas das folhas DP, somente DF"): o QUADRO DE MARCAS do arranjo só lista os CONJUNTOS DE DF (`TP/conjuntos_df.py`: marca num quadro do quadros_as.json ou em `marcas_conjunto` de uma folha 1xx do detalhes_nativos.json; degrau comercial fica); as peças sozinhas da DP vão para `linhas_fora` (não desenhadas; `gerar_folhas_montagem.py` ainda as usa nas marcas gerais) e o rodapé vira "PESO TOTAL DA ESTRUTURA (kg)" (todas as marcas). Sem conjunto de DF conhecido não filtra (AVISO). Opt-out `arranjo_so_conjuntos_df: false` |
| notas | `TP/notas_auto.py` | DESENHAR | props/bbox, tabelas.json, cfg.notas | notas_auto.json, lote_notas.json | |
| montagem | `TP/anotar_montagem.py` | DESENHAR | cfg.montagem, props/bbox | montagem.json | sem cfg.montagem não faz nada |
| organizar | ChamarNet | ORGANIZAR_COTAS | padrao.cotas_corte_remover | organizar_cotas.json | cotas do AS → PAG-COTAS; desde 02/11/2026 a LISTA DE MATERIAIS (camada PAG-LISTA) não é obstáculo: o rearranjar tira dali todos os detalhes logo depois (antes, detalhe que o AS pôs embaixo da lista ficava "sem lugar livre" e as cotas caíam em cima da outra vista - DP-01, peça 1029) |
| rearranjar | Fabricar, Mover-Selecao | MEDIR_DETALHES, ENCAIXE | insp/<folha>.json, globais de compactar_conjuntos.ps1 | medir_detalhes(_saida).json, rearranjo_*.json (+ rearranjo_*_dentro.json) | move detalhes 1xx por LISP direto. Desde 06/11/2026 (DF-02 da plataforma 1010 REV00: a vista inferior da escada marinheiro, conjunto 8, desceu para a faixa NOTAS / DOCUMENTOS DE REFERÊNCIA - o compactar encaixa pela caixa do AS e o organizar afasta as cotas para fora dela; o encaixe com os tamanhos reais não coube e a folha ficava "mantida" com o detalhe fora): folha não reencaixada (não coube, sem encaixe ou um detalhe só) passa por `TP/reparo_folhas.py dentro` - cada detalhe fora da área útil (26..829 x 84..582, tolerância 1 mm) ou em cima das tabelas (x > 600 acima do `tab_base`) anda o mínimo para dentro, sem cruzar outro detalhe (com 8 mm para o nome embaixo quando der); senão o lugar livre mais perto; sem lugar: fica, e a qualidade reprova (`desenho_na_faixa`). Desde 06/11/2026 (DF-02 REV00, nota 64,5: a folha ACABADA - camada PAG-VISTAS/PAG-AJUSTE - era pulada inteira): folha acabada NÃO editada à mão passa só pelo "para dentro" (`Medir-ParaDentro`: `RMV1T_MEDIR_DETALHES` com `camadas` = acabamento - PAG-COTAS, PAG-VISTAS, PAG-MASCARA, PAG-AJUSTE, PAG-ESC-CORTE - junto ao detalhe, que anda INTEIRO; sem reencaixe; saída medir_detalhes_acabadas(_saida).json); a função é `Trazer-ParaDentro` (a mesma das folhas não reencaixadas). Teste: `test-folhas-acabadas-dentro.ps1` **11/11/2026:** antes de encaixar os detalhes, `TP/organizar_vistas.py` (só folhas de conjunto) põe cada VISTA do detalhe numa caixa com borda (tudo o que é dela + 8 mm do nome, 20 % maior, 3 a 12 mm por lado) e tira as sobreposições: a linha de baixo desce inteira, na linha a vista livre vai para a direita, vistas em projeção não andam para o lado. Usa `objetos` (classe, texto, caixa) que o MEDIR_DETALHES passou a devolver; move com `Mover-Selecao`; só entra se o encaixe `estantes` comporta o tamanho previsto; mede de novo depois. `padrao.organizar_vistas`; `test-organizar-vistas.py`. |
| pdf | Publicar, `F/incremental.py`, `SC/pdf_tools.py`, `SC/as_exportar_pdf.ps1` (reserva), `TP/refinar_caderno_rmv1.py` | PUBLICAR | `<D>`, estado_desenho.json | `<T>/pdf_<ts>/`, cópia em cfg.pdf, navegacao_caderno_rmv1.json | |
| cotas | `F/palavras_pdf.py`; reserva `F/cotas_bbox.ps1`, `cotas_valores.py`, `limpar_cotas.py`, `cad_helpers.ps1` | COTAS | cfg.pdf/<folha>.pdf | `<T>/cotas/*` (com estado_desenho.json próprio) | apaga/mascara cotas |
| ajustes | `Q/ajustar_cotas_as.py` | DESENHAR (PAG-AJUSTE) | último pdf_*, ajustes_cotas.json, props, geometria | ajustes_ops.json | `SEM_ALTERACOES` liga `$pularPdf` (só em memória); desde 03/11/2026 (passo 7, `cotas_furos`): abertura circular de chapa que o AS cota só com "R=..." (piso 1048 R=665, chapinhas 1046/1047 R=7) ganha as cotas de POSIÇÃO do centro (da borda da esquerda e da de baixo; fora da chapa ou por dentro, entre o furo e a borda, onde a linha de chamada não cruza texto) e a marca de centro - registro `cota_furo` no ajustes_cotas.json, repetido igual nas rodadas seguintes. Notas da peça (CURVA R=... NO EIXO, COMPR. DESENVOLVIDO) por `lugar_nota`: à direita do subtítulo, na altura dele; depois à direita da linha do título; depois embaixo; sem lugar, o comprimento entra na nota da curva ("CURVA R=402 NO EIXO - COMPR. DESENV. = 1741"); folga 0,8 mm; desde 06/11/2026 (passo 6b) o NOME da peça (Nota do modelo sem o número de ordem; notas diferentes na mesma marca = palavras comuns do começo; marca com peça sem nota = sem nome) vai acima da linha do título ("GAIOLA - ARO" na 1005, "ALÇAPÃO - ARO" na 1020), registro `raio` sem `p`; sem lugar acima, segue `lugar_nota` **11/11/2026 (item 8, `cotas_eixos_tubos`):** cota entre eixos de dois tubos paralelos ligados por curvas (corrimão da escada marinheiro 1028/1030 = 350), achados pelo modelo (`retornos_tubos`) e cotados na ponta das curvas; só em `Sheet NNN Assembl*`; `test-marcas-vista.py`. |
| qualidade | `TP/aproveitamento.py` (→ `F/encaixe_conjuntos.py`), `Q/qa_pranchas.py` | REVISAR_COTAS, MEDIR_DETALHES | último pdf_*, conjuntos_desenhados.json | revisao_cotas.json, aproveitamento.json, qualidade/qa.json + PNG | só leitura; desde 01/11/2026 o qa também acusa `peso_zero` (coluna PESO de tabela com 0) e `marca_girada` (número no octógono fora da horizontal), em todas as folhas do PDF; desde 06/11/2026 `desenho_na_faixa` (25 por ocorrência, máx. 50; posicionamento): linha do desenho (vista, cota, chamada) atravessando a borda da faixa de baixo (y 82: notas, documentos de referência, carimbo) - a folha cai abaixo de 80 e entra no reparo (antes só o texto que cortava a borda contava; o DF-02 da plataforma 1010 REV00 teve 89,5 com a vista do conjunto 8 dentro da faixa); desde 02/11/2026 mede também a GA e roda `Q/marcas_folhas.py` (marcas.json: `marca_cruzada`, `marca_solta`; RMV1T_MEDIR_DETALHES grava `marcas` e `pecas` por folha). Desde 03/11/2026: `pouco_ocupada` só quando a média da categoria chega a 40% (a folha que sobra numa categoria pequena não tem o que corrigir); a revisão geométrica aceita o nome AO LADO da vista, na altura dela, até 12 mm (Desenho.Vistas.cs põe assim sem lugar embaixo); conjuntos: RMV1T_ENCAIXE/encaixe_conjuntos.py equilibram as folhas (mesmo número de folhas, a mais vazia sobe > 5%) |
| corrigir | ChamarNet | REV_CORRIGIR (`base/Revisao/PAG_RevCorrigir.cs`) | revisao_cotas.json | revisao_corrigir.json | altera DWG; só as correções automáticas (a revisão do Claude saiu daqui em 01/11/2026). Ajustes da IA (desde 02/11/2026): lugar pedido ocupado → o livre mais perto até 6 mm (limite 15 mm); `mover_texto` também nas tags do plugin (PAG-MARCAS do arranjo, PAG-ELEV das marcas gerais: número + octógono andam, a chamada estica, a ponta fica). Desde 03/11/2026 (laço "até nota 10"): chamadas cruzadas de duas marcas do mesmo tamanho -> `trocar_marcas` (os dois textos trocam de lugar, proposto primeiro pelo `marcas_folhas.py propor`); "cota_repetida" que só a qualidade acusa entra na lista (`Q/repetidas_qa.py` -> revisao_cotas_qa.json); número sem lugar em cima de texto do AS ("30" x "R=20") -> o texto do AS anda até 8 mm; ao mover um rótulo só sai o ajuste DELE (texto igual ou fundo centrado - antes o fundo do "30" vizinho sumia e o "30" aparecia duas vezes); "cota N repetida" de trechos diferentes da mesma corrente: o número mais longe vai para o meio do trecho dele ou para a outra ponta; depois da correção as marcas são MEDIDAS DE NOVO (RMV1T_MEDIR_DETALHES) e, se a correção criou chamada cruzada, mais uma rodada só das marcas (revisao_corrigir_2.json). Desde 06/11/2026: folha 1xx/2xx com `desenho_na_faixa` em `qualidade\qa.json` (`Folhas-NaFaixa`), não editada à mão -> `Medir-ParaDentro` (o detalhe inteiro volta para a área útil; medir_detalhes_faixa(_saida).json) **11/11/2026:** depois de `marcas_folhas.py propor`, `Q/organizar_marcas.py` acrescenta ao mesmo JSON de ajustes as marcas de vista compacta e poluída (>= 10 marcas, lado <= 170 mm) em duas colunas fora do desenho, na ordem das pontas (`test-marcas-vista.py`). |
| revisao_manual | inline; `TP/revisao_claude.py` (propor, decisao, relatorio), `TP/janela_revisao_ia.ps1` (powershell.exe -STA à parte); se houver ajuste aceito: REV_CORRIGIR só com eles e fluxo filho `pdf,dwg,qualidade` (sem `RMV1_JOB_FILE`, com `RMV1_FLUXO_FILHO=1`) | REV_CORRIGIR | revisao_cotas.json, qualidade/qa.json, cfg.pdf/<folha>.pdf | revisao_claude/{ajustes,janela,decisao,ajustes_aceitos,observacoes_aceitas}.json + PNG, `Automacao_<obra>/Relatorio_Revisao_Claude.md`, revisao_manual.json, `%APPDATA%/RMV1_AdvanceSteel/revisao/<chave do modelo>.json` (`{modelo, lista, indice}`; desde 28/10/2026 um por modelo, antes `revisao_atual.json` global) | desde 01/11/2026: REPARO (`TP/reparo_folhas.py` auto|ia|decisao + `Aplicar-Reparos`/`Refazer-Saidas` no Fluxo): folha com nota < mínimo tem os detalhes mal colocados (fora da moldura, sobre tabela ou outro detalhe; caixas reais de medir_qualidade_saida.json) movidos para o lugar livre mais perto ou a folha reempacotada; sem solução sozinho, o Claude propõe movimentos de detalhe e a janela pede o aceite (`reparo/janela.json`, `decisao.json`); até 3 rodadas, cada uma refaz pdf,dwg,qualidade (opt-out `reparo_folhas: false`); nota baixa por outro motivo (marca girada, peso 0) não tem reparo; TRAVA DA NOTA (`Conferir-NotaMinima`, fim de revisao_manual e início de entrega): folha com nota < 80 em qualidade\qa.json = `PARAR:` + exit 2 (mínimo em `nota_minima` da obra ou RMV1_NOTA_MINIMA); **desde 08/11/2026 (2.0) a parte da IA (revisão no fim + `reparo_folhas.py ia`) só roda com "Revisão pela IA (Claude)" LIGADA em Perfil e opções (`rmv1_options.AiReview`, padrão desligada; perfil antigo sem a chave = desligada; obra sem `rmv1_options` = como antes) — `revisao_claude.desligado_nas_opcoes`**; revisão da IA no FIM (folhas inteiras + pontos restantes; desde 02/11/2026 REVISÃO GLOBAL: o pedido leva as marcas do quadro/lista de cada folha e os rótulos medidos de marcas.json, e a IA confere coisa fora do lugar e tag apontando a peça errada, propondo CORREÇÕES G1, G2... - mover texto/tag/número - conferidas no PDF pelo `revisao_claude.py` e aplicadas como os ajustes; aceite automático dos ajustes, sem janela, com `"revisao_claude_aceitar": "ajustes"` na obra ou RMV1_REVISAO_IA_ACEITAR=1; observações sempre pela janela), janela de aceite (nada vem marcado; 30 min sem resposta ou `RMV1_REVISAO_IA_JANELA=0` = nada aceito; mesma versão dos PDF já decidida = não pergunta de novo); a lista do "Próximo problema" junta revisão geométrica + peso_zero/marca_girada + observações aceitas; lido por RMV1T_REV_PROXIMO (`RevisaoPonteiro`, mesma chave) |
| dwg | ChamarNet | DWG_AUTOCAD | atributos_comuns.PROJECT_NO | dwg_autocad.json, `<T>/../DWG_AutoCAD/` | recalcula a sigla DM/DF/DP em PS |
| mudancas | ChamarNet, `TP/mudancas.py` | DXF | DWG_AutoCAD, base anterior | mudancas/ (json/txt/html) | depende de `~/.claude/skills/cad-drawings` + ezdxf |
| excel | `TP/exportar_lista_rmv1.py` → `anexar_resumo_rmv1.py` → node `resumo_materiais_rmv1.mjs` | — | props, tabelas.json | Lista_Materiais_RMV1.xlsx, resumo_materiais_conferencia.json | |
| conferir | `TP/conferir.py` | — | props, quadros_as, NC, PDF, tabelas.json | conferencia.txt | exit 2 derruba a etapa. Desde 05/11/2026 a CURVA COMERCIAL (abaixo) não é cobrada: nem NC (o `<marca>.nc` que o AS grave sai da conta) nem desenho de peça |
| entrega | `TP/entrega_rmv1.py preparar` | — | job.json, xlsx, conferencia.txt, estado_desenho, caderno, DWG, NC/DXF, modelo | `Entrega_REV<rev>_<job>.preparacao/`, entrega_<jobId>.json | só com RMV1_JOB_FILE |

### Proteção das folhas editadas à mão (desde 02/11/2026)
Usuário: "se eu editar alguma coisa, ela tem que ficar lá daquele jeito, pra não ficar atualizando sozinho".
- **Estado:** depois de cada etapa (no `finally` do laço, mesmo se ela cair) o fluxo grava o SHA-1 de cada folha como ELE a deixou em
  `<detalhes>\_rmv1_folhas_estado.json` (`Registrar-EstadoFolhas`).
- **Detecção:** no começo de cada rodada (não no fluxo filho, `RMV1_FLUXO_FILHO=1`), folha cujo hash mudou desde então = editada por fora
  → entra em `<detalhes>\_rmv1_folhas_protegidas.json` (`Detectar-EdicoesManuais`; `PAG_PROTEGIDAS` com os caminhos). A janela de edição
  (RMV1T_EDICAO, `base/Revisao/PAG_EdicaoJanela.cs`) também protege (toda edição feita nela) e libera (RMV1T_FOLHA_LIBERAR: sai da lista e
  o hash atual vira o "deixado pelo fluxo").
- **Folha protegida:** só tabelas, notas e carimbo (`incremental.py`, `CAMADAS_LIVRES`: PAG-LISTA, PAG-NOTAS, PAG-ELEV-TAB, PAG-BASES-TAB).
  Não mexem nela: elevacoes e bases (a etapa inteira é pulada), arranjo!, montagem/marcas/ajustes/máscaras (incremental), quadro,
  organizar, rearranjar, cotas, corrigir e os ajustes da IA (`Filtrar-Protegidas`, `revisao_claude.py` recusa) e o reparo;
  refazer_* para com `PARAR:` antes de descartar. Teste: `test-protecao-folhas.ps1`.
- **Folhas de montagem/marcas gerais são "tudo ou nada":** a etapa elevacoes apaga e recria juntas as câmeras de todas elas no modelo;
  com uma só protegida a etapa inteira é pulada (liberar só a 002 não a refaz enquanto a 003 estiver protegida - a mensagem lista quais liberar).
- Ensaio no AS (e1, 02/11/2026): 002 editada pela janela (tag movida + marca 1999) e 003 editada por fora → as duas protegidas, elevacoes
  pulada, tabelas/notas/PDF normais e as edições no PDF; liberadas as duas → refeitas. O clique no número vale mais que a chamada de outra
  tag passando por ali (`TagNoPonto`; antes o clique no "1039" moveu a 1037).

**CURVA COMERCIAL ASME B16.9 (05/11/2026, usuário: a curva 90° de raio longo "é padrão, só aparecendo na lista está bom").** Regra única
`TP/curvas_comerciais.py` (BentBeam de UM arco, perfil `Pipe...STD`, raio da linha de sistema = 1,5 x DN ±3% - 1/2" = 38,1 -, ângulo
SysLength/raio = 90° ou 45° ±1°; PolyBeam nunca). Usada por `montar_tabelas.py` ("CURVA 90° RL 1.1/4" SCH40", DIMEN. "-", "ASME B16.9 -
ASTM A234 WPB", NOTAS "COMERCIAL", peso unit. = kg/peça), `conferir.py`, `notas_auto.py` (nota das curvas no GA e conjuntos; "TUBOS CURVADOS"
só com tubo curvado de verdade), `exportar_lista_rmv1.py` (TIPO `CurvaComercial`, resumo "Curvas comerciais (ASME B16.9)") e
`entrega_rmv1.py` (o `.nc` da curva não vai para "03 - NC DSTV"). Sem desenho de peça: processo "Peças A1" com `sem_curvas_comerciais: 52`
(C# `base/Fabricacao/CurvaComercial.cs`, mesmas constantes; casos partilhados em `tests/dados/curva-comercial-casos.json`, testes
`test-curvas-comerciais.py` e `test-materials.ps1`).

**ITEM COMERCIAL: curva + GONZO do alçapão (06/11/2026, usuário: o gonzo é comprado pronto, dobradiça de pino para soldar - "só aparecer
na lista", sem desenho de peça e sem NC).** A regra da curva virou "item comercial" com dois tipos (campo `tipo` = `curva`/`gonzo` do info
de `da_peca`/`marcas`/`ler`; nomes antigos mantidos). Gonzo = peça `StraightBeam` cuja Nota contém `GONZO` (sem diferenciar maiúsculas e
acentos; o gerador do marinheiro põe "ALÇAPÃO - GONZO", `Pipe3/4STD`, 80 mm). Lista: "GONZO DE SOLDA 3/4" x 80" (polegada pelo perfil,
comprimento = SysLength arredondado), DIMEN. "-", norma `COMERCIAL` (`norma(info)`), PEÇA, NOTAS "COMERCIAL". O resto é igual à curva:
`conferir.py` não cobra NC nem desenho de peça, `entrega_rmv1.py` não leva o `.nc`, processo de peças sem ele (`sem_curvas_comerciais`, C#
`ItemComercial` em `CurvaComercial.cs`), `exportar_lista_rmv1.py` com TIPO `ItemComercial` (resumo: seção "Itens comerciais"). A nota
das CURVAS (`notas_auto.py`) usa só as curvas. Casos do gonzo no mesmo `curva-comercial-casos.json` (campos `nota`, `item`,
`descricao_lista`), conferidos dos dois lados; dados reais + 2 gonzos em `test-curvas-comerciais.py`, entrega em `test-platform-delivery.py`.

## E-CONTRATOS — arquivos trocados entre etapas
**Fonte da verdade (desde 28/10/2026):** `contratos/*.schema.json` (JSON Schema), conferidos por `test-contratos.py`
contra amostras reais. O resumo abaixo é só um guia rápido e omite campos (geometria, insp, revisão do table spec…).
- **job.json** — `{contract, version, jobId, operation, status, steps[{name,index,status,startedUtc,finishedUtc,reason}], nextIndex, currentStage, cancelFile, snapshotConfig, snapshotSha256, configSha256, modelCheckpointSha256, pythonExecutable, options}`. Escrito pelo C#, alterado por PS/Python, lido por ProgressState e pelo MCP.
- **props_*_parsed** — `{handleEntidade:{tipo, SinglePartNumber, MainPartNumber, IsMainPart:"True", Material, Role, Volume, Screw*...}}`.
  - Todos os valores são texto.
  - A chave é o handle da entidade, mas o campo `Handle` é outro (o do objeto AS), e é esse campo que `eixos_auto.py` usa.
  - Tem 11 leitores.
- **bbox_*** — `[{h, tipo, min[3], max[3]}]`.
- **geometria_modelo** — `[{h, cs_ini, cs_fim, sec_min, sec_max, erro}]`.
- **insp/<folha>** — `[{h, cls, layer, txt, pos, alt, rot}]`.
- **quadros_as** — `{"Sheet NNN":[{conj, qtd, perfil, nome, pecas[{marca,qtd,desc,comp,mat,peso,total}]}]}`.
- **situacao / detalhes_nativos** — `{numeracao_em_dia, partes_marcadas, documentos[{tipo, arquivo, existe, atualizado, marcas_conjunto, marcas_peca}]}`. As marcas só vêm com `"marcas": true`.
- **table spec** (tabelas.json, bases_tabelas, montagem_elev_tabelas, materiais-tabelas do C#) — `[{arquivo, folha, apagar_camadas, x0, ytopo, atributos{DRAWING_NO,TITULO...}, revisao{linhas[]}, tabelas[{titulo, colunas[{nome,larg,al}], linhas[{cel[],negrito,centro_desc}], rodape[2], x0, ytopo, gap_antes}]}]`. Os leitores acham tabelas pelo **título** e células pela **posição** (`cel[3]`, `rodape[1]`).
- **ops spec** (montagem, bases_ops, montagem_elev_ops, arranjo_ops, ajustes_ops, cotas/mascaras) — `[{arquivo, ops[{op: linha|texto|titulo|nivel|circulo|tag|chamada|cota|mascara|hachura|poli|silhueta|rotulo}]}]`.
- **estado_desenho.json** — `{<camada>:{<dwg>:{fp,versao}}, _sha, _versao, pdf{pasta,ordem,sha}}`.
  - Gravado por `F/incremental.py` e lido direto por `entrega_rmv1.py`, que assume a chave `normcase(abspath)` e o hash sha1.
  - Existe uma segunda cópia em `<T>/cotas`.
- **Revisão:**
  - revisao_cotas `{folhas[{arquivo, folha, problemas[{tipo, txt, r[4]}]}]}`
  - medir_*_saida
  - aproveitamento `{categorias[], problemas{}}`
  - qa.json `{nota_geral, posicionamento, cotas, aproveitamento, folhas[]}`
  - revisao_manual `{problemas[]}`
- **entrega_<jobId>.json** — `rmv1.platform.delivery` v1 `{jobId, sourceModel, modelSha256, draft, final, files[{path,sha256,source}], selectedOutputs, issueType, reviewIssues, status, nativeProof}`.
- **Spec → log dos comandos .NET:** cada `RMV1T_*` recebe um `<spec>.json` e grava `<spec>.json.log`.
  - O desenhista considera falha se o log tiver `ERRO`, `N erro(s)` ou `NUMERAÇÃO DESATUALIZADA`.
  - Também lidas por texto: `PARAR:`, `ERRO:`, `== <etapa> concluída em`, `SEM_ALTERACOES`, `RMV1_BASES_NOT_APPLICABLE`, `EIXO|`, `CAM|`, `numeração em dia: NÃO`.

## E-HELPERS — mudar com cuidado (muitos dependentes)
- **`F/desenhista.ps1`**
  - É dot-sourced pelo Fluxo, por folha_bases, folhas_montagem e as_arranjo_geral_auto.
  - `ChamarNet` nunca devolve `$false` (lança erro), então os ramos COM de reserva (`$SemNet`) são inalcançáveis.
  - `Fabricar` lê `$preserveExistingMarks` por escopo dinâmico.
  - A convenção spec → log e a regex de erro estão em cerca de 25 chamadas.
- **`F/as_instancia.ps1`** (06/11/2026): o ÚNICO jeito de pegar o AutoCAD por COM nos scripts (as_doc.ps1, SC/as_common.ps1, as_list, as_send_async, as_abrir, apoio/*); `test-as-instancia.ps1` falha com `GetActiveObject` fora dele.
  - `Get-ASInstancia`: o AS do processo `RMV1_AS_PID` (job: hostPid) pelo ROT - 1) `!RMV1.AcadApplication.<pid>` (registrado pelo plugin, `src/Host/RMV1_RegistroCom.cs`), 2) as entradas `!{CLSID AutoCAD.Application}` (uma por AutoCAD aberto) do PID, 3) `GetActiveObject` só se for do PID. Nunca outro processo: Plant 3D/AutoCAD abertos não interferem; sem achar, para com a lista dos outros AutoCAD. Sem PID: o único AS com o AS RM no ROT, senão o único acad.exe `/product ADVS`.
  - `Confirm-ModeloDoJob`: com `RMV1_MODEL_PATH`, a aba ativa do AS do job é o modelo (caminho normalizado, sem maiúsculas); aberto em outra aba do mesmo AS: ativa e avisa (AVISO no log); fechado: para. O Fluxo chama antes de CADA etapa e o `Get-AS` (as_doc/as_common) no início.
- **`F/as_doc.ps1`**
  - Vincula ao AS pelo PID (`as_instancia.ps1`) e pelo caminho do modelo.
  - `Invoke-DocLisp` só aceita `(command "RMV1T_...")`, o que deixa mortos os fallbacks `PAG_DEV*`.
  - `Mover-Selecao` manda LISP direto, fora dessa lista.
- **`F/incremental.py`**: stdout `NADA`/`TODAS`/`N/M`. Se o script falhar, o desenhista desenha tudo sem avisar.
- **`TP/numeracao.py`**
  - Formato `DM|DF|DP-nn`, também assumido por refinar_caderno e entrega (regex dos marcadores) e duplicado em PS na etapa dwg.
  - O "número lógico da folha" existe em 5 lugares: Fluxo `Folha` (≈147), `montar_tabelas.folha_logica` (≈208), `notas_auto.folhas_de` (≈52), a contagem GA em gerar_folha_bases/gerar_folhas_montagem e `src/Job/RMV1_NativeReview.cs`.
- **`F/parse_props.py`**: a saída tem 11 leitores, e cada um reclassifica pilar/viga/banzo/degrau do seu jeito.
- **`job_state_rmv1.py`/`opcoes_execucao_rmv1.ps1`**: espelham `JobPolicy.Recoverable/Enabled` do C#.
- **Ids das etapas** estão em 6 lugares: switch do Fluxo (+ `$semPranchas`), `PAG_Painel.Etapas/PassosGerar`, `JobPolicy`, `Test-RmvStage`, `SAFE`, `ProgressState.Names`.

## E-FRAGIL — pontos frágeis conhecidos (não corrigidos, salvo os marcados **Corrigido** ou **Resolvido**)

- **Corrigido (AS RM 2.0, 08/11/2026, ensaio do fluxo pelo MCP numa cópia do Plataforma_e15):** folha DF acabada (quadro do AS já
  trocado pelas listas BIM Engineering Suite) numa pasta de dados NOVA (projeto copiado/movido, dados apagados) - o `ler_quadros.py` não tinha
  leitura anterior para manter: LISTA DE MATERIAIS da DF vazia (peso 0,0) e a conferência acusava todos os conjuntos das DF ("não
  aparece em nenhuma prancha de conjunto"). Agora o fim da etapa **dados** roda `TP/quadros_do_modelo.py`: só para DF sem quadro, monta
  o quadro com os conjuntos que o AS registra na folha (`detalhes_nativos.json`) e as peças do modelo (`props_modelo_parsed.json`),
  marcado `"origem": "modelo"`. Ensaio: as listas saíram com o mesmo conteúdo da 1.1 (só a ordem: principal primeiro, depois a marca),
  menos as barras curvas 1005/1020 (±1 mm: linha de sistema x quadro do AS). Teste: `test-quadros-do-modelo.py`.
- **Corrigido (08/11/2026):** comprimento de corte das peças RETAS nas listas = o do AS (`AS_Comprimento` = `Beam.GetLength()`, gravado
  pelo RMV1T_PROPS); o corpo passava da peça (degrau 1000: corpo 642, AS 617,7). Peça CURVA continua com a linha de sistema (o
  GetLength do U 3" curvado 1026 dá 4402 e não o desenvolvido 4177 da nota - a revisão do Claude pegou a divergência no ensaio).
- **Corrigido (08/11/2026):** a conferência somava todas as LISTAS DE MATERIAIS ("aço nas listas de conjunto = 2173,1 kg" com o modelo
  de 1331 kg): agora DF e DP separadas e a DP conferida com a massa do modelo (diferença > 1% ou 5 kg = AVISO).

### Encontrados no mapeamento de 28/10
- **O arranjo reescreve o `-Config`.** No job, esse arquivo é o snapshot congelado. Pela leitura do código, o `snapshotSha256` muda e retomar depois do arranjo seria recusado. **Não confirmado em ensaio.**
  - **Confirmado e corrigido em 28/10/2026 (offline, não ensaiado no AS):**
    - confirmado com o código e com os scripts reais: o `as_arranjo_geral_auto.ps1` (`Atualizar-ObraArranjo`, nos dois ramos: folhas
      novas ou já existentes) grava `pranchas`/`ga_tabelas` no `-Config`, que no job é o `obra.json` da pasta do job. Rodado offline
      no ramo "folhas de arranjo já existem" (sem AS), o hash do `obra.json` mudou (ex.: `885B845527FF` → `28EB9901756D`); o
      `Executar_Job_RMV1.ps1` real recusou retomar ("O plano congelado mudou; execucao bloqueada.", linha 11) e o `Resume` do C# faz a
      mesma conta (`Runtime.Hash(snapshotConfig) != snapshotSha256` → "As opções (Perfil e opções) ou os Dados de emissão mudaram
      ..."). Ou seja: qualquer falha ou cancelamento depois do arranjo não podia ser retomado, com uma mensagem enganosa;
    - corrigido no diário (`job_state_rmv1.py`), como já se faz com o modelo (`modelCheckpointSha256`): no `begin` da etapa
      `arranjo`/`arranjo!` o diário guarda uma cópia do snapshot (`<obra.json>.antes-arranjo`), só se ele ainda é o travado; no `end`
      ele re-arma a trava (`snapshotSha256` = hash novo) só se o snapshot difere da cópia apenas no que o arranjo grava: as entradas
      `"arranjo": true` de `pranchas`/`ga_tabelas`, as das folhas que ele numerou (que ele substitui) e a ordem delas. Qualquer outra
      diferença, ou mudança antes do arranjo, ou outra etapa: a trava fica como estava e a retomada continua recusada. A cópia é
      apagada e o resultado vai para `snapshotRearmes` no `job.json` (`etapa`, `antes`, `depois`, `rearmado`, `motivo`);
    - a trava não ficou mais fraca para nada que não seja a saída do próprio arranjo: depois do fim dele, qualquer mudança no
      snapshot volta a bloquear;
    - teste: `test-job-recovery.py`, classe `SnapshotDoArranjo` (9 → 16 casos): re-arma só com as entradas do arranjo; não re-arma se
      outra chave mudou, se uma prancha do usuário sumiu, se o snapshot já tinha mudado antes do arranjo ou em outra etapa; diário
      sem snapshot (simulado) segue igual; e a reprodução com o script real do arranjo (Windows PowerShell 5.1, como o job) e o
      `Executar_Job_RMV1.ps1` real, que agora retoma (código 0, `awaiting_native_verification`). Antes da correção: 2 falhas e 1 erro.
- **Dependências escondidas entre etapas:**
  - `$pularPdf` passa da etapa ajustes para a pdf só em memória;
  - o modo `refine` roda `corrigir` antes de `qualidade`, então usa `revisao_cotas.json` antigo;
  - o `excel` do `refine` usa `tabelas.json` antigo.
  - **Investigado em 28/10/2026 (offline): as três existem; nenhuma correção feita** (nenhuma é local e clara, e mudar a ordem do
    fluxo exige prova no AS):
    - `$pularPdf`: **descartado como defeito.** Numa retomada entre ajustes e pdf, o processo novo começa com `$pularPdf = $false` e a
      etapa pdf roda; mas ela mesma pergunta ao `incremental.py pdf_plano`, que devolve `"modo": "nada"` quando nenhum DWG mudou
      desde a última publicação registrada (reproduzido com o `incremental.py` real: publicação registrada → "nada"; um DWG mudado →
      "parcial"), e a etapa sai com "pdf: nenhuma prancha mudou desde o último PDF - pulado". Mesmo resultado; custa só o cálculo dos
      hashes. Proposta (opcional): nenhuma; se quiser tirar a variável, a etapa pdf já cobre o caso.
    - `refine` com `corrigir` antes de `qualidade`: **confirmado, mas é o desenho do modo** (corrigir o que a última revisão
      apontou, publicar e revisar de novo). O `CorrigirRevisao` (`base/Revisao/PAG_RevCorrigir.cs`) reencontra cada problema no DWG
      atual pelo texto e pela posição (± 1 mm ou a caixa da revisão): o que sumiu fica "não achado"; o rótulo que já não está na
      cota fica "já está livre". Ressalva (só leitura; A-REVISAO não tem teste offline): nos "números colados" e no "número em cima
      de texto" ele não confere se o problema ainda existe; se o usuário já os separou e eles ainda tocam a caixa antiga, o número
      anda de novo até a distância-alvo (1,6 mm entre números), sem criar sobreposição. Propostas: (a) no `CorrigirRevisao`, pular
      os colados com vão ≥ 1,6 mm e o número que já não cruza o texto ("já resolvido"); (b) ou, no `refine`, rodar `qualidade` antes
      de `corrigir` (a revisão geométrica lê os DWG atuais; custa uma revisão a mais) — muda a ordem, exige ensaio no AS.
    - `excel` do `refine` com o `tabelas.json` antigo: **confirmado.** O `refine` não tem a etapa `tabelas`, então a planilha leva
      as tabelas da última gravação do `tabelas.json` e o inventário do `props` relido pela etapa `dados`. No caso normal é o certo:
      as pranchas do `refine` têm as tabelas desenhadas na última etapa `tabelas`, e a planilha as repete. Mas o `tabelas.json`
      também é gravado, sem desenhar, pela etapa `elevacoes` (`montar_tabelas.py` antes das folhas de montagem): depois de um job
      `tags` (dados, montagem, elevacoes, pdf, qualidade), ou de um job que falhou entre `elevacoes` e `tabelas`, com o modelo
      mudado, a planilha do `refine` pode trazer tabelas que não estão desenhadas. Proposta: a etapa `tabelas` guardar uma cópia
      do que desenhou (ex.: `tabelas_desenhadas.json`) e o `excel`/`conferir` lerem essa cópia; ou o `refine` incluir `tabelas`
      (muda o que o `refine` redesenha: exige decisão e ensaio).
- **`entrega_rmv1.py` (≈122) procura `revisao_manual.txt`**, mas o fluxo grava `.json`. É código morto, sem risco: a emissão E já é barrada pela revisão nativa (≈245).
  - **Resolvido em 28/10/2026:** o ramo saiu, com um comentário no lugar. Nenhum código grava o `.txt` (busca em Plugins e Testes),
    então o comportamento não muda. O caso `test_pending_issues_come_from_fixation_log_not_from_manual_review_json` do
    `test-platform-delivery.py` passa antes e depois: as pendências vêm só do `tabelas_fixacoes_log.txt`.
- **O ambiente muda entre as rotas:**
  - `PAG_CORPO=0` só existe no job;
  - `mudancas` depende de `~/.claude/skills`;
  - `dependencias.json` não lista pymupdf/Pillow, que mesmo assim estão no runtime.
    - **Investigado em 28/10/2026, não alterado:** a lista `pythonPackages` do `dependencias.json` não é lida por nenhum código. O
      `verificar-dependencias` (`scripts/emissao_rmv1.py`, `dependencies()`) confere uma lista fixa (pypdf, openpyxl, reportlab) e
      passa com o runtime atual. O `Preparar_Runtime_RMV1.py` tem a sua própria lista, que já inclui PIL e pymupdf e os importa ao
      montar o runtime. Acrescentar os dois ao JSON não mudaria nenhuma verificação; para conferi-los, seria preciso mudar o
      `emissao_rmv1.py` (decisão do usuário).

### Encontrados pelos testes novos de 28/10 (não corrigidos)
- **`montar_tabelas.py`, conjunto que está no `quadros_as.json` mas cujo DWG de conjunto não está em Details** (quadro velho ou renomeado):
  - sai "-" com o aviso enganoso "nenhum detalhe nativo registra a marca";
  - não consulta `detalhes_nativos.json` mesmo quando o AS registrou a marca em `marcas_conjunto`.
  - Reproduzido em cópia; gravidade baixa.
  - **Corrigido em 28/10/2026 (reproduzido antes no teste):**
    - o conjunto de um quadro sem DWG em Details passa a usar as folhas onde o AS o registrou em `marcas_conjunto`, como nas peças
      sozinhas. A marca de peça da principal não conta para conjunto de quadro;
    - sem registro, o aviso diz o que aconteceu: o quadro "Sheet NNN" do `quadros_as.json` não tem DWG de conjunto em Details, e
      nenhum detalhe nativo registra o conjunto em `marcas_conjunto` (ou não há `detalhes_nativos.json`);
    - teste: `test-tabelas-folha-sozinha.py`, casos g1 a g3 (57 → 66 verificações).
- **`montar_tabelas.py` ignora `existe`/`atualizado`** dos documentos nativos: um detalhe desatualizado ainda define a FOLHA. Observação, não confirmado como problema.
- **`scripts/corrigir_smlx_chapas.py`:**
  - compara o eixo do plano com `[0,0,±1]` por igualdade exata (ruído numérico → chapa ignorada sem aviso);
  - se a conferência final falhar, o arquivo de saída fica no disco.
  - Não reproduzido.
  - **Corrigido em 28/10/2026 (os dois reproduzidos antes no teste):**
    - eixo vertical com tolerância de 1e-5 por componente (`TOL_EIXO`): cobre o arredondamento das 6 casas das direções e desloca
      o eixo só 0,1 mm a 10 m;
    - toda chapa anel/cone que fica fora da conferência gera aviso com o motivo (origem, eixo ou diâmetro): chave `avisos` do
      JSON, linhas `AVISO:` no stderr e, na recusa por falta de eixo vertical, a própria mensagem;
    - a cópia é gravada num temporário ao lado do destino e só recebe o nome final depois da conferência. Se a conferência
      falhar, o temporário é apagado e nada fica no disco;
    - teste: `test-smlx-chapas.py`, seção 7 (50 → 62 verificações; os casos reais v3/v4 seguem idênticos);
    - o diálogo do `RMV1_PREPARAR_SMLX` ainda mostra só as contagens: exibir os avisos lá exige mudar o C#.
      **Corrigido em 28/10/2026 (C#; vale ao reinstalar, não ensaiado no AS):** o texto sai de `RMV1.PrepararSmlx.Mensagens`
      (`src/Host/RMV1_PrepararSmlx.cs`, pura): o diálogo mostra as contagens e, com aviso, "ATENÇÃO: N chapa(s) anel/cone do plano
      ficaram fora da conferência dos arcos ..." e os avisos (até 10; "e mais K" depois); o histórico de comandos recebe a lista
      completa ("AVISO: ..."). Sem a chave `avisos` no JSON (script antigo), valem as linhas "AVISO: " do stderr. Sem aviso, o diálogo
      é o de antes. Teste novo: `test-smlx-mensagem.ps1` (10 verificações, com a saída real do script sobre o SMLX sintético do
      `test-smlx-chapas.py`; antes da mudança, falhava: a função não existia).

### Encontrados ao escrever os contratos (28/10; não corrigidos)
- **Defeito latente na entrega:**
  - `F/incremental.py` (≈56) devolve `None` quando não consegue ler o DWG, e `pdf_registrar` (≈147) grava esse nulo em `estado_desenho.pdf.sha`;
  - `entrega_rmv1.py` (≈110) faz `.upper()` nele, e o `AttributeError` não está entre os erros tratados (≈267);
  - resultado: a entrega sai com erro bruto e código 1, em vez de "Entrega pendente" e código 2.
  - O schema `estado_desenho` recusa hash nulo.
  - **Corrigido em 28/10/2026, nas duas pontas (reproduzido antes no teste):**
    - `pdf_registrar` deixa fora do `pdf.sha` o DWG que não pôde ser lido; a próxima publicação refaz essa folha;
    - a entrega (`publish_state` + conferência) trata como pendência o hash ausente ou nulo, e também o mapa ou o estado do PDF
      ausente ou nulo: "Entrega pendente: PDF publicado sem o hash registrado da prancha X (...); publique o PDF de novo.",
      código 2;
    - teste: `test-platform-delivery.py`, 3 casos novos (DWG ilegível na publicação, hash nulo/ausente/mapa nulo, linha de comando).
- **Leitores com padrões diferentes:** `F/previa_folha.py` indexa direto `cota.rot`/`cota.fator`, `circulo.r` e `chamada.alt`, e quebra com rodapé de 1 texto; o C# tem padrões e exige 2 textos no rodapé. Os schemas seguem o leitor mais exigente.
  - **Corrigido em 28/10/2026 (reproduzido antes no teste):**
    - a prévia usa os mesmos padrões do C# (`num()` = `Desenhista.Num`): cota.rot 0, cota.fator 1, circulo.r 0, chamada.alt 2,0.
      A cota é horizontal com |rot| < 1, como no C#; círculo sem raio positivo não é desenhado;
    - rodapé como o C# (`Desenho.Tabelas.cs` `Tabela`): só com lista de 2 textos ou mais. Com 1 texto, ou fora de lista, a
      prévia não o desenha e avisa. Com valor que não é texto, o C# recusa as tabelas da prancha; a prévia avisa e não as desenha,
      sem quebrar;
    - contrato: o `ops_spec` tirou rot/fator (cota), r (círculo) e alt (chamada) do `required`, porque nenhum leitor os usa
      sem padrão. O `test-contratos.py` inverteu 2 casos e ganhou 4 (634 → 642);
    - teste novo: `test-previa-folha.py` (25 verificações), que lê os padrões na fonte C# pelo nome do método;
    - diferenças que ficam: a prévia ainda exige x/y de texto, titulo e nivel, e txt de titulo, tag e chamada; o C# lê com padrão.

### Observado na bateria de 28/10 (não confirmado)
- **`test-platform-delivery.py` falhou uma vez** em `test_promotion_confirms_final_when_rename_result_is_uncertain` ("settle() must detect the completed rename", 2 renomeações em vez de 1).
  - Aconteceu enquanto o OneDrive sincronizava dezenas de arquivos recém-movidos; 3 repetições logo depois passaram.
  - Possível fragilidade de `entrega_rmv1.py` (confirmação da renomeação da pasta de entrega) sob carga do sistema de arquivos.
  - Investigar se voltar a aparecer.

### Pendente de antes
- Cota `30 x R=20` (DP-01) sem posição livre (`base/Revisao/PAG_RevCorrigir.cs` procura até 6 mm).

## E-MORTOS — sem referência no fluxo (grep 28/10; candidatos a arquivar na fase 2)
- **Q**: `medir_cotas_titulos.py`.
- **Lista_PAGold**: `Gerar_Lista_Materiais.ps1/.cmd`.
- **TP**:
  - `adicionar_abas_excel.ps1`, `lista_documentos.py`, `preview.ps1`;
  - `desenhar_tabelas.ps1`, `desenhar_montagem.ps1` (só fallbacks impossíveis).
- **SC**:
  - `as_abrir`, `as_ajustar_vigas`, `as_ajustes_etapa4`, `as_corrigir_orientacao`, `as_corrigir_quadro`, `as_criar_alcas`, `as_criar_eixos`, `as_dados_projeto`, `as_db_query`;
  - `as_gerar_arranjo_geral`, com os auxiliares `as_arranjar_vistas` e `as_estilo_desenho`;
  - `as_imagens_revisao`, com `as_vista`;
  - `as_importar_smlx`, `as_lisp`, `as_list`, `as_list2`, `as_lote_pospranchas`, `as_numerar`, `as_processo_desenho`, `as_send_async`, `as_soldar_conjuntos`, `as_exportar_secoes`;
  - `compara_as_revit.py`, `list_parse.py`, `nc_corrigir_duplicados.ps1`, `orientacao.py`, `smlx_parse.py`, `smlx_teste.py`;
  - `mcp_call.ps1` (cliente do rvt-mcp, usado à mão pelas sessões; não é do fluxo).
- **Setup manual, fora do fluxo**: `F/Config_*.ps1`. Configuram o banco do AS com o AS fechado (processos 27/103, estilos 135-141) e o fluxo depende deles.
