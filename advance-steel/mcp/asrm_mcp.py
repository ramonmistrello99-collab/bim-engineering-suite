"""AS RM 2.0 - servidor MCP (stdio) do Advance Steel para o Claude Code. (07/11/2026)

Registro no Claude Code (botão "Conectar ao Claude Code" da aba AS RM MCP, ou):
  claude mcp add --scope user as-rm -- "<RMV1.bundle>\\Contents\\runtime\\python\\python.exe" -I -X utf8 "<RMV1.bundle>\\Contents\\mcp\\asrm_mcp.py"

Como funciona:
  - ferramentas 'plugin': vão pelo pipe local \\\\.\\pipe\\asrm2-<pid> para o AS RM 2.0 dentro do Advance Steel (src/Mcp), que executa no fio
    principal, um pedido por vez, só com o AS livre. O pipe só aceita o usuário atual do Windows.
  - ferramentas 'servidor': rodam aqui, sem tocar no AS (PDFs das folhas, imagens, textos, conferência de qualidade).
  - recursos: guias de trabalho e regras BIM Engineering Suite (mcp/conhecimento/*.md, padrao_PAGold.json); prompts: revisões de sênior.
Só biblioteca padrão do Python; PyMuPDF (pymupdf/fitz) e Pillow do runtime do pacote para as folhas.

Teste rápido sem Claude Code:
  python -I -X utf8 asrm_mcp.py --listar            (ferramentas)
  python -I -X utf8 asrm_mcp.py --chamar sessoes '{}'
"""
from __future__ import annotations

import base64
import ctypes
import ctypes.wintypes as wt
import datetime
import glob
import io
import json
import math
import os
import re
import struct
import subprocess
import sys
import time
import traceback

AQUI = os.path.dirname(os.path.abspath(__file__))
NOME, VERSAO = 'as-rm', '2.0.0'
PROTOCOLO_PIPE = 1
PROTOCOLOS_MCP = ('2025-11-25', '2025-06-18', '2025-03-26', '2024-11-05')
PASTA_MCP = os.environ.get('ASRM2_MCP_PASTA') or os.path.join(os.environ.get('LOCALAPPDATA', os.path.expanduser('~')), 'R.M.V1', 'MCP')
PT = 25.4 / 72.0  # pt -> mm


class Erro(Exception):
    """Erro esperado: vira resposta isError com a mensagem, sem pilha."""


# ------------------------------------------------------------------------------------------------ ferramentas
def carregar_ferramentas():
    with open(os.path.join(AQUI, 'ferramentas.json'), encoding='utf-8') as f:
        dados = json.load(f)
    return {t['nome']: t for t in dados['ferramentas']}


FERRAMENTAS = carregar_ferramentas()


def lista_mcp():
    saida = []
    for t in FERRAMENTAS.values():
        saida.append({'name': t['nome'], 'title': t.get('titulo', t['nome']), 'description': t['descricao'], 'inputSchema': t['entrada'],
                      'annotations': {'title': t.get('titulo', t['nome']), 'readOnlyHint': bool(t.get('leitura')),
                                      'destructiveHint': not t.get('leitura'), 'openWorldHint': False}})
    return saida


# ------------------------------------------------------------------------------------------------ sessões (AS abertos)
kernel32 = ctypes.WinDLL('kernel32', use_last_error=True) if os.name == 'nt' else None


def pid_vivo(pid: int) -> bool:
    if kernel32 is None:
        return False
    h = kernel32.OpenProcess(0x1000, False, int(pid))  # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return False
    try:
        codigo = wt.DWORD()
        return bool(kernel32.GetExitCodeProcess(h, ctypes.byref(codigo))) and codigo.value == 259  # STILL_ACTIVE
    finally:
        kernel32.CloseHandle(h)


def sessoes():
    lista = []
    for f in glob.glob(os.path.join(PASTA_MCP, 'sessao-*.json')):
        try:
            with open(f, encoding='utf-8-sig') as fp:
                s = json.load(fp)
        except Exception:
            continue
        if not pid_vivo(s.get('pid', 0)):
            continue
        lista.append(s)
    return sorted(lista, key=lambda s: s.get('pid', 0))


def escolher_sessao(args):
    pid = args.pop('sessao', None)
    todas = sessoes()
    if pid is not None:
        for s in todas:
            if int(s['pid']) == int(pid):
                return s
        raise Erro(f'Não há AS RM 2.0 aberto com pid {pid}. Abertos: ' + (', '.join(str(s['pid']) for s in todas) or 'nenhum'))
    if not todas:
        raise Erro('Nenhum Advance Steel com o AS RM 2.0 (MCP ligado) está aberto nesta máquina. Abra o AS (o MCP liga sozinho) '
                   'ou use o botão "Ligar MCP" da aba AS RM MCP.')
    if len(todas) > 1:
        raise Erro('Há mais de um AS aberto; informe sessao (pid): ' +
                   '; '.join(f"{s['pid']} = {os.path.basename(s.get('modelo') or '(sem modelo)')}" for s in todas))
    return todas[0]


# ------------------------------------------------------------------------------------------------ pipe (Windows)
GENERIC_RW = 0xC0000000
OPEN_EXISTING = 3
INVALID = ctypes.c_void_p(-1).value
if kernel32 is not None:
    kernel32.CreateFileW.restype = ctypes.c_void_p
    kernel32.CreateFileW.argtypes = [wt.LPCWSTR, wt.DWORD, wt.DWORD, ctypes.c_void_p, wt.DWORD, wt.DWORD, ctypes.c_void_p]
    kernel32.WriteFile.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wt.DWORD, ctypes.POINTER(wt.DWORD), ctypes.c_void_p]
    kernel32.ReadFile.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wt.DWORD, ctypes.POINTER(wt.DWORD), ctypes.c_void_p]
    kernel32.PeekNamedPipe.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wt.DWORD, ctypes.c_void_p, ctypes.POINTER(wt.DWORD), ctypes.c_void_p]
    kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
    kernel32.WaitNamedPipeW.argtypes = [wt.LPCWSTR, wt.DWORD]


