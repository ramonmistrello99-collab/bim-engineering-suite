# BIM Engineering Suite — Detalhamento no Revit 2025

**Prévia v5 preparada em 19/10/2026:** comando Atualizar projeto, com escopo persistente, arranjo básico e pacotes de preparação para Robot/Advance Steel. Consulte [Fluxo automático P02](../../Integração_Revit_AdvanceSteel/FLUXO_AUTOMATICO.md). Compilada e com 18 verificações de regras aprovadas; **não instalada nem executada em RVT** nesta revisão. A instalação existente v4_2 permanece.

Na prévia, o comando opcional chama-se **Detalhar chapas** e usa a seleção ou o equipamento salvo. A operação em todo o projeto descrita abaixo pertence ao histórico v4_2, não ao novo comando de fluxo.

Módulo nativo complementar à aba BIM Engineering Suite. Os comandos de guarda-corpo existentes são preservados. O mesmo núcleo C# pode ser chamado pelos botões ou pelo MCP, sem navegação pela interface.

## Histórico da operação v4_2

1. Preencha **MARCA PLACAS CONEX.** em cada chapa, por exemplo `01`, `02`, `03`. O parâmetro padrão Marca é usado apenas se o parâmetro do projeto não existir.
2. Clique em **Gerar detalhes**, na aba BIM Engineering Suite. Não é necessário abrir cortes nem selecionar peças.
3. Confira as folhas com prefixo **PAG-** e o relatório `APOIO DETALHAMENTO/AUTO/ultima-geracao.json`.

O gerador lê as chapas nomeadas, identifica repetições, escolhe a orientação pelas faces, isola a peça, cria vistas principal/secundária (sem isométricas), calcula as escalas, cria cotas válidas e distribui os detalhes em até **3 folhas A1** com o carimbo já usado no projeto. Furos circulares recebem identificações H01, H02... e uma tabela de coordenadas em milímetros referida à marca 0 da vista principal.

Peças idênticas com o mesmo ITEM compartilham o detalhe e a quantidade. Se a mesma identificação aparecer em geometrias diferentes, são geradas variantes V1, V2...; o ITEM original do modelo não é alterado. O relatório aponta divergências de material, descrição e espessura. Peças calandradas recebem suas vistas, mas o desenvolvimento e recortes da superfície ficam explicitamente pendentes quando não houver regra específica validada.

Para atualizar, execute o mesmo comando: folhas com a mesma origem e impressão geométrica são reaproveitadas. O lote compacto de propriedade do gerador é reconstruído se o modelo mudar; as folhas automáticas antigas com uma folha por ITEM são substituídas. A atualização é atômica: se falhar, o lote anterior permanece. Não coloque vistas manuais nessas folhas; o gerador recusa a substituição se encontrar uma vista manual nelas. As pranchas anteriores do projeto não são substituídas.

O botão funciona localmente por regras geométricas. A IA neste chat pode acionar a mesma API por MCP, analisar as imagens geradas e corrigir o resultado. O plugin não contém uma IA embutida e não envia o projeto a um serviço externo.

O gerador automático cota referências dos contornos 2D extraídos. As cotas desse contorno se atualizam ao executar novamente Gerar detalhes; o comando opcional Cotar seleção continua usando faces nativas do modelo. As cotas automáticas têm precisão de exibição de 0,1 mm e os estilos originais do projeto são preservados. A rotina confere os valores depois de a transação ser concluída e reverte o pacote se alguma medida mudar. Tolerâncias, soldas e critérios de fabricação não informados não são inventados.

## Comandos do painel Detalhamento

