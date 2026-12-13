# Materiais do R.M.V1

O adaptador `RMV1.Materials.MaterialsAdapter` recebe dados nativos já coletados pela raiz. Não abre CAD, altera numeração, exige NC, troca material ou escolhe nomes de peças. O único renderer previsto é o legado compilado como `RMV1.Base.Desenho.Desenhista.DesenharTabelas`.

## Contrato de entrada

`Build(MaterialsRequest)` recebe perfil, caminho/fingerprint/SHA256 do modelo salvo, inventário de instâncias, handles autorizados, cobertura exigida por `(Handle, GroupKind)` e folhas com registros nativos `MainMarks/SingleMarks`. Cada folha precisa de hash do arquivo, prova de medição, área reservada e caixas ocupadas reais.

`MaterialInstance` conserva o ITEM e contém nome/perfil/material nativos, assinatura geométrica, dimensões e `UnitMassKg`. Massa desconhecida é `null`. Material desconhecido é `null`; não se presume aço inox 304/316 ou A36. Nome ausente permanece vazio com aviso. Chapas usam dimensões nativas; a representação `t x L` é dimensional e não cria um nome de peça.

Um handle de chapa/viga representa uma peça física. Para `Kind=parafuso/chumbador/fixador`, `PhysicalQuantity` contém a quantidade nativa do padrão. `ConnectedMainHandles` permite ligar um padrão a vários conjuntos, sem contar o mesmo padrão duas vezes na mesma folha. `UnitMassKg` é por unidade de fixador/conjunto de fixação, nunca a massa total do padrão. Se esse significado/unidade não foi conferido, deixar `null`.

Para conjuntos, a lista inclui cada peça principal física da marca e seus componentes pelo handle principal. Componentes fora do escopo bloqueiam o conjunto parcial. A lista externa deduplica handles presentes tanto em montagem quanto em folha de peça. ITEM com geometria/material/perfil/massa divergentes bloqueia a emissão; o adaptador não escolhe uma variante arbitrária.

O inventário auxiliar deve declarar `FastenerInventoryVerified`, `WeldInventoryVerified`, `ConnectionInventoryFingerprint` e `UnmappedConnectionHandles`. Sem essas provas, conjuntos recebem pendências explícitas de fixadores/soldas. Soldas não são transformadas em peças ou massa de consumível inventada. A lista de materiais não certifica o dimensionamento de ligações.

## Renderização e conferência

1. Chamar `Build`; salvar `WriteOutputs(package,directory)`. São gerados JSON de evidências, CSV global, CSV por folha e `materiais-tabelas.json`.
2. `CanDraw=true` permite preparar a tabela. Chamar o renderer legado com o JSON e **somente a camada `RMV1-LISTA`**. Fazer backups e ledger na raiz antes de escrever DWGs.
3. Salvar os DWGs. Coletar uma `MaterialTableReadback` por folha: caminho, SHA256 pós gravação, camada, número de tabelas gerenciadas, limites reais e todas as células (8 colunas; título/cabeçalho/dados/rodapé).
4. Chamar `SealVerifiedReadback(package,readback,currentModelSha256)`. A função verifica o conteúdo, quantidades, especificações, massas, posição e estrutura; somente depois troca os hashes de entrada pelos hashes reais de saída e recompõe a prova.
5. Para emissão, exigir `VerifyForEmission(package,profile,currentModelSha256,currentSheetSetHash)`. `CanDraw` sozinho não libera PDF de fabricação.

`RequireMass=false` permite lista de revisão/CSV com células vazias e rodapé `MASSA PENDENTE`. A massa ausente permanece em `EmissionPending`, e `ReadyForEmission=false` mesmo se o readback da tabela conferir. `RequireMass=true` também bloqueia o preparo da tabela.

A tabela é um resultado regenerável do inventário nativo; **não é um objeto BOM associativo do AS**. A propriedade `RequiresRegenerationAfterModelChange=true` e as provas por SHA256 impedem tratar um snapshot antigo como atualizado. O adaptador não explode nem apaga objetos AS. Uma lista existente em outra camada ou uma BOM nativa conta como área ocupada.

O formato gerado usa `arquivo/x0/ytopo/tabelas`, com `titulo/colunas[{nome,larg,al}]/linhas[{cel}]/rodape`, conforme o renderer herdado. Alturas são as do padrão anterior: título 7 mm, cabeçalho 9 mm, linha 4,5 mm e rodapé 5,5 mm. Só a tabela anterior da camada própria pode ser substituída.

## Falta de área e folhas BM

Se a tabela não cabe ou colide com detalhes/cotas/carimbo/lista existente, nenhum pedido de desenho é liberado. O pacote oferece `DedicatedListPlans` com códigos propostos `BM-001...`, referências às folhas originais e lotes de até 100 linhas. Isso é uma rota de criação, não uma folha fictícia: a raiz deve criar a BM a partir de protótipo aprovado, medi-la e validar sua tabela. CSVs continuam disponíveis para conferência. Não se reduz cota/texto artificialmente para caber a BOM.

## Provas e API pública

- `ComputeSheetSetHash(IEnumerable<MaterialSheet>)`: hash estável de arquivo normalizado, código, grupo e SHA256; usar esta função na ponte para evitar fórmulas diferentes.
- `VerifyProof(package)`: verifica o snapshot contra alterações após a conferência.
- `VerifyReadback(...)`: comparação pura, sem alterar o pacote.
- `SealVerifiedReadback(...)`: selagem pura após readback válido, com hashes pós renderização.
- `VerifyForEmission(...)`: exige perfil/modelo/folhas atuais, readback válido e nenhuma pendência.
- `WriteOutputs(...)`: artefatos de materiais sem dependências externas.

## APIs nativas identificadas para a coleta da raiz

Metadados das DLLs AS 2027 locais confirmam:

- `AtomicElement.Volume`, `SpecificGravity`, `Denotation` e `GetName(out int alternativSearched)`.
- `Beam.Runname`, `ProfName`, `ProfSectionName`, `SysLength`, `GetLength()`, `GetWeight(int code)` e `GetWeightPerMeter()`.
- `PlateBase.Length`, `Width`, `Thickness`, `GetPhysLengthAndWidth(out double,out double)`, `GetWeight()` e `GetWeight(int code)`.
- O inventário anterior expõe `ScrewBoltPattern.NumberOfScrews`; `GetWeight()` para padrões de parafusos e chumbadores consta nas [alterações oficiais da API 2020](https://help.autodesk.com/cloudhelp/2020/FRA/AdvSteel-Developers/files/GUID-309B2ACB-5CD4-4B91-98B7-D00F2026BBD7.htm).

As assinaturas não comprovam a unidade de massa. Há [experimento publicado por usuário da API](https://forums.autodesk.com/t5/advance-steel-forum/obtain-beam-s-and-plate-s-exact-weight-advance-steel-api/td-p/8627252) que identifica gramas em `GetWeight(code)` e peso exato em `code=2`; isso deve ser validado no piloto antes de converter a kg. O adaptador recebe apenas `UnitMassKg` conferido. Não usa densidade fixa de aço nem catálogo de fixadores da plataforma.

## Validação

Executar `pwsh -NoProfile -File tests/test-materials.ps1`. O teste compila somente o adaptador e seus cenários puros em .NET 10, sem carregar CAD. Os casos verificam instâncias/quantidades reais, fixadores compartilhados, pendências de soldas, falta de material/massa, cobertura, conflitos de ITEM, colisões, formato legado, readback adulterado, hashes e emissão de snapshot obsoleto. A validação nativa das tabelas é uma etapa separada da raiz.
