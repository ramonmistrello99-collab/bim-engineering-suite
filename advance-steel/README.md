# R.M.V1

R.M.V1 **0.1.5**, para Advance Steel 2027/.NET10. Instalação independente dos plugins BIM Engineering Suite existentes.

## Consolidação 0.1.5

- **Gerar pranchas, Lista de materiais, Verificar, Entregar e Fluxo completo** usam o mesmo executor no perfil Plataforma e guarda-corpo. Fluxo completo termina na preparação e conferência da entrega.
- **Andamento** mostra etapa, tempo, resultado e pasta final. Cancelar aguarda o término da etapa; Retomar verifica o DWG, GUID, cadastro, opções e revisão. Fabricação/alteração nativa sem resultado confirmado exige reconciliação; não é repetida automaticamente.
- **Perfil e opções → Etapas da plataforma** permite desligar arranjo, elevações, bases, tabelas, anotações, cotas, QA, PDF, DWG, NC e compactação. Uma ação explícita de materiais/entrega mantém seus artefatos obrigatórios. Os filtros individuais de chapas/vigas dos equipamentos continuam separados.
- **Completar ITEM** atende cada perfil e preserva marcas válidas. **Atualizar tags** atualiza anotações de montagem da plataforma; não renumera peças.
- A entrega inclui obrigatoriamente a planilha atual, caderno, avulsos, desenhos nativos, modelo, relatórios e LD/GRD; NC/DXF quando habilitados e disponíveis. Cada execução cria uma entrega identificada. A pasta final só é promovida após verificar hashes, preservação de marcas/geometria e leitura das oito folhas (ou do conjunto atual). Entregas anteriores permanecem preservadas.
- A revisão geométrica nativa confere vistas, cotas e anotações sem alterar arquivos ou escalas. O rearranjo anterior continua ativo para folhas novas e preserva o acabamento das existentes. O limite de folhas de chapas continua obrigatório: excedê-lo requer ajustar o processo nativo; esta versão não reduz a escala de desenhos acabados nem promete compactação de qualquer tanque em três folhas.
- Python, Node e bibliotecas pertencem ao runtime privado do R.M.V1 e são incluídos no pacote com manifesto. A instalação funciona sem as pastas de cache do Codex.
- G/E/R mantêm os geradores anteriores de guarda-corpo. A emissão preliminar e a conferência automatizada não representam aprovação de fabricação.

O módulo reúne o detalhamento por perfil, o desenhista de tabelas do fluxo anterior, lista de materiais pelo inventário nativo e emissão de arquivos conferidos. Chapas, vigas, conjuntos e ligações têm opções e sequência próprias. Plataforma e guarda-corpo mantêm uma cópia identificada das rotinas anteriores, disponível na faixa de opções. A API de equipamentos não dispara automaticamente o pipeline antigo de plataforma.

## Comunicação sem controle de tela

O plugin recebe pedidos tipados e chama a API do Advance Steel/AutoCAD no contexto nativo. Não usa mouse, teclado ou automação da tela para atender pedidos MCP. A ponte dos equipamentos executa no documento identificado. O executor preservado de plataforma usa também a API COM nativa, vinculada ao processo e ao caminho do modelo, e ativa os documentos necessários à publicação.

Quando esta versão é carregada, ela anuncia a sessão em `%LOCALAPPDATA%/R.M.V1/API/<pid-id>/session.json`. O cliente Python local fornece MCP stdio e CLI; não precisa instalar pacotes Python para o transporte. O servidor MCP oficial da Autodesk instalado nesta máquina não apresentou endpoint ativo no diagnóstico de20/10/2026; a instalação isoladamente não comprova conexão com o Advance Steel.

Ferramentas MCP:

- `rmv1_list_sessions`: localizar a sessão e conferir modelo, GUID e revisão salva.
- `rmv1_configure_project`: escolher perfil, escopo explícito, opções, sequência e dados de emissão sem abrir formulários.
- `rmv1_call`: inspecionar, planejar, aproveitar desenhos, gerar detalhes, aplicar listas, conferir ou preparar entrega.
- `rmv1_result`: consultar o resultado de um pedido anterior sem reenviar operações.
- `rmv1_job`: consultar o andamento durante comandos longos ou solicitar cancelamento entre etapas, por identificação da execução.

Ações específicas: `platform-generate`, `platform-materials`, `platform-deliver`, `platform-full`, `platform-tags`, `platform-resume` e `fill-missing-marks`. A consulta `platform-status` aceita modelo não salvo; escritas continuam exigindo modelo salvo e SHA atual. Opções de etapas usam o objeto tipado `platform` na configuração MCP.

Escritas exigem o SHA256 atual do modelo salvo. Escopo vazio não significa modelo inteiro. Um pedido com resultado desconhecido não é repetido automaticamente. O mesmo requestId não pode ser usado para outro conteúdo. Pedidos de outro modelo/GUID são rejeitados.

## Fluxo

### Plataforma, escada e guarda-corpo

Na aba **R.M.V1**, o grupo **Guarda-corpo** reúne os geradores preservados do BIM Engineering Suite:

