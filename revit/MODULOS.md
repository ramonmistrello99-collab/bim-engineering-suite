# RVT RM — mapa de módulos

Estado de 28/10/2026, depois da fase 2. Leia só a seção do módulo que vai mexer (`Grep "^## R-<MODULO>"`). O contrato com
o Advance Steel está em `../CONTRATO_REVIT_AS.md`.

**Fase 2:** as fontes do `PAG_RevitTools` estão em `RevitTools/<módulo>/`. As classes grandes viraram `partial` divididas
por assunto (`Nucleo` e `Chapas`); nomes, namespace e assembly não mudaram, e a reflexão continua funcionando.
A divisão foi provada com `Plugins/Ferramentas/comparar_dll.ps1`: mesmo código compilado que a DLL instalada.
Originais em `_historico/antes-fase2-20261028/`.

## DLLs
| DLL | Fontes | Build | Instalação |
|---|---|---|---|
| `PAG_RevitTools.dll` (faixa "RVT RM 1.1", namespace `PAGold.RevitTools`) | `RevitTools/**/*.cs` + `RM_Icones.cs` | `build.ps1` (lê a pasta, ordem ordinal; determinístico) | `Instalar_Plugin_Revit.ps1 [-FonteAssembly]`, Revit fechado |
| `PAG_Detalhamento_2025_v5_0.dll` — **oculta** a pedido do usuário | `PAG_Detalhamento.cs`, `PAG_DetalhamentoAuto.cs`, `PAG_FluxoCore.cs`, `PAG_FluxoProjeto.cs`, `RM_Icones.cs` (na raiz) | `build-detalhamento.ps1` | `Instalar_Detalhamento_Revit.ps1` (não usado pelo `Instalar_RVT_RM.cmd`) |
| Analítico (Revit → Robot) | `Analitico/src/PAG_Analitico.cs` + `RM_Icones.cs` | `Analitico/build-analitico.ps1` | `Analitico/Instalar_Analitico_Revit.ps1` |

`RM_Icones.cs` fica na raiz porque entra em 4 DLLs (as 3 acima e a do AS). `Familias/PAG_Familia_Painel_construtor.cs` não
é compilado: é código enviado pelo MCP para gerar `PAG_Guarda-corpo_Painel.rfa`.

## R-HOST — faixa, eventos e infraestrutura
- **Arquivos:** `RevitTools/Host/RevitTools.App.cs` (`App`, `RmFaixa`, `CmdAjuda`); `RevitTools/Comum/RevitTools.Nucleo.cs` (parte comum do `Nucleo`: `PE`, `Raiz`, `PastaPlanos`, `SemAvisos`, `Solidos`, `PontosFace`; `PagSemAvisos`, `Ui`, `OpcoesCarga`); `RevitTools/Comum/RM_Mensagens.cs` (`Mensagens`, sem API do Revit: textos e decisões que o usuário lê, testados offline).
- **Lote 2 do ensaio de interface (29/10/2026; teste `Testes/Plugins/RVT_RM/test-lote2-ensaio.ps1`, 75 verificações):**
  - **todo comando** (os 14 `IExternalCommand`) roda o corpo em `Ui.Executa(comando, comoSeguir, corpo)`: exceção que escapava
    ("Falha de comando para comando externo") vira janela "\"<comando>\" não terminou. O Revit desfez o que este comando tinha
    alterado: o projeto ficou como estava." + o que fazer + o motivo, e `Result.Cancelled` (o Revit desfaz o comando). Esc continua
    calado. A escolha na tela (`PickObject` em Furos em série, `PickObjects` em Corrimão de escada) trata as outras falhas com
    `Mensagens.FalhaEscolha` ("Não consegui pedir que você clique ... Nada foi alterado."). Projeto sem nível: `Mensagens.SEM_NIVEL`;
  - **nenhum comando devolve `Result.Failed` nem preenche `msg`** depois da própria janela (o Revit mostrava a mensagem de novo);
  - **títulos:** o Revit põe o `<Name>` do manifesto na frente do título de toda TaskDialog. O `<Name>` agora é "RVT RM 1.1"
    (`Instalar_Plugin_Revit.ps1`; antes "BIM Engineering Suite - Guarda-corpo", que dava "BIM Engineering Suite - Guarda-corpo - RVT RM 1.1 - Atualizar
    chapas") e o código dá só o comando (`Mensagens.Titulo`, `const string T` em cada comando; `Ui.Relatorio(comando, ...)`,
    `Ui.Aviso(comando, texto)`). A janela WinForms dos furos em série, que o Revit não toca, leva o nome inteiro. **Só vale depois de
    reinstalar** (o manifesto é regravado pelo instalador);
  - **avisos do Revit:** `Nucleo.SemAvisos(t)` devolve o `PagSemAvisos`, que tira o aviso da tela mas guarda texto + ids
    (`Mensagens.AvisoRevit`); o comando passa `av.Avisos` ao `Ui.Relatorio`, que mostra "Avisos do Revit neste comando (N): ..." no
    fim (iguais agrupados, sempre visíveis mesmo com mais de 40 linhas). Antes eles sumiam;
  - **painel Detalhamento oculto:** `RmFaixa.Organiza` esconde (`IsVisible = false`) os painéis de `Mensagens.PaineisOcultos`
    ("Detalhamento") da aba, mesmo com o `PAG_Detalhamento.addin` antigo instalado. Para mostrar de novo, tire o nome da lista.
- **Eventos:**
  - `ApplicationInitialized` → `RmFaixa.Organiza` (Autodesk.Windows, API não suportada);
  - `UpdaterRegistry` → `ChapasUpdater`;
  - `SelectionChanged`/`Idling` → `ChapasSelecao`;
  - `DocumentOpened`/`Idling` → `ChapasAtualizaFamilias`;
  - `Idling` → `DiagnosticoRevit`.
- **Dados:** `PAG_Revit.raiz.txt` (instalado ao lado da DLL; aponta para `Plugins/RVT_RM`).
- **Cuidado:** `App` conhece chapas e diagnóstico; `OnShutdown` só remove o `Idling` do diagnóstico. Sem teste.

