"""R.M.V1 local API/MCP client. Standard library only; no UI, COM, commands or process control.

CLI: list | call SESSION ACTION --expected-sha256 HASH | result SESSION REQUEST
MCP: --serve (JSON-RPC 2.0, UTF-8 newline-delimited stdio).
"""
from __future__ import annotations
import argparse
import ctypes
from datetime import datetime, timezone
import hashlib
import json
import math
import ntpath
import os
from pathlib import Path
import re
import sys
import time
import uuid

READS = frozenset({"inspect", "plan", "materials-plan", "verify", "drawing-data", "platform-status"})
WRITES = frozenset({"configure", "adopt", "generate", "materials-apply", "deliver", "platform-generate", "platform-materials", "platform-deliver", "platform-full", "platform-tags", "platform-resume", "platform-refine", "fill-missing-marks"})
SESSION_RE = re.compile(r"[1-9][0-9]*-[0-9a-fA-F]{32}\Z")
REQUEST_RE = re.compile(r"[0-9a-fA-F]{32}\Z")
SHA_RE = re.compile(r"[0-9a-fA-F]{64}\Z")
PROFILES = ["PLATAFORMA_GUARDA_CORPO", "PLATAFORMA_PECAS", "TANQUE", "CHUTE", "ESTRUTURA"]
KINDS = ["conjuntos", "ligacoes", "chapas", "vigas"]
BOOL_FIELDS = {"plates", "beams", "assemblies", "connectionSheets", "includeRailing", "includeStairs", "fillMissingMarks", "plateDevelopments", "mergePartSheets", "wholeModel"}
PLATFORM_FIELDS = {'arrangement','elevations','bases','tables','annotations','dimensions','quality','pdf','dwg','nc','compact'}
CONFIG_FIELDS = BOOL_FIELDS | {"profile", "maximumPlateSheets", "handles", "sheetOrder", "issue", "platform"}
MAX_REQUEST_BYTES = 65536
PROTOCOLS = ("2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05")


class ApiError(Exception):
    pass


def strict_json(raw):
    def unique(pairs):
        out = {}
        for key, value in pairs:
            if key in out:
                raise ApiError("Chave JSON repetida: " + key)
            out[key] = value
        return out
    def constant(value):
        raise ApiError("Número JSON não finito: " + value)
    try:
        return json.loads(raw, object_pairs_hook=unique, parse_constant=constant)
    except (ValueError, UnicodeError, RecursionError) as ex:
        raise ApiError("JSON inválido: " + str(ex)) from ex


def encoded(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, sort_keys=True, separators=(",", ":")).encode("utf-8")


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def validate_wait(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or not 0 <= value <= 55:
        raise ApiError("wait_seconds deve estar entre 0 e 55.")


def same_model(a, b):
    return isinstance(a, str) and isinstance(b, str) and ntpath.isabs(a) and ntpath.isabs(b) and ntpath.normcase(ntpath.normpath(a)) == ntpath.normcase(ntpath.normpath(b))


def same_guid(a, b):
    try:
        return uuid.UUID(a.strip("{}")) == uuid.UUID(b.strip("{}"))
    except (ValueError, AttributeError, TypeError):
        return False


def pid_alive(pid):
    """Read-only liveness check. Never use os.kill(pid, 0) on Windows."""
    if os.name != "nt":
        try:
            os.kill(pid, 0)
            return True
        except ProcessLookupError:
            return False
        except PermissionError:
            return None
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.GetExitCodeProcess.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_ulong)]
    kernel.GetExitCodeProcess.restype = ctypes.c_int
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    handle = kernel.OpenProcess(0x1000, 0, pid)  # PROCESS_QUERY_LIMITED_INFORMATION only
    if not handle:
        return None if ctypes.get_last_error() == 5 else False
    try:
        code = ctypes.c_ulong()
        return code.value == 259 if kernel.GetExitCodeProcess(handle, ctypes.byref(code)) else None
    finally:
        kernel.CloseHandle(handle)