- **Gerar detalhes:** executa o fluxo automático acima. Os comandos a seguir são ajustes opcionais.
- **Como usar:** abre a ajuda do fluxo automático no próprio Revit. Todos os comandos têm ícones e dicas de uso.
- **Conferir folha:** na folha ativa, lista vistas, escalas e quantidade de cotas. É uma consulta de presença, não uma validação completa de fabricação.
- **Alinhar títulos:** selecione duas ou mais viewports na mesma linha da folha. Alinha a base dos títulos e a margem esquerda de cada título com a própria vista. Não reposiciona a vista nem altera a escala. Há Desfazer.
- **Enquadrar seleção:** em planta, corte ou elevação, selecione as peças. Ajusta o recorte ao conjunto com margem de 5 mm no papel. Não isola automaticamente outras peças que estejam no mesmo recorte.
- **Cotar seleção:** em uma vista do modelo, selecione até 25 peças. Cria as cotas gerais horizontal e vertical pelas faces planas paralelas aos eixos da vista. Usa o estilo `Linear com centro - 2mm`, quando disponível. Confere a medida após regeneração. Uma cota existente na mesma direção referenciando a peça é preservada; confira se ela atende ao detalhe.

Cotas de furos, raios, soldas e planificações têm regras próprias e não são geradas por este comando. Faces inclinadas em relação à vista podem não oferecer um par de referências adequado. O comando informa as direções sem referências e reverte a transação se surgir um novo aviso/erro.

## Teste no tanque — 19/10/2026

- Documento: TANQUE DE AQUECIMENTO E BAG DE CARVÃO - REV00.
- Vista duplicada: `PAG - TESTE API - ITEM 06`, id 4185242, escala 1:5.
- Chapa id 4182203; ITEM 06 no parâmetro `MARCA PLACAS CONEX.`.
- Cotas associativas: 218,959411932 mm e 99,600000000 mm; o estilo do projeto exibe 219 e 100 mm.
- Cada cota tem duas referências às faces da chapa. A chapa foi isolada somente na vista de teste. As pranchas originais não receberam essas cotas.
- Imagem conferida: `1004 - Eluição/TANQUE DE INOX - CARVÃO/APOIO DETALHAMENTO/teste-api-item06-final.png`.

## Compilação e instalação

Execute `build-detalhamento.ps1` no PowerShell 7. A compilação usa o Roslyn do próprio PowerShell e as DLLs da instalação do Revit, sem Visual Studio. Os fontes são `PAG_Detalhamento.cs` e `PAG_DetalhamentoAuto.cs`. O nome versionado da saída é definido por AssemblyName no script.

Na prévia v5, a compilação também inclui `PAG_FluxoCore.cs` e `PAG_FluxoProjeto.cs`, com saída padrão `PAG_Detalhamento_2025_v5_0_PREVIA.dll`. O instalador mantém v4_2 como padrão e aceita `-DllName` explícito para outra versão; não foi executado nesta revisão. `test-fluxo.ps1` verifica os contratos sem carregar o Revit. A prévia deve passar pelo piloto em cópia antes de substituir a versão operacional.

Execute `Instalar_Detalhamento_Revit.ps1` para copiar o módulo para `PAG_Gold` e registrar `PAG_Detalhamento.addin`. Para substituir uma versão já carregada, feche o Revit antes. A primeira instalação é independente do arquivo `PAG_RevitTools.dll` existente.

## API pública para MCP

Namespace: `PAGold.RevitTools.Detalhamento`.

`Operations.Audit(Document, long viewId)`; `Operations.AlignTitles(Document, long[] viewportIds)`; `Operations.Crop(Document, long viewId, long[] elementIds)`; `Operations.PreviewDimensions(Document, long viewId, long[] elementIds)`; `Operations.Dimension(Document, long viewId, long[] elementIds)`.

Os métodos de alteração gerenciam suas próprias transações. Não os chame dentro de outra Transaction aberta. O retorno Report contém somente contagens, ids e mensagens. Não serialize objetos nativos de geometria do Revit pelo MCP.

`AutoDetails.Generate(Document, long[] onlyElementIds = null, bool force = false)` executa a geração completa. Os ids são opcionais para testes controlados; a interface usa todas as chapas nomeadas. O retorno AutoReport contém apenas dados simples. `force` permite reconstruir um pacote gerado, mesmo sem mudanças na geometria.