## R-GUARDA — guarda-corpo PRJ0001 (painel) e corrimão de escada PRJ0001
- **Arquivo:** `RevitTools/GuardaCorpo/RevitTools.GuardaCorpo.cs` — parte `Nucleo` (Ajusta, GeraEscada, RecuaPaineis, AtualizaEscadas, constantes dos balaústres), filtros de seleção e comandos `CmdCarregarFamilia`, `CmdAjustarVigas`, `CmdCorrimaoEscada`, `CmdAtualizarEscadas`.
- **Dados:**
  - parâmetros da família `PAG_Guarda-corpo_Painel` (`PAG_Painel_Marca`, `PAG_Viga_FaceAlma`, `PAG_CH01_Topo`, ...);
  - corrimão = DirectShape `PAGCE:<UniqueId da longarina>`, com o modo gravado como texto em Comentários.
- **No `../Comum` desde 28/10/2026** (os mesmos do AS; ver `Comum/LEIA-ME.md`):
  - as 34 constantes (`PadraoGuardaCorpo` e `CorrimaoEscada`); as `const` do `Nucleo` (inclusive `FOLGA_PAINEL`/`PONTA_PAINEL`)
    só apontam para elas;
  - as estações dos balaústres da escada: `CorrimaoEscada.Balaustres`, a MESMA chamada no `GeraEscada` e no `Exporta` (eram duas
    cópias);
  - a largura da CH01: `PadraoGuardaCorpo.LarguraCh01`.
  - Resultado provado igual ao de antes (bit a bit; o texto do plano também).
- **Testes:**
  - só scripts MCP antigos com Revit (`Automação/Revit/Codigos_executados/2026-10-15_*.cs`);
  - offline, as regras acima: `test-regras-duplicadas.ps1` (R0, R5).
- **Cuidado:**
  - mudar um valor no Comum muda o AS também (rodar as duas baterias e reinstalar os dois);
  - os balaústres dos PAINÉIS são fórmulas da família `.rfa` (`PAG_Familia_Painel_construtor.cs`), fora do Comum.

## R-EXPORT — plano JSON para o AS
- **Arquivos:** `RevitTools/Integracao/RevitTools.Exportacao.cs` (parte `Nucleo`: `Exporta`, N2/Pt/Js/Mm/Num; `CmdExportarPlano`, ReadOnly) e `RevitTools/Integracao/RM_Exportacao.cs` (`Texto`, `LeFuros`, `ConteudoVazio`, `Origem`, `GravaPlano`). Os blocos `Chapas.Json` (R-CHAPAS) e `Marinheiro.Json` também entram no plano.
- **Dados:** `<título>_plano.json`. Desde 29/10/2026 (ensaio, item 3) o diálogo abre na **pasta do `.rvt`** (projeto nunca salvo
  ou no servidor/nuvem: Documentos), com `Mensagens.NomePlano(doc.Title)`; antes abria em `Plugins/RVT_RM/planos` (pasta do código
  do plugin). Formato e leitores: `../CONTRATO_REVIT_AS.md`.
- **Resumo da exportação (29/10/2026, ensaio, item 8):** `Mensagens.ResumoExportacao`. Com painéis selecionados, "Exportados só os N
  painéis SELECIONADOS (de M no projeto). Corrimãos, chapas e escadas marinheiro vão todos."; corrimãos de escada e escadas marinheiro
  contados separados (sobrecarga de `Exporta` com `out nCorr, out nMar`; antes saíam juntos como "escada(s)"). Plano não gravado ou
  erro: a janela do plugin e `Result.Cancelled` (antes `Failed` + `msg`, e o Revit repetia a mensagem).
- **Desde 28/10/2026 (decisões do usuário):** `ref` e `raio` são obrigatórios no plano (o AS recusa a chapa sem eles; o Python
  reprova a marca). `Chapas.Json` grava `ref` em toda chapa (PAG_Ref vazio = "externo", o valor do tipo da família) e `raio` na
  curva de gomos (sem PAG_Raio a `Geometria` falha e a chapa nem é exportada). Os furos da série expandida (trecho de 2e centrado
  na fibra média) são revalidados no AS com a mesma regra (ponte e folga ≥ espessura) antes de cortar.
- **Desde 28/10/2026 (segunda leva do Comum):**
  - `escadas[].balaustres` sai de `CorrimaoEscada.Balaustres` (o mesmo do `GeraEscada` e do AS), arredondado a 2 casas aqui;
  - o bloco `marinheiros` (`Marinheiro.Json`) só é gravado se passar a conferência NR-12, que agora é a mesma do AS
    (`RegraMarinheiro.Confere`). Para o Revit não muda o veredito; só o texto do modelo desconhecido, que ganhou a palavra
    "desconhecido" (`PAG_Modelo "x" desconhecido - use direta / lateral / descanso`).
- **Direções `ex`/`ez` das chapas com 6 casas (decisão do usuário, 28/10/2026):** `Chapas.Json` grava os eixos com
  `Exportacao.Direcao` (`RM_Exportacao.cs`, sem API, testável); a origem `o` e os pontos dos furos continuam com 3 casas (`N`/`V`).
  Texto aprovado: "O Revit grava as direções das peças giradas com 3 casas. Uma série de furos exatamente no limite pode ser
  recusada no AS por centésimos de mm." Erro de direção: até 0,0007 rad com 3 casas, até 7e-7 rad com 6.
- **`PAG_Ref` conferido na exportação (decisão do usuário, 28/10/2026):** "O Revit confere o PAG_Ref (medio / interno / externo) na
  exportação e deixa a chapa de fora com mensagem. Você corrige no Revit antes de ir ao AS."
  - `Exportacao.ConfereRef(tipo, pagRef)` (`RM_Exportacao.cs`, sem API, testável): passa o PAG_Ref para minúsculas, como o plano
    grava ("Externo" sai "externo"), e aceita só o que o `LinhaMedia.RefConhecida` do Comum aceita ("medio", "externo", "interno"; a
    mesma lista com que o AS e o Python recusam). Anel plano e disco não conferem (a referência não se aplica);
  - o `Chapas.Json` chama a conferência antes de gravar `ref` e, com outro texto ("médio", "ext"...), põe na lista de erros
    `chapa CH-12: PAG_Ref "médio" desconhecido. Use medio, interno ou externo (sem acento nem abreviação): o AS recusaria esta chapa.`
    e deixa a chapa de fora. Como todo erro da exportação, o plano **não é gravado** e o relatório "Plano NÃO gravado" mostra a lista;
  - não mudou: o padrão do PAG_Ref vazio ("externo", do `Txt`) e o desenho (lá o texto desconhecido continua valendo "medio" no
    `LinhaMedia.Medio`: a chapa com "médio" é desenhada como antes, só não é exportada).