- **Painel na viga (G):** selecionar a viga de borda U/W, indicar o lado externo, piso e recuos.
- **Corrimão escada (E):** selecionar a longarina, indicar o lado externo e a referência de altura.
- **Plano do Revit (R):** abrir o plano JSON de guarda-corpos exportado do Revit.

Para uma obra cadastrada, usar o perfil **Plataforma e guarda-corpo**. Os botões não mudam automaticamente um modelo de tanque, chute ou estrutura para esse perfil. A modelagem também pode começar antes do cadastro do fluxo. Os geradores, ligações e critérios construtivos anteriores foram mantidos. Depois da modelagem, seguir **Verificar → Gerar pranchas → Entregar** no mesmo perfil.

**Atualização 0.1.2:** grupo G/E/R incluído na aba principal e referências ao script de plataforma e ao arquivo de padrão corrigidas para os nomes presentes no pacote. A nova faixa fica disponível depois de reabrir o Advance Steel. Os ajustes específicos feitos no caderno de ensaio da Eluição continuam registrados separadamente; esta atualização não declara que esses ajustes já foram generalizados para qualquer modelo.

**Atualização 0.1.4:** o botão **Gerar pranchas** e o **Fluxo completo**, no perfil de plataforma, iniciam o mesmo executor em segundo plano. A sequência passa por arranjo, elevações e bases, nessa ordem. A falta de NC não dispara renumeração quando a numeração está em dia; quando é preciso atualizar a numeração, as marcas já atribuídas são conferidas dentro da transação e uma alteração indevida impede o commit. A classificação das chapas numeradas é preservada. Não há clique automático no programa para gerar desenhos.

A leitura dos logs distingue `0 erro(s)` de falha real. A revisão de PDFs avulsos não conta novamente as páginas do caderno. A aba e a API informam a versão 0.1.4. O instalador cria um pacote limpo, confere seus arquivos e arquiva as instalações antigas com a identidade do R.M.V1 fora das pastas de carregamento. A pasta instalada fica com uma única DLL do R.M.V1; o Advance Steel precisa ser reiniciado para descarregar versões já presentes na memória.

**Refinamento da 0.1.4:** o botão **Lista de materiais** também sincroniza o PDF, atualiza a planilha e confere as quantidades da plataforma. Ele usa o mesmo executor protegido da geração, com relatório próprio, preservação de marcas e bloqueio de execuções simultâneas. A planilha abre na aba **Resumo**, com quantidades e massa metálica por tipo/material, além das nove abas existentes. As células, fórmulas e configurações dessas abas são preservadas; o resumo é calculado com fórmulas vinculadas ao inventário e mostra separadamente os itens comerciais sem massa. O instalador verifica também as bibliotecas locais do resumo. O botão **Pasta do projeto** abre a pasta cadastrada da plataforma. Os cadernos publicados recebem os códigos DM/DF/DP como rótulos de página e mantêm seus marcadores de navegação e o conteúdo dos desenhos.

Folhas de conjunto que já receberam o tratamento de vistas ou ajustes preservam suas posições ao repetir a geração. O rearranjo automático fica restrito às folhas ainda sem esse acabamento. A inspeção atual é exigida antes dessa decisão. O instalador também atualiza referências de carregamento do próprio R.M.V1 no cadastro do AutoCAD 2027, salvando os valores anteriores no backup.

As notas são ajustadas à caixa até a fonte mínima de 1,8 mm; excesso de conteúdo interrompe a etapa para revisão. Textos gerados usam fundo para leitura, operações repetidas são eliminadas e as chamadas de parafusos reservam o espaço do texto e evitam cruzar marcas e níveis. Quando não há posição legível, a geração da elevação é interrompida antes de alterar o desenho. A planilha é produzida diretamente dos dados nativos e tabelas, sem abrir o Excel. A massa de cada grupo usa a soma dos volumes de todas as instâncias; a coluna unitária informa a média, evitando multiplicar a massa da primeira peça quando há pequenas variações. Divergências numéricas de classe de fixação ficam como **CONFERIR**.

O executor registra `dados/gerar_pranchas_job.json` e `dados/gerar_pranchas_job.log` na pasta cadastrada da obra. Um resultado `running` sem conclusão confirmada impede reenvio automático. O fim bem-sucedido é `completed_for_review`, com a conferência das marcas; isso não libera fabricação. Pendências de especificação, geometria e revisão continuam no caderno e nos relatórios.

Pela API/MCP, `platform-generate` inicia exatamente o executor do botão, exige o perfil de plataforma e o hash do modelo salvo. `platform-status` consulta o relatório. São ações separadas da geração de equipamentos. O transporte da rotina de plataforma usa a API nativa COM do AutoCAD, vinculada ao processo e caminho do modelo iniciador; não usa SendKeys, mouse ou automação da tela. As adaptações ficam em `platform/`, são reaplicadas de forma conferida na compilação e preservam os arquivos originais BIM Engineering Suite.

### Equipamentos e estruturas

