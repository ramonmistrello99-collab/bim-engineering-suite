# Como trabalhar com o MCP do AS RM 2.0 (ler antes de revisar ou alterar)

## O que este MCP é
- Uma porta da IA para o Advance Steel 2027 aberto na máquina, com o plugin AS RM 2.0 da BIM Engineering Suite.
- As ferramentas do **plugin** rodam dentro do AS, no fio principal, uma por vez, só quando o AS está livre (sem comando
  em andamento, sem janela aberta, sem a execução do fluxo de pranchas). Se o AS estiver ocupado, o pedido espera na fila
  e, se não ficar livre a tempo, volta com "nada foi feito".
- As ferramentas do **servidor** (PDFs, imagens e textos das folhas, conferência de qualidade) não tocam no AS.

## Regras que valem sempre
1. **O AS é compartilhado** com o usuário e, às vezes, com outras sessões do Claude. Nenhuma ferramenta fecha desenhos, mexe
   na tela, no mouse ou no teclado. A ÚNICA que troca o documento ativo é `abrir_modelo` (abre o DWG pelo caminho, ou só o
   ativa se já estiver aberto): use-a quando o trabalho pedido é naquele modelo, em vez de pedir ao usuário para abrir; ela
   recusa com a execução do fluxo em andamento e não fecha nada. Não troque de modelo no meio do trabalho de outra sessão.
2. **Leitura primeiro.** Entenda com `estado`, `resumo_modelo`, `listar_pecas`, `objeto`, `folhas` e as imagens antes de propor
   qualquer mudança. Toda afirmação de revisão deve vir de um valor lido (handle, caixa em mm, texto da folha), não de suposição.
3. **Alteração só com o usuário de acordo e com o modelo salvo** (`csharp_escrita` recusa modelo com alterações não salvas: o
   arquivo salvo é o ponto de volta). Teste a ideia antes com `csharp_leitura` (tudo é desfeito no fim) e confira depois com
   `objeto` / `imagem_do_modelo`.
4. **Depois de mexer na geometria do modelo**, confira também um desenho de CONJUNTO ou o arranjo geral, não só a folha da peça:
   já houve caso de peça movida para a origem que só apareceu no conjunto (PolyBeam: use `GetPolyline(true)`, coordenadas do
   mundo; sem argumento devolve coordenadas locais).
5. **Unidades:** mm e kg. Folhas: mm do papel, origem no canto INFERIOR esquerdo (A1 BIM Engineering Suite = 841 x 594).
6. **Interferência entre peças:** rode `interferencias` antes de emitir e depois de qualquer mudança de geometria (corte,
   peça movida ou trocada). Ela acusa pares de vigas retas/chapas planas cujos sólidos entram um no outro (peça soldada ou
   parafusada que só encosta não conta). O volume é APROXIMADO (amostragem); o que vale é a caixa em mm: a menor dimensão é
   quanto uma peça entra na outra. Encosto mais fino que `espessura_min_mm` (1,0) fica só na contagem
   `encostos_finos_ignorados`. Viga curva, poliviga, chapa dobrada e parafuso ficam fora (`fora_da_conferencia`).
7. **Corte de ponta de viga:** `cortar_peca` troca o corte reto da ponta (`ini`/`fim`) por um plano (ponto + normal, mundo).
   Sempre `simular: true` primeiro (nada é gravado; devolve antes/depois e a conferência do plano no sólido), mostre ao
   usuário, e só então grave. Depois: `interferencias` com os handles da peça e das vizinhas, e `fluxo_executar refazer`.

## Handles
- `listar_pecas`, `conjuntos` e `resumo_modelo` usam o handle do **AS** (FilerObject.Handle).
- O usuário vê no AutoCAD (LIST, propriedades) o handle da **entidade**, que costuma ser o do AS + 1 (não sempre: peça copiada).
- `objeto` e `imagem_do_modelo` aceitam os dois.

## Ordem de trabalho recomendada
1. `sessoes` → `estado` (modelo, salvo, livre, perfil do fluxo).
2. Modelo: `resumo_modelo` (alertas) → `conjuntos` → `listar_pecas` com filtros → `objeto` nas suspeitas → `imagem_do_modelo`
   (vista + handles para isolar).
3. Folhas: `folhas` (desatualizadas? numeração em dia?) → `pdfs_do_modelo` (PDF mais novo; avisa se é mais antigo que o DWG)
   → `conferir_folhas` (nota e problemas com caixa em mm) → `imagem_da_folha` (inteira, depois `regiao` = caixa do problema com
   folga) → `texto_da_folha` para ler números exatos.