def validate_config(value):
    if not isinstance(value, dict) or set(value) - CONFIG_FIELDS:
        raise ApiError("Configuração contém campos desconhecidos.")
    if value.get("profile") not in PROFILES:
        raise ApiError("Perfil explícito inválido.")
    for key in BOOL_FIELDS & set(value):
        if type(value[key]) is not bool:
            raise ApiError("Campo booleano inválido: " + key)
    handles = value.get("handles", [])
    if not isinstance(handles, list) or len(handles) > 10000 or any(not isinstance(h, str) or re.fullmatch(r"[0-9a-fA-F]{1,32}", h) is None for h in handles):
        raise ApiError("Handles devem ser uma lista de identificadores hexadecimais.")
    if len({h.upper() for h in handles}) != len(handles):
        raise ApiError("Handle repetido no escopo.")
    whole = value.get("wholeModel") is True
    if value['profile']=='PLATAFORMA_GUARDA_CORPO' and not whole:
        raise ApiError('A rotina da plataforma exige wholeModel=true; lotes separados usam o perfil de estrutura.')
    if 'platform' in value:
        stages=value['platform']
        if value['profile']!='PLATAFORMA_GUARDA_CORPO' or not whole or not isinstance(stages,dict) or set(stages)-PLATFORM_FIELDS or any(type(v) is not bool for v in stages.values()):
            raise ApiError('Opções da plataforma exigem seu perfil, modelo completo e etapas booleanas conhecidas.')
    if whole == bool(handles):
        raise ApiError("Declare exatamente um escopo: wholeModel=true OU handles não vazios.")
    if "maximumPlateSheets" in value and (type(value["maximumPlateSheets"]) is not int or not 0 <= value["maximumPlateSheets"] <= 99):
        raise ApiError("maximumPlateSheets deve ser inteiro de 0 a 99.")
    if "sheetOrder" in value:
        rows = value["sheetOrder"]
        if not isinstance(rows, list) or len(rows) != 4:
            raise ApiError("sheetOrder deve conter os quatro grupos uma vez.")
        kinds, prefixes = set(), set()
        for row in rows:
            if not isinstance(row, dict) or set(row) != {"kind", "prefix", "start", "processKey", "expectedSelector"}:
                raise ApiError("Campos inválidos em sheetOrder.")
            kind = row["kind"]
            if kind not in KINDS or kind in kinds:
                raise ApiError("Grupo inválido/repetido em sheetOrder.")
            kinds.add(kind)
            prefix = row["prefix"]
            if not isinstance(prefix, str) or re.fullmatch(r"[A-Za-z][A-Za-z0-9_-]{0,15}", prefix) is None or prefix.upper() in prefixes:
                raise ApiError("Prefixo inválido/repetido.")
            prefixes.add(prefix.upper())
            if type(row["start"]) is not int or not 1 <= row["start"] <= 999999:
                raise ApiError("Início de sequência inválido.")
            if type(row["processKey"]) is not int or not 0 <= row["processKey"] <= 2147483647:
                raise ApiError("Chave de processo inválida.")
            expected = 13 if kind in ("conjuntos", "ligacoes") else 15
            if type(row["expectedSelector"]) is not int or row["expectedSelector"] != expected:
                raise ApiError("Seletor deve corresponder ao grupo selecionado.")
    if "issue" in value:
        issue = value["issue"]
        fields = {"projectCode", "projectName", "revision", "issueType", "includeBom"}
        if not isinstance(issue, dict) or set(issue) - fields:
            raise ApiError("Campos de emissão desconhecidos.")
        for key in (fields - {"includeBom"}) & set(issue):
            if not isinstance(issue[key], str) or len(issue[key]) > 256:
                raise ApiError("Texto de emissão inválido: " + key)
        if "issueType" in issue and issue["issueType"] not in list("ABCDEFGH"):
            raise ApiError("Finalidade de emissão inválida.")
        if "includeBom" in issue and type(issue["includeBom"]) is not bool:
            raise ApiError("includeBom deve ser booleano.")
    return value


