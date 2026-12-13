# BIM Engineering Suite

Open-source suite of industrial BIM/CAD plugins and automation tools for **Autodesk Revit**, **Autodesk Advance Steel**, **AutoCAD Plant 3D**, and **Autodesk Robot Structural Analysis** — sharing a common C# engineering core for industrial structures, platework, ladders, handrails, piping, and structural analysis.

> **PT-BR:** Suíte open-source de plugins e automações para engenharia industrial integrando **Revit**, **Advance Steel**, **AutoCAD Plant 3D** e **Robot Structural Analysis**, com núcleo C# compartilhado e suporte a servidor MCP (Model Context Protocol) no Advance Steel.

---

## Modules / Módulos

| Folder | Target Software | Description |
|---|---|---|
| [`common/`](common/) | Shared C# Core | Pure C# geometry & rule library shared between Revit and Advance Steel (handrails, caged ladders, bolt hole series, Brazilian structural profiles, plate midlines). |
| [`revit/`](revit/) | Autodesk Revit 2025 | Industrial modeling & detailing plugin: handrails, caged ladders, plates/chutes, bolt holes, wear liners, automated detailing, and direct export to Advance Steel & Plant 3D. |
| [`advance-steel/`](advance-steel/) | Autodesk Advance Steel 2027 | Steel & platework detailing automation (`AS RM 2.0`): automated shop drawings, bills of materials, plate unfolding, Revit plan import, and a built-in **MCP Server** (`mcp/asrm_mcp.py`) for AI-assisted CAD workflows. |
| [`plant3d/`](plant3d/) | AutoCAD Plant 3D 2027 | End-to-end piping workflow (`Revit → PCF → Plant 3D → Isometrics & BOM`): Plant 3D ribbon plugin (`PAG_Plant`), PCF converters, spec generators, isometric post-processing, and consolidated cut lists. |
| [`robot/`](robot/) | Robot Structural Analysis 2025/2027 | Analytical model generation in Revit (`PAG_Analitico`) and direct transfer bridge to Autodesk Robot Structural Analysis (`revit-to-robot` via `RobotOM`). |
| [`docs/`](docs/) | Architecture | Data contracts and integration specifications (e.g., [Revit ↔ Advance Steel JSON Contract](docs/CONTRACT_REVIT_ADVANCE_STEEL.md)). |

---

## Integrated Workflow

```mermaid
flowchart LR
    R[Revit 2025\nrevit/] -->|JSON Plan + common/| AS[Advance Steel 2027\nadvance-steel/]
    R -->|Analytical Model| RB[Robot Structural\nrobot/]
    R -->|PCF Export| P3D[AutoCAD Plant 3D 2027\nplant3d/]
    AS -->|MCP Server| AI[AI / Automation Clients]
```

---

## Prerequisites

- **Windows 10/11 (x64)**
- **PowerShell 7+** (for build and installation scripts)
- **.NET SDK / .NET 8** (for Revit 2025 and Advance Steel 2027 C# plugins)
- **Python 3.10+** (for Plant 3D scripts, PCF converters, BOM generation, and the Advance Steel MCP server)
- Licensed local installations of the respective **Autodesk** products (Autodesk API DLLs are **not** redistributed in this repository; build scripts reference them from your local Autodesk installation directory).

---

## Building & Installing

Each module includes its own PowerShell build and installation scripts:

### 1. Revit Plugin (`revit/`)
```powershell
cd revit
.\build.ps1
.\Instalar_Plugin_Revit.ps1
```
See [`revit/COMO_USAR.md`](revit/COMO_USAR.md) and [`revit/MODULOS.md`](revit/MODULOS.md).

### 2. Advance Steel Plugin + MCP Server (`advance-steel/`)
```powershell
cd advance-steel
.\build.ps1
.\Instalar_RMV1.ps1
```
See [`advance-steel/README.md`](advance-steel/README.md) and [`advance-steel/MODULOS.md`](advance-steel/MODULOS.md).

### 3. AutoCAD Plant 3D Plugin & Scripts (`plant3d/`)
```powershell
cd plant3d\PAG_Plant
.\build.ps1
.\Instalar_PAG_Plant.ps1
```
See [`plant3d/FLUXO_REVIT_PLANT3D.md`](plant3d/FLUXO_REVIT_PLANT3D.md) and [`plant3d/LEIA-ME.md`](plant3d/LEIA-ME.md).

### 4. Robot Structural Analysis Bridge (`robot/`)
```powershell
cd robot
.\build-analitico.ps1
.\Instalar_Analitico_Revit.ps1
```
See [`robot/LEIA-ME.md`](robot/LEIA-ME.md).

---

## Notes on Internal Naming

Some C# namespaces (`PAGold.*`) and command prefixes (`PAG_*`, `RMV1_*`) preserve their original internal identifiers for source compatibility across modules. All company-specific paths, project numbers, and proprietary binaries have been removed from this open-source release.

---

## Contributing

Contributions, bug reports, and pull requests are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines.

## License

This project is licensed under the **MIT License** — see [LICENSE](LICENSE) for details.
