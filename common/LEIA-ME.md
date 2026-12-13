# Comum — regras partilhadas entre AS RM e RVT RM (desde 28/10/2026)

As regras de projeto que valem igual no Advance Steel e no Revit ficam aqui. Cada `.cs` desta pasta é compilado **dentro**
das duas DLLs:
- `AS_RM/build.ps1` gera `RMV1.dll`;
- `RVT_RM/build.ps1` gera `PAG_RevitTools.dll`.

Não existe DLL separada para instalar nem versão para casar entre os dois plugins.

## O que está aqui (28/10/2026)
| Arquivo | Tipo | Membros | Antes (cópias que saíram) | Quem usa |
|---|---|---|---|---|
| `LinhaMedia.cs` | `LinhaMedia` | `Medio(d, e, ref)` — Ø ou lado de retângulo na linha média (interno +e, externo −e, outro texto = d) | AS `Facetado.Medio` e o `Lr` do `Loft.Itens`; Revit `Chapas.Medio` e o `Lr` do `Chapas.Geometria` (os `Lr` ficaram, só delegam) | AS cone, virola, loft, cone nativo, tubo da boca de lobo, `FurosPlano`; Revit `Chapas.Geometria`, `GeoSerie` |
| | | `RefConhecida(ref)` (28/10/2026) — `ref` aceito no plano: exatamente "medio", "externo" ou "interno" | antes não havia: texto fora dos três valia "medio" sem aviso | AS `PlanoChapa.Falta/Ref` (recusa a chapa); Revit `Exportacao.ConfereRef` (deixa a chapa fora da exportação); o Python tem a cópia `REFS` |
| | | `LadosPerfil`, `DirecoesPerfil`, `PontosPerfil` — poligonal média do perfil dobrado | AS conta dentro do `PerfilGeo`; Revit `FurosSerie.PerfilPontos` | AS `PerfilGeo` (monta em 3D com lados e direções), `FurosPlano`; Revit `Chapas.Geometria`, `GeoSerie` |
| `SerieFuros.cs` | `SerieFuros` | `PassoPorComprimento(n, L)`, `PassoNaVolta(n, volta)`, `Posicao(início, k, passo)` | contas dentro de `RMV1.Furos.FurosSerie` (AS) e `PAGold.RevitTools.FurosSerie` (Revit) | os dois `FurosSerie` (cada um na sua unidade: graus/mm no Revit, mm desenvolvidos no AS) |
| `RegraFuros.cs` | `RegraFuros`, `Furo2D` | `Minima`, `Abaixo` (tolerância 1e-9), `Ponte` (entre "estádios" no desenvolvimento), `Confere` (bordas + pontes), textos `TextoPonte`/`TextoFolga`; desde 28/10/2026 (quinta leva) as recusas da virola `FuroMaiorQueORaio(extensãoNaVolta, raioMédio, tol)`, `VirolaPequena(raioMédio, e, tol)` e `VoltaComUmFuro(n)` (null = passa; senão a mensagem do Revit) | a regra de aceite do AS (`Limites`/comparações do `RMV1.Furos.FurosSerie`); o Revit só evitava sobreposição. As três recusas eram só do Revit (`RM_FurosSerie.Anel`) | AS `RMV1.Furos.FurosSerie` (limites e comparações; desde 28/10/2026 também a folga e a ponte com o furo exato, `Furo2D` + `Ponte`, na fibra média da virola, e as três recusas no `PlanejarVirola`) e `PAGold.Chapas.FurosPlano` (revalida o plano do Revit; desde 28/10/2026 também furo maior que o raio e virola pequena, com `tol` = 0,002); Revit `FurosSerie` (`Anel`, `Perfil`, séries entre si) |
| `RegraMarinheiro.cs` | `RegraMarinheiro`, `EscadaNr12`, `LanceMarinheiro` | limites NR-12 (`PASSO_MIN`... `PLATAFORMA_LARG_MIN`, `GAIOLA_AUTO`), `TemGaiola(gaiola, h)`, `Lances(...)` (direta / lateral / descanso), `Confere(escada, q, nome, lanceInterno)` — a conferência única | AS `Regras.TemGaiola/Lances/Confere` e as constantes `LANCE_UNICO_MAX`, `LANCE_MAX`, `GAIOLA_AUTO`; Revit `E.TemGaiola`, `Marinheiro.Lances/Confere` | AS `Regras` (o `Lances` só monta as cópias da `Escada`; o `GeraPlano` confere os lances que divide com `lanceInterno`); Revit `Marinheiro` (`Parametro` dá os nomes `PAG_*` às mensagens) |
| `FormaMarinheiro.cs` | `FormaMarinheiro`, `GaiolaMarinheiro`, `VerticalGaiola` | `RT`, `RD` (raio do degrau desenhado, 16,7; desde 28/10/2026), `TBC`, `HBC`, `RPESC`, `SAIDA_LARG`; `PrimeiroDegrau`, `EixoMontante`, `RaioAro`, `CentroGaiola`, `NiveisAros`, `NiveisFixacoes`; gaiola: `Aro(z, h)` (ângulos), `Verticais(níveis, h)` | AS `Regras.Itens` (1º degrau), `Pecas.XM/RC/YC/AngMont/NiveisAros/Gaiola/Fixacoes` (contas), `R_MONT/T_BC/H_BC`, `pesc_raio`; Revit `Desenha` (contas), `RT/TBC/HBC/RPESC` | AS `Regras.Itens`, `Pecas` (as peças continuam no AS), o padrão `degrau_d` = 2 x `RD`; Revit `Desenha` (os sólidos continuam no Revit). `R_MONT`, `T_BC`, `H_BC`, `RT`, `RD`... ficaram como apelidos |
| `PadraoGuardaCorpo.cs` | `PadraoGuardaCorpo`, `CorrimaoEscada` | 16 + 18 constantes (PRJ0001 e PRJ0001); `LarguraCh01(dTip)`; `Balaustres(Lh, ct)` (estações dos balaústres da escada) | AS `Padrao`/`Escada` (34 valores), `Trans.Calcula` e `Escada.Executa` (CH01 e estações); Revit `Nucleo` (34 valores), `GeraEscada` e `Exporta` (duas cópias das estações) | AS `Trans.Calcula`, `Escada.Executa` (`Padrao.X`/`Escada.X` ficaram como apelidos); Revit `GeraEscada`, `Exporta` (o plano arredonda a 2 casas lá) |
| `PerfilBr.cs` (31/10/2026) | `PerfilBr` | `Perfil(nativo)` (tubo `PIPE<n>STD/XS/XXS` -> `TUBO n" SCH 40/80`; cantoneira em polegadas COM fração -> `CANTONEIRA 1.1/2" x ...`; métrica não casa), `Chapa(nativo)` (`Pl 4.8x125x120` -> `CH 4,8x125x120`), `Rotulo(nativo)` | 3 cópias (RMV1_Materials, Desenho.RotuloBr, cortes_tanque.desc_perfil) | AS `RMV1_Materials.ListDescription` (lista e quadro de marcas) e `base/Desenho` (rótulos nativos); o Python tem a cópia dele (travada por `tests/dados/perfil-br-casos.json`); o Revit só compila |