4. Fluxo de pranchas da plataforma (só com o usuário de acordo; demora de 5 a 40 min):
   `fluxo_preparar` (o que falta; `copiar_cadastro_de` para uma cópia/novo modelo da mesma obra) → `salvar_modelo` se o modelo
   estiver sujo → `fluxo_executar` (completo, gerar, refazer, materiais, entregar, tags, refinar, retomar) → `fluxo_job` até
   `completed_for_review` ou `failed` (responde mesmo com o AS ocupado) → leia `<trabalho>\conferencia.txt`, a nota em
   `<trabalho>\qualidade\qa.json` e o `Relatorio_Revisao_Claude.md` da pasta Automacao_<modelo> → revise as folhas (PDF) com
   `conferir_folhas`/`imagem_da_folha`. A etapa final abre a janela "Revisão da IA" para o usuário aceitar os ajustes (até 30 min).
   `fluxo_plano`/`fluxo_verificar` valem para os perfis de equipamento (tanque, chute, estrutura).
   - **Modelo mudou depois das folhas prontas** (peça apagada, corte/furo alterado): `gerar` e `completo` NÃO redesenham folha que
     já existe (o detalhe da peça apagada continua lá, com `pecas: []` em `folhas`). Use `refazer`: redesenha as folhas de peças
     e de conjuntos e trata tudo de novo. Antes: tire da pasta `DSTV\NC` os arquivos da marca que deixou de existir, libere as
     folhas protegidas (`folha_liberar`, com o usuário de acordo) e avise o usuário para NÃO usar o AS durante a execução (um
     comando aberto, até girar a vista, faz a etapa nativa falhar sem mensagem clara). Depois confira um desenho de CONJUNTO.
   - Lista/pesos com material ou peça antiga depois de mudar o modelo: o quadro vem de `<trabalho>\quadros_as.json`; renomeie-o
     antes de `materiais` para ser remontado do modelo.
   - **Só algumas etapas** (ex.: corrigiu uma nota e quer só `notas,pdf`; ou `tabelas,pdf,excel,conferir`): `fluxo_etapas`
     com a lista, na ordem em que devem rodar. É a mesma execução do `fluxo_executar` (acompanhe com `fluxo_job`). Não aceita
     o que muda o modelo, redesenha folha ou entrega (refazer_*, fabricar, numerar, projeto, entrega...): para isso existem
     `refazer`, `completo` e `entregar`. Etapa desligada em Perfil e opções não roda (volta em `desligadas_nas_opcoes`).
   - **Publicar a entrega na pasta de emissão** (com o usuário de acordo): `publicar_entrega` com `simular: true` (mostra o
     que entra, o que é trocado e o que SAI da emissão, e a conferência: páginas do caderno, pesos totais lidos do PDF, nº de
     NC/DXF) e depois sem `simular`. Faz backup da emissão atual numa pasta irmã datada (uma vez por dia) e espelha a entrega;
     `copias` leva arquivos da entrega para outros lugares (PDF do caderno na raiz do projeto, por exemplo).
5. Faltou dado: `csharp_leitura` (API .NET do AS/AutoCAD; descarte com `using` todo objeto aberto por `DatabaseManager.Open`).

## Cuidados conhecidos da API do AS (aprendidos no host; o plugin já segue)
- Todo `FilerObject` aberto deve ser descartado DENTRO do `DocumentAccess`; nunca deixe para o coletor de lixo.
- Documentos derivados (folhas): listar e usar dentro de UM `DocumentAccess(null,false)` terminado com `DiscardAllChanges()`.
  Os wrappers de `GetInfo()`/`GetDerivedObjects()` pertencem ao AS: não descarte (use `GC.SuppressFinalize`). Nunca force
  `GC.Collect()` depois de fechar um acesso.
- Objetos do AS numa folha lida em banco lateral (`ReadDwgFile`) não têm extensão geométrica: para medir a folha use o PDF.
- Cotas do AS (AstDimLineRepr) só aceitam mover/apagar; a posição do texto não é exposta.
- `Beam.SetXRotation` é cumulativo. Furo que não corta em tubo: confira o PERFIL (mapeamento GTCMapping), não a importação.

## Onde está o código
- Plugin 2.0: `Plugins\AS_RM2` (leia `CLAUDE.md` e só a seção do módulo em `MODULOS.md`). O MCP: `src\Mcp` e `mcp\`.
- Plugin 1.1 consolidado (não mexer sem pedido): `Plugins\AS_RM`.
- Regras partilhadas AS × Revit (NR-12 do marinheiro, guarda-corpo, furos): `Plugins\Comum` — o código é a fonte da verdade.
- Registro de tudo o que a IA pediu: `%LOCALAPPDATA%\R.M.V1\MCP\auditoria.jsonl`; trechos C#: `...\MCP\codigo\`.
