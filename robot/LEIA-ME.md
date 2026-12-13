# BIM Engineering Suite - Analítico (Revit 2025 → Robot 2025)

Painel **BIM Engineering Suite → Analítico** no Revit:

| Botão | Faz |
|---|---|
| Simular | Mostra o analítico que seria gerado (níveis, prolongamentos, divisões, vínculos, painéis, pontas livres). Não altera o modelo. |
| Gerar analítico | Cria barras e painéis analíticos, associa ao físico, rótulas BIM Engineering Suite e apoios. Se já existir: **Atualizar** (mantém o que não mudou) ou Recriar tudo. Ctrl+Z desfaz. |
| Verificar | Pontas livres, nós quase ligados, barras sem seção/físico, apoios. |
| Enviar ao Robot | Modelo pela RobotOM: perfis da base do Robot, materiais, painéis (projeto Casca), superbarras por peça do Revit, NBR 8800:2008, orientação dos perfis conferida pela alma, caso PP calculado. Salva `<pasta do .rvt>\Robot\<modelo>.rtd` + `.mapa.csv`. |
| Ler do Robot | Verificação NBR 8800 do Robot → parâmetros `PAG Taxa/Perfil/Status/Caso Robot`, cores na vista, troca de tipo, relatório de diferenças (`.diferencas.txt`), peça apagada no Robot em magenta, barra criada no Robot criada no Revit **só com tipo que já existe**. |

## Pastas
- `src\PAG_Analitico.cs` - código.
- `bin\` - DLL atual (`PAG_Analitico_2025_v1_11.dll`).
- `build-analitico.ps1` - compila (PowerShell 7). Para versão nova: `-AssemblyName PAG_Analitico_2025_v1_NN` (o Revit não troca uma DLL já carregada com o mesmo nome).
- `Instalar_Analitico_Revit.ps1` - instala com o Revit fechado (`-PermitirRevitAberto` só quando a DLL de destino ainda não existe).
- `ferramentas\PAG_RevitToRobot\` - exportador avulso (texto exportado do Revit → Robot), usado antes do plugin.
- `_versoes_antigas\` - DLLs v1.0–v1.10 e backup do código da v1.1.
- Testes: `..\..\Testes\PAG_Analitico\` (modelo `TESTE_ANALITICO.rvt`, testes da ELUISÃO e da API do Robot).

## Regras validadas
- Plano/níveis = centroide das vigas; viga na linha de pilares vai até a cabeça do pilar (rotulada); pontas prolongam até pilar/viga/anel (700 mm); anel: barra que chega nele é rígida nessa ponta; base engastada; contraventamento e inclinada rotulados.
- RobotOM: `I_BERV_FIXED` = **liberado**; painéis exigem projeto Casca; verificação de aço do Robot é por barra (não por superbarra) - pendência.
- Modelo do Robot opcional com o tipo de membro "PAG Viga contida nos nós": `%APPDATA%\Autodesk\Revit\Addins\2025\PAG_Gold\PAG_Robot_Modelo.rtd`.
