# Fluxo de trabalho — Tubulação Revit → AutoCAD Plant 3D → emissão → pasta do projeto (BIM Engineering Suite)

Montado no PRJ0001 (água de serviço, área 700, 05/11/2026) e já usado no PRJ0001 (ar comprimido). Vale para os próximos
projetos de tubulação: os dados de cada projeto ficam no `PAG_Projeto.json` da pasta do projeto Plant; nada do PRJ0001 fica
fixo nas ferramentas.

```
Revit 2025 (modelo)                Plant 3D 2027 (projeto fora do OneDrive)              OneDrive (pasta do projeto)
RVT RM 1.1 > Tubulação  ── PCF ──▶ faixa PLANT RM 1.1                   ── emissão ──▶ 01 MODELO PLANT (zip)
"Tubulação p/ Plant 3D"            Importar PCF > Ligar pontas                          02 MODELO REVIT
(lê a rede, converte)              Gerar isométricos > Conferir listas                  03 EMISSÃO REV xx
                                   Emitir > (publica sozinho)                            + 4 PDFs de nome simples
```

## 0. Projeto novo (uma vez por projeto)
1. **Plant 3D:** Project Manager > New Project, unidades métricas, pasta **fora do OneDrive** e com caminho curto
   (ex.: `C:\Users\<user>\Plant3D\PRJ0001 AR COMPRIMIDO`). O banco do projeto (`.dcf`, SQLite) corrompe com a sincronização,
   e caminho com mais de 260 caracteres o Plant não abre. **Feche o Plant.**