class ApiClient:
    def __init__(self, root=None, alive=pid_alive, now=None):
        # root is a library-only test hook. CLI/MCP never accepts a root/session/queue path.
        if root is None:
            local = os.environ.get("LOCALAPPDATA")
            if not local:
                raise ApiError("LOCALAPPDATA não disponível neste executor.")
            root = Path(local) / "R.M.V1" / "API"
        self.root = Path(root).resolve()
        self.alive = alive
        self.now = now or (lambda: datetime.now(timezone.utc))

    def path(self, session_id, *tail):
        if not isinstance(session_id, str) or SESSION_RE.fullmatch(session_id) is None:
            raise ApiError("session_id inválido; use a identidade retornada por list_sessions.")
        raw_session = self.root / session_id
        if raw_session.is_symlink() or (hasattr(raw_session, "is_junction") and raw_session.is_junction()):
            raise ApiError("Pasta de sessão não pode ser link/junction.")
        session = raw_session.resolve()
        if session.parent != self.root or session.name.lower() != session_id.lower():
            raise ApiError("Pasta de sessão fora da raiz local permitida.")
        path = session.joinpath(*tail).resolve()
        if path != session and session not in path.parents:
            raise ApiError("Caminho de API fora da sessão.")
        return path

    def read(self, path, max_bytes=16 * 1024 * 1024):
        with Path(path).open("rb") as stream:
            raw = stream.read(max_bytes + 1)
        if len(raw) > max_bytes:
            raise ApiError("Arquivo API excede limite de leitura.")
        value = strict_json(raw.decode("utf-8-sig"))
        if not isinstance(value, dict):
            raise ApiError("Objeto JSON de API esperado.")
        return value

    def session(self, session_id, fresh=True):
        value = self.read(self.path(session_id, "session.json"), 262144)
        if value.get("contract") != "rmv1.api.session" or value.get("version") != 1 or value.get("sessionId") != session_id:
            raise ApiError("Contrato/identidade de sessão inválidos.")
        pid = value.get("pid")
        if type(pid) is not int or pid < 1 or not session_id.startswith(str(pid) + "-"):
            raise ApiError("PID não corresponde à identidade da sessão.")
        if not fresh and value.get("status") == "stopped":
            return value  # Historical receipt lookup only, never submission.
        if not same_model(value.get("modelPath"), value.get("modelPath")) or not same_guid(value.get("modelGuid"), value.get("modelGuid")) or SHA_RE.fullmatch(value.get("modelSha256", "")) is None:
            raise ApiError("Vínculo do modelo/sessão inválido.")
        # Never dispatch to a JSON-provided directory. It may only confirm our derived directory.
        if "queueDirectory" in value and Path(value["queueDirectory"]).resolve() != self.path(session_id):
            raise ApiError("queueDirectory diverge da pasta derivada da sessão.")
        if fresh:
            try:
                updated = datetime.fromisoformat(value["updatedAtUtc"].replace("Z", "+00:00"))
                if updated.tzinfo is None:
                    raise ValueError("UTC obrigatório")
                age = (self.now() - updated).total_seconds()
            except (KeyError, TypeError, ValueError) as ex:
                raise ApiError("Data da sessão inválida.") from ex
            if not -30 <= age <= 300:
                raise ApiError("Sessão desatualizada; não será enfileirado pedido.")
            if self.alive(pid) is False:
                raise ApiError("O processo desta sessão não está ativo.")
        return value

    def list_sessions(self):
        sessions = []
        if self.root.is_dir():
            for entry in self.root.iterdir():
                if SESSION_RE.fullmatch(entry.name) is None:
                    continue
                try:
                    sessions.append(self.session(entry.name))
                except (ApiError, OSError, ValueError, TypeError):
                    continue
        return {"sessions": sorted(sessions, key=lambda s: s["updatedAtUtc"], reverse=True), "freshnessSeconds": 300, "uiAutomation": False}

    @staticmethod
    def atomic_new(path, raw):
        path.parent.mkdir(parents=True, exist_ok=True)
        tmp = path.parent / (".new-" + uuid.uuid4().hex[:12])
        try:
            with tmp.open("xb") as stream:
                stream.write(raw)
                stream.flush()
                os.fsync(stream.fileno())
            # A hard link publishes complete bytes atomically and refuses overwriting another request/receipt.
            if os.name == "nt":
                # Windows rename is atomic and refuses an existing destination.
                # Hard links are often denied in managed/OneDrive workspaces.
                os.rename(tmp, path)
            else:
                os.link(tmp, path)
        finally:
            tmp.unlink(missing_ok=True)

    def call(self, session_id, action, expected_sha=None, arguments=None, request_id=None, wait_seconds=5):
        validate_wait(wait_seconds)  # Validate before publishing any operation.
        if action not in READS | WRITES:
            raise ApiError("Ação fora da whitelist nativa.")
        if expected_sha is not None and (not isinstance(expected_sha, str) or SHA_RE.fullmatch(expected_sha) is None):
            raise ApiError("expected_model_sha256 inválido.")
        arguments = {} if arguments is None else arguments
        if action == "configure":
            validate_config(arguments)
        elif arguments != {}:
            raise ApiError("Esta ação aceita somente arguments={}; comandos/código livres não são permitidos.")
        if request_id is not None:
            if not isinstance(request_id, str) or REQUEST_RE.fullmatch(request_id) is None:
                raise ApiError("request_id deve ser UUID hex de 32 caracteres.")
            request_id = request_id.lower()
            prior_path = self.path(session_id, "client-ledger", request_id + ".json")
            if prior_path.exists():
                prior = self.read(prior_path).get("request", {})
                if prior.get("action") != action or prior.get("arguments") != arguments or (action in WRITES and (not isinstance(expected_sha, str) or expected_sha.lower() != str(prior.get("expectedModelSha256", "")).lower())) or (expected_sha is not None and expected_sha.lower() != str(prior.get("expectedModelSha256", "")).lower()):
                    raise ApiError("request_id já usado com outro conteúdo; nenhum pedido será repetido.")
                return self.result(session_id, request_id, wait_seconds)
        session = self.session(session_id)
        if session.get("ready") is not True or (action in WRITES and session.get("dirty") is not False):
            raise ApiError("Sessão ocupada ou modelo não salvo; nenhum pedido enviado.")
        if action in WRITES and session.get('jobActive'):
            raise ApiError('Execução da plataforma em andamento; consulte rmv1_job.')
        if action in WRITES:
            if not isinstance(expected_sha, str) or SHA_RE.fullmatch(expected_sha) is None:
                raise ApiError("Escrita exige expected_model_sha256 explícito da inspeção.")
            if expected_sha.lower() != session["modelSha256"].lower():
                raise ApiError("O modelo salvo mudou desde a inspeção; nenhum pedido enviado.")
        request_id = request_id or uuid.uuid4().hex
        if not isinstance(request_id, str) or REQUEST_RE.fullmatch(request_id) is None:
            raise ApiError("request_id deve ser UUID hex de32 caracteres.")
        request_id = request_id.lower()
        payload = {"contract": "rmv1.api.request", "version": 1, "requestId": request_id, "sessionId": session_id, "action": action, "modelPath": session["modelPath"], "modelGuid": session["modelGuid"], "expectedModelSha256": (expected_sha or session["modelSha256"]).lower(), "arguments": arguments}
        raw = encoded(payload)
        if len(raw) > MAX_REQUEST_BYTES:
            raise ApiError("Pedido excede64KB; reduza o escopo explícito.")
        sha = digest(raw)
        ledger_path = self.path(session_id, "client-ledger", request_id + ".json")
        request_path = self.path(session_id, "requests", request_id + ".json")
        ledger = {"contract": "rmv1.client.submission", "version": 1, "requestSha256": sha, "request": payload, "queuedAtUtc": self.now().isoformat()}
        try:
            self.atomic_new(ledger_path, encoded(ledger))
        except FileExistsError:
            old = self.read(ledger_path)
            if old.get("requestSha256") != sha or old.get("request") != payload:
                raise ApiError("request_id já usado com outro conteúdo; recibo/pedido anteriores foram preservados.")
            # Exact same request: observe only. Never requeue a consumed/unknown operation.
            return self.result(session_id, request_id, wait_seconds)
        try:
            if self.path(session_id, "results", request_id + ".json").exists() or self.path(session_id, "running", request_id + ".json").exists():
                raise ApiError("request_id já existe no host; não será reenviado.")
            self.atomic_new(request_path, raw)
        except FileExistsError:
            if request_path.read_bytes() != raw:
                raise ApiError("Outro conteúdo já ocupa este request_id; não foi sobrescrito.")
        return self.result(session_id, request_id, wait_seconds)

    def job(self, session_id, job_id, operation='status'):
        if not isinstance(job_id,str) or REQUEST_RE.fullmatch(job_id) is None or operation not in ('status','cancel'):
            raise ApiError('Execução/operação inválida.')
        s=self.session(session_id,fresh=False)
        file=Path(s.get('jobStatusPath') or '')
        model=Path(s.get('jobModelPath') or '')
        if not file.is_absolute() or not model.is_absolute() or file.name!='job.json' or file.parent.name!=job_id:
            raise ApiError('Sessão não anuncia esta execução.')
        if not file.resolve().is_relative_to(model.parent.resolve()) or file.is_symlink():
            raise ApiError('Diário fora do projeto vinculado.')
        state=self.read(file)
        if state.get('contract')!='rmv1.platform.job' or state.get('jobId')!=job_id or not same_model(state.get('modelPath'),str(model)) or not same_guid(state.get('modelGuid'),s.get('jobModelGuid')):
            raise ApiError('Diário não corresponde ao modelo/GUID/execução anunciados.')
        if operation=='cancel':
            if state.get('status')!='running' or state.get('hostPid')!=s['pid'] or self.alive(s['pid']) is not True:
                raise ApiError('Execução não está ativa; cancelamento não enviado.')
            cancel=Path(state['cancelFile'])
            if cancel.resolve()!=file.parent.resolve()/'cancel.json':raise ApiError('Destino de cancelamento inválido.')
            try:self.atomic_new(cancel,encoded({'jobId':job_id,'requestedUtc':self.now().isoformat(),'stageBoundaryOnly':True}))
            except FileExistsError:pass
            return {'status':'cancel_requested_at_stage_boundary','jobId':job_id}
        return state

    def result(self, session_id, request_id, wait_seconds=0):
        if not isinstance(request_id, str) or REQUEST_RE.fullmatch(request_id) is None:
            raise ApiError("request_id inválido.")
        validate_wait(wait_seconds)
        request_id = request_id.lower()
        # Results may be inspected after a process ends. This never publishes another request.
        self.session(session_id, fresh=False)
        ledger = self.read(self.path(session_id, "client-ledger", request_id + ".json"))
        request = ledger.get("request", {})
        sha = digest(encoded(request))
        if ledger.get("contract") != "rmv1.client.submission" or ledger.get("requestSha256") != sha or request.get("requestId") != request_id or request.get("sessionId") != session_id:
            raise ApiError("Ledger de submissão inválido.")
        result_path = self.path(session_id, "results", request_id + ".json")
        deadline = time.monotonic() + wait_seconds
        last = None
        while True:
            if result_path.exists():
                value = self.read(result_path)
                if value.get("contract") != "rmv1.api.result" or value.get("version") != 1 or value.get("requestId") != request_id or value.get("sessionId") != session_id or str(value.get("requestSha256", "")).lower() != sha or not same_model(value.get("modelPath"), request["modelPath"]) or not same_guid(value.get("modelGuid"), request["modelGuid"]):
                    raise ApiError("Resultado não corresponde ao pedido exato; não repetir a operação.")
                if value.get("status") not in {"success", "failed", "running"}:
                    raise ApiError("Status nativo desconhecido.")
                if value["status"] != "running":
                    return value
                last = value
            if time.monotonic() >= deadline:
                if last is not None:
                    return {**last, "pending": True, "retryAllowed": False, "message": "A execução nativa pode continuar. Consulte rmv1_result; não envie outra operação."}
                return {"status": "unknown", "sessionId": session_id, "requestId": request_id, "requestSha256": sha, "pending": True, "retryAllowed": False, "requestPath": str(self.path(session_id, "requests", request_id + ".json")), "resultPath": str(result_path), "message": "Sem resultado conclusivo. O pedido original foi preservado. Consulte rmv1_result; não reenviar."}
            time.sleep(min(0.1, max(0, deadline-time.monotonic())))


