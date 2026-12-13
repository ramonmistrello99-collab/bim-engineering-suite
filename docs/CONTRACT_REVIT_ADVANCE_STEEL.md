# Contrato Revit → Advance Steel (plano JSON)

Mapa de 28/10/2026, caminhos depois da fase 2 (arquivos divididos por módulo). Leia isto antes de mexer em QUALQUER lado
da exportação/importação.

## Resumo
- O Revit (botão Exportar plano, `CmdExportarPlano`) grava `<título>_plano.json` (pasta padrão `Plugins/RVT_RM/planos`).
- O AS lê o mesmo arquivo em 5 lugares (tabela abaixo). **Não há campo de versão/contrato**: a compatibilidade é só
  pela presença de chaves. Regra: **só acrescentar chaves**; renomear, mudar unidade ou padrão exige mudar todos os leitores.
- O plano não é gravado se houver qualquer erro ou se estiver vazio. Gravação atômica (temporário + renomear).
- Unidades: mm; coordenadas globais do projeto com 3 casas; eixos `ex`/`ez` das chapas com 6 casas (desde 28/10/2026, antes 3);
  balaústres com 2 casas.

## Quem grava (Revit, `Plugins/RVT_RM`)
| Parte | Arquivo / símbolo |
|---|---|
| raiz, `paineis`, `escadas`, montagem final | `RevitTools/Integracao/RevitTools.Exportacao.cs` (`Nucleo.Exporta`, `CmdExportarPlano`) |
| gravação, `origem`, leitura de `PAG_Furos`, direções `ex`/`ez`, conferência do `PAG_Ref` (desde 28/10/2026) | `RevitTools/Integracao/RM_Exportacao.cs` (`GravaPlano`, `Origem`, `LeFuros`, `Texto`, `Direcao`, `ConfereRef`) |
| bloco `chapas` | `RevitTools/Chapas/Chapas.Plano.cs` (`Chapas.Json`) |
| bloco `marinheiros` | `RevitTools/Marinheiro/Marinheiro.Plano.cs` (`Marinheiro.Json`) |
(caminhos relativos a `Plugins/RVT_RM`)
O JSON é montado por concatenação de texto nesses 3 arquivos.

## Formato
- **raiz:** `projeto`, `origem{documento (ProjectInformation.UniqueId), titulo, arquivo, escadas:"documento", paineis:"documento"|"selecao"}`, `data`, `paineis[]`, `escadas[]`, `chapas[]`, `marinheiros[]`.
- **paineis[]:** `id, marca, ini, fim, fora, tpiso, viga, ponta, ch01, ch01_topo, comprimento, balaustres[]` (o AS não lê
  `viga`, `comprimento`, `ch01` nem `ch01_topo`).
- **escadas[]:** `id` (UniqueId da longarina), `tipo, p1, p2, fora, modo, topo_lo, balaustres[]` (o AS não lê `topo_lo`).
- **chapas[]:** `tipo, id, item, e, mat, ref` + chaves da forma + `furos[]` + `o, ex, ez` (`ref` e, na curva de gomos, `raio`
  são **obrigatórios** desde 28/10/2026 — ver abaixo):
  - cone `d1,d2,h,x1,y1,inc,ndiv` · virola `d,alt,ang,ang0,ndiv` · anel plano `de,di,ang,ang0`
  - transição `a,b,d,h,x1,y1,inc,nfac` · tremonha `a,b,a2,b2,h,x1,y1` · cilindro cortado `d,h,ang1,ang2,ndiv`
  - curva de gomos `d,raio,ang,ngomos,ndiv` · boca de lobo `d,dp,h,ang,exc,ndiv,comp` · perfil `perfil,comp`
  - `furos[{p0,p1,d[,comp,u]}]` em mm, coordenadas globais (oblongo leva `comp` e `u`).
  - `o` (origem, mm, 3 casas) e os eixos `ex`/`ez` (vetores unitários, **6 casas** desde 28/10/2026, `Exportacao.Direcao`). Decisão
    do usuário: "O Revit grava as direções das peças giradas com 3 casas. Uma série de furos exatamente no limite pode ser recusada
    no AS por centésimos de mm." Com 3 casas o erro de direção chegava a 0,0007 rad (0,35 mm no raio de 500; 30°: 0,006 mm), e o
    AS monta a chapa com esses eixos (`Gerador.Eixos`). Com 6 casas: até 7e-7 rad (0,0004 mm no raio de 500).
