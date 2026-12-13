# Guarda-corpo BIM Engineering Suite – como usar (Revit 2025 → Advance Steel 2027)

## Instalação (uma vez)

1. Feche o Revit e o Advance Steel.
2. Rode `Plugins\Instalar_RVT_RM.cmd`. Ele cria a aba **RVT RM 1.1** no Revit (painéis Guarda-corpo, Caldeiraria, Escadas,
   Integração AS e Ajuda; o painel Detalhamento fica oculto). As janelas do plugin têm o título `RVT RM 1.1 - <comando>`.
3. Rode `Plugins\Instalar_AS_RM.cmd`. Ele instala o AS RM 1.1 no Advance Steel: a aba **AS RM 1.1**, com os botões
   **Painel na viga**, **Corrimão escada** e **Plano do Revit** (painel Guarda-corpo), **Escada marinheiro** e **Chapas do Revit**.
4. Abra o Revit. Na primeira vez ele pergunta se carrega o plugin: responda **Sempre carregar**.

## No Revit (o Revit manda nas posições)

| Passo | Botão | O que faz |
|---|---|---|
| 1 | **Carregar família** | Traz `PAG_Guarda-corpo_Painel` (painel PRJ0001). |
| 2 | — | Lance os painéis com **Selecionar linhas** na borda externa da mesa da viga de borda, com a linha no **topo do piso**. Cada painel tem até 6 m, com folga de 20 entre painéis. A seta dupla escolhe o lado de fora. |
| 3 | **Ajustar pela viga** | Acha a viga embaixo de cada painel (os selecionados ou todos) e ajusta a largura da CH01, o topo da CH01 e o piso. Rode de novo se mudar viga ou piso. |
| 4 | **Corrimão de escada** | Selecione as longarinas (vigas inclinadas). Gera o corrimão PRJ0001 do lado de fora, com as alturas medidas a partir do bocel. Se a escada mudar, rode de novo: o corrimão anterior é substituído. |
| 5 | **Atualizar escadas** | Trocou a viga/longarina ou a escada mudou? Regenera os corrimãos já gerados (CH01, montantes e alturas) pela longarina atual. Sem seleção atualiza todos; com seleção, só os corrimãos ou longarinas escolhidos. Se a longarina foi apagada e desenhada de novo, o corrimão passa para a nova. |
| 6 | **Exportar para o AS** | Grava o plano (`.json`) com painéis, corrimãos de escada, chapas e escadas marinheiro. O diálogo abre na **pasta do projeto `.rvt`** (projeto nunca salvo: Documentos), com o nome `<Título>_plano.json` (29/10/2026; antes abria na pasta do código do plugin). Com painéis **selecionados**, só eles vão no plano e a janela diz "Exportados só os N painéis SELECIONADOS (de M no projeto)"; corrimãos, chapas e marinheiros vão todos. No AS, o **Plano do Revit** substitui o que mudou e remove os corrimãos de escada que não existem mais no Revit. Se algum painel tiver parâmetro sem valor, ou algum corrimão de escada estiver sem longarina ou sem a longarina par, o plano **não é gravado**: aparece a lista do que corrigir e o arquivo anterior fica como estava (21/10/2026). |

Se um comando parar por um erro inesperado, aparece uma janela com o que fazer e o motivo; o Revit desfaz o que o comando
tinha alterado (29/10/2026). Os avisos do Revit durante o comando (ex.: elementos sobrepostos) não interrompem: aparecem no fim
do relatório do comando.

## No Advance Steel (aba AS RM 1.1)

1. Importe a estrutura do Revit (`.smlx`).
2. Clique em **Plano do Revit** (painel Guarda-corpo) e escolha o plano.

O AS gera as peças de fabricação nas mesmas posições do Revit: tubo com curvas, barras, rodapé, balaústres, CH01, parafusos 5/8" e soldas. Cada painel e cada lado de escada vira um conjunto. Rodar de novo substitui o que foi gerado antes.

- **Sem Revit:** **Painel na viga** gera os painéis clicando na viga; **Corrimão escada** gera o corrimão clicando na longarina.
- **IFC:** exporte o IFC do AS (modelo de fabricação) e use **Vincular IFC** no Revit para coordenação.

## Regras (iguais no Revit e no AS)

- **Tubo:** eixo a 1200 do piso. Barras de 493 a 556,5 e de 851,5 a 915. Rodapé de 3 a 206,2.
- **Balaústres:** a 300 da perna e com vão de no máximo 1500.
- **CH01:**
  - 120 enquanto a folga entre o rodapé e a viga ficar entre 0 e 10;
  - fora disso, a largura acompanha a distância da face da viga até a alma, de 5 em 5 mm;
  - em perfil I/W o topo desce para livrar a mesa e o raio.
- **Escada:** tubo a 1200, intermediário a 700 e rodapé com a borda a 50, todos medidos a partir do bocel. Corrimão interno 180 abaixo do tubo, medido perpendicular à escada.

## Chapas de caldeiraria (painel **Caldeiraria** da aba RVT RM 1.1) - 21/10/2026