- Decisão do usuário (28/10/2026) para os furos: **"Ponte entre furos e folga da borda ≥ espessura também no Revit, e o AS
  revalida o plano importado."** Ficaram fora naquela leva: limites de quantidade (720 no Revit × 2000 no AS) e as recusas extras
  do Revit (volta com 1 furo, virola pequena, furo maior que o raio) — estas decididas na quinta leva (abaixo).
- Decisão do usuário (28/10/2026) para o marinheiro: **"O AS passa a conferir também o topo da gaiola (1100–1200), a largura da
  plataforma (≥ 600) e os valores ≤ 0, como o Revit já faz. A fórmula do afastamento fica a mesma nos dois lados."**
  A conferência (`RegraMarinheiro.Confere`) é a união das duas de antes:
  - valor ≤ 0 (ou NaN) em `h, larg, passo, afast, gaiola_ini, gaiola_d, aro_max, gaiola_topo, ext` = "sem valor", e nada mais é
    conferido; desde 28/10/2026 também `sup_max` (espaçamento das fixações, `EscadaNr12.FixacaoEspacamento`; no Revit
    `PAG_Fixacao_Espacamento`) e `fix_alt` (altura das chapas de fixação, `EscadaNr12.FixacaoAltura`; no Revit `PAG_Fixacao_Altura`;
    quinta leva), em todos os modelos, e `lance_max` (`PAG_Lance_Max`), só no modelo "descanso" (ver abaixo);
  - topo da gaiola 1100–1200 (com gaiola);
  - plataforma de descanso ≥ 600;
  - afastamento ≥ 150 + 21,1 = 171,1, a mais exigente (a do Revit; o AS fazia 150 + `montante_larg`/2 = 171,08). Se o AS
    tiver um montante maior (`montante_larg`, só o AS tem), vale o raio dele;
  - Ø do degrau 25–38 só onde o valor existe: o Revit não tem o parâmetro (desenha o tubo 1" fixo, `RD`), então não confere;
  - modelo "lance": recusado vindo do plano. Só o AS o usa, nos lances que ele mesmo divide (`lanceInterno`).
  Modelo desconhecido no `Lances` = um lance, como o Revit já fazia (no AS a conferência recusa antes).
- A aritmética movida é a mesma das cópias, na mesma ordem. O resultado não mudou: o `test-regras-duplicadas.ps1` compara AS ×
  Revit, e uma verificação antes × depois (28/10/2026, grades densas) comparou cada lado com o código anterior. Única
  diferença: o fim dos aros da gaiola no Revit. As cópias diferiam ali na ordem: o AS fazia `(a1 − trim) + 360`, o Revit
  `(a1 + 360) − trim`. Ficou a do AS; o Revit muda 1 ulp (≤ 3e-14°) em 1,7% das geometrias.
- Decisões do usuário de 28/10/2026 (terceira leva):
  - **`lance_max`/`sup_max` ≤ 0 = "sem valor"** (`RegraMarinheiro.Confere`). Texto aprovado: "Hoje passam pela conferência do AS. Com
    0, o AS tentaria criar cerca de 2 bilhões de lances ou níveis de fixação e travaria. Passam a ser 'sem valor', como as outras
    medidas." `lance_max` só no modelo "descanso" (o único que divide a altura por ele); `sup_max` em todos. Mensagens: AS "EM1:
    sup_max sem valor", "EM1: lance_max sem valor"; Revit "... PAG_Fixacao_Espacamento sem valor", "... PAG_Lance_Max sem valor". No
    Revit, desde a quarta leva (abaixo) só o `PAG_Fixacao_Espacamento` vazio ou ausente vira 2000 na leitura (`Le`, família antiga);
    o ≤ 0 chega à conferência (antes também virava 2000).
  - **Raio do degrau desenhado 16,7 nos dois** (`FormaMarinheiro.RD` = Ø33,4 / 2, o tubo 1" do AS): o `RD` do Revit é apelido dele
    (antes 16,705; o desenho muda 0,005 mm) e o padrão `degrau_d` do AS é 2 x `RD` = 33,4 exato em double.
  - **Furos em série medidos na linha média também no AS interativo**: `RMV1.Furos.FurosSerie` mede folga, ponte e N máximo com o
    furo exato (`Furo2D`, `RegraFuros.Ponte`) e, na virola, no desenvolvimento da fibra média (o lado da espessura vem de cada
    dobra no AS). As posições não mudaram.
  - **`ref` desconhecido recusado: aplicada na quarta leva** (abaixo), depois que o Revit passou a conferir o `PAG_Ref` ao exportar.
- Decisões do usuário de 28/10/2026 (quarta leva):
  - **AS e Python recusam `ref` desconhecido.** Texto aprovado: "Hoje 'Externo' (com maiúscula) ou um erro de digitação vira 'medio'
    sem aviso, no AS e no Python. Passa a recusar a chapa com mensagem, igual à falta de ref." A lista é `LinhaMedia.RefConhecida`
    (exatamente "medio", "externo", "interno"): o AS (`PlanoChapa`) não cria a chapa, o Python (`faltas_do_plano`, cópia `REFS`)
    reprova a marca. O `Medio` não mudou (outro texto continua = a própria medida, no desenho do Revit).
  - **O Revit confere o `PAG_Ref` ao exportar.** Texto aprovado: "O Revit confere o PAG_Ref (medio / interno / externo) na exportação
    e deixa a chapa de fora com mensagem. Você corrige no Revit antes de ir ao AS." `Exportacao.ConfereRef` (pura, testada pelo
    `test-exportacao.ps1`) usa o mesmo `RefConhecida` depois de passar o `PAG_Ref` para minúsculas, como o plano grava ("Externo"
    sai "externo"); "médio", "ext"... deixam a chapa de fora (e, como todo erro da exportação, o plano não é gravado). Anel plano e
    disco não conferem.
  - **`PAG_Fixacao_Espacamento` ≤ 0 recusado no Revit; vazio continua 2000.** Texto aprovado: "Igual ao AS: valor ≤ 0 é 'sem valor'
    e a escada não é gerada. Parâmetro vazio ou ausente (famílias antigas) continua com o padrão 2000." Só o `Le` do Revit mudou
    (`SeVazio` em vez de `Pad`); a conferência é a mesma `RegraMarinheiro.Confere` ("... PAG_Fixacao_Espacamento sem valor").
- Decisões do usuário de 28/10/2026 (quinta leva):
  - **Furos em série: o AS também recusa os três casos que só o Revit recusava.** Texto aprovado: "A regra mais exigente nos dois,
    como no marinheiro. O limite de quantidade continua de cada plugin (Revit 720, AS 2000)." `RegraFuros.FuroMaiorQueORaio`,
    `VirolaPequena` e `VoltaComUmFuro` têm as contas e as mensagens do `RM_FurosSerie.Anel` (o Revit as chama no mesmo lugar e não
    muda). O AS interativo (`PlanejarVirola`) recusa com o raio da fibra média e o furo medido ao longo da volta
    (`ExtensaoNaLinha`); a revalidação do plano (`FurosPlano`) recusa as duas primeiras com a tolerância do plano (0,002 mm). A volta
    com 1 furo não é conferida na revalidação: o plano grava os furos, não o modo da série (1 furo também sai de um arco, que o Revit
    aceita). Antes o AS aceitava os três (a volta com 1 furo, com um aviso). O limite de quantidade continua de cada plugin.
  - **Altura das chapas de fixação do marinheiro ≤ 0 = "sem valor" nos dois.** Texto aprovado: "Igual ao espaçamento: nos dois
    plugins, valor ≤ 0 é 'sem valor' e a escada não é gerada. Vazio ou ausente continua 150." `EscadaNr12.FixacaoAltura` (AS
    `fix_alt`, Revit `PAG_Fixacao_Altura`) entrou nas `OBRIGATORIAS` (depois de `sup_max`); mensagens "EM1: fix_alt sem valor" (AS) e
    "escada EM1: PAG_Fixacao_Altura sem valor" (Revit, pelo `Parametro`). O `Le` do Revit passou a usar `SeVazio` (só o vazio ou
    ausente vira 150; antes o `Pad` trocava também o ≤ 0) e o `Pad`, sem outro uso, saiu. No AS, sem a chave vale o padrão da
    `Escada` (150).
  - O `test-regras-duplicadas.ps1` mede os dois (R3 e R4): 134 → 150 verificações (ver `regras-duplicadas.md`).
