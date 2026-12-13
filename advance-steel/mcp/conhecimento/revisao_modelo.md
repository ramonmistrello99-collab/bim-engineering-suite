# Revisão do modelo 3D — critério de engenheiro sênior BIM Engineering Suite

O modelo é a fonte das folhas, da lista de materiais e do NC: erro no modelo vira erro em tudo. Ordene os achados por risco:
(1) segurança e norma; (2) peça que não fabrica ou não monta; (3) lista de materiais/massa errada; (4) organização.
Cada achado com o handle, o valor lido e a correção sugerida.

## 1. Consistência (comece por `resumo_modelo` → alertas)
- Peças sem marca, sem conjunto, sem material ou sem massa confiável (`listar_pecas sem_marca=true`, `sem_massa=true`).
- Conjunto sem peça principal ou com peça "solta" (sem ligação) — `conjuntos` e `objeto` → `ligados`.
- Perfis e espessuras fora do usual da obra (um perfil isolado diferente dos demais costuma ser erro de modelagem).
- Peças idênticas com marcas diferentes, ou marcas iguais em peças diferentes (confira dimensões/massa em `listar_pecas`).
- Viga curva (BentBeam/PolyBeam): massa e comprimento coerentes; tubo curvado com raio comercial.

## 2. Ligações e fixações
- Parafusos: norma, classe, diâmetro e comprimento coerentes com a ligação; oficina × campo corretos
  (`resumo_modelo` → parafusos; `objeto` no padrão de parafusos).
- Furos que não cortam no tubo: quase sempre é o PERFIL importado (mapeamento GTCMapping), não a importação.
- Parafuso solto (sem peça ligada) não deve existir.

## 3. Normas e padrões da empresa (fonte da verdade: `Plugins\Comum`)
**Escada marinheiro — NR-12 Anexo III item 13 (`Comum\RegraMarinheiro.cs`)**
- Passo dos degraus 250–300 mm; vão livre entre montantes 400–600 mm; Ø do degrau 25–38 mm.
- Montante a ≥ 150 mm da estrutura.
- Gaiola: Ø interno 650–800 mm; obrigatória acima de 3500 mm (padrão BIM Engineering Suite: a partir de 3000 mm); começa a 2000 mm do piso;
  aros a cada ≤ 1500 mm; último aro e montantes 1100–1200 mm acima da chegada.
- Lance único até 10000 mm; acima, lances de até 6000 mm com plataforma de descanso (largura útil ≥ 600 mm) e eixos de lances
  consecutivos a ≥ 700 mm.

**Guarda-corpo BIM Engineering Suite PRJ0001 / corrimão PRJ0001 (`Comum\PadraoGuardaCorpo.cs`)**
- Guarda-corpo (`PadraoGuardaCorpo`): tubo 1.1/4" SCH40; vão máximo entre balaústres 1500 mm; rodapé chapa 1/4" x 8";
  balaústre em cantoneira L 2.1/2" x 1/4"; folga entre painéis 20 mm (face a face dos tubos).
- Corrimão de escada PRJ0001 (`CorrimaoEscada`): alturas VERTICAIS a partir do topo da longarina/bocel: tubo 1200,
  intermediário 700, rodapé 50 mm; corrimão interno 180 mm abaixo do tubo externo (perpendicular).
- Na dúvida, leia o arquivo: os valores do código mudam com as decisões do usuário e o guia pode ficar para trás.

**Furos (`Comum\RegraFuros.cs`, `SerieFuros.cs`)** — furos em série medidos na fibra média.

## 4. Como usar as ferramentas
- `imagem_do_modelo` com `handles` para isolar o que está analisando (vista iso_se e uma ortogonal); `estilo` arame para ver
  dentro de conjuntos.
- `objeto` dá extensão 3D, pontos inicial/final de vigas e normal de chapas: use para conferir alinhamentos e folgas.
- Faltou dado: `csharp_leitura` (nada é gravado).