class Pipe:
    def __init__(self, nome: str, espera_conexao=10.0):
        self.caminho = '\\\\.\\pipe\\' + nome
        fim = time.time() + espera_conexao
        while True:
            h = kernel32.CreateFileW(self.caminho, GENERIC_RW, 0, None, OPEN_EXISTING, 0, None)
            if h and h != INVALID:
                self.h = h
                return
            err = ctypes.get_last_error()
            if time.time() > fim:
                raise Erro(f'Não consegui conectar ao AS ({self.caminho}, erro {err}). O AS pode estar fechando ou com o MCP desligado.')
            if err == 231:  # ERROR_PIPE_BUSY
                kernel32.WaitNamedPipeW(self.caminho, 2000)
            else:
                time.sleep(0.2)

    def _escrever(self, dados: bytes):
        feito = wt.DWORD()
        buf = ctypes.create_string_buffer(dados, len(dados))
        if not kernel32.WriteFile(self.h, buf, len(dados), ctypes.byref(feito), None) or feito.value != len(dados):
            raise Erro(f'Falha ao enviar ao AS (erro {ctypes.get_last_error()}).')

    def _ler(self, n: int, prazo: float) -> bytes:
        partes, falta = [], n
        while falta > 0:
            disp = wt.DWORD()
            if not kernel32.PeekNamedPipe(self.h, None, 0, None, ctypes.byref(disp), None):
                raise Erro(f'O AS fechou a conexão (erro {ctypes.get_last_error()}).')
            if disp.value == 0:
                if time.time() > prazo:
                    raise Erro('O AS não respondeu a tempo. O pedido pode ainda estar rodando; confira com estado antes de repetir uma alteração.')
                time.sleep(0.05)
                continue
            k = min(falta, disp.value, 1 << 20)
            buf = ctypes.create_string_buffer(k)
            lidos = wt.DWORD()
            if not kernel32.ReadFile(self.h, buf, k, ctypes.byref(lidos), None):
                raise Erro(f'Falha ao ler a resposta do AS (erro {ctypes.get_last_error()}).')
            partes.append(buf.raw[:lidos.value])
            falta -= lidos.value
        return b''.join(partes)

    def chamar(self, pedido: dict, tempo_s: float):
        corpo = json.dumps(pedido, ensure_ascii=False).encode('utf-8')
        self._escrever(struct.pack('<i', len(corpo)) + corpo)
        prazo = time.time() + tempo_s
        n = struct.unpack('<i', self._ler(4, prazo))[0]
        return json.loads(self._ler(n, prazo).decode('utf-8'))

    def fechar(self):
        if getattr(self, 'h', None):
            kernel32.CloseHandle(self.h)
            self.h = None


_contador = [0]


def chamar_plugin(nome: str, args: dict):
    s = escolher_sessao(args)
    if s.get('protocolo') != PROTOCOLO_PIPE:
        raise Erro(f"O AS (pid {s['pid']}) usa o protocolo {s.get('protocolo')} e este servidor o {PROTOCOLO_PIPE}: instale o plugin e o servidor da mesma versão.")
    _contador[0] += 1
    pedido = {'protocolo': PROTOCOLO_PIPE, 'id': f'{os.getpid()}-{_contador[0]}', 'ferramenta': nome, 'args': args}
    p = Pipe(s['pipe'])
    try:
        resp = p.chamar(pedido, tempo_s=1800)
    finally:
        p.fechar()
    if not resp.get('ok'):
        raise Erro(resp.get('erro') or 'erro desconhecido no AS')
    r = resp.get('resultado')
    return r, s


# ------------------------------------------------------------------------------------------------ PDFs das folhas
def _fitz():
    try:
        import pymupdf as fitz  # noqa
        return fitz
    except ImportError:
        try:
            import fitz  # noqa
            return fitz
        except ImportError:
            raise Erro('PyMuPDF não está instalado neste Python. Use o Python do pacote (RMV1.bundle\\Contents\\runtime\\python).')


def _caminho(p: str) -> str:
    p = (p or '').strip().strip('"')
    if not p:
        raise Erro('Informe o caminho.')
    p = os.path.abspath(os.path.expandvars(p))
    if not os.path.exists(p):
        raise Erro('Não existe: ' + p)
    return p


IGNORAR_PASTAS = {'.git', 'node_modules', '__pycache__', '_backup', 'backup', '_historico'}