- Ainda nos plugins (fora desta fase): os balaústres dos painéis do guarda-corpo (no Revit são fórmulas da família `.rfa`); as
  peças e os sólidos de cada lado.

## Regras
- **C# puro.** Nada de API do AutoCAD, Advance Steel ou Revit, nem WPF/WinForms. Use só `System`,
  `System.Collections.Generic`, `System.Linq` e `System.Globalization`.
- **Namespace e visibilidade.** Use o namespace `PAGold.Comum` e tipos `internal` (`internal static class`; membros `public`
  dentro deles): cada DLL leva a sua cópia e nada fica público. Não exponha tipo do Comum em assinatura pública de um plugin.
- **Arquivos na raiz desta pasta** (sem subpastas): a ferramenta de dependências trata `../Comum` como um módulo só.
- **Unidades:** mm e graus, salvo quando o nome do membro diz outra coisa.
- **Mudar uma regra aqui muda os dois plugins.** Rode as duas baterias (`Plugins\Testar_AS_RM.cmd` e
  `Plugins\Testar_RVT_RM.cmd`; rápido: `Testar_Tudo.ps1 -Modulo COMUM`) e reinstale os dois plugins para a mudança valer.
- **Testes que compilam fontes por arquivo** precisam levar o Comum junto (`test-furos-serie.ps1`, `Compilar_Janela.ps1`); os que
  acham o código pelo nome (`LocalizarFontesCs.ps1`) já o incluem (com `-NamespaceSaida` o Comum fica em `PAGold.Comum`).
- **Python do fluxo.** `gerar_folhas_planificacao.py` tem a sua cópia do Ø médio (`medio()`). O `test-regras-duplicadas.ps1`
  (`Testes/Plugins/AS_RM/tests`) confere que ela continua igual à daqui e (R0) que nenhuma cópia voltou para os plugins.
- **Fixação da escada marinheiro com vigas (29/10/2026, pedido do usuário):** `FormaMarinheiro.NiveisFixacoes(h, alt, espacamento, z0, vigas)` junta os níveis normais com um nível por viga (meio da altura da viga; vigas a menos de `alt` uma da outra ficam com a mais baixa; nível normal a menos de `alt + 50` da viga sai; o vão nunca passa do espaçamento); `AlturasVigas`/`ErroVigas` leem o texto do Revit; `EscadaNr12.FixacaoInicio/FixacaoEspessura/FixacaoLargura` (NaN = o lado não informa): `<= 0` = "sem valor" e a 1ª fixação fora de `alt/2 .. h - alt/2` é recusada. Teste: `Testes\Plugins\RVT_RM\test-fixacao-vigas.ps1`.