- **Testes:** `Testes/Plugins/RVT_RM/test-exportacao.ps1` (43, offline; compila `RM_Exportacao.cs` com o `Plugins/Comum`; lê `RevitTools/**` para conferir a ordem "conteúdo vazio antes de gravar", que `ex`/`ez` saem com `Exportacao.Direcao` e, desde 28/10/2026, que o `Chapas.Json` confere o `PAG_Ref` antes de gravar `ref`); o `test-regras-duplicadas.ps1` (R6) executa a declaração do `Chapas.Json` (`tipo`, `rf`, `erroRef`, extraída pelo nome) contra o que o AS e o Python aceitam.
- **Cuidado:**
  - o JSON é montado por concatenação em 3 arquivos, sem versão;
  - a sobrecarga de `Exporta` com 6 parâmetros não tem chamadores.

## R-CHAPAS — famílias PAG_Chapa_* e DirectShape (`RevitTools/Chapas/`, partial `Chapas`)
- **Arquivos:**
  - `Chapas.Base.cs` — constantes (`VERSAO = 7`, `PREFIXO`, `PE`...), `ChapaDaSelecao`, `Todas`, `Formas`, `Eixos` (o `Medio` saiu
    em 28/10/2026: Ø/lado médio = `LinhaMedia.Medio` do `../Comum`, o mesmo do AS);
  - `Chapas.Corpos.cs` — sólidos: Peca/Pecas, Curvas, Lacos, Liso, Plano, Pontas, `TuboFurado`;
  - `Chapas.Geometria.cs` — Faixa, `Geometria` (Ø médio, `Lr` e poligonal do perfil pelo Comum: `LinhaMedia.Medio`/`PontosPerfil`);
  - `Chapas.Forma.cs` — `Atualiza`, `LimpaOrfas`. Desde 29/10/2026 (ensaio, item 7) a linha do resultado é
    `Mensagens.ResultadoChapa`: "ok (N de N parte(s) em sólido)"; com parte que não sai em sólido (fica só em superfície, faces sem
    volume), "AVISO: só 1 de 2 parte(s) saiu(ram) em sólido; 1 ficou(aram) só em superfície (faces), sem volume. ...". Antes
    "ok (1/2 lisas)". O "Atualizar chapas" conta os AVISOS no resumo (`Mensagens.ResumoChapas`) e os põe no topo da lista;
  - `Chapas.Plano.cs` — bloco `chapas` do plano (`Json`, `JsOblongo`...); desde 28/10/2026 o `Json` confere o `PAG_Ref` com
    `Exportacao.ConfereRef` (R-EXPORT) e deixa de fora, com mensagem, a chapa com texto fora de medio/interno/externo;
  - `Chapas.Familias.cs` — `Formas_`, `CriaFamilia`, `OpcoesCargaChapas`, `ChapasAtualizaFamilias`;
  - `Chapas.Eventos.cs` — `ChapasSelecao`, `ChapasUpdater`;
  - `Chapas.Comandos.cs` — `CmdChapasFamilia/Exemplos/Atualizar`.
- **Dados:**
  - parâmetros por forma em `Formas_`;
  - de tipo: `PAG_Chapa_Tipo`, `PAG_Versao`;
  - de instância: `PAG_Item, PAG_Material, PAG_Ref, PAG_Espessura, PAG_Furos, PAG_FurosSerie`;
  - DirectShape `ApplicationId "PAG_Chapas"`, etiqueta `PAGCH:<UniqueId>`;
  - log `%TEMP%\PAG_ChapasSelecao.log`.
- **Famílias:** criadas/recarregadas em `Plugins/RVT_RM/Familias/Chapas/PAG_Chapa_<forma>.rfa` (+ `.rfa.versao`) a partir de `C:\ProgramData\Autodesk\RVT 2025\Family Templates\Portuguese\Modelo genérico métrico.rft` — **o plugin instalado grava na pasta de fontes**.
- **Testes:** só com Revit (`Testes/Plugins/Diagnostico_Desempenho_RM_20261025/Teste_Revit_*.cs`, reflexão em `Chapas.Atualiza/Todas`).
- **Cuidado:**
  - `ChapasUpdater` e `ChapasSelecao` também atendem o marinheiro;
  - `[ThreadStatic] Pecas` é um canal escondido entre `Geometria` e `Atualiza`;
  - **subir `VERSAO` recarrega as famílias e refaz as chapas ao abrir qualquer projeto**;
  - os nomes dos arquivos mantêm a ordem dos campos estáticos (Base < Corpos < Familias): não renomeie sem conferir com o comparador.

