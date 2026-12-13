# Revisão da integração Runtime/App

Revisão somente leitura de `RMV1_Runtime.cs` e `RMV1_App.cs`. Nenhum desses arquivos foi editado por este agente.

## Corrigidos durante a revisão pela raiz

- `Required` chamava `p.MainHandle.Equals` em principais/peças soltas com `MainHandle=null`. A raiz trocou por `string.Equals`.
- `Measure` descartava silenciosamente limites inválidos, podendo presumir espaço livre. Agora bloqueia a aplicação.
- A moldura `HYPERSTEELPAGEFRAME` como BlockReference obstruía a folha inteira. A raiz passou a identificá-la pelo nome exato, preservando o carimbo como obstáculo.
- Comandos da plataforma apontavam para `PAGP_`, apesar de o snapshot registrar `RMV1P_`. Os wrappers agora usam o prefixo isolado.
- `Full`/API eram Session e podiam executar `Editor.Command` fora do contexto de documento. A raiz mudou as ações de geração/API para Modal; o fluxo completo agenda a entrega separada.
- O planejamento de materiais sobrescrevia o pacote já selado. A raiz separou os artefatos de planejamento e promove o pacote após readback válido.

O teste de contrato de integração passou 19/19 verificações depois dessas mudanças. É uma verificação estática de conexão entre botões/rotas/comandos registrados e guards conhecidos; não substitui execução no CAD.

## Pontos a fechar/validar no host

1. **Escopo WholeModel:** o request de materiais ainda usa `p.Active.Handles`, enquanto o plano resolve o inventário atual quando `WholeModel=true`. O cache de handles pode estar antigo. Usar o mesmo escopo efetivo/snapshot do plano; não omitir cópias físicas novas nem expandir seleção manual.
2. **Fixadores/soldas:** o inventário de Runtime inicialmente coleta somente os metais do NativeModel. Sem o inventário auxiliar e suas provas, a pendência dos conjuntos é correta. Não marcar `FastenerInventoryVerified/WeldInventoryVerified` como true sem conferir os objetos nativos e a associação aos conjuntos. `Required` também precisa incluir fixadores conectados por `ConnectedMainHandles` quando forem adicionados ao request.
3. **Adoção e preparação de marcas:** `Generate` chama `Adopt` antes de `FlowRunner.Execute`. Se houver derivados existentes e peças novas sem marca, o Plan de adoção pode bloquear antes de a preparação opcional de marcas ausentes do Execute ocorrer. Organizar a preparação autorizada das ausentes antes dessa validação; preservar toda marca válida e não executar numeração global.
4. **Número real no carimbo:** `Adopt` cria códigos DP/DF/DV no estado sem ler/gravar `DRAWING_NO`. O atalho de reaproveitamento do Execute retorna antes do Stamp. Conferir se o número real do carimbo coincide com o código usado em BOM/índice/emissão; preservar o número existente ou aplicar atualização explicitamente protegida por backup/ledger.
5. **Medição side database:** bloquear limites inválidos é a conduta correta. A inspeção anterior de objetos AS em side database retornou representações vazias com ±1E20. Se isso ocorrer nas folhas, medir os detalhes no documento/contexto nativo. Não voltar a ignorar o objeto como espaço livre.
6. **Diário CAD:** o estado da camada gerenciada detecta origem desconhecida/intervenção manual, mas a execução da escrita precisa de intenção durável antes do renderer e estado de execução/interrupção. Em falha de readback, preservar o backup, o log e os hashes e impedir repetição automática sem reconciliar o que ficou no DWG.

Há ainda um ponto fora de Runtime/App: a cobertura de conjuntos em `EmissionHost.Coverage` foi identificada usando igualdade da string `Assembly`. Isso não comprova a conexão física e pode confundir principais soltos com a mesma marca. Reutilizar a topologia nativa/snapshot já resolvido pela raiz.

## Massa e quantidades

O inventário atual compara `GetWeight(2)/1000` com `Volume*SpecificGravity`, usa somente valores positivos/compatíveis e mantém `UnitMassKg=null` quando a unidade/densidade não confere. Isso é conservador; não foi encontrada massa zero substituindo valor ausente. Exceções de getters nativos ainda precisam produzir pendência identificável por handle, em vez de ocultar qual peça falhou.

O adaptador conta handles físicos distintos e usa a quantidade nativa apenas em padrões de fixadores. Um caso puro adicional com duas chapas de ITEM `TQ2`, dois handles e um único detalhe/registro de marca resultou em QTD 2, preservando a marca e os handles. Esse caso é uma fixture de integração; não afirma que o inventário real do arquivo `TQ STEEL 2.dwg` tenha somente duas peças.

Após incluir o caso TQ2, `test-materials.ps1` passou 45 verificações. Evidências: `tests/test-materials-output/test-materials-result.json` e `tests/test-materials-output/integration/test-materials-integration-result.json`.