2. **Modelo BIM Engineering Suite** (Windows PowerShell):
   ```
   & "<Plugins>\Ferramentas\Plant3D_PAG\novo_projeto_plant.ps1" -Projeto "C:\Users\<user>\Plant3D\<pasta>" -Numero PRJ0001 `
     -PrefixoLinha 700-ARS -Sistema "TUBULAÇÃO AR COMPRIMIDO DE SERVIÇO" -Fluido "AR COMPRIMIDO" -Spec PAG-GALV-BSP `
     -PastaProjeto "Projetos\700 - UTILIDADES +\<pasta do projeto no OneDrive>"
   ```
   Põe no projeto: estilos de isométrico **Final_A3** e **Final_A1** (português, carimbo e logo BIM Engineering Suite, anotações traduzidas),
   a(s) spec(s) de `specs\` registrada(s), nome/descrição/número do projeto (o carimbo mostra) e o **`PAG_Projeto.json`**.
3. Complete o `PAG_Projeto.json`: `origemSistema` (ex.: "BOCAL DA BOMBA (LIGAÇÃO A DEFINIR)"), `pendencias`, `linhasA1`
   (linha complexa que sai em A1) e, depois de criar a planta (passo 4), `ortho`, `vistaPlanta`, `giroPlanta`.

Specs disponíveis (`specs\`, geradas por script — nunca editar à mão no Spec Editor sem regenerar depois):

| Spec | Gerador | Uso |
|---|---|---|
| `PAG-AU150` | `gerar_spec_pag.py` | aço carbono SCH 40, **só solda de topo** (B16.9): tês de redução, curvas RL, reduções; ponto de uso = válvula esfera tripartida BSP + engate camlock tipo F (rosca macho, direto na válvula, sem niple) |
| `PAG-GALV-BSP` | `gerar_spec_galv.py` | galvanizado NBR 5580 roscado BSP, conexões TUPY (½" a 4") |

## 1. Revit — modelo da tubulação
- Tubos, conexões e acessórios **ligados** (conectores encostados): o conversor fecha folgas pequenas (até 60 mm) e apruma
  trechos quase alinhados, mas o que não estiver ligado vira ponta solta no Plant.
- Faixa **RVT RM 1.1 > Tubulação > Tubulação p/ Plant 3D** (só leitura, não altera o modelo):
  - lê a **seleção** (se houver) ou o **projeto inteiro**;
  - grava a rede em `Plugins\Ferramentas\Plant3D_PAG\saida\<modelo>\rede_revit_<data>.json`;
  - escolha o conversor (**solda de topo PAG-AU150** ou **roscado PAG-GALV-BSP**) e o **prefixo das linhas** (área-código,
    ex.: `700-AUG`); as linhas saem `700-AUG-001` (tronco), `-002`...;
    o prefixo segue o padrão `AAA-FFF` (área + fluido de 3 letras) de
    `Projetos\DOCUMENTOS E GESTÃO\DOCUMENTOS\PADRÃO DE TAG - TUBULAÇÃO - INDUSTRIAL.xlsx` (Rev. 01): códigos nas abas
    2-ÁREAS e 3-FLUIDOS; PAG-AU150 = classe CS150 e PAG-GALV-BSP = classe GV10 (aba 4-CLASSES);
  - gera `...\pcf_<data>\<linha>.pcf` + relatório (`RELATORIO_CORRECOES.txt` / `RELATORIO_CONVERSAO.txt`): leia as linhas
    **ATENCAO** (tubo curto, peça solta) e corrija no Revit antes de seguir.
- Projeto com alterações não salvas: o relatório avisa (a rede é a da tela).
- O Revit entrega os conectores de cada peça em ordem que muda de uma sessão para outra: os conversores põem tudo em ordem
  canônica (elementos por id, conectores por número, ligações em ordem) antes de converter, para o mesmo modelo dar sempre os
  mesmos PCF e o mesmo número de linha entre revisões (ensaiado 05/11/2026: a rede do botão é idêntica à do script de leitura).

## 2. Plant 3D — modelo
1. Abra o projeto (Project Manager > Open > `Project.xml`). Se aparecer "Drawing does Not Belong to the Current Project", o
   Plant abriu outro projeto: troque o projeto antes de editar.
2. Desenho do modelo em `Plant 3D Models` (ex.: `PRJ0001-AGUA_USO_GERAL.dwg`). Projeto novo: faixa **PLANT RM 1.1 > Novo
   desenho** (`PAGNOVODESENHO`, v8): cria o `.dwg` pelo modelo `.dwt` do projeto, registra no projeto pela API do Plant e abre —
   não depende do Project Manager (que nesta máquina pode ficar encaixado com largura zero, fora da tela). Ao refazer,
   **apague tudo do desenho** antes de importar de novo.
   - **Duas sessões / dois Plants abertos**: automação por COM `GetActiveObject("AutoCAD.Application")` pega QUALQUER Plant aberto
     (em 06/11/2026 um `-OPENPROJECT` caiu no Plant de outra sessão). Mande comandos só para o próprio processo (moniker do
     próprio desenho ou `WM_COPYDATA` na janela do próprio PID) e combine com as outras sessões antes de abrir/fechar o Plant.
   - Nunca mande mensagens Win32 com ponteiro (ex.: `TVM_GETITEMRECT`) para janelas do Plant: o ponteiro é de outro processo e
     derrubou o Plant (06/11/2026).
3. Faixa **PLANT RM 1.1**:
   - **Importar PCF** → escolha a pasta `pcf_<data>` e todos os `.pcf`;
   - **Ligar pontas** (PAGCONECTAR) → liga as pontas que o PCF to Pipe deixou soltas e cria a junta;
   - **Pontas soltas** (PAGPONTAS) → o normal é sobrar só os pontos de uso e o início do sistema (PRJ0001: 47 engates + bocal
     da bomba = 48).
4. **Salve** o desenho.

## 3. Isométricos
1. **Gerar isométricos** (Create Production Iso): estilo **Final_A3** para as linhas, **Final_A1** só para as `linhasA1`;
   marque *Overwrite if existing*. Uma linha não pode ter iso A1 **e** A3 (a emissão recusa).
2. **Conferir listas** (PAGCONFERIR): o IsoGen esconde, sem aviso, linhas da LISTA DE CORTE que não cabem na folha. Se acusar
   INCOMPLETA/TABELA FORA, baixe o `MaxComponents` do `IsoConfig.xml` do estilo (`<projeto>\Isometric\<estilo>`) e gere de
   novo. Ensaiado no PRJ0001: **A3 `SheetTargetFitness 200 / Max 50 / Min 20`**, **A1 `Max 120 / Min 40`**. Menos que isso
   pica demais (folha com um trecho só = errado); mais que isso esconde linhas.

## 4. Planta geral
Ortho da planta (PLANTORTHOCREATE; depois de mudar o modelo, PLANTORTHOUPDATE > ALL) em `Orthos\DWGs`. A emissão anota a
planta (linhas, elevações, pontos de uso, marcas de corte) com a vista/giro/escala do `PAG_Projeto.json`.

## 5. Emissão
**Emitir** (PAGEMITIR; ou `emissao.ps1 -Projeto <pasta> -Rev A -RevDescricao "..." -Finalidade "..."`), numa janela do PowerShell,
sem travar o Plant. Gera em `<projeto>\Entrega\REV_<rev>\` (a anterior da mesma revisão vai para `_backup`):
- **desenhos**: planta geral, cortes e elevações (A1), isométrico geral, isométricos por linha;
- **documentos**: lista de documentos (LD), notas gerais (NG), lista de linhas (LL), lista de materiais (LM), lista de soldas
  e END (LS), escopo de fornecimento e serviços (ES);
- **ESCOPO no padrão BIM Engineering Suite** (regra do usuário 06/11/2026): `escopoPadrao` do `PAG_Projeto.json` aponta um JSON do gerador
  `Projetos\Automação\ESCOPO\gerador` (Requisição de Proposta; perfil, gestor, materiais, pintura, prazo...) com marcadores
  `{{tubo_total}}`, `{{tubo_por_dn}}`, `{{peso}}`, `{{soldas_topo}}`, `{{pontos_uso}}`, `{{rev}}`... (lista no `_sobre` do JSON do PRJ0001,
  `ESCOPO_PADRAO.json` na pasta do projeto Plant). A emissão troca os marcadores, gera Word + PDF e o PDF vira o ES (Word também em
  `Automação\ESCOPO\EMITIDOS`). O escopo fica registrado na planilha `Projetos\Automação\ESCOPO\CONTROLE DE ESCOPOS.xlsx` (código
  BIM Engineering Suite-ESC-nnn, ou o Nº SUP quando preenchido; a revisão sobe se o conteúdo mudou). Sem `escopoPadrao` sai o ES antigo com AVISO no log;
- pasta principal com só 4 PDFs de nome simples: `<nº> - <sistema> - DESENHOS / DOCUMENTOS / LISTA DE DOCUMENTOS /
  ESCOPO DO SERVIÇO - REV<rev>.pdf`; subpastas `01_DESENHOS_PDF`, `02_DOCUMENTOS_PDF`, `03_DWG`, `04_CSV` com o nome padrão
  (nº do documento);
- PDF de DOCUMENTOS: LD primeiro, listas (A4 deitado) e por último as folhas em pé (notas gerais); o ESCOPO fica fora (vai
  separado);
- quadro de revisões dos desenhos com o histórico: cada revisão emitida fica em `revisoes` do `PAG_Projeto.json` e entra nas
  linhas de baixo das próximas (Rev A embaixo, Rev 0 em cima);
- passo 0 confere as listas de corte (para se faltar); o fim grava a revisão e **publica** (passo 6).

## 6. Pasta do projeto no OneDrive (sempre)
Feito sozinho no fim da emissão (`publicar_projeto.ps1`; botão **Publicar no OneDrive** para refazer):
```
Projeto N° PAxxxx - <nome>\
  01 - MODELO - PLANT 3D - PAxxxx - MODELO PLANT 3D FINAL - REV <rev>\   PAxxxx - MODELO PLANT 3D FINAL - REV <rev>.zip
  02 - MODELO - REVIT\                                                    <modelo>.rvt
  03 - <SISTEMA> - EMISSÃO REV <rev 2 dígitos>\                           01_DESENHOS_PDF  02_DOCUMENTOS_PDF  03_DWG  04_CSV
  PAxxxx - <SISTEMA> - DESENHOS - REV<rev>.pdf   (... DOCUMENTOS / ESCOPO DO SERVIÇO / LISTA DE DOCUMENTOS)
