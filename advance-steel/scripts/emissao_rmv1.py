"""Ponte offline de emissão R.M.V1. Não controla CAD, COM, teclado ou sessões.

preparar: cria cópias novas e pedidos para o executor nativo identificado.
finalizar: exige recibos e arquivos válidos, monta LD/GRD e relatório de cobertura.
Não numera, fabrica, regenera detalhes ou altera pranchas de origem.
"""
from __future__ import annotations

import argparse
from collections import Counter
import csv
from datetime import datetime, timezone
import hashlib
import html
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import sys
import time
from uuid import UUID, uuid4

CONTRACT = "rmv1.emission.config"
FOLDERS = {"pdf": "01 - PDF Pranchas", "native": "02 - DWG Pranchas/Advance Steel",
           "plain": "02 - DWG Pranchas/AutoCAD", "nc": "03 - NC DSTV", "dxf": "04 - DXF Chapas",
           "excel": "05 - Listas", "grd": "00 - Lista de Documentos", "report": "07 - Relatorios"}
ALLOWED_COMMANDS = {"RMV1T_PUBLICAR", "RMV1T_DWG_AUTOCAD"}
SHEET_KINDS = {"chapas", "vigas", "pecas", "conjuntos", "ligacoes", "montagem", "outros", "planificacao"}   # pecas = chapas e vigas numa folha só (31/10/2026)
GA_KIND = "montagem"       # arranjo geral do tanque (DM-nn): sem BOM, registrado em evidência própria (arranjo.json, RMV1_Runtime.ArranjoTanque.cs)
FP_KIND = "planificacao"   # folhas de planificação das chapas PAGCH: sem BOM, registradas em evidência própria (RMV1_PlanificacaoPolicy.cs)


class PendingNativeResults(ValueError):
    pass


def require(value, message):
    if not value:
        raise ValueError(message)


def read_json(path):
    def unique(pairs):
        result = {}
        for k, v in pairs:
            require(k not in result, f"Chave JSON repetida: {k}")
            result[k] = v
        return result
    def bad_number(x):
        raise ValueError(f"Número JSON inválido: {x}")
    return json.loads(Path(path).read_text(encoding="utf-8-sig"), object_pairs_hook=unique, parse_constant=bad_number)


# 28/10/2026 (decisão do usuário): "Acesso negado" passageiro do OneDrive ou do antivírus na troca do temporário derrubava a
# etapa. A troca atômica é repetida em PermissionError (no Windows também a violação de compartilhamento), com espera curta e
# crescente: 7 tentativas em ~3,2 s no total. Depois a etapa falha com o erro original e o temporário não fica para trás.
REPLACE_WAITS = (0.05, 0.1, 0.2, 0.4, 0.8, 1.6)


def retry_on_permission_error(action, waits=REPLACE_WAITS):
    """Executa action(); em PermissionError espera waits[i] segundos e tenta de novo. A última tentativa deixa o erro subir como
    está (o erro original do sistema, sem embrulho)."""
    for wait in waits:
        try:
            return action()
        except PermissionError:
            time.sleep(wait)
    return action()