## R-FUROS — furos de tubo (PAG_Furos) e furos em série (PAG_FurosSerie) (`RevitTools/Furos/`)
- **Arquivos:**
  - `RM_FurosSerie.cs` (sem API do Revit: esquema `PAGFS1`, `Expande`, `Anel/Perfil`, `MAX_FUROS = 720`). Desde 28/10/2026:
    passo e posições pelo `../Comum` (`SerieFuros`), a poligonal média é `LinhaMedia.PontosPerfil` (o `PerfilPontos` saiu) e vale
    a **regra de aceite do AS** (`RegraFuros`): ponte entre furos ≥ espessura, folga ≥ espessura até a borda (pontas e bordas
    livres do perfil, alto/baixo e pontas da virola), a emenda e a dobra, no desenvolvimento da fibra média; entre séries
    diferentes também (pelo desenvolvimento; no perfil, no mesmo lado). Antes só não podiam se sobrepor nem cruzar emenda/borda.
    Ex.: virola Ø1000, e = 6,35, furo Ø22 na volta: 141 → 89 furos. Desde 28/10/2026 (decisão do usuário: "A regra mais exigente
    nos dois, como no marinheiro. O limite de quantidade continua de cada plugin (Revit 720, AS 2000).") as recusas que eram só daqui
    — furo maior que o raio, virola pequena, volta com 1 furo — estão no Comum (`RegraFuros.FuroMaiorQueORaio`/`VirolaPequena`/
    `VoltaComUmFuro`, as mesmas contas e mensagens) e valem também no AS; aqui o `Anel` as chama no mesmo lugar e nada muda. Fica
    só o limite 720 (`MAX_FUROS`);
  - `PAG_FurosSerieRevit.cs` (`CmdChapasFurosSerie`, `PreviaFurosSerie`, `JanelaFurosSerie`, WinForms). Desde 29/10/2026 (ensaio,
    itens 1 e 5): sem seleção, falha na escolha da chapa vira aviso com o que fazer; "Concluir e aplicar" sem mudança mostra
    `Mensagens.FUROS_SERIE_SEM_MUDANCA` ("Nada mudou: a série já estava assim. Nada foi gravado na chapa.") em vez de fechar calado;
  - `Chapas.Furos.cs` (parte `Chapas`: Furo, Furos, GeoSerie, TextoFuro(s), SomaFuros, CilindroFuro; `CmdChapasFuro`).
- **Testes (offline):** `Testes/Plugins/AS_RM/tests/test-furos-contrato.ps1` (contrato com o AS; T42..T52 = a regra nova e a
  revalidação no AS; T53/T54 = eixos do plano com 6 casas; T55/T56 = a revalidação recusa a virola pequena e o furo maior que o
  raio, com as mensagens daqui). Desde 28/10/2026 o comando de furos do AS também mede na fibra média,
  com o furo exato: o N máximo é o mesmo nos dois (ex.: Ø500 e4,75 furo Ø14: 66); `revisao-1.1/familias-furos/tests/Compilar_Janela.ps1` (abre janela com opacidade 0; compila
  `RM_FurosSerie.cs` + o Comum + o recorte a partir de `sealed class PreviaFurosSerie`).
- **Cuidado:** o texto de `PAG_Furos` é escrito em `Chapas.TextoFuro` e lido em `Exportacao.LeFuros`; o AS reconhece o furo
  da série pelo trecho P0–P1 de 2 x espessura centrado na fibra média: mudar isso desliga a revalidação no AS (T48).

## R-MARINHEIRO — escada marinheiro PRJ0001 / NR-12
- **Arquivos (`RevitTools/Marinheiro/`, partial `Marinheiro`):** `Marinheiro.Base.cs` (constantes, `Pars`, helpers) · `Marinheiro.Regras.cs` (NR-12: `E`, `Lances`, `Le`, `Confere`, `Parametro`; as regras no `../Comum`) · `Marinheiro.Forma.cs` (sólidos, `Atualiza`, `LimpaOrfas`; estáticos `O_/X_/Y_/Z_`) · `Marinheiro.Plano.cs` (`Json`) · `Marinheiro.Familia.cs` (`CriaFamilia`) · `Marinheiro.Comandos.cs` (`CmdMarinheiroFamilia/Exemplos/Atualizar`).
- **Dados:** 21 parâmetros de instância; DirectShape `PAGEM:<UniqueId>`; `VERSAO = 4`; família `Familias/Escadas/PAG_Escada_Marinheiro.rfa`.
- **Alçapão (06/11/2026)**: o `Desenha` desenha a MESMA geometria do `Pecas.Alcapao` do AS (folha 15 mm abaixo do 1º aro, aro, barra de
  apoio, barras a 160, diagonal, 2 gonzos 3/4" no montante "dir", escora tubo 1", chapas do cadeado no outro montante), com as
  constantes copiadas do AS (sem parâmetro de lado no Revit: sempre "dir", o padrão `alc_gonzo` do AS). Antes era uma placa fina no 1º aro.
  `test-regras-duplicadas`: degrau = cilindro HORIZONTAL de raio RD (a escora é inclinada) e o aro abaixo do 1º aro é o do alçapão.
- **Regras no `../Comum` desde 28/10/2026** (as mesmas do AS; ver `Comum/LEIA-ME.md`):
  - `E.TemGaiola`, `Lances` e `Confere` chamam `RegraMarinheiro`. O `Confere` usa `Parametro(chave)`, para as mensagens com os
    nomes `PAG_*`;
  - o `Desenha` (função local do `Atualiza`) tira das contas comuns o 1º degrau, os aros, as verticais e os níveis das fixações
    (`FormaMarinheiro`, `GaiolaMarinheiro`);
  - `RT/TBC/HBC/RPESC` são apelidos das constantes do Comum; desde 28/10/2026 (decisão do usuário) `RD` também: é
    `FormaMarinheiro.RD` = 16,7 (tubo 1" Ø33,4 / 2, o do AS; antes 16,705 aqui). O degrau desenhado muda 0,005 mm; as formas já
    desenhadas só mudam quando o DirectShape for refeito (não subiu `VERSAO`).
  - Resultado provado igual ao de antes, exceto o fim dos aros: 1 ulp (≤ 3e-14°) em 1,7% das geometrias. A conta ficou a do
    AS, `(a1 − trim) + 360`; o Revit fazia `(a1 + 360) − trim`.
  - **Conferência (decisão do usuário, 28/10/2026): a união das duas.** Para o Revit nada muda no veredito:
    - o Ø do degrau (só o AS tem o valor) não se aplica aqui;
    - o afastamento continua 171,1;
    - só o texto do modelo desconhecido ganhou "desconhecido".
  - **`PAG_Lance_Max`/`PAG_Fixacao_Espacamento` ≤ 0 = "sem valor" (decisão do usuário, 28/10/2026):** o `Confere` passa `fesp`
    (`FixacaoEspacamento`) e o `Parametro` dá os nomes ("... PAG_Lance_Max sem valor", só no modelo "descanso"; "...
    PAG_Fixacao_Espacamento sem valor"). Escada "sem valor" não é desenhada nem exportada. Antes, `PAG_Lance_Max` = 0 no descanso
    passava e saía 1 lance com a altura toda (.NET 8).
  - **`PAG_Fixacao_Espacamento` ≤ 0 recusado; vazio continua 2000 (decisão do usuário, 28/10/2026):** "Igual ao AS: valor ≤ 0 é
    'sem valor' e a escada não é gerada. Parâmetro vazio ou ausente (famílias antigas) continua com o padrão 2000." O `Le` usa
    `SeVazio` (`Marinheiro.Base.cs`: só NaN, isto é, parâmetro ausente ou sem valor, vira 2000) em vez do `Pad` (que trocava também
    o ≤ 0). O ≤ 0 chega ao `Confere` ("escada EM1: PAG_Fixacao_Espacamento sem
    valor"): o `Atualiza` apaga a forma antiga e não desenha — a mensagem aparece no relatório de "Atualizar escadas marinheiro";
    pelo updater (mudança de parâmetro) a forma some sem mensagem, como já acontecia com os outros "sem valor" —, e o
    `Marinheiro.Json` põe a mensagem nos erros (a escada não é exportada e o plano não é gravado). Testado pelo
    `test-regras-duplicadas.ps1` (R4: o `Le` extraído pelo nome, numa instância com os padrões da família, contra o `Le` do AS).
  - **`PAG_Fixacao_Altura` ≤ 0 recusado; vazio ou ausente continua 150 (decisão do usuário, 28/10/2026):** "Igual ao espaçamento: nos
    dois plugins, valor ≤ 0 é 'sem valor' e a escada não é gerada. Vazio ou ausente continua 150." O `Le` usa `SeVazio` também na
    altura (antes o `Pad`, que trocava o ≤ 0 por 150; sem outro uso, o `Pad` saiu) e o `Confere` passa `FixacaoAltura`
    (`EscadaNr12`, chave `fix_alt` nas `OBRIGATORIAS` do Comum); o `Parametro` dá o nome ("escada EM1: PAG_Fixacao_Altura sem
    valor"). Mesmo efeito do espaçamento: não desenha nem exporta. Testado pelo `test-regras-duplicadas.ps1` (R4: `fix_alt` ausente, 0
    e −1 nos dois `Le`, o vazio no Revit, o veredito e o limite).
- **Fixação: início, espessura, largura da base e vigas (29/10/2026, pedido do usuário):** a família (`Marinheiro.VERSAO` 5) ganhou
  `PAG_Fixacao_Inicio` (300; centro da 1ª chapa acima do piso de partida), `PAG_Fixacao_Espessura` (9,525) e `PAG_Fixacao_Largura`
  (100; a chapa de base, a da frente, que recebe o parafuso) e `PAG_Fixacao_Vigas` (texto, alturas em mm separadas por `;`). Família
  antiga/campo vazio = os padrões de sempre; `<= 0` = "sem valor" (regra comum); 1ª fixação fora de alt/2 .. h − alt/2 = recusada.
  Botão **Fixar na viga** (painel Escadas, `CmdMarinheiroFixarViga`, `Marinheiro.Comandos.cs`): escolhe a escada e as vigas
  estruturais; grava o MEIO da altura de cada viga (`bb.Min.Z`/`Max.Z` da caixa) menos o Z do piso de partida; ignora, com o motivo,
  a viga a mais de 1500 mm da escada em planta ou fora da altura (`Mensagens.VigaIgnorada`). Decisão do usuário: vigas **somam**
  às fixações do espaçamento (`FormaMarinheiro.NiveisFixacoes(..., vigas)`: um nível normal a menos de alt + 50 da viga sai, vigas a
  menos de alt uma da outra ficam só com a mais baixa, e o vão nunca passa do espaçamento). No "descanso" as vigas valem em cada lance
  (`E.zlance`). O plano exporta `fix_ini`, `fix_esp`, `fix_larg`, `fix_vigas`. Teste: `test-fixacao-vigas.ps1`. Só vale no projeto
  depois de reinstalar com o Revit fechado e clicar em **Escada marinheiro** (recria/recarrega a família v5); a forma de escadas já
  desenhadas só muda quando elas forem atualizadas.
- **Atualizar marinheiros (29/10/2026, ensaio, item 6):** `Mensagens.ResumoMarinheiros`. Sem escada no projeto: "Nenhuma escada
  marinheiro neste projeto. Use 'Escada marinheiro' para carregar a família e coloque a instância." (antes só "0 escada(s)"); com
  escadas: "N escada(s) marinheiro atualizada(s) (selecionadas | todas do projeto)" e quantas com ERRO.
- **Cuidado:**
  - estáticos `O_`, `X_`, `Y_`;
  - as regras são testadas por `test-regras-duplicadas.ps1` (está na bateria do Revit); a família e os sólidos não têm teste offline.

## R-TUBULACAO — tubulação Revit → AutoCAD Plant 3D (`RevitTools/Tubulacao/`, 05/11/2026)
- **Botão:** painel "Tubulação" > "Tubulação p/ Plant 3D" (`CmdTubulacaoPlant`, `const string T = "Tubulação p/ Plant 3D"`).
  SOMENTE LEITURA (sem Transaction): lê tubos, conexões e acessórios de tubo (seleção ou projeto inteiro), grava o `.json` em
  `Plugins\Ferramentas\Plant3D_PAG\saida\<modelo>\rede_revit_<data>.json` e roda o conversor Python escolhido (TaskDialog com um
  link por conversor que existir na pasta: `revit_para_pcf.py` solda de topo PAG-AU150; `revit_para_pcf_roscado.py` roscado PAG-AR,
  da sessão do ar comprimido) → `...\pcf_<data>\<linha>.pcf` + `RELATORIO_CORRECOES.txt`, resumido no relatório. Prefixo das
  linhas pedido numa caixa (lembra o último em `%LOCALAPPDATA%\RVT RM\tubulacao_plant_prefixo.txt`).
- **Arquivos:** `RM_TubulacaoPlant.cs` (`TubulacaoPlant`: pastas, conversores, Python, argumentos, prefixo, resumo do relatório;
  sem API do Revit) e `RevitTools.TubulacaoPlant.cs` (`CmdTubulacaoPlant` + `RedeRevit.Le`, a leitura). Textos em `Mensagens`
  (`TUBULACAO_*`, `TubulacaoLida/Convertida/ConversorFalhou`).
- **Formato do .json** (contrato com `Plant3D_PAG\revit_para_pcf*.py`): 1º registro = origem `{arquivo, titulo, modificado, lido,
  selecao}` (sem `id`; o conversor escreve a ORIGEM no relatório); depois um por elemento `{id, cat, fam, tipo, part, tam, sis,
  marca, coment, desc, dn, od, len, con[{i, p (mm), d, dn, lig}]}` — o mesmo dos scripts de leitura do PRJ0001 e do PRJ0001.
- **Python:** `Plugins\_runtime\rmv1\v015\python\python.exe` se existir, senão o do PATH (os conversores só usam a biblioteca padrão).
- **Dependências:** `RevitTools/Tubulacao` → `RevitTools/Comum` (`Ui`, `Mensagens`, `Nucleo.Raiz`), aceita de propósito em 05/11/2026.
- **Teste:** `Testes/Plugins/RVT_RM/test-tubulacao-plant.ps1` (regras puras + conversão de ponta a ponta com a rede do PRJ0001 =
  `pcf_canonico`, e a mesma rede com conectores/ligações invertidos dá os mesmos PCF). **Ensaiado no Revit em 05/11/2026** (modelo do
  AR comprimido): a rede do botão é idêntica à do script de leitura (555 elementos), mas os conectores vêm em outra ordem (o
  `ConnectorSet` muda de sessão para sessão) — por isso os conversores põem tudo em ordem canônica antes de converter.
- **Fluxo completo Revit → Plant → emissão → pasta do projeto:** `Plugins\Ferramentas\Plant3D_PAG\FLUXO_REVIT_PLANT3D.md`.

## R-FAMILIAS — famílias do projeto a partir da biblioteca (`RevitTools/Familias/`, 11/11/2026)
- **Botão:** painel "Famílias" > "Famílias do projeto" (`CmdFamiliasProjeto`, `const string T = "Famílias do projeto"`).
  Acha o `.md` do projeto no `_INDICE` pelo caminho do modelo (`_INDICE\<área>\<projeto>.md`, mesmo nome do `gera_indice.ps1`),
  lê o bloco `<!-- FAMILIAS -->` e o catálogo `_INDICE\FAMILIAS\catalogo.csv` (gerados pelo `_INDICE\familias.py`).
  1) carrega as registradas que faltam no modelo, de `Documents\Familias REVIT`, com `OpcoesCarga` (nunca substitui);
  2) registra no bloco as famílias da biblioteca que o modelo usa e não estão lá (só grava o `.md`, não o modelo). "Usa" = tem
     instância colocada (qualquer elemento cujo tipo é `FamilySymbol` dela: peça, tag, carimbo); família só carregada, vinda do
     template, não entra (11/11/2026: o 1º uso no CARRINHO BIG BAG registrou 79 famílias do template). Símbolo de corte/nível
     usado só via `ViewFamilyType` não conta como instância.
  Cada passo pergunta antes (`Ui.Pergunta`, padrão Não). Fluxo completo: `_INDICE\FAMILIAS_FLUXO.md`.
- **Arquivos:** `RM_FamiliasProjeto.cs` (`FamiliasProjeto`/`FamiliaBib`: achar Projetos e o `.md`, ler/gravar o bloco no formato do
  `familias.py`, ler o CSV; sem API do Revit) e `RevitTools.Familias.cs` (o comando). Textos ainda no próprio comando (não em `Mensagens`).
- **Dependências:** `RevitTools/Familias` → `RevitTools/Comum` (`Ui`, `Nucleo.Raiz`, `Nucleo.SemAvisos`, `OpcoesCarga`), aceita de propósito.
- **Contrato com o `familias.py`:** linha do bloco `- nome | arquivo relativo à biblioteca | Revit <versão>`; só o 1º campo é lido de volta.
- **Teste:** lógica pura conferida em 11/11/2026 com o modelo do PRJ0001 (acha Projetos e o `.md`, lê 930 nomes do catálogo, grava o bloco
  que o `familias.py` e o `gera_indice` leem e preservam). Sem teste automático na bateria. **Não ensaiado no Revit.**

## R-REVESTIMENTO — chapa Steel da face e revestimento de desgaste (`RevitTools/Revestimento/`, 11/12/2026)
- **Pedido do dono (moega 100):** as paredes eram modelo no local e as placas de revestimento famílias baseadas em face: não espelhavam
  ("Não é possível espelhar o elemento nesta posição") e as sobras não cortavam. Agora tudo nativo do Revit Steel.
- **Botões (painel "Caldeiraria"):**
  - "Chapa Steel da face" (`CmdChapaSteelFace`): clica numa face plana de qualquer elemento -> chapa do Revit Steel com o contorno
    externo da face e a espessura medida até a face paralela oposta, para DENTRO do elemento (o original fica; o usuário apaga);
  - "Revestimento de desgaste" (`CmdRevestimentoDesgaste`): clica na face de uma chapa Steel -> janela (valores em
    `%LOCALAPPDATA%\RVT RM\revestimento.txt`) -> placas Steel do lado de fora da face + parafusos `FinitRectScrewBoltPattern`
    ligando placa e chapa (2x2 nas inteiras de 395, 1 por furo nas outras). Marca RV-395 / RV-195 / RV-R (recortada) / RV-SP (sem
    parafuso); Comentários terminam com a etiqueta `PAGREV:<UniqueId da chapa>:<normal>`: rodar de novo na mesma face pergunta e
    substitui. Material = `Material.Create` com o nome da janela se não existir.
  - "Folhas do revestimento" (`CmdRevestimentoFolhas`, `RevitTools.RevestimentoFolhas.cs`; `Gera(doc, placa[, Carimbo])` sem janelas para ensaio): clica numa placa →
    janela do carimbo (título, nº PA, rev., T.E., descrição; `%LOCALAPPDATA%\RVT RM\revestimento_carimbo.txt`) → 3 folhas A1 no carimbo
    "FOLHA A1 BIM Engineering Suite - TUBULAÇÕES": MONTAGEM (corte paralelo à face 1:15..1:30, só a chapa e o revestimento), CORTE DAS PLACAS (1:5,
    grade de 6 colunas, tabela de peso) e CHAPA <marca> FURAÇÃO E RECORTE (1:15). Padrão de cotas = edição do dono 11/12/2026 (furos em
    corrente borda a borda em cima/direita; contorno: vértices + total embaixo/esquerda). Refazer apaga só as vistas/folhas
    "REVESTIMENTO - … (<id da chapa>)". Chapa base sem Marca recebe "CH-nn". Textos do carimbo com fundo opaco por cima dos rótulos das
    Informações do Projeto (não as altera).
- **Regra das fileiras (dono, 11/12/2026):** 395x395 e 195x395 (placa original PRJ0001, 2 furos a 97,5/200/97,5; antes eram duas
  195x195 empilhadas) x 19,05, folga 5, fileiras desencontradas meia placa, as ímpares começam com a 195x395 em pé (sem caminho
  preferencial), recortadas no contorno recuado da borda; recorte fica só com os furos padrão que sobram (nunca furo extra).
  Parafuso 3/4" escareado, furo Ø22 escareado Ø38 a 90° na placa e Ø22 passante na chapa (`HoleDefinition` com `ChangedByUser=1` e
  `HoleDiameter`; só a tolerância o Steel refaz ao gravar). Aço 400 HB. Furos a 200, margem 30 até a borda.
- **Encontro de revestimentos (`Encontro`, `EncontrosRev`):** face que encontra o revestimento de outra chapa fica a 5 mm (Folga) dele;
  corta-se a face cujo corte não deixa "dente" (onde a outra não chega), senão a de menor área tirada; a vizinha é refeita na hora.
- **Várias chapas nas folhas:** `CmdRevestimentoFolhas.Gera(doc, IList<Element>, Carimbo)`: montagens empacotadas (`RevFolhas.Empacota`,
  da mais alta para a mais baixa), corte de todas as formas do conjunto (marcas renumeradas), chapas base numa escala comum
  (`RevFolhas.EscalaConjunto`: menos folhas, no empate a maior escala).
- **Arquivos:** `RM_Revestimento.cs` (sem API: `Revestimento.Distribui/Recua/Recorta`, `ConfigRev`) e `RevitTools.Revestimento.cs`
  (`SteelApi` por reflexão, `FacePlana`, janela WinForms, os 2 comandos).
- **Lado da chapa:** o Portioning do AS não diz o lado; `SteelApi.Chapa` grava com 0 e confere pelos `UpperPlane/LowerPlane`.
- **Ensaios da API (RollBack) na moega 100:** `Automação\Revit\Codigos_executados\2026-12-11_1020..1120 *`. Chapa poligonal e
  parafuso 3/4" funcionam (aperto 29 = 10 + 19,05). "asynchronous fabrication tasks are queued" = Revit Steel calculando: esperar.
- **Ensaiado 11/12/2026** (DLL `53190F92…`, cópia da moega 100, botão rodado pelo dono): face de chapa Steel, padrões 2x2 e 1x1,
  282 parafusos "ASTM A325 CSK" 10.9 "M" 3/4" (furo e cabeça escareados) = 282 furos ligados, material e marcas.
  Lições da API: `GetFilerObject` só com FabricationTransaction aberta; geometria da chapa Steel só com `Options.View`;
  `WriteToDb` do padrão ANTES de `Connect` (senão não fura). Ainda sem ensaio pela tela: "Chapa Steel da face" (o núcleo foi
  ensaiado no ensaio 05). Numa face inclinada/trapezoidal as 195 da ponta saem recortadas (o início da fileira é o mínimo do contorno).
- **Teste:** `Testes/Plugins/RVT_RM/test-revestimento.ps1` (na bateria; retângulo e face real da moega: dentro, sem sobreposição,
  desencontro, furos com margem, cobertura > 93%).
- **Dependências aceitas de propósito (11/12/2026):** `RevitTools/Revestimento` -> `RevitTools/Comum` (`Ui`, `Mensagens`, `Nucleo`)
  e `RevitTools/Host` -> `RevitTools/Revestimento` por texto (os 2 botões). Mesmo ciclo do Host já existente (como Tubulacao e Familias).

## R-DIAG — diagnóstico (`RevitTools/Diagnostico/`)
- `RM_DiagnosticoCore.cs` (sem API) + `RM_DiagnosticoRevit.cs` (aviso no `Idling`, log em `%LOCALAPPDATA%\RVT RM\Logs`).
- Teste: `Testes/Plugins/RVT_RM/test-diagnostico.ps1` (13).

## R-DETALHAMENTO (DLL separada, oculta) e R-ANALITICO
- Detalhamento: teste `Testes/Plugins/RVT_RM/test-fluxo.ps1` (18, cobre `PAG_FluxoCore.cs`). `PAG_FluxoProjeto.cs` grava `advance-steel-preparacao.json` sem leitor conhecido no AS.
  - **Fora do build do RevitTools:** fontes na raiz de `RVT_RM` (`PAG_Detalhamento.cs`, `PAG_DetalhamentoAuto.cs`,
    `PAG_FluxoCore.cs`, `PAG_FluxoProjeto.cs` + `RM_Icones.cs`), compiladas por `build-detalhamento.ps1` (desde 29/10/2026 aceita
    `-Saida <dll>`; sem ela grava `bin\PAG_Detalhamento_2025_v5_0.dll`; não é determinístico). Instala com
    `Instalar_Detalhamento_Revit.ps1` (manifesto `PAG_Detalhamento.addin`, `<Name>BIM Engineering Suite - Detalhamento</Name>`).
  - **29/10/2026 (ensaio, item 2):** Detalhar (`GenerateDetailsCommand`), Atualizar projeto (`UpdateProjectCommand`) e Alinhar títulos /
    Enquadrar / Cotar / Auditar (`CommandUi.Run`) mostram a própria janela e devolvem `Cancelled` **sem `message`** (antes o Revit
    repetia a mensagem: "Solucionar primeiro erro"). Travado pelo `test-lote2-ensaio.ps1`, que também compila esta DLL.
  - O painel fica oculto na aba pelo RevitTools (R-HOST, `Mensagens.PaineisOcultos`).
- Analítico: ver memória/projeto `revit-robot-analitico`; sem teste offline.

## Acoplamentos e próximos passos
1. Um só `ChapasUpdater`/`ChapasSelecao` para chapas + marinheiro → separar exige um **despachante único** no host.
2. Contrato com o AS implícito (ver contrato).
3. Estado escondido: `Chapas.Pecas`, `Marinheiro.O_/X_/Y_`, modo do corrimão em Comentários, `raiz.txt`, `VERSAO`.
4. Regras triplicadas Revit × AS × Python → núcleo compartilhado (fase 3). Iguais e divergências medidas em
   `Testes/Plugins/AS_RM/tests/regras-duplicadas.md`; `test-regras-duplicadas.ps1` falha se uma regra mudar de um lado só.
   Desde 28/10/2026 em `../Comum`: Ø/lado médio, poligonal média do perfil, passo/posições e regra de aceite dos furos em série;
   na segunda leva, o marinheiro (lances, conferência NR-12 única, estações, constantes) e o guarda-corpo (34 constantes,
   balaústres da escada, CH01).
5. Testes por texto: `test-exportacao.ps1` lê `RevitTools/**`; `test-lote2-ensaio.ps1` (29/10/2026) compila e executa `Mensagens`
   (achada pelo nome) e confere nos comandos, pelo nome da classe, `Ui.Executa`, `const string T`, `av = Nucleo.SemAvisos`/`av.Avisos`,
   os `PickObject(s)`, `RmFaixa.Organiza`, `Chapas.Atualiza` e o `CommandUi`/`GenerateDetailsCommand`/`UpdateProjectCommand` do
   Detalhamento (renomear exige atualizar o teste); `Compilar_Janela.ps1` recorta `PAG_FurosSerieRevit.cs` a partir de `sealed class PreviaFurosSerie`; testes com Revit usam reflexão em `Nucleo`/`Chapas`/`DiagnosticoRevit`. O `test-regras-duplicadas.ps1` extrai pelo nome (desde 28/10/2026 também) `Chapas.Tipo/Txt`, a declaração de `tipo`, `rf` e `erroRef` do `Chapas.Json` e `Marinheiro.Pars/Le/Mm/Txt/Sim/SeVazio` (o `Pad` saiu em 28/10/2026, sem uso): renomear esses membros ou variáveis exige atualizar o teste.
6. Dependências medidas pelo Roslyn em `Testes/Plugins/RVT_RM/dependencias-modulos.json`: 30 arestas entre 10 pastas (com `../Comum`).
   - **Aceita de propósito em 29/10/2026 (lote 2 do ensaio):** `RevitTools/Host` → `RevitTools/Comum` (`Ui.Executa` e `Mensagens` no
     `CmdAjuda`, `Mensagens.PainelOculto` no `RmFaixa`). O Host já estava no ciclo. O Diagnostico continua fora: o título da janela
     dele é literal ("Conferir peças"), sem usar o Comum.
   - 7 pastas formam um só ciclo: os partials `Nucleo` (Comum/GuardaCorpo/Integracao) e `Chapas` (Chapas/Furos), mais
     Chapas↔Integracao/Marinheiro e Integracao↔Marinheiro. Só Diagnostico e `RM_Icones.cs` ficam fora.
   - `../Comum` (`Plugins/Comum`, regras partilhadas com o AS; não confundir com `RevitTools/Comum`, o núcleo do Revit), aceito de
     propósito em 28/10/2026: `RevitTools/Chapas` → `../Comum` (`LinhaMedia`) e `RevitTools/Furos` → `../Comum` (`LinhaMedia`,
     `SerieFuros`, `RegraFuros`, `Furo2D`); na segunda leva, `RevitTools/Marinheiro` → `../Comum` (`RegraMarinheiro`, `EscadaNr12`,
     `FormaMarinheiro`, `GaiolaMarinheiro`), `RevitTools/GuardaCorpo` → `../Comum` (`PadraoGuardaCorpo`, `CorrimaoEscada`) e
     `RevitTools/Integracao` → `../Comum` (`CorrimaoEscada.Balaustres`, no `Exporta`; desde 28/10/2026 também
     `LinhaMedia.RefConhecida`, no `Exportacao.ConfereRef`: mesma aresta, sem dependência nova). O Comum não depende de nada.
   - **Aceitas de propósito em 05/11/2026 (R-TUBULACAO):** `RevitTools/Tubulacao` → `RevitTools/Comum` (`Ui`, `Mensagens`,
     `Nucleo.Raiz`) e `RevitTools/Host` → `RevitTools/Tubulacao` por texto (o botão cita `PAGold.RevitTools.CmdTubulacaoPlant`,
     como cita os comandos dos outros módulos). Entra no ciclo em que o Host já estava; a Tubulacao não é usada por nenhum outro módulo.
   - **Aceitas de propósito em 11/11/2026 (R-FAMILIAS):** `RevitTools/Familias` → `RevitTools/Comum` (`Ui`, `Nucleo.Raiz`,
     `Nucleo.SemAvisos`, `OpcoesCarga`) e `RevitTools/Host` → `RevitTools/Familias` por texto (o botão cita
     `PAGold.RevitTools.CmdFamiliasProjeto`). Fecha o mesmo ciclo da Tubulacao (Host → Familias → Comum → GuardaCorpo → Host), em que
     o Host já estava; a Familias não é usada por nenhum outro módulo. Linha de base regravada com `-Atualizar` em 11/11/2026.
   - `test-dependencias-modulos.ps1` falha com dependência nova; se for de propósito, anote aqui e rode o teste com `-Atualizar`.
- **Falta (muda código; fazer como mudança separada):** eliminar duplicações internas: `PE = 304.8` (4×), `Mm/Txt/Js/N` com precisões diferentes, `Laco/Circ`, `OpcoesCarga` × `OpcoesCargaChapas`, `Chapas.CriaFamilia` × `Marinheiro.CriaFamilia` (isso muda o código: fazer como mudança separada, conferida).