def config_schema():
    properties = {key: {"type": "boolean"} for key in BOOL_FIELDS}
    properties['platform']={'type':'object','additionalProperties':False,'properties':{key:{'type':'boolean'} for key in sorted(PLATFORM_FIELDS)}}
    properties.update({"profile": {"type": "string", "enum": PROFILES}, "maximumPlateSheets": {"type": "integer", "minimum": 0, "maximum": 99}, "handles": {"type": "array", "items": {"type": "string", "pattern": "^[0-9A-Fa-f]{1,32}$"}, "uniqueItems": True, "maxItems": 10000}, "sheetOrder": {"type": "array", "minItems": 4, "maxItems": 4, "items": {"type": "object", "additionalProperties": False, "required": ["kind", "prefix", "start", "processKey", "expectedSelector"], "properties": {"kind": {"type": "string", "enum": KINDS}, "prefix": {"type": "string", "pattern": "^[A-Za-z][A-Za-z0-9_-]{0,15}$"}, "start": {"type": "integer", "minimum": 1, "maximum": 999999}, "processKey": {"type": "integer", "minimum": 0, "maximum": 2147483647}, "expectedSelector": {"type": "integer", "enum": [13, 15]}}}}, "issue": {"type": "object", "additionalProperties": False, "properties": {"projectCode": {"type": "string", "maxLength": 256}, "projectName": {"type": "string", "maxLength": 256}, "revision": {"type": "string", "maxLength": 256}, "issueType": {"type": "string", "enum": list("ABCDEFGH")}, "includeBom": {"type": "boolean"}}}})
    return {"type": "object", "additionalProperties": False, "required": ["profile"], "properties": properties, "oneOf": [{"required": ["wholeModel"], "properties": {"wholeModel": {"const": True}, "handles": {"maxItems": 0}}}, {"required": ["handles"], "properties": {"wholeModel": {"const": False}, "handles": {"minItems": 1}}}]}