Na prévia v5, `ProjectFlow.Update(Document, long[] rootElementIds = null, bool generatePlateDetails = false)` prepara o arranjo básico e os dados. Sem ids, exige o último escopo salvo; não usa o projeto inteiro como alternativa. `ProjectFlow.PlateScope(Document, long[] selectedIds = null)` resolve apenas as chapas do equipamento/seleção. O botão Detalhar chapas usa esse escopo. Os métodos gerenciam suas transações, exigem execução autorizada no documento correto e não devem ser usados para contornar incidentes ou bloqueios do host. A geração individual de chapas é desativada por padrão no comando principal.

### Restrição observada no Revit 2025.5

Não usar `Edge.GetEndPointReference` nas chapas nativas de fabricação de aço. A chamada encerrou o processo com AccessViolation no teste de 19/10/2026 (registro Windows Application 1026, 16:30:58). O gerador corrigido utiliza faces referenciáveis ou DetailCurves próprias com referências de pontos/arcos do contorno extraído. Testes do gerador devem ser feitos primeiro em uma cópia do projeto, em sessão separada.

## Identificação para Advance Steel

O ITEM da tabela `LISTA DE MATERIAL (CHAPAS)` vem de `MARCA PLACAS CONEX.` (parâmetro 3928395 neste projeto). Preserve texto e zeros à esquerda: `06`, `07`, `08`.

Use a identidade de cada instância, não o ITEM, para vincular exportações: várias instâncias podem compartilhar o mesmo ITEM. O levantamento de 29 chapas e sua relação Revit UniqueId / IfcGUID / ITEM está em `APOIO DETALHAMENTO/chapas-identificacao-AS.json` e `.csv`.

A conversão e a numeração no Advance Steel ainda não foram executadas. Antes de automatizar a numeração, compare geometria, material e espessura das instâncias com o mesmo ITEM. O levantamento inicial mostrou divergências de identificação. Na conferência atual existem variantes de geometria nos ITEM 14 e 15; as identificações atuais são preservadas. Diferenças entre descrição e dados físicos são indicadas para revisão.

A Autodesk recomenda SMLX para Revit → Advance Steel e documenta transferência de chapas/chapas dobradas. IFC exige teste da representação geométrica e do esquema compatível. Não há garantia de que um sólido IFC arbitrário se torne uma chapa de fabricação utilizável.

Fontes: [transferência de chapas](https://help.autodesk.com/cloudhelp/2023/ENU/Revit-StructEng/files/GUID-912942CC-9126-4135-B098-0ABE912A5F27.htm), [limitações de importação IFC](https://www.autodesk.com/support/technical/article/caas/sfdcarticles/sfdcarticles/IFC-import-to-Advance-Steel-results-in-an-empty-model.html).

## Lote compacto - 19/10/2026

Versão PAG_Detalhamento_2025_v4_2. Solicitação atendida: sem isométricas e no máximo três pranchas de detalhamento. Neste tanque, as 29 chapas nomeadas foram agrupadas em 17 detalhes, com 34 vistas principal/lateral e 110 cotas nas folhas PAG-D01, PAG-D02 e PAG-D03. A chapa com 51 furos ocupa duas posições da grade; as demais ocupam uma. O carimbo A1 e as folhas originais 01 e 02 permanecem.

Escalas usam denominadores usuais, com redução adicional para caber na célula. As anotações e dimensões mantêm seu tamanho no papel. A vista principal de chapas planas exibe o contorno 2D extraído da geometria 3D, inclusive quando a visualização nativa da chapa não aparece em um corte. O comando não cria vistas isométricas.

A versão anterior de uma folha por ITEM é migrada para o lote compacto somente quando as folhas têm a identificação de propriedade do gerador. Vistas manuais colocadas nessas folhas impedem a substituição. A geração e a conferência dos valores depois do Commit integram um TransactionGroup único; se houver erro, o lote anterior permanece.

No projeto principal, o MCP retornou REVIT_MODEL_BLOCKED: incidente aberto de recuperação do host às 16h34 de 19/10/2026, com resultado desconhecido. O registro foi consultado e não foi aceito, abandonado nem alterado automaticamente. A cópia detalhada é entregue em arquivo separado; a aplicação ao arquivo principal aguarda a resolução do incidente pelo usuário em History > Issues.