| Passo | Onde | O que faz |
|---|---|---|
| 1 | Revit: **Família de chapas** | Cria/carrega as famílias `PAG_Chapa_<forma>` (modelo genérico baseado em plano de trabalho; desde 22/10/2026 uma família por forma, cada uma só com os parâmetros da forma - a antiga `PAG_Chapa_Caldeiraria` continua funcionando). Tipos: 070 tronco de cone excêntrico, virola, semi-anel vertical, anel plano, semi-anel plano, disco, transição retangular-redonda, tremonha, cilindro com corte inclinado, curva de gomos, boca de lobo, perfil dobrado (U, L, Z, calha). |
| 2 | Revit | Coloque a peça no plano de trabalho desejado: o **Z da instância é o eixo da peça** (plano vertical = peça deitada). Mude os parâmetros `PAG_*` na instância: a forma (exata) acompanha sozinha. **Exemplos de chapas** coloca um de cada tipo para copiar. |
| 3 | Revit: **Exportar para o AS** | O mesmo plano dos guarda-corpos leva as chapas (tipo, parâmetros, origem e eixos). Parâmetro inválido = plano não gravado, com a lista do que corrigir. |
| 4 | AS: aba **AS RM 1.1 > Chapas do Revit** | Cria as chapas com planificação nativa do AS: virolas/anéis/perfil pela API; cone 070, transição e tremonha pelo comando de chapa cônica; cilindro cortado, gomos e boca de lobo pelo comando de chapa torcida. Rodar de novo substitui as peças da mesma instância do Revit. |
| 5 | AS: **AS RM 1.1 > Detalhar chapas** | Numera (se preciso, peças iguais com a mesma marca), gera o NC (DSTV-DXF) e desenha as **folhas de planificação** por marca: contorno real, linhas de dobra/calandragem, cotas, tabela de coordenadas (cone, transição, tremonha) ou de ordenadas (gomos, cilindro cortado, boca de lobo), carimbo e notas. Publica o PDF e mostra a nota do QA. |

Parâmetros principais: cone `PAG_D1, PAG_D2, PAG_H, PAG_X1, PAG_Y1, PAG_Inclinacao` (0 = topo reto); virola/semi-anel `PAG_Diametro, PAG_Altura, PAG_Abertura, PAG_Ang0`; anel/disco `PAG_De, PAG_Di` (Di = 0 = disco); transição `PAG_A, PAG_B, PAG_Diametro, PAG_H, PAG_X1, PAG_Y1`; tremonha `PAG_A, PAG_B, PAG_A2, PAG_B2, PAG_H, PAG_X1, PAG_Y1`; cilindro cortado `PAG_Diametro, PAG_Altura, PAG_Ang1, PAG_Ang2`; gomos `PAG_Diametro, PAG_Raio, PAG_Abertura, PAG_NGomos`; boca de lobo `PAG_Diametro, PAG_D_Principal, PAG_Altura, PAG_Ang1, PAG_Excentricidade, PAG_Comprimento` (comprimento do tubo principal; > 0 = desenha e cria no AS o tubo principal com o FURO da derivação); perfil `PAG_Perfil` ("lado,ângulo,lado,...", ex. 50,90,200,90,50) e `PAG_Comprimento`. Todos: `PAG_Espessura, PAG_Ref` (medio/interno/externo), `PAG_Material, PAG_Item`.
Furos de tubos (22/10/2026): selecione a chapa e os tubos/bocais que entram nela e clique **Furo na chapa** - grava em `PAG_Furos` o trecho do eixo de cada tubo e o Ø externo + 2 mm (editável). A chapa aparece furada e o AS fura cada faceta (furo oval quando o tubo entra inclinado, sem furar a parede oposta) e cota o furo na planificação.
Forma no Revit (22/10/2026): sólido liso (sem as linhas de calandragem/facetas); o AS continua calandrando e planificando pelos parâmetros.
**Atualizar chapas** (29/10/2026): cada chapa diz quantas partes saíram em sólido, ex. "ok (1 de 1 parte(s) em sólido)". Se uma parte não sai em sólido, ela fica só em superfície (faces), sem volume: a linha vira **AVISO** e o resumo conta quantas chapas estão assim. Confira a peça na vista 3D e os parâmetros.
Edição: clicar na chapa seleciona a instância da família - os parâmetros PAG_* aparecem na paleta Propriedades (são de instância) e a forma é refeita ao mudar qualquer valor.
Referência dos diâmetros (23/10/2026): padrão `PAG_Ref = externo` - os diâmetros (e os lados da transição/tremonha) são da face EXTERNA da chapa; use `interno` ou `medio` na instância se precisar. O AS sempre converte para a linha média na planificação.
Espessura (22/10/2026): as cotas do Revit são da LINHA MÉDIA (PAG_Ref = medio). No AS a virola, o semi-anel, o perfil e o cone ficam com a face média sobre a geometria e planificação = linha média; nas formas do comando nativo (transição, tremonha, cilindro cortado, gomos, boca de lobo) a planificação é a da linha média e a casca 3D do AS fica deslocada meia espessura. A emenda do cone difere das outras geratrizes porque o AS põe a emenda num ponto do cone com geratriz diferente (não é erro de espessura).