def pdfs_do_modelo(args):
    pasta = args.get('pasta')
    modelo = args.get('modelo')
    if not pasta:
        if not modelo:
            s = escolher_sessao(args)
            modelo = s.get('modelo')
            if not modelo or not os.path.isfile(modelo):
                raise Erro('O AS não tem um modelo salvo ativo; informe modelo ou pasta.')
        pasta = os.path.dirname(_caminho(modelo))
    pasta = _caminho(pasta)
    fitz = _fitz()
    achados = []
    base = pasta.rstrip('\\/').count(os.sep)
    for raiz, dirs, arqs in os.walk(pasta):
        dirs[:] = [d for d in dirs if d.lower() not in IGNORAR_PASTAS and not d.lower().startswith('backup')]
        if raiz.count(os.sep) - base >= 6:
            dirs[:] = []
        for a in arqs:
            if a.lower().endswith('.pdf'):
                f = os.path.join(raiz, a)
                try:
                    achados.append((os.path.getmtime(f), f))
                except OSError:
                    pass
        if len(achados) > 3000:
            break
    achados.sort(reverse=True)
    saida = []
    for mt, f in achados[:300]:
        item = {'pdf': f, 'modificado': datetime.datetime.fromtimestamp(mt).isoformat(timespec='seconds'), 'kb': round(os.path.getsize(f) / 1024)}
        dwg = os.path.splitext(f)[0] + '.dwg'
        if not os.path.isfile(dwg):
            # o PDF da emissão costuma ficar numa subpasta; procura o DWG com o mesmo nome um nível acima
            alt = os.path.join(os.path.dirname(os.path.dirname(f)), os.path.basename(dwg))
            dwg = alt if os.path.isfile(alt) else None
        if dwg:
            item['dwg'] = dwg
            item['pdf_mais_antigo_que_dwg'] = os.path.getmtime(dwg) > mt + 2
        if len(saida) < 120:
            try:
                with fitz.open(f) as d:
                    item['paginas'] = len(d)
                    if len(d):
                        r = d[0].rect
                        item['papel_mm'] = [round(r.width * PT), round(r.height * PT)]
            except Exception as ex:
                item['erro'] = str(ex)
        saida.append(item)
    return {'pasta': pasta, 'total': len(achados), 'mostrados': len(saida), 'pdfs': saida}


QUADRANTES = {'se': (0, .5, .5, 1), 'sd': (.5, .5, 1, 1), 'ie': (0, 0, .5, .5), 'id': (.5, 0, 1, .5)}


def _pagina(args):
    fitz = _fitz()
    pdf = _caminho(args.get('pdf'))
    d = fitz.open(pdf)
    n, paginas = int(args.get('pagina') or 1), len(d)
    if n < 1 or n > paginas:
        d.close()
        raise Erro(f'Página {n} não existe (o PDF tem {paginas}).')
    return fitz, d, d[n - 1], pdf, n


def _regiao_mm(args, wmm, hmm):
    if args.get('regiao'):
        x0, y0, x1, y1 = [float(v) for v in args['regiao']]
        x0, x1 = sorted((max(0, x0), min(wmm, x1)))
        y0, y1 = sorted((max(0, y0), min(hmm, y1)))
        if x1 - x0 < 1 or y1 - y0 < 1:
            raise Erro('Região vazia ou fora do papel.')
        return x0, y0, x1, y1
    q = args.get('quadrante') or 'inteira'
    if q == 'inteira':
        return 0, 0, wmm, hmm
    if q == 'carimbo':
        return 0, 0, wmm, min(hmm, 90)
    fx0, fy0, fx1, fy1 = QUADRANTES[q]
    return fx0 * wmm, fy0 * hmm, fx1 * wmm, fy1 * hmm


def imagem_da_folha(args):
    fitz, d, pg, pdf, n = _pagina(args)
    try:
        wmm, hmm = pg.rect.width * PT, pg.rect.height * PT
        x0, y0, x1, y1 = _regiao_mm(args, wmm, hmm)
        clip = fitz.Rect(x0 / PT, (hmm - y1) / PT, x1 / PT, (hmm - y0) / PT)
        inteira = (x1 - x0) > wmm * .95 and (y1 - y0) > hmm * .95
        largura = int(args.get('largura') or (2400 if inteira else 1800))
        largura = max(300, min(4000, largura))
        z = largura / clip.width
        if clip.height * z > 4000:
            z = 4000 / clip.height
        pix = pg.get_pixmap(matrix=fitz.Matrix(z, z), clip=clip, alpha=False)
        png = pix.tobytes('png')
        meta = {'pdf': pdf, 'pagina': n, 'paginas': len(d), 'papel_mm': [round(wmm, 1), round(hmm, 1)],
                'regiao_mm': [round(x0, 1), round(y0, 1), round(x1, 1), round(y1, 1)],
                'pixels': [pix.width, pix.height], 'mm_por_pixel': round((x1 - x0) / pix.width, 3),
                'referencia': 'mm do papel, origem no canto inferior esquerdo; use regiao=[x0,y0,x1,y1] para ampliar'}
        return {'_imagem': {'dados': base64.b64encode(png).decode('ascii'), 'mime': 'image/png'}, **meta}
    finally:
        d.close()


def texto_da_folha(args):
    fitz, d, pg, pdf, n = _pagina(args)
    try:
        wmm, hmm = pg.rect.width * PT, pg.rect.height * PT
        reg = args.get('regiao')
        contem = (args.get('contem') or '').lower()
        limite = max(1, min(5000, int(args.get('limite') or 1500)))
        textos, total = [], 0
        for bloco in pg.get_text('dict')['blocks']:
            for linha in bloco.get('lines', []):
                dx, dy = linha.get('dir', (1, 0))
                rot = round((-math.degrees(math.atan2(dy, dx))) % 360, 1)
                for sp in linha.get('spans', []):
                    t = sp.get('text', '').strip()
                    if not t:
                        continue
                    bx0, by0, bx1, by1 = sp['bbox']
                    r = [round(bx0 * PT, 1), round(hmm - by1 * PT, 1), round(bx1 * PT, 1), round(hmm - by0 * PT, 1)]
                    cx, cy = (r[0] + r[2]) / 2, (r[1] + r[3]) / 2
                    if reg and not (reg[0] <= cx <= reg[2] and reg[1] <= cy <= reg[3]):
                        continue
                    if contem and contem not in t.lower():
                        continue
                    total += 1
                    if len(textos) < limite:
                        alt = sp.get('size', 0) * PT
                        textos.append({'texto': t, 'caixa_mm': r, 'altura_fonte_mm': round(alt, 2),
                                       'altura_cad_mm': round(alt / 1.396, 2), 'rotacao': rot})
        return {'pdf': pdf, 'pagina': n, 'papel_mm': [round(wmm, 1), round(hmm, 1)], 'total': total, 'mostrados': len(textos),
                'observacao': 'altura_cad_mm = altura do texto no AutoCAD (fonte do PDF / 1,396); BIM Engineering Suite: mínimo legível 1,8 mm plotado',
                'textos': textos}
    finally:
        d.close()