def tools_list():
    session = {"type": "string", "pattern": "^[1-9][0-9]*-[0-9a-fA-F]{32}$"}
    request = {"type": "string", "pattern": "^[0-9a-fA-F]{32}$"}
    sha = {"type": "string", "pattern": "^[0-9a-fA-F]{64}$"}
    wait = {"type": "number", "minimum": 0, "maximum": 55, "default": 5}
    props = {"session_id": session, "request_id": request, "expected_model_sha256": sha, "wait_seconds": wait}
    return {"tools": [
        {"name":"rmv1_job","description":"Lê o diário da execução vinculada ou solicita cancelamento entre etapas. Funciona durante comandos longos e com modelo não salvo. Não interrompe operações CAD.","inputSchema":{"type":"object","required":["session_id","job_id"],"additionalProperties":False,"properties":{"session_id":session,"job_id":request,"operation":{"type":"string","enum":["status","cancel"],"default":"status"}}},"annotations":{"readOnlyHint":False,"destructiveHint":False,"openWorldHint":False}},
        {"name": "rmv1_list_sessions", "description": "Lista sessões nativas R.M.V1 recentes, com modelo/GUID/SHA/dirty/ready. Não abre nem controla janelas.", "inputSchema": {"type": "object", "properties": {}, "additionalProperties": False}, "annotations": {"readOnlyHint": True, "openWorldHint": False}},
        {"name": "rmv1_call", "description": "Envia uma ação nativa permitida à sessão vinculada. Escritas exigem o SHA da inspeção. Timeout é desconhecido; consultar resultado, nunca reenviar com novoID.", "inputSchema": {"type": "object", "required": ["session_id", "action"], "additionalProperties": False, "properties": {**props, "action": {"type": "string", "enum": sorted((READS | WRITES)-{"configure"})}}}, "annotations": {"readOnlyHint": False, "destructiveHint": False, "idempotentHint": False, "openWorldHint": False}},
        {"name": "rmv1_configure_project", "description": "Configura perfil, escopo explícito, sequência e emissão pela API nativa. Sem comando/código livre e sem selecionar modelo por janela.", "inputSchema": {"type": "object", "required": ["session_id", "expected_model_sha256", "configuration"], "additionalProperties": False, "properties": {**props, "configuration": config_schema()}}, "annotations": {"readOnlyHint": False, "destructiveHint": False, "idempotentHint": False, "openWorldHint": False}},
        {"name": "rmv1_result", "description": "Lê o resultado do mesmo requestId, inclusive após timeout. Nunca reenfileira ou repete a operação nativa.", "inputSchema": {"type": "object", "required": ["session_id", "request_id"], "additionalProperties": False, "properties": {"session_id": session, "request_id": request, "wait_seconds": wait}}, "annotations": {"readOnlyHint": True, "openWorldHint": False}}
    ]}