- **marinheiros[]:** `id, marca, base, dir, h, larg, passo, afast, gaiola…, aro_max, ext, modelo, saida, saida_topo, lance_max, desloc, alcapao, fix_alt, sup_max, plataforma{comp,larg}`. Desde 29/10/2026 também `fix_ini` (1ª fixação), `fix_esp` (espessura das chapas), `fix_larg` (largura da chapa de base) e `fix_vigas[]` (alturas, mm acima do piso de partida, do meio das vigas onde também há fixação; Revit: `PAG_Fixacao_Inicio/_Espessura/_Largura/_Vigas`, botão Fixar na viga). Ausentes = padrões do AS (300, 9,525, 100, sem vigas).

## Quem lê (Advance Steel, `Plugins/AS_RM`)
| Bloco | Leitor |
|---|---|
| paineis / escadas | `base/GuardaCorpo/GuardaCorpo.PlanoRevit.cs` `Gerador.ExecutaPlano`; comandos `RMV1PLANO` (`GuardaCorpo.Comandos.cs`) / `RMV1_GUARDA_PLANO` (`src/Host/RMV1_Comandos.GuardaCorpo.cs`). A conferência de desenvolvimento que lia `topo_lo, ch01, ch01_topo, vigas` (`GuardaCorpo.Gerador.Ensaios.cs`, sem chamador no plugin) saiu do build em 28/10/2026 e está em `AS_RM/_historico/codigo-sem-uso-20261028/` |
| origem / escadas (consentimento antes de apagar) | `src/PlanoRevit/RMV1_PlanoRevitPolicy.cs` + `RMV1_PlanoRevit.cs` → `<dwg>.rmv1.plano-revit.json` |
| chapas | `src/Chapas/Chapas.Gerador.cs` (`ProcessaPlano/GeraArquivo/Eixos`), `Chapas.Loft.cs` (`Loft.Itens`), `Chapas.ConeNativo.cs`, `Chapas.FuroTubo.cs`, `Chapas.PlanoChapa.cs` (`ref`/`raio` obrigatórios), `Chapas.FurosPlano.cs` (revalida a série); grava `<dwg>.pagchapas.json`, lido por `scripts/gerar_folhas_planificacao.py` (`carrega_planos`; `faltas_do_plano`) |
| marinheiros | `src/Marinheiro/PAG_MarinheiroGerador.cs` (`Le`; desde 28/10/2026 confere com `PAGold.Comum.RegraMarinheiro.Confere`, a mesma conferência do Revit — ver abaixo) |
| anel/cone para corrigir o SMLX (`o, ez, d, d1, d2`) | `scripts/corrigir_smlx_chapas.py` via `RMV1_PREPARAR_SMLX`; compara `ez` por igualdade exata com `[0,0,±1]` |

## Etiquetas (ligam peça do AS à origem no Revit)
- Revit: DirectShape `PAGCE:` (corrimão), `PAGCH:` (chapa), `PAGEM:` (marinheiro) + UniqueId.
- AS: atributo de usuário **9** com `RMV1CE:`, `RMV1GC:`, `PAGCH:`, `PAGEM:` + id. O mesmo atributo é disputado pelos módulos.
- Frágil: `TagRevit` reconhece etiqueta do Revit pelo tamanho (>40 caracteres); `IdRevit` lê o ElementId nos 8 últimos dígitos hex.

## Furos em série
- A definição `PAG_FurosSerie` **não sai do Revit**: `Chapas.Furos` junta `PAG_Furos` + `FurosSerie.Expande` e grava cada furo em `furos`.
- **Regra de aceite (decisão do usuário, 28/10/2026): a do AS nos dois lados** — ponte entre furos ≥ espessura; folga ≥ espessura
  até a borda, a emenda e a dobra (`PAGold.Comum.RegraFuros`, em `Plugins/Comum`, compilado nas duas DLLs). Medida no
  desenvolvimento da fibra média no Revit. Ex.: virola Ø1000, e = 6,35, furo Ø22 na volta: o Revit passa de 141 para 89 furos.