def _runtime_as():
    """Pasta base/runtime (desenvolvimento) ou Legacy do pacote instalado, onde estão os scripts de qualidade."""
    cands = [os.environ.get('ASRM2_RUNTIME', ''), os.path.join(AQUI, '..', 'base', 'runtime')]
    for s in sessoes():
        if s.get('dllCaminho'):
            cands.append(os.path.join(os.path.dirname(s['dllCaminho']), 'Legacy'))
    cands += sorted(glob.glob(os.path.join(AQUI, '..', '*', 'Legacy')), key=os.path.getmtime, reverse=True)
    for c in cands:
        if c and os.path.isfile(os.path.join(c, 'AdvanceSteel', 'Qualidade', 'qa_pranchas.py')):
            return os.path.abspath(c)
    raise Erro('Não achei os scripts de qualidade (AdvanceSteel\\Qualidade\\qa_pranchas.py).')


def conferir_folhas(args):
    alvo = _caminho(args.get('pdf'))
    qa = os.path.join(_runtime_as(), 'AdvanceSteel', 'Qualidade', 'qa_pranchas.py')
    saida = args.get('saida') or os.path.join(PASTA_MCP, 'qa', datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
    os.makedirs(saida, exist_ok=True)
    r = subprocess.run([sys.executable, '-I', '-X', 'utf8', qa, alvo, '--saida', saida], capture_output=True, text=True,
                       encoding='utf-8', errors='replace', timeout=900, creationflags=0x08000000 if os.name == 'nt' else 0)
    arq = os.path.join(saida, 'qa.json')
    if r.returncode != 0 or not os.path.isfile(arq):
        raise Erro('A conferência falhou: ' + (r.stderr or r.stdout)[-2000:])
    with open(arq, encoding='utf-8') as f:
        res = json.load(f)
    folhas = []
    for fl in res.get('folhas', []):
        probs = fl.get('problemas', [])
        folhas.append({'folha': fl['folha'], 'nota': fl['nota'], 'posicionamento': fl.get('posicionamento'), 'cotas': fl.get('cotas'),
                       'aproveitamento': fl.get('aproveitamento'), 'penalidades': fl.get('penalidades'),
                       'problemas': [{'tipo': p.get('tipo'), 'texto': p.get('txt'), 'caixa_mm': p.get('r')} for p in probs[:60]],
                       'problemas_omitidos': max(0, len(probs) - 60), 'imagem_marcada': fl.get('png')})
    return {'nota_geral': res.get('nota_geral'), 'posicionamento': res.get('posicionamento'), 'cotas': res.get('cotas'),
            'aproveitamento': res.get('aproveitamento'), 'categorias': res.get('categorias'), 'folhas': folhas, 'pasta_resultado': saida,
            'como_ler': 'caixa_mm em mm do papel (origem inferior esquerda); amplie com imagem_da_folha regiao=caixa_mm (com folga)'}


# ------------------------------------------------------------------------------------------------ publicar a entrega (11/11/2026)
# Na reemissão da plataforma 1010 a publicação foi feita com scripts avulsos (backup, robocopy /MIR, cópias para a raiz e para a
# pasta do pedido): o passo com mais risco de erro manual. Aqui é uma ferramenta só, sem caminho de obra no código, com conferência
# antes e depois e modo simular.
def _longo(p: str) -> str:
    """Caminho com o prefixo \\\\?\\ do Windows (a entrega tem caminhos com mais de 260 caracteres: Databases do AS no OneDrive)."""
    p = os.path.abspath(p)
    if os.name != 'nt' or p.startswith('\\\\?\\'):
        return p
    return '\\\\?\\UNC\\' + p[2:] if p.startswith('\\\\') else '\\\\?\\' + p


def _arvore(pasta: str) -> dict:
    """{caminho relativo: (tamanho, mtime)} de todos os arquivos da pasta."""
    saida, base = {}, _longo(pasta)
    if not os.path.isdir(base):
        return saida
    for raiz, _dirs, arqs in os.walk(base):
        for a in arqs:
            f = os.path.join(raiz, a)
            try:
                st = os.stat(f)
            except OSError:
                continue
            saida[os.path.relpath(f, base)] = (st.st_size, st.st_mtime)
    return saida


def _dentro(filho: str, pai: str) -> bool:
    filho, pai = os.path.normcase(os.path.abspath(filho)), os.path.normcase(os.path.abspath(pai))
    return filho == pai or filho.startswith(pai.rstrip('\\/') + os.sep)


def _resumo_entrega(entrega: str, arvore: dict) -> dict:
    """Conferência do que vai ser publicado: caderno (o PDF com mais páginas), pesos totais lidos dele, NC/DXF/DWG."""
    ext = {}
    for rel in arvore:
        e = os.path.splitext(rel)[1].lower() or '(sem extensão)'
        ext[e] = ext.get(e, 0) + 1
    resumo = {'arquivos': len(arvore), 'mb': round(sum(t for t, _ in arvore.values()) / 1048576, 1),
              'nc': ext.get('.nc', 0), 'dxf': ext.get('.dxf', 0), 'dwg': ext.get('.dwg', 0), 'pdf': ext.get('.pdf', 0),
              'manifesto': any(os.path.basename(r).lower() == 'entrega-manifesto.json' for r in arvore)}
    pdfs = [r for r in arvore if r.lower().endswith('.pdf')]
    if not pdfs:
        resumo['caderno'] = None
        return resumo
    try:
        fitz = _fitz()
    except Erro as e:
        resumo['caderno'] = {'erro': str(e)}
        return resumo
    melhor = None
    for rel in sorted(pdfs):
        try:
            with fitz.open(_longo(os.path.join(entrega, rel))) as d:
                n = len(d)
                if melhor is None or n > melhor[1]:
                    pesos = []
                    for i, pg in enumerate(d):
                        # "PESO TOTAL (kg)" / "PESO TOTAL DA ESTRUTURA (kg)" / "PESO TOTAL FIXAÇÕES (kg)" e o número na célula seguinte
                        for m in re.finditer(r'(PESO TOTAL[^\n\d]*)\s*(\d+(?:[.,]\d+)?)', pg.get_text()):
                            pesos.append({'pagina': i + 1, 'rotulo': ' '.join(m.group(1).split()), 'valor': m.group(2)})
                    melhor = (rel, n, pesos)
        except Exception:
            continue
    resumo['caderno'] = {'arquivo': melhor[0], 'paginas': melhor[1], 'pesos_totais': melhor[2]} if melhor else None
    return resumo


def _copiar_arvore(origem: str, destino: str, espelhar: bool):
    """robocopy (lida com caminho longo e arquivo em uso com repetição); sem robocopy (teste fora do Windows), cópia em Python."""
    if os.name == 'nt':
        cmd = ['robocopy', origem, destino, '/MIR' if espelhar else '/E', '/R:2', '/W:2', '/NFL', '/NDL', '/NJH', '/NJS', '/NP']
        r = subprocess.run(cmd, capture_output=True, text=True, errors='replace', timeout=3600, creationflags=0x08000000)
        if r.returncode >= 8:
            raise Erro(f'robocopy falhou (código {r.returncode}) de {origem} para {destino}: ' + (r.stdout or r.stderr)[-1500:])
        return
    import shutil
    a, b = _arvore(origem), _arvore(destino)
    for rel in a:
        alvo = os.path.join(destino, rel)
        os.makedirs(os.path.dirname(alvo), exist_ok=True)
        shutil.copy2(os.path.join(origem, rel), alvo)
    if espelhar:
        for rel in b:
            if rel not in a:
                os.remove(os.path.join(destino, rel))


def publicar_entrega(args):
    import shutil
    entrega = _caminho(args.get('entrega'))
    if not os.path.isdir(entrega):
        raise Erro('entrega tem de ser a PASTA Entrega_REVxx_<id>: ' + entrega)
    em = (args.get('emissao') or '').strip().strip('"')
    if not em:
        raise Erro('Informe emissao (a pasta de emissão da obra).')
    emissao = os.path.abspath(os.path.expandvars(em))
    simular = bool(args.get('simular'))
    if _dentro(entrega, emissao) or _dentro(emissao, entrega):
        raise Erro('entrega e emissao não podem ser a mesma pasta nem uma dentro da outra (o espelho apagaria a origem).')
    if len([p for p in emissao.replace('/', '\\').split('\\') if p]) < 3:
        raise Erro('emissao é uma pasta rasa demais para espelhar (' + emissao + '); confira o caminho.')
    if not os.path.isdir(os.path.dirname(emissao)):
        raise Erro('A pasta onde fica a emissão não existe: ' + os.path.dirname(emissao))
    if os.path.exists(emissao) and not os.path.isdir(emissao):
        raise Erro('emissao existe e não é pasta: ' + emissao)
    arv_e = _arvore(entrega)
    if not arv_e:
        raise Erro('A pasta de entrega está vazia: ' + entrega)
    resumo = _resumo_entrega(entrega, arv_e)
    if not resumo['manifesto'] and not os.path.basename(entrega).lower().startswith('entrega_'):
        raise Erro('Não parece uma pasta de entrega do fluxo (sem entrega-manifesto.json e o nome não começa por Entrega_): ' + entrega)
    arv_m = _arvore(emissao)
    novos = sorted(r for r in arv_e if r not in arv_m)
    trocados = sorted(r for r in arv_e if r in arv_m and (arv_e[r][0] != arv_m[r][0] or abs(arv_e[r][1] - arv_m[r][1]) > 2))
    saem = sorted(r for r in arv_m if r not in arv_e)
    # cópias: tudo validado ANTES de mexer em qualquer coisa
    copias = []
    for c in args.get('copias') or []:
        rel = (c.get('origem_relativa') or '').strip().strip('"').lstrip('\\/')
        origem = os.path.abspath(os.path.join(entrega, rel))
        if not rel or not _dentro(origem, entrega) or not os.path.isfile(_longo(origem)):
            raise Erro('copias: origem_relativa não é um arquivo da entrega: ' + repr(c.get('origem_relativa')))
        dst = os.path.abspath(os.path.expandvars((c.get('destino') or '').strip().strip('"')))
        if os.path.isdir(dst):
            dst = os.path.join(dst, os.path.basename(origem))
        elif not os.path.isdir(os.path.dirname(dst)):
            raise Erro('copias: a pasta do destino não existe: ' + os.path.dirname(dst))
        if _dentro(dst, emissao):
            raise Erro('copias: o destino fica dentro da emissão (o espelho cuida dela): ' + dst)
        copias.append({'origem': origem, 'destino': dst, 'substitui': os.path.isfile(dst)})
    backup = (args.get('pasta_backup') or '').strip().strip('"')
    backup = os.path.abspath(os.path.expandvars(backup)) if backup else emissao.rstrip('\\/') + '_backup_' + datetime.date.today().strftime('%Y%m%d')
    if _dentro(backup, emissao) or _dentro(backup, entrega):
        raise Erro('pasta_backup não pode ficar dentro da emissão nem da entrega: ' + backup)
    faz_backup = bool(arv_m) and not os.path.isdir(backup)
    plano = {'entrega': entrega, 'emissao': emissao, 'conferencia_da_entrega': resumo,
             'emissao_atual': {'arquivos': len(arv_m)},
             'espelho': {'novos': len(novos), 'trocados': len(trocados), 'saem_da_emissao': len(saem),
                         'exemplos_novos': novos[:8], 'exemplos_trocados': trocados[:8], 'exemplos_saem': saem[:12]},
             'backup': {'pasta': backup, 'sera_feito' if simular else 'feito': faz_backup,
                        'motivo': None if faz_backup else ('emissão atual vazia' if not arv_m else 'já havia o backup do dia (o primeiro é o que vale)')},
             'copias': copias}
    if simular:
        plano['simulado'] = True
        plano['proximo'] = 'nada foi alterado; repita com simular=false para publicar (com o usuário de acordo)'
        return plano
    if faz_backup:
        _copiar_arvore(emissao, backup, espelhar=False)
        arv_b = _arvore(backup)
        faltam = [r for r in arv_m if r not in arv_b or arv_b[r][0] != arv_m[r][0]]
        if faltam:
            raise Erro(f'O backup ficou incompleto ({len(faltam)} arquivo(s), ex.: {faltam[:3]}); a emissão NÃO foi alterada. Backup em {backup}.')
    os.makedirs(_longo(emissao), exist_ok=True)
    _copiar_arvore(entrega, emissao, espelhar=True)
    arv_f = _arvore(emissao)
    faltam = sorted(r for r in arv_e if r not in arv_f or arv_f[r][0] != arv_e[r][0])
    sobram = sorted(r for r in arv_f if r not in arv_e)
    feitas = []
    for c in copias:
        shutil.copy2(_longo(c['origem']), _longo(c['destino']))
        igual = os.path.getsize(_longo(c['destino'])) == os.path.getsize(_longo(c['origem']))
        feitas.append({**c, 'copiado': igual})
    plano['copias'] = feitas
    plano['publicado'] = not faltam and not sobram and all(c['copiado'] for c in feitas)
    plano['depois'] = {'arquivos_na_emissao': len(arv_f), 'faltaram': faltam[:20], 'sobraram': sobram[:20]}
    if not plano['publicado']:
        plano['problema'] = 'a emissão não ficou igual à entrega (arquivo em uso? OneDrive sincronizando?): veja faltaram/sobraram e repita'
    try:
        os.makedirs(PASTA_MCP, exist_ok=True)
        with open(os.path.join(PASTA_MCP, 'publicacoes.jsonl'), 'a', encoding='utf-8') as f:
            f.write(json.dumps({'quando': datetime.datetime.now().isoformat(timespec='seconds'), 'entrega': entrega, 'emissao': emissao,
                                'backup': backup if faz_backup else None, 'publicado': plano['publicado'],
                                'copias': [c['destino'] for c in feitas]}, ensure_ascii=False) + '\n')
    except OSError:
        pass
    return plano


SERVIDOR = {
    'publicar_entrega': publicar_entrega,
    'sessoes': lambda a: {'sessoes': [{k: s.get(k) for k in ('pid', 'versao', 'modelo', 'salvo', 'livre', 'jobAtivo', 'documentosAbertos',
                                                            'naFila', 'atendidos', 'falhas', 'atualizadoUtc')} for s in sessoes()],
                          'pasta': PASTA_MCP},
    'pdfs_do_modelo': pdfs_do_modelo,
    'imagem_da_folha': imagem_da_folha,
    'texto_da_folha': texto_da_folha,
    'conferir_folhas': conferir_folhas,
}


# ------------------------------------------------------------------------------------------------ execução de ferramenta
def para_conteudo(resultado, sessao=None):
    """Resultado -> content MCP. '_imagem' vira um bloco de imagem; o resto vai como JSON."""
    conteudo = []
    if isinstance(resultado, dict) and isinstance(resultado.get('_imagem'), dict):
        img = resultado.pop('_imagem')
        conteudo.append({'type': 'image', 'data': img['dados'], 'mimeType': img.get('mime', 'image/png')})
    if sessao is not None and isinstance(resultado, dict):
        resultado = {'_as': {'pid': sessao.get('pid'), 'modelo': sessao.get('modelo')}, **resultado}
    texto = json.dumps(resultado, ensure_ascii=False, indent=1, default=str)
    if len(texto) > 400_000:
        texto = texto[:400_000] + '\n... (cortado: use filtros/paginação)'
    conteudo.append({'type': 'text', 'text': texto})
    return conteudo


def chamar_ferramenta(nome, args):
    t = FERRAMENTAS.get(nome)
    if not t:
        raise Erro('Ferramenta desconhecida: ' + str(nome))
    args = dict(args or {})
    if t['onde'] == 'servidor':
        return para_conteudo(SERVIDOR[nome](args))
    r, s = chamar_plugin(nome, args)
    return para_conteudo(r, s)


# ------------------------------------------------------------------------------------------------ recursos e prompts
def _padrao_pagold():
    try:
        return os.path.join(_runtime_as(), 'AdvanceSteel', 'Tabelas_PAGold', 'padrao_PAGold.json')
    except Erro:
        return None


def recursos():
    lista = []
    for f in sorted(glob.glob(os.path.join(AQUI, 'conhecimento', '*.md'))):
        nome = os.path.splitext(os.path.basename(f))[0]
        with open(f, encoding='utf-8') as fp:
            primeira = fp.readline().strip('# \n')
        lista.append({'uri': f'asrm://conhecimento/{nome}', 'name': nome, 'title': primeira, 'mimeType': 'text/markdown', 'description': primeira, '_arquivo': f})
    p = _padrao_pagold()
    if p and os.path.isfile(p):
        lista.append({'uri': 'asrm://padrao/padrao_PAGold.json', 'name': 'padrao_PAGold', 'title': 'Padrão de folha BIM Engineering Suite (JSON do fluxo)',
                      'mimeType': 'application/json', 'description': 'Padrão de folha usado pelo fluxo de pranchas (carimbo, tabelas, textos).', '_arquivo': p})
    return lista


def ler_recurso(uri):
    for r in recursos():
        if r['uri'] == uri:
            with open(r['_arquivo'], encoding='utf-8') as f:
                return {'contents': [{'uri': uri, 'mimeType': r['mimeType'], 'text': f.read()}]}
    raise Erro('Recurso desconhecido: ' + uri)


PROMPTS = {
    'revisar_folhas': {
        'title': 'Revisar as folhas como projetista sênior',
        'description': 'Revisão completa das pranchas do modelo ativo: conferência automática, leitura visual folha a folha e confronto com o modelo.',
        'arguments': [{'name': 'foco', 'description': 'opcional: folhas, conjunto ou assunto para priorizar', 'required': False}],
        'texto': ('Revise as folhas deste projeto como um projetista e um engenheiro SÊNIOR de estruturas metálicas da BIM Engineering Suite. '
                  'Antes, leia os recursos asrm://conhecimento/como_trabalhar e asrm://conhecimento/revisao_folhas. Passos: (1) sessoes e estado; '
                  '(2) folhas (lista, desatualizadas, numeração); (3) pdfs_do_modelo e conferir_folhas no PDF mais novo; (4) para CADA folha: '
                  'imagem_da_folha inteira, depois amplie as regiões suspeitas e confira números com texto_da_folha; (5) confronte com o modelo '
                  '(listar_pecas, conjuntos, objeto) marcas, quantidades, perfis, materiais e massas das tabelas; (6) entregue um relatório por folha '
                  'com o problema, onde está (caixa em mm), por que é problema para a fabricação/montagem e a correção proposta, em ordem de gravidade. '
                  'Não altere nada sem o usuário pedir. Foco: {foco}')},
    'revisar_modelo': {
        'title': 'Revisar o modelo como engenheiro sênior',
        'description': 'Revisão de engenharia do modelo 3D ativo: consistência, marcas, materiais, ligações, massas, normas.',
        'arguments': [{'name': 'foco', 'description': 'opcional: região, conjunto ou assunto', 'required': False}],
        'texto': ('Revise o modelo 3D ativo como engenheiro SÊNIOR. Leia asrm://conhecimento/como_trabalhar e asrm://conhecimento/revisao_modelo. '
                  'Use resumo_modelo, conjuntos, listar_pecas (filtros sem_marca, sem_massa), objeto nas peças suspeitas e imagem_do_modelo '
                  '(vistas e handles) para ver. Entregue os achados em ordem de risco (segurança/NR-12, fabricação, montagem, lista de materiais), '
                  'com o handle e a correção sugerida. Não altere nada sem o usuário pedir. Foco: {foco}')},
    'corrigir_folhas': {
        'title': 'Corrigir as folhas (ciclo ver -> corrigir -> conferir)',
        'description': 'O usuário autoriza a IA a fazer ajustes finos de diagramação nas folhas: textos, marcas, números e linhas de cota.',
        'arguments': [{'name': 'folhas', 'description': 'opcional: quais folhas (códigos DF-01, DP-02...) ou "todas"', 'required': False}],
        'texto': ('O usuário AUTORIZOU ajustes finos de diagramação nas folhas ({folhas}). Leia asrm://conhecimento/como_trabalhar e '
                  'asrm://conhecimento/revisao_folhas. Para cada folha: (1) folha_pdf para ter o PDF atual; (2) folha_revisar (revisão geométrica: '
                  'rótulo riscado/encostado em cota, números colados...) + conferir_folhas (PDF) + imagem_da_folha (inteira, depois a região de cada '
                  'problema); (3) texto_da_folha na região para pegar a caixa_mm EXATA de cada alvo; (4) '
                  'folha_corrigir com os ajustes (mover_texto, mover_numero_cota, mover_linha_cota, apagar_cota e apagar_marca só se repetidas, trocar_marcas), '
                  'texto de marca até 120 mm, cota até 40 mm - numa região apertada, ORGANIZE: marcas numa coluna alinhada no espaço livre, na ordem da altura da peça apontada (as chamadas não se cruzam), espaçadas de 2 mm; (5) folha_revisar + folha_pdf de novo e imagem_da_folha na região para CONFERIR (o problema sumiu e '
                  'não apareceu outro); se piorou, folha_desfazer. Nunca '
                  'mude valor de cota nem geometria por aqui: erro de conteúdo (cota errada, peça faltando, peso que não fecha) vai para o relatório '
                  'para o usuário/engenharia. No fim, liste o que foi corrigido (folha, o quê, antes/depois) e o que ficou para decisão humana.')},
    'investigar_problema': {
        'title': 'Investigar um problema do plugin',
        'description': 'Diagnóstico de um defeito do AS RM com dados do AS ao vivo, antes de mexer no código.',
        'arguments': [{'name': 'problema', 'description': 'o que está errado', 'required': True}],
        'texto': ('Investigue este problema do AS RM: {problema}. Leia asrm://conhecimento/como_trabalhar. Reproduza com as ferramentas de leitura '
                  '(estado, objeto, folhas, imagem_do_modelo, imagem_da_folha) e, se faltar dado, com csharp_leitura (nada é gravado). Ache a causa '
                  'com evidência (valores lidos no AS) e só então proponha a mudança no código do plugin (Plugins\\AS_RM2: leia CLAUDE.md e a seção do '
                  'módulo em MODULOS.md). Não use csharp_escrita sem o usuário pedir.')},
}


def prompt(nome, args):
    p = PROMPTS.get(nome)
    if not p:
        raise Erro('Prompt desconhecido: ' + nome)
    vals = {a['name']: (args or {}).get(a['name']) or '(nenhum)' for a in p['arguments']}
    return {'description': p['description'], 'messages': [{'role': 'user', 'content': {'type': 'text', 'text': p['texto'].format(**vals)}}]}


# ------------------------------------------------------------------------------------------------ JSON-RPC (stdio)
INSTRUCOES = ('Servidor MCP do AS RM 2.0 (Advance Steel 2027, BIM Engineering Suite). Comece por sessoes/estado. Leia asrm://conhecimento/como_trabalhar antes de '
              'revisar ou alterar. Unidades: mm e kg. O AS é compartilhado com o usuário e outras sessões: as ferramentas não mexem na tela e só '
              'abrir_modelo troca o documento ativo (use-a em vez de pedir ao usuário para abrir o modelo); alterações só com o modelo salvo '
              'e com o usuário de acordo. Antes de emitir e depois de mexer na geometria: interferencias.')


def responder(msg):
    metodo, mid, params = msg.get('method'), msg.get('id'), msg.get('params') or {}
    if metodo == 'initialize':
        pedido = params.get('protocolVersion')
        return {'protocolVersion': pedido if pedido in PROTOCOLOS_MCP else PROTOCOLOS_MCP[0],
                'capabilities': {'tools': {'listChanged': False}, 'resources': {'listChanged': False}, 'prompts': {'listChanged': False}},
                'serverInfo': {'name': NOME, 'title': 'AS RM 2.0 - Advance Steel', 'version': VERSAO}, 'instructions': INSTRUCOES}
    if metodo == 'ping':
        return {}
    if metodo == 'tools/list':
        return {'tools': lista_mcp()}
    if metodo == 'tools/call':
        try:
            return {'content': chamar_ferramenta(params.get('name'), params.get('arguments')), 'isError': False}
        except Erro as e:
            return {'content': [{'type': 'text', 'text': str(e)}], 'isError': True}
        except Exception as e:  # erro inesperado: devolve a pilha para diagnóstico
            return {'content': [{'type': 'text', 'text': f'Erro inesperado no servidor MCP: {e}\n{traceback.format_exc()[-3000:]}'}], 'isError': True}
    if metodo == 'resources/list':
        return {'resources': [{k: v for k, v in r.items() if not k.startswith('_')} for r in recursos()]}
    if metodo == 'resources/templates/list':
        return {'resourceTemplates': []}
    if metodo == 'resources/read':
        return ler_recurso(params.get('uri'))
    if metodo == 'prompts/list':
        return {'prompts': [{'name': k, 'title': v['title'], 'description': v['description'], 'arguments': v['arguments']} for k, v in PROMPTS.items()]}
    if metodo == 'prompts/get':
        return prompt(params.get('name'), params.get('arguments'))
    raise LookupError(metodo)


def servir():
    entrada, saida = sys.stdin.buffer, sys.stdout.buffer
    while True:
        linha = entrada.readline()
        if not linha:
            break
        linha = linha.strip()
        if not linha:
            continue
        try:
            msg = json.loads(linha.decode('utf-8'))
        except Exception as e:
            saida.write((json.dumps({'jsonrpc': '2.0', 'id': None, 'error': {'code': -32700, 'message': f'JSON inválido: {e}'}}) + '\n').encode('utf-8'))
            saida.flush()
            continue
        if 'id' not in msg:  # notificação (initialized, cancelled...): sem resposta
            continue
        try:
            r = {'jsonrpc': '2.0', 'id': msg['id'], 'result': responder(msg)}
        except LookupError as e:
            r = {'jsonrpc': '2.0', 'id': msg['id'], 'error': {'code': -32601, 'message': f'Método não suportado: {e}'}}
        except Erro as e:
            r = {'jsonrpc': '2.0', 'id': msg['id'], 'error': {'code': -32602, 'message': str(e)}}
        except Exception as e:
            r = {'jsonrpc': '2.0', 'id': msg['id'], 'error': {'code': -32603, 'message': f'{e}'}}
        saida.write((json.dumps(r, ensure_ascii=False) + '\n').encode('utf-8'))
        saida.flush()


def main(argv):
    if '--listar' in argv:
        for t in FERRAMENTAS.values():
            print(f"{t['onde']:8} {'L' if t.get('leitura') else 'E'}  {t['nome']}")
        return 0
    if '--chamar' in argv:
        i = argv.index('--chamar')
        nome, args = argv[i + 1], json.loads(argv[i + 2]) if len(argv) > i + 2 else {}
        try:
            for c in chamar_ferramenta(nome, args):
                print(c['text'] if c['type'] == 'text' else f"[imagem {c['mimeType']}, {len(c['data']) * 3 // 4} bytes]")
            return 0
        except Erro as e:
            print('ERRO:', e)
            return 1
    servir()
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
