# Revisão de folhas de fabricação e montagem — critério de projetista sênior BIM Engineering Suite

A pergunta de toda revisão: **a oficina consegue fabricar e o campo consegue montar só com esta folha, sem telefonar para o
projetista?** Cada achado deve dizer o quê, onde (folha + caixa em mm), por que atrapalha a fabricação/montagem e a correção.
Ordene por gravidade: (1) erro que gera peça errada ou insegura; (2) informação que falta; (3) legibilidade; (4) estética.

## 1. Padrão de folha BIM Engineering Suite (medido pela conferência automática `qa_pranchas.py`)
- A1 841 x 594 mm; área útil da moldura x 22–836, y 6–590 (mm, origem inferior esquerda).
- Faixa de baixo (y < 82 mm): NOTAS, DOCUMENTOS DE REFERÊNCIA, revisões e carimbo. Nenhuma vista, cota ou chamada do desenho
  pode descer para essa faixa.
- Texto plotado com altura mínima de 1,8 mm (`texto_da_folha` → `altura_cad_mm`).
- Tabelas: LISTA DE MATERIAIS, FIXAÇÕES, QUADRO DE MARCAS. Nenhum texto do desenho dentro delas ou do carimbo.
- Carimbo completo: TÍTULO, DES., PROJ., DATA, CLIENTE, MATERIAL, LOCAL, PINTURA, MODELO, ESCALA, PÁGINA…
- Penalidades da nota (0–100): sobreposição de textos, invasão de tabela/carimbo, fora da margem, texto pequeno, carimbo
  vazio, folha vazia, peso zero em tabela, marca de peça girada, desenho na faixa, cotas (sobreposta, riscada, longe/perto,
  na vista errada, sem sentido), aproveitamento (folhas a mais, folha pouco ocupada). A meta usada no fluxo é nota ≥ 90.
- O padrão completo do fluxo está no recurso `asrm://padrao/padrao_PAGold.json`.

## 2. O que um sênior confere além da nota automática
**Cotas e geometria**
- Toda peça tem as cotas para ser fabricada: comprimento total, cortes/chanfros, posição de TODOS os furos/rasgos referida a
  uma face ou eixo de referência, diâmetro do furo, ângulos.
- Cadeia de cotas fecha com a cota total; não há cota repetida nem cota que precise de conta para achar.
- Cota em vista onde a feição aparece em verdadeira grandeza (não em vista inclinada).
- Furo oblongo com comprimento e largura; furação em série com passo e quantidade.
- Chapa dobrada/calandrada: planificação, raio, linha de dobra, sentido.

**Identificação**
- Toda peça desenhada tem marca; a marca na vista aponta para a peça certa (confronte com `listar_pecas`/`conjuntos`).
- Conjunto: a peça principal e as anexadas batem com o modelo; quantidade por conjunto e total corretos.
- Vistas e cortes com título e escala; cortes indicados na vista de origem com a mesma letra.

**Tabelas e materiais**
- LISTA DE MATERIAIS: marca, quantidade, descrição (perfil/espessura), comprimento, material, massa unitária e total.
  Nenhuma massa zero. A soma confere com o total. Os valores batem com o modelo (`listar_pecas` usa as mesmas massas do fluxo).
- **Regra do usuário:** na revisão de desenho vale o que está na LISTA e nas NOTAS da folha. Material modelado diferente não é
  pendência por si; confira a consistência entre tabela e notas da própria folha.
- Parafusos: norma, classe, diâmetro, comprimento, quantidade, oficina/campo.
- Solda: símbolo, dimensão, tipo; notas gerais de solda e de pintura/galvanização presentes.

**Montagem (arranjo geral / folhas de montagem)**
- Eixos e elevações cotados; cada conjunto localizado; marcas de montagem legíveis; norte/vistas coerentes.
- Ligações de campo identificadas (parafusos de campo listados).

**Legibilidade**
- Nada sobreposto (cota sobre balão, marca sobre linha de cota); chamadas curtas e sem cruzar outras.
- Escala que deixa ler; sem folha quase vazia (aproveitamento) nem folha superlotada.

## 3. Corrigir (só com autorização do usuário - prompt corrigir_folhas)
- Diagramação a IA corrige (`folha_corrigir`): texto/marca sobre linha de cota, números colados, marca cruzada (`trocar_marcas`),
  nome de vista longe, cota repetida na mesma vista (`apagar_cota`), marca de peça repetida numa vista apertada (`apagar_marca`), linha de cota encostada (`mover_linha_cota`).
- Conteúdo a IA NÃO corrige por aqui (vai para o relatório): valor de cota errado, peça/furo faltando, peso ou quantidade que não fecha,
  material, nota técnica. Isso é modelo ou engenharia.
- Sempre: `texto_da_folha` para a `caixa_mm` exata do alvo → `folha_corrigir` → `folha_pdf` → `imagem_da_folha` da região para
  conferir → `folha_desfazer` se piorou. Ajuste recusado ("lugar novo não está livre") = tente outra direção ou deixe para o usuário.
- `proteger=true` quando a folha estiver pronta: o fluxo não a refaz (senão uma nova geração apaga as correções).

## 4. Como usar as ferramentas na revisão
1. `folhas`: há folha desatualizada (precisa atualizar o detalhe) ou numeração fora de dia? Isso vem antes de tudo.
2. `pdfs_do_modelo`: use o PDF mais novo; se `pdf_mais_antigo_que_dwg` = true, avise que o PDF não mostra a folha atual.
3. `conferir_folhas`: nota e problemas com `caixa_mm`.
4. `imagem_da_folha` inteira de cada folha; depois `regiao` = caixa do problema com ~20 mm de folga para ver de perto.
5. `texto_da_folha` com `regiao` para ler números e conferir somas/quantidades sem adivinhar pela imagem.
6. Confronte com o modelo: `listar_pecas`, `conjuntos`, `objeto`.