def invoke_tool(client, name, args):
    if not isinstance(args, dict):
        raise ApiError("Argumentos do tool devem ser objeto.")
    allowed = {"rmv1_list_sessions": set(), "rmv1_call": {"session_id", "action", "request_id", "expected_model_sha256", "wait_seconds"}, "rmv1_configure_project": {"session_id", "configuration", "request_id", "expected_model_sha256", "wait_seconds"}, "rmv1_result": {"session_id", "request_id", "wait_seconds"}}
    allowed['rmv1_job']={'session_id','job_id','operation'}
    if name not in allowed or set(args)-allowed[name]:
        raise ApiError("Tool ou campo fora da whitelist.")
    if name=='rmv1_job':return client.job(args['session_id'],args['job_id'],args.get('operation','status'))
    if name == "rmv1_list_sessions":
        return client.list_sessions()
    if name == "rmv1_result":
        return client.result(args["session_id"], args["request_id"], args.get("wait_seconds", 0))
    action = "configure" if name == "rmv1_configure_project" else args["action"]
    if name == "rmv1_call" and action == "configure":
        raise ApiError("Use rmv1_configure_project para configuração tipada.")
    return client.call(args["session_id"], action, args.get("expected_model_sha256"), args.get("configuration", {}), args.get("request_id"), args.get("wait_seconds", 5))