1. Inspecionar o modelo e configurar `TANQUE`, `CHUTE` ou `ESTRUTURA`. Para um equipamento por DWG, declarar `wholeModel:true`; para lote, fornecer os handles.
2. Aproveitar os derivados nativos existentes, preservando suas marcas e códigos de carimbo. Ou gerar usando os processos nativos selecionados. ITEM válido nunca é renumerado globalmente. A opção de completar marcas afeta somente marcas ausentes.
3. Calcular a lista pelo inventário físico e pelos detalhes registrados. Desenhar em `RMV1-LISTA` somente se houver área medida, sem colisão com detalhes, notas ou carimbo. Conferir células e quantidades após salvar o DWG. Uma lista modificada manualmente é preservada para reconciliação.
4. Conferir cobertura, atualização nativa, revisão do modelo e provas de materiais. Preparar PDF, DWG, Excel, CSV/JSON e LD/GRD em uma pasta nova de emissão. Publicação/exportação recebem cópias; os desenhos de origem ficam protegidos por hash.

O limite inicial do tanque é3 folhas de chapas. Exceder o limite bloqueia emissão; não há promessa de compactação automática sem ensaio do processo/escala. A rotina não acrescenta isométricos individuais de chapa por conta própria.

## Compilar e instalar

Execute com PowerShell7:

```powershell
./build.ps1
./Instalar_RMV1.ps1          # prepara um pacote limpo em bin/pacotes/0.1.4_<data>/RMV1.bundle
./Instalar_RMV1.ps1 -Instalar
```

O instalador usa a pasta exclusiva `RMV1.bundle`, inclui runtime e cliente MCP e confere que os plugins BIM Engineering Suite continuam com os mesmos hashes. Não altera bancos globais ou arquivos de configuração do Claude/Codex. `bin/mcp-registration.json` contém a configuração MCP com o caminho instalado. A nova DLL precisa ser carregada pelo Advance Steel; eventual autorização de segurança é feita pelo usuário. Nenhum teste depende de operar essa janela por automação.

CLI do cliente, depois de carregar o plugin:

```powershell
python ./mcp/rmv1_mcp.py list
python ./mcp/rmv1_mcp.py --serve
```

O nome da sessão é escolhido explicitamente; não há seleção automática da primeira janela. A sessão só atende quando o documento está disponível e salvo. O MCP não fecha nem reinicia o programa.

## Validação e pendências

Compilação integral validada contra as DLLs locais AutoCAD/AS2027. Testes offline cobrem materiais/readback, roteamento, snapshots, emissão e protocolo MCP. Esses testes usam cenários controlados e não substituem o ensaio real de DWG/PDF no host.

**Atualização0.1.1:** conexão API e leitura nativa verificadas no tanque:55 peças,36 ITEM e3 pranchas. O cadastro existente foi aproveitado e as três folhas foram medidas em documentos nativos somente leitura, conforme a abordagem do fluxo anterior. A medição fria em banco lateral não fornece os limites das entidades AS. Linhas de moldura com espessura geométrica zero agora permanecem como obstáculos válidos. Foi corrigido o comando legado PAGPES que causava colisão de registro com o plugin existente.

**Pendências do tanque registradas na 0.1.1:** duas chapas têm ITEM28 e massas nativas distintas (10,634/9,768kg); a decisão de mudar uma marca válida está pendente do usuário. Oito peças ainda têm divergência entre as fontes nativas de massa. A tabela foi planejada e bloqueada antes de aplicação; não foram aprovados BOM em DWG, PDF final ou fabricação. O Robot continua no fluxo do projetista. Evidências históricas em `validacao-0.1.1.json`; ensaios só em cópia. Essas pendências do tanque são independentes da revisão do fluxo de plataforma na 0.1.4.

Quando não há massa verificada, a célula fica vazia e a emissão permanece pendente. Inventário auxiliar incompleto de fixadores/soldas também fica explícito. Sem área livre, é gerado um plano de folha de lista; não é declarada uma BM existente sem criá-la e medi-la. NC/DXF são anexados apenas quando existentes e declarados; não são requisito para produzir a BOM.

O módulo trabalha com peças nativas no Advance Steel. A conversão automática de IFC/Revit em chapas fabricáveis e o catálogo exato de aço inox são etapas separadas, ainda não validadas nesta versão. A decisão do tanque permanece AISI316, sem substituir material ou espessura por suposição.

Consulte `MATERIALS.md` e `scripts/EMISSAO_RMV1.md` para os contratos de evidência e limites da emissão.

## Revisão de integração — 24/10/2026

A configuração MCP aceita `plateDevelopments` (booleano), alinhado à opção nativa de planificação: `false` desliga o grupo FP; `true` habilita. Campos desconhecidos e valores de outro tipo continuam rejeitados.

A indicação `dirty` da sessão usa a mesma política do comando nativo: alterações de objetos exigem salvar; mudanças apenas de vista não exigem um novo salvamento. O SHA do DWG salvo continua obrigatório e é reconferido antes de executar escritas.

Relatório: `../Ferramentas/docs/Revisao_RM_20261024.md`. As correções desta revisão exigem a instalação atualizada com o programa fechado; fontes compiladas não substituem DLLs em execução.