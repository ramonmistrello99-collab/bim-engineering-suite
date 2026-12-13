# Emissão isolada R.M.V1

Esta ponte prepara e verifica a entrega dos desenhos selecionados. Os desenhos são criados ou aproveitados pelo Flow do R.M.V1 antes desta etapa. A emissão exige a conferência de materiais concluída; não cria chapas, ligações, numeração ou NC.

## Integração no plugin

`Runtime.Deliver(python)` gera o contrato e chama `RMV1.EmissionHost.Execute(configPath, pythonPath)`. O executor usa o documento ativo do Advance Steel, identificado por caminho, GUID, arquivo salvo sem alterações e SHA-256. A configuração deve ser a própria `modelo.dwg.rmv1.fluxo.json`, no mesmo modelo e perfil.

O executor realiza, nessa ordem:

1. `python -I -X utf8 emissao_rmv1.py verificar-dependencias`.
2. `preparar --config arquivo.json`, criando uma pasta de execução nova.
3. `EmissionHost.ExecuteRequest(run/host-request.json)` na própria sessão vinculada. Os métodos chamados diretamente são `RMV1.Base.Desenho.Desenhista.Publicar` e `ExportarAutoCAD`.
4. `finalizar --run pasta`, somente após recibos nativos válidos.

Também é possível separar as etapas com `Emitir_RMV1.ps1 -Modo preparar -Config ...` e `-Modo finalizar -Run ...`. Os scripts nunca enviam comandos para uma sessão CAD e não usam COM ou teclado. A etapa nativa precisa ser executada pelo plugin carregado no modelo correto.

## Entradas obrigatórias

Contrato `rmv1.emission.config`, versão 1:

- `mode: hybrid_emission_only`, `globalNumberingAllowed: false`, `fabricationGenerationAllowed: false`.
- `modelPath`, `modelGuid`, `profile`, `detailsRoot`, `outputRoot`.
- `projectCode`, `projectName`, `revision`, `issueType` (A a H).
- `sheets`: seleção explícita de `{sourceDwg, code, title, kind}`. Os códigos são únicos e as origens precisam estar dentro de `detailsRoot`. O modelo não pode aparecer como prancha.
- `maximumPlateSheets` controla a quantidade de pranchas de chapas, normalmente 3.
- `materialsJson`, ou `materialsEvidence: {path, sha256}`, gerado pelo módulo R.M.V1 de materiais. Deve ter `ReadyForEmission`, `ReadbackVerified` e provas válidas, sem erros ou pendências.
- `profileConfigPath` é opcional; o padrão é `modelPath + '.rmv1.fluxo.json'`. O escopo vem desse perfil. Se `scope` for informado, deve coincidir com ele.

A validação nativa usa `NativeModel.Read`, `FlowPolicy.Plan` e `FlowPolicy.CoverageIssues`. Conjuntos vêm dos vínculos físicos kInShop resolvidos pelo Flow. Marcas de texto iguais não criam vínculo. O estado de numeração é uma conferência adicional; não substitui a cobertura dos detalhes.

## Proteção de arquivos

As origens recebem SHA-256 e ficam protegidas durante a execução. A cópia nativa entregue permanece idêntica à origem. O publicador recebe outras cópias em `run/working/native`, porque o método legado pode alterar `IMAGEFRAME`. Nenhum método recebe a prancha original para publicação/exportação. As rotinas legadas completas de PowerShell não são executadas.

Cada job contém spec, SHA, fontes permitidas e saídas obrigatórias. O host grava recibos com hashes, prova de materiais e resultado de leitura do DWG exportado. O DWG AutoCAD é reaberto em um banco lateral somente leitura: deve conter entidades, zero proxies e zero entidades AS. O PDF deve ter a quantidade exata de páginas, formato configurado, texto e marcador de página que comprove o código de cada prancha.

Uma execução inconclusiva ou falha não é repetida automaticamente. Um pacote já concluído e intacto pode ser verificado novamente sem regravação. Arquivos alheios dentro da pasta do pacote bloqueiam sua conclusão.

## Produtos e limites

A pasta nova contém PDF avulso e caderno, DWG nativo, DWG AutoCAD, Excel, lista de materiais CSV/JSON, LD/GRD PDF/HTML e relatório de cobertura. O Excel conserva ITEM como texto, inclusive zeros à esquerda, e utiliza as quantidades e massas do inventário nativo conferido.

NC/DXF são copiados somente quando existentes e declarados em `existingFabricationFiles`. Cada registro exige `kind` (`nc` ou `dxf`), `path`, `item` textual, `sha256`, `sourceModelSha256` e `nativeValidationState: current`. A seleção precisa pertencer ao escopo conferido. O cabeçalho NC deve confirmar ITEM e quantidade; massa não é inferida desse cabeçalho. Não há enumeração indiscriminada de pastas, geração NC ou renumeração. Produtos ausentes aparecem em `missingFabricationProducts`.

`ARTIFACTS_VERIFIED_REQUIRES_TECHNICAL_AND_VISUAL_REVIEW` confirma os artefatos e suas provas. A revisão técnica, visual, estrutural e a aprovação de fabricação continuam explícitas e não são falsificadas pelo programa. `AWAITING_NATIVE_RESULTS` significa que o plugin ainda não forneceu os recibos. `BLOCKED_*` identifica resultados incompletos ou inválidos.

## Dependências e ensaios

`../dependencias.json` registra o executável Python e os pacotes `pypdf`, `openpyxl` e `reportlab`. O instalador deve distribuir `emissao_rmv1.py`, `Emitir_RMV1.ps1` e `dependencias.json` junto ao R.M.V1. A pasta `base_legado` guarda referências com manifesto SHA e extensão `.reference.txt`; não é código de execução.

`test_emissao_rmv1.py`: 19 testes offline aprovados, incluindo proteção de origens, seleção de três pranchas, ITEM 006/06 distintos, prova de materiais obrigatória, rejeição de proxies, cobertura incompleta, sessão errada no recibo e repetição sem regravação. Os DWGs e recibos dos testes são simulados e não comprovam emissão pelo Advance Steel.

`test-emission-host-compile.ps1` verifica as assinaturas com as referências locais AutoCAD/AS2027 e o núcleo Flow real. Há stubs que lançam exceção para os exportadores e adaptadores nativos. Sua DLL é SOMENTE compilação de teste, deve ser excluída do instalador e nunca carregada no CAD. O build integral do plugin e os ensaios de publicação/readback em cópia são necessários para validar a integração nativa.

O GRD sintético foi renderizado e inspecionado: texto legível, tabela sem cortes e três documentos visíveis. Os artefatos em `test-output` e `__pycache__` também devem ser excluídos do instalador e de entregas reais.