```
O que é trocado vai antes para `<projeto Plant>\_backup\publicacao_<data>`. O zip do modelo **não se abre dentro do
OneDrive**: descompacte num caminho curto fora dele.

## Padrões de projeto e desenho (decisões do usuário)
- Tudo em português; carimbo BIM Engineering Suite com logo; texto e tabelas em **preto**.
- **Menos folhas possível**, mas nunca lista de corte incompleta nem folha com um trecho só.
- **Spool** só para peça soldada fora de padrão (manifold, saída inclinada, diâmetros diferentes); o resto fabrica pelo
  isométrico.
- Água (PAG-AU150): **só solda de topo**, sem encaixe nem olet; derivação por **tê de redução**; 3"→1" = tê 3"x2" + redução
  concêntrica 2"x1"; curvas de raio longo; tubo de 1" rosqueado na válvula com no mínimo 76,2 mm (niple de 3").
- Barras de 6 m: tubo pouco maior que 6 m ganha emenda a 1000 mm da ponta (o IsoGen deixaria toco).
- Revisões: A = EMITIDO PARA APROVAÇÃO; 0 = EMITIDO PARA CONSTRUÇÃO (APROVADO); pressão/temperatura "A DEFINIR" até o
  cliente informar (pendências na LD).

## Cuidados (coordenação e segurança)
- **Plant 3D aberto atrapalha o fluxo COM do Advance Steel de outras sessões** (`AutoCAD.Application` pega o Plant): avise
  antes de abrir e ao fechar.
- Projeto Plant nunca no OneDrive; o zip do OneDrive só para guardar.
- Instalar plugin só com o programa fechado: RVT RM com o Revit fechado (`Plugins\Instalar_RVT_RM.cmd`); PAG_Plant com todos
  os `acad.exe` fechados (`PAG_Plant\Instalar_PAG_Plant.ps1 -Instalar`). Na 1ª abertura do Plant, "Load Once"/"Always Load"
  para `PAG_Plant_<hash>.dll`.
- Backup antes de trocar; nada é apagado de vez (emissão, publicação, projeto novo e instaladores guardam o anterior).

## Onde fica cada coisa
| O quê | Onde |
|---|---|
| Botão do Revit | `Plugins\RVT_RM\RevitTools\Tubulacao\` (módulo R-TUBULACAO do `MODULOS.md`); teste `Testes\Plugins\RVT_RM\test-tubulacao-plant.ps1` |
| Faixa do Plant | `Plant3D_PAG\PAG_Plant\src\PAG_Fluxo.cs` (+ `PAG_Conectar.cs`, `PAG_Dados.cs`); instalador `PAG_Plant\Instalar_PAG_Plant.ps1` |
| Conversores Revit → PCF | `revit_para_pcf.py` (solda de topo), `revit_para_pcf_roscado.py` (roscado) |
| Emissão / publicação | `emissao.ps1`, `publicar_projeto.ps1`, `zipar_projeto_plant.py`, `pos_iso.ps1`, `pos_planta.ps1`, `gerar_iso_geral.ps1`, `cortes_elevacoes.py`, `iso_geral.py`, `planta_anotacoes.py`, `listas_tubulacao.py`, `lista_documentos.py`, `conferir_listas_iso.ps1`, `pag_carimbo.lsp`, `pag_projeto.py` |
| Modelo de projeto | `modelo_projeto\` (estilos + `PAG_Projeto.json` modelo); `novo_projeto_plant.ps1` aplica; `capturar_modelo_projeto.ps1 -De <projeto>` atualiza o modelo depois de melhorar os estilos num projeto |
| Specs | `specs\` + geradores `gerar_spec_pag.py`, `gerar_spec_galv.py`; `registrar_spec_projeto.py` |
| Detalhes de cada script e armadilhas | `LEIA-ME.md` (mesma pasta) |