- Série inválida → o plano não é gravado (Revit).
- No AS, `FuroTubo.Parse` valida a lista inteira; falha → chapa criada **sem furos** e o resultado diz "furos ERRO".
- **Antes de cortar, o AS revalida a série** (`Chapas.FurosPlano`, chamado por `Gerador.Furos` em virola e perfil): os furos com a
  forma que o Revit grava para a série (eixo normal à chapa, trecho de 2 x espessura centrado na fibra média) são conferidos com a
  mesma regra, na fibra média calculada do plano (`d`, `e`, `ref`, `alt`, `ang`, `ang0` / `perfil`, `comp`; tolerância 0,002 mm,
  porque o plano grava os pontos com 3 casas; os eixos `ex`/`ez` têm 6 casas desde 28/10/2026). Série fora da regra → a lista **inteira** é recusada ("furos ERRO chapa ..., furos em série do
  Revit (n): furo k do plano: folga X mm até a emenda, mínima Y mm (espessura) ...; furos do plano não aplicados nesta chapa"),
  como a lista inválida — nunca corta parte. Furos de tubo (`PAG_Furos`, trecho = o tubo) não entram, como no Revit.
- **As recusas que eram só do Revit valem nos dois (decisão do usuário, 28/10/2026):** "A regra mais exigente nos dois, como no
  marinheiro. O limite de quantidade continua de cada plugin (Revit 720, AS 2000)." Furo maior que o raio médio ("furo de 60 mm
  grande demais para a virola (raio médio 48.5 mm)"), virola pequena demais ("virola pequena demais para furo radial sem atingir a
  parede oposta": Ø médio − e < e + 60) e volta completa com 1 furo ("volta completa precisa de 2 furos ou mais") estão no Comum
  (`RegraFuros.FuroMaiorQueORaio`, `VirolaPequena`, `VoltaComUmFuro`, mesmas contas e mensagens) e valem no Revit, no comando de
  furos do AS (`RMV1_FUROS_SERIE`, virola: raio da fibra média) e na revalidação do plano (as duas primeiras, com a tolerância de
  0,002 mm; "... - regra comum com o Revit; furos do plano não aplicados nesta chapa"). A volta com 1 furo não é conferida na
  revalidação: o plano grava os furos, não o modo da série, e 1 furo também sai de um arco, que o Revit aceita.
- Fica de cada plugin (registrado em `Testes/Plugins/AS_RM/tests/regras-duplicadas.md`): o limite de quantidade (720 no Revit ×
  2000 no AS).
- Furos criados no AS (`RMV1_FUROS_SERIE`) não voltam para o Revit. Desde 28/10/2026 (decisão do usuário) esse comando também
  mede folga, ponte e o N máximo na fibra média, com o furo exato, como o Revit e a revalidação (ex.: Ø500 e4,75 furo Ø14, 1º a
  meio passo: 65 → 66, igual ao Revit). As posições dos furos não mudaram.

## Chapas e cones no AS
- Cone e formas do `Loft` (transição, tremonha, cilindro cortado, gomos, boca de lobo): comando nativo de chapa cônica, em etapas
  `RMV1_CHAPAS` → `RMV1_CHAPAS_POS`, estado em `<plano>.cones.json`; o cone é recalibrado a cada etapa (`RMV1_CalibracaoCone.cs`).
- Virola, anel plano e perfil: criados pela API.
- O SMLX nativo do Revit traz a estrutura; o corrimão visual dele é apagado por `ExecutaPlano` (≈1148-1154).

## `ref` e `raio` obrigatórios (decisão do usuário, 28/10/2026)
- Quando o plano não traz a chave onde ela se aplica, **nenhum lado assume valor escondido** (antes: AS "medio" — "externo" no
  perfil —, raio 750 no AS; Python "medio" e "R0" no texto).
  - `ref` (medio | externo | interno): toda forma menos `anel_plano`/`disco` (de/di são o contorno real);
  - `raio` (mm, > 0): `curva_gomos`. Texto vazio conta como falta.
- AS (`Chapas.PlanoChapa`): a chapa sem a chave **não é criada**; o resultado diz "ERRO falta "ref" no plano ..." e o resto do plano
  segue (`GeraArquivo` e `ConeNativo.ConeIniciarCom`).
- Python (`gerar_folhas_planificacao.py`): `descricao` escreve o que falta ("CALANDRAR Ø MÉDIO ? - FALTA "ref" NO PLANO") e
  `faltas_do_plano` **reprova a marca** (erro bloqueante em `_planificacao_erros.json`: o R.M.V1 não emite).
- Revit: o gravador (`Chapas.Plano.cs`) sempre escreve `ref` (PAG_Ref vazio vira "externo", o valor do tipo da família) e o `raio`
  da curva de gomos (sem PAG_Raio a `Geometria` falha e a chapa nem é exportada). Conferido nos planos reais
  (`Plugins/RVT_RM/planos` e `Testes/Plugins/**`): todos trazem as duas chaves onde se aplicam.

## `ref` só medio, externo ou interno (decisões do usuário, 28/10/2026)
Textos aprovados: "Hoje 'Externo' (com maiúscula) ou um erro de digitação vira 'medio' sem aviso, no AS e no Python. Passa a recusar
a chapa com mensagem, igual à falta de ref." e "O Revit confere o PAG_Ref (medio / interno / externo) na exportação e deixa a chapa de
fora com mensagem. Você corrige no Revit antes de ir ao AS."
- **A lista é uma só:** `PAGold.Comum.LinhaMedia.RefConhecida` (exatamente "medio", "externo", "interno": minúsculas, sem acento,
  sem espaços), no AS e no Revit; o Python tem a cópia `REFS`, conferida pelo `test-regras-duplicadas.ps1` (R6). O `LinhaMedia.Medio`
  não mudou (outro texto = a própria medida): é ele que o Revit usa no desenho, que não muda.
- **AS** (`Chapas.PlanoChapa`): `Falta`/`Ref` recusam o texto fora dos três como a falta de `ref` — a chapa não é criada, o resto do
  plano segue (`GeraArquivo` reconhece a recusa pelo `PlanoChapa.EhRecusa`; `ConeNativo.ConeIniciarCom` pelo `Falta`). Mensagem:
  `anel V1: ERRO "ref" "Externo" desconhecido no plano (só medio, externo ou interno, em minúsculas e sem acento): o Ø médio não é
  assumido; chapa não criada`.
- **Python** (`faltas_do_plano`): reprova a marca ("Marca 3 (chapa V1): "ref" "médio" desconhecido no plano (só medio, externo ou
  interno) - não emitir") e `descricao` escreve "CALANDRAR Ø MÉDIO ? - "ref" "médio" DESCONHECIDO NO PLANO" (antes: Ø médio = Ø da forma).
- **Revit** (`Exportacao.ConfereRef`, chamado pelo `Chapas.Json`): o `PAG_Ref` é lido sem espaços nas pontas e passado para
  minúsculas, como sempre foi gravado ("Externo" sai "externo"; vazio continua "externo"); se depois disso não for um dos três, a
  chapa fica de fora com a mensagem `chapa CH-12: PAG_Ref "médio" desconhecido. Use medio, interno ou externo (sem acento nem
  abreviação): o AS recusaria esta chapa.` Como qualquer outro erro da exportação, isso faz o plano **não ser gravado** (o relatório
  "Plano NÃO gravado" lista as chapas): corrige-se o parâmetro no Revit e exporta-se de novo. Só nas formas que usam `ref`: o anel
  plano (e o disco) não conferem.
- **Schema:** `enum` nas alternativas do `anyOf` em que `ref` se aplica (no `anel_plano`/`disco` qualquer texto é ignorado).
- Conferido antes de mudar: nos planos reais só há "medio" e "externo" (os 9 planos — 6 de `Plugins/RVT_RM/planos` e 3 de
  `Testes/Plugins/Revisao_RM_20261024` — passam no schema novo; em todos os JSON de `Testes` e `Plugins`, 219 "medio" e 132
  "externo", nenhum outro texto; 13 chapas antigas de `Testes/Chapas` sem `ref`, já recusadas desde a decisão anterior).

## Marinheiro: uma conferência NR-12 só (decisão do usuário, 28/10/2026)
Texto aprovado: "O AS passa a conferir também o topo da gaiola (1100–1200), a largura da plataforma (≥ 600) e os valores ≤ 0,
como o Revit já faz. A fórmula do afastamento fica a mesma nos dois lados."
- **A conferência é a mesma** (`PAGold.Comum.RegraMarinheiro.Confere`): o Revit a usa antes de gravar `marinheiros`; o AS, ao ler
  o plano (`Regras.Confere`). Escada fora da norma: o Revit não grava o plano; o AS não gera a escada e escreve o motivo no log.
- **O que o AS passou a recusar** (o Revit já recusava; para escadas exportadas pelo Revit nada muda):
  - `h, larg, passo, afast, gaiola_ini, gaiola_d, aro_max, gaiola_topo, ext` ≤ 0 ("EM1: aro_max sem valor"); desde 28/10/2026
    (decisão do usuário) também `sup_max` ≤ 0, em todos os modelos, e `lance_max` ≤ 0, só no modelo "descanso" ("EM1: sup_max sem
    valor", "EM1: lance_max sem valor"; no Revit "PAG_Fixacao_Espacamento sem valor", "PAG_Lance_Max sem valor"). Antes passavam,
    e com 0 o AS tentaria ~2 bilhões de lances ou níveis de fixação. No Revit, desde 28/10/2026 (decisão do usuário: "Igual ao AS:
    valor ≤ 0 é 'sem valor' e a escada não é gerada. Parâmetro vazio ou ausente (famílias antigas) continua com o padrão 2000."), o
    `Le` só troca o `PAG_Fixacao_Espacamento` vazio ou ausente por 2000 (antes também o ≤ 0): o ≤ 0 chega à conferência, e a escada
    não é desenhada (`Atualiza`) nem exportada (`Marinheiro.Json`; o plano não é gravado);
  - desde 28/10/2026 (decisão do usuário: "Igual ao espaçamento: nos dois plugins, valor ≤ 0 é 'sem valor' e a escada não é gerada.
    Vazio ou ausente continua 150.") também `fix_alt` ≤ 0, a altura das chapas de fixação ("EM1: fix_alt sem valor"; no Revit
    "PAG_Fixacao_Altura sem valor"). Antes passava nos dois, e o `Le` do Revit trocava o ≤ 0 por 150. Sem a chave no plano vale a
    padrão da `Escada` (150); no Revit, parâmetro vazio ou ausente = 150 (`SeVazio`);
  - `gaiola_topo` fora de 1100–1200, com gaiola;
  - `plataforma.larg` < 600 no modelo "descanso". Sem `plataforma` no plano vale a padrão do AS (890);
  - `afast` < 171,1 (150 + 21,1; antes 171,08 no AS);
  - `modelo` "lance": interno do AS, não pode vir do plano.
- **Chaves que só o AS tem continuam valendo só no AS:** `degrau_d` (Ø do degrau 25–38, 13 k) e `montante_larg` (afastamento com o
  raio do montante, se maior que 21,1). O Revit não grava essas chaves (tubos fixos).
- Chave ausente no plano continua com o padrão da classe `Escada` (nada novo é obrigatório no formato). O Revit grava todas as
  chaves conferidas. Conferido nas amostras reais de `Testes/Plugins/**` (`Revisao_RM_20261024`: EM1/EM2/EM3, `gaiola_topo` 1100,
  `plataforma.larg` 890): todas passam.

## Regras calculadas dos dois lados (fase 3)
Desde 28/10/2026 ficam no núcleo comum `Plugins/Comum` (`PAGold.Comum`, compilado nas duas DLLs; ver `Comum/LEIA-ME.md`):
- as três primeiras;
- o marinheiro e o guarda-corpo (segunda leva).
O `test-regras-duplicadas.ps1` confere que nenhuma cópia voltou para os plugins.
| Regra | Revit | AS / Python |
|---|---|---|
| Ø médio pela referência (e lado médio do retângulo) | `LinhaMedia.Medio` (Comum) | `LinhaMedia.Medio` (Comum); `medio()` (`gerar_folhas_planificacao.py`, cópia em Python) |
| poligonal média do perfil | `LinhaMedia.PontosPerfil` (Comum) | `PerfilGeo` com `LinhaMedia.LadosPerfil/DirecoesPerfil` (Comum) |
| furos em série: passo, posições, aceite e (desde 28/10/2026) as recusas da virola | `FurosSerie` (`RevitTools/Furos/RM_FurosSerie.cs`; limite 720) com `SerieFuros`/`RegraFuros` (Comum) | `RMV1.Furos.FurosSerie` (`src/Furos/RMV1_FurosGeometria.cs`; limite 2000) e a revalidação `Chapas.FurosPlano`, com `SerieFuros`/`RegraFuros` (Comum) |
| cone, gomos, boca de lobo, cilindro cortado | `Chapas.Geometria` (`RevitTools/Chapas/Chapas.Geometria.cs`), `TuboFurado` (`Chapas.Corpos.cs`) | `ConeGeo` (`src/Chapas/Chapas.Geometria.cs`), `Loft.Itens` (`Chapas.Loft.cs`) |
| NR-12 / lances / estações do marinheiro | `RegraMarinheiro`, `FormaMarinheiro`, `GaiolaMarinheiro` (Comum), chamados por `Marinheiro.Confere/Lances/TemGaiola` e pelo `Desenha` (`RevitTools/Marinheiro/`) | os mesmos (Comum), chamados por `Regras` e `Pecas` (`src/Marinheiro/`); só o Ø do degrau (`degrau_d`) é conferido apenas no AS |
| guarda-corpo (34 constantes, balaústres da escada, CH01) | `PadraoGuardaCorpo`, `CorrimaoEscada` (Comum), chamados por `Nucleo.GeraEscada`/`Exporta` (as `const` do `Nucleo` são apelidos) | os mesmos (Comum), chamados por `Escada.Executa` e `Trans.Calcula` (`Padrao`/`Escada` são apelidos) |

## Testes do contrato (offline, ~2 s cada)
- `Testes/Plugins/RVT_RM/test-exportacao.ps1` — 43 verificações (JSON, furos, gravação atômica, origem; desde 28/10/2026 as
  direções `ex`/`ez` com 6 casas e a conferência do `PAG_Ref`, `Exportacao.ConfereRef`, com o trecho do `Chapas.Json`; compila o
  `RM_Exportacao.cs` com o `Plugins/Comum`).
- `Testes/Plugins/AS_RM/tests/test-regras-duplicadas.ps1` (nas duas baterias) — R6: o que o AS, o Python e o Comum aceitam em
  `ref` (17 textos), o que o Revit grava a partir do `PAG_Ref` (a declaração do `Chapas.Json` extraída pelo nome) e em que formas
  a recusa vale; R4: `sup_max`/`PAG_Fixacao_Espacamento` e, desde 28/10/2026, `fix_alt`/`PAG_Fixacao_Altura` ausente, 0 e −1 lidos
  pelos dois `Le` (extraídos) e conferidos; R3: as recusas de furos que eram só do Revit, com a mensagem e os limites nos dois.
- `Testes/Plugins/AS_RM/tests/test-furos-contrato.ps1` (na bateria) — as verificações do antigo
  `revisao-1.1/familias-furos/tests/Testar_FamiliasFuros.ps1` (T01..T41; o script antigo foi aposentado em 28/10/2026) + T42..T52
  (28/10/2026: a regra do AS no Revit e a revalidação do plano no AS) + T53/T54 (28/10/2026: eixos do plano com 6 casas; furo com
  folga = e numa virola girada 30° passa, com as 3 casas de antes seria recusado por 0,006 mm) + T55/T56 (28/10/2026: a revalidação
  recusa a virola pequena e o furo maior que o raio, com as mensagens do Revit). Acha `V3`/`FuroTuboDef`/`FuroTubo`/`FurosPlano` (AS)
  e `RM_FurosSerie`/`RM_Exportacao` (Revit) pelo nome da classe, em qualquer arquivo, com o Comum.
- Rascunho de contrato versionado (não usado em produção): `Testes/Plugins/Integracao_Revit_AS/transferencia/CONTRATO_V1.md`.

## Contrato em JSON Schema (28/10/2026)
O formato acima também está em `Plugins/contratos/plano_revit_as.schema.json` (JSON Schema draft 2020-12; documentação,
não é carregado pelos plugins). O schema diz o que os leitores do AS exigem:
- obrigatórios: `paineis` na raiz; `id`, `ini`, `fim` e `fora` em cada painel; `id`, `p1`, `p2` e `fora` em cada escada;
  `tipo` em cada chapa (conjunto fechado: o despacho do gerador); desde 28/10/2026 `ref` em toda chapa menos `anel_plano`/`disco`
  e `ref` + `raio` na `curva_gomos` (`anyOf` por tipo), e `ref` só "medio", "externo" ou "interno" onde se aplica (`enum` nas
  mesmas alternativas); `p0`, `p1` e `d` em cada furo; `h` em cada marinheiro;
- o resto só tem o tipo verificado, e chave nova é aceita.

O teste `Testes/Plugins/AS_RM/tests/test-contratos.py` (bateria do AS) confere os planos de `Plugins/RVT_RM/planos` contra
ele e recusa planos com chave obrigatória removida ou tipo trocado. Ao mudar o exportador ou um leitor, atualize o schema
no mesmo passo.