def write_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    # Keep atomic-write names short: long OneDrive roots otherwise exceed MAX_PATH.
    temporary = path.parent/(".rmv1-"+uuid4().hex[:8]+".tmp")
    try:
        temporary.write_text(json.dumps(value, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf-8")
        retry_on_permission_error(lambda: temporary.replace(path))
    except BaseException:
        try:   # nada de .rmv1-*.tmp esquecido ao desistir (o antivírus pode segurar o temporário por instantes também)
            retry_on_permission_error(lambda: temporary.unlink(missing_ok=True), REPLACE_WAITS[:4])
        except OSError:
            pass
        raise


def sha256(path):
    h = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for block in iter(lambda: stream.read(1024*1024), b""):
            h.update(block)
    return h.hexdigest()


def guid(value):
    return str(UUID(str(value).strip("{}"))).lower()


def existing(path, suffix=None):
    p = Path(path).resolve()
    require(p.is_file() and not p.is_symlink(), f"Arquivo ausente/inválido: {p}")
    if suffix:
        require(p.suffix.lower() in suffix, f"Extensão inválida: {p}")
    return p


def safe_name(value):
    require(isinstance(value, str) and value.strip(), "Código/nome vazio.")
    require(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_. -]{0,100}", value) is not None and value not in {".", ".."}, "Nome de arquivo/código inseguro.")
    return value


def dwg_signature(path):
    with Path(path).open("rb") as f:
        header = f.read(6)
    require(re.fullmatch(rb"AC10[0-9]{2}", header) is not None and Path(path).stat().st_size > 128,
            f"DWG sem assinatura/tamanho válido: {path}")
    return header.decode("ascii")


def record(path, kind=None):
    p = Path(path).resolve()
    return {"path": str(p), "sha256": sha256(p), "bytes": p.stat().st_size, **({"kind": kind} if kind else {})}


def validate_config(cfg):
    require(cfg.get("contract") == CONTRACT and cfg.get("schemaVersion") == 1, "Contrato de emissão desconhecido.")
    require(cfg.get("mode") == "hybrid_emission_only", "A ponte só aceita emissão híbrida; fabricação/numeração ficam fora desta rota.")
    require(cfg.get("globalNumberingAllowed") is False and cfg.get("fabricationGenerationAllowed") is False,
            "Políticas explícitas de não numeração/fabricação são obrigatórias.")
    model = existing(cfg["modelPath"], {".dwg"})
    dwg_signature(model)
    guid(cfg["modelGuid"])
    root = Path(cfg["detailsRoot"]).resolve()
    require(root.is_dir(), "Pasta explícita de detalhes ausente.")
    sheets = cfg.get("sheets")
    require(isinstance(sheets, list) and 1 <= len(sheets) <= 200, "Selecione explicitamente as pranchas a emitir.")
    codes, paths = set(), set()
    for sheet in sheets:
        p = existing(sheet["sourceDwg"], {".dwg"})
        require(p.is_relative_to(root), "Prancha fora da pasta de detalhes autorizada.")
        require(p != model and p not in paths, "Modelo ou prancha repetida na seleção.")
        code = safe_name(sheet["code"])
        require(code.casefold() not in codes, "Código de prancha repetido.")
        require(sheet.get("kind") in SHEET_KINDS, "Categoria de prancha ausente.")
        require(isinstance(sheet.get("title"), str) and sheet["title"].strip(), "Título de prancha obrigatório.")
        dwg_signature(p)
        codes.add(code.casefold()); paths.add(p)
    maximum = cfg.get("maximumPlateSheets", 3)
    require(isinstance(maximum, int) and maximum > 0, "Limite de chapas inválido.")
    require(sum(s["kind"] in ("chapas", "pecas") for s in sheets) <= maximum, "Seleção excede o limite de pranchas de chapas configurado.")
    output = Path(cfg["outputRoot"]).resolve()
    require(not output.is_relative_to(root), "A emissão não pode gravar dentro da pasta original de detalhes.")
    safe_name(cfg["projectCode"]); safe_name(cfg["revision"])
    require(cfg.get("issueType") in {"A", "B", "C", "D", "E", "F", "G", "H"}, "Tipo de emissão explícito obrigatório.")
    require(isinstance(cfg.get("profile"), str) and cfg["profile"], "Perfil do escopo obrigatório.")
    profile_path = existing(cfg.get("profileConfigPath", str(model)+".rmv1.fluxo.json"), {".json"})
    profile = read_json(profile_path)
    require(Path(profile["ModelPath"]).resolve() == model and guid(profile["ModelGuid"]) == guid(cfg["modelGuid"])
            and profile["ActiveProfile"] == cfg["profile"], "Perfil R.M.V1 pertence a outro modelo/GUID ou não está ativo.")
    validate_planificacao(cfg, sheets)
    validate_arranjo(cfg, sheets)
    materials = cfg.get("materialsEvidence")
    material_path = existing(materials["path"] if materials else cfg.get("materialsJson", ""), {".json"})
    if materials:
        require(sha256(material_path) == materials["sha256"], "A evidência de materiais mudou.")
    package = read_json(material_path)
    require(package.get("ReadyForEmission") is True and package.get("ReadbackVerified") is True
            and not package.get("Errors") and not package.get("EmissionPending"), "Materiais não estão ReadyForEmission com readback concluído.")
    return model, root, output


def validate_planificacao(cfg, sheets):
    """Folhas FP: a seleção deve ser exatamente a da evidência (arquivo, código, hash) e cobrir as marcas PAGCH."""
    fp = [s for s in sheets if s.get("kind") == FP_KIND]
    spec = cfg.get("planificacaoEvidence")
    if not fp:
        require(not spec, "Evidência de planificação sem folhas FP selecionadas.")
        return None
    require(isinstance(spec, dict), "Folhas de planificação exigem a evidência de registro (planificacao.json).")
    path = existing(spec["path"], {".json"})
    require(sha256(path) == str(spec["sha256"]).lower(), "A evidência das folhas de planificação mudou.")
    evidence = read_json(path)
    require(evidence.get("Contract") == "rmv1.planificacao" and evidence.get("Kind") == FP_KIND, "Evidência de planificação de outro contrato.")
    registered = {str(Path(s["File"]).resolve()): s for s in evidence.get("Sheets", [])}
    require(len(fp) == len(registered), "A emissão deve levar todas as folhas de planificação registradas.")
    for sheet in fp:
        r = registered.get(str(Path(sheet["sourceDwg"]).resolve()))
        require(r is not None and r["Code"].casefold() == sheet["code"].casefold()
                and r["Sha256"].lower() == sha256(sheet["sourceDwg"]), f"Folha de planificação fora do registro/código/hash: {sheet['sourceDwg']}")
    expected = set(evidence.get("ExpectedMarks", []))
    covered = {m for s in evidence.get("Sheets", []) for m in s.get("Marks", [])}
    require(expected and expected <= covered, "Cobertura das chapas PAGCH incompleta nas folhas de planificação.")
    return path


def validate_arranjo(cfg, sheets):
    """Arranjo geral (DM-nn): a seleção deve ser exatamente a da evidência (arquivo, código, hash); sem lista de materiais."""
    ga = [s for s in sheets if s.get("kind") == GA_KIND]
    spec = cfg.get("arranjoEvidence")
    if not ga:
        require(not spec, "Evidência de arranjo geral sem folhas de arranjo selecionadas.")
        return None
    require(isinstance(spec, dict), "Folhas de arranjo geral exigem a evidência de registro (arranjo.json).")
    path = existing(spec["path"], {".json"})
    require(sha256(path) == str(spec["sha256"]).lower(), "A evidência do arranjo geral mudou.")
    evidence = read_json(path)
    require(evidence.get("Contract") == "rmv1.arranjo", "Evidência de arranjo de outro contrato.")
    registered = {str(Path(s["File"]).resolve()): s for s in evidence.get("Sheets", [])}
    require(len(ga) == len(registered), "A emissão deve levar todas as folhas de arranjo geral registradas.")
    for sheet in ga:
        r = registered.get(str(Path(sheet["sourceDwg"]).resolve()))
        require(r is not None and r["Code"].casefold() == sheet["code"].casefold()
                and r["Sha256"].lower() == sha256(sheet["sourceDwg"]), f"Folha de arranjo geral fora do registro/código/hash: {sheet['sourceDwg']}")
    return path


def copy_new(source, destination):
    require(not destination.exists(), f"Saída já existe: {destination}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, destination)
    require(sha256(source) == sha256(destination), f"Cópia divergiu: {source}")


def emission_directory(output, cfg, request_id):
    normal = output/("RMV1_REV"+safe_name(cfg["revision"])+"_"+datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")+"_"+request_id[:8])
    if os.name != "nt":
        return normal
    # AutoCAD exporters and some bundled native libraries still require Win32 paths.
    # Keep revision in filenames/manifest; shorten only the enclosing run directory.
    def fits(run):
        paths = [run/"pacote"/FOLDERS["excel"]/(safe_name(cfg["projectCode"])+"_REV"+safe_name(cfg["revision"])+"_Documentos_e_Referencias.xlsx"),
                 run/"pacote"/FOLDERS["grd"]/("LD_GRD_"+safe_name(cfg["projectCode"])+"_REV"+safe_name(cfg["revision"])+".html"),
                 run/"working"/"published"/"caderno-nativo.pdf"]
        for i, sheet in enumerate(cfg["sheets"], 1):
            paths.extend([run/"working"/"native"/(f"{i:03d}_"+Path(sheet["sourceDwg"]).name),
                          run/"pacote"/FOLDERS["native"]/(sheet["code"]+".dwg"),
                          run/"pacote"/FOLDERS["plain"]/(sheet["code"]+".dwg")])
        return all(len(str(p)) < 260 and len(str(p.parent)) < 248 for p in paths)
    for candidate in (normal, output/("e_"+request_id[:8])):
        if fits(candidate):
            return candidate
    raise ValueError("O caminho de emissão ainda excede o limite do exportador Windows. Escolha outputRoot em uma pasta mais curta; nenhuma prancha foi alterada.")


def prepare(config_path):
    config_path = existing(config_path, {".json"})
    cfg = read_json(config_path)
    model, details, output = validate_config(cfg)
    request_id = uuid4().hex
    run = emission_directory(output, cfg, request_id)
    run.mkdir(parents=True, exist_ok=False)
    protected = [record(model, "source_model")]
    for key in FOLDERS:
        (run/"pacote"/FOLDERS[key]).mkdir(parents=True, exist_ok=True)
    sheets = []
    for index, sheet in enumerate(cfg["sheets"], 1):
        source = Path(sheet["sourceDwg"]).resolve()
        source_record = record(source, "source_sheet")
        protected.append(source_record)
        native = run/"pacote"/FOLDERS["native"]/(sheet["code"]+".dwg")
        render = run/"working"/"native"/(f"{index:03d}_"+source.name)
        copy_new(source, native); copy_new(source, render)
        sheets.append({**sheet, "sourceDwg": str(source), "sourceSha256": source_record["sha256"],
                       "nativeCopy": str(native), "renderCopy": str(render),
                       "plainDwg": str(run/"pacote"/FOLDERS["plain"]/(sheet["code"]+".dwg")),
                       "pagePdf": str(run/"pacote"/FOLDERS["pdf"]/(sheet["code"]+".pdf"))})
    native_pdf = run/"working"/"published"/"caderno-nativo.pdf"
    pdf_spec = run/"jobs"/"pdf.spec.json"
    write_json(pdf_spec, {"pranchas": [s["renderCopy"] for s in sheets], "pdf": str(native_pdf),
                          "titulo": f"{cfg['projectCode']} REV{cfg['revision']}",
                          "midia": cfg.get("media", "ISO_full_bleed_A1_(841.00_x_594.00_MM)"),
                          "largura": cfg.get("paperWidthMm", 841), "altura": cfg.get("paperHeightMm", 594)})
    dwg_spec = run/"jobs"/"dwg.spec.json"
    write_json(dwg_spec, {"itens": [{"origem": s["renderCopy"], "destino": s["plainDwg"]} for s in sheets]})
    jobs = []
    for job_id, command, method, spec, outputs in (
        ("pdf", "RMV1T_PUBLICAR", "Publicar", pdf_spec, [str(native_pdf)]),
        ("dwg", "RMV1T_DWG_AUTOCAD", "ExportarAutoCAD", dwg_spec, [s["plainDwg"] for s in sheets])):
        jobs.append({"id": job_id, "command": command, "typeName": "RMV1.Base.Desenho.Desenhista", "methodName": method,
                     "arguments": [str(spec)], "specPath": str(spec), "specSha256": sha256(spec),
                     "receiptPath": str(run/"jobs"/(job_id+".receipt.json")), "requiredOutputs": outputs,
                     "allowedSourcePaths": [s["renderCopy"] for s in sheets],
                     "sideEffects": "run_copies_only; native Publicar may change IMAGEFRAME in those copies"})
    host = {"contract": "rmv1.emission.host-request", "schemaVersion": 1, "requestId": request_id,
            "modelPath": str(model), "modelGuid": cfg["modelGuid"], "sourceModelSha256": protected[0]["sha256"],
            "profile": cfg["profile"], "runDirectory": str(run), "jobs": jobs,
            "allowedCommands": sorted(ALLOWED_COMMANDS), "globalNumberingAllowed": False,
            "fabricationGenerationAllowed": False, "sourceSheetsMayBeModified": False}
    profile_path = existing(cfg.get("profileConfigPath", str(model)+".rmv1.fluxo.json"), {".json"})
    profile = read_json(profile_path)
    active = profile["Profiles"][cfg["profile"]]
    profile_scope = {"mode": "all_native" if active.get("WholeModel") else "handles", "handles": active.get("Handles", [])}
    scope = cfg.get("scope") or profile_scope
    require(isinstance(scope, dict) and scope.get("mode") in {"handles", "all_native"}, "Escopo explícito ou perfil salvo obrigatório para cobertura nativa.")
    if scope["mode"] == "handles":
        require(isinstance(scope.get("handles"), list) and scope["handles"] and all(isinstance(h, str) and re.fullmatch("[A-Fa-f0-9]+", h) for h in scope["handles"]), "Handles explícitos inválidos.")
    scope.setdefault("handles", [])
    require(scope["mode"] == profile_scope["mode"] and (scope["mode"] == "all_native" or
            {h.upper() for h in scope["handles"]} == {h.upper() for h in profile_scope["handles"]}), "Escopo explícito diverge do perfil R.M.V1 atual.")
    protected.append(record(profile_path, "source_profile"))
    host["profileConfigPath"] = str(profile_path)
    host["profileConfigSha256"] = sha256(profile_path)
    host["scope"] = scope
    host["sheets"] = sheets
    host["coveragePath"] = str(run/"jobs"/"coverage-native.json")
    host["coverageReceiptPath"] = str(run/"jobs"/"coverage.receipt.json")
    material_path = existing(cfg["materialsEvidence"]["path"] if cfg.get("materialsEvidence") else cfg["materialsJson"], {".json"})
    protected.append(record(material_path, "source_materials"))
    host["materialsEvidence"] = {"path": str(material_path), "sha256": sha256(material_path)}
    host["requireMaterialsEvidence"] = True
    fp_path = validate_planificacao(cfg, cfg["sheets"])
    if fp_path:
        protected.append(record(fp_path, "source_planificacao"))
        host["planificacaoEvidence"] = {"path": str(fp_path), "sha256": sha256(fp_path)}
    ga_path = validate_arranjo(cfg, cfg["sheets"])
    if ga_path:
        protected.append(record(ga_path, "source_arranjo"))
        host["arranjoEvidence"] = {"path": str(ga_path), "sha256": sha256(ga_path)}
    write_json(run/"host-request.json", host)
    write_json(run/"config.snapshot.json", cfg)
    state = {"contract": "rmv1.emission.run", "schemaVersion": 1, "requestId": request_id,
             "status": "PREPARED_AWAITING_BOUND_NATIVE_EXECUTOR", "createdAtUtc": datetime.now(timezone.utc).isoformat(),
             "configSource": str(config_path), "configSourceSha256": sha256(config_path),
             "configSnapshotSha256": sha256(run/"config.snapshot.json"), "hostRequestSha256": sha256(run/"host-request.json"),
             "protectedSources": protected, "sheets": sheets, "fabricationReleased": False,
             "hostCalledByScripts": False, "globalNumberingCalled": False, "fabricationGenerated": False}
    write_json(run/"run.json", state)
    return {"status": state["status"], "runDirectory": str(run), "hostRequest": str(run/"host-request.json"), "sheets": len(sheets)}


def verify_protected(state):
    for source in state["protectedSources"]:
        require(Path(source["path"]).is_file() and sha256(source["path"]) == source["sha256"],
                f"Origem mudou durante a emissão: {source['path']}")


def verify_receipts(host, run):
    receipts = []
    for job in host["jobs"]:
        require(job["command"] in ALLOWED_COMMANDS and sha256(job["specPath"]) == job["specSha256"], "Job/spec alterado ou comando não permitido.")
        p = Path(job["receiptPath"])
        if not p.is_file():
            raise PendingNativeResults(f"Recibo nativo ausente para {job['id']}; nenhuma sessão é acionada pelo script.")
        receipt = read_json(p)
        require(receipt.get("contract") == "rmv1.emission.receipt" and receipt.get("schemaVersion") == 1, "Contrato de recibo nativo inválido.")
        require(receipt.get("requestId") == host["requestId"] and receipt.get("jobId") == job["id"], "Recibo pertence a outro job/run.")
        require(Path(receipt["modelPath"]).resolve() == Path(host["modelPath"]).resolve() and guid(receipt["modelGuid"]) == guid(host["modelGuid"]), "Recibo pertence a outro modelo.")
        require(receipt.get("specSha256") == job["specSha256"] and receipt.get("status") == "success", "Execução nativa falhou ou usou outra spec.")
        proof = receipt.get("materialsValidation", {})
        evidence = host["materialsEvidence"]
        require(proof.get("readyForEmission") is True and proof.get("readbackVerified") is True
                and Path(proof.get("path", "")).resolve() == Path(evidence["path"]).resolve()
                and proof.get("sha256") == evidence["sha256"] and proof.get("proofHash") and proof.get("readbackProofHash"),
                "Recibo não comprova materiais ReadyForEmission/readback da revisão selecionada.")
        outputs = {str(Path(o["path"]).resolve()): o for o in receipt.get("outputs", [])}
        for output in job["requiredOutputs"]:
            path = Path(output).resolve()
            require(path.is_relative_to(run) and str(path) in outputs and path.is_file(), "Saída nativa esperada não foi comprovada.")
            require(sha256(path) == outputs[str(path)]["sha256"] and path.stat().st_size == outputs[str(path)]["bytes"], "Saída diverge do recibo nativo.")
            if path.suffix.lower() == ".dwg":
                dwg_signature(path)
                validations = receipt.get("dwgValidation", [])
                valid = [v for v in validations if Path(v["path"]).resolve() == path]
                require(len(valid) == 1 and valid[0].get("readable") is True and valid[0].get("proxyEntityCount") == 0
                        and valid[0].get("advanceSteelEntityCount") == 0
                        and valid[0].get("entityCount", 0) > 0, "DWG AutoCAD precisa de readback nativo sem entidades proxy/AS.")
        log = Path(job["specPath"]+".log")
        if log.is_file():
            require(re.search(r"\bERRO\b|\bEXCEPTION\b", log.read_text(encoding="utf-8-sig", errors="replace"), re.I) is None,
                    f"Log nativo contém erro: {log}")
        receipts.append(receipt)
    return receipts


def pdf_pages(source, sheets, cfg, package):
    from pypdf import PdfReader, PdfWriter
    reader = PdfReader(source, strict=True)
    require(not reader.is_encrypted and len(reader.pages) == len(sheets), "Quantidade de páginas PDF não corresponde à seleção explícita.")
    bookmarks = {}
    def walk(entries):
        for entry in entries:
            if isinstance(entry, list):
                walk(entry)
            else:
                try:
                    number = reader.get_destination_page_number(entry)
                    bookmarks.setdefault(number, []).append(str(entry.title))
                except (KeyError, ValueError, AttributeError):
                    pass
    walk(reader.outline)
    report = []
    for i, (page, sheet) in enumerate(zip(reader.pages, sheets)):
        w, h = float(page.mediabox.width)*25.4/72, float(page.mediabox.height)*25.4/72
        desired = sorted([cfg.get("paperWidthMm", 841), cfg.get("paperHeightMm", 594)])
        require(all(abs(a-b) < 2 for a, b in zip(sorted([w, h]), desired)), "Formato de página diverge da configuração.")
        text = page.extract_text() or ""
        require(len(text.strip()) >= cfg.get("minimumPdfTextCharacters", 30), f"Página {i+1} sem texto suficiente; conferir publicação.")
        code = sheet["code"]
        matching = any(re.search(r"(?<![A-Za-z0-9])"+re.escape(code)+r"(?![A-Za-z0-9])", title, re.I) for title in bookmarks.get(i, []))
        require(matching, f"Marcador da página {i+1} não comprova o código {code}; não associar por ordenação de arquivos.")
        writer = PdfWriter(); writer.add_page(page); writer.add_outline_item(code+" - "+sheet["title"], 0)
        with Path(sheet["pagePdf"]).open("wb") as stream:
            writer.write(stream)
        require(len(PdfReader(sheet["pagePdf"]).pages) == 1, "PDF avulso inválido.")
        report.append({"code": code, "sourceDwg": sheet["sourceDwg"], "page": i+1, "widthMm": w, "heightMm": h,
                       "bookmarkVerified": True, "textCharacters": len(text), "pdf": record(sheet["pagePdf"], "sheet_pdf")})
    book = package/FOLDERS["pdf"]/(safe_name(cfg["projectCode"])+"_REV"+safe_name(cfg["revision"])+"_Caderno.pdf")
    copy_new(Path(source), book)
    return report, book


def native_coverage(cfg, host, sheets):
    spec = cfg.get("nativeCoverageEvidence")
    if not spec and host.get("coverageReceiptPath"):
        receipt_path = Path(host["coverageReceiptPath"])
        if not receipt_path.is_file():
            raise PendingNativeResults("Recibo da cobertura nativa ainda não disponível.")
        receipt = read_json(receipt_path)
        require(receipt.get("contract") == "rmv1.emission.coverage.receipt" and receipt.get("schemaVersion") == 1
                and receipt.get("requestId") == host["requestId"] and receipt.get("status") == "success",
                "Recibo de cobertura não pertence ao run ou falhou.")
        spec = {"path": receipt["coveragePath"], "sha256": receipt["coverageSha256"]}
    require(isinstance(spec, dict), "Cobertura nativa de peças/pranchas ausente; o pacote não pode ser concluído.")
    path = existing(spec["path"], {".json"}); require(sha256(path) == spec["sha256"], "Evidência de cobertura mudou.")
    evidence = read_json(path)
    require(evidence.get("contract") == "rmv1.emission.coverage" and evidence.get("schemaVersion") == 1, "Contrato de cobertura inválido.")
    require(Path(evidence["modelPath"]).resolve() == Path(host["modelPath"]).resolve()
            and guid(evidence["modelGuid"]) == guid(host["modelGuid"])
            and evidence.get("modelSha256") == host["sourceModelSha256"], "Cobertura pertence a outro modelo/revisão.")
    require(evidence.get("profile") == cfg["profile"] and evidence.get("nativeDetailsCurrent") is True, "Detalhes nativos não estão comprovados como atuais no perfil.")
    expected, covered = evidence.get("expectedItems"), evidence.get("coveredItems")
    require(isinstance(expected, list) and isinstance(covered, list) and all(isinstance(v, str) and v for v in expected+covered), "ITEM da cobertura deve ser texto.")
    groups = evidence.get("groups", [])
    require(expected or groups, "Escopo de cobertura vazio.")
    if any(s.get("kind") == FP_KIND for s in sheets):
        require(any(g.get("kind") == FP_KIND for g in groups), "Cobertura nativa sem o grupo das folhas de planificação.")
    for group in groups:
        require(group.get("expectedMarks") and set(group["expectedMarks"]) == set(group.get("coveredMarks", []))
                and group.get("missingMarks") == [], "Cobertura por categoria incompleta.")
    require(set(expected) == set(covered) and evidence.get("missingItems") == [], "Cobertura incompleta ou contém ITEM fora do escopo.")
    selected = {str(Path(s["sourceDwg"]).resolve()): s for s in sheets}
    emitted = evidence.get("sheets", [])
    require(len(emitted) == len(selected), "Cobertura inclui pranchas alheias ou omite selecionadas.")
    for sheet in emitted:
        key = str(Path(sheet["path"]).resolve())
        require(key in selected and sheet.get("sha256") == selected[key]["sourceSha256"] and sheet.get("code") == selected[key]["code"]
                and sheet.get("valid") is True, "Prancha de cobertura diverge da seleção/hash/código.")
    return {"path": str(path), "sha256": spec["sha256"], "expectedItems": expected, "coveredItems": covered, "groups": groups,
            "nativeDetailsCurrent": True, "geometryAndCalculationApproved": False}


def parse_nc(path):
    data = Path(path).read_bytes()
    for encoding in ("utf-8-sig", "cp1252"):
        try:
            lines = data.decode(encoding).splitlines(); break
        except UnicodeDecodeError:
            continue
    else:
        raise ValueError(f"Codificação NC desconhecida: {path}")
    starts = [i for i, line in enumerate(lines) if line.strip() == "ST"]
    require(len(starts) == 1, "NC precisa conter exatamente um bloco ST.")
    values = []
    for line in lines[starts[0]+1:]:
        text = line.strip()
        if not text or text.startswith("**"):
            continue
        if len(values) == 16:
            break
        if re.fullmatch("[A-Z]{2}", text) and len(values) != 7:
            break
        values.append(text)
    require(len(values) == 16, "Cabeçalho NC ST incompleto; não produzir quantidade/massa fictícia.")
    require(re.fullmatch(r"[1-9][0-9]*", values[5]) is not None, "Quantidade NC inválida.")
    require(values[3] and values[4], "ITEM/material NC ausentes.")
    return {"item": values[3], "material": values[4], "quantity": int(values[5]), "description": values[6],
            "profileCode": values[7], "lengthHeader": values[8], "heightHeader": values[9], "widthHeader": values[10],
            "thicknessHeaders": values[11]+" / "+values[12], "weightCoefficientHeader": values[14],
            "source": str(Path(path).resolve()), "calculatedMassKg": None}


def existing_fabrication(cfg, host, coverage, package):
    records, nc_rows = [], []
    allowed_items = set(coverage["expectedItems"])
    for item in cfg.get("existingFabricationFiles", []):
        kind = item.get("kind"); require(kind in {"nc", "dxf"}, "Apenas NC/DXF existentes são admitidos nesta ponte.")
        suffix = {".nc", ".nc1"} if kind == "nc" else {".dxf"}
        path = existing(item["path"], suffix)
        require(isinstance(item.get("item"), str) and item["item"] in allowed_items, "Arquivo de fabricação fora do escopo ITEM autorizado.")
        require(item.get("sourceModelSha256") == host["sourceModelSha256"] and item.get("nativeValidationState") == "current",
                "Arquivo NC/DXF sem proveniência da revisão nativa atual.")
        require(sha256(path) == item["sha256"], "NC/DXF existente mudou.")
        if kind == "nc":
            row = parse_nc(path); require(row["item"] == item["item"], "ITEM do cabeçalho NC diverge do manifesto."); nc_rows.append(row)
        else:
            raw = path.read_bytes()
            require(len(raw) > 100 and (b"SECTION" in raw[:2048] or raw.startswith(b"AutoCAD Binary DXF")), "DXF existente inválido.")
        target = package/FOLDERS[kind]/path.name
        copy_new(path, target)
        records.append({**record(target, kind), "item": item["item"], "source": str(path), "generationCalled": False})
    return records, nc_rows


def materials_package(host, receipts, package):
    evidence = host["materialsEvidence"]; source = existing(evidence["path"], {".json"})
    require(sha256(source) == evidence["sha256"], "Evidência de materiais alterada após o readback.")
    data = read_json(source)
    require(data.get("ReadyForEmission") is True and data.get("ReadbackVerified") is True
            and not data.get("Errors") and not data.get("EmissionPending")
            and Path(data["ModelPath"]).resolve() == Path(host["modelPath"]).resolve()
            and data.get("Profile") == host["profile"]
            and data.get("ModelSha256", "").lower() == host["sourceModelSha256"].lower(),
            "Materiais incompletos ou de outro perfil/modelo/revisão.")
    for receipt in receipts:
        proof = receipt["materialsValidation"]
        require(proof["proofHash"] == data.get("ProofHash") and proof["readbackProofHash"] == data.get("ReadbackProofHash"),
                "Prova de materiais difere do recibo nativo.")
    rows = data.get("GlobalRows", [])
    require(rows and all(isinstance(r.get("Item"), str) and r["Item"] for r in rows), "Lista de materiais sem ITEM textual.")
    require(len({r["Item"] for r in rows}) == len(rows), "ITEM duplicado na lista consolidada.")
    require(all(type(r.get("Quantity")) is int and r["Quantity"] > 0 for r in rows), "Quantidade de materiais inválida.")
    target = package/FOLDERS["excel"]/"Materiais_RMV1.json"; copy_new(source, target)
    csv_path = package/FOLDERS["excel"]/"Materiais_RMV1.csv"
    fields = ["Item", "Quantity", "NativeName", "NativeProfile", "Kind", "Material", "LengthMm", "WidthMm", "ThicknessMm", "UnitMassKg", "TotalMassKg"]
    with csv_path.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream, delimiter=";"); writer.writerow(fields)
        for row in rows:
            writer.writerow([row.get(k) for k in fields])
    return data, [record(target, "materials_json"), record(csv_path, "materials_csv")]


def workbook(cfg, sheets, coverage, nc_rows, package, materials):
    from openpyxl import Workbook, load_workbook
    from openpyxl.styles import Alignment, Font, PatternFill
    from openpyxl.worksheet.table import Table, TableStyleInfo
    book = Workbook(); book.remove(book.active)
    def table(name, headers, rows, widths):
        ws = book.create_sheet(name); ws.append(headers)
        for row in rows:
            ws.append(row)
        ws.freeze_panes = "A2"; ws.auto_filter.ref = ws.dimensions
        for cell in ws[1]:
            cell.fill = PatternFill("solid", fgColor="17324D"); cell.font = Font(color="FFFFFF", bold=True)
            cell.alignment = Alignment(vertical="center", wrap_text=True)
        for i, width in enumerate(widths, 1):
            ws.column_dimensions[ws.cell(1, i).column_letter].width = width
        if rows:
            t = Table(displayName="T_"+re.sub("[^A-Za-z0-9]", "", name), ref=ws.dimensions)
            t.tableStyleInfo = TableStyleInfo(name="TableStyleMedium2", showRowStripes=True); ws.add_table(t)
        return ws
    docs = table("Documentos", ["Código", "Título", "Categoria", "Revisão", "DWG de origem", "PDF"],
                 [[s["code"], s["title"], s["kind"], cfg["revision"], s["sourceDwg"], Path(s["pagePdf"]).name] for s in sheets], [18, 50, 18, 12, 80, 24])
    for row in docs.iter_rows(min_row=2):
        row[0].number_format = "@"; row[3].number_format = "@"
    scope = table("Cobertura", ["ITEM", "Coberto em detalhe atual", "Condição"],
                  [[item, "Sim", "A conferir tecnicamente"] for item in coverage["expectedItems"]], [18, 30, 45])
    for row in scope.iter_rows(min_row=2):
        row[0].number_format = "@"
    fields = ["Item", "Quantity", "NativeName", "NativeProfile", "Kind", "Material", "LengthMm", "WidthMm", "ThicknessMm", "UnitMassKg", "TotalMassKg"]
    bom = table("Materiais", ["ITEM", "Qtd.", "Nome nativo", "Perfil nativo", "Tipo", "Material", "Comprimento mm", "Largura mm", "Espessura mm", "Massa un. kg", "Massa total kg"],
                [[r.get(k) for k in fields] for r in materials["GlobalRows"]], [15, 10, 35, 35, 16, 22, 20, 20, 20, 20, 22])
    for row in bom.iter_rows(min_row=2):
        row[0].number_format = "@"
    if nc_rows:
        nc = table("NC existentes", ["ITEM", "Qtd.", "Descrição NC", "Material", "Comprimento ST", "Altura ST", "Largura ST", "Espessuras ST", "Coef. peso ST", "Origem"],
                   [[r[k] for k in ("item", "quantity", "description", "material", "lengthHeader", "heightHeader", "widthHeader", "thicknessHeaders", "weightCoefficientHeader", "source")] for r in nc_rows],
                   [15, 10, 35, 22, 22, 20, 20, 24, 22, 80])
        for row in nc.iter_rows(min_row=2):
            row[0].number_format = "@"
    limitations = [["Emissor", "R.M.V1"], ["Perfil", cfg["profile"]], ["Origem", cfg["modelPath"]],
                   ["Fabricação gerada nesta emissão", "Não"], ["Numeração global executada", "Não"],
                   ["Lista de materiais", "Inventário nativo R.M.V1 com readback e prova da seleção"],
                   ["Origem das massas", "Medição nativa conferida; valores não calculados por cabeçalhos NC"],
                   ["Aprovação estrutural/geométrica", "Pendente de responsável técnico"], ["Liberação de fabricação", "Não liberada pelo script"]]
    table("Origem e limites", ["Campo", "Valor"], limitations, [38, 110])
    path = package/FOLDERS["excel"]/(safe_name(cfg["projectCode"])+"_REV"+safe_name(cfg["revision"])+"_Documentos_e_Referencias.xlsx")
    book.save(path)
    verify = load_workbook(path, read_only=True, data_only=False)
    require(verify["Documentos"].max_row == len(sheets)+1 and verify["Cobertura"].max_row == len(coverage["expectedItems"])+1, "Planilha salva diverge da cobertura.")
    require([row[0] for row in verify["Cobertura"].iter_rows(min_row=2, values_only=True)] == coverage["expectedItems"], "ITEM textual perdeu zeros na planilha.")
    require([row[0] for row in verify["Materiais"].iter_rows(min_row=2, values_only=True)] == [r["Item"] for r in materials["GlobalRows"]], "ITEM textual perdeu zeros na lista de materiais.")
    verify.close()
    return record(path, "xlsx")


def make_grd(cfg, sheets, pdf_report, fabrication, package):
    from reportlab.lib import colors
    from reportlab.lib.enums import TA_LEFT
    from reportlab.lib.pagesizes import A4, landscape
    from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
    from reportlab.lib.units import mm
    from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Table, TableStyle
    styles = getSampleStyleSheet()
    styles.add(ParagraphStyle("RMVCell", fontName="Helvetica", fontSize=8, leading=10, alignment=TA_LEFT))
    base = package/FOLDERS["grd"]/("LD_GRD_"+safe_name(cfg["projectCode"])+"_REV"+safe_name(cfg["revision"]))
    path = base.parent/(base.name+".pdf")
    doc = SimpleDocTemplate(str(path), pagesize=landscape(A4), rightMargin=13*mm, leftMargin=13*mm, topMargin=12*mm, bottomMargin=14*mm)
    e = lambda x: html.escape(str(x))
    flow = [Paragraph("LISTA DE DOCUMENTOS E GUIA DE REMESSA", styles["Title"]),
            Paragraph(f"R.M.V1 | {e(cfg['projectCode'])} | Revisão {e(cfg['revision'])} | T.E. {e(cfg['issueType'])}", styles["Heading2"]),
            Paragraph("Pacote preparado para conferência técnica. Assinaturas e liberação de fabricação não são geradas automaticamente.", styles["Normal"]), Spacer(1, 5*mm)]
    rows = [["Código", "Título", "Tipo", "Rev.", "PDF"]]
    for sheet in sheets:
        rows.append([Paragraph(e(v), styles["RMVCell"]) for v in [sheet["code"], sheet["title"], sheet["kind"], cfg["revision"], Path(sheet["pagePdf"]).name]])
    table = Table(rows, colWidths=[28*mm, 95*mm, 25*mm, 15*mm, 100*mm], repeatRows=1)
    table.setStyle(TableStyle([("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#17324D")), ("TEXTCOLOR", (0, 0), (-1, 0), colors.white),
                               ("FONTNAME", (0, 0), (-1, 0), "Helvetica-Bold"), ("FONTSIZE", (0, 0), (-1, -1), 8),
                               ("VALIGN", (0, 0), (-1, -1), "TOP"), ("GRID", (0, 0), (-1, -1), 0.4, colors.HexColor("#B6C4D1")),
                               ("TOPPADDING", (0, 0), (-1, -1), 6), ("BOTTOMPADDING", (0, 0), (-1, -1), 6)]))
    flow.extend([table, Spacer(1, 5*mm)])
    counts = Counter(x["kind"] for x in fabrication)
    flow.append(Paragraph(f"Conteúdo: {len(sheets)} pranchas PDF e DWG; {counts['nc']} NC e {counts['dxf']} DXF existentes e selecionados. Nenhum NC/DXF foi gerado nesta emissão.", styles["Normal"]))
    flow.append(Spacer(1, 5*mm))
    flow.append(Paragraph("Emitido por: __________________________   Data: __________    Recebido por: __________________________", styles["Normal"]))
    def footer(canvas, document):
        canvas.setFont("Helvetica", 8); canvas.drawString(13*mm, 8*mm, "R.M.V1 - Documento de controle de remessa")
        canvas.drawRightString(284*mm, 8*mm, str(document.page))
    doc.build(flow, onFirstPage=footer, onLaterPages=footer)
    from pypdf import PdfReader
    require(len(PdfReader(path).pages) >= 1, "GRD PDF inválida.")
    html_rows = "".join("<tr>"+"".join("<td>"+e(v)+"</td>" for v in [s["code"], s["title"], cfg["revision"], Path(s["pagePdf"]).name])+"</tr>" for s in sheets)
    html_path = base.parent/(base.name+".html")
    html_path.write_text('<!doctype html><html lang="pt-BR"><meta charset="utf-8"><title>R.M.V1 LD/GRD</title><body><h1>R.M.V1 - Lista de documentos e GRD</h1><p>Pacote para conferência técnica. Sem aprovação automática.</p><table border="1"><tr><th>Código</th><th>Título</th><th>Rev.</th><th>PDF</th></tr>'+html_rows+'</table></body></html>', encoding="utf-8")
    return [record(path, "grd_pdf"), record(html_path, "grd_html")]


def archive_update_sidecars(state, package, run):
    archived = []
    plain_root = (package/FOLDERS["plain"]).resolve()
    for sheet in state["sheets"]:
        sidecar = Path(sheet["plainDwg"]).with_suffix(".upd")
        if not sidecar.exists():
            continue
        require(not sidecar.is_symlink() and sidecar.resolve().is_relative_to(plain_root), "UPD fora da saída AutoCAD desta emissão.")
        require(sidecar.stat().st_size <= 1048576 and b"E\x00x\x00t\x00D\x00o\x00c\x00_\x00U\x00p\x00d\x00R\x00e\x00q\x00" in sidecar.read_bytes()[:512], "UPD desconhecido na saída AutoCAD; preservado para revisão.")
        destination = run/"working"/"as-sidecars"/sidecar.name
        before = sha256(sidecar)
        require(not destination.exists(), "Arquivo auxiliar já arquivado; conferir antes de repetir.")
        destination.parent.mkdir(parents=True, exist_ok=True)
        sidecar.rename(destination)
        require(sha256(destination) == before, "Arquivo auxiliar divergiu ao arquivar.")
        archived.append(record(destination, "advance_steel_update_sidecar"))
    if archived:
        write_json(run/"native-sidecars.json", {"archivedOutsidePackage": archived})


def finalize(run_path):
    run = Path(run_path).resolve(); state = read_json(run/"run.json")
    report_path = run/"relatorio-emissao.json"
    require(state.get("contract") == "rmv1.emission.run", "Run desconhecido.")
    if state["status"] in {"SYNTHETIC_TEST_ONLY", "ARTIFACTS_VERIFIED_REQUIRES_TECHNICAL_AND_VISUAL_REVIEW"}:
        previous = read_json(report_path)
        try:
            verify_protected(state)
            for f in previous["files"]:
                require(Path(f["path"]).is_file() and sha256(f["path"]) == f["sha256"], "Pacote emitido foi alterado.")
            return {**previous, "reusedWithoutWrites": True}
        except (ValueError, OSError) as ex:
            return {"status": "BLOCKED_PACKAGE_CHANGED", "error": str(ex), "completeArtifactCoverage": False, "fabricationReleased": False}
    require(state["status"] == "PREPARED_AWAITING_BOUND_NATIVE_EXECUTOR", "Run bloqueado; preparar nova rodada explícita.")
    cfg = read_json(run/"config.snapshot.json"); host = read_json(run/"host-request.json")
    require(sha256(run/"config.snapshot.json") == state["configSnapshotSha256"] and sha256(run/"host-request.json") == state["hostRequestSha256"], "Manifesto/config do run foi alterado.")
    package = run/"pacote"
    try:
        verify_protected(state)
        receipts = verify_receipts(host, run)
        # AS may write its binary update request alongside a plain DWG. Preserve it
        # as execution evidence, outside the deliverable; unknown files still block.
        archive_update_sidecars(state, package, run)
        for s in state["sheets"]:
            require(sha256(s["nativeCopy"]) == s["sourceSha256"], "Cópia nativa do pacote foi alterada pelo executor.")
        coverage = native_coverage(cfg, host, state["sheets"])
        materials, material_files = materials_package(host, receipts, package)
        pdf_source = Path(host["jobs"][0]["requiredOutputs"][0])
        pages, book = pdf_pages(pdf_source, state["sheets"], cfg, package)
        fabrication, nc_rows = existing_fabrication(cfg, host, coverage, package)
        excel = workbook(cfg, state["sheets"], coverage, nc_rows, package, materials)
        grd = make_grd(cfg, state["sheets"], pages, fabrication, package)
        coverage_output = package/FOLDERS["report"]/"Cobertura_RMV1.json"
        write_json(coverage_output, {"nativeCoverage": coverage, "sheetPdfChecks": pages, "fabricationReleased": False,
                                     "engineeringApproved": False, "visualReviewApproved": False})
        verify_protected(state)
        all_files = [record(p) for p in sorted(package.rglob("*")) if p.is_file()]
        expected_files = {str(Path(s[k]).resolve()) for s in state["sheets"] for k in ("nativeCopy", "plainDwg", "pagePdf")}
        expected_files.update([str(book.resolve()), excel["path"], str(coverage_output.resolve())])
        expected_files.update(f["path"] for f in grd+fabrication+material_files)
        require({f["path"] for f in all_files} == expected_files, "Pacote inclui arquivo alheio ou omite produto esperado.")
        status = "SYNTHETIC_TEST_ONLY" if cfg.get("syntheticTestOnly") is True else "ARTIFACTS_VERIFIED_REQUIRES_TECHNICAL_AND_VISUAL_REVIEW"
        result = {"contract": "rmv1.emission.report", "schemaVersion": 1, "requestId": state["requestId"], "status": status,
                  "completeArtifactCoverage": True, "nativeCoverage": coverage, "sheetPdfChecks": pages,
                  "nativeReceipts": [{"jobId": r["jobId"], "status": r["status"]} for r in receipts],
                  "files": all_files, "excel": excel, "grd": grd, "book": record(book),
                  "materials": {"proofHash": materials["ProofHash"], "readbackVerified": True, "files": material_files},
                  "missingFabricationProducts": [kind.upper()+" existente não disponível no escopo" for kind in ("nc", "dxf") if not any(f["kind"] == kind for f in fabrication)],
                  "fabricationReleased": False, "engineeringApproved": False, "visualReviewApproved": False,
                  "sourceFilesUnchanged": True, "globalNumberingCalled": False, "fabricationGenerated": False,
                  "hostCalledByScripts": False, "packageDirectory": str(package)}
        state["status"] = status
    except PendingNativeResults as ex:
        result = {"contract": "rmv1.emission.report", "schemaVersion": 1, "requestId": state["requestId"],
                  "status": "AWAITING_NATIVE_RESULTS", "error": str(ex), "completeArtifactCoverage": False,
                  "fabricationReleased": False, "hostCalledByScripts": False}
    except Exception as ex:
        result = {"contract": "rmv1.emission.report", "schemaVersion": 1, "requestId": state["requestId"],
                  "status": "BLOCKED_INCOMPLETE_OR_INVALID", "error": str(ex), "completeArtifactCoverage": False,
                  "fabricationReleased": False, "engineeringApproved": False, "hostCalledByScripts": False,
                  "globalNumberingCalled": False, "fabricationGenerated": False, "packageDirectory": str(package)}
        state["status"] = result["status"]
    write_json(report_path, result); write_json(run/"run.json", state)
    return result


def dependencies():
    checks = {name: importlib.util.find_spec(name) is not None for name in ("pypdf", "openpyxl", "reportlab")}
    return {"python": sys.executable, "packages": checks, "ready": all(checks.values()), "hostCalled": False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["preparar", "finalizar", "verificar-dependencias"])
    parser.add_argument("--config", type=Path); parser.add_argument("--run", type=Path)
    args = parser.parse_args()
    if args.mode == "preparar":
        require(args.config, "--config obrigatório."); result = prepare(args.config)
    elif args.mode == "finalizar":
        require(args.run, "--run obrigatório."); result = finalize(args.run)
    else:
        result = dependencies()
    summary = {k: v for k, v in result.items() if k not in {"files", "sheetPdfChecks", "grd", "excel", "book", "nativeCoverage"}}
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    return 2 if result.get("status", "").startswith("BLOCKED") or result.get("status") == "AWAITING_NATIVE_RESULTS" or result.get("ready") is False else 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (ValueError, KeyError, OSError, TypeError) as error:
        print(json.dumps({"status": "REJECTED", "error": str(error), "hostCalled": False}, ensure_ascii=False))
        raise SystemExit(2)