def serve(client):
    initialized = False
    ready = False
    def respond(value):
        sys.stdout.buffer.write(encoded(value)+b"\n")
        sys.stdout.buffer.flush()
    for raw in sys.stdin.buffer:
        identity = None
        try:
            if len(raw) > 1024*1024:
                raise ApiError("Mensagem MCP excede1MB.")
            msg = strict_json(raw.decode("utf-8"))
            if not isinstance(msg, dict) or msg.get("jsonrpc") != "2.0" or not isinstance(msg.get("method"), str):
                respond({"jsonrpc": "2.0", "id": None, "error": {"code": -32600, "message": "Invalid Request"}})
                continue
            identity = msg.get("id")
            method, params = msg["method"], msg.get("params", {})
            if "id" not in msg:
                if method == "notifications/initialized" and initialized:
                    ready = True
                continue
            if type(identity) not in (str, int) or not isinstance(params, dict):
                respond({"jsonrpc": "2.0", "id": None, "error": {"code": -32600, "message": "Invalid Request"}})
                continue
            if method == "initialize":
                if initialized:
                    raise ApiError("Sessão MCP já inicializada.")
                protocol = params.get("protocolVersion")
                if not isinstance(protocol, str):
                    raise ApiError("protocolVersion obrigatório.")
                initialized = True
                value = {"protocolVersion": protocol if protocol in PROTOCOLS else PROTOCOLS[0], "capabilities": {"tools": {}}, "serverInfo": {"name": "rmv1-native-api", "version": "1.0.0"}, "instructions": "Use somente API nativa. Liste sessões e confira modelo/GUID/SHA. Em timeout consulte o requestId; não repita uma escrita de resultado desconhecido."}
            elif method == "ping":
                value = {}
            elif not ready:
                raise ApiError("Conclua initialize e notifications/initialized antes dos tools.")
            elif method == "tools/list":
                value = tools_list()
            elif method == "tools/call":
                try:
                    data = invoke_tool(client, params["name"], params.get("arguments", {}))
                    value = {"content": [{"type": "text", "text": json.dumps(data, ensure_ascii=False)}], "structuredContent": data, "isError": data.get("status") == "failed"}
                except (ApiError, OSError, KeyError, TypeError, ValueError) as ex:
                    value = {"content": [{"type": "text", "text": str(ex)}], "isError": True}
            else:
                respond({"jsonrpc": "2.0", "id": identity, "error": {"code": -32601, "message": "Method not found"}})
                continue
            respond({"jsonrpc": "2.0", "id": identity, "result": value})
        except (ApiError, UnicodeError, ValueError, TypeError) as ex:
            respond({"jsonrpc": "2.0", "id": identity, "error": {"code": -32700 if identity is None else -32602, "message": str(ex)}})


def main(argv=None):
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("--serve", action="store_true")
    sub = parser.add_subparsers(dest="mode")
    sub.add_parser("list")
    call = sub.add_parser("call")
    call.add_argument("session_id")
    call.add_argument("action", choices=sorted(READS | WRITES))
    call.add_argument("--expected-sha256")
    call.add_argument("--request-id")
    call.add_argument("--arguments-json", default="{}")
    call.add_argument("--wait-seconds", type=float, default=5)
    result = sub.add_parser("result")
    result.add_argument("session_id")
    result.add_argument("request_id")
    result.add_argument("--wait-seconds", type=float, default=0)
    args = parser.parse_args(argv)
    if args.serve and args.mode:
        parser.error("--serve não aceita subcomando CLI.")
    try:
        client = ApiClient()
        if args.serve:
            serve(client)
            return 0
        if args.mode == "list":
            data = client.list_sessions()
        elif args.mode == "call":
            data = client.call(args.session_id, args.action, args.expected_sha256, strict_json(args.arguments_json), args.request_id, args.wait_seconds)
        elif args.mode == "result":
            data = client.result(args.session_id, args.request_id, args.wait_seconds)
        else:
            parser.print_help(sys.stderr)
            return 2
        print(json.dumps(data, ensure_ascii=False, indent=2))
        return 1 if data.get("status") == "failed" else 0
    except (ApiError, OSError, ValueError, TypeError) as ex:
        print(json.dumps({"status": "client-error", "error": str(ex)}, ensure_ascii=False))
        return 2


if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    raise SystemExit(main())
